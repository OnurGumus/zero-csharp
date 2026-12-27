// Writes Fiber.ThreadStatics (dotnet/ZeroCompat/Fibers.cs) for one compilation:
// the code that copies every [ThreadStatic] field out of the thread giving up
// a fiber's turn and into the thread taking it.
//
// In zero mode the fibers of a thread share its [ThreadStatic] fields, being
// that thread. On .NET each fiber is a thread of its own, so the fields have
// to travel with the turn. This used to be one method made at run time from
// reflection (System.Reflection.Emit), which NativeAOT can't run, and which
// .NET refuses as soon as a project sets PublishAot, `dotnet run` included.
// Here the same copying is plain C#, written when compiling.
//
// A field can be private, and of a private type, so the code that reads it is
// written inside the type that declares it: a `partial` part of that type
// (and of each type around it), with one method that copies the type's own
// fields and calls the same method of the types nested in it. A type that
// isn't partial can't be given that part, which is the usual case for a
// program's own types: its fields are reached through [UnsafeAccessor]
// instead, which names the type by a string, but which can't hand back a
// field of a type the code here can't name. Only such a field, of a private
// type in a type that isn't partial, stays each fiber's own, and ZERO024
// says so.
//
// What is carried, as the run-time version did: static [ThreadStatic] fields
// of the types this compilation declares, but not the fields in PerFiber,
// which each fiber has for itself in zero mode too. Fields of generic types
// can't be named here: ZERO024 says so.
// References go in an object[], numbers, pointers and enums in a long[].

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ZeroCSharp.ThreadStatics
{
    [Generator(LanguageNames.CSharp)]
    public sealed class ThreadStaticsGenerator : IIncrementalGenerator
    {
        // Each fiber's own (dotnet/ZeroCompat's turn and wait state, and
        // Catch.Run's marks and temporary scopes), and what Fibers.cs carries itself (the pthread
        // keys' values, in t_keyValues): not carried. Named with their types, so a
        // program's own field of the same name is still carried.
        static readonly string[] PerFiber =
        {
            "Fiber.t_turn", "Fiber.t_waitingForTurn", "Fiber.t_plainWait", "Fiber.t_slice",
            "System.Runtime.CatchFrames.t_innermost",
            "Arena.t_temporary",
            "System.Runtime.ObjectAllocator.t_allocate", "System.Runtime.ObjectAllocator.t_context",
            "System.Runtime.Platform.t_keyValues",
        };

        const string MethodName = "__ZeroCarryThreadStatics";

        static readonly DiagnosticDescriptor NotCarried = new(
            "ZERO024", "[ThreadStatic] field not shared by a thread's fibers on .NET",
            "[ThreadStatic] '{0}' stays each fiber's own on .NET, where each fiber is a thread, instead of being shared by the fibers of a thread as in zero mode: {1}",
            "ZeroCSharp", DiagnosticSeverity.Warning, isEnabledByDefault: true);

        // One type around a field, outermost first.
        // Modifiers: what goes before `partial` (`readonly ref` for a struct).
        sealed record Owner(string Namespace, string Modifiers, string Keyword, string Name, bool IsStatic,
            string QualifiedName);

        // A field to carry, or (Problem != null) one that can't be.
        // Accessor: the owner's name as [UnsafeAccessorType] takes it, for a
        // field whose owner isn't partial; null for one copied in its owner.
        sealed record Field(EquatableArray<Owner> Owners, string Name, string RawName, string Type, Kind Kind,
            string? Accessor, string? Problem, Location? Location, string Shown)
        {
            public string Display => string.Join(".", Owners.Select(o => o.Name)) + "." + Shown;
        }

        enum Kind { Reference, Integer, Boolean, Pointer, Single, Double }

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            IncrementalValuesProvider<Field?> fields = context.SyntaxProvider.ForAttributeWithMetadataName(
                "System.ThreadStaticAttribute",
                static (node, _) => node is VariableDeclaratorSyntax,
                static (ctx, _) => ctx.TargetSymbol is IFieldSymbol field ? Describe(field, ctx.TargetNode.GetLocation()) : null);
            // [field: ThreadStatic] on an auto-property: the attribute is the
            // backing field's, which ForAttributeWithMetadataName doesn't see.
            IncrementalValuesProvider<Field?> backing = context.SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is PropertyDeclarationSyntax p && p.AttributeLists.Any(l =>
                    l.Target?.Identifier.IsKind(SyntaxKind.FieldKeyword) == true),
                static (ctx, ct) =>
                {
                    if (ctx.SemanticModel.GetDeclaredSymbol(ctx.Node, ct) is not IPropertySymbol property)
                        return null;
                    IFieldSymbol? field = property.ContainingType.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(f =>
                        SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, property)
                        && f.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.ThreadStaticAttribute"));
                    return field == null ? null : Describe(field, ctx.Node.GetLocation());
                });
            // Only a compilation with Fiber.ThreadStatics, declared partial for
            // this generator to fill: the dotnet/ builds of lib/, and programs
            // that compile lib/ in.
            IncrementalValueProvider<bool> wanted = context.CompilationProvider.Select(static (c, _) =>
                c.GetTypeByMetadataName("Fiber+ThreadStatics") is { } t
                && t.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is TypeDeclarationSyntax d
                    && d.Modifiers.Any(SyntaxKind.PartialKeyword)));
            context.RegisterSourceOutput(fields.Collect().Combine(backing.Collect()).Select(
                    static (both, _) => both.Left.AddRange(both.Right)).Combine(wanted), static (spc, input) =>
            {
                if (!input.Right)
                    return;
                var carried = new List<Field>();
                foreach (Field? field in input.Left)
                {
                    if (field == null)
                        continue;
                    if (field.Problem != null)
                        spc.ReportDiagnostic(Diagnostic.Create(NotCarried, field.Location, field.Display, field.Problem));
                    else
                        carried.Add(field);
                }
                spc.AddSource("ThreadStatics.g.cs", Write(carried));
            });
        }

        static Field? Describe(IFieldSymbol field, Location location)
        {
            if (!field.IsStatic
                || Array.IndexOf(PerFiber, field.ContainingType.ToDisplayString() + "." + field.Name) >= 0)
                return null;
            var owners = new List<INamedTypeSymbol>();
            for (INamedTypeSymbol? t = field.ContainingType; t != null; t = t.ContainingType)
                owners.Insert(0, t);
            string? problem = null, accessor = null;
            ITypeSymbol type = field.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
            // A part of the owner written here can assign the field, unless it
            // is readonly (only a static constructor may), and can't be
            // written at all for a file-local owner (its parts stay in one
            // file). Those go through [UnsafeAccessor] instead.
            INamedTypeSymbol? notPartial = owners.FirstOrDefault(t => t.IsFileLocal
                || !t.DeclaringSyntaxReferences.All(r =>
                    r.GetSyntax() is TypeDeclarationSyntax d && d.Modifiers.Any(SyntaxKind.PartialKeyword)));
            // A property's backing field has a name C# can't write.
            bool backing = field.AssociatedSymbol != null;
            if (notPartial == null && (field.IsReadOnly || backing))
                notPartial = field.ContainingType;
            // Generic types: each instantiation has its own fields, which the
            // code here can't name.
            if (owners.Any(t => t.IsGenericType))
                problem = "a field of a generic type isn't carried";
            else if (owners.Any(t => t.TypeKind == TypeKind.Interface))
                problem = "a field of an interface isn't carried";
            // .NET's [UnsafeAccessorType] takes no struct as the owner (it
            // throws NotSupportedException when called).
            else if (notPartial != null && field.ContainingType.TypeKind == TypeKind.Struct)
                problem = $"a field of a struct is copied only in a part of it; {Remedy(field, backing)}";
            else if (notPartial != null && Nameable(type))
                accessor = (field.ContainingNamespace.IsGlobalNamespace ? "" : field.ContainingNamespace.ToDisplayString() + ".")
                    + string.Join("+", owners.Select(t => t.MetadataName));
            else if (notPartial != null)
                problem = $"its type '{type.ToDisplayString()}' isn't public or internal; {Remedy(field, backing)}, or give the field a public or internal type";
            Kind kind = Kind.Integer;
            if (type is IPointerTypeSymbol || type is IFunctionPointerTypeSymbol)
                kind = Kind.Pointer;
            else if (type.TypeKind == TypeKind.Enum)
                kind = Kind.Integer;
            else
                switch (type.SpecialType)
                {
                    case SpecialType.System_Boolean: kind = Kind.Boolean; break;
                    case SpecialType.System_Single: kind = Kind.Single; break;
                    case SpecialType.System_Double: kind = Kind.Double; break;
                    case SpecialType.System_Char: case SpecialType.System_SByte: case SpecialType.System_Byte:
                    case SpecialType.System_Int16: case SpecialType.System_UInt16: case SpecialType.System_Int32:
                    case SpecialType.System_UInt32: case SpecialType.System_Int64: case SpecialType.System_UInt64:
                    case SpecialType.System_IntPtr: case SpecialType.System_UIntPtr:
                        kind = Kind.Integer; break;
                    default:
                        if (type.IsReferenceType)
                            kind = Kind.Reference;
                        else
                            problem ??= $"a field of type '{type.ToDisplayString()}' isn't carried; use a class, a number, a pointer or an enum";
                        break;
                }
            var described = owners.Select(t => new Owner(
                t.ContainingNamespace.IsGlobalNamespace ? "" : t.ContainingNamespace.ToDisplayString(),
                Modifiers(t), Keyword(t), Escape(t.Name), t.IsStatic, t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))).ToArray();
            return new Field(new EquatableArray<Owner>(described), Escape(field.Name), field.Name,
                type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), kind, accessor, problem, location,
                backing ? field.AssociatedSymbol!.Name : field.Name);
        }

        // What lets the field be copied in a part of its owner.
        static string Remedy(IFieldSymbol field, bool backing)
        {
            var steps = new List<string>();
            for (INamedTypeSymbol? t = field.ContainingType; t != null; t = t.ContainingType)
            {
                if (t.IsFileLocal)
                    steps.Add($"make '{t.Name}' not file-local");
                else if (!t.DeclaringSyntaxReferences.All(r =>
                    r.GetSyntax() is TypeDeclarationSyntax d && d.Modifiers.Any(SyntaxKind.PartialKeyword)))
                    steps.Add($"declare '{t.ToDisplayString()}' partial");
            }
            if (field.IsReadOnly && !backing)
                steps.Add("drop 'readonly'");
            if (backing)
                steps.Add("declare a field instead of the auto-property");
            return string.Join(", ", steps);
        }

        // Whether code outside the field's owner can name its type.
        static bool Nameable(ITypeSymbol type) => type switch
        {
            IPointerTypeSymbol p => Nameable(p.PointedAtType),
            IArrayTypeSymbol a => Nameable(a.ElementType),
            IFunctionPointerTypeSymbol f => Nameable(f.Signature.ReturnType) && f.Signature.Parameters.All(p => Nameable(p.Type)),
            IDynamicTypeSymbol => true,
            INamedTypeSymbol n => Visible(n) && n.TypeArguments.All(Nameable),
            _ => false,
        };

        static bool Visible(INamedTypeSymbol? t)
        {
            for (; t != null; t = t.ContainingType)
                if (t.IsFileLocal
                    || t.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal)
                    && t.SpecialType == SpecialType.None)
                    return false;
            return true;
        }

        // A partial part repeats `readonly` and `ref`, which every part of a
        // struct must have alike; C# wants them before `partial`.
        static string Modifiers(INamedTypeSymbol t) => t.TypeKind != TypeKind.Struct ? ""
            : (t.IsReadOnly ? "readonly " : "") + (t.IsRefLikeType ? "ref " : "");

        static string Keyword(INamedTypeSymbol t) => t.TypeKind switch
        {
            TypeKind.Struct => t.IsRecord ? "record struct" : "struct",
            _ => t.IsRecord ? "record" : "class",
        };

        static string Escape(string name) =>
            SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

        // A type and the fields it declares itself, and the types nested in it
        // that hold fields to carry.
        sealed class Node
        {
            public Owner Owner = null!;
            public readonly List<(Field Field, int Index)> Fields = new();
            public readonly List<Node> Nested = new();
        }

        static string Write(List<Field> fields)
        {
            // An order that doesn't depend on the order of files.
            fields.Sort((a, b) => string.CompareOrdinal(
                string.Join("+", a.Owners.Select(o => o.QualifiedName)) + "." + a.Name,
                string.Join("+", b.Owners.Select(o => o.QualifiedName)) + "." + b.Name));
            var roots = new List<Node>();
            for (int i = 0; i < fields.Count; i++)
            {
                if (fields[i].Accessor != null)
                    continue;
                List<Node> level = roots;
                Node? node = null;
                foreach (Owner owner in fields[i].Owners)
                {
                    node = level.FirstOrDefault(n => n.Owner.QualifiedName == owner.QualifiedName);
                    if (node == null)
                    {
                        node = new Node { Owner = owner };
                        level.Add(node);
                    }
                    level = node.Nested;
                }
                node!.Fields.Add((fields[i], i));
            }

            var text = new StringBuilder();
            text.Append("// <auto-generated/> by ZeroCSharp.ThreadStatics (sdk/ZeroCSharp.ThreadStatics) for dotnet/ZeroCompat/Fibers.cs\n");
            text.Append("#nullable disable\n#pragma warning disable\n\n");
            text.Append("static partial class Fiber\n{\n    static partial class ThreadStatics\n    {\n");
            text.Append($"        public static partial int Count => {fields.Count};\n\n");
            for (int i = 0; i < fields.Count; i++)
                if (fields[i].Accessor is string owner)
                    text.Append($"        [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.StaticField, Name = \"{fields[i].RawName}\")]\n"
                        + $"        static unsafe extern ref {fields[i].Type} Field{i}([global::System.Runtime.CompilerServices.UnsafeAccessorType(\"{owner}\")] object owner);\n\n");
            foreach (bool save in new[] { true, false })
            {
                text.Append($"        public static partial void {(save ? "Save" : "Restore")}(object[] objects, long[] numbers)\n        {{\n");
                foreach (Node root in roots)
                    text.Append($"            {root.Owner.QualifiedName}.{MethodName}({(save ? "true" : "false")}, objects, numbers);\n");
                bool any = false;
                for (int i = 0; i < fields.Count; i++)
                    if (fields[i].Accessor != null)
                    {
                        if (!any)
                            text.Append("            // SAFETY: copies each field's value; nothing is read through a pointer.\n            unchecked\n            {\n            unsafe\n            {\n");
                        any = true;
                        string at = $"Field{i}(null)";
                        text.Append($"                {(save ? SaveStatement(fields[i], i, at) : RestoreStatement(fields[i], i, at))}\n");
                    }
                if (any)
                    text.Append("            }\n            }\n");
                text.Append("        }\n");
            }
            text.Append("    }\n}\n");

            foreach (Node root in roots)
            {
                text.Append('\n');
                string indent = "";
                if (root.Owner.Namespace.Length > 0)
                {
                    text.Append($"namespace {root.Owner.Namespace}\n{{\n");
                    indent = "    ";
                }
                WriteNode(text, root, indent);
                if (root.Owner.Namespace.Length > 0)
                    text.Append("}\n");
            }
            return text.ToString();
        }

        static void WriteNode(StringBuilder text, Node node, string indent)
        {
            Owner owner = node.Owner;
            text.Append($"{indent}{(owner.IsStatic ? "static " : "")}{owner.Modifiers}partial {owner.Keyword} {owner.Name}\n{indent}{{\n");
            string i2 = indent + "    ", i3 = i2 + "    ", i4 = i3 + "    ";
            text.Append($"{i2}internal static void {MethodName}(bool save, object[] objects, long[] numbers)\n{i2}{{\n");
            // unsafe: a field may be declared `unsafe` (a pointer it promises
            // things about), and reading it then needs an unsafe context. The
            // block only copies the field's value, never reads through it.
            text.Append($"{i3}// SAFETY: copies each field's value; nothing is read through a pointer.\n");
            text.Append($"{i3}unchecked\n{i3}{{\n{i3}unsafe\n{i3}{{\n");
            text.Append($"{i4}if (save)\n{i4}{{\n");
            // Each field named with its type: a field called `save`, `objects`
            // or `numbers` would otherwise be the method's parameter.
            foreach ((Field field, int index) in node.Fields)
                text.Append($"{i4}    {SaveStatement(field, index, owner.QualifiedName + "." + field.Name)}\n");
            text.Append($"{i4}}}\n{i4}else\n{i4}{{\n");
            foreach ((Field field, int index) in node.Fields)
                text.Append($"{i4}    {RestoreStatement(field, index, owner.QualifiedName + "." + field.Name)}\n");
            text.Append($"{i4}}}\n{i3}}}\n{i3}}}\n");
            foreach (Node nested in node.Nested)
                text.Append($"{i3}{nested.Owner.QualifiedName}.{MethodName}(save, objects, numbers);\n");
            text.Append($"{i2}}}\n");
            foreach (Node nested in node.Nested)
            {
                text.Append('\n');
                WriteNode(text, nested, i2);
            }
            text.Append($"{indent}}}\n");
        }

        static string SaveStatement(Field f, int i, string x) => f.Kind switch
        {
            Kind.Reference => $"objects[{i}] = {x};",
            Kind.Boolean => $"numbers[{i}] = {x} ? 1L : 0L;",
            Kind.Pointer => $"numbers[{i}] = (long)(nint){x};",
            Kind.Single => $"numbers[{i}] = global::System.BitConverter.SingleToInt32Bits({x});",
            Kind.Double => $"numbers[{i}] = global::System.BitConverter.DoubleToInt64Bits({x});",
            _ => $"numbers[{i}] = (long){x};",
        };

        static string RestoreStatement(Field f, int i, string x) => f.Kind switch
        {
            Kind.Reference => $"{x} = ({f.Type})objects[{i}];",
            Kind.Boolean => $"{x} = numbers[{i}] != 0;",
            Kind.Pointer => $"{x} = ({f.Type})(nint)numbers[{i}];",
            Kind.Single => $"{x} = global::System.BitConverter.Int32BitsToSingle((int)numbers[{i}]);",
            Kind.Double => $"{x} = global::System.BitConverter.Int64BitsToDouble(numbers[{i}]);",
            _ => $"{x} = ({f.Type})numbers[{i}];",
        };
    }

    // An array compared by its items, so the generator's steps are cached.
    readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>, IEnumerable<T> where T : IEquatable<T>
    {
        readonly T[] _items;
        public EquatableArray(T[] items) => _items = items;
        public bool Equals(EquatableArray<T> other) => _items.AsSpan().SequenceEqual(other._items.AsSpan());
        public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);
        public override int GetHashCode()
        {
            int hash = 17;
            foreach (T item in _items)
                hash = hash * 31 + item.GetHashCode();
            return hash;
        }
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _items.GetEnumerator();
    }
}

namespace System.Runtime.CompilerServices
{
    static class IsExternalInit { }
}
