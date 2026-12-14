/// sharp-zero - the language branch: Sharp is a label over zero's F# path.
///
/// A project written in Sharp (.holo, .logic, .scale) is projected to F#,
/// the emitted F# is checked against zero's documented subset, and only then is
/// it handed to zero's F# front end as an ordinary F# project. The branch never
/// invents a second zero front end: it labels the source F# and reuses the one
/// the SDK selects from the .fsproj extension (Sdk.props:84).
///
/// Usage:
///   dotnet zero-sharp.dll --subset <file.fs>
///   dotnet zero-sharp.dll --project <file.logic> [--out <file.fs>]
///   dotnet zero-sharp.dll --branch <project-dir>
///   dotnet zero-sharp.dll --out:<dir> --order:<file> <compile items...>
///   dotnet zero-sharp.dll --self-test
///
/// Laws:
///   Z1 The emitted F# is the intersection: it passes checkSubsetText and dotnet F#.
///   Z2 A refused construct is named with its line and source; it is never dropped.
///   Z3 The projection is deterministic and every emitted line maps to a source line.
///   Z4 A mixed project is refused, not guessed: one project, one front end.
///   Z5 One front end: the native handle projects with projectSource and checks with checkSubsetText.
///   Z6 Refusal is total: a refused input leaves the output directory as it found it.
///   Z7 The artifact is zero's: a .dll is never returned, and a missing native file is a build failure.
///   Z8 The gate precedes the run: no artifact runs before the ELF and runtime checks pass.
///   Z9 The receipt is deterministic: the projection text and its digest are equal across runs.
open System
open System.IO
open System.Text

// --- the F# subset zero documents ----------------------------------------

/// One construct the emitted F# must not carry, with the page that measured it.
type SubsetRefusal =
    { Construct: string
      Line: int
      Source: string }

type ProjectionRefusal =
    | UnknownWord of string
    | UnsupportedForm of string
    | ExpectedToken of string * int
    | UnclosedGroup of int
    | UnclosedText of int
    | RefusedByRule of string * string
    | SubsetRefused of SubsetRefusal list

let describeProjectionRefusal (refusal: ProjectionRefusal) : string =
    match refusal with
    | UnknownWord word -> "unknown word " + word
    | UnsupportedForm form -> "unsupported form: " + form
    | ExpectedToken (token, line) -> "expected " + token + " at line " + string line
    | UnclosedGroup line -> "unclosed group at line " + string line
    | UnclosedText line -> "unclosed text at line " + string line
    | RefusedByRule (form, citation) -> form + " is refused by the projection: " + citation
    | SubsetRefused refusals ->
        "the emitted F# is outside zero's subset: "
        + (refusals |> List.map (fun refusal -> refusal.Construct) |> String.concat ", ")

// --- tokens --------------------------------------------------------------

type TokenKind =
    | TName of string
    | TNumber of string
    | TText of string
    | TEquals
    | TPeriod
    | TComma
    | TParenOpen
    | TParenClose
    | TColon

/// The kind and the 1-based source line, so a refusal and the source map are exact.
type Token = TokenKind * int

let private kind (token: Token) : TokenKind = fst token

let private describeToken (token: TokenKind) : string =
    match token with
    | TName name -> name
    | TNumber number -> number
    | TText _ -> "text"
    | TEquals -> "="
    | TPeriod -> "."
    | TComma -> ","
    | TParenOpen -> "("
    | TParenClose -> ")"
    | TColon -> ":"

let private isNameStart (character: char) : bool =
    Char.IsLetter character || character = '_'

let private isNameCharacter (character: char) : bool =
    Char.IsLetterOrDigit character || character = '_' || character = '-'

let tokenize (text: string) : Result<Token list, ProjectionRefusal> =
    let tokens = ResizeArray<Token>()
    let mutable index = 0
    let mutable line = 1
    let mutable failure = None

    let skipLine () =
        while index < text.Length && text.[index] <> '\n' do
            index <- index + 1

    while index < text.Length && failure.IsNone do
        let character = text.[index]

        if character = '\n' then
            line <- line + 1
            index <- index + 1
        elif Char.IsWhiteSpace character then
            index <- index + 1
        elif character = '#' then
            skipLine ()
        elif character = '/' && index + 1 < text.Length && text.[index + 1] = '/' then
            skipLine ()
        elif character = '(' && index + 1 < text.Length && text.[index + 1] = '*' then
            let startLine = line
            index <- index + 2
            let mutable closed = false

            while index < text.Length && not closed do
                if text.[index] = '\n' then line <- line + 1

                if index + 1 < text.Length && text.[index] = '*' && text.[index + 1] = ')' then
                    closed <- true
                    index <- index + 2
                else
                    index <- index + 1

            if not closed then failure <- Some(UnclosedText startLine)
        elif character = '"' then
            let startLine = line
            let buffer = StringBuilder()
            index <- index + 1
            let mutable closed = false

            while index < text.Length && not closed do
                let current = text.[index]

                if current = '\\' && index + 1 < text.Length then
                    buffer.Append(current) |> ignore
                    buffer.Append(text.[index + 1]) |> ignore
                    index <- index + 2
                elif current = '"' then
                    closed <- true
                    index <- index + 1
                else
                    if current = '\n' then line <- line + 1

                    buffer.Append(current) |> ignore
                    index <- index + 1

            if not closed then
                failure <- Some(UnclosedText startLine)
            else
                tokens.Add(TText(buffer.ToString()), startLine)
        elif isNameStart character then
            let start = index

            while index < text.Length && isNameCharacter text.[index] do
                index <- index + 1

            tokens.Add(TName(text.Substring(start, index - start)), line)
        elif Char.IsDigit character then
            let start = index

            while index < text.Length && Char.IsDigit text.[index] do
                index <- index + 1

            if index + 1 < text.Length && text.[index] = '.' && Char.IsDigit text.[index + 1] then
                index <- index + 1

                while index < text.Length && Char.IsDigit text.[index] do
                    index <- index + 1

            tokens.Add(TNumber(text.Substring(start, index - start)), line)
        elif character = '=' then
            tokens.Add(TEquals, line)
            index <- index + 1
        elif character = '.' then
            tokens.Add(TPeriod, line)
            index <- index + 1
        elif character = ',' then
            tokens.Add(TComma, line)
            index <- index + 1
        elif character = '(' then
            tokens.Add(TParenOpen, line)
            index <- index + 1
        elif character = ')' then
            tokens.Add(TParenClose, line)
            index <- index + 1
        elif character = ':' then
            tokens.Add(TColon, line)
            index <- index + 1
        else
            failure <- Some(UnsupportedForm("the character " + string character + " at line " + string line))

    match failure with
    | Some refusal -> Error refusal
    | None -> Ok(List.ofSeq tokens)

