// The F# tabs of docs/from-dotnet/first-port.md. The SDK tests compare the
// native output with FirstPort.cs and run the same source on .NET.
open System
open System.Collections.Generic
open System.IO

let notes = "notes.tmp"
let missing = "missing.tmp"

// docs:count
let separators = [| ' '; '\n'; '\r'; ','; '.' |]

let countWords (path: string) =
    let text = File.ReadAllText path
    let counts = Dictionary<string, int>()
    for word in text.Split(separators, StringSplitOptions.RemoveEmptyEntries) do
        let key = word.ToLowerInvariant()
        let _, n = counts.TryGetValue key
        counts[key] <- n + 1
    counts
// docs:end

// docs:report
let report path top =
    let counts = countWords path
    let common =
        counts
        |> Seq.sortBy (fun p -> -p.Value, p.Key)
        |> Seq.truncate top

    let mutable text = sprintf "%d different words in %s\n" counts.Count path
    for p in common do
        text <- text + sprintf "  %-5s %2d\n" p.Key p.Value
    text
// docs:end

let runOnce () =
    // docs:run-once
    Console.Write(report notes 3)
    // docs:end

let repeat () =
    // docs:loop-leaks
    let before = GC.GetTotalAllocatedBytes()
    let mutable length = 0
    for _ in 1 .. 1000 do
        length <- length + (report notes 3).Length
    let grew = GC.GetTotalAllocatedBytes() - before
    let growth = if grew > 0L then "every round" else "0"
    printfn "1000 reports: the heap grew %s" growth
    // docs:end
    length

// docs:loop-scope
[<Safety "only a number leaves each scope, nothing made in it">]
let repeatScoped () =
    let work = Arena.Create(16384un)
    let before = GC.GetTotalAllocatedBytes()
    let mutable length = 0
    for _ in 1 .. 1000 do
        use _ = work.OpenObjectScope()
        length <- length + (report notes 3).Length
    let grew = GC.GetTotalAllocatedBytes() - before
    work.Destroy()
    printfn "1000 reports in a scope: the heap grew %d" grew
    length
// docs:end

let original () =
    // docs:try-catch
    try
        Console.Write(report missing 3)
    with :? FileNotFoundException ->
        printfn "no report: %s isn't there" missing
    // docs:end

let recover () =
    // docs:catch-run
    match Catch.Run(fun () -> Console.Write(report missing 3)) with
    | null -> ()
    | :? FileNotFoundException -> printfn "no report: %s isn't there" missing
    | error -> raise error
    // docs:end

[<EntryPoint>]
let main args =
    if args = [| "try" |] then
        original ()
        0
    else
        File.WriteAllText(notes,
            "The cat sat on the mat.\nThe dog sat on the log.\nThe end.\n")
        runOnce ()
        let unscoped = repeat ()
        let scoped = repeatScoped ()
        recover ()
        File.Delete notes |> ignore
        if unscoped = 64000 && scoped = unscoped then 0 else 1
