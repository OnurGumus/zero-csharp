// zero-fsshapes @args.rsp for shapes, or --quotations args.rsp for
// marked F# bindings (Quotations.fs). Both use the same compiler service.
//
// Type-checks an F# project with the F# compiler service and writes the
// shapes (lib/Shapes.cs) of its [<Shape>] types, and of every type they
// reach, to one file: a struct per type, as F# code, in an [<AutoOpen>]
// module, all in one recursive group (a union can reach itself).
//
// The response file has one argument a line:
//   --out:<Shapes.g.fs>       written only when there is a [<Shape>]
//   --order:<file>            the sources in compile order, Shapes.g.fs
//                             after the last file declaring a type it walks
//   anything else             fsc's own arguments (-r:, --define:, sources)
//
// Errors go to stderr as MSBuild reads them:
//   Types.fs(3,5): error ZERO027: Drawing.Brush: Brush has no shape yet

open System
open System.Collections.Generic
open System.IO
open System.Text
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Symbols
open FSharp.Compiler.Text

let builtIns =
    dict
        [ "System.Int32", ("Int32", "Int32Shape")
          "System.Int64", ("Int64", "Int64Shape")
          "System.Boolean", ("Boolean", "BooleanShape")
          "System.Double", ("Double", "DoubleShape")
          "System.Single", ("Single", "SingleShape")
          "System.Char", ("Char", "CharShape")
          "System.String", ("String", "StringShape")
          "System.SByte", ("SByte", "SByteShape")
          "System.Byte", ("Byte", "ByteShape")
          "System.Int16", ("Int16", "Int16Shape")
          "System.UInt16", ("UInt16", "UInt16Shape")
          "System.UInt32", ("UInt32", "UInt32Shape")
          "System.UInt64", ("UInt64", "UInt64Shape") ]

let fullyQualified = FSharpDisplayContext.Empty

let rec strip (t: FSharpType) =
    if t.IsAbbreviation then strip t.AbbreviatedType else t

/// A name as F# source writes it: ``type`` for a keyword, ``a b`` for one
/// that isn't an identifier, as it is otherwise (already-quoted names too).
let escape (name: string) =
    FSharp.Compiler.Syntax.PrettyNaming.NormalizeIdentifierBackticks name

/// Whether code outside the assembly can't see the entity: it, or a module
/// or type it is declared in, isn't public.
let rec hidden (e: FSharpEntity) =
    not e.Accessibility.IsPublic
    || (match e.DeclaringEntity with
        | Some outer -> hidden outer
        | None -> false)

/// Whether a type names a hidden entity anywhere (Tree list, when Tree is
/// internal): its shape must be internal too, or F# refuses it (FS0410).
let rec hiddenType (t: FSharpType) =
    let t = strip t
    (t.HasTypeDefinition && hidden t.TypeDefinition)
    || (t.GenericArguments |> Seq.exists hiddenType)

/// The type as F# source can name it, fully qualified. FCS's own Format
/// writes an array as `Microsoft.FSharp.Core.[]<int>`, which F# can't read.
let rec typeText (t: FSharpType) : string =
    let t = strip t
    let args () = t.GenericArguments |> Seq.map typeText |> Seq.toList
    if t.IsGenericParameter then "'" + t.GenericParameter.Name
    elif t.IsStructTupleType then "struct (" + String.concat " * " (args ()) + ")"
    elif t.IsTupleType then "(" + String.concat " * " (args ()) + ")"
    elif t.IsFunctionType then "(" + String.concat " -> " (args ()) + ")"
    elif t.HasTypeDefinition && t.TypeDefinition.IsArrayType then
        typeText t.GenericArguments[0] + "[" + String(',', t.TypeDefinition.ArrayRank - 1) + "]"
    elif t.HasTypeDefinition then
        let e = t.TypeDefinition
        let name = (if e.AccessPath = "" then "" else e.AccessPath + ".") + escape e.DisplayName
        match args () with
        | [] -> name
        | a -> name + "<" + String.concat ", " a + ">"
    else t.Format fullyQualified

/// A body that writes null for a null value first, when the type can be null.
let nullable canBeNull (body: string list) =
    if canBeNull then
        [ "if isNull (box value) then visitor.Null()"
          "else"
          yield! body |> List.map (fun b -> "    " + b) ]
    else body

/// A shape to write: its name, and its Accept body (lines, indented).
type Witness =
    { Name: string
      Value: string
      Internal: bool
      Body: string list }