// --- the Sharp core forms -------------------------------------------

type Pattern =
    | PNumber of string
    | PName of string
    | PWildcard
    | PShape of string * Pattern list

type Expression =
    | Number of string
    | Text of string
    | Name of string
    | Call of Expression * Expression list
    | Local of string * Expression * Expression
    | Match of Expression * Branch list * Expression option

and Branch =
    { Pattern: Pattern
      Body: Expression }

type Definition =
    { Recursive: bool
      Name: string
      Parameters: string list
      Body: Expression
      Line: int }

/// The emitted lines and, for each 1-based emitted line, its 1-based source line.
type Projection =
    { Lines: string list
      Map: (int * int) list }

let private wordsThatStop =
    Set.ofList [ "in"; "then"; "otherwise"; "close"; "when" ]

/// The Sharp core forms this projection does not map into zero's subset. Each
/// is refused by name with the rule that decides it; none is approximated.
let private refusedForms =
    Map.ofList
        [ "condition", "docs/specification.typ 10.2 (conditions and restarts)"
          "restart", "docs/specification.typ 10.2 (conditions and restarts)"
          "signal", "docs/specification.typ 10.2 (conditions and restarts)"
          "perform", "docs/specification.typ 10.2 (conditions and restarts)"
          "with-handler", "docs/specification.typ 10.2; docs/process/zero.typ Open gaps (synchronous try ... with outside async/task)"
          "with-effect", "docs/specification.typ 10.2; docs/process/zero.typ Open gaps (synchronous try ... with outside async/task)"
          "invoke-restart", "docs/specification.typ 10.2 (conditions and restarts)"
          "record", "docs/specification.typ 3.13 (record rows); Contracts/sharp.contract (type-record); no record former is projected"
          "define", "docs/specification.typ 3.5 (the stack form of define)"
          "control", "docs/specification.typ 3.5 (control)"
          "apply", "docs/specification.typ 3.4 (apply on the stack)" ]

let private collect (results: Result<'value, 'error> list) : Result<'value list, 'error> =
    let rec loop collected remaining =
        match remaining with
        | [] -> Ok(List.rev collected)
        | Ok value :: rest -> loop (value :: collected) rest
        | Error error :: _ -> Error error

    loop [] results

let rec private parseExpression (stop: Token -> bool) (tokens: Token list) : Result<Expression * Token list, ProjectionRefusal> =
    parseApplication stop tokens

and private parseApplication (stop: Token -> bool) (tokens: Token list) : Result<Expression * Token list, ProjectionRefusal> =
    match parseAtom stop tokens with
    | Error refusal -> Error refusal
    | Ok (head, rest) ->
        let rec arguments collected remaining =
            match remaining with
            | token :: _ when not (stop token) && startsAtom token ->
                match parseAtom stop remaining with
                | Error refusal -> Error refusal
                | Ok (argument, after) -> arguments (argument :: collected) after
            | _ ->
                if collected.IsEmpty then
                    Ok(head, remaining)
                else
                    Ok(Call(head, List.rev collected), remaining)

        arguments [] rest

and private startsAtom (token: Token) : bool =
    match kind token with
    | TNumber _ | TText _ | TParenOpen -> true
    | TName name -> not (wordsThatStop.Contains name)
    | _ -> false

and private parseAtom (stop: Token -> bool) (tokens: Token list) : Result<Expression * Token list, ProjectionRefusal> =
    match tokens with
    | (TNumber number, _) :: rest -> Ok(Number number, rest)
    | (TText text, _) :: rest -> Ok(Text text, rest)
    | (TParenOpen, line) :: rest ->
        match parseExpression (fun token -> kind token = TParenClose) rest with
        | Error refusal -> Error refusal
        | Ok (body, (TParenClose, _) :: after) -> Ok(body, after)
        | Ok (_, _) -> Error(UnclosedGroup line)
    | (TName "local", line) :: rest ->
        match rest with
        | (TName name, _) :: (TEquals, _) :: after ->
            match parseExpression (fun token -> kind token = TName "in") after with
            | Error refusal -> Error refusal
            | Ok (value, (TName "in", _) :: afterIn) ->
                match parseExpression stop afterIn with
                | Error refusal -> Error refusal
                | Ok (body, remaining) -> Ok(Local(name, value, body), remaining)
            | Ok (_, _) -> Error(ExpectedToken("in", line))
        | _ -> Error(ExpectedToken("local <name> =", line))
    | (TName "match", line) :: rest ->
        match parseExpression (fun token -> kind token = TComma) rest with
        | Error refusal -> Error refusal
        | Ok (scrutinee, (TComma, _) :: afterComma) -> parseBranches line scrutinee afterComma
        | Ok (_, _) -> Error(ExpectedToken(",", line))
    | (TName name, _) :: _ when refusedForms.ContainsKey name ->
        Error(RefusedByRule(name, refusedForms.[name]))
    | (TName name, _) :: rest -> Ok(Name name, rest)
    | (tokenKind, line) :: _ -> Error(UnsupportedForm(describeToken tokenKind + " at line " + string line))
    | [] -> Error(ExpectedToken("an expression", 0))

