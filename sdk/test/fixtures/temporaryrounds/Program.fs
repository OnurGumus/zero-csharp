module Program
open System
open System.Threading
open System.Threading.Tasks

// docs:ticks
let threeTicks () =
    use scope = Temporary.Open()
    use timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10.0))
    let mutable ticks = 0
    while ticks < 3 && timer.WaitForNextTick() do
        ticks <- ticks + 1
    ticks
// docs:end

// docs:delays
let countPauses (count: int) = task {
    let mutable doneCount = 0
    while doneCount < count do
        do! Temporary.Delay(10)
        doneCount <- doneCount + 1
    return doneCount
}
// docs:end

// docs:events
type FiveTicks() =
    let timer = new System.Timers.Timer(20.0)
    let mutable ticks = 0

    do timer.Elapsed.Add(fun _ ->
        ticks <- ticks + 1
        if ticks = 5 then timer.Stop())

    member _.Run() =
        ticks <- 0
        timer.Start()
        Fiber.Run()
        ticks

    interface IDisposable with
        member _.Dispose() = timer.Dispose()
// docs:end

// docs:counter
let addFive (total: FiberChannel<int>) =
    for _ in 1 .. 5 do
        let mutable n = 0
        total.Receive(&n) |> ignore
        Fiber.Sleep(1)
        total.Send(n + 1)

let addTen () =
    use scope = Temporary.Open()
    let total = FiberChannel<int>(1)
    total.Send(0)
    let add = Action<FiberChannel<int>>(addFive)
    Fiber.Spawn(total, add) |> ignore
    Fiber.Spawn(total, add) |> ignore
    Fiber.Run()
    let mutable result = 0
    total.Receive(&result) |> ignore
    result
// docs:end

// docs:hits
let addHit = Action<int[], int>(fun hits _ ->
    Interlocked.Increment(&hits[0]) |> ignore)

let countHits (hits: int[]) =
    hits[0] <- 0
    Parallel.For(0, 100_000, hits, addHit)
    hits[0]
// docs:end

#if REJECT
let mutable saved: obj = null
let badSave (channel: FiberChannel<int>) = saved <- channel

let publish () =
    use scope = Temporary.Open()
    let data = FiberChannel<int>(1)
    let saveParent = Action<FiberChannel<int>>(badSave)
    Fiber.Spawn(data, saveParent) |> ignore
    Fiber.Run()

let badOuter (channel: FiberChannel<int>) =
    use scope = Temporary.Open()
    Fiber.Spawn(channel, Action<FiberChannel<int>>(addFive)) |> ignore
    Fiber.Run()

let badLoop (n: int) = task {
    let mutable i = 0
    while i < n do
        do! Temporary.Delay(1)
        saved <- ResizeArray<int>()
        i <- i + 1
    return i
}

let badWait (n: int) = task {
    let mutable i = 0
    while i < n do
        do! Task.Delay(1)
        i <- i + 1
    return i
}

let badGuard (n: int) = task {
    let mutable i = 0
    while (saved <- ResizeArray<int>(); i < n) do
        do! Temporary.Delay(1)
        i <- i + 1
    return i
}

let badCell (n: int) = task {
    let mutable text = "a"
    do! Temporary.Delay(n)
    text <- text + "b"
    return text.Length
}

let reject () =
    Temporary.AsyncHandler(fun n -> badLoop n) |> ignore
    Temporary.AsyncHandler(fun n -> badWait n) |> ignore
    Temporary.AsyncHandler(fun n -> badGuard n) |> ignore
    Temporary.AsyncHandler(fun n -> badCell n) |> ignore
#endif

[<EntryPoint>]
let main _ =
    let pauses = Temporary.AsyncHandler(fun n -> countPauses n)
    use events = new FiveTicks()
    let hits = [| 0 |]
    let mutable before = 0L
    for i in 0 .. 10 do
        if threeTicks () <> 3 then exit 1
        if pauses.RunAsync(3).Result <> 3 || pauses.Outstanding <> 0 then exit 2
        if events.Run() <> 5 then exit 3
        if addTen () <> 10 || Fiber.Count <> 0 then exit 4
        if countHits hits <> 100_000 then exit 5
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
        if GC.GetTotalAllocatedBytes() <> before then exit 6
    Console.WriteLine("rounds passed")
    0
