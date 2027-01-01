module CoreApis

open System
open System.Collections.Generic

let check name ok = if not ok then failwith name

let intComparer = ComparisonIdentity.NonStructural<int>

let everyday () =
    let xs = [1;2;3;4]
    check "random" (Array.randomChoiceWith (Random 1) [|5|] = 5)
    check "insert" (Seq.insertAt 1 2 [1;3] |> Seq.toList = [1;2;3])
    check "slice" (xs[1..2] = [2;3] && xs[^0] = 4 && xs[2..] = [3;4] && xs[.. -1] = [])
    let a = Nullable 42
    check "pattern" (match a with NullV -> false | NonNullV v -> v = 42)
    for v in [Nullable<int>(); Nullable 0; Nullable Int32.MinValue; a] do
        check "option round trip" (Option.toNullable (Option.ofNullable v) = v)
        check "value option round trip" (ValueOption.toNullable (ValueOption.ofNullable v) = v)
    check "option" (Option.ofNullable a = Some 42 && Option.toNullable None = Nullable<int>())
    check "valueOption" (ValueOption.ofNullable a = ValueSome 42 && ValueOption.toNullable ValueNone = Nullable<int>())
    check "null" (defaultIfNull "ok" null = "ok" && defaultIfNullV 0 a = 42 && nonNullV a = 42)
    check "math" (asin 0. = 0. && acos 1. = 0. && atan 0. = 0. && sinh 0.f = 0.f && cosh 0.f = 1.f && tanh 0.f = 0.f)
    let m = Map.ofList [1,"one"; 2,"two"]
    check "map" ((m :> IDictionary<_,_>).[1] = "one" && (m :> IReadOnlyDictionary<_,_>).ContainsKey 2)
    let d = dict [None,1; Some 3,2; None,4]
    check "dict" (d.Count = 2 && d.[None] = 4 && d.IsReadOnly)
    let r = readOnlyDict [ [|1|], 2; [|1|], 3 ]
    check "readOnlyDict" (r.[[|1|]] = 3 && r.Count = 1)
    try
        d.Add(Some 1, 1)
        failwith "dict accepted a write"
    with :? NotSupportedException -> ()
    check "hash" (HashIdentity.Structural<int[]>.Equals([|1|],[|1|]))
    check "compare" (intComparer.Compare(3,4) < 0)

