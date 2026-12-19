using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace ZeroCSharp.Layouts;

// Only the zero build sees these copies. Let Roslyn bind aliases, constants,
// nameof, nested types and conditional compilation before changing anything.
internal sealed class Rewrite(SemanticModel model, List<string> unsupported) : CSharpSyntaxRewriter
{
    const string Interop = "global::System.Runtime.InteropServices.";
    readonly Layout ilp32 = new(4, 4), lp64 = new(8, 8), llp64 = new(8, 4);

    public override SyntaxNode? VisitStructDeclaration(StructDeclarationSyntax node)
    {
        if (node.AttributeLists.Count == 0 || model.GetDeclaredSymbol(node) is not { } type)
            return base.VisitStructDeclaration(node);
        var extended = Layout.Attribute(type, "ExtendedLayout");
        if (extended?.ApplicationSyntaxReference?.GetSyntax() is not AttributeSyntax attribute ||
            attribute.SyntaxTree != node.SyntaxTree || !node.Span.Contains(attribute.Span))
            return base.VisitStructDeclaration(node);

        int kind = Layout.Argument(extended);
        // Sequential is C's field order and alignment for these types.
        // A C union is an explicit struct with every instance field at 0.
        // Leave exotic declarations to ILC, including unused declarations.
        bool supported = kind is 0 or 1 && !type.IsGenericType && type.IsUnmanagedType
            && type.DeclaringSyntaxReferences.Length == 1
            && !type.GetMembers().OfType<IFieldSymbol>().Any(f => !f.IsStatic && f.IsImplicitlyDeclared);
        // Sequential and explicit layout can marshal bool and char
        // differently, even in a nested struct. Only lower fields that
        // pass the same blittability check as Marshal queries.
        if (supported)
        {
            try { ilp32.Field(type); }
            catch (ArgumentException) { supported = false; }
        }
        if (!supported)
        {
            string layout = kind switch { 0 => "CStruct", 1 => "CUnion", _ => kind.ToString() };
            unsupported.Add($"{kind} error ZERO022: {type} has [ExtendedLayout(ExtendedLayoutKind.{layout})]. " +
                "Use a non-generic unmanaged struct with explicit blittable fields in one declaration.");
            return base.VisitStructDeclaration(node);
        }

        // Bind member expressions on the original tree. Rewriting even one
        // call detaches the result and changes its absolute source positions.
        var members = VisitList(node.Members);
        var replacement = ParseAttributeArgumentList($"({Interop}LayoutKind.{(kind == 0 ? "Sequential" : "Explicit")})");
        var result = node.ReplaceNode(attribute, Attribute(ParseName(Interop + "StructLayout"), replacement)
            .WithTriviaFrom(attribute)).WithMembers(members);
        if (kind == 0) return result;
        var offset = AttributeList(SingletonSeparatedList(Attribute(ParseName(Interop + "FieldOffset"), ParseAttributeArgumentList("(0)"))));
        return result.ReplaceNodes(result.Members.OfType<FieldDeclarationSyntax>()
            .Where(f => !f.Modifiers.Any(SyntaxKind.StaticKeyword) && !f.Modifiers.Any(SyntaxKind.ConstKeyword)),
            (f, _) => f.WithoutLeadingTrivia().AddAttributeLists(offset).WithLeadingTrivia(f.GetLeadingTrivia()));
    }

    // .NET 10 ILC (#480): for a constrained call to a generic static
    // interface method the scanner can miss the interface vtable needed
    // by the shared generic dictionary. Give it a type token for the
    // witness itself. Both native backends fold away the impossible
    // branch, so this never constructs a System.Type at run time.
    readonly Dictionary<SyntaxNode, HashSet<string>> witnesses = new();

