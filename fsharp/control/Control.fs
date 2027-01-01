// task { }, async { } and MailboxProcessor, on lib/'s tasks and fibers
// (lib/Tasks.cs).
//
// Both builders pass continuations (code that takes "what comes next"),
// rather than compiling to state machines as FSharp.Core's task does. When a
// computation waits for a task that isn't done, a Runner (one per running
// computation) hands itself to lib's AsyncTaskMethodBuilder as the "state
// machine", as C#'s async methods do: lib boxes it once, and when the task
// completes, the dispatcher fiber calls it, which calls the continuation. So
// waiting costs what it does in C#, plus the continuation's closure, and
// code after a wait never runs inside whatever completed the task.
//
// Code that doesn't wait (a finished task, a Receive with messages queued)
// goes on at once, on the same stack. To keep a long run of those from
// overflowing it, every hundredth step goes through the dispatcher instead
// (Runner.Step), as FSharp.Core's async does with its trampoline.
//
// Exceptions: zero mode's `throw` ends the program unless a Catch.Run
// (lib/Catch.cs) around it takes it back. Inside a `try ... with` or
// `try ... finally` (and `use`), each piece of the computation, from its
// start or a wait to its next wait, runs under a Catch.Run (Runner.Guard),
// and what it catches goes to the handler current at the throw: the Runner
// keeps it (Error), and the builders set it on the way into a try and put it
// back on the way out. Outside any, a throw goes to the computation's own
// handler: what it was started with (below).
//
// Differences from .NET, besides lib's (one thread, fibers):
// - What a task { } or a computation started with StartAsTask doesn't catch
//   faults its task, as in .NET; awaiting it throws that again (lib's Task
//   holds the exception itself, not an AggregateException). One started
//   with Start or StartImmediate ends the program.
//   RunSynchronously, StartChild and Parallel pass theirs on. Agents report faults via
//   MailboxProcessor.Error.
// - Async.Start, StartAsTask, StartChild and Parallel's computations run on
//   the same thread as everything else, taking turns where they wait.
//   Nothing runs until the program waits (RunSynchronously, PostAndReply,
//   Task.Wait, Fiber.Run): Main returning ends them, as it ends .NET's
//   thread pool work.
#nowarn "3370"

