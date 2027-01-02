// Run with the SDK's fsi.dll so the compiler service and reference FSharp.Core
// come from that same SDK. See ../README.md.
#r "FSharp.Compiler.Service.dll"

open System.IO
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Diagnostics
open FSharp.Compiler.Symbols
open FSharp.Compiler.Text

let checker = FSharpChecker.Create()

// Resolve each framework separately. Zero splits FSharp.Core across three
// assemblies, none of which can run under FSI.
let assemblies names flags =
    let args =
        [| yield "--target:library"
           yield "--targetprofile:netcore"
           yield! flags
           yield Path.Combine(__SOURCE_DIRECTORY__, "TypeArgs.fs") |]
    let options = checker.GetProjectOptionsFromCommandLineArgs("ApiReport.fsproj", args)
    let result = checker.ParseAndCheckProject options |> Async.RunSynchronously
    for diagnostic in result.Diagnostics do
        if diagnostic.Severity = FSharpDiagnosticSeverity.Error then
            failwith (string diagnostic)
    let refs = result.ProjectContext.GetReferencedAssemblies()
    [ for name in names do
        match refs |> List.filter (fun a -> a.SimpleName = name) with
        | [a] -> yield a
        | _ -> failwithf "Expected one reference to %s" name ]

let hidden (attributes: seq<FSharpAttribute>) =
    attributes |> Seq.exists (fun a ->
        a.AttributeType.DisplayName = "CompilerMessageAttribute" &&
        a.NamedArguments |> Seq.exists (fun (_, name, _, value) ->
            name = "IsHidden" && value = box true))

// Use F# names. The compiled names (including the Module suffix) can differ.
let rec owner (e: FSharpEntity) =
    let prefix =
        match e.DeclaringEntity with
        | Some parent when parent.IsFSharpModule -> owner parent
        | _ -> e.AccessPath
    let path = prefix + "." + e.DisplayName
    let name =
        match path with
        | "Microsoft.FSharp.Core.NullPatterns" -> "Microsoft.FSharp.Core.Operators"
        | "Microsoft.FSharp.Core.PrintfOperators" -> "Microsoft.FSharp.Core.ExtraTopLevelOperators"
        | "Microsoft.FSharp.Control.Locking" -> "Microsoft.FSharp.Core.Operators"
        | _ -> path
    if e.GenericParameters.Count = 0 then name
    else name + "<" + String.concat "," (List.replicate e.GenericParameters.Count "_") + ">"

// The auto-opened builders in FSharp.Control are split between two SDK modules.
let container (e: FSharpEntity) name =
    match owner e, name with
    | "Microsoft.FSharp.Control.Builders", "async" -> "Microsoft.FSharp.Core.ExtraTopLevelOperators"
    | "Microsoft.FSharp.Control.Builders", _ -> "Microsoft.FSharp.Control.TaskBuilder"
    | path, _ -> path

// Expand aliases and number variables by first use so 'Result vs 'U,
// array<'T> vs 'T array and seq<'T> vs IEnumerable<'T> compare alike.
// TyparOrder.fsx separately checks explicit type argument order.
let signature (m: FSharpMemberOrFunctionOrValue) =
    let vars = ResizeArray<FSharpGenericParameter>()
    let rec shape (t: FSharpType) =
        let t = t.StripAbbreviations()
        if t.IsGenericParameter then
            let v = t.GenericParameter
            if not (vars.Contains v) then vars.Add v
            "'" + string (vars.IndexOf v)
        else
            let name =
                if t.IsFunctionType then "->"
                elif t.IsStructTupleType then "struct tuple"
                elif t.IsTupleType then "tuple"
                elif t.HasTypeDefinition then owner t.TypeDefinition
                else t.Format FSharpDisplayContext.Empty
            let args = t.GenericArguments |> Seq.map shape |> String.concat ","
            if args = "" then name else name + "[" + args + "]"
    // A module function returning a function can also be written with
    // another curried argument. Methods additionally support named options.
    let optional =
        [ for group in m.CurriedParameterGroups ->
            [ for p in group -> if p.IsOptionalArg then p.Name else None ] ]
    m.IsInstanceMember, (if m.IsMember then optional else []), shape m.FullType

let surface assemblies =
    let rec members (e: FSharpEntity) = seq {
        if e.Accessibility.IsPublic && not e.IsFSharpAbbreviation && not (hidden e.Attributes) then
            for m in e.MembersFunctionsAndValues do
                if m.Accessibility.IsPublic && not m.IsCompilerGenerated &&
                   not m.IsPropertyAccessor && not (hidden m.Attributes) then
                    yield (container e m.DisplayName, m.DisplayName), m
            for child in e.NestedEntities do yield! members child
    }
    assemblies
    |> Seq.collect (fun (a: FSharpAssembly) -> a.Contents.Entities)
    |> Seq.collect members
    |> Seq.groupBy fst
    |> Seq.map (fun (key, entries) -> key, entries |> Seq.map snd |> Seq.toList)
    |> Map.ofSeq

let display (m: FSharpMemberOrFunctionOrValue) =
    let context = FSharpDisplayContext.Empty.WithShortTypeNames(true)
    m.GetValSignatureText(context, Range.range0)
    |> Option.defaultWith (fun () -> m.FullType.Format context)
    |> fun s -> s.Replace("\r", "").Replace("\n", " ")

let report standard ours =
    for path, entries in standard |> Map.toSeq |> Seq.groupBy (fst >> fst) do
        let mutable mismatches = 0
        let mutable missing = 0
        let differences = ResizeArray<string>()
        for key, methods in entries do
            match Map.tryFind key ours with
            | None ->
                missing <- missing + 1
                for m in methods do differences.Add ("  missing  " + display m)
            | Some candidates ->
                let available = candidates |> List.map signature
                let unmatched = methods |> List.filter (fun m -> not (List.contains (signature m) available))
                if not unmatched.IsEmpty then
                    mismatches <- mismatches + unmatched.Length
                    for m in unmatched do differences.Add ("  SDK      " + display m)
                    for m in candidates do differences.Add ("  zero     " + display m)
        if differences.Count > 0 then
            printfn "%s (missing names %d, unmatched signatures for existing names %d)" path missing mismatches
            for line in differences do printfn "%s" line
            printfn ""

if fsi.CommandLineArgs.Length <> 3 then
    failwith "Usage: dotnet fsi ApiReport.fsx <FSharp.Core directory> <BflatLib directory>"

let core = Path.GetFullPath fsi.CommandLineArgs.[1]
let lib = Path.GetFullPath fsi.CommandLineArgs.[2]
let standard = assemblies ["FSharp.Core"] []
let zero =
    assemblies ["FSharp.Core"; "FSharp.Control"; "FSharp.Printf"]
        [ yield "--noframework"
          yield "--reflectionfree"
          for name in ["System.Runtime"; "System.Runtime.Extensions"; "FSharp.Core"] do
              yield "-r:" + Path.Combine(core, name + ".dll")
          for name in ["BflatLib"; "FSharp.Control"; "FSharp.Printf"] do
              yield "-r:" + Path.Combine(lib, name + ".dll") ]
printfn "Reference: %s\n" standard.Head.QualifiedName
let reference = surface standard
let actual = surface zero
// An unresolved framework or empty symbol table must not look like parity.
for key in [ "Microsoft.FSharp.Collections.Array", "map"
             "Microsoft.FSharp.Control.Async", "Start"
             "Microsoft.FSharp.Core.Printf", "sprintf" ] do
    if not (reference.ContainsKey key && actual.ContainsKey key) then
        failwithf "Could not locate %A in both frameworks" key
report reference actual
