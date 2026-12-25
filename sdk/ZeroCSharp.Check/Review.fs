// These are review hints. The Zero SDK itself checks the available APIs.
module Review

open System.IO
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Syntax
open FSharp.Compiler.Text
open Microsoft.CodeAnalysis
open Microsoft.CodeAnalysis.CSharp
open Microsoft.CodeAnalysis.CSharp.Syntax

type Category = Reflection | Exceptions | Allocation
type Finding = { Category: Category; File: string; Line: int; Column: int; Message: string }

let reflection = set [
    "GetProperties"; "GetProperty"; "GetFields"; "GetField"; "GetMethod"; "GetMethods"
    "GetCustomAttributes"; "GetCustomAttribute"; "MakeGenericType"; "MakeGenericMethod"
    "GetConstructor"; "GetConstructors"; "GetTypes"; "GetUnionCases"; "GetRecordFields"
]

let allocation = "Possible allocation in a loop. Check the native allocation report."
let reflect name = $"Check {name} for runtime reflection. Consider generated code or explicit cases."

// What the native build refuses with ZERO039. The syntax doesn't say what a
// foreach loops over: only one over an array or a span has no hidden finally.
let rec private inIterator (node: SyntaxNode) =
    match node.Parent with
    | null -> false
    | :? BaseMethodDeclarationSyntax | :? LocalFunctionStatementSyntax | :? AccessorDeclarationSyntax as body ->
        body.DescendantNodes(fun n -> n = body || not (n :? LocalFunctionStatementSyntax))
        |> Seq.exists (fun n -> n :? YieldStatementSyntax)
    | :? AnonymousFunctionExpressionSyntax -> false
    | parent -> inIterator parent

let private usingDeclaration (node: SyntaxNode) =
    match node with
    | :? LocalDeclarationStatementSyntax as local -> not (local.UsingKeyword.IsKind SyntaxKind.None)
    | _ -> false

/// Whether the statement around a node protects it with a handler.
let private protects (node: SyntaxNode, parent: SyntaxNode) =
    match parent with
    | :? TryStatementSyntax as t -> node = t.Block || (node :? CatchClauseSyntax && not (isNull t.Finally))
    | :? UsingStatementSyntax as u -> node = u.Statement
    | :? LockStatementSyntax as l -> node = l.Statement
    | :? CommonForEachStatementSyntax as f -> node = f.Statement
    | :? BlockSyntax | :? GlobalStatementSyntax | :? CompilationUnitSyntax | :? SwitchSectionSyntax ->
        parent.ChildNodes()
        |> Seq.takeWhile (fun n -> n <> node)
        |> Seq.exists (function
            | :? GlobalStatementSyntax as g -> usingDeclaration g.Statement
            | n -> usingDeclaration n)
    | _ -> false

let private refusedHandler (node: SyntaxNode) =
    match node with
    | :? CatchFilterClauseSyntax ->
        Some "The native build refuses a condition on catch (ZERO039). Test it in the handler."
    | :? TryStatementSyntax | :? UsingStatementSyntax | :? LockStatementSyntax when inIterator node ->
        Some "The native build refuses try, using and lock in an iterator (ZERO039)."
    | _ when usingDeclaration node && inIterator node ->
        Some "The native build refuses try, using and lock in an iterator (ZERO039)."
    | :? CommonForEachStatementSyntax when inIterator node ->
        Some "The native build refuses this foreach in an iterator (ZERO039), unless it loops over an array or a span."
    | :? StackAllocArrayCreationExpressionSyntax | :? ImplicitStackAllocArrayCreationExpressionSyntax ->
        Seq.append [ node ] (node.Ancestors())
        // Stop at the function: a top-level statement is a member too, but a
        // using declaration there protects the ones after it.
        |> Seq.takeWhile (function
            | :? AnonymousFunctionExpressionSyntax | :? LocalFunctionStatementSyntax -> false
            | :? MemberDeclarationSyntax as n -> n :? GlobalStatementSyntax
            | _ -> true)
        |> Seq.filter (fun n -> not (isNull n.Parent) && protects (n, n.Parent))
        |> Seq.toList
        |> function
            | [] -> None
            | blocks when blocks |> List.forall (fun n -> n.Parent :? CommonForEachStatementSyntax) ->
                Some "The native build refuses stackalloc in this foreach (ZERO039), unless it loops over an array or a span."
            | _ -> Some "The native build refuses stackalloc inside try, using and lock (ZERO039). Allocate before it."
    | _ -> None

