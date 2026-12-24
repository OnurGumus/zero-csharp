module Program
open System
open System.Threading
open System.Threading.Tasks

#if INJECTION
type Injected() =
    member _.Value = 3

let injected () =
    use provider =
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions
            .AddScoped<Injected>(Microsoft.Extensions.DependencyInjection.ServiceCollection())
        |> Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider
    use scope = provider.CreateScope()
    (Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Injected>
        scope.ServiceProvider)
        .Value
#endif

#if LEAK || HELPER_LEAK
let mutable saved = ResizeArray<int>()
#endif

let resume = TaskCompletionSource<int>()

let rec readAsync (id: int) : Task<int> = task {
    let values = ResizeArray<int>()
    values.Add(id)
    do! Task.Yield()
#if HELPER_LEAK
    saved <- values
#endif
#if HELPER_DETACH
    Task.Run(Action(fun () -> ())) |> ignore
#endif
#if HELPER_CYCLE
    let! more = readAsync id
    values.Add(more)
#endif
    if id = -9 then
        let! value = resume.Task
        values.Add(value)
    if id = -2 then raise (InvalidOperationException(String.Concat("af", "ter")))
    return values.[0]
}

let offsetAsync () = task {
    do! Task.Yield()
    return 0
}

let loadAsync (id: int) = task {
    let! offset = offsetAsync ()
    let! value = readAsync (id + offset)
    return value
}

let handle (id: int) = task {
    let items = ResizeArray<int>()
    items.Add(id)
    if id = -1 then raise (InvalidOperationException("before"))
    if id = 0 then return 0
    else
        do! Task.Yield()
        let! loaded = loadAsync id
        items.Add(loaded)
#if HELPER_DROP
        loadAsync id |> ignore
#endif
#if HELPER_AWAITER
        (loadAsync id).GetAwaiter().IsCompleted |> ignore
#endif
#if HELPER_LATER
        let pending = loadAsync id
        do! Task.Yield()
        let! extra = pending
        items.Add(extra)
#endif
#if LEAK
        saved <- items
#endif
#if DETACH
        Task.Run(Action(fun () -> ())) |> ignore
#endif
#if THREAD
        Task.RunOnThread(Action(fun () -> ())) |> ignore
#endif
#if FIBER
        Fiber.Spawn(1, Action<int>(fun _ -> ())) |> ignore
#endif
#if OPAQUE
        // The object overload can invoke arbitrary ToString implementations.
        Console.WriteLine(items)
#endif
#if REGISTER
        Temporary.Delay(1).GetAwaiter().OnCompleted(null)
#endif
#if IGNORE
        Task.Delay(10) |> ignore
#endif
        do! Task.Yield()
        let copy = ResizeArray<int>()
        copy.Add(items.[0])
        return copy.[0] + items.Count
}

type ManualClock() =
    let tick = TaskCompletionSource<int>()
    let mutable remaining = 0
    member _.Advance(ms) =
        remaining <- remaining - ms
        if remaining = 0 then tick.SetResult(0)
    interface ITimeProvider with
        member _.Schedule(ms) =
            remaining <- ms
            tick.Task :> Task

let provider : ITimeProvider = ManualClock() :> ITimeProvider

let manual (id: int) = task {
    do! Temporary.Delay(0, provider)
    do! Temporary.Delay(10, provider)
    return id
}

let testManual () =
    let clock = provider :?> ManualClock
    let handler = Temporary.AsyncHandler(fun id -> manual id)
    let waiting = handler.RunAsync(42)
    clock.Advance(9)
    Fiber.Run()
    if waiting.IsCompleted then failwith "early wake"
    clock.Advance(1)
    if waiting.Result <> 42 then failwith "manual delay"
    clock.Advance(10)

let timed (id: int) = task {
    let items = ResizeArray<int>()
    items.Add(id)
    do! Temporary.Delay(0)
    if id = 0 then return items.[0]
    else
        do! Temporary.Delay(1)
        if id < 0 then raise (InvalidOperationException("timer"))
        items.Add(3)
        return items.[0] + items.[1]
}