and private parseBranches (matchLine: int) (scrutinee: Expression) (tokens: Token list) : Result<Expression * Token list, ProjectionRefusal> =
    let rec loop (branches: Branch list) (fallback: Expression option) (remaining: Token list) =
        match remaining with
        | (TName "when", line) :: rest ->
            match parsePattern rest with
            | Error refusal -> Error refusal
            | Ok (pattern, (TName "then", _) :: afterThen) ->
                match parseExpression (fun token -> kind token = TComma || kind token = TName "close") afterThen with
                | Error refusal -> Error refusal
                | Ok (body, after) -> continueBranches branches (Some { Pattern = pattern; Body = body }) fallback after
            | Ok (_, _) -> Error(ExpectedToken("then", line))
        | (TName "otherwise", _) :: rest ->
            match parseExpression (fun token -> kind token = TComma || kind token = TName "close") rest with
            | Error refusal -> Error refusal
            | Ok (body, after) -> continueBranches branches None (Some body) after
        | (TName "close", _) :: rest -> Ok(Match(scrutinee, List.rev branches, fallback), rest)
        | (tokenKind, line) :: _ -> Error(ExpectedToken("when, otherwise or close, found " + describeToken tokenKind, line))
        | [] -> Error(UnclosedGroup matchLine)

    and continueBranches (branches: Branch list) (branch: Branch option) (fallback: Expression option) (remaining: Token list) =
        let branches =
            match branch with
            | Some branch -> branch :: branches
            | None -> branches

        match remaining with
        | (TComma, _) :: rest -> loop branches fallback rest
        | _ -> loop branches fallback remaining

    loop [] None tokens

and private parsePattern (tokens: Token list) : Result<Pattern * Token list, ProjectionRefusal> =
    match tokens with
    | (TNumber number, _) :: rest -> Ok(PNumber number, rest)
    | (TName name, _) :: (TParenOpen, _) :: _ ->
        // An F# pattern application needs a union case or an active pattern, and
        // the projection declares neither: the emitted pattern would not compile
        // (the check names FS0039, "the pattern discriminator is not defined").
        Error(
            RefusedByRule(
                name,
                "docs/specification.typ (nominal constructors): a shape pattern matches a declared shape, and the projection declares no shape"
            )
        )
    | (TName name, _) :: rest -> Ok(PName name, rest)
    | (tokenKind, line) :: _ -> Error(UnsupportedForm("the pattern " + describeToken tokenKind + " at line " + string line))
    | [] -> Error(ExpectedToken("a pattern", 0))

let parseDefinitions (text: string) : Result<Definition list, ProjectionRefusal> =
    let parameters (tokens: Token list) : Result<string list * Token list, ProjectionRefusal> =
        let rec loop collected remaining =
            match remaining with
            | (TName parameter, _) :: after -> loop (parameter :: collected) after
            | (TEquals, _) :: after -> Ok(List.rev collected, after)
            | (tokenKind, line) :: _ -> Error(ExpectedToken("=, found " + describeToken tokenKind, line))
            | [] -> Error(ExpectedToken("=", 0))

        loop [] tokens

    let body (line: int) (afterEquals: Token list) : Result<Expression * Token list, ProjectionRefusal> =
        match parseExpression (fun token -> kind token = TPeriod || kind token = TName "and") afterEquals with
        | Error refusal -> Error refusal
        | Ok (body, remaining) ->
            match remaining with
            | (TPeriod, _) :: after -> Ok(body, after)
            | (TName "and", _) :: _ -> Ok(body, remaining)
            | _ -> Error(ExpectedToken(".", line))

    match tokenize text with
    | Error refusal -> Error refusal
    | Ok tokens ->
        let rec loop (definitions: Definition list) (remaining: Token list) =
            match remaining with
            | [] -> Ok(List.rev definitions)
            | (TName keyword, line) :: rest when keyword = "logic" || keyword = "cycle" ->
                match rest with
                | (TName name, _) :: afterName ->
                    match parameters afterName with
                    | Error refusal -> Error refusal
                    | Ok (parameters, afterEquals) ->
                        match body line afterEquals with
                        | Error refusal -> Error refusal
                        | Ok (body, after) ->
                            loop
                                ({ Recursive = keyword = "cycle"
                                   Name = name
                                   Parameters = parameters
                                   Body = body
                                   Line = line }
                                 :: definitions)
                                after
                | _ -> Error(ExpectedToken("a definition name", line))
            | (TName "and", _) :: _ ->
                Error(RefusedByRule("and", "docs/language/action/recursion-design.typ: and-groups are not projected"))
            | (TName name, line) :: _ when refusedForms.ContainsKey name ->
                Error(RefusedByRule(name, refusedForms.[name]))
            | (TName name, line) :: rest ->
                match parameters rest with
                | Error refusal -> Error refusal
                | Ok (parameters, afterEquals) ->
                    match body line afterEquals with
                    | Error refusal -> Error refusal
                    | Ok (body, after) ->
                        loop
                            ({ Recursive = false
                               Name = name
                               Parameters = parameters
                               Body = body
                               Line = line }
                             :: definitions)
                            after
            | (tokenKind, line) :: _ -> Error(UnsupportedForm("the definition starting with " + describeToken tokenKind + " at line " + string line))

        loop [] tokens

// --- the projection to F# ------------------------------------------------

let private operators =
    Map.ofList
        [ "add", "+"
          "subtract", "-"
          "multiply", "*"
          "divide", "/"
          "equal", "="
          "lessThan", "<"
          "greaterThan", ">"
          "and", "&&"
          "or", "||" ]

let private builtinWords =
    Set.ofList ([ "print" ] @ (operators |> Map.toList |> List.map fst))

let rec private callsName (name: string) (expression: Expression) : bool =
    match expression with
    | Number _ | Text _ -> false
    | Name other -> other = name
    | Call (head, arguments) -> callsName name head || List.exists (callsName name) arguments
    | Local (_, value, body) -> callsName name value || callsName name body
    | Match (scrutinee, branches, fallback) ->
        callsName name scrutinee
        || List.exists (fun (branch: Branch) -> callsName name branch.Body) branches
        || (match fallback with
            | Some body -> callsName name body
            | None -> false)

let private wrapped (text: string) =
    if text.Length >= 2 && text.[0] = '(' && text.[text.Length - 1] = ')' then text
    else "(" + text + ")"

/// F# application is left-associative, so an argument that is itself an
/// application keeps its grouping only with parentheses: print (twice 3).
let private argumentText (argument: Expression) (projected: string) =
    match argument with
    | Call _ | Local _ | Match _ -> wrapped projected
    | _ -> projected

let rec private projectPattern (pattern: Pattern) : string =
    match pattern with
    | PNumber number -> number
    | PName name -> name
    | PWildcard -> "_"
    | PShape (name, arguments) ->
        if arguments.IsEmpty then
            name + "()"
        else
            name + "(" + (arguments |> List.map projectPattern |> String.concat " ") + ")"

