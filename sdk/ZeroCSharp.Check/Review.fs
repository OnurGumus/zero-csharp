// These are review hints. The Zero SDK itself checks the available APIs.
module Review

open System.IO
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Syntax
open FSharp.Compiler.Text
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

let csharp defines file source =
    let options = CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols = defines)
    let root = CSharpSyntaxTree.ParseText(text = (source: string), options = options).GetRoot()
    [ for node in root.DescendantNodes() do
        let item kind message =
            let location = node.GetLocation().GetLineSpan().StartLinePosition
            { Category = kind; File = file; Line = location.Line + 1
              Column = location.Character + 1; Message = message }
        match node with
        | :? CatchClauseSyntax ->
            yield item Exceptions "catch is skipped. Return an error or use Catch.Run."
        | :? FinallyClauseSyntax ->
            yield item Exceptions "A throw skips finally. Keep cleanup outside Catch.Run."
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

let fsharp defines file source =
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
        let rec handledByBuilder handler path =
            let contains (body: SynExpr) = Range.rangeContainsRange body.Range handler
            match path with
            | SyntaxNode.SynExpr (SynExpr.ComputationExpr _) ::
              SyntaxNode.SynExpr (SynExpr.App(funcExpr = SynExpr.Ident id)) :: _ ->
                id.idText = "task" || id.idText = "backgroundTask" || id.idText = "async"
            | SyntaxNode.SynMatchClause (SynMatchClause(resultExpr = body)) :: outer ->
                contains body && handledByBuilder handler outer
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
                translated && handledByBuilder handler outer
            | _ -> false
        match node with
        | SyntaxNode.SynExpr expr ->
            match expr with
            | SynExpr.TryWith _ when not (handledByBuilder expr.Range path) ->
                add expr.Range Exceptions "Synchronous try/with is skipped. Use Result or Catch.Run."
            | SynExpr.TryFinally _ when not (handledByBuilder expr.Range path) ->
                add expr.Range Exceptions "A raise skips synchronous finally. Keep cleanup outside Catch.Run."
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

let scan isFSharp defines files =
    files
    |> List.collect (fun path ->
        let source = File.ReadAllText path
        if isFSharp then fsharp defines path source else csharp defines path source)
    |> List.distinct
    |> List.sortBy (fun f -> f.File, f.Line, f.Column)