let csharp handlersRun defines file source =
    let options = CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols = defines)
    let root = CSharpSyntaxTree.ParseText(text = (source: string), options = options).GetRoot()
    [ for node in root.DescendantNodes() do
        let item kind message =
            let location = node.GetLocation().GetLineSpan().StartLinePosition
            { Category = kind; File = file; Line = location.Line + 1
              Column = location.Character + 1; Message = message }
        if handlersRun then
            yield! refusedHandler node |> Option.map (item Exceptions) |> Option.toList
        match node with
        | :? CatchClauseSyntax when not handlersRun ->
            yield item Exceptions "This project doesn't run catch. Return an error or use Catch.Run."
        | :? FinallyClauseSyntax when not handlersRun ->
            yield item Exceptions "In this project a throw skips finally. Put the cleanup after Catch.Run."
        | :? InvocationExpressionSyntax as call ->
            match call.Expression with
            | :? MemberAccessExpressionSyntax as access ->
                let name = access.Name.Identifier.ValueText
                if reflection.Contains name || (name = "CreateInstance" && access.Expression.ToString().EndsWith("Activator")) then
                    yield item Reflection (reflect name)
            | _ -> ()
        | :? BaseObjectCreationExpressionSyntax | :? ArrayCreationExpressionSyntax
        | :? ImplicitArrayCreationExpressionSyntax | :? CollectionExpressionSyntax ->
            if node.Ancestors() |> Seq.exists (function
                | :? ForStatementSyntax | :? CommonForEachStatementSyntax
                | :? WhileStatementSyntax | :? DoStatementSyntax -> true
                | _ -> false) then
                yield item Allocation allocation
        | _ -> () ]

let private checker = lazy (FSharpChecker.Create())