let private escapeText (text: string) =
    let buffer = System.Text.StringBuilder()
    for character in text do
        match character with
        | '\\' -> buffer.Append("\\\\") |> ignore
        | '"' -> buffer.Append("\\\"") |> ignore
        | '\n' -> buffer.Append("\\n") |> ignore
        | '\r' -> buffer.Append("\\r") |> ignore
        | '\t' -> buffer.Append("\\t") |> ignore
        | other -> buffer.Append(other) |> ignore
    buffer.ToString()

let rec private patternNames (pattern: Pattern) : string list =
    match pattern with
    | PNumber _ | PWildcard -> []
    | PName name -> [ name ]
    | PShape (_, arguments) -> arguments |> List.collect patternNames

let rec private projectExpression (known: Set<string>) (bound: Set<string>) (expression: Expression) : Result<string, ProjectionRefusal> =
    match expression with
    | Number number -> Ok number
    | Text text -> Ok("\"" + escapeText text + "\"")
    | Name name ->
        if bound.Contains name then Ok name
        elif known.Contains name then
            if builtinWords.Contains name then
                Error(RefusedByRule(name, "docs/specification.typ 3.7 (word resolution order): a builtin is not a first-class value"))
            else Ok name
        else Error(RefusedByRule(name, "docs/specification.typ 3.7 (word resolution order): the name is not bound"))
    | Local (name, value, body) ->
        if builtinWords.Contains name then
            Error(RefusedByRule(name, "docs/specification.typ 3.7 (word resolution order): a local binding shadows a builtin"))
        else
            projectExpression known bound value
            |> Result.bind (fun projectedValue ->
                projectExpression known (Set.add name bound) body
                |> Result.map (fun projectedBody -> "let " + name + " = " + projectedValue + " in " + projectedBody))
    | Match (scrutinee, branches, fallback) ->
        projectExpression known bound scrutinee
        |> Result.bind (fun projectedScrutinee ->
            let projectBranch (branch: Branch) : Result<string, ProjectionRefusal> =
                let binders = patternNames branch.Pattern
                match binders |> List.tryFind (fun name -> builtinWords.Contains name) with
                | Some name ->
                    Error(RefusedByRule(name, "docs/specification.typ 3.7 (word resolution order): a pattern binder shadows a builtin"))
                | None ->
                    let branchBound = binders |> List.fold (fun scope name -> Set.add name scope) bound
                    projectExpression known branchBound branch.Body
                    |> Result.map (fun body -> "| " + projectPattern branch.Pattern + " -> " + body)

            match branches |> List.map projectBranch |> collect with
            | Error refusal -> Error refusal
            | Ok projectedBranches ->
                match fallback with
                | None -> Ok("match " + projectedScrutinee + " with " + String.concat " " projectedBranches)
                | Some body ->
                    projectExpression known bound body
                    |> Result.map (fun projectedFallback ->
                        "match " + projectedScrutinee + " with "
                        + String.concat " " (projectedBranches @ [ "| _ -> " + projectedFallback ])))
    | Call (Name "print", [ argument ]) ->
        projectExpression known bound argument
        |> Result.map (fun projected -> "printScalar " + argumentText argument projected)
    | Call (Name "print", _) -> Error(UnsupportedForm("print takes one argument"))
    | Call (Name word, [ left; right ]) when operators.ContainsKey word ->
        let operator = operators.[word]

        projectExpression known bound left
        |> Result.bind (fun projectedLeft ->
            projectExpression known bound right
            |> Result.map (fun projectedRight -> "(" + projectedLeft + " " + operator + " " + projectedRight + ")"))
    | Call (Name word, _) when operators.ContainsKey word -> Error(UnsupportedForm("the operator " + word + " takes two arguments"))
    | Call (Name word, _) when not (known.Contains word) && not (bound.Contains word) -> Error(UnknownWord word)
    | Call (head, arguments) ->
        projectExpression known bound head
        |> Result.bind (fun projectedHead ->
            match arguments |> List.map (projectExpression known bound) |> collect with
            | Error refusal -> Error refusal
            | Ok projectedArguments ->
                let rendered =
                    List.map2 argumentText arguments projectedArguments
                Ok(String.concat " " (projectedHead :: rendered)))

let private namesOf (definitions: Definition list) : Set<string> =
    definitions
    |> List.map (fun definition -> definition.Name)
    |> Set.ofList
    |> Set.union builtinWords

let projectDefinitionsWith (known: Set<string>) (definitions: Definition list) : Result<Projection, ProjectionRefusal> =
    let projectDefinition (definition: Definition) : Result<int * string, ProjectionRefusal> =
        projectExpression known (Set.ofList definition.Parameters) definition.Body
        |> Result.map (fun body ->
            let keyword =
                if definition.Recursive || callsName definition.Name definition.Body then
                    "let rec"
                else
                    "let"

            let parameters =
                if definition.Parameters.IsEmpty then
                    ""
                else
                    " " + String.concat " " definition.Parameters

            definition.Line, keyword + " " + definition.Name + parameters + " = " + body)

    match definitions |> List.map projectDefinition |> collect with
    | Error refusal -> Error refusal
    | Ok projected ->
        let bodyLines = projected |> List.map snd
        let usesPrint = bodyLines |> List.exists (fun line -> line.Contains "printScalar")
        let prelude = if usesPrint then [ "let printScalar (value: int) = printfn \"%d\" value; value" ] else []
        let preludeMap = prelude |> List.mapi (fun index _ -> (index + 1, 0))
        let bodyMap = projected |> List.mapi (fun index (sourceLine, _) -> (prelude.Length + index + 1, sourceLine))

        let mainLine =
            definitions
            |> List.tryFind (fun definition -> definition.Name = "main" && definition.Parameters.IsEmpty)
            |> Option.map (fun definition -> definition.Line)

        let entry =
            match mainLine with
            | Some _ -> [ "do main" ]
            | None -> []

        let entryMap =
            entry
            |> List.mapi (fun index _ ->
                let source = match mainLine with Some line -> line | None -> 0
                (prelude.Length + bodyLines.Length + index + 1, source))

        Ok { Lines = prelude @ bodyLines @ entry; Map = preludeMap @ bodyMap @ entryMap }

