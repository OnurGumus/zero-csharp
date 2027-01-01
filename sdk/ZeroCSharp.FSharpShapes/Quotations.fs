// Build-time typed quotations. Only evaluate the argument of an explicit
// ZeroQuotation.compile in an opted-in file. The rest is target code.
module Quotations

open System
open System.IO
open System.Text
open Microsoft.FSharp.Quotations
open Microsoft.FSharp.Quotations.Patterns
open Microsoft.FSharp.Quotations.DerivedPatterns
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Diagnostics
open FSharp.Compiler.Interactive.Shell
open FSharp.Compiler.Syntax
open FSharp.Compiler.Text
open FSharp.Compiler.Tokenization

// Emit fully qualified calls so a local operator can't change the meaning.
// Keep each let inside its branch. A spliced lambda evaluates its argument
// once, even if its parameter occurs twice or is shadowed by a nested let.
let private render (root: Expr) =
    let scalar t =
        if t = typeof<int> then "global.System.Int32"
        elif t = typeof<bool> then "global.System.Boolean"
        else failwithf "Expected int or bool, got %O" t
    let mutable count = 0
    let bind env (v: Var) =
        let name = $"v{count}"
        count <- count + 1
        let param = $"({name}: {scalar v.Type})"
        (v, name) :: env, param
    let rec emit env (expr: Expr) =
        scalar expr.Type |> ignore
        let binary op a b =
            $"(global.Microsoft.FSharp.Core.Operators.( {op} ) {emit env a} {emit env b})"
        match expr with
        | Value(:? int as n, _) -> sprintf "(%d)" n
        | Value(:? bool as b, _) -> if b then "true" else "false"
        | Var v ->
            match List.tryFind (fun (key, _) -> key = v) env with
            | Some (_, name) -> name
            | None -> failwithf "Unbound quotation variable '%s'" v.Name
        | Let(v, value, body) ->
            let inner, param = bind env v
            $"(let {param} = {emit env value} in {emit inner body})"
        | Application _ ->
            // Peel all the arguments first. They belong to the caller's
            // scope, even when a splice reuses the same lambda twice.
            let rec apply scope func args =
                match func, args with
                | Lambda(v, body), value :: rest ->
                    let inner, param = bind scope v
                    $"(let {param} = {emit env value} in {apply inner body rest})"
                | _, [] -> emit scope func
                | _ -> failwith "Only applications of quoted lambdas are supported"
            let rec collect func args =
                match func with
                | Application(f, arg) -> collect f (arg :: args)
                | _ -> apply env func args
            collect expr []
        | IfThenElse(test, yes, no) ->
            $"(if {emit env test} then {emit env yes} else {emit env no})"
        | SpecificCall <@ (+) @> (_, _, [a; b]) -> binary "+" a b
        | SpecificCall <@ (-) @> (_, _, [a; b]) -> binary "-" a b
        | SpecificCall <@ (*) @> (_, _, [a; b]) -> binary "*" a b
        | SpecificCall <@ (=) @> (_, _, [a; b]) -> binary "=" a b
        | SpecificCall <@ (<>) @> (_, _, [a; b]) -> binary "<>" a b
        | SpecificCall <@ (<) @> (_, _, [a; b]) -> binary "<" a b
        | SpecificCall <@ (>) @> (_, _, [a; b]) -> binary ">" a b
        | SpecificCall <@ (<=) @> (_, _, [a; b]) -> binary "<=" a b
        | SpecificCall <@ (>=) @> (_, _, [a; b]) -> binary ">=" a b
        | SpecificCall <@ (~-) @> (_, _, [a]) ->
            $"(global.Microsoft.FSharp.Core.Operators.( ~- ) {emit env a})"
        | SpecificCall <@ not @> (_, _, [a]) ->
            $"(global.Microsoft.FSharp.Core.Operators.not {emit env a})"
        | _ -> failwithf "Unsupported quotation expression: %O" expr
    let rec lambda env = function
        | Lambda(v, body) ->
            let inner, param = bind env v
            $"(fun {param} -> {lambda inner body})"
        | body -> emit env body
    lambda [] root