// docs:await-helper
let loadDishAsync (dish: int) = task {
    do! Task.Yield()
    return dish
}

let countOrderAsync (dish: int) = task {
    let order = ResizeArray<int>()
    order.Add(dish)
    let! other = loadDishAsync dish
    order.Add(other)
    return order.Count
}
// docs:end

// docs:async-order
let countAsync (dish: int) = task {
    let order = ResizeArray<int>()
    order.Add(dish)
    do! Task.Yield()
    order.Add(dish)
    return order.Count
}
// docs:end

let gate = TaskCompletionSource<int>()

let child (id: int) (token: CancellationToken) = task {
    let items = ResizeArray<int>()
    items.Add(id)
    if id = -4 then raise (InvalidOperationException("launch"))
    if id = -6 then
        do! Temporary.Delay(1)
        return items.[0]
    elif id < 0 then
        let! value = gate.Task
        return value + items.[0]
    else
        do! Task.Yield()
        if id = 0 then raise (InvalidOperationException("child"))
        token.ThrowIfCancellationRequested()
        return items.[0]
}

let parent (group: Temporary.Group) (id: int) = task {
    let first = group.Run(id)
    if id = -2 then raise (InvalidOperationException("parent"))
    if id = -3 then group.Run(0) |> ignore
    if id = -5 then
        group.Run(-4) |> ignore
        group.Run(2) |> ignore
    if id < 0 then return 42
    else
        let second = group.Run(1)
        let! a = first
        let! b = second
        return a + b
}

#if MEASURE
// With optimization fsc can cache both the loop and the continuation
// as stateless functions. Check fixed setup cost over different lengths.
let shared = Temporary.AsyncHandler(fun id -> countAsync id)
let discard count = task {
    for i in 1 .. count do
        let! _ = shared.RunAsync(i)
        ()
}

let cost count =
    let before = GC.GetTotalAllocatedBytes()
    (discard count).Wait()
    GC.GetTotalAllocatedBytes() - before

let stable (handler: Temporary.AsyncHandler) delta size = task {
    let mutable completed = 0L
    let mutable children = 0L
    let mutable created = 0L
    let mutable retained = 0un
    let mutable used = 0un
    let mutable capacity = 0un
    let mutable heap = 0L
    // Warm the same loop that performs both measured batches. Every
    // iteration, including the warm-up, awaits a genuinely pending call.
    for i in 1 .. 2 * size + 1 do
        let! result = handler.RunAsync(i)
        if result <> i + delta then failwith "result"
        if (result % 2) <> ((i + delta) &&& 1) || result / 2 <> ((i + delta) >>> 1) then
            failwith "arithmetic"
        if i = 1 then
            completed <- handler.Completed
            children <- handler.ChildrenCompleted
            created <- Temporary.AsyncHandler.ArenasCreated
            retained <- Temporary.AsyncHandler.RetainedCapacity
            used <- handler.PeakUsed
            capacity <- handler.PeakCapacity
            heap <- GC.GetTotalAllocatedBytes()
        if i = size + 1 || i = 2 * size + 1 then
            completed <- completed + int64 size
            if delta = 1 then children <- children + 2L * int64 size
            if created = 0L || Temporary.AsyncHandler.ArenasCreated <> created then failwith "arena churn"
            if handler.ChildrenCompleted <> children || handler.Outstanding <> 0 ||
               retained = 0un || Temporary.AsyncHandler.RetainedCapacity <> retained then failwith "child leak"
            if GC.GetTotalAllocatedBytes() <> heap then failwith "heap grew"
            if handler.Completed <> completed || handler.LiveCapacity <> 0un ||
               used = 0un || handler.PeakUsed <> used || handler.PeakCapacity <> capacity then
                failwith "arena grew"
}
#endif

// docs:request-loop
let sumOrders (handler: Temporary.AsyncHandler) count = task {
    let mutable total = 0
    for i in 1 .. count do
        let! n = handler.RunAsync(i)
        total <- total + n
    return total
}
// docs:end

