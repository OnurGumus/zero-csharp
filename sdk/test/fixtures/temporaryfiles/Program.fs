module Program

open System
open System.IO
open System.Threading.Tasks

#if SAVE_FIELD
let mutable saved = ""
#endif
#if SAVE_BYTES || SAVE_BUFFER
let mutable saved : byte[] = null
#endif

let copy (id: int) = task {
#if SAVE_BUFFER
    saved <- Array.zeroCreate id
#endif
    let! (line: string) = File.ReadAllTextAsync("order.txt")
    let fields = line.Trim(' ', '\t').Replace(';', ',').Split(',')
    let name = fields[0].ToUpperInvariant()
    do! File.WriteAllTextAsync("ticket.txt", name)
    let count = fields[1].TrimStart().TrimEnd()
    do! File.AppendAllTextAsync("ticket.txt", ": " + count)
    let! (bytes: byte[]) = File.ReadAllBytesAsync("ticket.txt")
#if SAVE_FIELD
    saved <- fields[0]
#endif
#if SAVE_BYTES
    saved <- bytes
#endif
#if DROP_READ
    File.ReadAllTextAsync("order.txt") |> ignore
#endif
#if DROP_WRITE
    File.WriteAllBytesAsync("copy.txt", bytes) |> ignore
#endif
#if LATER
    let pending = File.WriteAllTextAsync("ticket.txt", name)
    do! Task.Yield()
    do! pending
#endif
    do! File.WriteAllBytesAsync("copy.txt", bytes)
    do! Task.Yield()
    if id = 0 then
        Console.Write("Ticket ")
        Console.Write(id)
        Console.Write(": ")
        Console.Write(name)
        Console.Write(" x ")
        Console.WriteLine(count)
        Console.WriteLine(1.5M)
        Console.WriteLine(42L)
    return bytes.Length + fields[0].Substring(1).ToLower().Length
}

#if FILE_OOM || FILE_OOM_RAW_JOB
let write (id: int) = task {
    if id = 0 then
        return 0
    else
        do! File.WriteAllTextAsync("join.txt", " apple ".Trim())
        return id
}
#endif

// docs:save
let save (size: int) = task {
    let data: byte[] = Array.zeroCreate size
    do! File.WriteAllBytesAsync("big.tmp", data)
    let! (back: byte[]) = File.ReadAllBytesAsync("big.tmp")
    return back.Length
}
// docs:end

// docs:show
type ReadStatus = Shown = 0 | Missing = 1 | Failed = 2

let show (id: int) = task {
    let path = if id = 0 then "note.txt" else "other.txt"
    let! (text: string) = File.ReadAllTextAsync(path)
    Console.WriteLine(text)
    return text.Length
}

let tryShow (id: int) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        let reader = Temporary.AsyncHandler(fun n -> show n)
        reader.RunAsync(id).Result |> ignore))
    match error with
    | null -> ReadStatus.Shown
    | :? FileNotFoundException -> ReadStatus.Missing
    | _ -> ReadStatus.Failed
// docs:end

[<EntryPoint>]
let main _ =
#if FILE_OOM || FILE_OOM_RAW_JOB
    let writer = Temporary.AsyncHandler(fun id -> write id)
    File.WriteAllText("join.txt", "old")
    let waiting = writer.RunAsync(7)
    if waiting.IsCompleted || writer.Outstanding <> 1 then failwith "early cleanup"
    let failure = Catch.Run(Action(fun () -> waiting.Result |> ignore))
    if not (failure :? OutOfMemoryException) || writer.Outstanding <> 0 ||
       writer.LiveCapacity <> 0un || writer.Completed <> 1L then failwith "join"
    if File.ReadAllText("join.txt") <> "apple" then failwith "lost write"
    if writer.RunAsync(0).Result <> 0 then failwith "reuse"
#else
    File.WriteAllText("order.txt", "\tapple; 3 ")
    let handler = Temporary.AsyncHandler(fun id -> copy id)
    if handler.RunAsync(0).Result <> 12 then failwith "warmup"
    let created = Temporary.AsyncHandler.ArenasCreated
    let heap = GC.GetTotalAllocatedBytes()
    for i in 1..32 do
        if handler.RunAsync(i).Result <> 12 then failwith "copy"
#if MEASURE
    if Temporary.AsyncHandler.ArenasCreated <> created then failwith "arena churn"
    if GC.GetTotalAllocatedBytes() <> heap then failwith "heap grew"
#endif
    if handler.Outstanding <> 0 || handler.Completed <> 33L then failwith "rounds"
    if File.ReadAllText("copy.txt") <> "APPLE: 3" then failwith "content"

    let writer = Temporary.AsyncHandler(fun size -> save size)
    if writer.RunAsync(0).Result <> 0 then failwith "empty"
    File.WriteAllText("note.txt", "hello")
    if tryShow 0 <> ReadStatus.Shown then failwith "show"
    File.Delete("note.txt")
    if tryShow 0 <> ReadStatus.Missing then failwith "missing"
    let size = 65_537
    if writer.RunAsync(size).Result <> size then failwith "write"
    let before = GC.GetTotalAllocatedBytes()
    for _ in 1..32 do
        if writer.RunAsync(size).Result <> size then failwith "reuse"
        if tryShow 0 <> ReadStatus.Missing then failwith "retry"
#if MEASURE
    if GC.GetTotalAllocatedBytes() <> before then failwith "buffer heap grew"
#endif
    if writer.Outstanding <> 0 || writer.LiveCapacity <> 0un ||
       writer.Completed <> 34L then failwith "cleanup"
    File.Delete("big.tmp")
#endif
    0