let collections () =
    let xs = [1;2;3]
    let a = [|1;2;3|]
    check "edits" (xs |> List.removeAt 1 |> List.insertAt 1 4 |> List.updateAt 2 5 = [1;4;5])
    check "many" (Array.insertManyAt 3 [4;5] a |> Array.removeManyAt 1 2 = [|1;4;5|])
    check "permute" (List.permute (fun i -> 2-i) xs = [3;2;1])
    check "scan" (Seq.scanBack (-) xs 0 |> Seq.toList = [2;-1;3;0])
    check "fold" (Array.foldBack2 (fun x y z -> x*y+z) a a 0 = 14)
    check "mapFold" (List.mapFoldBack (fun x s -> x+s,s+x) xs 0 = ([6;5;3],6))
    check "map3" (Array.map3 (fun x y z -> x+y+z) a a a = [|3;6;9|])
    check "mapi2" (Seq.mapi2 (fun i x y -> i+x+y) xs xs |> Seq.toList = [2;5;8])
    check "back" (xs |> List.findIndexBack (fun x -> x < 3) = 1)
    check "partition" (Array.partitionWith (fun x -> if x<2 then Choice1Of2 x else Choice2Of2 (string x)) a = ([|1|],[|"2";"3"|]))
    let mutable disposed = 0
    let mutable reads = 0
    let source = seq {
        try
            for x in xs do
                reads <- reads + 1
                yield x
        finally
            disposed <- disposed + 1
    }
    let edited = source |> Seq.insertManyAt 1 [6;7] |> Seq.updateAt 2 8
    check "lazy" (reads = 0 && Seq.head edited = 1 && reads = 1 && disposed = 1)
    check "repeat" (Seq.toList edited = [1;6;8;2;3] && disposed = 2)
    let three = Seq.map3 (fun x y z -> x+y+z) source source source
    check "dispose" (Seq.head three = 3 && disposed = 5)
    let rejects name action =
        try
            action ()
            failwith name
        with :? ArgumentException -> ()
    rejects "array index" (fun () -> Array.updateAt 3 9 a |> ignore)
    rejects "list index" (fun () -> List.removeAt -1 xs |> ignore)
    rejects "sample count" (fun () -> Array.randomSample 4 a |> ignore)
    let pastEnd = Seq.removeAt 4 source
    check "delayed bounds" (disposed = 5)
    rejects "sequence index" (fun () -> Seq.toList pastEnd |> ignore)
    check "dispose on error" (disposed = 6)
    check "randomizer" (Array.randomShuffleBy (fun () -> 0.) a = a)
    let seed = Random 42
    let draw = List.randomSampleWith seed 3 xs
    check "sample" (List.sort draw = xs)
    printfn "random %d %d %d %d" draw.[0] draw.[1] draw.[2] (Seq.randomChoiceWith seed xs)
    let many = [|1..100|]
    let sampled = Array.randomSampleWith seed 3 many
    printfn "large %d %d %d" sampled.[0] sampled.[1] sampled.[2]
    let shuffled = Array.copy a
    Array.randomShuffleInPlaceBy (fun () -> 0.75) shuffled
    check "shuffle" (Array.sort shuffled = a && shuffled <> a)
    let mutable draws = 0
    let choices = Seq.randomChoicesBy (fun () -> draws <- draws + 1; 0.) 3 xs
    check "lazy draw" (draws = 0 && Seq.head choices = 1 && draws = 1)
    check "parallel" (Array.Parallel.map ((+) 1) many |> Array.Parallel.sum = 5150)
    check "order" (Array.Parallel.sort [|3;1;4;2|] = [|1;2;3;4|])
    check "find" (Array.Parallel.tryFind (fun x -> x > 17) many = Some 18)
    check "partition parallel" (Array.Parallel.partition (fun x -> x=2) a = ([|2|],[|1;3|]))

let events () =
    let e = Event<int>()
    let mutable sum = 0
    let mutable sub : IDisposable = null
    e.Publish.Add(fun x ->
        sum <- sum + x
        if x = 1 then
            sub.Dispose()
            e.Publish.Add(fun y -> sum <- sum + 100*y))
    sub <- e.Publish.Subscribe(fun x -> sum <- sum + 10*x)
    e.Trigger 1
    e.Trigger 2
    check "snapshot" (sum = 213)
    let mutable last = 0
    let ev = e.Publish |> Event.map ((+) 1) |> Event.filter (fun x -> x>0)
    use pair = ev |> Observable.pairwise |> Observable.subscribe (fun (a,b) -> last <- a+b)
    e.Trigger 3
    e.Trigger 4
    check "pair" (last = 9)
    pair.Dispose()
    e.Trigger 5
    check "dispose" (last = 9)

open System.Threading
open System.Threading.Tasks