// Exercise the same path with a conditional loop, an immediate result,
// and a captured integer. The first suspended wait warms the driver.
let consume (handler: Temporary.AsyncHandler) count = task {
    let mutable i = 0
    let mutable total = 0
#if MEASURE
    let mutable heap = 0L
#endif
    while i < count do
        let! n = handler.RunAsync(i)
        total <- total + n
#if MEASURE
        if i = 1 then heap <- GC.GetTotalAllocatedBytes()
        if i > 1 && GC.GetTotalAllocatedBytes() <> heap then failwith "while grew"
#endif
        i <- i + 1
    return total
}

let failInLoop (handler: Temporary.AsyncHandler) id = task {
    for i in 1 .. 2 do
        let! n = handler.RunAsync(id)
        if i = n then failwith "unexpected"
}

let stopInLoop (handler: Temporary.AsyncHandler) (token: CancellationToken) = task {
    for i in 1 .. 2 do
        let! n = handler.RunAsync(i, token)
        if n <> i + 2 then failwith "unexpected"
}

// A reference escapes here. This ordinary task loop must not be given
// an iteration arena. Its caller keeps the lists after the loop returns.
let keep (handler: Temporary.AsyncHandler) = task {
    let results = ResizeArray<ResizeArray<int>>()
    for i in 1 .. 2 do
        let! n = handler.RunAsync(i)
        let item = ResizeArray<int>()
        item.Add(n)
        results.Add(item)
    return results
}

let waitForSignal (signal: Task) = task {
    do! ValueTask(signal)
    do! ValueTask.CompletedTask
    return 7
}

let loops (handler: Temporary.AsyncHandler) =
    let signal = TaskCompletionSource<int>()
    let waitingForSignal = waitForSignal signal.Task
    if waitingForSignal.IsCompleted then failwith "signal"
    signal.SetResult(1)
    if waitingForSignal.Result <> 7 then failwith "non-generic ValueTask"
#if MEASURE
    let count = 20001
#else
    let count = 16
#endif
    if (sumOrders handler 3).Result <> 12 then failwith "orders"
    let sum = (consume handler count).Result
    if sum <> count * (count - 1) / 2 + 2 * (count - 1) then failwith "while"
    let fault = Catch.Run(Action(fun () -> (failInLoop handler -2).Wait()))
    let source = new CancellationTokenSource()
    let waiting = stopInLoop handler source.Token
    source.Cancel()
    let stopped = Catch.Run(Action(fun () -> waiting.Wait()))
    let kept = (keep handler).Result
    if kept.[0].[0] <> 3 || kept.[1].[0] <> 4 then failwith "escaped"
    if fault.Message <> "after" || not (stopped :? OperationCanceledException) then failwith "outcome"
    if handler.RunAsync(4).Result <> 6 then failwith "reuse"

let groups () =
    let make () =
        Temporary.AsyncHandler((fun g id -> parent g id), (fun id token -> child id token))
    let timer = make ()
    let early = timer.RunAsync(-6)
#if NATIVE_TEST || MEASURE
    if early.IsCompleted || timer.Outstanding <> 2 then failwith "early timer join"
#endif
    if early.Result <> 42 then failwith "timer parent"
#if NATIVE_TEST || MEASURE
    if timer.Outstanding <> 0 || timer.ChildrenCompleted <> 1L then failwith "timer child"
#endif
    let success, fault, sibling, stop = make (), make (), make (), make ()
    let source = new CancellationTokenSource()
    let launch = make ()
    let e = launch.RunAsync(-5)
    let a = success.RunAsync(-1)
    let b = fault.RunAsync(-2)
    let c = sibling.RunAsync(-3)
    let d = stop.RunAsync(-1, source.Token)
    source.Cancel()
    Fiber.Run()
    if a.IsCompleted || b.IsCompleted || c.IsCompleted || d.IsCompleted || e.IsCompleted then failwith "early join"
