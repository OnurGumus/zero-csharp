module Program

open System
open System.Threading
open System.Threading.Tasks

// docs:pause
let pause (milliseconds: int) (stop: CancellationToken) =
    use scope = Temporary.Open()
    Fiber.Sleep(int64 milliseconds, stop)
// docs:end

// docs:news
let printNews (name: string) (limit: int) (stop: CancellationToken) =
    use scope = Temporary.Open()
    let start = Environment.TickCount64
    let page = name + " page"
    let mutable part = 0
    let mutable waiting = true
    while waiting && part < 5 do
        let left = int64 limit - (Environment.TickCount64 - start)
        waiting <-
            left > 0L &&
            Fiber.Sleep((if left < 10L then left else 10L), stop) &&
            Environment.TickCount64 - start < int64 limit
        if waiting then part <- part + 1
    Console.WriteLine(if waiting then page else "gave up")
// docs:end

// docs:load
let load (limit: int) = task {
    if limit <= 0 then return 0
    else
        let start = Environment.TickCount64
        let page = "news page".ToUpperInvariant()
        do! Temporary.Delay(if limit < 50 then limit else 50)
        if Environment.TickCount64 - start >= int64 limit then return 0
        else return page.Length
}
// docs:end

// docs:request
let readPages () = task {
    let handler = Temporary.AsyncHandler(fun limit -> load limit)
    let! first = handler.RunAsync(20)
    let! second = handler.RunAsync(2000)
    return first + second
}
// docs:end

// docs:work
let work (stop: CancellationToken) =
    use scope = Temporary.Open()
    use timer = new PeriodicTimer(TimeSpan.FromMilliseconds(5.0))
    let mutable steps = 0
    while not stop.IsCancellationRequested && timer.WaitForNextTick() do
        if not stop.IsCancellationRequested then steps <- steps + 1
    steps
// docs:end

// docs:cook
let cook (name: string) (milliseconds: int) =
    use scope = Temporary.Open()
    let label = name + " for table 4"
    Fiber.Sleep(int64 milliseconds)
    Console.WriteLine(label + ": ready")
// docs:end

// docs:meal
let tea = Action<int>(cook "tea")
let toast = Action<int>(cook "toast")

let meal () =
    Fiber.Spawn(30, tea) |> ignore
    Fiber.Spawn(10, toast) |> ignore
    Fiber.Run()
// docs:end

#if REJECT
let mutable saved: obj = null

let badDelay (token: CancellationToken) =
    use scope = Temporary.Open()
    Task.Delay(50, token) |> ignore

let badWait (task: Task) (token: CancellationToken) =
    use scope = Temporary.Open()
    task.WaitAsync(token) |> ignore

let badRace (tasks: Task[]) =
    use scope = Temporary.Open()
    Task.WhenAny(tasks) |> ignore

let badSource () =
    use scope = Temporary.Open()
    use source = new CancellationTokenSource(10)
    ()

let badRegister (token: CancellationToken) (callback: Action) =
    use scope = Temporary.Open()
    token.Register(callback) |> ignore

let badOuter (timer: PeriodicTimer) =
    use scope = Temporary.Open()
    timer.WaitForNextTick() |> ignore

let badAsync () =
    use scope = Temporary.Open()
    use timer = new PeriodicTimer(TimeSpan.FromMilliseconds(5.0))
    timer.WaitForNextTickAsync() |> ignore

let badProvider (clock: TimeProvider) =
    use scope = Temporary.Open()
    use timer = new PeriodicTimer(TimeSpan.FromSeconds(1.0), clock)
    ()

let badSave () =
    use scope = Temporary.Open()
    use timer = new PeriodicTimer(TimeSpan.FromMilliseconds(5.0))
    saved <- timer

let badAfter () =
    use scope = Temporary.Open()
    let result = "value".ToUpperInvariant()
    Fiber.Sleep(1L)
    result
#endif

let round (stop: CancellationToken) =
    if not (pause 1 stop) then exit 1
    printNews "news" 1 stop
    printNews "news" 2000 stop
    let before = GC.GetTotalAllocatedBytes()
    for _ in 1 .. 100 do
        if not (pause 0 stop) then exit 2
    if GC.GetTotalAllocatedBytes() <> before then exit 3

let interrupted (stop: CancellationToken) =
    if pause 10000 stop || pause 1 stop || work stop <> 0 then exit 4
    printNews "news" 2000 stop

let count (stop: CancellationToken) =
    let steps = work stop
    if steps <= 0 || not stop.IsCancellationRequested then exit 5

[<EntryPoint>]
let main _ =
    use source = new CancellationTokenSource()
    let mutable notified = false
    use older = source.Token.Register(Action(fun () -> notified <- true))
    Fiber.Spawn(source.Token, Action<CancellationToken>(round)) |> ignore
    Fiber.Run()
    source.Cancel()
    if not notified then exit 11

    use cancel = new CancellationTokenSource()
    Fiber.Spawn(cancel.Token, Action<CancellationToken>(interrupted)) |> ignore
    Fiber.Spawn(cancel.Token, Action<CancellationToken>(count)) |> ignore
    Fiber.Spawn(cancel, Action<CancellationTokenSource>(fun s ->
        Fiber.Sleep(20L)
        s.Cancel())) |> ignore
    Fiber.Run()

    meal ()
    if (readPages ()).Result <> 9 then exit 6
    let handler = Temporary.AsyncHandler(fun limit -> load limit)
    if handler.RunAsync(0).Result <> 0 || handler.RunAsync(1).Result <> 0 then exit 7
    let before = GC.GetTotalAllocatedBytes()
    for _ in 1 .. 100 do
        if handler.RunAsync(1).Result <> 0 then exit 8
    if handler.Outstanding <> 0 || handler.Completed <> 102L then exit 9
    if GC.GetTotalAllocatedBytes() <> before then exit 10
    Console.WriteLine("waits passed")
    0
