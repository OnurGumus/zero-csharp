// dotnet zero check <project>. Evaluate only the input project. Compile
// its sources in a separate project with this release of ZeroCSharp.Sdk.
open System
open System.Diagnostics
open System.IO
open System.Reflection
open System.Text.Json
open System.Text.RegularExpressions
open System.Xml.Linq

let version =
    Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()
        .InformationalVersion.Split('+')[0]

let dotnet cwd args =
    let start = ProcessStartInfo("dotnet", WorkingDirectory = cwd, UseShellExecute = false,
                                 RedirectStandardOutput = true, RedirectStandardError = true)
    start.Environment["DOTNET_CLI_UI_LANGUAGE"] <- "en-US"
    for arg in args do start.ArgumentList.Add arg
    use child = Process.Start start
    let errors = child.StandardError.ReadToEndAsync()
    let output = child.StandardOutput.ReadToEnd()
    child.WaitForExit()
    child.ExitCode, (output + Environment.NewLine + errors.Result).Trim()

let field key (element: JsonElement) =
    match element.TryGetProperty(key: string) with
    | true, value -> value.GetString()
    | _ -> ""

type Project = {
    Framework: string
    OutputType: string
    Defines: string list
    Nullable: string
    HandlersRun: bool
    Files: string list
    Usings: JsonElement list
    Dependencies: string list
}

