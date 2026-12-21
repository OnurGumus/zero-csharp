// The trimmed core has no runtime reflection or multicast thunks. Generate
// the tables and call sites for closed types actually used by C# code.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ZeroCSharp.Shapes;

[Generator(LanguageNames.CSharp)]
public sealed class InvocationGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var uses = context.SyntaxProvider.CreateSyntaxProvider(
            static (n, _) => n is EventFieldDeclarationSyntax ||
                n is AssignmentExpressionSyntax a && (a.IsKind(SyntaxKind.AddAssignmentExpression) ||
                    a.IsKind(SyntaxKind.SubtractAssignmentExpression)) ||
                n is BinaryExpressionSyntax b && (b.IsKind(SyntaxKind.AddExpression) ||
                    b.IsKind(SyntaxKind.SubtractExpression)) ||
                n is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax m } &&
                    (m.Expression.ToString() is "Enum" or "System.Enum" or "Delegate" or "System.Delegate" ||
                     m.Name.Identifier.ValueText == "ToString"),
            static (c, _) => Targets(c)).Where(static a => a.Length > 0);
        context.RegisterSourceOutput(uses.Collect(), static (spc, lists) =>
        {
            var classes = new StringBuilder();
            var init = new StringBuilder();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var type in lists.SelectMany(a => a))
            {
                string name = Display(type);
                if (!seen.Add(name)) continue;
                if (type.TypeKind == TypeKind.Enum) EnumTable(init, type, name);
                else Invoker(classes, init, type, name, "Calls" + seen.Count);
            }
            if (init.Length == 0) return;
            spc.AddSource("ZeroInvocations.g.cs", "#nullable disable\nnamespace Zero.Generated {\n" +
                "internal static class Invocations {\n" + classes +
                "[global::System.Runtime.CompilerServices.ModuleInitializer]\n" +
                "internal static void Register() {\n" + init + "}\n}\n}\n");
        });
    }

    static string Display(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    static bool Closed(ITypeSymbol type) => type is IArrayTypeSymbol array ? Closed(array.ElementType) :
        type is INamedTypeSymbol named && !named.IsUnboundGenericType && named.TypeArguments.All(Closed) &&
        (named.ContainingType == null || Closed(named.ContainingType));

    static INamedTypeSymbol[] Targets(GeneratorSyntaxContext context)
    {
        var model = context.SemanticModel;
        // Skip the real BCL and the library trees passed to zero-generate.
        if (model.Compilation.GetSpecialType(SpecialType.System_Enum).GetMembers("RegisterNames").Length == 0 ||
            context.Node.SyntaxTree.FilePath.StartsWith("zerocore/", StringComparison.Ordinal) ||
            context.Node.SyntaxTree.FilePath.StartsWith("lib/", StringComparison.Ordinal))
            return Array.Empty<INamedTypeSymbol>();
        var targets = new List<INamedTypeSymbol>();
        void Add(ITypeSymbol? type, TypeKind kind)
        {
            if (type is INamedTypeSymbol t && t.TypeKind == kind && Closed(t) &&
                model.Compilation.IsSymbolAccessibleWithin(t, model.Compilation.Assembly))
                targets.Add(t);
        }
        switch (context.Node)
        {
            case EventFieldDeclarationSyntax e:
                Add(model.GetTypeInfo(e.Declaration.Type).Type, TypeKind.Delegate);
                break;
            case AssignmentExpressionSyntax a:
                Add(model.GetTypeInfo(a.Left).Type, TypeKind.Delegate);
                break;
            case BinaryExpressionSyntax b:
                Add(model.GetTypeInfo(b).Type, TypeKind.Delegate);
                break;
            case InvocationExpressionSyntax call when call.Expression is MemberAccessExpressionSyntax m:
                if (m.Name.Identifier.ValueText == "ToString")
                    Add(model.GetTypeInfo(m.Expression).Type, TypeKind.Enum);
                else if (model.GetSymbolInfo(call).Symbol is IMethodSymbol method)
                {
                    if (method.ContainingType.SpecialType == SpecialType.System_Enum)
                        foreach (var arg in method.TypeArguments) Add(arg, TypeKind.Enum);
                    if (method.ContainingType.SpecialType == SpecialType.System_Delegate)
                        foreach (var arg in call.ArgumentList.Arguments)
                            Add(model.GetTypeInfo(arg.Expression).Type, TypeKind.Delegate);
                }
                break;
        }
        return targets.ToArray();
    }

    static void EnumTable(StringBuilder init, INamedTypeSymbol type, string name)
    {
        var fields = type.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue)
            .Select(f => (f.Name, Bits: EnumConstant.Bits(f.ConstantValue))).OrderBy(f => f.Bits).ToArray();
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
