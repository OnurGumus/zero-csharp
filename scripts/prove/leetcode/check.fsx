// dotnet fsi scripts/prove/leetcode/check.fsx [--width 32|64] [--mistake]
open System
open System.IO
open System.Diagnostics
open System.Text.Json
open System.Text.RegularExpressions

let widths, options =
    match fsi.CommandLineArgs |> Array.skip 1 |> Array.toList with
    | "--width" :: (("32" | "64") as width) :: rest -> [int width], rest
    | args -> [32; 64], args

let widthList = widths |> List.map string |> String.concat ","

let here = __SOURCE_DIRECTORY__
let solutions = Path.GetFullPath(Path.Combine(here, "../../../samples/LeetCode75"))
let env name fallback = Environment.GetEnvironmentVariable(name) |> Option.ofObj |> Option.defaultValue fallback
let tool =
    match Environment.GetEnvironmentVariable("DOTNET_PROVE_DLL") with
    | null -> [env "DOTNET_PROVE" (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet/tools/dotnet-prove"))]
    | dll -> ["dotnet"; Path.GetFullPath(dll)]

let run directory command (arguments: string list) =
    let info = ProcessStartInfo(command, WorkingDirectory = directory, UseShellExecute = false, RedirectStandardOutput = true)
    for arg in arguments do info.ArgumentList.Add(arg)
    use child = Process.Start(info)
    let output = child.StandardOutput.ReadToEnd()
    child.WaitForExit()
    child.ExitCode, output

let invoke dir args = run dir tool.Head (tool.Tail @ args)

let requireSuccess (code, output) =
    if code <> 0 then failwithf "Command failed (%d)\n%s" code output

let expected =
    File.ReadLines(Path.Combine(here, "claims.txt"))
    |> Seq.collect (fun line ->
        let fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        seq {
            for name in fields[1..] do
                for width in widths do
                    yield $"LeetCode75Sample.{fields[0]}.Proof::{name}", width
        })
    |> Set.ofSeq

if expected.Count <> 165 * widths.Length || (expected |> Seq.map (fun (key, _) -> key.Split('.')[1]) |> Seq.distinct |> Seq.length) <> 75 then
    failwith "Expected 161 public and helper claims plus four contracted methods across 75 problems"

let constructors =
    set [ for name in ["RecentCounter.RecentCounter"; "Trie.Trie"; "StockSpan.StockSpanner"; "SmallestInfiniteSet.SmallestInfiniteSet"] do
              for width in widths do yield $"LeetCode75Sample.{name}::.ctor", width ]

let check dir source (mutants: string list) =
    let out = Path.Combine(dir, "out")
    run dir "dotnet" ["build"; Path.Combine(here, "LeetCode75.csproj"); "-c"; "Release"
                      "-p:Annotations=" + Path.Combine(dir, "Prove.cs"); "-p:Solutions=" + source
                      "-o"; out; "-p:ProduceReferenceAssembly=false"; "--disable-build-servers"; "-m:1"] |> requireSuccess
    let verify (filter: string list) wanted status =
        let code, json =
            invoke dir ([Path.Combine(out, "LeetCode75.dll"); "--no-neighbours"
                         "--corelib"; Path.Combine(out, "System.Private.CoreLib.dll")
                         "--ref"; Path.Combine(out, "BflatLib.dll"); "--widths"; widthList
                         "--timeout"; env "PROVE_TIMEOUT" "300"; "--report"; "json"] @ filter)
        use report = JsonDocument.Parse(json)
        let root = report.RootElement
        let mutable seen = Set.empty
        let mutable passed = 0
        for item in root.GetProperty("checks").EnumerateArray() do
            let prop (name:string) = item.GetProperty(name)
            let name = (prop "signature").GetString().Split('(')[0]
            let width = (prop "width").GetInt32()
            let key = name, width
            if Set.contains key seen then failwithf "Duplicate verdict for %s (%d)" name width
            for warning in (prop "diagnostics").EnumerateArray() do
                printfn "%s (%d) %O" name width warning
            let empty field =
                let value = prop field
                value.ValueKind = JsonValueKind.Null || value.GetArrayLength() = 0
            if Set.contains key wanted &&
               (prop "status").GetString() = status && not ((prop "expectedFailure").GetBoolean()) &&
               (prop "expectationMet").GetBoolean() = (status = "proved") &&
               empty "assumptions" && empty "opaqueAssumptions" then
                passed <- passed + 1
            else
                printfn "Unexpected %s (%d) %O" name width item
            seen <- Set.add key seen
        for name, width in Set.difference wanted seen do printfn "Missing %s (%d)" name width
        printfn "%d/%d checks %s (%s bits)" passed wanted.Count status widthList
        if passed <> wanted.Count || seen <> wanted || (root.GetProperty("error")).ValueKind <> JsonValueKind.Null ||
           (status = "proved" && (code <> 0 || not (root.GetProperty("expectationsMet").GetBoolean()))) then
            failwith "Proof results did not match the requested checks"
    if mutants.IsEmpty then verify [] (Set.union expected constructors) "proved"
    for name in mutants do
        let wanted = expected |> Set.filter (fun (key, _) -> key.EndsWith("::" + name, StringComparison.Ordinal))
        if wanted.Count <> widths.Length then failwithf "Missing or ambiguous mutation target %s" name
        printfn "Checking deliberate mistake for %s" name
        verify ["--only"; name] wanted "refuted"

let main () =
    let work = Directory.CreateTempSubdirectory("zero-leetcode-")
    try
        let dir = work.FullName
        invoke dir ["annotations"; "csharp"] |> requireSuccess
        for file in Directory.GetFiles(solutions, "*.cs") do
            if Regex.IsMatch(File.ReadAllText(file), @"(?m)^\s*#|\b(Prove|LoopProof|PROOF|CONTRACTS_FULL|Contract)\b") then
                failwithf "Keep proof annotations and conditional compilation out of %s" file
        match options with
        | [] -> check dir solutions []
        | ["--mistake"] ->
            let changed = Directory.CreateDirectory(Path.Combine(dir, "mutants")).FullName
            for path in Directory.GetFiles(solutions, "*.cs") do File.Copy(path, Path.Combine(changed, Path.GetFileName(path)))
            let mistakes =
                [ "Trees", "sum > best", "sum >= best", "FirstHighestTotal"
                  "Graphs", "Visit(r, c + 1, next)", "Visit(r, c - 1, next)", "MinimumDistance"
                  "BinarySearch", "nums[mid] < nums[mid + 1]", "nums[mid] > nums[mid + 1]", "StrictPeak" ]
            for topic, before, after, _ in mistakes do
                let file = Path.Combine(changed, topic + ".cs")
                let text = File.ReadAllText(file)
                if text.Split(before, StringSplitOptions.None).Length <> 2 then failwithf "Expected one match for %s" before
                File.WriteAllText(file, text.Replace(before, after))
            check dir changed [for _, _, _, claim in mistakes -> claim]
        | _ -> failwith "Usage: dotnet fsi scripts/prove/leetcode/check.fsx [--width 32|64] [--mistake]"
    finally
        work.Delete(true)

main ()