let evaluate (project: FileInfo) (framework: string) temp =
    let result = Path.Combine(temp, "items.json")
    let read target =
        let code, output =
            dotnet project.DirectoryName [
                "msbuild"; project.FullName; "-nologo"; "-getResultOutputFile:" + result
                "-getProperty:TargetFramework,TargetFrameworks,OutputType,DefineConstants,Nullable,ZeroExceptionHandling,NativeLib,ZeroGpu"
                "-getItem:CompileBefore,Compile,CompileAfter,Using,PackageReference,Reference,ProjectReference,FrameworkReference"
                if target <> "" then "-p:TargetFramework=" + target
            ]
        if code <> 0 then failwith output
        JsonSerializer.Deserialize<JsonElement>(File.ReadAllText result)

    // Validate against the unmodified project first. Setting TargetFramework
    // globally would otherwise accept any string, even on a single-target app.
    let initial = read ""
    let properties = initial.GetProperty "Properties"
    let targets = field "TargetFrameworks" properties
    let frameworks = targets.Split(';', StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
    let root =
        if frameworks.Length = 0 then
            if framework <> "" && framework <> field "TargetFramework" properties then
                failwith $"Unknown framework {framework}."
            initial
        elif framework = "" && frameworks.Length = 1 then read frameworks[0]
        elif framework = "" then failwith $"Select one target with --framework. Available targets include {targets}"
        elif Array.contains framework frameworks then read framework
        else failwith $"Unknown framework {framework}."
    let prop key = field key (root.GetProperty "Properties")
    let items key = root.GetProperty("Items").GetProperty(key: string).EnumerateArray() |> Seq.toList
    let compile = items "Compile"
    // Match FSharpSourceCodeCompileOrder without running any project targets.
    let sources =
        if project.Extension <> ".fsproj" then compile
        else
            let ordered order =
                compile |> List.filter (fun item ->
                    String.Equals(field "CompileOrder" item, order, StringComparison.OrdinalIgnoreCase))
            List.concat [
                ordered "CompileFirst"; items "CompileBefore"; ordered "CompileBefore"
                ordered ""
                ordered "CompileAfter"; items "CompileAfter"; ordered "CompileLast"
            ]
    let files = sources |> List.map (field "FullPath")
    if files.IsEmpty then failwith "MSBuild found no source files."
    let dependencies =
        [ for kind in ["PackageReference"; "ProjectReference"; "Reference"; "FrameworkReference"] do
            for item in items kind do
                let name = field "Identity" item
                if field "IsImplicitlyDefined" item <> "true" && field "ZeroFramework" item <> "true"
                   && field "ReferenceOutputAssembly" item <> "false"
                   && not (name = "FSharp.Core" && field "DefiningProjectName" item = "Microsoft.FSharp.NetSdk") then
                    yield $"{kind} {name}" ]
    { Framework = prop "TargetFramework"
      OutputType = if String.Equals(prop "OutputType", "Library", StringComparison.OrdinalIgnoreCase) then "Library" else "Exe"
      Defines = (prop "DefineConstants").Split([|';'; ','; ' '|], StringSplitOptions.RemoveEmptyEntries) |> Array.toList
      Nullable = prop "Nullable"
      // As in the SDK: not in native libraries or with GPU kernels.
      HandlersRun =
        prop "NativeLib" = "" && prop "ZeroGpu" = ""
        && not (String.Equals(prop "ZeroExceptionHandling", "false", StringComparison.OrdinalIgnoreCase))
      Files = files
      Usings = items "Using"
      Dependencies = dependencies }

let escape (value: string) =
    // XML escaping alone doesn't quote MSBuild wildcards, item lists or properties.
    Regex.Replace(value, "[%$@();'*?]", fun m -> sprintf "%%%02X" (int m.Value[0]))

let writeProject file (project: Project) =
    let element key = XElement(XName.Get key)
    let set (parent: XElement) key (value: string) = parent.SetElementValue(XName.Get key, value)
    let root = element "Project"
    root.SetAttributeValue(XName.Get "Sdk", $"ZeroCSharp.Sdk/{version}")
    let properties = element "PropertyGroup"
    set properties "EnableDefaultItems" "false"
    set properties "OutputType" project.OutputType
    set properties "DefineConstants" (String.concat ";" (List.map escape project.Defines))
    if project.Nullable <> "" then set properties "Nullable" (escape project.Nullable)
    root.Add properties
    let items = element "ItemGroup"
    let includeItem kind path =
        let item = element kind
        item.SetAttributeValue(XName.Get "Include", escape path)
        items.Add item
        item
    for path in project.Files do includeItem "Compile" path |> ignore
    for u in project.Usings do
        // The console template imports these even in Hello World. A real
        // HttpClient use will still fail the compile.
        let ns = field "Identity" u
        if field "DefiningProjectName" u <> "Microsoft.NET.Sdk.CSharp" ||
           (ns <> "System.Net.Http" && ns <> "System.Net.Http.Json") then
            let item = includeItem "Using" ns
            for key in ["Alias"; "Static"] do
                if field key u <> "" then set item key (escape (field key u))
    root.Add items
    root.Save(file: string)

let compile (project: FileInfo) temp info =
    let path = Path.Combine(temp, "Check" + project.Extension)
    writeProject path info
    let code, output =
        dotnet temp [
            "build"; path; "-nologo"; "-v:q"; "--tl:off"; "-clp:NoSummary"; "-p:EmitCompilerGeneratedFiles=false"
            "-p:ZeroBuildsNative=false"; "-p:GenerateFullPaths=true"
            "-p:ImportDirectoryBuildProps=false"; "-p:ImportDirectoryBuildTargets=false"
        ]
    let lines = output.Split([|'\r'; '\n'|], StringSplitOptions.RemoveEmptyEntries) |> Array.distinct
    let diagnostics =
        [ for line in lines do
            let m = Regex.Match(line, @"\b(error|warning) ((?:FS|CS|ZERO)\d+):")
            if m.Success then
                let message = line.Replace($" [{path}]", "").Replace(project.DirectoryName + string Path.DirectorySeparatorChar, "")
                yield m.Groups[1].Value, message ]
    if code <> 0 && not (diagnostics |> List.exists (fun (severity, _) -> severity = "error")) then
        failwith $"Could not compile the temporary Zero project.\n{output}"
    diagnostics

// F# often prints the CLR name where C# prints a keyword. Keep the
// original diagnostics and use one spelling per primitive in the table.
let receiverName isFSharp (name: string) =
    let shortName = if name.StartsWith("System.", StringComparison.Ordinal) then name.Substring(7) else name
    match shortName with
    | "String" -> "string"
    | "Object" | "obj" -> "object"
    | "Boolean" -> "bool"
    | "Char" -> "char"
    | "Byte" | "uint8" -> "byte"
    | "SByte" | "int8" -> "sbyte"
    | "Int16" | "int16" -> "short"
    | "UInt16" | "uint16" -> "ushort"
    | "Int32" | "int32" -> "int"
    | "UInt32" | "uint32" -> "uint"
    | "Int64" | "int64" -> "long"
    | "UInt64" | "uint64" -> "ulong"
    | "IntPtr" | "nativeint" -> "nint"
    | "UIntPtr" | "unativeint" -> "nuint"
    | "Single" | "float32" | "single" -> "float"
    | "float" when isFSharp -> "double"
    | "Double" -> "double"
    | "Decimal" -> "decimal"
    | _ -> name

// Collapse use sites, receiver spellings and the compiler's extension-method
// suggestions. Keep the complete diagnostic when the wording is unfamiliar.
let missingName isFSharp (line: string) =
    let message = Regex.Replace(line, @"^.*?\berror (?:CS|FS)\d+: ", "").Trim()
    let memberName = Regex.Match(message, @"^(?:The type )?'([^']+)' does not (?:contain a definition for|define (?:the field, constructor or member|a field, constructor, or member named)) '([^']+)'")
    let typeName = Regex.Match(message, @"^The type or namespace name '([^']+)' (?:does not exist in the namespace '([^']+)'|could not be found)")
    let fsName = Regex.Match(message, @"^The (?:type|namespace|value, namespace, type or module|value or constructor) '([^']+)' is not defined\.")
    if fsName.Success then fsName.Groups[1].Value
    elif memberName.Success then
        receiverName isFSharp memberName.Groups[1].Value + "." + memberName.Groups[2].Value
    elif typeName.Success then
        let ns = typeName.Groups[2].Value
        if ns = "" then typeName.Groups[1].Value else ns + "." + typeName.Groups[1].Value
    else message

let check path framework temp =
    let file = FileInfo(path)
    if not file.Exists then failwith $"Project does not exist. {path}"
    let isFSharp = file.Extension = ".fsproj"
    if not isFSharp && file.Extension <> ".csproj" then failwith "Expected a .csproj or .fsproj file."
    let project = evaluate file framework temp
    let review = Review.scan isFSharp project.HandlersRun ("ZERO" :: project.Defines) project.Files
    let diagnostics = compile file temp project
    printfn "Zero compatibility report for %s (%s)" file.Name project.Framework
    let files = if project.Files.Length = 1 then "source file" else "source files"
    printfn "%d %s checked with ZeroCSharp.Sdk/%s" project.Files.Length files version
    let section title lines =
        printfn "\n%s (%d)" title (List.length lines)
        for line in lines do printfn "  %s" line
    let errors, warnings = diagnostics |> List.partition (fun (kind, _) -> kind = "error")
    let missing, other = errors |> List.partition (fun (_, msg) ->
        Regex.IsMatch(msg, @"\berror (CS0117|CS0234|CS0246|CS1061|FS0039):"))
    section "Missing names or APIs" (List.map snd missing)
    section "Other Zero compile errors" (List.map snd other)
    if not warnings.IsEmpty then section "Compiler warnings" (List.map snd warnings)
    section "Dependencies to verify separately" project.Dependencies
    if not project.Dependencies.IsEmpty then
        printfn "  References were omitted. Missing names above may come from these dependencies."
    for kind, title in [
        Review.Reflection, "Possible reflection"
        Review.Exceptions, "Exception handling differences"
        Review.Allocation, "Possible allocations in loops"
    ] do
        section title [
            for finding in review do
                if finding.Category = kind then
                    let path = Path.GetRelativePath(file.DirectoryName, finding.File)
                    yield $"{path}({finding.Line},{finding.Column}) {finding.Message}"
        ]
    printfn "\nSource check only. Build and run on the native target to check behavior and memory."
    let clean = diagnostics.IsEmpty && review.IsEmpty && project.Dependencies.IsEmpty
    clean, missing |> List.map (snd >> missingName isFSharp)

let runChecks aggregate (args: string array) =
    let projects, framework =
        if args.Length >= 2 && args[args.Length - 2] = "--framework" then
            Array.take (args.Length - 2) args, Array.last args
        else args, ""
    if not (Regex.IsMatch(framework, "^[A-Za-z0-9.-]*$")) then failwith "Invalid target framework."
    if projects.Length = 0 || (not aggregate && projects.Length <> 1) ||
       Array.exists (fun (p: string) -> p.StartsWith("-", StringComparison.Ordinal)) projects then
        failwith "Expected project paths followed by an optional --framework <tfm>."
    let reports =
        projects
        |> Array.distinctBy Path.GetFullPath
        |> Array.map (fun path ->
            let temp = Directory.CreateTempSubdirectory "zero-check-"
            try
                let clean, names = check path framework temp.FullName
                clean, names |> List.map (fun name -> name, path)
            finally temp.Delete(true))
    if aggregate then
        printfn "\nMissing names or APIs across %d projects" reports.Length
        printfn "Projects  Sites  Name"
        reports
        |> Array.toList
        |> List.collect snd
        |> List.groupBy fst
        |> List.map (fun (name, sites) -> name, List.distinctBy snd sites |> List.length, sites.Length)
        |> List.sortBy (fun (name, count, sites) -> -count, -sites, name)
        |> List.iter (fun (name, count, sites) -> printfn "%8d  %5d  %s" count sites name)
    if Array.forall fst reports then 0 else 1

let skillDirectory () =
    let dir = Path.Combine(AppContext.BaseDirectory, "skills", "zero-csharp")
    if not (File.Exists(Path.Combine(dir, "SKILL.md"))) then
        failwith $"Missing Zero C# skill in {dir}."
    dir

// Agent discovery needs a stable file. Only the loader lives outside the tool.
let installSkill (skills: string) =
    skillDirectory () |> ignore
    let dir = Path.Combine(Path.GetFullPath skills, "zero-csharp")
    let source = Path.Combine(AppContext.BaseDirectory, "loader", "SKILL.md")
    let target = Path.Combine(dir, "SKILL.md")
    Directory.CreateDirectory dir |> ignore
    if File.Exists target then
        if File.ReadAllText target <> File.ReadAllText source then
            failwith $"A different skill already exists at {target}. Left it unchanged."
    else
        File.Copy(source, target, overwrite = false)
    printfn "%s" target

let usage = """Usage: dotnet zero check <project.csproj|project.fsproj> [--framework <tfm>]
       dotnet zero check --aggregate <project>... [--framework <tfm>]
       dotnet zero skill                            Print the bundled skill directory
       dotnet zero skill install <skills-directory> Install a loader that follows tool updates"""

[<EntryPoint>]
let main args =
    try
        match args with
        | [| "--version" |] -> printfn "%s" version; 0
        | [| "--help" |] | [| "check"; "--help" |]
        | [| "skill"; "--help" |] | [| "skill"; "install"; "--help" |] -> printfn "%s" usage; 0
        | [| "skill" |] -> printfn "%s" (skillDirectory ()); 0
        | [| "skill"; "install"; skills |] when not (skills.StartsWith("-", StringComparison.Ordinal)) ->
            installSkill skills
            0
        | _ when Array.tryHead args = Some "check" ->
            let aggregate = args.Length > 1 && args[1] = "--aggregate"
            runChecks aggregate (Array.skip (if aggregate then 2 else 1) args)
        | _ -> eprintfn "%s" usage; 2
    with e ->
        let command = if Array.tryHead args = Some "skill" then "skill" else "check"
        eprintfn "Zero %s failed. %s" command e.Message
        2