// FSI defines INTERACTIVE instead of COMPILED. Give it just the active
// source selected with the target's symbols. Tokenize from the start of the
// file so nested conditions, comments and multiline strings keep their context.
// Blank lines in place to preserve the parser's ranges and diagnostic positions.
let private generatorText defines file (source: string) =
    if not (source.Contains("#if")) then SourceText.ofString source
    else
        let tokenizer = FSharpSourceTokenizer(defines, Some file, None)
        let mutable state = FSharpTokenizerLexState.Initial
        let lines = source.Split('\n')
        for i = 0 to lines.Length - 1 do
            let lexer = tokenizer.CreateLineTokenizer(lines.[i].TrimEnd('\r'))
            let rec scan hide =
                let token, next = lexer.ScanToken state
                state <- next
                match token with
                | None -> hide
                | Some t -> scan (hide || t.TokenName = "HASH_IF" || t.ColorClass = FSharpTokenColorKind.InactiveCode)
            if scan false then lines.[i] <- String(' ', lines.[i].Length)
        SourceText.ofString (String.concat "\n" lines)

// Isolate files from one another. The expressions within a file share
// earlier marked bindings, so a later quotation can splice them by name.
let private session defines =
    let args =
        [| yield! [ "fsi.exe"; "--noninteractive"; "--nologo"; "--quiet"; "--readline-" ]
           for d in defines do yield ("--define:" + d) |]
    let fsi = FsiEvaluationSession.Create(FsiEvaluationSession.GetDefaultConfiguration(),
                                         args, TextReader.Null, TextWriter.Null, TextWriter.Null)
    fsi.EvalInteraction("open Microsoft.FSharp.Quotations")
    fsi

// Put the binding on its own line so multiline arguments retain their
// original indentation. Report host type errors at the original source.
let private evaluate (host: FsiEvaluationSession) (text: ISourceText) (id: Ident) (arg: range) =
    let name = text.GetSubTextFromRange id.idRange
    let input =
        $"let {name} =\n" + String(' ', arg.StartColumn) +
        text.GetSubTextFromRange arg
    let result, diagnostics = host.EvalInteractionNonThrowing(input, arg.FileName)
    match diagnostics |> Array.tryFind (fun d -> d.Severity = FSharpDiagnosticSeverity.Error) with
    | Some d -> Error (max 1 (arg.StartLine + d.StartLine - 2), d.StartColumn, d.Message)
    | None ->
        // Evaluating the name as a trailing expression would create an
        // implicit FSI 'it' that a later splice could accidentally capture.
        match result with
        | Choice2Of2 ex -> failwith ex.Message
        | Choice1Of2 _ ->
            match host.TryFindBoundValue id.idText with
            | Some binding when binding.Value.ReflectionType.IsGenericType &&
                                binding.Value.ReflectionType.GetGenericTypeDefinition() = typedefof<Expr<_>> ->
                Ok (render (binding.Value.ReflectionValue :?> Expr))
            | _ -> failwith "ZeroQuotation.compile needs a typed quotation (<@ ... @>)"

// Use the parsed syntax, so comments, strings, inactive #if branches and
// ordinary uses of a function named compile never become build actions.
let rec private (|CompileQuotation|_|) = function
    // Keep the outer syntax in the target source so fsc checks annotations.
    | SynExpr.Paren(expr = inner)
    | SynExpr.Typed(expr = inner) -> (|CompileQuotation|_|) inner
    | SynExpr.App(funcExpr = (SynExpr.LongIdent(longDotId = name) as marker); argExpr = arg)
        when name.LongIdent |> List.map _.idText = ["ZeroQuotation"; "compile"] ->
        Some (marker.Range, arg.Range)
    | _ -> None

// A capitalized value is parsed as a potentially qualified name. Accept
// only one identifier with no parameters, just like a lowercase binding.
let private (|BindingName|_|) = function
    | SynPat.Named(SynIdent(id, _), _, _, _)
    | SynPat.LongIdent(longDotId = SynLongIdent([id], [], _); argPats = SynArgPats.Pats []) ->
        Some id
    | _ -> None

