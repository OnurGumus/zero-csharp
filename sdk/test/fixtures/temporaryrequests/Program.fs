module Program
open System
open System.IO
open System.Threading
open System.Threading.Tasks

// docs:fetch
let fetch (id: int) = task {
    if id < 0 then raise (IOException "bad id")
    do! Temporary.Delay(1)
    if id = 0 then raise (IOException "no reply")
    return id
}

let tryFetch (id: int) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        let handler = Temporary.AsyncHandler(fun n -> fetch n)
        handler.RunAsync(id).Result |> ignore))
    match error with null -> true | _ -> false
// docs:end

// docs:page
let pageLength (page: int) = task {
    let name = if page = 1 then "news" else "weather"
    do! Temporary.Delay(if page = 1 then 3 else 1)
    let text = name + " page"
    return text.Length
}
// docs:end

// docs:both
let readPage (page: int) (stop: CancellationToken) = task {
    stop.ThrowIfCancellationRequested()
    let! size = pageLength page
    return size
}

let both (group: Temporary.Group) (first: int) = task {
    let news = group.Run(first)
    let weather = group.Run(first + 1)
    let! a = news
    let! b = weather
    return a + b
}
// docs:end

let readNow (id: int) (stop: CancellationToken) =
    use scope = Temporary.Open()
    let handler = Temporary.AsyncHandler(fun n -> fetch n)
    let first = handler.RunAsync(id, stop).Result
    let second = handler.RunAsync(id + 1, stop).Result
    first + second

let checkFaults () =
    use stop = new CancellationTokenSource()
    let attempt n =
        Catch.Run(Action(fun () -> readNow n stop.Token |> ignore))
    let early = attempt -1
    let late = attempt 0
    if readNow 7 stop.Token <> 15 then exit 6
    stop.Cancel()
    let canceled = attempt 1
    early :? IOException && early.Message = "bad id" &&
        late :? IOException && late.Message = "no reply" &&
        canceled :? OperationCanceledException

#if REJECT
let mutable saved: obj = null
let mutable pending = Unchecked.defaultof<ValueTask<int>>

let badDrop () =
    use scope = Temporary.Open()
    let handler = Temporary.AsyncHandler(fun n -> fetch n)
    handler.RunAsync(2) |> ignore

let badPending () =
    use scope = Temporary.Open()
    let handler = Temporary.AsyncHandler(fun n -> fetch n)
    pending <- handler.RunAsync(2)

let badBranch skip =
    use scope = Temporary.Open()
    let handler = Temporary.AsyncHandler(fun n -> fetch n)
    let task = handler.RunAsync(2)
    if skip then 0 else task.Result

let badTwice () =
    use scope = Temporary.Open()
    let handler = Temporary.AsyncHandler(fun n -> fetch n)
    let task = handler.RunAsync(2)
    task.Result + task.Result

let badOuter (handler: Temporary.AsyncHandler) =
    use scope = Temporary.Open()
    handler.RunAsync(1).Result

let badSave () =
    use scope = Temporary.Open()
    saved <- Temporary.AsyncHandler(fun n -> fetch n)

let badBody (n: int) = task {
    do! Task.Yield()
    saved <- IOException "escaped"
    return n
}

let unsafeRequest () =
    use scope = Temporary.Open()
    let handler = Temporary.AsyncHandler(fun n -> badBody n)
    handler.RunAsync(1).Result
#endif

[<EntryPoint>]
let main _ =
    if not (checkFaults ()) then exit 6
    Fiber.Spawn(0, Action<int>(fun _ -> if not (checkFaults ()) then exit 7))
    |> ignore
    Fiber.Run()
    let one = Temporary.AsyncHandler(fun n -> pageLength n)
    let pair = Temporary.AsyncHandler(
        (fun group n -> both group n), (fun n stop -> readPage n stop))
    let mutable before = 0L
    for i in 0 .. 100 do
        if not (tryFetch 1) || tryFetch 0 || tryFetch -1 then exit 1
        if one.RunAsync(1).Result <> 9 then exit 2
        if pair.RunAsync(1).Result <> 21 then exit 3
        if one.Outstanding <> 0 || pair.Outstanding <> 0 ||
           pair.ChildrenCompleted <> 2L * int64 (i + 1) then exit 4
        if i = 0 then before <- GC.GetTotalAllocatedBytes()
        if GC.GetTotalAllocatedBytes() <> before then exit 5
    Console.WriteLine("requests passed")
    0
