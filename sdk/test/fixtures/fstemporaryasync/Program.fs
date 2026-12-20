module Program
open System
open System.Threading
open System.Threading.Tasks

#if LEAK
let mutable saved = ResizeArray<int>()
#endif

let resume = TaskCompletionSource<int>()

let handle (id: int) = task {
    let items = ResizeArray<int>()
    items.Add(id)
    if id = -1 then raise (InvalidOperationException("before"))
    if id = 0 then return 0
    else
        do! Task.Yield()
        if id = -9 then
            let! value = resume.Task
            items.Add(value)
        items.Add(id)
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
        Console.WriteLine(items.Count)
#endif
#if IGNORE
        Task.Delay(10) |> ignore
#endif
        do! Task.Yield()
        if id = -2 then raise (InvalidOperationException(String.Concat("af", "ter")))
        let copy = ResizeArray<int>()
        copy.Add(items.[0])
        return copy.[0] + items.Count
}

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
    if id < 0 then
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

let stable (handler: Temporary.AsyncHandler) delta = task {
    let mutable completed = 0L
    let mutable children = 0L
    let mutable created = 0L
    let mutable retained = 0un
    let mutable used = 0un
    let mutable capacity = 0un
    let mutable heap = 0L
    // Warm the same loop that performs both measured batches. Every
    // iteration, including the warm-up, awaits a genuinely pending call.
    for i in 1 .. 20001 do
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
        if i = 10001 || i = 20001 then
            completed <- completed + 10000L
            if delta = 1 then children <- children + 20000L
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
    (stable success 1).Wait()
#endif

[<EntryPoint>]
let main _ =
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
    (stable a 2).Wait()
    cost 1 |> ignore
    if cost 10 <> cost 10000 || shared.Completed <> 10011L then failwith "shared continuation grew"
#endif
    loops a
    groups ()
    0