/// A cycle through two or more definitions needs an and-group; the projection
/// emits one let rec per definition, so it refuses the cycle instead.
let private mutualDefinition (definitions: Definition list) : string option =
    let callsOf (definition: Definition) =
        definitions
        |> List.filter (fun other -> other.Name <> definition.Name && callsName other.Name definition.Body)
        |> List.map (fun other -> other.Name)
    let rec reaches (seen: Set<string>) (frontier: string list) (target: string) =
        match frontier with
        | [] -> false
        | head :: rest when head = target -> true
        | head :: rest when seen.Contains head -> reaches seen rest target
        | head :: rest ->
            let next =
                match definitions |> List.tryFind (fun definition -> definition.Name = head) with
                | Some definition -> callsOf definition
                | None -> []
            reaches (Set.add head seen) (rest @ next) target
    definitions
    |> List.tryFind (fun definition -> reaches Set.empty (callsOf definition) definition.Name)
    |> Option.map (fun definition -> definition.Name)

let projectDefinitions (definitions: Definition list) : Result<Projection, ProjectionRefusal> =
    let shadowedDefinition =
        definitions |> List.tryFind (fun definition -> builtinWords.Contains definition.Name)
    let shadowedParameter =
        definitions
        |> List.tryFind (fun definition ->
            definition.Parameters |> List.exists (fun parameter -> builtinWords.Contains parameter))
    let selfReference =
        definitions |> List.tryFind (fun definition -> not definition.Recursive && callsName definition.Name definition.Body)
    let forwardReference =
        definitions
        |> List.indexed
        |> List.collect (fun (index, definition) ->
            definitions
            |> List.indexed
            |> List.filter (fun (otherIndex, other) -> otherIndex > index && callsName other.Name definition.Body)
            |> List.map (fun (_, other) -> definition.Name, other.Name))
        |> List.tryHead
    match shadowedDefinition, shadowedParameter, mutualDefinition definitions, selfReference, forwardReference with
    | Some definition, _, _, _, _ ->
        Error(RefusedByRule(definition.Name, "docs/specification.typ 3.7 (word resolution order): a definition shadows a builtin"))
    | None, Some definition, _, _, _ ->
        Error(RefusedByRule(definition.Name, "docs/specification.typ 3.7 (word resolution order): a parameter shadows a builtin"))
    | None, None, Some name, _, _ ->
        Error(RefusedByRule(name, "docs/language/action/recursion-design.typ: mutual recursion needs an and-group, which the projection does not emit"))
    | None, None, None, Some definition, _ ->
        Error(RefusedByRule(definition.Name, "docs/language/action/recursion-design.typ: a logic definition cannot refer to itself; use cycle"))
    | None, None, None, None, Some (definition, later) ->
        Error(RefusedByRule(definition, "docs/specification.typ 3.7 (word resolution order): the definition refers to " + later + " before it is defined"))
    | None, None, None, None, None -> projectDefinitionsWith (namesOf definitions) definitions

let projectSource (text: string) : Result<Projection, ProjectionRefusal> =
    parseDefinitions text |> Result.bind projectDefinitions

// --- the zero subset check ----------------------------------------------

/// A construct and the in-repo page that measured it as a gap or a refusal.
type SubsetRule =
    { Construct: string
      Source: string }

let private literalRules =
    [ { Construct = "JsonSerializer.Serialize"; Source = "docs/process/zero.typ: Open gaps" }
      { Construct = "DirectoryInfo"; Source = "docs/process/zero.typ: Open gaps" }
      { Construct = "FileSystemInfo"; Source = "docs/process/zero.typ: Open gaps" }
      { Construct = "Path.GetRelativePath"; Source = "docs/process/zero.typ: Open gaps" }
      { Construct = "Path.IsPathRooted"; Source = "docs/process/zero.typ: Open gaps" }
      { Construct = "Environment.ProcessId"; Source = "docs/process/zero.typ: Open gaps" }
      { Construct = "Process.GetCurrentProcess"; Source = "docs/process/zero.typ: Open gaps" }
      { Construct = "GetType("; Source = "docs/process/zero.typ: Open gaps" }
      { Construct = "#if"; Source = "the projection emits portable F#; no ZERO conditional" } ]

let private wordRules =
    [ { Construct = "typeof"; Source = "docs/process/zero.typ: Open gaps" }
      { Construct = "MailboxProcessor"; Source = "Notes/zero-fsharp-2.md: not measured" } ]

/// The code with comments and string contents blanked, newlines kept, so a rule
/// matches code only: a comment that says %A is not a use of it.
let private scan (blankStrings: bool) (text: string) : string =
    let buffer = StringBuilder()
    let mutable index = 0
    let mutable inString = false
    let mutable inBlockComment = false

    while index < text.Length do
        let character = text.[index]

        let next =
            if index + 1 < text.Length then
                Some text.[index + 1]
            else
                None

        if inBlockComment then
            if character = '*' && next = Some ')' then
                buffer.Append("  ") |> ignore
                inBlockComment <- false
                index <- index + 2
            else
                buffer.Append(if character = '\n' then '\n' else ' ') |> ignore
                index <- index + 1
        elif inString then
            if character = '\\' && next.IsSome then
                if blankStrings then
                    buffer.Append("  ") |> ignore
                else
                    buffer.Append(character) |> ignore
                    buffer.Append(next.Value) |> ignore

                index <- index + 2
            elif character = '"' then
                buffer.Append(if blankStrings then ' ' else character) |> ignore
                inString <- false
                index <- index + 1
            else
                buffer.Append(if blankStrings && character <> '\n' then ' ' else character) |> ignore
                index <- index + 1
        elif character = '"' then
            buffer.Append(if blankStrings then ' ' else character) |> ignore
            inString <- true
            index <- index + 1
        elif character = '(' && next = Some '*' then
            buffer.Append("  ") |> ignore
            inBlockComment <- true
            index <- index + 2
        elif character = '/' && next = Some '/' then
            while index < text.Length && text.[index] <> '\n' do
                buffer.Append ' ' |> ignore
                index <- index + 1
        else
            buffer.Append character |> ignore
            index <- index + 1

    buffer.ToString()