let fsharp handlersRun defines file source =
    let options = { FSharpParsingOptions.Default with SourceFiles = [|file|]; ConditionalDefines = defines }
    let parsed = checker.Value.ParseFile(file, SourceText.ofString source, options) |> Async.RunSynchronously
    let visit items path node =
        let add (r: range) kind message =
            { Category = kind; File = file; Line = r.StartLine
              Column = r.StartColumn + 1; Message = message } :: items
        let insideLoop = function
            | SyntaxNode.SynExpr (SynExpr.For _ | SynExpr.ForEach _ | SynExpr.While _) -> true
            | _ -> false
        // Only the bodies translated by a computation expression builder
        // get its handlers. Conditions, arguments and local functions are
        // ordinary expressions, even when they appear inside task { }.
        let rec inBodyOf builders handler path =
            let contains (body: SynExpr) = Range.rangeContainsRange body.Range handler
            match path with
            | SyntaxNode.SynExpr (SynExpr.ComputationExpr _) ::
              SyntaxNode.SynExpr (SynExpr.App(funcExpr = SynExpr.Ident id)) :: _ ->
                List.contains id.idText builders
            | SyntaxNode.SynExpr (SynExpr.ArrayOrListComputed _) :: _ -> List.contains "seq" builders
            | SyntaxNode.SynMatchClause (SynMatchClause(resultExpr = body)) :: outer ->
                contains body && inBodyOf builders handler outer
            | SyntaxNode.SynExpr parent :: outer ->
                let translated =
                    match parent with
                    | SynExpr.Sequential _ | SynExpr.SequentialOrImplicitYield _
                    | SynExpr.LetOrUse _ | SynExpr.DebugPoint _ | SynExpr.TryWith _ -> true
                    | SynExpr.IfThenElse(ifExpr = input)
                    | SynExpr.Match(expr = input) | SynExpr.MatchBang(expr = input) -> not (contains input)
                    | SynExpr.While(doExpr = body) | SynExpr.WhileBang(doExpr = body)
                    | SynExpr.For(doBody = body) | SynExpr.ForEach(bodyExpr = body)
                    | SynExpr.TryFinally(tryExpr = body) -> contains body
                    | _ -> false
                translated && inBodyOf builders handler outer
            | _ -> false
        let handledByBuilder = inBodyOf [ "task"; "backgroundTask"; "async" ]
        // A handler in a value that the sequence yields is an ordinary one.
        let handledBySequence = inBodyOf [ "seq" ]
        // The body of a function that the block makes is outside its try.
        let inTry (inner: range) =
            path
            |> List.takeWhile (function
                | SyntaxNode.SynExpr (SynExpr.Lambda _ | SynExpr.MatchLambda _)
                | SyntaxNode.SynBinding (SynBinding(headPat = SynPat.LongIdent(argPats = SynArgPats.Pats (_ :: _)))) -> false
                | _ -> true)
            |> List.exists (function
                | SyntaxNode.SynExpr (SynExpr.TryWith(tryExpr = body) | SynExpr.TryFinally(tryExpr = body)) ->
                    Range.rangeContainsRange body.Range inner
                | SyntaxNode.SynExpr (SynExpr.LetOrUse binding) when binding.IsUse ->
                    Range.rangeContainsRange binding.Body.Range inner
                | _ -> false)
        match node with
        | SyntaxNode.SynExpr expr ->
            match expr with
            | SynExpr.TryWith _ when handlersRun && handledBySequence expr.Range path ->
                add expr.Range Exceptions "The native build refuses try/with in a sequence or list expression (ZERO039). Call a function that has it."
            | SynExpr.TryWith _ when not handlersRun && not (handledByBuilder expr.Range path) ->
                add expr.Range Exceptions "This project doesn't run a synchronous try/with. Use Result or Catch.Run."
            | SynExpr.TryFinally _ when not handlersRun && not (handledByBuilder expr.Range path) ->
                add expr.Range Exceptions "In this project a raise skips a synchronous finally. Put the cleanup after Catch.Run."
            | SynExpr.LongIdent(longDotId = name) when
                handlersRun && inTry expr.Range && (List.last name.LongIdent).idText = "stackalloc" ->
                add expr.Range Exceptions "The native build refuses stackalloc inside try, or after use (ZERO039). Allocate before it."
            | SynExpr.DotGet(longDotId = name) | SynExpr.LongIdent(longDotId = name) ->
                let last = List.last name.LongIdent
                if reflection.Contains last.idText || (last.idText = "CreateInstance" && name.LongIdent |> List.exists (fun i -> i.idText = "Activator")) then
                    add last.idRange Reflection (reflect last.idText)
                else items
            // The parser also represents the [i] in xs[i] as a list.
            | SynExpr.ArrayOrListComputed _ | SynExpr.ArrayOrList _ when
                path |> List.exists (function
                    | SyntaxNode.SynExpr (SynExpr.App(funcExpr = fn; argExpr = arg)) ->
                        fn.Range.End = expr.Range.Start && arg.Range = expr.Range
                    | _ -> false) -> items
            | SynExpr.New _ | SynExpr.ArrayOrList _ | SynExpr.ArrayOrListComputed _
            | SynExpr.Record _ when List.exists insideLoop path ->
                add expr.Range Allocation allocation
            | _ -> items
        | _ -> items
    ParsedInput.fold visit [] parsed.ParseTree

let scan isFSharp handlersRun defines files =
    files
    |> List.collect (fun path ->
        let source = File.ReadAllText path
        if isFSharp then fsharp handlersRun defines path source else csharp handlersRun defines path source)
    |> List.distinct
    |> List.sortBy (fun f -> f.File, f.Line, f.Column)