    // Bind the member itself so a delegate conversion such as
    // Func<T, int> f = W.Measure<int> is covered as well as a call.
    public override SyntaxNode? VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
    {
        if (node.Expression is IdentifierNameSyntax receiver
            && model.GetSymbolInfo(receiver).Symbol is ITypeParameterSymbol
            && model.GetSymbolInfo(node).Symbol is IMethodSymbol
                { IsStatic: true, IsGenericMethod: true,
                  ContainingType: { TypeKind: TypeKind.Interface, IsGenericType: true } } method
            && (method.IsAbstract || method.IsVirtual)
            && node.Ancestors().FirstOrDefault(n => n is BlockSyntax or ArrowExpressionClauseSyntax
                or EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax or VariableDeclaratorSyntax
                    { Parent.Parent: BaseFieldDeclarationSyntax } }) is { } body)
        {
            if (!witnesses.TryGetValue(body, out var types)) witnesses[body] = types = new();
            types.Add(receiver.Identifier.Text);
        }
        return base.VisitMemberAccessExpression(node);
    }

    static string Guard(string type) =>
        $"global::System.IntPtr.Size == 0 && typeof({type}) is null";

    // A field or auto-property initializer can run in a synthesized
    // constructor. Keep its evaluation order and target type, including
    // when the value is a method group. The default arm is unreachable.
    public override SyntaxNode? VisitEqualsValueClause(EqualsValueClauseSyntax node)
    {
        var clause = (EqualsValueClauseSyntax)base.VisitEqualsValueClause(node)!;
        if (!witnesses.TryGetValue(node, out var types)) return clause;
        var value = clause.Value;
        // A bare array initializer needs its declared type in an expression.
        if (value is InitializerExpressionSyntax array &&
            node.Parent?.Parent is VariableDeclarationSyntax { Type: ArrayTypeSyntax type })
            value = ArrayCreationExpression(type.WithoutTrivia(), array.WithoutLeadingTrivia())
                .WithNewKeyword(Token(SyntaxKind.NewKeyword).WithTrailingTrivia(Space))
                .WithLeadingTrivia(array.GetLeadingTrivia());
        var condition = ParseExpression(string.Join(" || ", types.Select(Guard)));
        return clause.WithValue(ConditionalExpression(condition, ParseExpression("default!"), value));
    }

    // Put the tokens on the opening brace's line. Preserve comments,
    // directives and caller line numbers in the original body.
    static BlockSyntax AddRoots(BlockSyntax body, HashSet<string> types)
    {
        var brace = body.OpenBraceToken;
        var roots = types.Select(t => ParseStatement(
            $"if ({Guard(t)}) {{ }} ")).ToArray();
        roots[^1] = roots[^1].WithTrailingTrivia(brace.TrailingTrivia);
        return body.WithOpenBraceToken(brace.WithTrailingTrivia(Space))
            .WithStatements(body.Statements.InsertRange(0, roots));
    }

    public override SyntaxNode? VisitBlock(BlockSyntax node)
    {
        var block = (BlockSyntax)base.VisitBlock(node)!;
        return witnesses.TryGetValue(node, out var types) ? AddRoots(block, types) : block;
    }

    BlockSyntax? Expand(ArrowExpressionClauseSyntax? original, ArrowExpressionClauseSyntax? rewritten,
        SyntaxToken semicolon)
    {
        if (original == null || !witnesses.TryGetValue(original, out var types)) return null;
        var expression = rewritten!.Expression;
        // Roslyn knows whether even an async expression body returns a value.
        StatementSyntax statement = expression switch
        {
            ThrowExpressionSyntax t => ThrowStatement(t.ThrowKeyword, t.Expression, semicolon),
            _ when model.GetOperation(original) is IBlockOperation block
                && block.Operations.FirstOrDefault() is IReturnOperation =>
                // A #if between the arrow and the value must precede return.
                ReturnStatement(Token(SyntaxKind.ReturnKeyword).WithTrailingTrivia(Space),
                    expression.WithoutLeadingTrivia(), semicolon).WithLeadingTrivia(expression.GetLeadingTrivia()),
            _ => ExpressionStatement(expression, semicolon)
        };
        var body = Block(Token(SyntaxKind.OpenBraceToken).WithTriviaFrom(rewritten.ArrowToken),
            SingletonList(statement.WithoutTrailingTrivia()),
            Token(SyntaxKind.CloseBraceToken).WithTrailingTrivia(semicolon.TrailingTrivia));
        return AddRoots(body, types);
    }

    // Methods, constructors, destructors, operators and conversions
    // share the same body syntax but have separate Roslyn visitors.
    public override SyntaxNode? Visit(SyntaxNode? node)
    {
        var rewritten = base.Visit(node);
        if (node is not BaseMethodDeclarationSyntax original ||
            rewritten is not BaseMethodDeclarationSyntax method) return rewritten;
        var body = Expand(original.ExpressionBody, method.ExpressionBody, method.SemicolonToken);
        return body == null ? method : method.WithBody(body).WithExpressionBody(null).WithSemicolonToken(default);
    }

    public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax node)
    {
        var local = (LocalFunctionStatementSyntax)base.VisitLocalFunctionStatement(node)!;
        var body = Expand(node.ExpressionBody, local.ExpressionBody, local.SemicolonToken);
        return body == null ? local : local.WithBody(body).WithExpressionBody(null).WithSemicolonToken(default);
    }

    public override SyntaxNode? VisitAccessorDeclaration(AccessorDeclarationSyntax node)
    {
        var accessor = (AccessorDeclarationSyntax)base.VisitAccessorDeclaration(node)!;
        var body = Expand(node.ExpressionBody, accessor.ExpressionBody, accessor.SemicolonToken);
        return body == null ? accessor : accessor.WithBody(body).WithExpressionBody(null).WithSemicolonToken(default);
    }

    static AccessorListSyntax Getter(BlockSyntax body) =>
        AccessorList(SingletonList(AccessorDeclaration(SyntaxKind.GetAccessorDeclaration)
            .WithBody(body.WithoutTrailingTrivia()))).WithTrailingTrivia(body.GetTrailingTrivia());

    public override SyntaxNode? VisitPropertyDeclaration(PropertyDeclarationSyntax node)
    {
        var property = (PropertyDeclarationSyntax)base.VisitPropertyDeclaration(node)!;
        var body = Expand(node.ExpressionBody, property.ExpressionBody, property.SemicolonToken);
        return body == null ? property
            : property.WithAccessorList(Getter(body)).WithExpressionBody(null).WithSemicolonToken(default);
    }

    public override SyntaxNode? VisitIndexerDeclaration(IndexerDeclarationSyntax node)
    {
        var indexer = (IndexerDeclarationSyntax)base.VisitIndexerDeclaration(node)!;
        var body = Expand(node.ExpressionBody, indexer.ExpressionBody, indexer.SemicolonToken);
        return body == null ? indexer
            : indexer.WithAccessorList(Getter(body)).WithExpressionBody(null).WithSemicolonToken(default);
    }

    public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        var name = node.Expression is MemberAccessExpressionSyntax access ? access.Name : node.Expression;
        if (name is not GenericNameSyntax { Identifier.ValueText: "SizeOf" or "OffsetOf" }
            || model.GetSymbolInfo(node).Symbol is not IMethodSymbol { Name: "OffsetOf" or "SizeOf", Arity: 1 } method
            || method.ContainingType.ToDisplayString() != "System.Runtime.InteropServices.Marshal")
            return base.VisitInvocationExpression(node);
        var type = method.TypeArguments[0];
        try
        {
            if (type.TypeKind == TypeKind.Enum)
                throw new ArgumentException(".NET does not marshal an enum as a standalone structure");
            if (method.Name == "SizeOf")
            {
                // Avoid linking Type.Of and equality into a 6502 program just
                // to distinguish the two non-blittable scalars.
                // Keep an int-valued call, since replacing it with a literal
                // can change overload resolution. Parentheses protect the
                // alias qualifier from the format colon in interpolations.
                string sizeOf;
                if (type.SpecialType == SpecialType.System_Boolean) sizeOf = "SizeOf<int>";
                else if (type.SpecialType == SpecialType.System_Char) sizeOf = "SizeOf<byte>";
                else
                {
                    ilp32.Field(type);
                    lp64.Field(type);
                    llp64.Field(type);
                    sizeOf = name.ToString();
                }
                return ParseExpression($"(global::System.Runtime.CompilerServices.Unsafe.{sizeOf}())").WithTriviaFrom(node);
            }
            if (model.GetConstantValue(node.ArgumentList.Arguments.Single().Expression).Value is not string field)
                throw new ArgumentException("use a constant field name such as nameof(Point.X)");
            int a = ilp32.OffsetOf(type, field);
            int b = lp64.OffsetOf(type, field);
            int c = llp64.OffsetOf(type, field);
            // A library can be compiled once and linked for any ABI. Let
            // the native compiler fold both sizes against its own core.
            string wide = b == c ? b.ToString()
                : $"global::System.Runtime.CompilerServices.Unsafe.SizeOf<{Interop}CLong>() == 8 ? {b} : {c}";
            string value = a == b && b == c ? a.ToString() : $"global::System.IntPtr.Size == 8 ? {wide} : {a}";
            return ParseExpression($"((nint)({value}))").WithTriviaFrom(node);
        }
        catch (ArgumentException error)
        {
            var at = node.GetLocation().GetMappedLineSpan();
            var start = at.StartLinePosition;
            throw new ArgumentException($"{at.Path}({start.Line + 1},{start.Character + 1}): error ZERO033: Marshal.{method.Name}<{type}>: {error.Message}");
        }
    }
}