/// The code with comments and string contents blanked: identifiers only.
let codeOnly (text: string) : string = scan true text

/// The text with comments blanked but string contents kept: a format string is read.
let textWithoutComments (text: string) : string = scan false text

let private lineAt (text: string) (position: int) : int =
    let rec count index total =
        if index >= position || index >= text.Length then
            total
        elif text.[index] = '\n' then
            count (index + 1) (total + 1)
        else
            count (index + 1) total

    count 0 1

let private positionsOf (needle: string) (text: string) : int list =
    let rec loop (from: int) collected =
        let found = text.IndexOf(needle, from)

        if found < 0 then
            List.rev collected
        else
            loop (found + needle.Length) (found :: collected)

    loop 0 []

let private isWordCharacter (character: char) : bool =
    Char.IsLetterOrDigit character || character = '_'

let private wordPositions (word: string) (text: string) : int list =
    let boundary index =
        index < 0 || index >= text.Length || not (isWordCharacter text.[index])

    positionsOf word text
    |> List.filter (fun position -> boundary (position - 1) && boundary (position + word.Length))

/// A try whose nearest enclosing brace is not an async/task block: the
/// synchronous handler compiles and dumps core at run time (zero/patches/try-with.md).
let tryPositionsOutsideHandlers (text: string) : int list =
    let rec wordEnd index =
        if index < text.Length && isWordCharacter text.[index] then
            wordEnd (index + 1)
        else
            index

    let rec walk index (handlers: bool list) (collected: int list) =
        if index >= text.Length then
            List.rev collected
        elif text.[index] = '{' then
            let start = if index < 12 then 0 else index - 12
            let before = text.Substring(start, index - start).TrimEnd()
            let handler = before.EndsWith "async" || before.EndsWith "task"
            walk (index + 1) (handler :: handlers) collected
        elif text.[index] = '}' then
            let rest =
                match handlers with
                | _ :: rest -> rest
                | [] -> []

            walk (index + 1) rest collected
        elif Char.IsLetter text.[index] then
            let finish = wordEnd index
            let word = text.Substring(index, finish - index)

            if word = "try" && not (List.contains true handlers) then
                walk finish handlers (index :: collected)
            else
                walk finish handlers collected
        else
            walk (index + 1) handlers collected

    walk 0 [] []

/// A static Regex member: the namespace is absent; the library API is
/// Regex.Create(arena, ...), so an occurrence that does not name Create refuses.
let regexPositions (text: string) : int list =
    wordPositions "Regex" text
    |> List.filter (fun position ->
        let after = position + "Regex".Length
        let window = text.Substring(after, min 10 (text.Length - after))
        not (window.Contains "Create"))

let checkSubsetText (text: string) : SubsetRefusal list =
    let code = codeOnly text
    let readable = textWithoutComments text
    let line position = lineAt code position

    let formatRefusals =
        positionsOf "%A" readable
        |> List.map (fun position ->
            { Construct = "%A"
              Line = line position
              Source = "docs/process/zero.typ: Open gaps; Notes/zero-fsharp-2.md" })

    let literalRefusals =
        literalRules
        |> List.collect (fun rule ->
            positionsOf rule.Construct code
            |> List.map (fun position ->
                { Construct = rule.Construct
                  Line = line position
                  Source = rule.Source }))

    let wordRefusals =
        wordRules
        |> List.collect (fun rule ->
            wordPositions rule.Construct code
            |> List.map (fun position ->
                { Construct = rule.Construct
                  Line = line position
                  Source = rule.Source }))

    let tryRefusals =
        tryPositionsOutsideHandlers code
        |> List.map (fun position ->
            { Construct = "synchronous try ... with"
              Line = line position
              Source = "zero/patches/try-with.md; docs/process/zero.typ: Open gaps" })

    let regexRefusals =
        regexPositions code
        |> List.map (fun position ->
            { Construct = "static Regex"
              Line = line position
              Source = "docs/process/zero.typ: Open gaps" })

    formatRefusals @ literalRefusals @ wordRefusals @ tryRefusals @ regexRefusals
    |> List.sortBy (fun refusal -> refusal.Line)

// --- the language branch -------------------------------------------------

type Language =
    | FSharp
    | Sharp
    | Mixed
    | Unknown

let private isFSharpFile (path: string) : bool =
    let extension = Path.GetExtension(path).ToLowerInvariant()
    extension = ".fs" || extension = ".fsx"

let private isSharpFile (path: string) : bool =
    let extension = Path.GetExtension(path).ToLowerInvariant()
    extension = ".holo" || extension = ".logic" || extension = ".scale"

let languageOfFiles (paths: string list) : Language =
    let hasFSharp = paths |> List.exists isFSharpFile
    let hasSharp = paths |> List.exists isSharpFile

    match hasFSharp, hasSharp with
    | true, false -> FSharp
    | false, true -> Sharp
    | true, true -> Mixed
    | false, false -> Unknown

let private filesUnder (directory: string) : string list =
    if not (Directory.Exists directory) then
        []
    else
        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
        |> Seq.filter (fun path -> not (path.Contains "/bin/" || path.Contains "/obj/"))
        |> Seq.sort
        |> Seq.toList

let projectFiles (paths: string list) : Result<Projection list, ProjectionRefusal> =
    match paths |> List.map (fun path -> parseDefinitions (File.ReadAllText path)) |> collect with
    | Error refusal -> Error refusal
    | Ok parsed ->
        let known =
            parsed
            |> List.collect id
            |> namesOf

        parsed
        |> List.map (projectDefinitionsWith known)
        |> collect

// --- commands ------------------------------------------------------------

let private formatMap (map: (int * int) list) : string =
    map
    |> List.map (fun (emitted, source) -> string emitted + "->" + string source)
    |> String.concat " "

let private projectCommand (path: string) (target: string option) : int =
    match projectSource (File.ReadAllText path) with
    | Error refusal ->
        eprintfn "sharp-zero: REFUSED %s" (describeProjectionRefusal refusal)
        1
    | Ok projection ->
        let text = String.concat "\n" projection.Lines + "\n"

        match checkSubsetText text with
        | refusal :: _ ->
            eprintfn
                "sharp-zero: the projection is outside zero's subset at line %d: %s (%s)"
                refusal.Line
                refusal.Construct
                refusal.Source

            1
        | [] ->
            match target with
            | Some target ->
                File.WriteAllText(target, text)
                printfn "sharp-zero: wrote %s (%d line(s), subset OK)" target projection.Lines.Length
            | None -> Console.Out.Write text

            printfn "sharp-zero: map %s" (formatMap projection.Map)
            0