type Writer(errorAt: string -> unit) =
    let witnesses = List<Witness>()
    let byKey = Dictionary<string, string>()
    let names = HashSet<string>()
    /// The files that declare the types walked: Shapes.g.fs goes after them.
    member val Files = HashSet<string>(StringComparer.Ordinal)
    member _.Witnesses = witnesses

    member private _.Fresh(baseName: string) =
        let mutable name = baseName + "Shape"
        let mutable i = 2
        while not (names.Add name) do
            name <- baseName + string i + "Shape"
            i <- i + 1
        name

    /// The expression that makes the shape of `value`, a `t`, or None after
    /// reporting why `t` has none. `where` names the member, for errors.
    member this.Shape(t: FSharpType, where: string) : (string -> string) option =
        let t = strip t
        let key = typeText t
        match byKey.TryGetValue key with
        | true, name -> Some(fun v -> $"{name}({v})")
        | _ -> this.NewShape(t, key, where)

    member private this.NewShape(t: FSharpType, key: string, where: string) : (string -> string) option =
        if t.IsGenericParameter || t.IsFunctionType then
            errorAt $"{where}: {key} has no shape"
            None
        elif t.IsTupleType || t.IsStructTupleType then
            this.Tuple(t, key, where)
        elif not t.HasTypeDefinition then
            errorAt $"{where}: {key} has no shape yet"
            None
        else
            let def = t.TypeDefinition
            let full = defaultArg def.TryFullName ""
            let one () = t.GenericArguments[0]
            match builtIns.TryGetValue full with
            | true, (_, shape) -> Some(fun v -> $"global.TypeShapes.Shapes.{shape}({v})")
            | _ when def.IsArrayType ->
                if def.ArrayRank <> 1 then
                    errorAt $"{where}: {key} has more than one dimension"
                    None
                else
                    this.Sequence(key, one (), this.Short(one ()) + "Array", false, "value.Length", where)
            | _ when full = "Microsoft.FSharp.Collections.FSharpList`1" ->
                this.Sequence(key, one (), "ListOf" + this.Short(one ()), true, "List.length value", where)
            | _ when full = "System.Collections.Generic.List`1" ->
                this.Sequence(key, one (), "ResizeArrayOf" + this.Short(one ()), false, "value.Count", where)
            | _ when full = "Microsoft.FSharp.Core.FSharpOption`1" || full = "Microsoft.FSharp.Core.FSharpValueOption`1" ->
                this.Option(key, one (), full.Contains "Value", where)
            | _ when def.GenericParameters.Count > 0 ->
                errorAt $"{where}: {key} is generic, which has no shape yet"
                None
            | _ when not def.Accessibility.IsPublic && not def.Accessibility.IsInternal ->
                errorAt $"{where}: {key} is private"
                None
            | _ when def.IsEnum -> this.Enum(def, key)
            | _ when def.IsFSharpRecord -> this.Record(def, key)
            | _ when def.IsFSharpUnion -> this.Union(def, key)
            | _ ->
                errorAt $"{where}: {key} has no shape yet (records, unions, enums, lists, options, arrays and tuples have)"
                None

    member private this.Tuple(t: FSharpType, key, where) =
        let items = t.GenericArguments |> Seq.toList
        let name = this.Fresh("TupleOf" + (items |> List.map this.Short |> String.concat "And"))
        byKey[key] <- name
        let parts = items |> List.mapi (fun i a -> this.Shape(a, where), $"item{i}")
        if parts |> List.exists (fst >> Option.isNone) then None
        else
            let binder = parts |> List.map snd |> String.concat ", "
            let binder = if t.IsStructTupleType then $"struct ({binder})" else binder
            this.Add(name, key, hiddenType t,
                [ $"let {binder} = value"
                  $"visitor.BeginSequence {items.Length}"
                  yield! parts |> List.map (fun (shape, v) -> $"visitor.Item({shape.Value v})")
                  "visitor.EndSequence()" ])

    member private this.Option(key, item: FSharpType, valueOption, where) =
        let name = this.Fresh((if valueOption then "ValueOptionOf" else "OptionOf") + this.Short item)
        byKey[key] <- name
        match this.Shape(item, where) with
        | None -> None
        | Some inner ->
            let itemName = "item"
            let some, none = if valueOption then "ValueSome", "ValueNone" else "Some", "None"
            // accept, not a cast to IShape: that call would be a generic virtual one.
            this.Add(name, key, hiddenType item,
                [ "match value with"
                  $"| {some} item -> accept ({inner itemName}, &visitor)"
                  $"| {none} -> visitor.Null()" ])

    member private _.Short(t: FSharpType) : string =
        let t = strip t
        if t.IsTupleType || t.IsStructTupleType then "Tuple"
        elif not t.HasTypeDefinition then "Value"
        else
            let def = t.TypeDefinition
            match def.TryFullName |> Option.bind (fun n -> match builtIns.TryGetValue n with | true, (s, _) -> Some s | _ -> None) with
            | Some s -> s
            | None when def.IsArrayType -> "Array"
            | None -> def.DisplayName |> String.filter Char.IsLetterOrDigit

    member private this.Add(name, key, isInternal, body) =
        witnesses.Add { Name = name; Value = key; Internal = isInternal; Body = body }
        Some(fun v -> $"{name}({v})")

    /// Walks the items with a while loop or an index: `for item in value`
    /// goes through IEnumerable<T> in a Debug build, and that cast needs
    /// generic variance, which zero mode doesn't have.
    member private this.Sequence(key, item: FSharpType, baseName, isList: bool, count, where) =
        let name = this.Fresh baseName
        byKey[key] <- name
        match this.Shape(item, where) with
        | None -> None
        | Some inner ->
            let head = inner "rest.Head"
            let at = inner "value[i]"
            let loop =
                if isList then
                    [ "let mutable rest = value"
                      "while not rest.IsEmpty do"
                      $"    visitor.Item({head})"
                      "    rest <- rest.Tail" ]
                else
                    [ $"for i in 0 .. {count} - 1 do"
                      $"    visitor.Item({at})" ]
            this.Add(name, key, hiddenType item,
                nullable true
                    [ $"visitor.BeginSequence({count})"
                      yield! loop
                      "visitor.EndSequence()" ])

    member private this.Declared(def: FSharpEntity) =
        this.Files.Add(Path.GetFullPath def.DeclarationLocation.FileName) |> ignore
        hidden def

    member private this.Enum(def: FSharpEntity, key) =
        let name = this.Fresh(def.DisplayName |> String.filter Char.IsLetterOrDigit)
        byKey[key] <- name
        let isInternal = this.Declared def
        let underlying = def.FSharpFields |> Seq.find (fun f -> not f.IsStatic && not f.IsLiteral)
        let unsigned = underlying.FieldType.TypeDefinition.TryFullName = Some "System.UInt64"
        let number = if unsigned then "visitor.Unsigned(uint64 value)" else "visitor.Integer(int64 value)"
        let bits = if unsigned then "int64 (uint64 value)" else "int64 value"
        // A value with two names takes the first declared, as .NET's ToString.
        let seen = HashSet<obj>()
        let cases =
            [ for f in def.FSharpFields do
                if f.IsLiteral && seen.Add f.LiteralValue.Value then
                    yield $"| {key}.{escape f.Name} -> visitor.Enum(\"{f.Name}\", {bits})" ]
        this.Add(name, key, isInternal, [ "match value with"; yield! cases; $"| _ -> {number}" ])

    member private this.Record(def: FSharpEntity, key) =
        let name = this.Fresh(def.DisplayName |> String.filter Char.IsLetterOrDigit)
        byKey[key] <- name
        let isInternal = this.Declared def
        let members =
            [ for f in def.FSharpFields ->
                f.Name, this.Shape(f.FieldType, $"{def.DisplayName}.{f.Name}") ]
        if members |> List.exists (snd >> Option.isNone) then None
        else
            this.Add(name, key, isInternal,
                nullable (not def.IsValueType)
                    [ $"visitor.BeginObject \"{def.DisplayName}\""
                      for (field, shape) in members do
                          let read = "value." + escape field
                          $"visitor.Member(\"{field}\", {shape.Value read})"
                      "visitor.EndObject()" ])

    member private this.Union(def: FSharpEntity, key) =
        let name = this.Fresh(def.DisplayName |> String.filter Char.IsLetterOrDigit)
        byKey[key] <- name
        let isInternal = this.Declared def
        let cases =
            [ for c in def.UnionCases ->
                c, [ for i, f in Seq.indexed c.Fields -> f.Name, $"f{i}", this.Shape(f.FieldType, $"{def.DisplayName}.{c.Name}") ] ]
        if cases |> List.exists (fun (_, fs) -> fs |> List.exists (fun (_, _, s) -> s.IsNone)) then None
        else
            this.Add(name, key, isInternal,
                [ "match value with"
                  for (c, fields) in cases do
                      let binder = if fields.IsEmpty then "" else "(" + (fields |> List.map (fun (_, v, _) -> v) |> String.concat ", ") + ")"
                      $"| {key}.{escape c.Name}{binder} ->"
                      $"    visitor.BeginObject \"{c.Name}\""
                      for (field, v, shape) in fields do
                          $"    visitor.Member(\"{field}\", {shape.Value v})"
                      "    visitor.EndObject()" ])

