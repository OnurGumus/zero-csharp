module Program
open System
open System.IO

// docs:turns
type Log() =
    member val Entries: int[] = Array.zeroCreate 9
    member val Started = 0 with get, set
    member val Count = 0 with get, set

let takeTurns (log: Log) =
    log.Started <- log.Started + 1
    let id = log.Started
    for _ in 1 .. 3 do
        log.Entries.[log.Count] <- id
        log.Count <- log.Count + 1
        Fiber.Yield()

let printTurns () =
    use scope = Temporary.Open()
    let log = Log()
    let worker = Action<Log>(takeTurns)
    Fiber.Spawn(log, worker) |> ignore
    Fiber.Spawn(log, worker) |> ignore
    Fiber.Spawn(log, worker) |> ignore
    Fiber.Run()
    for i in 0 .. log.Count - 1 do
        Console.Write(log.Entries.[i])
    Console.WriteLine()
// docs:end

// docs:stages
type Stages() =
    member val Numbers = FiberChannel<int>(4)
    member val Squares = FiberChannel<int>()
    member val Total = 0 with get, set

let produce (p: Stages) =
    for i in 1 .. 100 do p.Numbers.Send(i)
    p.Numbers.Close()

let square (p: Stages) =
    let mutable n = 0
    while p.Numbers.Receive(&n) do p.Squares.Send(n * n)
    p.Squares.Close()

let add (p: Stages) =
    let mutable n = 0
    while p.Squares.Receive(&n) do p.Total <- p.Total + n
// docs:end

// docs:pipeline
let pipeline () =
    use scope = Temporary.Open()
    let p = Stages()
    let send = Action<Stages>(produce)
    let transform = Action<Stages>(square)
    let sum = Action<Stages>(add)
    Fiber.Spawn(p, send) |> ignore
    Fiber.Spawn(p, transform) |> ignore
    Fiber.Spawn(p, sum) |> ignore
    Fiber.Run()
    p.Total
// docs:end

// docs:transfer
type Transfer(pipe: Pipe) =
    member val Pipe = pipe
    member val Total = 0 with get, set

let write (job: Transfer) =
    job.Pipe.Write("line number 1\n") |> ignore
    job.Pipe.Write("line number 2\n") |> ignore
    job.Pipe.Write("line number 3\n") |> ignore
    job.Pipe.Close()

let read (job: Transfer) =
    use scope = Temporary.Open()
    let buffer = Array.zeroCreate<byte> 100
    let mutable n = job.Pipe.Read(Span<byte>(buffer))
    while n > 0 do
        job.Total <- job.Total + n
        n <- job.Pipe.Read(Span<byte>(buffer))
// docs:end

// docs:pipe
let sendLines (work: Arena) =
    use scope = Temporary.Open(work)
    let job = Transfer(Pipe(work, 16))
    let send = Action<Transfer>(write)
    let receive = Action<Transfer>(read)
    Fiber.Spawn(job, send) |> ignore
    Fiber.Spawn(job, receive) |> ignore
    Fiber.Run()
    job.Total
// docs:end

// docs:streams
let writeStream (job: Transfer) =
    use scope = Temporary.Open()
    use output = job.Pipe.AsStream()
    for _ in 1 .. 10 do output.Write(ReadOnlySpan<byte>("0123456789"B))

let readStream (job: Transfer) =
    use scope = Temporary.Open()
    use input = job.Pipe.AsStream()
    use copy = new MemoryStream()
    input.CopyTo(copy)
    job.Total <- int copy.Length

let copyBytes (work: Arena) =
    use scope = Temporary.Open(work)
    let job = Transfer(Pipe(work, 16))
    let send = Action<Transfer>(writeStream)
    let receive = Action<Transfer>(readStream)
    Fiber.Spawn(job, send) |> ignore
    Fiber.Spawn(job, receive) |> ignore
    Fiber.Run()
    job.Total
// docs:end

#if REJECT
let mutable saved: obj = null

let badMissing () =
    use scope = Temporary.Open()
    Fiber.Spawn(Stages(), Action<Stages>(produce)) |> ignore

let badBranch stop =
    use scope = Temporary.Open()
    Fiber.Spawn(Stages(), Action<Stages>(produce)) |> ignore
    if not stop then Fiber.Run()

let badGap (name: string) =
    use scope = Temporary.Open()
    Fiber.Spawn(Stages(), Action<Stages>(produce)) |> ignore
    Console.WriteLine(name)
    Fiber.Run()

let badYield () =
    use scope = Temporary.Open()
    Fiber.Spawn(Log(), Action<Log>(takeTurns)) |> ignore
    Fiber.Yield()
    Fiber.Run()

let badAction (worker: Action<Stages>) =
    use scope = Temporary.Open()
    Fiber.Spawn(Stages(), worker) |> ignore
    Fiber.Run()

let badOuter (stages: Stages) =
    use scope = Temporary.Open()
    Fiber.Spawn(stages, Action<Stages>(produce)) |> ignore
    Fiber.Run()

let badArena (work: Arena) (other: Arena) =
    use scope = Temporary.Open(work)
    Pipe(other, 16).Close()

let badSend (channel: FiberChannel<string>) (name: string) =
    use scope = Temporary.Open()
    channel.Send(name + "!")

let badPipe (pipe: Pipe) =
    use scope = Temporary.Open()
    saved <- pipe.AsStream()

let badLog (log: Log) =
    Fiber.Yield()
    saved <- log.Entries

let saveEntries () =
    use scope = Temporary.Open()
    Fiber.Spawn(Log(), Action<Log>(badLog)) |> ignore
    Fiber.Run()

let badSave (p: Stages) = saved <- p

let saveParent () =
    use scope = Temporary.Open()
    Fiber.Spawn(Stages(), Action<Stages>(badSave)) |> ignore
    Fiber.Run()

type Box() =
    member val Buffer: byte[] = null with get, set

let badBuffer (box: Box) =
    use scope = Temporary.Open()
    box.Buffer <- Array.zeroCreate<byte> 8

let badNested (box: Box) =
    use scope = Temporary.Open()
    saved <- box

let publishBorrowedState () =
    use scope = Temporary.Open()
    Fiber.Spawn(Box(), Action<Box>(badNested)) |> ignore
    Fiber.Run()

let badBefore (box: Box) =
    saved <- box
    use scope = Temporary.Open()
    Console.WriteLine("before")

let badAfter (box: Box) =
    (use scope = Temporary.Open()
     Console.WriteLine("after"))
    saved <- box

let badPre () =
    use scope = Temporary.Open()
    Fiber.Spawn(Box(), Action<Box>(badBefore)) |> ignore
    Fiber.Run()

let badPost () =
    use scope = Temporary.Open()
    Fiber.Spawn(Box(), Action<Box>(badAfter)) |> ignore
    Fiber.Run()
#endif

[<EntryPoint>]
let main _ =
    let work = Arena.Create(16384un)
    if pipeline () <> 338350 || sendLines work <> 42 ||
       copyBytes work <> 100 then exit 1
    printTurns ()
    let used = work.Used
    let before = GC.GetTotalAllocatedBytes()
    for _ in 1 .. 100 do
        printTurns ()
        if pipeline () <> 338350 then exit 2
        if sendLines work <> 42 then exit 3
        if copyBytes work <> 100 then exit 4
        if work.Used <> used || Fiber.Count <> 0 then exit 5
    if GC.GetTotalAllocatedBytes() <> before then exit 6
    Console.WriteLine("channels passed")
    0