let private subsetCommand (path: string) : int =
    let refusals = checkSubsetText (File.ReadAllText path)

    if refusals.IsEmpty then
        printfn "sharp-zero subset: OK %s" path
        0
    else
        refusals
        |> List.iter (fun refusal ->
            printfn "%s:%d: %s (%s)" path refusal.Line refusal.Construct refusal.Source)

        1

let projectFileUnder (paths: string list) : string option =
    paths |> List.tryFind (fun path -> path.EndsWith ".fsproj")

let private branchCommand (directory: string) : int =
    let files = filesUnder directory

    match languageOfFiles files with
    | FSharp ->
        printfn "sharp-zero branch: F# (%d file(s)); zero's F# front end builds it directly" files.Length
        0
    | Sharp ->
        let sources = files |> List.filter isSharpFile

        match projectFiles sources with
        | Error refusal ->
            eprintfn "sharp-zero branch: REFUSED %s" (describeProjectionRefusal refusal)
            1
        | Ok projections ->
            printfn "sharp-zero branch: Sharp -> F# (the label over zero's F# path)"

            List.zip sources projections
            |> List.iter (fun (source, projection) ->
                let text = String.concat "\n" projection.Lines
                let verdict = if (checkSubsetText text).IsEmpty then "subset OK" else "subset REFUSED"
                printfn "  %s -> %d line(s), %s" source projection.Lines.Length verdict)

            match projectFileUnder files with
            | Some project -> printfn "zero: dotnet build -p:ZeroTarget=linux-x64 %s" project
            | None -> printfn "zero: no .fsproj under %s; add one to build the projection" directory
            0
    | Mixed ->
        eprintfn "sharp-zero branch: REFUSED a mixed project; one project has one front end"
        1
    | Unknown ->
        eprintfn "sharp-zero branch: REFUSED no .fs/.fsx/.fsproj and no .holo/.logic/.scale under %s" directory
        1

// --- self-test -----------------------------------------------------------

let private projectionOf (text: string) : Result<string list, ProjectionRefusal> =
    projectSource text |> Result.map (fun projection -> projection.Lines)

let private refusalConstructs (text: string) : string list =
    checkSubsetText text |> List.map (fun refusal -> refusal.Construct)

/// A refused word is refused by name *with a reason*, not only by exit.
let private refusedWord (word: string) : bool =
    match projectSource ("logic main = " + word + " 1.") with
    | Error (RefusedByRule (name, citation)) -> name = word && citation <> ""
    | _ -> false

