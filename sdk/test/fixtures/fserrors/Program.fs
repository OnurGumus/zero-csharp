// The F# examples of docs/how-to/errors/ that use ordinary handlers.
// samples/ is built by bflat itself, which doesn't run them: the SDK does.
open System
open System.IO
open System.Threading

File.WriteAllText("a.txt", "first")
File.WriteAllText("c.txt", "third")

// docs:copy
let copy (from: string) (``to``: string) =
    use source = new FileStream(from, FileMode.Open, FileAccess.Read)
    use target = new FileStream(``to``, FileMode.Create)
    source.CopyTo(target)

for name in [ "a.txt"; "b.txt"; "c.txt" ] do
    try
        copy name (name + ".bak")
        printfn "copied %s" name
    with :? IOException as e ->
        printfn "skipped %s: %s" name e.Message
// docs:end

// docs:value
for text in [ "42"; "forty" ] do
    try
        printfn "%s is %d" text (Int32.Parse text)
    with :? FormatException as e ->
        printfn "%s: %s" text e.Message
// docs:end

let load (path: string) =
    if File.ReadAllText path = "bad" then raise (FormatException "bad text")

// docs:finally
let import (text: string) =
    File.WriteAllText("import.tmp", text)
    try
        load "import.tmp"
    finally
        File.Delete "import.tmp" // runs either way
// docs:end

import "good"
try import "bad"
with :? FormatException as e -> printfn "import: %s" e.Message
printfn "import.tmp is there: %b" (File.Exists "import.tmp")

// docs:cases
let explain (work: unit -> unit) =
    try
        work ()
        "it worked"
    with
    | :? FileNotFoundException -> "the file is missing"
    | :? IOException as e when e.Message.Length < 40 -> e.Message
    | :? IOException -> "the disk or the network failed"
    | Failure message -> "failwith said: " + message
// docs:end

printfn "%s" (explain (fun () -> copy "b.txt" "b.txt.bak"))
printfn "%s" (explain (fun () -> raise (IOException "disk full")))
printfn "%s" (explain (fun () -> raise (IOException(String('x', 50)))))
printfn "%s" (explain (fun () -> failwith "no"))
printfn "%s" (explain ignore)

// docs:as-value
match Catch.result (fun () -> copy "b.txt" "b.txt.bak") with
| Ok () -> ()
| Error e -> printfn "failed: %s" e.Message
// docs:end

let noText () : string = null

// docs:null
try
    printfn "%d" (noText().Length)
with :? NullReferenceException ->
    printfn "there was no text"
// docs:end

// docs:slot
let withSlot (slots: SemaphoreSlim) (work: unit -> unit) =
    slots.Wait()
    try
        work ()
    finally
        slots.Release() |> ignore
// docs:end

let slots = new SemaphoreSlim(1)
for _ in 1 .. 3 do
    try withSlot slots (fun () -> raise (IOException "no disk"))
    with :? IOException -> ()
printfn "free slots: %d" slots.CurrentCount

// docs:scope
let backUp (name: string) =
    try
        copy name (name + ".bak")
        true
    with :? IOException as e ->
        printfn "skipped %s: %s" name e.Message
        false

[<Safety "only true or false leaves the scope">]
let tryBackUp (work: Arena) (name: string) =
    arena work {
        return backUp name
    }   // the new name, the streams and the exception are freed here
// docs:end

let work = Arena.Create(16un * 1024un)
for name in [ "a.txt"; "b.txt"; "c.txt" ] do
    if tryBackUp work name then printfn "copied %s" name

let growth (run: unit -> unit) =
    run ()
    let before = GC.GetTotalAllocatedBytes()
    for _ in 1 .. 100 do run ()
    GC.GetTotalAllocatedBytes() - before

printfn "files left %d" (growth (fun () -> tryBackUp work "a.txt" |> ignore))

// docs:retry
let connect (host: string) : unit =
    if host = "" then raise (ArgumentException "no host")
    raise (IOException(String.Concat("no answer from ", host)))

let tryConnect host =
    try
        connect host
        true
    with :? IOException -> false // the exception is the arena's: use it here

// Tries up to limit times. What an attempt makes, the exception and its
// message included, goes to the arena, and the end of the scope frees it:
// nothing else ever would.
[<Safety "only true or false leaves the scope">]
let retry (attempts: Arena) host limit =
    let mutable failed = 0
    while failed < limit && not (arena attempts { return tryConnect host }) do
        failed <- failed + 1
    failed
// docs:end

let attempts = Arena.Create()
printfn "failed %d times" (retry attempts "example.org" 3)
printfn "retries left %d" (growth (fun () -> retry attempts "example.org" 3 |> ignore))
// Another type of exception must outlive the arena's memory.
try retry attempts "" 3 |> ignore
with :? ArgumentException as e ->
    retry attempts "example.org" 3 |> ignore
    printfn "stopped: %s" e.Message