#if NATIVE_TEST || MEASURE
    if success.Outstanding <> 2 || success.Completed <> 0L ||
       success.LiveCapacity = 0un || sibling.ChildrenCompleted <> 1L then failwith "registration"
#endif
    gate.SetResult(5)
    let launchError = Catch.Run(Action(fun () -> e.Result |> ignore))
    if launchError.Message <> "launch" then failwith "launch"
    if a.Result <> 42 then failwith "parent"
    let parentError = Catch.Run(Action(fun () -> b.Result |> ignore))
    let childError = Catch.Run(Action(fun () -> c.Result |> ignore))
    let canceled = Catch.Run(Action(fun () -> d.Result |> ignore))
    if parentError.Message <> "parent" || childError.Message <> "child" ||
       not (canceled :? OperationCanceledException) then failwith "join"
    let reused = success.RunAsync(12)
    if gate.TrySetResult(123) || reused.Result <> 13 then failwith "late"
#if MEASURE
    (stable success 1 10000).Wait()
#endif

#if NATIVE_TEST || MEASURE
// Exercise the same bind in a bounded arena. Vary the budget to hit
// allocations between timer construction and suspension on each build.
let waitOnce (ms: int) = task {
    do! Temporary.Delay(ms)
    return ms
}

[<Safety "Drain all work before destroying the arena, even on a failed setup.">]
let tryTimerBudget budget =
    let size = unativeint budget
    let memory = Arena.Create(size, throwOnOutOfMemory = true, maxCapacity = size)
    let error = Catch.Run(Action(fun () ->
        use scope = memory.AllocateObjectsHere()
        (waitOnce 1).Result |> ignore))
    let failed = error :? OutOfMemoryException
    let unexpected = not (isNull error) && not failed
    let queued = Fiber.Count <> 0
    Fiber.Run()
    memory.Destroy()
    if unexpected then failwith "unexpected timer setup error"
    if failed && queued then failwith "failed bind left a timer queued"
    failed

let timerBudgets () =
    let mutable budget = 256
    while budget < 4096 && tryTimerBudget budget do
        budget <- budget + 16
    if budget = 256 || budget = 4096 then failwith "timer budget missed transition"
#endif

let zeroDelays () =
    let handler = Temporary.AsyncHandler(fun id -> timed id)
    // Cross the F# runner's periodic yield threshold several times.
    use source = new CancellationTokenSource()
    for i in 1 .. 305 do
        let pending = handler.RunAsync(0, source.Token)
        if not pending.IsCompleted then failwith "zero delay suspended"
        if i = 305 then source.Cancel()
        if pending.Result <> 0 then failwith "zero delay changed after cancellation"

let timers () =
    let a = Temporary.AsyncHandler(fun id -> timed id)
    let b = Temporary.AsyncHandler(fun id -> timed id)
    if a.RunAsync(0).Result <> 0 then failwith "zero delay"
    let source = new CancellationTokenSource()
    let start = Clock.Monotonic
    let first = a.RunAsync(7, source.Token)
    let second = b.RunAsync(8)
    source.Cancel()
#if NATIVE_TEST || MEASURE
    if first.IsCompleted || second.IsCompleted || a.Outstanding <> 1 then failwith "early timer"
#endif
    if second.Result <> 11 || Clock.Monotonic - start < 1000000L then failwith "timer"
    let canceled = Catch.Run(Action(fun () -> first.Result |> ignore))
    if not (canceled :? OperationCanceledException) then failwith "timer cancellation"
    let fault = Catch.Run(Action(fun () -> a.RunAsync(-1).Result |> ignore))
    if a.RunAsync(9).Result <> 12 || fault.Message <> "timer" then failwith "timer reuse"
#if NATIVE_TEST || MEASURE
    if a.Outstanding <> 0 || a.Completed <> 4L || b.Completed <> 1L then failwith "timer leak"
#endif
#if MEASURE
    let size = if Environment.GetEnvironmentVariable("ZERO_TIMER_STRESS") = "1" then 10000 else 32
    (stable a 3 size).Wait()