let private transform (checker: FSharpChecker) defines file =
    let source = File.ReadAllText file
    let text = SourceText.ofString source
    let options =
        { FSharpParsingOptions.Default with
            SourceFiles = [|file|]
            // A marked file may be the last file of an executable. fsc
            // will enforce the actual project order and output kind.
            IsExe = true
            ConditionalDefines = "COMPILED" :: defines
            ApplyLineDirectives = false }
    let parsed = checker.ParseFile(file, text, options) |> Async.RunSynchronously
    let mutable failed = false
    let error line col (message: string) =
        failed <- true
        eprintfn "%s(%d,%d): error ZERO044: %s" file line (col + 1)
            (message.Replace("\r", "").Replace("\n", " "))
    for d in parsed.Diagnostics do
        if d.Severity = FSharpDiagnosticSeverity.Error then error d.StartLine d.StartColumn d.Message

    let starts = [| 0; for i = 0 to source.Length - 1 do if source.[i] = '\n' then i + 1 |]
    let offset (p: pos) = starts.[p.Line - 1] + p.Column
    let result = StringBuilder()
    // Preserve __SOURCE_DIRECTORY__, source locations and the implicit file module.
    result.AppendLine(sprintf "# 1 \"%s\"" (file.Replace('\\', '/'))) |> ignore
    let mutable cursor = 0
    let input = lazy (generatorText options.ConditionalDefines file source)
    let replace (r: range) (code: string) =
        result.Append(source, cursor, offset r.Start - cursor).Append(code)
              .Append('\n', r.EndLine - r.StartLine) |> ignore
        cursor <- offset r.End
    let expand (host: Lazy<FsiEvaluationSession>) id (marker: range) arg =
        try
            match evaluate host.Value input.Value id arg with
            | Error (line, col, msg) -> error line col msg
            | Ok code ->
                // An #if between the marker and its argument can end after
                // the argument. Leave the intervening directives intact.
                replace marker "("
                replace arg (code + ")")
        with ex -> error marker.StartLine marker.StartColumn ex.Message

    let rec declarations decls =
        let host = lazy (session defines)
        try
            for decl in decls do
                match decl with
                | SynModuleDecl.NestedModule(decls = nested) -> declarations nested
                | SynModuleDecl.Let(isRecursive = recursive; bindings = bindings) ->
                    for SynBinding(headPat = pat; expr = expr; isMutable = mut) in bindings do
                        match expr, pat with
                        | CompileQuotation(marker, arg), BindingName id
                            when not recursive && not mut && not failed ->
                            expand host id marker arg
                        | CompileQuotation _, _ when not failed ->
                            error expr.Range.StartLine expr.Range.StartColumn
                                "Use a module binding: let name = ZeroQuotation.compile expression"
                        | _ -> ()
                | _ -> ()
        finally
            if host.IsValueCreated then (host.Value :> IDisposable).Dispose()
    if not failed then
        match parsed.ParseTree with
        | ParsedInput.ImplFile(ParsedImplFileInput(contents = modules)) ->
            for SynModuleOrNamespace(decls = decls) in modules do declarations decls
        | _ -> error 1 0 "ZeroQuotations requires an F# implementation file"
    if failed then None
    else Some (result.Append(source, cursor, source.Length - cursor).ToString())

let run (args: string array) =
    let checker = FSharpChecker.Create()
    let flags, files = args |> Array.partition (fun s -> s.StartsWith("--define:"))
    let defines = flags |> Array.map (fun s -> s.Substring 9) |> Array.toList
    let mutable failed = false
    for line in files do
        match line.Split('|') with
        | [| file; output |] when Path.GetFullPath output <> Path.GetFullPath file ->
            try
                match transform checker defines file with
                | Some code ->
                    Directory.CreateDirectory(Path.GetDirectoryName output) |> ignore
                    File.WriteAllText(output, code)
                | None -> failed <- true
            with ex ->
                eprintfn "%s: error ZERO044: %s" file ex.Message
                failed <- true
        | _ ->
            eprintfn "error ZERO044: Invalid quotation file entry '%s'" line
            failed <- true
    if failed then 1 else 0