let workflows () =
    let value = Task.result 10 |> Task.map ((+) 2) |> Task.bind (fun x -> Task.result (2*x))
    check "Task.map" (value.Result = 24)
    let vt = ValueTask.result 4 |> ValueTask.map ((+) 1) |> ValueTask.bind (fun x -> ValueTask.result (x*x))
    check "ValueTask.bind" (vt.Result = 25)
    let failing = task { return (failwith "broken" : int) }
    match (Task.catch failing).Result with
    | Error e -> check "Task.catch" (e.Message = "broken")
    | _ -> failwith "missed task error"
    let bad = ValueTask.ofTask failing
    match (ValueTask.catch bad).Result with
    | Error e -> check "ValueTask.catch" (e.Message = "broken")
    | _ -> failwith "missed value task error"
    let jobs = [for i in 1..7 -> fun (_: CancellationToken) -> Task.result i]
    let parallelResult = Task.parallelLimit 2 CancellationToken.None jobs
    check "parallel limit" (parallelResult.Result = [|1..7|])
    check "sequential" ((Task.sequential CancellationToken.None jobs).Result = [|1..7|])
    let ev = Event<int>()
    let wait = Async.StartImmediateAsTask(Async.AwaitEvent ev.Publish)
    ev.Trigger 35
    ev.Trigger 36
    check "await" (wait.Result = 35)
    let answer = Async.Choice [async { return None }; async { return Some 5 }]
    check "choice" (Async.RunSynchronously answer = Some 5)
    let child = async {
        let! pending = Async.StartChildAsTask (async { return 8 })
        return! Async.AwaitTask pending
    }
    check "child" (Async.RunSynchronously child = 8)
    use cts = new CancellationTokenSource()
    let mutable cancels = 0
    let cancel () = Interlocked.Increment(&cancels) |> ignore
    let canceled = async {
        use! _registration = Async.OnCancel cancel
        return! Async.TryCancelled(Async.AwaitEvent ev.Publish, fun _ -> cancel ())
    }
    let pending = Async.StartImmediateAsTask(canceled, cts.Token)
    cts.Cancel()
    try pending.Wait() with _ -> ()
    check "canceled" (pending.IsCanceled && cancels = 2)
    let caught = Task.catch pending
    try caught.Wait() with _ -> ()
    check "Task.catch cancellation" caught.IsCanceled
    let done' = TaskCompletionSource<int>()
    Async.StartWithContinuations(async { return 12 }, done'.SetResult,
        (fun e -> done'.SetException(e)), (fun _ -> done'.SetCanceled()))
    check "continuations" (done'.Task.Result = 12)
    let mutable started = false
    let failed = TaskCompletionSource<string>()
    use agent = new MailboxProcessor<int>(fun inbox -> async {
        started <- true
        let! n = inbox.Receive()
        failwith (string n)
    })
    agent.Error.Add(fun e -> failed.SetResult e.Message)
    agent.StartImmediate()
    check "immediate" started
    agent.Post 24
    check "mailbox" (failed.Task.Result = "24")
    use stop = new CancellationTokenSource()
    let stopped = TaskCompletionSource<unit>()
    let mutable errors = 0
    use waiting = new MailboxProcessor<int>((fun inbox -> async {
        try
            let! _ = inbox.Receive()
            ()
        finally
            stopped.SetResult()
    }), stop.Token)
    waiting.Error.Add(fun _ -> errors <- errors + 1)
    waiting.StartImmediate()
    stop.Cancel()
    stopped.Task.Wait()
    check "mailbox cancellation" (errors = 0)

// A sequence can fail before MoveNext, while its enumerator is being opened.
type Probe(failOpen: bool, closed: unit -> unit) =
    interface IEnumerable<int> with
        member _.GetEnumerator() =
            if failOpen then failwith "open"
            { new IEnumerator<int> with
                member _.Current = 1
              interface System.Collections.IEnumerator with
                member _.Current = box 1
                member _.MoveNext() = true
                member _.Reset() = ()
              interface IDisposable with
                member _.Dispose() = closed () }
    interface System.Collections.IEnumerable with
        member x.GetEnumerator() =
            (x :> seq<int>).GetEnumerator() :> System.Collections.IEnumerator

let acquisition () =
    for failed in [2;3] do
        let mutable closed = 0
        let source n = Probe((n = failed), fun () -> closed <- closed + 1)
        let values = Seq.map3 (fun x y z -> x+y+z) (source 1) (source 2) (source 3)
        try
            Seq.head values |> ignore
            failwith "missed open failure"
        with e -> check "open error" (e.Message = "open")
#if ZERO && !ZERO_DOTNET
        // The SDK's revamp3 leaves earlier enumerators open on this path.
        check "dispose partial acquisition" (closed = failed - 1)
#endif

    let mutable closed = 0
    let first = Probe(false, fun () -> failwith "close")
    let next = Probe(false, fun () -> closed <- closed + 1)
    try
        Seq.map3 (fun x y z -> x+y+z) first next next |> Seq.head |> ignore
        failwith "missed close failure"
    with e -> check "close error" (e.Message = "close")
    check "dispose remaining sources" (closed = 2)
    closed <- 0
    try
        Seq.map2 (+) next (Probe(true, ignore)) |> Seq.head |> ignore
        failwith "missed second open failure"
    with e -> check "second open error" (e.Message = "open")
#if ZERO && !ZERO_DOTNET
    check "dispose map2 source" (closed = 1)
#endif

let disposal () =
    let body (_: MailboxProcessor<int>) = async.Return ()
    let loose = new MailboxProcessor<int>(body)
    loose.Post 4
    loose.Dispose()
    loose.Dispose()
    loose.Post 5
    check "discard" (loose.CurrentQueueLength = 0)
    let strict = MailboxProcessor.StartImmediate(body, isThrowExceptionAfterDisposed = true)
    (strict :> IDisposable).Dispose()
    try
        strict.Post 7
        failwith "post after dispose"
    with :? ObjectDisposedException -> ()

let run computation = Async.RunSynchronously computation

let asyncHelpers () =
    let answer = Async.result 3 |> Async.map ((+) 1) |> Async.bind (fun n -> Async.result (n*n))
    check "async map/bind" (run answer = 16)
    let broken = async { return (failwith "broken" : int) }
    check "catchWith" (run (Async.catchWith (fun _ -> 42) broken) = 42)
    match run (Async.catch broken) with
    | Error e -> check "async catch" (e.Message = "broken")
    | _ -> failwith "missing error"
    let mutable active = 0
    let mutable peak = 0
    let gate = obj()
    let job (n: int) = async {
        lock gate (fun () ->
            active <- active + 1
            peak <- max peak active)
        try
            do! Async.Sleep 2
            return n
        finally
            lock gate (fun () -> active <- active - 1)
    }
    let ordered = [1..8] |> List.map job |> Async.parallelLimit 2 |> run
    check "bounded" (ordered = [|1..8|] && peak <= 2 && active = 0)
    [Async.empty; Async.ignore<int> answer] |> Async.parallelDoLimit 2 |> run
    [Async.ignore<int> answer; Async.empty] |> Async.sequentialDo |> run
    let start (_: CancellationToken) : Task<int> = Task.result 12
    let startValue (_: CancellationToken) : ValueTask<int> = ValueTask.result 13
    check "start task" (run (Async.StartTaskImmediate start) = 12)
    check "start value task" (run (Async.StartTaskImmediate startValue) = 13)
    for flags in [TaskCreationOptions.None; TaskCreationOptions.AttachedToParent;
                  TaskCreationOptions.RunContinuationsAsynchronously;
                  TaskCreationOptions.RunContinuationsAsynchronously ||| TaskCreationOptions.AttachedToParent] do
        let child = run (Async.StartChildAsTask(answer, taskCreationOptions = flags))
        check "child flags" (child.CreationOptions = flags && child.Result = 16)
    try
        Async.StartAsTask(answer, TaskCreationOptions.LongRunning) |> ignore
        failwith "invalid options"
    with :? ArgumentOutOfRangeException -> ()
    let mutable cleaned = false
    let slow = async {
        try
            do! Async.Sleep 5000
        finally
            cleaned <- true
    }
    try
        Async.RunSynchronously(slow, timeout = 50)
        failwith "timeout"
    with :? TimeoutException -> check "timed cleanup" cleaned
    cleaned <- false
    let wait = async {
        let! child = Async.StartChild(slow, millisecondsTimeout = 50)
        return! child
    }
    try
        run wait
        failwith "child timeout"
    with :? TimeoutException -> check "child cleanup" cleaned
    let fault = TaskCompletionSource<string>()
    Async.StartWithContinuations(broken, (fun _ -> failwith "success"),
        (fun e -> fault.SetResult e.Message), (fun _ -> failwith "canceled"))
    check "fault callback" (fault.Task.Result = "broken")
    use canceled = new CancellationTokenSource()
    canceled.Cancel()
    let canceledResult = TaskCompletionSource<bool>()
    Async.StartWithContinuations(answer, (fun _ -> failwith "success"),
        (fun _ -> failwith "error"), (fun _ -> canceledResult.SetResult true), canceled.Token)
    check "cancel callback" canceledResult.Task.Result
    let mutable canceledHandler = false
    let guarded = Async.catchWith (fun _ -> canceledHandler <- true; 0) answer
    let skipped = Async.StartImmediateAsTask(guarded, canceled.Token)
    try skipped.Wait() with _ -> ()
    check "cancel bypasses catch" (skipped.IsCanceled && not canceledHandler)
    let ready = TaskCompletionSource<unit>()
    let ended = TaskCompletionSource<unit>()
    let loser = async {
        try
            ready.SetResult()
            do! Async.Sleep 5000
            return Some 0
        finally
            ended.SetResult()
    }
    let winner = async {
        do! Async.AwaitTask ready.Task
        return Some 1
    }
    check "choice winner" (run (Async.Choice [loser; winner]) = Some 1)
    ended.Task.Wait()
    check "all none" (run (Async.Choice [Async.result (None: int option)]) = None)
    match run (Async.catch (Async.Choice [Async.map Some broken])) with
    | Error e -> check "choice fault" (e.Message = "broken")
    | _ -> failwith "choice should fail"

let parallelFault () =
    let mutable failed = false
    try
        Array.Parallel.iter (fun i -> if i = 3 then failwith "worker") [|1..16|]
    with _ -> failed <- true
    check "worker fault" failed
    check "workers joined" (Array.Parallel.sum [|1..16|] = 136)

let limitedArrays () =
    let cyclic: obj[] = [|null|]
    cyclic.[0] <- box cyclic
    check "cyclic array" (limitedHash 1 cyclic = -1)
    check "nested array" (limitedHash 1 [|box [|42|]|] = -1)
    check "primitive array" (limitedHash 1 [|42|] = 42)

let cancelAction () =
    use cts = new CancellationTokenSource()
    let ev = Event<int>()
    let mutable calls = 0
    let cancel () =
        calls <- calls + 1
        ev.Trigger 1
    let pending = Async.StartImmediateAsTask(Async.AwaitEvent(ev.Publish, cancel), cts.Token)
    cts.Cancel()
    try pending.Wait() with _ -> ()
    check "cancel action" (calls = 1 && pending.IsCanceled)

let structuralKeys () =
    check "NaN equality" (not (HashIdentity.Structural<float>.Equals(nan, nan)))
    check "single NaN equality" (not (HashIdentity.Structural<float32>.Equals(nanf, nanf)))
    check "nested NaN" (not (HashIdentity.Structural<float voption>.Equals(ValueSome nan, ValueSome nan)))
    check "NaN keys" ((dict [nan, 1; nan, 2]).Count = 2)
    check "single NaN keys" ((readOnlyDict [nanf, 1; nanf, 2]).Count = 2)
    check "zero keys" ((dict [-0., 1; 0., 2]).Count = 1)

let sortKeys () =
    for n in [0;1;3;10] do
        let values = [|n .. -1 .. 1|]
        let mutable calls = 0
        let key (x: int) =
            Interlocked.Increment(&calls) |> ignore
            -x
        let sorted = Array.Parallel.sortBy key values
        check "sortBy keys" (calls = n && sorted = values)
        calls <- 0
        let descending = Array.Parallel.sortByDescending key values
        check "sortByDescending keys" (calls = n && descending = [|1..n|])
        calls <- 0
        Array.Parallel.sortInPlaceBy key descending
        check "sortInPlaceBy keys" (calls = n && descending = values)

let taskFactories () =
    for throws in [false; true] do
        let mutable closed = false
        let jobs = seq {
            try
                yield fun (_: CancellationToken) ->
                    if throws then failwith "factory"
                    task {
                        do! Task.Yield()
                        return (failwith "factory" : int)
                    }
            finally
                closed <- true
        }
        let failed = Task.sequential CancellationToken.None jobs
        try failed.Wait() with _ -> ()
        check "failed task closed input" (failed.IsFaulted && closed)
    use source = new CancellationTokenSource()
    let ct = source.Token
    let same (token: CancellationToken) = Task.result (token = ct)
    check "single job token" ((Task.parallelLimit 2 ct [same]).Result = [|true|])
    let stop (_: CancellationToken) =
        source.Cancel()
        Task.result false
    check "cancel between factories" ((Task.sequential ct [stop; same]).Result = [|false; true|])
    check "already canceled" ((Task.sequential ct [same]).Result = [|true|])
    let mutable ran = false
    let observe (token: CancellationToken) =
        ran <- token.IsCancellationRequested
        Task.result ()
    (Task.sequentialDo ct [observe]).Wait()
    check "sequentialDo received cancellation" ran
    for limit in [1; 2] do
        ran <- false
        let canceled = Task.parallelLimit limit ct [observe]
        try canceled.Wait() with _ -> ()
        check "parallel pre-cancellation" (canceled.IsCanceled && not ran)

let terminalCallbacks () =
    let mutable calls = 0
    let success (_: int) : unit =
        calls <- calls + 1
        failwith "callback"
    let unexpected (_: exn) = calls <- calls + 1
    try
        Async.StartWithContinuations(Async.result 42, success, unexpected, (fun e -> unexpected e))
        failwith "missing callback error"
    with e -> check "single callback" (e.Message = "callback" && calls = 1)

let threadedEvent () =
    let ev = Event<int>()
    let pending = Async.StartImmediateAsTask(Async.AwaitEvent ev.Publish)
#if ZERO && !ZERO_DOTNET_BCL
    let worker = Task.RunOnThread(fun () -> ev.Trigger 42)
#else
    let worker = Task.Run(fun () -> ev.Trigger 42)
#endif
    check "threaded event" (pending.Result = 42)
    worker.Wait()

#if ZERO && !ZERO_DOTNET
[<Safety "the temporary subscription ends in its scope and the workflow returns only an integer">]
let guardedLifetimes () =
    Arena.PageProtection <- PageProtection.UseAfterFree
    let frame = Arena.Create(4096un, "FSharp.Core")
    let ev = Event<int>()
    let mutable total = 0
    ev.Publish.Add(fun n -> total <- total + n)
    let subscribe () =
        use scope = frame.OpenObjectScope()
        use listener = ev.Publish.Subscribe(fun n -> total <- total + n)
        ev.Trigger 1
    subscribe ()
    ev.Trigger 2
    check "event snapshot survived" (total = 4)
    let mutable cleaned = false
    let work = async {
        let started = TaskCompletionSource<unit>()
        let loser = async {
            try
                started.SetResult()
                // This wait does not observe the group's cancellation.
                do! Async.AwaitTask(Task.Delay 30)
                return None
            finally
                cleaned <- true
        }
        let winner = async {
            do! Async.AwaitTask started.Task
            return Some 42
        }
        let! result = Async.Choice [loser; winner]
        return Option.get result
    }
    let answer = run (Async.InArena(frame, work))
    check "choice joined before arena close" (answer = 42 && cleaned)
    let mutable eventPair = 0
    let mutable observablePair = 0
    ev.Publish |> Event.pairwise |> Event.add (fun (a,b) -> eventPair <- a+b)
    use pair = ev.Publish |> Observable.pairwise |> Observable.subscribe (fun (a,b) -> observablePair <- a+b)
    subscribe ()
    ev.Trigger 2
    check "pairwise across scopes" (eventPair = 3 && observablePair = 3)

    // Repeatedly change the subscription set without growing the event.
    let churn () =
        use scope = frame.OpenObjectScope()
        use listener = ev.Publish.Subscribe(fun n -> total <- total + n)
        ()
    churn ()
    let before = GC.GetTotalAllocatedBytes()
    for _ = 1 to 100 do churn ()
    check "event reuses storage" (GC.GetTotalAllocatedBytes() = before)

    // A producer can take a snapshot before unsubscription and deliver it
    // after cancellation has closed the workflow's arena.
    let mutable captured: IObserver<int> = null
    let publisher =
        { new IEvent<int> with
            member _.AddHandler _ = ()
            member _.RemoveHandler _ = ()
          interface IObservable<int> with
            member _.Subscribe observer =
                captured <- observer
                { new IDisposable with member _.Dispose() = () } }
    use cts = new CancellationTokenSource()
    let wait = Async.InArena(frame, Async.AwaitEvent publisher)
    let pending = Async.StartImmediateAsTask(wait, cts.Token)
    cts.Cancel()
    try pending.Wait() with _ -> ()
    check "canceled in scope" pending.IsCanceled
    captured.OnNext 99
    frame.Destroy()
#endif

[<EntryPoint>]
let main _ =
#if ZERO && !ZERO_DOTNET
    guardedLifetimes ()
#endif
    limitedArrays ()
    cancelAction ()
    structuralKeys ()
    sortKeys ()
    taskFactories ()
    terminalCallbacks ()
    threadedEvent ()
    everyday ()
    collections ()
    events ()
    workflows ()
    acquisition ()
    disposal ()
    asyncHelpers ()
    parallelFault ()
    printfn "PASS FSharp.Core"
    0