#endif

#if HELPER_OOM
let suspended (id: int) = task {
    let items = ResizeArray<int>()
    items.Add(id)
    let! n = resume.Task
    return items.[0] + n
}

let joinAsync (id: int) = task {
    let! value = suspended id
    return value + id
}
#endif

[<EntryPoint>]
let main _ =
#if HELPER_OOM
    let handler = Temporary.AsyncHandler(fun id -> joinAsync id)
    let waiting = handler.RunAsync(7)
    Fiber.Run()
    if waiting.IsCompleted || handler.Outstanding <> 1 then failwith "early cleanup"
    resume.SetResult(5)
    let failure = Catch.Run(Action(fun () -> waiting.Result |> ignore))
    if not (failure :? OutOfMemoryException) || handler.Outstanding <> 0 ||
       handler.LiveCapacity <> 0un then failwith "join failure"
    if handler.RunAsync(7).Result <> 19 then failwith "reuse"
    0
#else
#if NATIVE_TEST || MEASURE
    timerBudgets ()
#endif
    testManual ()
    zeroDelays ()
    timers ()
    let order = Temporary.AsyncHandler(fun dish -> countOrderAsync dish)
    if order.RunAsync(7).Result <> 2 then failwith "awaited helper"
    let count = Temporary.AsyncHandler(fun dish -> countAsync dish)
    if count.RunAsync(7).Result <> 2 then failwith "order"
    let a = Temporary.AsyncHandler(fun id -> handle id)
    let b = Temporary.AsyncHandler(fun id -> handle id)
    if a.RunAsync(0).Result <> 0 then failwith "sync"
    let awaitOne = task {
        let! result = a.RunAsync(3)
        return result
    }
    if awaitOne.Result <> 5 then failwith "await"
    let first = a.RunAsync(7)
    let second = b.RunAsync(13)
#if NATIVE_TEST || MEASURE
    if first.IsCompleted || second.IsCompleted then failwith "didn't suspend"
    let unrelated = task {
        do! Task.Yield()
        let heap = GC.GetTotalAllocatedBytes()
        let items = ResizeArray<int>()
        items.Add(1)
        return GC.GetTotalAllocatedBytes() > heap && items.Count = 1
    }
    if not unrelated.Result then failwith "dispatcher allocator"
#endif
    if second.Result <> 15 || first.Result <> 9 then failwith "interleaved"
#if NATIVE_TEST || MEASURE
    let busy = a.RunAsync(3)
    let rejected = Catch.Run(Action(fun () -> a.RunAsync(4) |> ignore))
    if not (rejected :? InvalidOperationException) || busy.Result <> 5 then failwith "busy"
#endif
    let before = Catch.Run(Action(fun () -> a.RunAsync(-1).Result |> ignore))
    let after = Catch.Run(Action(fun () -> a.RunAsync(-2).Result |> ignore))
    let source = new CancellationTokenSource()
    let pending = a.RunAsync(-9, source.Token)
#if NATIVE_TEST || MEASURE
    Fiber.Run()
    let completed = a.Completed
#endif
    source.Cancel()
    if pending.IsCompleted then failwith "early cleanup"
    resume.SetResult(1)
    let canceled = Catch.Run(Action(fun () -> pending.Result |> ignore))
    if not (canceled :? OperationCanceledException) then failwith "cancel"
#if NATIVE_TEST || MEASURE
    if a.Completed <> completed + 1L || a.Outstanding <> 0 then failwith "reclamation"
#endif
    let next = a.RunAsync(1)
    if resume.TrySetResult(2) || next.Result <> 3 || before.Message <> "before" ||
       after.Message <> "after" then failwith "fault"
#if MEASURE
    (stable a 2 10000).Wait()
    cost 1 |> ignore
    if cost 10 <> cost 10000 || shared.Completed <> 10011L then failwith "shared continuation grew"
#endif
    loops a
    groups ()
#if INJECTION
    if injected () <> 3 then failwith "injected"
#endif
    0
#endif
