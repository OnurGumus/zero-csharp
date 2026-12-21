module Program

open System
open System.Threading.Tasks

#if SAVE_FIELD
let mutable saved = ""
#endif
#if SAVE_BYTES
let mutable saved : byte[] = null
#endif

let copy (id: int) = task {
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
    return bytes.Length + fields[0].Substring(1).ToLower().Length
}

[<EntryPoint>]
let main _ =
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
    0