let selfTest () : int =
    let cases : (string * bool) list =
        [ "a logic definition projects to a let",
          (projectionOf "logic double x = multiply x 2." = Ok [ "let double x = (x * 2)" ])
          "a cycle definition projects to let rec",
          (projectionOf "cycle total n = match n, when 0 then 0, otherwise add n (total (subtract n 1)) close." = Ok [ "let rec total n = match n with | 0 -> 0 | _ -> (n + total (n - 1))" ])
          "a local binding and print project to let-in and printScalar",
          (projectionOf "logic double x = multiply x 2. logic main = local a = double 3 in print a." = Ok [ "let printScalar (value: int) = printfn \"%d\" value; value"; "let double x = (x * 2)"; "let main = let a = double 3 in printScalar a"; "do main" ])
          "an unknown word is refused by name",
          (match projectionOf "logic f = mystery 1." with
           | Error (UnknownWord "mystery") -> true
           | _ -> false)
          "an unclosed group is refused",
          (match projectionOf "logic f = add 1 (subtract 2 1." with
           | Error (UnclosedGroup _) -> true
           | _ -> false)
          "a text value projects as a literal",
          (projectionOf "logic greeting = \"hello\"." = Ok [ "let greeting = \"hello\"" ])
          "an applied argument keeps its grouping",
          (let actual = projectionOf "logic twice x = add x x. logic main = print (twice 3)."
           actual = Ok [ "let printScalar (value: int) = printfn \"%d\" value; value"; "let twice x = (x + x)"; "let main = printScalar (twice 3)"; "do main" ])
          "a condition form is refused by name with its rule",
          (match projectionOf "logic main = condition broken 1." with
           | Error (RefusedByRule ("condition", citation)) -> citation.Contains "10.2"
           | _ -> false)
          "a handler form is refused by name with its zero rule",
          (match projectionOf "logic main = with-handler 1 2." with
           | Error (RefusedByRule ("with-handler", citation)) -> citation.Contains "zero.typ"
           | _ -> false)
          "a record declaration is refused by name",
          (match projectionOf "record Point = x: Int." with
           | Error (RefusedByRule ("record", citation)) -> citation.Contains "3.13"
           | _ -> false)
          "the stack define is refused by name",
          (match projectionOf "logic main = double \"quadruple\" define." with
           | Error (RefusedByRule ("define", _)) -> true
           | _ -> false)
          "a definition that shadows a builtin is refused",
          (match projectionOf "logic add x y = 0. logic main = add 1 2." with
           | Error (RefusedByRule ("add", _)) -> true
           | _ -> false)
          "an unbound bare name is refused",
          (match projectionOf "logic f x = y." with
           | Error (RefusedByRule ("y", _)) -> true
           | _ -> false)
          "a parameter is a bound name",
          (projectionOf "logic identity x = x." = Ok [ "let identity x = x" ])
          "a parameter that shadows a builtin is refused",
          (match projectionOf "logic f add = add 1 2." with
           | Error (RefusedByRule ("f", _)) -> true
           | _ -> false)
          "a local that shadows a builtin is refused",
          (match projectionOf "logic f = local add = 1 in add 1 2." with
           | Error (RefusedByRule ("add", _)) -> true
           | _ -> false)
          "mutual recursion is refused",
          (match projectionOf "logic even n = odd n. logic odd n = even n." with
           | Error (RefusedByRule ("even", _)) -> true
           | _ -> false)
          "text is escaped",
          (projectionOf "logic s = \"a\\b\"." = Ok [ "let s = \"a\\\\b\"" ])
          "the branch names the real project file",
          (projectFileUnder [ "a/x.logic"; "a/Sharp.fsproj"; "a/y.fs" ] = Some "a/Sharp.fsproj"
           && projectFileUnder [ "a/x.logic" ] = None)
          "a pattern binder that shadows a builtin is refused",
          (match projectionOf "logic f x = match x, when add then add 1 2 close." with
           | Error (RefusedByRule ("add", _)) -> true
           | _ -> false)
          "a forward reference is refused",
          (match projectionOf "logic a = b. logic b = 1." with
           | Error (RefusedByRule ("a", _)) -> true
           | _ -> false)
          "a bare builtin is refused",
          (match projectionOf "logic f = print." with
           | Error (RefusedByRule ("print", _)) -> true
           | _ -> false)
          "a self reference without cycle is refused",
          (match projectionOf "logic f = f." with
           | Error (RefusedByRule ("f", _)) -> true
           | _ -> false)
          "an and-group is refused",
          (match projectionOf "logic f = 1. and g = 2." with
           | Error (RefusedByRule ("and", _)) -> true
           | _ -> false)
          "the real cycle-and form is refused",
          (match projectionOf "cycle even n = match n, when 0 then 1 close and odd n = match n, when 0 then 0 close." with
           | Error (RefusedByRule ("and", _)) -> true
           | _ -> false)
          "a project file does not make a Sharp directory mixed",
          (languageOfFiles [ "a.logic"; "a.fsproj" ] = Sharp)
          "plain F# is inside the subset",
          (refusalConstructs "let x = 1" = [])
          "the reflection format is refused",
          (refusalConstructs "let s = sprintf \"%A\" x" = [ "%A" ])
          "a synchronous handler is refused",
          (refusalConstructs "try failwith \"x\" with e -> 0" = [ "synchronous try ... with" ])
          "a handler inside async is accepted",
          (refusalConstructs "let work = async { try return 1 with e -> return 0 }" = [])
          "reflection is refused",
          (refusalConstructs "let t = typeof<int>" = [ "typeof" ])
          "the JSON serializer is refused",
          (refusalConstructs "let s = JsonSerializer.Serialize x" = [ "JsonSerializer.Serialize" ])
          "the partial System.IO surface is refused",
          (refusalConstructs "let d = DirectoryInfo \"x\"" = [ "DirectoryInfo" ])
          "the process id is refused",
          (refusalConstructs "let p = Environment.ProcessId" = [ "Environment.ProcessId" ])
          "a static Regex member is refused",
          (refusalConstructs "let m = Regex.IsMatch (x, \"y\")" = [ "static Regex" ])
          "Regex.Create is accepted",
          (refusalConstructs "let r = Regex.Create (arena, \"y\")" = [])
          "a comment is not code",
          (refusalConstructs "// %A is refused\nlet x = 1" = [])
          "an F# file is the F# path",
          (languageOfFiles [ "a.fs" ] = FSharp)
          "a Sharp file is the Sharp label",
          (languageOfFiles [ "a.logic" ] = Sharp)
          "a mixed project is refused",
          (languageOfFiles [ "a.fs"; "a.logic" ] = Mixed) ]

    let failures = cases |> List.filter (fun (_, passed) -> not passed)

    failures
    |> List.iter (fun (name, _) -> eprintfn "sharp-zero self-test: FAIL %s" name)

    if failures.IsEmpty then
        printfn "sharp-zero self-test: OK (%d cases)" cases.Length
        0
    else
        eprintfn "sharp-zero self-test: %d of %d failed" failures.Length cases.Length
        1

// --- the SDK's batch mode ------------------------------------------------

let private shortHash (text: string) : string =
    use algorithm = System.Security.Cryptography.SHA256.Create()

    text
    |> System.Text.Encoding.UTF8.GetBytes
    |> algorithm.ComputeHash
    |> Array.map (fun byte -> byte.ToString "x2")
    |> String.concat ""
    |> fun hex -> hex.Substring(0, 8)

/// Project every Sharp file into the out directory and write the compile order:
/// the projected files stand in place of their sources, F# files pass through.
let private batchCommand (directory: string) (orderFile: string) (files: string list) : int =
    Directory.CreateDirectory directory |> ignore

    let projected =
        files
        |> List.map (fun path ->
            if isSharpFile path then
                match projectSource (File.ReadAllText path) with
                | Error refusal ->
                    eprintfn "%s: error ZEROSHARP001: %s" path (describeProjectionRefusal refusal)
                    None
                | Ok projection ->
                    let target =
                        Path.Combine(directory, Path.GetFileNameWithoutExtension path + "-" + shortHash path + ".fs")

                    let text = String.concat (string (char 10)) projection.Lines + string (char 10)
                    File.WriteAllText(target, text)
                    Some target
            elif isFSharpFile path then
                Some path
            else
                eprintfn "%s: error ZEROSHARP001: neither Sharp (.holo, .logic, .scale) nor F# (.fs, .fsx)" path
                None)

    if projected |> List.exists Option.isNone then
        1
    else
        File.WriteAllLines(orderFile, projected |> List.choose id)
        0

// --- entry ---------------------------------------------------------------

let main (arguments: string list) : int =
    // MSBuild passes @file unexpanded: a response file is one argument list.
    let arguments =
        match arguments with
        | [ single ] when single.StartsWith "@" && File.Exists(single.Substring 1) ->
          File.ReadAllLines(single.Substring 1) |> List.ofArray
        | _ -> arguments
    match arguments with
    | [ "--subset"; path ] -> subsetCommand path
    | [ "--project"; path ] -> projectCommand path None
    | [ "--project"; path; "--out"; target ] -> projectCommand path (Some target)
    | [ "--branch"; directory ] -> branchCommand directory
    | [ "--self-test" ] -> selfTest ()
    | out :: order :: files when out.StartsWith "--out:" && order.StartsWith "--order:" ->
        batchCommand (out.Substring 6) (order.Substring 8) files
    | arguments ->
        eprintfn "sharp-zero: unknown arguments: %s" (String.concat " " arguments)
        2

[<EntryPoint>]
let entry (arguments: string array) : int = main (List.ofArray arguments)