namespace Microsoft.FSharp.Control

    open System
    open System.Threading
    open System.Threading.Tasks
    open System.Runtime.CompilerServices

    /// Runs one computation from wait to wait: what lib's dispatcher calls
    /// when the task it waits for has completed.
    // Public only because TaskCode names it.
    [<Sealed; AllowNullLiteral>]
    type Runner internal () =
        // The object allocator where the computation started: lib's objects
        // for its waits come from it, not from an arena the computation is in
        // at the time (Async.InArena), which may be freed before they are.
        let home = Arena.CurrentAllocator()
        // The allocator the computation has now, outside synchronous scopes:
        // home, or the arena of the Async.InArena it's in. A throw caught by
        // Guard goes to its handler with this one in effect: Catch.Run puts
        // back the one from when its frame began, which may be an arena
        // whose scope has ended since.
        let mutable scoped = home
        // What lib's dispatcher resumes: made at the first wait, at home.
        [<DefaultValue>] val mutable internal Waiting: RunnerStep
        [<DefaultValue>] val mutable Next: unit -> unit
        // Where a throw goes now: the innermost try's handler. Null outside
        // any: a throw goes on out.
        [<DefaultValue>] val mutable Error: exn -> unit
        // The allocator in effect when the computation last waited: put back
        // when it goes on, so each of its pieces allocates where it did
        // before the wait, whatever ran in between.
        [<DefaultValue>] val mutable internal Resume: Arena.AllocatorSetting
        // Steps taken on this thread's stack since it last started afresh.
        [<ThreadStatic; DefaultValue>] static val mutable private steps: int

        member internal _.Home = home
        member internal _.Scoped with get () = scoped and set value = scoped <- value

        // The step lib's dispatcher resumes, once it's told to.
        member private r.Suspend(k: unit -> unit) : RunnerStep =
            r.Next <- k
            r.Resume <- Arena.CurrentAllocator()
            if isNull r.Waiting then
                Arena.SetAllocator home
                r.Waiting <- RunnerStep(r)
                Arena.SetAllocator r.Resume
            r.Waiting.CaptureFlow()
            r.Waiting

        /// Goes on with k once t (not completed) has: the dispatcher resumes
        /// this runner then. Lib's own Continuation, so a wait makes nothing.
        member internal r.Await(t: Task, k: unit -> unit) = t.AddObserver(r.Suspend k)

        /// Goes on with k from the dispatcher, after what's ready already.
        member internal r.Yield(k: unit -> unit) = AsyncMethods.Ready(r.Suspend k)

        /// Runs f with the allocator where the computation started: for
        /// objects that may outlive an arena it's in now.
        member internal _.AtHome(f: unit -> 'T) : 'T =
            let current = Arena.CurrentAllocator()
            Arena.SetAllocator home
            let result = f ()
            Arena.SetAllocator current
            result

        /// Goes on with k: now, or every hundredth time from the dispatcher,
        /// on a fresh stack.
        member internal r.Step(k: unit -> unit) =
            if Runner.steps >= 100 then
                Runner.steps <- 0
                r.Yield k
            else
                Runner.steps <- Runner.steps + 1
                k ()

        // Catch.Run's form with a state, so a guarded step makes no delegate
        // (an Action per step would be 48 bytes, outside any arena).
        //
        // What a piece opened and not closed goes to the Catch.Run around
        // it, the caller's, when the piece returns. But not a dependency
        // injection scope when it returns to wait: the caller's failure
        // would then free memory that the computation still uses. Its own
        // `use` closes the scope, however it ends.
        static member private Invoke(step: byref<GuardedStep>) =
            step.Run ()
            if not (isNull (box step.Runner.Next)) then Catch.KeepScopes()
        static member val private InvokeStep = CatchAction<GuardedStep>(fun step -> Runner.Invoke(&step))

        /// Runs f, inside a try (Error set) under a Catch.Run, whose throw
        /// goes to Error as it is then.
        member internal r.Guard(f: unit -> unit) =
            if isNull (box r.Error) then
                f ()
            else
                let mutable step = GuardedStep(Runner = r, Run = f)
                match Catch.Run(&step, Runner.InvokeStep) with
                | null -> ()
                | e ->
                    Arena.SetAllocator scoped
                    r.Fail e

        /// Hands e to the current handler, or throws it on out.
        member internal r.Fail(e: exn) =
            let handler = r.Error
            if isNull (box handler) then raise e else handler e

        static member val private StartStep = Action<Runner>(fun r ->
            let k = r.Next
            r.Next <- Unchecked.defaultof<_>
            r.Guard k)

        member internal r.Start(k: unit -> unit) =
            r.Next <- k
            AsyncMethods.StartRunner(r, Runner.StartStep)

        /// The dispatcher goes on with the computation.
        member internal r.Resumed() =
            Runner.steps <- 0
            let k = r.Next
            r.Next <- Unchecked.defaultof<_>
            let dispatcher = Arena.CurrentAllocator()
            Arena.SetAllocator r.Resume
            r.Guard k
            Arena.SetAllocator dispatcher

    and [<Struct>] internal GuardedStep =
        [<DefaultValue(false)>] val mutable Runner: Runner
        [<DefaultValue(false)>] val mutable Run: unit -> unit

    /// A Runner as lib's dispatcher sees it: what a task it waits for tells
    /// when it completes (Observer.Completed queues it), and what the
    /// dispatcher calls then.
    and [<Sealed; AllowNullLiteral>] internal RunnerStep(runner: Runner) =
        inherit Continuation()
        override _.Resume() = runner.Resumed()

    // ---------------------------------------------------------------- async

    /// What a running async computation carries: its cancellation token,
    /// its runner, and what to do when it's canceled (which a try ... finally
    /// changes while its body runs).
    [<Sealed; AllowNullLiteral>]
    type internal AsyncContext(token: CancellationToken, runner: Runner, canceled: unit -> unit) =
        member _.Token = token
        member _.Runner = runner
        member val OnCancel = canceled with get, set
        member c.Cancel() = c.OnCancel()

        /// Goes on with k, unless the token was canceled.
        member c.Step(k: unit -> unit) =
            if token.IsCancellationRequested then c.Cancel() else runner.Step k

        /// Goes on with k once t has completed.
        member c.Await(t: Task, k: unit -> unit) =
            if t.IsCompleted then c.Step k else runner.Await(t, k)

    /// A computation that runs when started, and can wait without blocking
    /// the thread: Async.RunSynchronously, Async.Start, or let! in another.
    [<Sealed>]
    type Async<'T> internal (run: AsyncContext -> ('T -> unit) -> unit) =
        member internal _.Invoke(c: AsyncContext, k: 'T -> unit) = run c k

    module internal AsyncCode =
        let inline make run = Async<'T>(run)

        let ret (v: 'T) = make (fun _ k -> k v)

        let bind (a: Async<'T>) (f: 'T -> Async<'U>) =
            make (fun c k -> a.Invoke(c, fun v -> c.Step(fun () -> (f v).Invoke(c, k))))

        // Nothing waits for the computation (Start, StartImmediate).
        // What it doesn't catch ends the program, as an async void
        // method's throw does in lib (and Async.Start's crashes .NET). It
        // can't go on out: lib runs each step on the dispatcher under a
        // Catch of its own, which would fault a task nobody looks at.
        let unhandled : exn -> unit =
            fun e -> Environment.FailFast(String.Concat("Unhandled exception: ", e.Message))

        // Runs a now, until it first waits. failed gets what it throws and
        // doesn't catch.
        let startOn (r: Runner) (a: Async<'T>) (token: CancellationToken) (k: 'T -> unit) (canceled: unit -> unit) (failed: exn -> unit) =
            r.Error <- failed
            if token.IsCancellationRequested then
                canceled ()
            else
                // A piece that ends waiting inside Async.InArena leaves its
                // arena's allocator in effect: this caller goes on with its own.
                let before = Arena.CurrentAllocator()
                r.Start(fun () -> a.Invoke(AsyncContext(token, r, canceled), k))
                Arena.SetAllocator before

        let start a token k canceled failed =
            startOn (Runner()) a token k canceled failed

        // Starts a from the dispatcher, after the other fibers have run.
        let queue (a: Async<'T>) (token: CancellationToken) (k: 'T -> unit) (canceled: unit -> unit) (failed: exn -> unit) =
            let r = Runner()
            r.Error <- failed
            r.Yield(fun () ->
                if token.IsCancellationRequested then canceled ()
                else a.Invoke(AsyncContext(token, r, canceled), k))

        // try ... with: handler gets what body throws, and what follows the
        // try runs with the handler that was current before.
        let tryWith (body: Async<'T>) (handler: exn -> Async<'T>) =
            make (fun c k ->
                let r = c.Runner
                let outer = r.Error
                r.Error <- (fun e ->
                    r.Error <- outer
                    r.Guard(fun () -> (handler e).Invoke(c, k)))
                r.Guard(fun () ->
                    body.Invoke(c, fun v ->
                        r.Error <- outer
                        k v)))

        // try ... finally: compensation runs after body, whether it returns,
        // throws (then the exception goes on out) or is canceled.
        let tryFinally (body: Async<'T>) (compensation: unit -> unit) =
            make (fun c k ->
                let r = c.Runner
                let outer = r.Error
                let outerCancel = c.OnCancel
                let restore () =
                    r.Error <- outer
                    c.OnCancel <- outerCancel
                r.Error <- (fun e ->
                    restore ()
                    // Closing a scope copies e out of its memory.
                    r.Guard(fun () -> r.Fail(Catch.CleanUp(e, Action compensation))))
                c.OnCancel <- (fun () ->
                    restore ()
                    r.Guard(fun () ->
                        compensation ()
                        c.Cancel()))
                r.Guard(fun () ->
                    body.Invoke(c, fun v ->
                        restore ()
                        compensation ()
                        k v)))

        // Runs f with that allocator in effect.
        let withAllocator (setting: Arena.AllocatorSetting) (f: unit -> 'R) : 'R =
            let current = Arena.CurrentAllocator()
            Arena.SetAllocator setting
            let result = f ()
            Arena.SetAllocator current
            result

        // The outcome of a computation started elsewhere, as an Async: its
        // result, its exception thrown here, or this one canceled. Its task,
        // and what completing it does in lib, use `home`: the allocator where
        // the waiting computation started, not an arena either side may be in
        // (Async.InArena).
        [<Sealed>]
        type Outcome<'T>(home: Arena.AllocatorSetting) =
            let source = withAllocator home (fun () -> TaskCompletionSource<'T>())
            member val Error: exn = null with get, set
            member val Canceled = false with get, set
            member o.Succeed(v: 'T) = withAllocator home (fun () -> source.SetResult v)
            member o.Fail(e: exn) =
                o.Error <- e
                withAllocator home (fun () -> source.SetResult Unchecked.defaultof<'T>)
            member o.Cancel() =
                o.Canceled <- true
                withAllocator home (fun () -> source.SetResult Unchecked.defaultof<'T>)
            member _.Task = source.Task
            member o.Await : Async<'T> =
                make (fun c k ->
                    c.Await(source.Task, fun () ->
                        if not (isNull o.Error) then c.Runner.Fail o.Error
                        elif o.Canceled then c.Cancel()
                        else k source.Task.Result))

        let mutable defaultSource = new CancellationTokenSource()

        // The result of a completed task; a canceled one ends the program,
        // as an await of it would in .NET (TaskCanceledException).
        let inline result (t: Task<'T>) = t.Result

        let awaitTask (t: Task<'T>) = make (fun c k -> c.Await(t, fun () -> k (result t)))

    /// Builds async { } computations.
    [<Sealed>]
    type AsyncBuilder internal () =
        member _.Zero() : Async<unit> = AsyncCode.ret ()
        member _.Return(v: 'T) : Async<'T> = AsyncCode.ret v
        member _.ReturnFrom(a: Async<'T>) : Async<'T> = a
        member _.Delay(f: unit -> Async<'T>) : Async<'T> = AsyncCode.make (fun c k -> (f ()).Invoke(c, k))
        member _.Bind(a: Async<'T>, f: 'T -> Async<'U>) : Async<'U> = AsyncCode.bind a f

        member _.Combine(a: Async<unit>, b: Async<'T>) : Async<'T> =
            AsyncCode.make (fun c k -> a.Invoke(c, fun () -> c.Step(fun () -> b.Invoke(c, k))))

        member _.While(cond: unit -> bool, body: Async<unit>) : Async<unit> =
            AsyncCode.make (fun c k ->
                let rec loop () =
                    if cond () then body.Invoke(c, fun () -> c.Step loop) else k ()
                loop ())

        member _.For(items: seq<'T>, body: 'T -> Async<unit>) : Async<unit> =
            AsyncCode.make (fun c k ->
                let e = items.GetEnumerator()
                let rec loop () =
                    if e.MoveNext() then
                        (body e.Current).Invoke(c, fun () -> c.Step loop)
                    else
                        e.Dispose()
                        k ()
                loop ())

        member _.TryFinally(body: Async<'T>, compensation: unit -> unit) : Async<'T> = AsyncCode.tryFinally body compensation

        member _.TryWith(body: Async<'T>, handler: exn -> Async<'T>) : Async<'T> = AsyncCode.tryWith body handler

        member b.Using(resource: 'R, body: 'R -> Async<'T>) : Async<'T> when 'R :> IDisposable =
            b.TryFinally(b.Delay(fun () -> body resource), fun () -> if not (isNull (box resource)) then resource.Dispose())

    /// Starts async computations and makes them from other things.
    [<Sealed; AbstractClass>]
    type Async =
        /// The token computations get when they're started without one.
        static member DefaultCancellationToken = AsyncCode.defaultSource.Token

        /// Cancels the computations started without a token of their own;
        /// later ones get a new token.
        static member CancelDefaultToken() =
            let old = AsyncCode.defaultSource
            AsyncCode.defaultSource <- new CancellationTokenSource()
            old.Cancel()

        /// The token of the computation that runs this.
        static member CancellationToken: Async<CancellationToken> = AsyncCode.make (fun c k -> k c.Token)

        /// Runs the computation and waits for its result. In a fiber, the
        /// fiber waits; outside one, the fibers run until it's done.
        /// A caller-supplied cancelable token takes precedence over timeout.
        static member RunSynchronously(computation: Async<'T>, ?timeout: int, ?cancellationToken: CancellationToken) : 'T =
            let token = defaultArg cancellationToken AsyncCode.defaultSource.Token
            let milliseconds =
                if cancellationToken.IsSome && token.CanBeCanceled then -1
                else defaultArg timeout -1
            if milliseconds < -1 then raise (ArgumentOutOfRangeException("millisecondsTimeout"))
            let outcome = AsyncCode.Outcome<'T>(Arena.CurrentAllocator())
            let start ct = AsyncCode.start computation ct outcome.Succeed outcome.Cancel outcome.Fail
            if milliseconds = -1 then start token
            else
                // Cancel cooperatively and wait for finally blocks to run.
                let deadline = CancellationTokenSource.CreateLinkedTokenSource(token, CancellationToken.None)
                deadline.CancelAfter milliseconds
                start deadline.Token
                outcome.Task.Wait()
                let expired = deadline.IsCancellationRequested && not token.IsCancellationRequested
                deadline.Dispose()
                if expired then raise (TimeoutException())
            let result = outcome.Task.Result
            if not (isNull outcome.Error) then raise outcome.Error
            if outcome.Canceled then raise (OperationCanceledException(token))
            result

        /// Starts the computation, to run when the program next waits.
        static member Start(computation: Async<unit>, ?cancellationToken: CancellationToken) : unit =
            let token = defaultArg cancellationToken AsyncCode.defaultSource.Token
            AsyncCode.queue computation token ignore ignore AsyncCode.unhandled

        /// Runs the computation now, on this stack, until it first waits.
        static member StartImmediate(computation: Async<unit>, ?cancellationToken: CancellationToken) : unit =
            let token = defaultArg cancellationToken AsyncCode.defaultSource.Token
            AsyncCode.start computation token ignore ignore AsyncCode.unhandled

        /// Starts the computation, to run when the program next waits: a task
        /// with its result, canceled if it is.
        static member StartAsTask(computation: Async<'T>, ?taskCreationOptions: TaskCreationOptions, ?cancellationToken: CancellationToken) : Task<'T> =
            let token = defaultArg cancellationToken AsyncCode.defaultSource.Token
            let source = TaskCompletionSource<'T>(defaultArg taskCreationOptions TaskCreationOptions.None)
            AsyncCode.queue computation token (fun v -> source.SetResult v) (fun () -> source.SetCanceled()) (fun e -> source.TrySetException e |> ignore)
            source.Task

        /// Runs the computation now, on this stack, until it first waits: a
        /// task with its result, canceled if it is.
        static member StartImmediateAsTask(computation: Async<'T>, ?cancellationToken: CancellationToken) : Task<'T> =
            let token = defaultArg cancellationToken AsyncCode.defaultSource.Token
            let source = TaskCompletionSource<'T>()
            AsyncCode.start computation token (fun v -> source.SetResult v) (fun () -> source.SetCanceled()) (fun e -> source.TrySetException e |> ignore)
            source.Task

        /// Starts the computation alongside this one (with its token); the
        /// result waits for it to finish.
        static member StartChild(computation: Async<'T>, ?millisecondsTimeout: int) : Async<Async<'T>> =
            AsyncCode.make (fun c k ->
                let outcome = AsyncCode.Outcome<'T>(c.Runner.Home)
                match defaultArg millisecondsTimeout -1 with
                | -1 ->
                    AsyncCode.queue computation c.Token outcome.Succeed outcome.Cancel outcome.Fail
                    k outcome.Await
                | ms ->
                    let child = CancellationTokenSource.CreateLinkedTokenSource(c.Token, CancellationToken.None)
                    let finish complete value =
                        child.Dispose()
                        complete value
                    AsyncCode.queue computation child.Token (finish outcome.Succeed) (finish outcome.Cancel) (finish outcome.Fail)
                    // Start the clock when the parent waits, not when the
                    // child starts. A zero timeout just polls for a result.
                    k (AsyncCode.make (fun parent resume ->
                        if outcome.Task.IsCompleted then outcome.Await.Invoke(parent, resume)
                        elif ms = 0 then raise (TimeoutException())
                        elif ms < -1 then raise (ArgumentOutOfRangeException("millisecondsTimeout"))
                        else
                            let timer = new CancellationTokenSource()
                            let delay = Task.Delay(ms, timer.Token)
                            let first = Task.WhenAny(outcome.Task, delay)
                            parent.Await(first, fun () ->
                                timer.Cancel()
                                timer.Dispose()
                                if obj.ReferenceEquals(first.Result, delay) then
                                    child.Cancel()
                                    parent.Await(outcome.Task, fun () -> raise (TimeoutException()))
                                else outcome.Await.Invoke(parent, resume)))))

        /// Choice1Of2 with the result, or Choice2Of2 with what it threw.
        static member Catch(computation: Async<'T>) : Async<Choice<'T, exn>> =
            AsyncCode.tryWith
                (AsyncCode.bind computation (fun v -> AsyncCode.ret (Choice1Of2 v)))
                (fun e -> AsyncCode.ret (Choice2Of2 e))

        /// Waits for the task; its result. A canceled task ends the program
        /// (TaskCanceledException in .NET).
        static member AwaitTask(task: Task<'T>) : Async<'T> = AsyncCode.awaitTask task

        /// Waits for the task. A canceled task ends the program
        /// (TaskCanceledException in .NET).
        static member AwaitTask(task: Task) : Async<unit> =
            AsyncCode.make (fun c k -> c.Await(task, fun () -> task.Wait(); k ()))

        /// Waits that many milliseconds without blocking the thread; stops
        /// early if the computation is canceled.
        static member Sleep(millisecondsDueTime: int) : Async<unit> =
            AsyncCode.make (fun c k ->
                let t = c.Runner.AtHome(fun () -> Task.Delay(millisecondsDueTime, c.Token))
                c.Await(t, fun () -> if t.IsCanceled then c.Cancel() else k ()))

        /// Waits that long without blocking the thread; stops early if the
        /// computation is canceled.
        static member Sleep(dueTime: TimeSpan) : Async<unit> =
            AsyncCode.make (fun c k ->
                let t = c.Runner.AtHome(fun () -> Task.Delay(dueTime, c.Token))
                c.Await(t, fun () -> if t.IsCanceled then c.Cancel() else k ()))

        /// Starts all the computations at once; their results in order, once
        /// all have finished. When one throws, the others are canceled and
        /// this throws that; canceled if one is.
        static member private ParallelAll(computations: seq<Async<'T>>) : Async<'T[]> =
            AsyncCode.make (fun c k ->
                let all = Seq.toArray computations
                if all.Length = 0 then
                    k [||]
                else
                    let results = Array.zeroCreate all.Length
                    let left = ref all.Length
                    let outcome = AsyncCode.Outcome<'T[]>(c.Runner.Home)
                    let error = ref null
                    let canceled = ref false
                    let siblings = CancellationTokenSource.CreateLinkedTokenSource(c.Token, CancellationToken.None)
                    let finished () =
                        left.Value <- left.Value - 1
                        if left.Value = 0 then
                            siblings.Dispose()
                            if not (isNull error.Value) then outcome.Fail error.Value
                            elif canceled.Value then outcome.Cancel()
                            else outcome.Succeed results
                    for i in 0 .. all.Length - 1 do
                        AsyncCode.start all[i] siblings.Token
                            (fun v -> results[i] <- v; finished ())
                            (fun () -> canceled.Value <- true; finished ())
                            (fun e ->
                                if isNull error.Value then
                                    error.Value <- e
                                    siblings.Cancel()
                                finished ())
                    outcome.Await.Invoke(c, k))

        /// Runs the computations one after another; their results in order.
        static member Sequential(computations: seq<Async<'T>>) : Async<'T[]> =
            AsyncCode.make (fun c k ->
                let all = Seq.toArray computations
                let results = Array.zeroCreate all.Length
                let rec run i =
                    if i = all.Length then k results
                    else all[i].Invoke(c, fun v -> results[i] <- v; c.Step(fun () -> run (i + 1)))
                run 0)

        /// Runs the computation and drops its result.
        static member Ignore(computation: Async<'T>) : Async<unit> =
            AsyncCode.make (fun c k -> computation.Invoke(c, fun _ -> k ()))

        /// Lets the others run first.
        static member SwitchToThreadPool() : Async<unit> =
            AsyncCode.make (fun c k -> c.Runner.Yield(fun () -> c.Step k))

        /// A computation that calls `callback` with its three continuations,
        /// for a result, an exception (thrown here) or being canceled: the
        /// first one called, now or later, decides.
        static member FromContinuations(callback: ('T -> unit) * (exn -> unit) * (OperationCanceledException -> unit) -> unit) : Async<'T> =
            AsyncCode.make (fun c k ->
                let outcome = AsyncCode.Outcome<'T>(c.Runner.Home)
                let called = ref false
                let once () =
                    if called.Value then invalidOp "Async.FromContinuations: a continuation was called twice"
                    called.Value <- true
                callback (
                    (fun v -> once (); outcome.Succeed v),
                    (fun e -> once (); outcome.Fail e),
                    (fun _ -> once (); outcome.Cancel()))
                outcome.Await.Invoke(c, k))

        static member StartWithContinuations(computation: Async<'T>, continuation: 'T -> unit,
                                             exceptionContinuation: exn -> unit,
                                             cancellationContinuation: OperationCanceledException -> unit,
                                             ?cancellationToken: CancellationToken) =
            let token = defaultArg cancellationToken AsyncCode.defaultSource.Token
            // Terminal callbacks run outside the workflow's error handler.
            // In particular a throw from success must escape to the caller.
            let runner = Runner()
            let terminal callback value =
                runner.Error <- Unchecked.defaultof<_>
                callback value
            AsyncCode.startOn runner computation token (terminal continuation)
                (fun () -> terminal cancellationContinuation (OperationCanceledException token))
                (terminal exceptionContinuation)

        static member StartChildAsTask(computation: Async<'T>, ?taskCreationOptions: TaskCreationOptions) : Async<Task<'T>> =
            AsyncCode.make (fun c k ->
                k (Async.StartAsTask(computation, ?taskCreationOptions = taskCreationOptions, cancellationToken = c.Token)))

        static member OnCancel(interruption: unit -> unit) : Async<IDisposable> =
            AsyncCode.make (fun c k ->
                k (c.Token.Register(Action(fun () -> Catch.Run(Action interruption) |> ignore)) :> IDisposable))

        static member TryCancelled(computation: Async<'T>, compensation: OperationCanceledException -> unit) =
            AsyncCode.make (fun c k ->
                let cancel = c.OnCancel
                let error = c.Runner.Error
                let restore () =
                    c.OnCancel <- cancel
                    c.Runner.Error <- error
                c.OnCancel <- (fun () ->
                    restore ()
                    Catch.Run(Action(fun () -> compensation (OperationCanceledException c.Token))) |> ignore
                    cancel ())
                c.Runner.Error <- (fun e -> restore (); error e)
                computation.Invoke(c, fun result -> restore (); k result))

        static member AwaitEvent(event: IEvent<'Delegate,'T>, ?cancelAction: unit -> unit) : Async<'T> =
            AsyncCode.make (fun c k ->
                // The producer may be an OS thread. It only claims and posts
                // the result. Touch the subscription, token and runner here
                // on the thread which owns the scheduler.
                let signal = c.Runner.AtHome(fun () -> ThreadCompletionSource<'T>())
                let mutable subscription: IDisposable = null
                let mutable registration = Unchecked.defaultof<CancellationTokenRegistration>
                let setupError = Catch.Run(Action(fun () ->
                    // A producer may still hold a snapshot after cancellation
                    // closes the current scope. Keep its observer with signal.
                    subscription <- c.Runner.AtHome(fun () ->
                        event.Subscribe(fun value -> signal.TrySetResult value |> ignore))
                    registration <- c.Token.Register(Action(fun () -> signal.TrySetCanceled() |> ignore))))
                // Even a failed Subscribe must release the inbox reservation.
                if not (isNull setupError) then signal.TrySetCanceled() |> ignore
                let resume () =
                    registration.Dispose()
                    if not (isNull subscription) then subscription.Dispose()
                    if not (isNull setupError) then c.Runner.Fail setupError
                    elif signal.Task.IsCanceled then
                        match cancelAction with
                        | Some cancel -> Catch.Run(Action cancel) |> ignore
                        | None -> ()
                        c.Cancel()
                    else k signal.Task.Result
                if signal.Task.IsCompleted then resume ()
                else c.Runner.Await(signal.Task, resume))

        /// A fiber scheduler runs these completions one at a time. Mark the
        /// winner before requesting cancellation, which can run callbacks.
        static member Choice(computations: seq<Async<'T option>>) : Async<'T option> =
            AsyncCode.make (fun c k ->
                let all = Seq.toArray computations
                if all.Length = 0 then k None
                else
                    let group = CancellationTokenSource.CreateLinkedTokenSource(c.Token, CancellationToken.None)
                    let result = AsyncCode.Outcome<'T option>(c.Runner.Home)
                    let mutable left = all.Length
                    // A losing child can be waiting for a task that ignores
                    // cancellation. Its runner and finally blocks still need
                    // the current arena. Delay publication until they finish.
                    let scoped = Arena.Of(Arena.CurrentAllocator()).IsCreated
                    let mutable winner = None
                    let finish win complete =
                        left <- left - 1
                        if winner.IsNone && (win || left = 0) then
                            winner <- Some complete
                            group.Cancel()
                            if not scoped then complete ()
                        if left = 0 then
                            group.Dispose()
                            if scoped then winner.Value ()
                    for child in all do
                        AsyncCode.queue child group.Token
                            (fun value -> finish value.IsSome (fun () -> result.Succeed value))
                            (fun () -> finish true result.Cancel)
                            (fun e -> finish true (fun () -> result.Fail e))
                    result.Await.Invoke(c,k))

        static member Await(task: Task<'T>) = Async.AwaitTask task
        static member Await(task: Task) = Async.AwaitTask task
        static member Await(task: ValueTask<'T>) = Async.AwaitTask(task.AsTask())
        static member Await(task: ValueTask) = Async.AwaitTask(task.AsTask())

        static member StartTaskImmediate(createTask: CancellationToken -> Task<'T>) =
            AsyncCode.make (fun c k -> (Async.AwaitTask(createTask c.Token)).Invoke(c,k))

        static member StartTaskImmediate(createTask: CancellationToken -> Task) =
            AsyncCode.make (fun c k -> (Async.AwaitTask(createTask c.Token)).Invoke(c,k))

        static member StartTaskImmediate(createTask: CancellationToken -> ValueTask<'T>) =
            AsyncCode.make (fun c k -> (Async.Await(createTask c.Token)).Invoke(c,k))

        static member StartTaskImmediate(createTask: CancellationToken -> ValueTask) =
            AsyncCode.make (fun c k -> (Async.Await(createTask c.Token)).Invoke(c,k))

        static member RunSynchronouslyImmediate(computation: Async<'T>, ?cancellationToken: CancellationToken) =
            Async.RunSynchronously(computation, ?cancellationToken = cancellationToken)

        static member Parallel(computations: seq<Async<'T>>) = Async.ParallelAll computations

        static member Parallel(computations: seq<Async<'T>>, ?maxDegreeOfParallelism: int) : Async<'T[]> =
            match maxDegreeOfParallelism with
            | None -> Async.ParallelAll computations
            | Some limit ->
                if limit < 1 then invalidArg "maxDegreeOfParallelism" "The input must be positive."
                AsyncCode.make (fun c k ->
                    let all = Seq.toArray computations
                    let results = Array.zeroCreate<'T> all.Length
                    let mutable next = 0
                    let rec work () =
                        AsyncCode.make (fun worker done' ->
                            if next = all.Length then done' ()
                            else
                                let index = next
                                next <- index + 1
                                all.[index].Invoke(worker, fun value ->
                                    results.[index] <- value
                                    worker.Step(fun () -> (work ()).Invoke(worker, done'))))
                    let workers = Array.init (min limit all.Length) (fun _ -> work ())
                    (Async.ParallelAll workers).Invoke(c, fun _ -> k results))

    [<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
    [<RequireQualifiedAccess>]
    module Async =
        [<CompiledName("Result")>]
        let result<'T> (value: 'T) = AsyncCode.ret value

        let empty = result ()

        [<CompiledName("Bind")>]
        let bind<'T,'U> (binder: 'T -> Async<'U>) (computation: Async<'T>) =
            AsyncCode.bind computation binder

        [<CompiledName("Map")>]
        let map<'T,'U> (mapping: 'T -> 'U) (computation: Async<'T>) =
            bind (mapping >> result) computation

        [<CompiledName("Catch")>]
        let catch<'T> (computation: Async<'T>) =
            AsyncCode.tryWith (map Ok computation) (Error >> result)

        [<CompiledName("CatchWith")>]
        let catchWith<'T> (handler: exn -> 'T) (computation: Async<'T>) =
            AsyncCode.tryWith computation (handler >> result)

        [<CompiledName("Ignore")>]
        let ignore<'T> (computation: Async<'T>) = Async.Ignore computation

        [<CompiledName("ParallelLimit")>]
        let parallelLimit<'T> maxDegreeOfParallelism (computations: seq<Async<'T>>) =
            Async.Parallel(computations, maxDegreeOfParallelism)

        [<CompiledName("ParallelDoLimit")>]
        let parallelDoLimit maxDegreeOfParallelism (computations: seq<Async<unit>>) =
            parallelLimit maxDegreeOfParallelism computations |> ignore

        [<CompiledName("SequentialDo")>]
        let sequentialDo (computations: seq<Async<unit>>) =
            Async.Sequential computations |> ignore

    // ----------------------------------------------------------------- task

    /// Code inside task { }: given the runner and what comes next.
    type TaskCode<'T> = Runner -> ('T -> unit) -> unit

    module private ValueTaskWait =
        // Observe the source itself. AsTask would allocate a permanent
        // copy for a pending reusable operation. Consume exactly once,
        // including on fault and cancellation, before running user code.
        [<NoAlloc; NoThrow>]
        let PendingValueTask (source: Task) (completed: bool) =
            if completed then null else source

    /// Builds task { }: starts at once, on the caller's stack, and gives a
    /// Task with the result, as a C# async method does.
    [<Sealed>]
    type TaskBuilder internal () =
        static let wait (r: Runner) (t: Task) (k: unit -> unit) =
            if t.IsCompleted then r.Step k else r.Await(t, k)

        member _.Zero() : TaskCode<unit> = (fun _ k -> k ())
        member _.Return(v: 'T) : TaskCode<'T> = (fun _ k -> k v)
        member _.Delay(f: unit -> TaskCode<'T>) : TaskCode<'T> = (fun r k -> (f ()) r (k))

        member _.Combine(a: TaskCode<unit>, b: TaskCode<'T>) : TaskCode<'T> =
            (fun r k -> a r (fun () -> b r (k)))

        member _.Bind(t: Task<'T>, f: 'T -> TaskCode<'U>) : TaskCode<'U> =
            (fun r k -> wait r t (fun () -> (f (AsyncCode.result t)) r (k)))

        member _.Bind(t: Task, f: unit -> TaskCode<'U>) : TaskCode<'U> =
            (fun r k -> wait r t (fun () -> t.Wait(); (f ()) r (k)))

        /// Starts the computation (now, with the default token) and waits
        /// for it; what it throws is thrown here.
        member _.Bind(a: Async<'T>, f: 'T -> TaskCode<'U>) : TaskCode<'U> =
            (fun r k ->
                let outcome = AsyncCode.Outcome<'T>(r.Home)
                AsyncCode.start a AsyncCode.defaultSource.Token outcome.Succeed outcome.Cancel outcome.Fail
                wait r outcome.Task (fun () ->
                    if not (isNull outcome.Error) then r.Fail outcome.Error
                    elif outcome.Canceled then raise (OperationCanceledException())
                    else (f outcome.Task.Result) r k))

        // The other awaitables lib's methods return, as .NET's task { }
        // takes any: a ValueTask (Channel.SendAsync), Task.Yield(), and
        // ConfigureAwait's (SuppressThrowing).

        member _.Bind(t: ValueTask<'T>, f: 'T -> TaskCode<'U>) : TaskCode<'U> =
            (fun r k ->
                match ValueTaskWait.PendingValueTask t._task t.IsCompleted with
                | null -> (f t.Result) r k
                | source ->
                    source.CheckVersion(t._version)
                    r.Await(source, fun () -> (f t.Result) r k))

        member _.Bind(t: ValueTask, f: unit -> TaskCode<'U>) : TaskCode<'U> =
            (fun r k ->
                let next () =
                    t.GetAwaiter().GetResult()
                    (f ()) r k
                match ValueTaskWait.PendingValueTask t._task t.IsCompleted with
                | null -> next ()
                | source ->
                    source.CheckVersion(t._version)
                    r.Await(source, next))

        member _.Bind(delay: Temporary.ProviderDelayAwaitable, f: unit -> TaskCode<'U>) : TaskCode<'U> =
            (fun r k ->
                if delay.IsCompleted then (f ()) r k
                else
                    let next () = (f ()) r k
                    wait r (delay.Start()) next)

        member _.Bind(delay: Temporary.DelayAwaitable, f: unit -> TaskCode<'U>) : TaskCode<'U> =
            (fun r k ->
                // A zero delay completes inline even at the Step yield threshold.
                if delay.IsCompleted then (f ()) r k
                else
                    // Construct the continuation and attach the runner before
                    // publishing the timer. Either allocation can exhaust the
                    // arena, in which case no timer may survive the failed bind.
                    let timer = DelayTimer()
                    r.Await(timer, fun () -> (f ()) r k)
                    timer.Schedule(delay.Milliseconds))

        /// Lets the others run first, as await Task.Yield() does.
        member _.Bind(_: System.Runtime.CompilerServices.YieldAwaitable, f: unit -> TaskCode<'U>) : TaskCode<'U> =
            (fun r k -> r.Yield(fun () -> (f ()) r k))

        member _.Bind(a: System.Runtime.CompilerServices.ConfiguredTaskAwaitable, f: unit -> TaskCode<'U>) : TaskCode<'U> =
            (fun r k ->
                let w = a.GetAwaiter()
                let next () =
                    w.GetResult()
                    (f ()) r k
                if w.IsCompleted then r.Step next else r.Await(w.m_task, next))

        member _.Bind(a: System.Runtime.CompilerServices.ConfiguredTaskAwaitable<'T>, f: 'T -> TaskCode<'U>) : TaskCode<'U> =
            (fun r k ->
                let w = a.GetAwaiter()
                let next () = (f (w.GetResult())) r k
                if w.IsCompleted then r.Step next else r.Await(w.m_task, next))

        member b.ReturnFrom(t: Task<'T>) : TaskCode<'T> = b.Bind(t, fun v -> b.Return v)
        member b.ReturnFrom(t: Task) : TaskCode<unit> = b.Bind(t, fun () -> b.Zero())
        member b.ReturnFrom(a: Async<'T>) : TaskCode<'T> = b.Bind(a, fun v -> b.Return v)
        member b.ReturnFrom(t: ValueTask<'T>) : TaskCode<'T> = b.Bind(t, fun v -> b.Return v)
        member b.ReturnFrom(t: ValueTask) : TaskCode<unit> = b.Bind(t, fun () -> b.Zero())

        member _.While(cond: unit -> bool, body: TaskCode<unit>) : TaskCode<unit> =
            (fun r k ->
                let rec loop () =
                    if cond () then body r (fun () -> r.Step loop) else k ()
                loop ())

        // As async's (AsyncCode.tryWith, tryFinally), without cancellation.
        member _.TryFinally(body: TaskCode<'T>, compensation: unit -> unit) : TaskCode<'T> =
            (fun r k ->
                let outer = r.Error
                r.Error <- (fun e ->
                    r.Error <- outer
                    // Closing a scope copies e out of its memory.
                    r.Guard(fun () -> r.Fail(Catch.CleanUp(e, Action compensation))))
                r.Guard(fun () ->
                    body r (fun v ->
                        r.Error <- outer
                        compensation ()
                        k v)))

        member _.TryWith(body: TaskCode<'T>, handler: exn -> TaskCode<'T>) : TaskCode<'T> =
            (fun r k ->
                let outer = r.Error
                r.Error <- (fun e ->
                    r.Error <- outer
                    r.Guard(fun () -> (handler e) r k))
                r.Guard(fun () ->
                    body r (fun v ->
                        r.Error <- outer
                        k v)))

        member b.Using(resource: 'R, body: 'R -> TaskCode<'T>) : TaskCode<'T> when 'R :> IDisposable =
            b.TryFinally(b.Delay(fun () -> body resource), fun () -> if not (isNull (box resource)) then resource.Dispose())

        member b.For(items: seq<'T>, body: 'T -> TaskCode<unit>) : TaskCode<unit> =
            (fun r k ->
                let e = items.GetEnumerator()
                let loop = b.While(e.MoveNext, b.Delay(fun () -> body e.Current))
                b.TryFinally(loop, e.Dispose) r k)

        member _.Run(code: TaskCode<'T>) : Task<'T> =
            let source = TaskCompletionSource<'T>()
            // As AsyncCode.start: the caller goes on with its own allocator.
            let before = Arena.CurrentAllocator()
            // What the code doesn't catch faults the task, as in .NET.
            let r = Runner()
            r.Error <- (fun e -> source.TrySetException e |> ignore)
#if ZERO_CHECKED_TEMPORARY
            let work = Arena.ReserveRequestWork()
#endif
            r.Start(fun () -> code r (fun v -> source.SetResult v))
            Arena.SetAllocator before
#if ZERO_CHECKED_TEMPORARY
            if not (isNull work) then work.Publish(source.Task)
#endif
            source.Task

#if ZERO_CHECKED_TEMPORARY
        // Only the SDK can select these paths, after checking all the
        // iteration's steps. Even creating the first Bind continuation
        // must happen inside the round. Keep the enumerator, driver and
        // wait for the round's signal in the enclosing task instead.
        member private b.Iterations(move: unit -> bool, body: unit -> TaskCode<unit>) : TaskCode<unit> =
            (fun r k ->
                let round = Temporary.AsyncHandler(fun _ ->
                    b.Run(fun inner done' -> (body ()) inner (fun () -> done' 0)))
                let mutable pending = Unchecked.defaultof<ValueTask<int>>
                let mutable advance = Unchecked.defaultof<unit -> unit>
                let resume () =
                    pending.Result |> ignore
                    r.Step advance
                advance <- fun () ->
                    if move () then
                        pending <- round.RunAsync(0)
                        match ValueTaskWait.PendingValueTask pending._task pending.IsCompleted with
                        | null -> resume ()
                        | source -> r.Await(source, resume)
                    else k ()
                advance ())

        [<RequiresUnsafe>]
        member b.ForTemporary(items: seq<'T>, body: 'T -> TaskCode<unit>) : TaskCode<unit> =
            (fun r k ->
                let e = items.GetEnumerator()
                // Even Current can call application code. Read it before
                // entering the iteration, just like MoveNext and Dispose.
                let mutable value = Unchecked.defaultof<'T>
                let move () =
                    if e.MoveNext() then
                        value <- e.Current
                        true
                    else false
                b.TryFinally(b.Iterations(move, (fun () -> body value)), e.Dispose) r k)

        [<RequiresUnsafe>]
        member b.WhileTemporary(cond: unit -> bool, body: TaskCode<unit>) : TaskCode<unit> =
            b.Iterations(cond, (fun () -> body))
#endif

    // ------------------------------------------------------------- mailbox

    /// Where a MailboxProcessor's reply goes: PostAndReply waits for it.
    [<Sealed>]
    type AsyncReplyChannel<'Reply> internal (waiter: Arena.AllocatorSetting, reply: 'Reply -> unit) =
        /// Sends the reply. A string is copied to where the waiting
        /// computation started, so a reply made inside Async.InArena
        /// outlives its arena.
        member _.Reply(value: 'Reply) =
            match box value with
            | :? string as text ->
                let copy: 'Reply = unbox (box (Arena.CopyStringWith(waiter, text)))
                AsyncCode.withAllocator waiter (fun () -> reply copy)
            | _ -> AsyncCode.withAllocator waiter (fun () -> reply value)

    /// With Arena.DebugChecks on when they're made, agents are listed here,
    /// and closing an arena { } or Async.InArena scope stops the program if a
    /// message made inside the scope is still in one's queue: the agent would
    /// take it after it's freed.
    module internal Mailboxes =
        [<Sealed; AllowNullLiteral>]
        type Entry(holdsFrom: Arena.OpenedObjects -> bool, next: Entry) =
            member _.HoldsFrom = holdsFrom
            member _.Next = next

        let mutable private agents: Entry = null

        let add (holdsFrom: Arena.OpenedObjects -> bool) = agents <- Entry(holdsFrom, agents)

        let checkBeforeFree (scope: Arena.OpenedObjects) =
            let mutable entry = agents
            while not (isNull entry) do
                if entry.HoldsFrom scope then
                    Environment.FailFast(
                        "MailboxProcessor: a message made inside an arena scope (arena { } or Async.InArena) is still in an agent's queue as the scope ends, "
                        + "so the agent would take it after it's freed. Make the message outside the scope (a [<Struct>] message is copied), "
                        + "or wait in the scope until the agent has taken it.")
                entry <- entry.Next

    [<Sealed; AllowNullLiteral>]
    type internal Message<'Msg>() =
        [<DefaultValue>] val mutable Value: 'Msg
        [<DefaultValue>] val mutable Next: Message<'Msg>

    /// An agent: a computation that takes the messages posted to it, in
    /// order, one at a time (Receive, Scan). Its body runs as an async
    /// computation on this thread, so it takes turns with the rest of the
    /// program where it waits.
    [<Sealed>]
    type MailboxProcessor<'Msg>(body: MailboxProcessor<'Msg> -> Async<unit>, isThrowExceptionAfterDisposed: bool,
                                ?cancellationToken: CancellationToken) =
        let mutable disposed = false
        let errors = Event<exn>()
        // The messages not yet taken, oldest first.
        let mutable first: Message<'Msg> = null
        let mutable last: Message<'Msg> = null
        let mutable count = 0
        // Set while the body waits for a message.
        let mutable arrived: TaskCompletionSource = null
        // StartScoped's loop's task, set while it waits for a message.
        let mutable wake: Task = null
        // Nodes taken off the queue, for Post to use again: a busy agent
        // makes none once it has as many as it ever holds at once.
        let mutable spare: Message<'Msg> = null
        let mutable started = false
        let token = defaultArg cancellationToken AsyncCode.defaultSource.Token
        // The allocator where the agent was made: its queue's nodes come from
        // it, not from an arena a poster is in (Async.InArena).
        let home = Arena.CurrentAllocator()
        let atHome (f: unit -> 'R) : 'R =
            let current = Arena.CurrentAllocator()
            Arena.SetAllocator home
            let result = f ()
            Arena.SetAllocator current
            result

        // Whether a queued message is from that scope (Mailboxes).
        let holdsFrom (scope: Arena.OpenedObjects) =
            let mutable m = first
            let mutable found = false
            while not found && not (isNull m) do
                found <- Arena.IsInScope(scope, m.Value)
                m <- m.Next
            found

        do if Arena.DebugChecks then atHome (fun () -> Mailboxes.add holdsFrom)

        // Takes the first message `pick` wants (oldest first).
        let take (pick: 'Msg -> 'R voption) : 'R voption =
            let mutable prev: Message<'Msg> = null
            let mutable m = first
            let mutable found = ValueNone
            while found.IsNone && not (isNull m) do
                match pick m.Value with
                | ValueSome _ as r ->
                    found <- r
                    if isNull prev then first <- m.Next else prev.Next <- m.Next
                    if Object.ReferenceEquals(m, last) then last <- prev
                    count <- count - 1
                    m.Value <- Unchecked.defaultof<'Msg>
                    m.Next <- spare
                    spare <- m
                | ValueNone ->
                    prev <- m
                    m <- m.Next
            found

        // Waits until `pick` takes a message, the timeout (milliseconds, -1
        // for none) passes (None), or the computation is canceled.
        let wait (pick: 'Msg -> 'R voption) (timeout: int) : Async<'R option> =
            AsyncCode.make (fun c k ->
                match take pick with
                | ValueSome r -> k (Some r)
                | ValueNone when timeout = 0 -> k None
                | ValueNone ->
                    // Outside any arena the body is in: the timer can outlive it.
                    let r = c.Runner
                    let timer = r.AtHome(fun () -> if timeout > 0 then Task.Delay(timeout) else null)
                    let registration =
                        if c.Token.CanBeCanceled then
                            r.AtHome(fun () -> c.Token.Register(fun () -> if not (isNull arrived) then arrived.TrySetResult() |> ignore))
                        else
                            Unchecked.defaultof<_>
                    let rec attempt () =
                        match take pick with
                        | ValueSome r ->
                            registration.Dispose()
                            k (Some r)
                        | ValueNone when c.Token.IsCancellationRequested ->
                            registration.Dispose()
                            c.Cancel()
                        | ValueNone when not (isNull timer) && timer.IsCompleted ->
                            registration.Dispose()
                            k None
                        | ValueNone ->
                            let signal, t =
                                r.AtHome(fun () ->
                                    let signal = TaskCompletionSource()
                                    signal, (if isNull timer then signal.Task else Task.WhenAny(signal.Task, timer) :> Task))
                            arrived <- signal
                            c.Runner.Await(t, fun () ->
                                arrived <- null
                                attempt ())
                    attempt ())

        let orTimeout (what: string) (a: Async<'R option>) : Async<'R> =
            AsyncCode.bind a (fun r ->
                match r with
                | Some v -> AsyncCode.ret v
                | None -> raise (Exception(what + ": timed out")))

        new(body, ?cancellationToken: CancellationToken) =
            new MailboxProcessor<'Msg>(body, false, ?cancellationToken = cancellationToken)

        /// How long Receive, Scan and PostAndReply wait without a timeout of
        /// their own, in milliseconds (-1: forever, the default).
        member val DefaultTimeout = -1 with get, set

        /// How many messages wait to be taken.
        member _.CurrentQueueLength = count

        /// Reports uncaught body exceptions. Cancellation is a separate exit.
        [<CLIEvent>]
        member _.Error = errors.Publish

        member private x.Prepare() =
            x.MarkStarted()
            AsyncCode.make (fun c k -> (body x).Invoke(c, k))

        member x.Start() =
            AsyncCode.queue (x.Prepare()) token ignore ignore errors.Trigger

        member x.StartImmediate() =
            AsyncCode.start (x.Prepare()) token ignore ignore errors.Trigger

        /// Adds a message to the queue. One posted from inside Async.InArena
        /// must not be made in its arena, as the agent may take it later: a
        /// struct (copied) is fine, as is PostAndReply's.
        member x.Post(message: 'Msg) =
            if not disposed then x.Enqueue message
            elif isThrowExceptionAfterDisposed then raise (ObjectDisposedException("Mailbox"))

        member private _.Enqueue(message: 'Msg) =
            // Not through atHome: its closure would be an object per Post.
            let current = Arena.CurrentAllocator()
            Arena.SetAllocator home
            let m =
                if isNull spare then
                    Message()
                else
                    let m = spare
                    spare <- m.Next
                    m.Next <- null
                    m
            m.Value <- message
            if isNull last then first <- m else last.Next <- m
            last <- m
            count <- count + 1
            if not (isNull arrived) then
                let a = arrived
                arrived <- null
                a.TrySetResult() |> ignore
            elif not (isNull wake) then
                let w = wake
                wake <- null
                w.Complete(false) |> ignore
            Arena.SetAllocator current

        // For StartScoped (fsharp/control/Arena.fs).
        member internal _.TryTakeFirst() : 'Msg voption =
            let m = first
            if isNull m then
                ValueNone
            else
                first <- m.Next
                if isNull first then last <- null
                count <- count - 1
                let value = m.Value
                m.Value <- Unchecked.defaultof<'Msg>
                m.Next <- spare
                spare <- m
                ValueSome value

        member internal _.Wake with set (task: Task) = wake <- task
        member internal _.Token = token
        member internal _.MarkStarted() =
            if started then invalidOp "The MailboxProcessor has already been started."
            started <- true

        /// Waits for the next message (in the body). A timeout ends the program
        /// (TimeoutException in .NET).
        member x.Receive(?timeout: int) : Async<'Msg> =
            orTimeout "MailboxProcessor.Receive" (x.TryReceive(defaultArg timeout x.DefaultTimeout))

        /// Waits for the next message (in the body); None after the timeout.
        member x.TryReceive(?timeout: int) : Async<'Msg option> =
            wait ValueSome (defaultArg timeout x.DefaultTimeout)

        /// Waits for the first message `scanner` returns Some for, leaving the
        /// others queued, and runs what it returned.
        member x.Scan(scanner: 'Msg -> Async<'T> option, ?timeout: int) : Async<'T> =
            orTimeout "MailboxProcessor.Scan" (x.TryScan(scanner, defaultArg timeout x.DefaultTimeout))

        /// As Scan; None after the timeout.
        member x.TryScan(scanner: 'Msg -> Async<'T> option, ?timeout: int) : Async<'T option> =
            let picked = wait (fun m -> match scanner m with Some a -> ValueSome a | None -> ValueNone) (defaultArg timeout x.DefaultTimeout)
            AsyncCode.bind picked (fun a ->
                match a with
                | Some a -> AsyncCode.bind a (fun v -> AsyncCode.ret (Some v))
                | None -> AsyncCode.ret None)

        /// Posts the message `build` makes around a reply channel, and waits
        /// for the reply; None after the timeout.
        member x.PostAndTryAsyncReply(build: AsyncReplyChannel<'Reply> -> 'Msg, ?timeout: int) : Async<'Reply option> =
            let timeout = defaultArg timeout x.DefaultTimeout
            AsyncCode.make (fun c k ->
                // The message, its channel and the task it completes are made
                // where the agent was, so they outlive an arena this is in
                // (Async.InArena) if the agent takes the message after a
                // timeout; a string reply is copied to where this computation
                // started (not an arena it's in: the reply may come after).
                let waiter = c.Runner.Home
                let reply, message =
                    atHome (fun () ->
                        let source = TaskCompletionSource<'Reply>()
                        source.Task, build (AsyncReplyChannel(waiter, fun v -> source.TrySetResult v |> ignore)))
                x.Post message
                if timeout < 0 || reply.IsCompleted then
                    c.Await(reply, fun () -> k (Some reply.Result))
                else
                    let any = c.Runner.AtHome(fun () -> Task.WhenAny(reply, Task.Delay(timeout)))
                    c.Await(any, fun () -> k (if reply.IsCompleted then Some reply.Result else None)))

        /// Posts the message `build` makes around a reply channel, and waits
        /// for the reply. A timeout ends the program (TimeoutException in .NET).
        member x.PostAndAsyncReply(build: AsyncReplyChannel<'Reply> -> 'Msg, ?timeout: int) : Async<'Reply> =
            orTimeout "MailboxProcessor.PostAndAsyncReply" (x.PostAndTryAsyncReply(build, defaultArg timeout x.DefaultTimeout))

        /// PostAndAsyncReply, waited for as Async.RunSynchronously does.
        member x.PostAndReply(build: AsyncReplyChannel<'Reply> -> 'Msg, ?timeout: int) : 'Reply =
            Async.RunSynchronously(x.PostAndAsyncReply(build, defaultArg timeout x.DefaultTimeout))

        /// PostAndTryAsyncReply, waited for as Async.RunSynchronously does.
        member x.TryPostAndReply(build: AsyncReplyChannel<'Reply> -> 'Msg, ?timeout: int) : 'Reply option =
            Async.RunSynchronously(x.PostAndTryAsyncReply(build, defaultArg timeout x.DefaultTimeout))

        /// Makes an agent and starts it.
        static member Start(body: MailboxProcessor<'Msg> -> Async<unit>, ?cancellationToken: CancellationToken) =
            let agent = new MailboxProcessor<'Msg>(body, defaultArg cancellationToken AsyncCode.defaultSource.Token)
            agent.Start()
            agent

        static member StartImmediate(body: MailboxProcessor<'Msg> -> Async<unit>, ?cancellationToken: CancellationToken) =
            let agent = new MailboxProcessor<'Msg>(body, ?cancellationToken = cancellationToken)
            agent.StartImmediate()
            agent

        static member Start(body: MailboxProcessor<'Msg> -> Async<unit>, isThrowExceptionAfterDisposed: bool,
                            ?cancellationToken: CancellationToken) =
            let agent = new MailboxProcessor<'Msg>(body, isThrowExceptionAfterDisposed, ?cancellationToken = cancellationToken)
            agent.Start()
            agent

        static member StartImmediate(body: MailboxProcessor<'Msg> -> Async<unit>, isThrowExceptionAfterDisposed: bool,
                                     ?cancellationToken: CancellationToken) =
            let agent = new MailboxProcessor<'Msg>(body, isThrowExceptionAfterDisposed, ?cancellationToken = cancellationToken)
            agent.StartImmediate()
            agent

        /// Drop queued messages. Cancellation of the body belongs to its token.
        member _.Dispose() =
            disposed <- true
            first <- null
            last <- null
            spare <- null
            count <- 0

        interface IDisposable with
            member x.Dispose() = x.Dispose()

    /// The builders, as FSharp.Core names them.
    [<AutoOpen>]
    module Builders =
        /// async { }: a computation that runs when started.
        let async = AsyncBuilder()

        /// task { }: runs at once, a Task with its result.
        let task = TaskBuilder()

        /// The same as task { } here: there's one thread.
        let backgroundTask = TaskBuilder()

#if ZERO
    /// FSharp.Core's lock, here because Monitor is lib/'s, which FSharp.Core
    /// doesn't reference. Zero mode only: on .NET (dotnet/ZeroLib.FSharp)
    /// FSharp.Core has its own.
    [<AutoOpen>]
    module Locking =
        /// Runs action holding lockObj's monitor, as C#'s lock statement does.
        [<CompiledName("Lock")>]
        let inline lock (lockObj: 'Lock when 'Lock: not struct) ([<InlineIfLambda>] action: unit -> 'T) : 'T =
            let mutable lockTaken = false
            try
                Monitor.Enter(box lockObj, &lockTaken)
                action ()
            finally
                if lockTaken then Monitor.Exit(box lockObj)
#endif

namespace Microsoft.FSharp
    [<assembly: AutoOpen("Microsoft.FSharp.Control")>]
    do ()
