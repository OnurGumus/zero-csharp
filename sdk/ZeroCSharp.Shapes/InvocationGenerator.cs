// The trimmed core has no runtime reflection or multicast thunks. Generate
// the tables and call sites for closed types actually used by C# code.
// An enum without a table prints its number, so a place this misses is a
// silent difference from .NET.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ZeroCSharp.Shapes;

[Generator(LanguageNames.CSharp)]
public sealed class InvocationGenerator : IIncrementalGenerator
{
    static readonly DiagnosticDescriptor Hidden = new(
        "ZERO038", "Type can't be registered",
        "'{0}' is private or file-local, so the generated table can't name it: {1}. Make it internal.",
        "ZeroCSharp", DiagnosticSeverity.Warning, isEnabledByDefault: true);

    // A type to register, or one that can't be, with the place that needs it.
    readonly struct Use(INamedTypeSymbol type, Location? hidden)
    {
        internal readonly INamedTypeSymbol Type = type;
        internal readonly Location? Hidden = hidden;
    }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // Look at every place that can turn an enum into text, whatever the
        // spelling. Generated code has no say in it, so names must not depend
        // on whether another file happens to call ToString.
        var uses = context.SyntaxProvider.CreateSyntaxProvider(
            static (n, _) => n is EventFieldDeclarationSyntax or InterpolationSyntax or RecordDeclarationSyntax or
                BaseTypeSyntax or PatternSyntax or SpreadElementSyntax or ForEachStatementSyntax or
                ExpressionSyntax and not (LiteralExpressionSyntax or PredefinedTypeSyntax),
            static (c, _) => Targets(c)).Where(static a => a.Length > 0);
        context.RegisterSourceOutput(uses.Collect(), static (spc, lists) =>
        {
            var classes = new StringBuilder();
            var init = new StringBuilder();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var use in lists.SelectMany(a => a))
            {
                var type = use.Type;
                string name = Display(type);
                // A file-local type can share its name with one to register.
                if (!seen.Add(use.Hidden == null ? name : "hidden " + name)) continue;
                if (use.Hidden != null)
                    spc.ReportDiagnostic(Diagnostic.Create(Hidden, use.Hidden, type.ToDisplayString(),
                        type.TypeKind == TypeKind.Enum ? "its values print as numbers, and Enum.Parse and GetNames fail"
                            : "combining two handlers fails"));
                else if (type.TypeKind == TypeKind.Enum) EnumTable(init, type, name);
                else Invoker(classes, init, type, name, "Calls" + seen.Count);
            }
            if (init.Length == 0) return;
            // The C64, the X16 and the microcontrollers never run it, but would
            // carry it: 5 KB for one enum on a Cortex-M4. build.sh defines the
            // symbol for them; for an SDK project, zero-bitcode leaves it out
            // (ModuleInitializers.cs), as its IL is compiled once for all targets.
            spc.AddSource("ZeroInvocations.g.cs", "#if !NO_MODULE_INITIALIZERS\n#nullable disable\n#pragma warning disable\nnamespace Zero.Generated {\n" +
                // In obsolete code, a type that is obsolete as an error is allowed.
                "[global::System.Obsolete]\ninternal static class Invocations {\n" + classes +
                "[global::System.Runtime.CompilerServices.ModuleInitializer]\n" +
                "internal static void Register() {\n" + init + "}\n}\n}\n#endif\n");
        });
    }

    static string Display(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    static bool Closed(ITypeSymbol type) => type is IArrayTypeSymbol array ? Closed(array.ElementType) :
        type is INamedTypeSymbol named && !named.IsUnboundGenericType && named.TypeArguments.All(Closed) &&
        (named.ContainingType == null || Closed(named.ContainingType));

    static bool FromLibrary(SyntaxTree tree) =>
        tree.FilePath.StartsWith("zerocore/", StringComparison.Ordinal) ||
        tree.FilePath.StartsWith("lib/", StringComparison.Ordinal);

    static bool FromProgram(ISymbol symbol) =>
        symbol.DeclaringSyntaxReferences.Any(r => !FromLibrary(r.SyntaxTree));

    static Use[] Targets(GeneratorSyntaxContext context)
    {
        var model = context.SemanticModel;
        // Skip the real BCL and the library trees passed to zero-generate.
        if (model.Compilation.GetSpecialType(SpecialType.System_Enum).GetMembers("RegisterNames").Length == 0 ||
            FromLibrary(context.Node.SyntaxTree))
            return Array.Empty<Use>();
        var targets = new List<Use>();
        void Add(ITypeSymbol? type, TypeKind kind, bool certain = true)
        {
            var found = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            // A union printed directly shows no case: it has no ToString.
            Printed(type, found, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default), certain ? null : new List<ITypeSymbol>());
            foreach (var t in found)
                if (t.TypeKind != kind || !Closed(t)) continue;
                else if (model.Compilation.IsSymbolAccessibleWithin(t, model.Compilation.Assembly) && Nameable(t))
                    targets.Add(new Use(t, null));
                else if (certain)
                    targets.Add(new Use(t, context.Node.GetLocation()));
        }
        void Text(ExpressionSyntax? e, bool certain = true)
        {
            if (e != null) Add(model.GetTypeInfo(e).Type, TypeKind.Enum, certain);
        }
        // As an object, a value can be formatted anywhere, and as a Delegate,
        // a delegate can be combined.
        void Converted(SyntaxNode node)
        {
            bool certain = node.Parent switch
            {
                ArgumentSyntax argument => Prints(model, argument),
                BinaryExpressionSyntax sum => sum.IsKind(SyntaxKind.AddExpression),
                _ => false
            };
            if (BoxedType(model, node) is { } type) Add(type, TypeKind.Enum, certain);
            if (CombinedType(model, node) is { } handler) Add(handler, TypeKind.Delegate, certain: false);
        }
        // Generic code of the program's own can format or combine its T. In a
        // program that logs, it can also log a list of them, wherever it made it.
        bool logs = model.Compilation.GetTypeByMetadataName(LogMethods) != null;
        void Generic(ISymbol code, ImmutableArray<ITypeSymbol> arguments)
        {
            for (int i = 0; i < arguments.Length; i++)
            {
                if (logs)
                {
                    Add(arguments[i], TypeKind.Enum, certain: false);
                    Add(Item(arguments[i]), TypeKind.Enum, certain: false);
                    // One that surely reaches a message is worth a warning if it's hidden.
                    if ((NeedsTable(arguments[i]) || Item(arguments[i]) is { } item && NeedsTable(item)) &&
                        LogsText(model.Compilation, code, i, new HashSet<ISymbol>(SymbolEqualityComparer.Default)))
                    {
                        Add(arguments[i], TypeKind.Enum);
                        Add(Item(arguments[i]), TypeKind.Enum);
                    }
                }
                if (!NeedsTable(arguments[i]) || !UsesText(model.Compilation, code, i, new HashSet<ISymbol>(SymbolEqualityComparer.Default)))
                    continue;
                Add(arguments[i], TypeKind.Enum, certain: false);
                Add(arguments[i], TypeKind.Delegate, certain: false);
            }
        }
        // A log message shows an array or a list as its items. (A program can
        // also pass one on in ways that aren't followed: see the end.)
        void Logged(IMethodSymbol method, SeparatedSyntaxList<ArgumentSyntax> arguments)
        {
            foreach (var type in method.TypeArguments)
            {
                Add(type, TypeKind.Enum);
                Add(Item(type), TypeKind.Enum);
            }
            if (method.Parameters.FirstOrDefault(p => p.Type is IArrayTypeSymbol) is not { } values) return;
            foreach (var argument in arguments.Skip(values.Ordinal))
                Add(Item(model.GetTypeInfo(argument.Expression).Type), TypeKind.Enum);
        }
        void GenericType(INamedTypeSymbol? type)
        {
            for (; type != null; type = type.ContainingType) Generic(type, type.TypeArguments);
        }
        switch (context.Node)
        {
            case EventFieldDeclarationSyntax e:
                Add(model.GetTypeInfo(e.Declaration.Type).Type, TypeKind.Delegate);
                break;
            case AssignmentExpressionSyntax a:
                if (a.IsKind(SyntaxKind.AddAssignmentExpression) || a.IsKind(SyntaxKind.SubtractAssignmentExpression))
                    Add(model.GetTypeInfo(a.Left).Type, TypeKind.Delegate);
                break;
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression) || b.IsKind(SyntaxKind.SubtractExpression):
                Add(model.GetTypeInfo(b).Type, TypeKind.Delegate);
                break;
            case InterpolationSyntax hole:
                Text(hole.Expression);
                break;
            case IdentifierNameSyntax name when UnionValue(model, name) is { } union:
                Add(union, TypeKind.Enum, certain: false);
                break;
            case BaseTypeSyntax parent when model.GetTypeInfo(parent.Type).Type is INamedTypeSymbol type:
                GenericType(type);
                break;
            // The compiler's own ToString is virtual in a class, so any use of
            // the record can reach it. A record struct counts where it's printed.
            case RecordDeclarationSyntax record when
                model.GetDeclaredSymbol(record) is INamedTypeSymbol { IsValueType: false } type:
                foreach (var member in PrintedMembers(type)) Add(member, TypeKind.Enum, certain: false);
                break;
            case InvocationExpressionSyntax call when model.GetSymbolInfo(call).Symbol is IMethodSymbol method:
                if (method.Name == "ToString")
                    Text(call.Expression switch
                    {
                        MemberAccessExpressionSyntax m => m.Expression,
                        MemberBindingExpressionSyntax => call.FirstAncestorOrSelf<ConditionalAccessExpressionSyntax>()?.Expression,
                        _ => null
                    });
                if (method.ContainingType.SpecialType == SpecialType.System_Enum)
                    foreach (var arg in method.TypeArguments) Add(arg, TypeKind.Enum);
                else if (method.ContainingType.SpecialType == SpecialType.System_Delegate)
                {
                    foreach (var arg in call.ArgumentList.Arguments)
                        Add(Element(model.GetTypeInfo(arg.Expression).Type), TypeKind.Delegate);
                }
                else
                {
                    if (Logs(method)) Logged(method, call.ArgumentList.Arguments);
                    else Generic(method, method.TypeArguments);
                    GenericType(method.ContainingType);
                }
                break;
            case BaseObjectCreationExpressionSyntax creation when model.GetTypeInfo(creation).Type is INamedTypeSymbol type:
                GenericType(type);
                break;
        }
        Converted(context.Node);
        if (logs && context.Node is ExpressionSyntax any)
            Add(Item(model.GetTypeInfo(any).Type), TypeKind.Enum, certain: false);
        GenericType(UnionOf(model, context.Node));
        return targets.ToArray();
    }

    // What a record's own ToString prints.
    static IEnumerable<ITypeSymbol> PrintedMembers(INamedTypeSymbol record) => record.GetMembers()
        .Where(m => m is { IsStatic: false, DeclaredAccessibility: Accessibility.Public })
        .Select(m => m switch { IPropertySymbol { IsIndexer: false } p => p.Type, IFieldSymbol f => f.Type, _ => null })
        .OfType<ITypeSymbol>();

    // The enums and delegates in a value's text: its own type, an enum?'s
    // value, the items of a tuple, a pair or a record struct, and what a
    // union's Value can be. (The compiler's own unions box a case where no
    // code shows it.)
    static void Printed(ITypeSymbol? type, HashSet<INamedTypeSymbol> found, HashSet<ITypeSymbol> seen,
        List<ITypeSymbol>? unions)
    {
        if (type is not INamedTypeSymbol t || !seen.Add(t)) return;
        if (t.TypeKind is TypeKind.Enum or TypeKind.Delegate) found.Add(t);
        else if (t.IsValueType)
        {
            foreach (var argument in t.TypeArguments) Printed(argument, found, seen, unions);
            if (t.IsRecord) foreach (var member in PrintedMembers(t)) Printed(member, found, seen, unions);
            // unions has the ones this is a case of (null: don't look at
            // cases). One can hold a larger one of its own kind, such as
            // union Nest<T>(T, Nest<T[]>), without end.
            if (unions == null || !Union(t) ||
                unions.Count(u => SymbolEqualityComparer.Default.Equals(u, t.OriginalDefinition)) == 5) return;
            unions.Add(t.OriginalDefinition);
            foreach (var constructor in t.InstanceConstructors)
                if (constructor.Parameters.Length == 1) Printed(constructor.Parameters[0].Type, found, seen, unions);
            unions.RemoveAt(unions.Count - 1);
        }
    }

    static bool NeedsTable(ITypeSymbol type)
    {
        var found = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        Printed(type, found, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default), new List<ITypeSymbol>());
        return found.Count > 0;
    }

    static bool Mentions(ITypeSymbol? type, ITypeSymbol parameter) => type != null &&
        (SymbolEqualityComparer.Default.Equals(type.WithNullableAnnotation(NullableAnnotation.None), parameter) ||
         type is INamedTypeSymbol { IsValueType: true } t && Arguments(t).Any(a => Mentions(a, parameter)));

    // A type's own type arguments and those of the types it's declared in.
    static IEnumerable<ITypeSymbol> Arguments(INamedTypeSymbol type) =>
        type.ContainingType == null ? type.TypeArguments : type.TypeArguments.Concat(Arguments(type.ContainingType));

    // The union an expression gives. However it was made, only through one
    // of these can code read it.
    static INamedTypeSymbol? UnionOf(SemanticModel model, SyntaxNode node)
    {
        var type = node is ExpressionSyntax e ? model.GetTypeInfo(e).Type : null;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } maybe)
            type = maybe.TypeArguments[0];
        return type is INamedTypeSymbol t && Union(t) ? t : null;
    }

    // Whether a generic method or type can turn a value of its type parameter
    // into text, or combine two, itself or through other generic code. A
    // method that only passes values on (T Same<T>(T x) => x) needs no names,
    // and they take several KB of a C64 program.
    static bool UsesText(Compilation compilation, ISymbol code, int index, HashSet<ISymbol> seen)
    {
        if (code is IMethodSymbol { ReducedFrom: { } extension }) code = extension;
        code = code.OriginalDefinition;
        if (code is IMethodSymbol printer && Prints(printer)) return true;
        if (!FromProgram(code)) return false;
        var parameters = code is IMethodSymbol m ? m.TypeParameters : ((INamedTypeSymbol)code).TypeParameters;
        if (index >= parameters.Length || !seen.Add(parameters[index])) return false;
        var parameter = parameters[index];
        // The compiler's own ToString has no syntax to find.
        if (code is INamedTypeSymbol { IsRecord: true, IsValueType: false } record &&
            PrintedMembers(record).Any(t => Mentions(t, parameter)))
            return true;
        bool Any(ISymbol inner, ImmutableArray<ITypeSymbol> arguments)
        {
            for (int i = 0; i < arguments.Length; i++)
                if (Mentions(arguments[i], parameter) && UsesText(compilation, inner, i, seen)) return true;
            return false;
        }
        bool AnyType(INamedTypeSymbol? type)
        {
            for (; type != null; type = type.ContainingType)
                if (Any(type, type.TypeArguments)) return true;
            return false;
        }
        foreach (var reference in code.DeclaringSyntaxReferences)
        {
            if (FromLibrary(reference.SyntaxTree)) continue;
#pragma warning disable RS1030 // the generic code can be in another file
            var model = compilation.GetSemanticModel(reference.SyntaxTree);
#pragma warning restore RS1030
            foreach (var node in reference.GetSyntax().DescendantNodes())
            {
                if (node is InterpolationSyntax hole && Mentions(model.GetTypeInfo(hole.Expression).Type, parameter))
                    return true;
                if (node is BaseObjectCreationExpressionSyntax made && model.GetTypeInfo(made).Type is INamedTypeSymbol type &&
                    AnyType(type)) return true;
                if (node is InvocationExpressionSyntax call && model.GetSymbolInfo(call).Symbol is IMethodSymbol method)
                {
                    var receiver = call.Expression switch
                    {
                        MemberAccessExpressionSyntax access => access.Expression,
                        MemberBindingExpressionSyntax =>
                            call.FirstAncestorOrSelf<ConditionalAccessExpressionSyntax>()?.Expression,
                        _ => null
                    };
                    if (method.Name == "ToString" && receiver != null && Mentions(model.GetTypeInfo(receiver).Type, parameter))
                        return true;
                    if (method.ContainingType.SpecialType == SpecialType.System_Enum &&
                        method.TypeArguments.Any(a => Mentions(a, parameter))) return true;
                    if (Any(method, method.TypeArguments) ||
                        AnyType(method.ContainingType)) return true;
                }
                if (node is BaseTypeSyntax parent && model.GetTypeInfo(parent.Type).Type is INamedTypeSymbol above &&
                    AnyType(above)) return true;
                if (AnyType(UnionOf(model, node))) return true;
                // Read through IUnion, it can be any union's.
                if (node is IdentifierNameSyntax name && UnionValue(model, name) is { } union &&
                    (!union.IsValueType || Mentions(union, parameter))) return true;
                if (Mentions(BoxedType(model, node), parameter) || Mentions(CombinedType(model, node), parameter))
                    return true;
            }
        }
        return false;
    }

    // Whether generic code hands its parameter to a log message, itself or
    // through other generic code of the program: as a T, a T[] or a List<T>.
    static bool LogsText(Compilation compilation, ISymbol code, int index, HashSet<ISymbol> seen)
    {
        if (code is IMethodSymbol { ReducedFrom: { } extension }) code = extension;
        code = code.OriginalDefinition;
        if (code is IMethodSymbol log && Logs(log)) return true;
        if (!FromProgram(code)) return false;
        var parameters = code is IMethodSymbol m ? m.TypeParameters : ((INamedTypeSymbol)code).TypeParameters;
        if (index >= parameters.Length || !seen.Add(parameters[index])) return false;
        var parameter = parameters[index];
        bool Shown(ITypeSymbol? type) => Mentions(type, parameter) || Mentions(Item(type), parameter);
        bool Any(ISymbol inner, ImmutableArray<ITypeSymbol> arguments)
        {
            for (int i = 0; i < arguments.Length; i++)
                if (Shown(arguments[i]) && LogsText(compilation, inner, i, seen)) return true;
            return false;
        }
        foreach (var reference in code.DeclaringSyntaxReferences)
        {
            if (FromLibrary(reference.SyntaxTree)) continue;
#pragma warning disable RS1030 // the generic code can be in another file
            var model = compilation.GetSemanticModel(reference.SyntaxTree);
#pragma warning restore RS1030
            foreach (var call in reference.GetSyntax().DescendantNodes().OfType<InvocationExpressionSyntax>())
                if (model.GetSymbolInfo(call).Symbol is IMethodSymbol method &&
                    (Any(method, method.TypeArguments) || Any(method.ContainingType, method.ContainingType.TypeArguments) ||
                     Logs(method) && call.ArgumentList.Arguments.Any(a => Shown(model.GetTypeInfo(a.Expression).Type))))
                    return true;
        }
        return false;
    }

    // The value type a node has before the compiler makes an object of it,
    // wherever it stands: an argument, a lambda's body, a yield, an arm of a
    // switch. Null if it isn't boxed.
    static ITypeSymbol? BoxedType(SemanticModel model, SyntaxNode node) =>
        // Every union has a Value that boxes. It counts where it's read.
        node.FirstAncestorOrSelf<PropertyDeclarationSyntax>() is { Identifier.ValueText: "Value" } property &&
            model.GetDeclaredSymbol(property) is { } value && Union(value.ContainingType) ? null :
        Widened(model, node, static t => t.TypeKind == TypeKind.Interface || t.SpecialType is
            SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum)
            is { IsReferenceType: false } type ? type : null;

    const string IUnion = "System.Runtime.CompilerServices.IUnion";

    static bool Union(ITypeSymbol type) => type.IsValueType && type.AllInterfaces.Any(i => i.ToDisplayString() == IUnion);

    // The union, or IUnion, whose Value a name reads: u.Value, u?.Value,
    // { Value: var v }, or Value in the union's own code.
    static INamedTypeSymbol? UnionValue(SemanticModel model, IdentifierNameSyntax name) =>
        name.Identifier.ValueText == "Value" && model.GetSymbolInfo(name).Symbol is IPropertySymbol { ContainingType: { } type } &&
        (Union(type) || type.ToDisplayString() == IUnion) ? type : null;

    // The delegate type, or the type parameter, of a node that becomes a
    // plain Delegate. Delegate.Combine takes only those.
    static ITypeSymbol? CombinedType(SemanticModel model, SyntaxNode node) =>
        Element(Widened(model, node, static t => Element(t)!.SpecialType is
            SpecialType.System_Delegate or SpecialType.System_MulticastDelegate));

    // Delegate.Combine also takes an array or a span of them.
    static ITypeSymbol? Element(ITypeSymbol? type) => type switch
    {
        IArrayTypeSymbol array => array.ElementType,
        INamedTypeSymbol { IsValueType: true, Name: "Span" or "ReadOnlySpan", TypeArguments.Length: 1 } span =>
            span.TypeArguments[0],
        _ => type
    };

    // What a loop over a collection gives. As in C#, a GetEnumerator is
    // enough. (Roslyn's spread operation says it too, but 4.8 has none.)
    static ITypeSymbol? Item(ITypeSymbol? type)
    {
        if (type is IArrayTypeSymbol array) return array.ElementType;
        if (type is ITypeParameterSymbol parameter)
            return parameter.ConstraintTypes.Select(Item).FirstOrDefault(t => t != null);
        ITypeSymbol? item = null;
        for (var t = type; t != null && item == null; t = t.BaseType)
            foreach (var method in t.GetMembers("GetEnumerator").OfType<IMethodSymbol>())
                if (method is { IsStatic: false, Parameters.Length: 0, DeclaredAccessibility: Accessibility.Public })
                    for (var e = method.ReturnType; e != null && item == null; e = e.BaseType)
                        item = e.GetMembers("Current").OfType<IPropertySymbol>().FirstOrDefault()?.Type;
        // A plain IEnumerator gives objects, boxed where no code shows it.
        return item is { SpecialType: not SpecialType.System_Object } ? item : type?.AllInterfaces.FirstOrDefault(i =>
            i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)?.TypeArguments[0] ?? item;
    }

    // The type a node has before it's converted to one of the wide types.
    static ITypeSymbol? Widened(SemanticModel model, SyntaxNode node, Func<ITypeSymbol, bool> wide)
    {
        ITypeSymbol? Narrow(ITypeSymbol? from, ITypeSymbol? to) =>
            from != null && to != null && wide(to) && !wide(from) ? from : null;
        switch (node)
        {
            case ForEachStatementSyntax loop:
                return Narrow(model.GetForEachStatementInfo(loop).ElementType, model.GetDeclaredSymbol(loop)?.Type);
            case SpreadElementSyntax { Parent: CollectionExpressionSyntax list } spread:
                return Narrow(Item(model.GetTypeInfo(spread.Expression).Type), Item(model.GetTypeInfo(list).ConvertedType));
            // Its type is what it's given, and its converted type what it matches.
            case DeclarationPatternSyntax or RecursivePatternSyntax { Designation: not null }:
                var pattern = model.GetTypeInfo(node);
                return Narrow(pattern.Type, pattern.ConvertedType);
            case ExpressionSyntax e:
                var info = model.GetTypeInfo(e);
                // The operand of (object)x, x as object and x ?? "none" keeps
                // its own type.
                return Narrow(info.Type, info.ConvertedType) ?? Narrow(e switch
                {
                    CastExpressionSyntax cast => model.GetTypeInfo(cast.Expression).Type,
                    BinaryExpressionSyntax two when two.IsKind(SyntaxKind.CoalesceExpression) ||
                        two.IsKind(SyntaxKind.AsExpression) => model.GetTypeInfo(two.Left).Type,
                    _ => null
                }, info.Type);
            default:
                return null;
        }
    }

    // Whether the generated file can name every part of a type: no file-local
    // or anonymous one, such as Action<Local> or the type of (ref int x) => {}.
    static bool Nameable(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => Nameable(array.ElementType),
        INamedTypeSymbol t => !t.IsFileLocal && !t.IsAnonymousType && (t.IsTupleType || t.CanBeReferencedByName) &&
            t.TypeArguments.All(Nameable) && (t.ContainingType == null || Nameable(t.ContainingType)),
        _ => true
    };

    static bool Prints(IMethodSymbol method) =>
        method.ContainingType.ToDisplayString() is "System.Console" or "string" or "System.Text.StringBuilder" or "Out" or LogMethods;

    const string LogMethods = "Microsoft.Extensions.Logging.LoggerExtensions";

    static bool Logs(IMethodSymbol method) => method.ContainingType.ToDisplayString() == LogMethods;

    static bool Prints(SemanticModel model, ArgumentSyntax argument) =>
        argument.Parent?.Parent is InvocationExpressionSyntax call &&
        model.GetSymbolInfo(call).Symbol is IMethodSymbol method && Prints(method);

    static void EnumTable(StringBuilder init, INamedTypeSymbol type, string name)
    {
        var fields = EnumConstant.InOrder(type.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue)
            .Select(f => (f.Name, Bits: EnumConstant.Bits(f.ConstantValue))).ToArray());
        bool flags = type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.FlagsAttribute");
        init.Append("global::System.Enum.RegisterNames<").Append(name).Append(">(new string[] {")
            .Append(string.Join(",", fields.Select(f => SymbolDisplay.FormatLiteral(f.Name, true))))
            .Append("}, new ulong[] {").Append(string.Join(",", fields.Select(f => f.Bits + "UL")))
            .Append("}, ").Append(flags ? "true" : "false").AppendLine(");");
    }

    static string Modifier(RefKind kind, bool declaration) => kind switch
    {
        RefKind.Ref => "ref ",
        RefKind.Out => "out ",
        RefKind.In => "in ",
        RefKind.RefReadOnlyParameter => declaration ? "ref readonly " : "in ",
        _ => ""
    };

    static string Parameter(IParameterSymbol p, int index)
    {
        string scope = p.ScopedKind != ScopedKind.None && p.RefKind != RefKind.Out ? "scoped " : "";
        return scope + Modifier(p.RefKind, declaration: true) + Display(p.Type) + " p" + index;
    }

    static void Invoker(StringBuilder classes, StringBuilder init, INamedTypeSymbol type, string name, string id)
    {
        var method = type.DelegateInvokeMethod;
        if (method == null || method.ReturnsByRef || method.ReturnsByRefReadonly ||
            method.Parameters.Any(p => p.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer) ||
            method.ReturnType.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer) return;
        string parameters = string.Join(", ", method.Parameters.Select(Parameter));
        // An explicit 'in' keeps the original address, even when it aliases a
        // writable parameter. The final call also assigns every out parameter.
        string args = string.Join(", ", method.Parameters.Select((p, i) =>
            Modifier(p.RefKind, declaration: false) + "p" + i));
        classes.Append("private sealed class ").Append(id).AppendLine(" : global::System.Delegate.Invocation {")
            .Append("internal ").Append(id).AppendLine("(global::System.Delegate[] items) : base(items) {}")
            .Append("internal ").Append(Display(method.ReturnType)).Append(" Invoke(").Append(parameters)
            .AppendLine(") { int i = 0;")
            .Append("for (; i < Items.Length - 1; i++) ((").Append(name).Append(")Items[i])(").Append(args).AppendLine(");")
            .Append(method.ReturnsVoid ? "" : "return ").Append("((").Append(name).Append(")Items[i])(")
            .Append(args).AppendLine("); } }");
        init.Append("global::System.Delegate.RegisterInvocation<").Append(name).Append(">(items => new ")
            .Append(name).Append("(new ").Append(id).AppendLine("(items).Invoke));");
    }
}