let run (argv: string list) =
    let mutable out = ""
    let mutable order = ""
    let fsc = List<string>()
    for a in argv do
        if a.StartsWith "--out:" then out <- a.Substring 6
        elif a.StartsWith "--order:" then order <- a.Substring 8
        elif a <> "" then fsc.Add a
    let sources = fsc |> Seq.filter (fun a -> not (a.StartsWith "-")) |> Seq.toList
    let checker = FSharpChecker.Create()
    let project = Path.Combine(Path.GetDirectoryName(Path.GetFullPath out), "zero-fsshapes.fsproj")
    let options = checker.GetProjectOptionsFromCommandLineArgs(project, fsc.ToArray())
    let results = checker.ParseAndCheckProject options |> Async.RunSynchronously
    if Environment.GetEnvironmentVariable "ZERO_FSSHAPES_DEBUG" = "1" then
        for d in results.Diagnostics do
            eprintfn "fcs: %s(%d): %s" d.FileName d.StartLine d.Message
    let rec all (es: seq<FSharpEntity>) =
        seq {
            for e in es do
                yield e
                yield! all e.NestedEntities
        }
    let isShape (a: FSharpAttribute) =
        a.AttributeType.TryFullName = Some "TypeShapes.ShapeAttribute" && a.ConstructorArguments.Count = 0
    let roots = all results.AssemblySignature.Entities |> Seq.filter (fun e -> e.Attributes |> Seq.exists isShape) |> Seq.toList
    let mutable failed = false
    let writeOrder (files: string list) = File.WriteAllLines(order, files)
    if roots.IsEmpty then
        if File.Exists out then File.Delete out
        writeOrder sources
        0
    else
        let mutable at = Unchecked.defaultof<FSharpEntity>
        let report (message: string) =
            let r = at.DeclarationLocation
            eprintfn "%s(%d,%d): error ZERO027: %s" r.FileName r.StartLine (r.StartColumn + 1) message
            failed <- true
        let writer = Writer(report)
        for root in roots do
            at <- root
            if root.GenericParameters.Count > 0 then report $"{root.DisplayName} is generic, which has no shape yet"
            else
                let t = root.AsType()
                writer.Shape(t, root.DisplayName) |> ignore
        if failed then 1
        else
            let text = StringBuilder()
            let line (s: string) = text.Append(s).Append('\n') |> ignore
            line "// <auto-generated/> by zero-fsshapes (sdk/ZeroCSharp.FSharpShapes): the shapes"
            line "// (lib/Shapes.cs) of this project's [<Shape>] types and the types they reach."
            line "[<AutoOpen>]"
            line "module ZeroShapes"
            line ""
            line "#nowarn \"25\" \"26\" \"104\""
            line ""
            line "// Calls a shape's Accept through a type parameter, not the interface: zero"
            line "// mode has no generic virtual methods."
            line "let inline private accept<'S, 'V when 'S :> global.TypeShapes.IShape and 'V :> global.TypeShapes.IShapeVisitor> (shape: 'S, visitor: byref<'V>) ="
            line "    shape.Accept(&visitor)"
            line ""
            let mutable first = true
            for w in writer.Witnesses do
                let access = if w.Internal then "internal " else ""
                line $"""{(if first then "type" else "and")} [<Struct>] {access}{w.Name}(value: {w.Value}) ="""
                line "    interface global.TypeShapes.IShape with"
                line "        member _.Accept<'V when 'V :> global.TypeShapes.IShapeVisitor>(visitor: byref<'V>) ="
                for b in w.Body do
                    line ("            " + b)
                line ""
                first <- false
            let generated = Path.GetFullPath out
            let old = if File.Exists generated then File.ReadAllText generated else ""
            if old <> text.ToString() then File.WriteAllText(generated, text.ToString())
            let full = sources |> List.map Path.GetFullPath
            let last = full |> List.findIndexBack (fun f -> writer.Files.Contains f)
            writeOrder (List.take (last + 1) sources @ [ out ] @ List.skip (last + 1) sources)
            // F# sees only what earlier files declare, so a shape is usable
            // only after Shapes.g.fs. FCS checked without it: a use of a
            // shape's name in a file up to the last declaring one is an
            // FS0039 there, which would otherwise read as a plain typo.
            let shapeNames = writer.Witnesses |> Seq.map (fun w -> w.Name) |> HashSet
            let early = full |> List.take (last + 1) |> HashSet
            let lastFile = Path.GetFileName(List.item last full)
            for d in results.Diagnostics do
                if d.ErrorNumber = 39 && early.Contains(Path.GetFullPath d.FileName) then
                    let quoted = d.Message.Split('\'')
                    if quoted.Length >= 3 && shapeNames.Contains quoted.[1] then
                        eprintfn
                            "%s(%d,%d): error ZERO027: %s is generated after %s, the last file that declares a type it walks: move the code that uses it to a later file"
                            d.FileName d.StartLine (d.StartColumn + 1) quoted.[1] lastFile
                        failed <- true
            if failed then 1 else 0

[<EntryPoint>]
let main argv =
    match argv with
    | [| "--quotations"; rsp |] -> Quotations.run (File.ReadAllLines rsp)
    | [| rsp |] when rsp.StartsWith "@" -> run (File.ReadAllLines(rsp.Substring 1) |> Array.toList)
    | _ ->
        eprintfn "usage: zero-fsshapes @args.rsp | --quotations args.rsp"
        2
