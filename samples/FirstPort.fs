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

// docs:loop-leaks
let headings = [| "For Ann\n"; "For Ben\n" |]

let repeat copies (text: string) =
    let before = GC.GetTotalAllocatedBytes(true)
    let mutable length = 0
    for i in 0 .. copies - 1 do
        let copy = headings[i % 2] + text
        length <- length + copy.Length
    let grew = GC.GetTotalAllocatedBytes(true) - before
    let growth = if grew > 0L then "every round" else "0"
    printfn "%d reports: the heap grew %s" copies growth
    length
// docs:end

// docs:loop-scope
let repeatScoped copies (text: string) =
    let before = GC.GetTotalAllocatedBytes(true)
    let mutable length = 0
    for i in 0 .. copies - 1 do
        let heading = headings[i % 2]
        use scope = Temporary.Open()
        let copy = heading + text
        length <- length + copy.Length
    let grew = GC.GetTotalAllocatedBytes(true) - before
    printfn "%d reports in a scope: the heap grew %d" copies grew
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
        let copies = if args.Length = 0 then 1000 else Int32.Parse(args[0])
        if copies <= 0 || copies > Int32.MaxValue / 72 then
            raise (ArgumentOutOfRangeException("copies"))
        let scopedOnly = args.Length > 1 && args[1] = "scoped-only"
        let expected = copies * 72
        let text = report notes 3
        let unscopedOk = scopedOnly || repeat copies text = expected
        let scoped = repeatScoped copies text
        recover ()
        File.Delete notes |> ignore
        if unscopedOk && scoped = expected then 0 else 1
