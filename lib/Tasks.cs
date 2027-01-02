// Tasks and async/await on fibers (lib/Fibers.cs).
//
//   static async Task<int> Fetch(int id) { await Task.Delay(100); return id * 2; }
//
//   static async Task<int> Main()
//   {
//       Task<int> a = Fetch(1), b = Fetch(2);      // both start now
//       int[] both = await Task.WhenAll(a, b);     // ~100 ms, not 200
//       return both[0] + both[1];
//   }
//
// The C# compiler turns an async method into a state machine and calls the
// builder here (AsyncTaskMethodBuilder) to run it. The method starts on its
// caller's stack, as in .NET, and runs until it awaits something that isn't
// done yet. Then, also as in .NET, the state machine is copied into a box on
// the heap (its size: a hundred bytes or so), which waits on the task, and
// the call returns to its caller. When the task completes, the box joins a
// queue that one fiber per thread, the dispatcher, works through: it calls
// each state machine again, which runs to its next await or its end.
// - A method that never waits makes no box, and its Task<T> is the only
//   allocation (Task, for one that returns nothing, is shared).
// - Task.Delay makes no fiber: one timer fiber per thread completes them all.
// - Awaiting outside a fiber (in an async Main, or task.Wait() / .Result
//   there) runs the fibers, as Fiber.Run does, until the task is done.
// - Wait() and .Result park the fiber rather than block the thread, so
//   they're safe, unlike in .NET. So are the fibers' own blocking calls
//   (Channel.Receive, Fiber.Sleep) in an async method: when the dispatcher
//   runs into one, it stops being the dispatcher, keeps that method until it
//   ends or awaits, and a new dispatcher runs the other continuations.
// - [AsyncMethodBuilder(typeof(OwnFiberMethodBuilder))] (or <> for a
//   Task<T>) on a method gives it a fiber of its own instead, from its first
//   wait to its end: for one that mostly blocks.
//
// Exceptions: each step of an async method (from its start or an await to
// its next await or its end) runs as a Catch.Run (lib/Catch.cs). A throw in
// a step faults the method's task after closing files and sockets still
// tracked from this or any earlier step of the same method. An
// OperationCanceledException cancels it instead. Awaiting the task, Wait()
// and .Result throw the exception again, so it climbs the awaits until it
// reaches a Catch.Run (around a Wait() in code that isn't async, or
// Catch.RunAsync in code that is) or ends the program, from an async Main.
// Task.Exception is the exception itself: there's no AggregateException.
// An `async void` method that throws ends the program, as in .NET. A task
// that faults and that nothing awaits, waits for or asks about (IsFaulted,
// Exception, Status) is reported on stderr when Main returns or Exit is
// called, where .NET keeps quiet; the exit code stays. ConfigureAwait(
// ConfigureAwaitOptions.SuppressThrowing) awaits without throwing (look at
// IsFaulted and IsCanceled after). ValueTask is in lib/ValueTasks.cs. No
// ContinueWith or SynchronizationContext; ConfigureAwait(bool) changes
// nothing.
//
// Tasks are objects like any other: from the fiber's ObjectAllocator,
// calloc by default (never freed), or an arena's while one is set. A task
// must outlive whoever awaits it, so don't let an arena that made a task
// end before the task's awaiters have finished with it. The allocator
// that makes a suspended method's box also serves its later steps.
//
// On WebAssembly only completed tasks work. A host import can suspend
// the WASM stack and return a completed task without a fiber scheduler.

#nullable enable annotations
using System;
using System.Runtime;
using System.Runtime.CompilerServices;

namespace System.Threading.Tasks
{
    // Faults no one has observed yet, reported when Main returns or
    // Environment.Exit ends the program (not by FailFast, nor if the program
    // never ends, as a server's Fiber.Run doesn't): how many,
    // and a message: the first fault's while no other was waiting to be
    // observed (the first of a run of failures is usually the cause). It's
    // copied, not kept: the task and its exception may be in an arena that's
    // gone by then. If that fault is observed later, the report has no
    // message.
    static class UnobservedFaults
    {
        const int MessageCapacity = 200;

        struct Message
        {
            public fixed byte Bytes[MessageCapacity];
        }

        static int s_count;
        static int s_lastNumber;
        // The fault whose message Message holds; 0 once it's been observed.
        static int s_messageNumber;
        static int s_messageLength;
        static Message s_message;
        static int s_installed;
        static unsafe delegate*<void> s_nextAtMainReturn;
        static unsafe delegate*<void> s_nextAtExit;

        internal static int Faulted(string? message)
        {
            if (s_installed == 0 && Interlocked.CompareExchange(ref s_installed, 1, 0) == 0)
                unsafe
                {
                    // SAFETY: static methods.
                    s_nextAtMainReturn = Environment.AddAtMainReturn(&AtMainReturn);
                    s_nextAtExit = Environment.AddAtExit(&AtExit);
                }
            Interlocked.Increment(ref s_count);
            int number = Interlocked.Increment(ref s_lastNumber);
            if (s_messageNumber != 0)
                return number;
            int length = 0;
            if (message != null)
                for (int i = 0; i < message.Length && length < MessageCapacity; i++)
                {
                    char c = message[i];
                    unsafe { s_message.Bytes[length++] = c < 0x80 ? (byte)c : (byte)'?'; } // SAFETY: length < MessageCapacity
                }
            s_messageLength = length;
            s_messageNumber = number;
            return number;
        }

        internal static void Observed(int number)
        {
            Interlocked.Decrement(ref s_count);
            if (s_messageNumber == number)
                s_messageNumber = 0;
        }

        static void AtMainReturn()
        {
            Report();
            unsafe
            {
                // SAFETY: the check this one replaced, a static method.
                if (s_nextAtMainReturn != null)
                    s_nextAtMainReturn();
            }
        }

        static void AtExit()
        {
            Report();
            unsafe
            {
                // SAFETY: the report this one replaced, a static method.
                if (s_nextAtExit != null)
                    s_nextAtExit();
            }
        }

        static void Report()
        {
            int count = s_count;
            if (count > 0)
            {
                Write(count == 1 ? "Unobserved task exception: a task faulted and nothing awaited it"
                    : string.Concat("Unobserved task exceptions: ", count.ToString(), " tasks faulted and nothing awaited them"));
                if (s_messageNumber != 0)
                {
                    Write(count == 1 ? ": " : "; the first: ");
                    unsafe
                    {
                        // SAFETY: s_messageLength bytes of the buffer were written.
                        fixed (byte* bytes = s_message.Bytes)
                            Platform.write(2, bytes, (nuint)s_messageLength);
                    }
                }
                Write("\n");
            }
        }

        // Our own ASCII text, under 128 characters.
        static void Write(string text)
        {
            unsafe
            {
                // SAFETY: text is shorter than the buffer.
                byte* buffer = stackalloc byte[128];
                int length = 0;
                foreach (char c in text)
                    buffer[length++] = (byte)c;
                Platform.write(2, buffer, (nuint)length);
            }
        }
    }

#if !ZERO_DOTNET
    /// <summary>Options for creating tasks. Completion sources accept only
    /// AttachedToParent and RunContinuationsAsynchronously.</summary>
    [Flags]
    public enum TaskCreationOptions
    {
        None = 0,
        PreferFairness = 1,
        LongRunning = 2,
        AttachedToParent = 4,
        DenyChildAttach = 8,
        HideScheduler = 16,
        RunContinuationsAsynchronously = 64
    }
#endif

    /// <summary>An operation that completes later: await it, or Wait for it.</summary>
    public partial class Task
    {
        bool _completed;
        bool _canceled;
        // Fits beside the status flags. Continuations already go through the
        // dispatcher, and a promise has no executing parent on this scheduler.
        byte _creationOptions;

        /// <summary>The options supplied when creating this task.</summary>
        public TaskCreationOptions CreationOptions => (TaskCreationOptions)_creationOptions;

        internal void SetPromiseOptions(TaskCreationOptions creationOptions)
        {
            const TaskCreationOptions allowed = TaskCreationOptions.AttachedToParent |
                TaskCreationOptions.RunContinuationsAsynchronously;
            if ((creationOptions & ~allowed) != 0)
                throw new ArgumentOutOfRangeException(nameof(creationOptions));
            _creationOptions = (byte)creationOptions;
        }

        // Faulted: what the method threw. Canceled: the
        // OperationCanceledException, if one did the canceling.
        internal Exception? _exception;
        // An async void method's: a fault ends the program.
        internal bool FaultEndsProgram;
        // Faulted and not yet observed (awaited, waited for, or asked about):
        // its number among faults, for the report when Main returns. 0 once
        // observed, or if it never faulted.
        int _faultNumber;
        // Fibers parked in Wait, in order, linked through their records' Next.
        unsafe Fiber.Record* _waiters;
        // Told when this task completes: WhenAll, WhenAny, OnCompleted.
        Observer? _observers;

        // Only one builder drives a task. The dispatcher stores its
        // Continuation here. A dedicated fiber already has the machine on
        // its stack and stores the Task it waits for instead. Sharing this
        // slot leaves room for the handles without growing every Task.
        internal object? WaitState;
        internal bool HasFiber;
        internal nint SuspendedHandles;

        // MoveNext may suspend again and refill the slot before it returns.
        internal nint TakeHandles()
        {
            nint saved = SuspendedHandles;
            SuspendedHandles = 0;
            return saved;
        }

        // A task that its owner uses again and again (PeriodicTimer's, a
        // channel's), handed out only inside a ValueTask, as .NET's
        // IValueTaskSource is. Each use has a Version, which the ValueTask
        // keeps; reading the result (GetResult, AsTask) frees the task for its
        // next use (Owned false). So a loop that awaits one allocates nothing.
        internal bool Reusable;
        internal bool Owned;
        internal int Version;

        // Starts the next use: not completed, a new version, owned until read.
        internal void Reset()
        {
            Observe();
            _completed = false;
            _canceled = false;
            _exception = null;
            Version++;
            Owned = true;
        }

        // A ValueTask over this task belongs to this use of it?
        internal void CheckVersion(int version)
        {
            if (Reusable && version != Version)
                Environment.FailFast("ValueTask: awaited after its operation was reused (a ValueTask from a timer or channel can be awaited only once, as in .NET: use AsTask() to keep it)");
        }

        internal void Release()
        {
            if (Reusable)
                Owned = false;
        }

        internal Task() { }
        internal Task(bool completed) { _completed = completed; }

        /// <summary>Whether the task has finished.</summary>
        public bool IsCompleted => _completed;

        /// <summary>Whether the task has finished, wasn't canceled, and didn't throw.</summary>
        public bool IsCompletedSuccessfully => _completed && !_canceled && _exception == null;

        /// <summary>Whether the task ended with an exception (Exception says which).</summary>
        public bool IsFaulted
        {
            get
            {
                Observe();
                return _completed && !_canceled && _exception != null;
            }
        }

        /// <summary>Whether the task was canceled (it has then also completed).</summary>
        public bool IsCanceled => _canceled;

        /// <summary>
        /// What the task threw, once it has faulted; null otherwise. The
        /// exception itself, not an AggregateException as in .NET.
        /// </summary>
        public Exception? Exception => IsFaulted ? _exception : null;

        /// <summary>RanToCompletion, Faulted, Canceled, or WaitingForActivation while it runs.</summary>
        public TaskStatus Status
        {
            get
            {
                Observe();
                return !_completed ? TaskStatus.WaitingForActivation
                    : _canceled ? TaskStatus.Canceled
                    : _exception != null ? TaskStatus.Faulted
                    : TaskStatus.RanToCompletion;
            }
        }

        /// <summary>A task that has already completed.</summary>
        public static Task CompletedTask { get; } = new Task(true);

        // Marks the task done (or canceled) and wakes whoever waits for it.
        // False if it already was.
        internal bool Complete(bool canceled = false)
        {
            if (_completed)
                return false;
            // A resumed method owns the current step. Its OnCompleted
            // observers run inline and can already free the memory that
            // held its cleanup. Completing a TaskCompletionSource or a
            // timer here must leave the current method's cleanup alone.
            if ((WaitState != null || HasFiber) && !canceled && _exception == null)
                Catch.StepSucceeded();
            _completed = true;
            _canceled = canceled;
            unsafe
            {
                // SAFETY: parked fibers' records, alive while parked.
                while (_waiters != null)
                {
                    Fiber.Record* f = _waiters;
                    _waiters = f->Next;
                    Fiber.Leaves(f, Fiber.Place.Task);
                    Fiber.Wake(f, true);
                }
            }
            // One at a time, taken off the list as it's called: the ones not
            // called yet stay on it, so an observer that one of them
            // removes (WaitAsync canceled by a callback, which may then free
            // its memory) is never called. After the last, the task isn't
            // read again: a callback may end the scope it's in.
            Observer? o = _observers;
            while (o != null)
            {
                Observer? next = o.Next;
                _observers = next;
                o.Detach(); // Completed may reuse it
                o.Completed(this);
                if (next == null)
                    break;
                o = _observers;
            }
            return true;
        }

        // Ends the task with what was thrown: faulted, or canceled for an
        // OperationCanceledException (which awaiting throws again). False if
        // it had already completed.
        internal bool Fail(Exception exception)
        {
            if (_completed)
                return false;
            if (FaultEndsProgram)
                Environment.FailFast(string.Concat("Unhandled exception: ", exception.Message));
            _exception = exception;
            if (exception is not OperationCanceledException)
                _faultNumber = UnobservedFaults.Faulted(exception.Message);
            return Complete(exception is OperationCanceledException);
        }

        // Somebody looked at how the task ended: its fault, if any, isn't
        // reported when Main returns.
        internal void Observe()
        {
            if (_faultNumber != 0)
            {
                UnobservedFaults.Observed(_faultNumber);
                _faultNumber = 0;
            }
        }

        // Ends the task as done ended: canceled, faulted, or completed. A
        // fault passes to this task, which is the one awaited: done's counts
        // as observed (as .NET's TrySetFromTask marks it handled), or it would
        // be reported when Main returns although the program handled it.
        internal bool CompleteAs(Task done)
        {
            if (done._exception != null)
            {
                done.Observe();
                return Fail(done._exception);
            }
            return Complete(done._canceled);
        }

        // What awaiting the task throws, or null: its exception, or for a
        // cancel without one, a TaskCanceledException (made here, so only
        // when it's thrown).
        internal Exception? Failure
        {
            get
            {
                Observe();
                return _exception ?? (_canceled ? new TaskCanceledException() : null);
            }
        }

        internal void AddObserver(Observer observer)
        {
#if !ZERO_DOTNET
            Arena.PendingObservers.Add(observer);
#endif
            observer.Next = _observers;
            _observers = observer;
        }

        // WhenAny registers all inputs in one pass without yielding. If
        // this input occurred earlier, our Forward is still at the head.
        // Register only once so completing the winner never needs to
        // remove a second observer from its own traversal.
        internal bool WatchOnce(IObserved target)
        {
            if (_observers is Forward head && head.Target == target)
                return false;
            AddObserver(new Forward(target));
            return true;
        }

        // Takes target's Forward off the observers, once target has stopped
        // waiting for this task (WhenAny won by another, WaitAsync canceled):
        // target and its Forward may be in an object scope that ends before
        // this task completes.
        internal void RemoveObserver(IObserved target)
        {
            Observer? previous = null;
            for (Observer? o = _observers; o != null; o = o.Next)
            {
                if (o is Forward forward && forward.Target == target)
                {
                    if (previous == null)
                        _observers = o.Next;
                    else
                        previous.Next = o.Next;
                    o.Detach();
                    return;
                }
                previous = o;
            }
        }

        /// <summary>
        /// Waits for the task to complete. In a fiber, the fiber waits and the
        /// others run; outside one, the fibers run until the task is done.
        /// Throws what the task threw, or a TaskCanceledException if it was
        /// canceled: inside a Catch.Run that comes back there, and outside
        /// one it ends the program.
        /// </summary>
        public void Wait()
        {
            WaitDone();
            ThrowIfFailed();
        }

        // Throws as awaiting the task does in .NET: what it threw, or for a
        // cancel, the OperationCanceledException that did it or a
        // TaskCanceledException.
        internal void ThrowIfFailed()
        {
            Observe();
            if (_exception != null || _canceled)
                throw Failure!;
        }

        // Waits until the task has completed or been canceled.
        internal void WaitDone()
        {
            if (_completed)
                return;
            if (OperatingSystem.IsWasi())
                throw new PlatformNotSupportedException("WebAssembly cannot wait for an incomplete task.");
            unsafe
            {
                // SAFETY: the current fiber's record, which stays alive while
                // it's parked on our list.
                Fiber.Record* current = Fiber.CurrentRecord;
                if (current == null)
                {
                    Fiber.RunUntil(this);
                    return;
                }
                Fiber.Joins(current, Fiber.Place.Task);
                current->Next = null;
                if (_waiters == null)
                {
                    _waiters = current;
                }
                else
                {
                    Fiber.Record* last = _waiters;
                    while (last->Next != null)
                        last = last->Next;
                    last->Next = current;
                }
            }
            Fiber.Park("Task.Wait: not in a fiber");
        }

        public TaskAwaiter GetAwaiter() => new TaskAwaiter(this);

        /// <summary>Returns something to await, as in .NET. The argument changes nothing: there's no context to return to.</summary>
        public ConfiguredTaskAwaitable ConfigureAwait(bool continueOnCapturedContext) => new ConfiguredTaskAwaitable(this, ConfigureAwaitOptions.None);

        /// <summary>
        /// Returns something to await. SuppressThrowing: awaiting a canceled or
        /// faulted task returns rather than throwing (look at IsCanceled and
        /// IsFaulted after). ForceYielding: the await lets the others run even if the
        /// task is done.
        /// </summary>
        public ConfiguredTaskAwaitable ConfigureAwait(ConfigureAwaitOptions options) => new ConfiguredTaskAwaitable(this, options);

        /// <summary>
        /// A task that completes when this one does, or is canceled when
        /// <paramref name="cancellationToken"/> is, whichever comes first. This
        /// task carries on either way.
        /// </summary>
        public Task WaitAsync(CancellationToken cancellationToken)
        {
            if (_completed || !cancellationToken.CanBeCanceled)
                return this;
            if (cancellationToken.IsCancellationRequested)
                return FromCanceled(cancellationToken);
            var wait = new WaitAsyncTask<VoidResult>(this);
            wait.Start(cancellationToken);
            return wait;
        }

        /// <summary>A task canceled already.</summary>
        public static Task FromCanceled(CancellationToken cancellationToken)
        {
            Task task = new Task();
            task.Fail(new TaskCanceledException(cancellationToken));
            return task;
        }

        /// <summary>A task canceled already.</summary>
        public static Task<TResult> FromCanceled<TResult>(CancellationToken cancellationToken)
        {
            Task<TResult> task = new Task<TResult>();
            task.Fail(new TaskCanceledException(cancellationToken));
            return task;
        }

        /// <summary>A task with <paramref name="result"/>, already completed.</summary>
        public static Task<TResult> FromResult<TResult>(TResult result) => new Task<TResult>(result);

        /// <summary>
        /// A task that completes after <paramref name="millisecondsDelay"/>: 0
        /// completed now, -1 (Timeout.Infinite) never, as in .NET.
        /// </summary>
        public static Task Delay(int millisecondsDelay)
        {
            if (millisecondsDelay < -1)
                throw new ArgumentOutOfRangeException(nameof(millisecondsDelay));
            if (millisecondsDelay == 0)
                return CompletedTask;
            if (millisecondsDelay == -1)
                return new Task();
            return DelayTimer.Add(millisecondsDelay);
        }

        /// <summary>A task that completes after <paramref name="delay"/> (rounded up to milliseconds).</summary>
        public static Task Delay(TimeSpan delay) => Delay(DelayTimer.Milliseconds(delay));

        // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores).
        static readonly Action<object?> s_cancelDelay = static t => DelayTimer.Cancel((DelayTimer)t!);

        /// <summary>
        /// A task that completes after <paramref name="millisecondsDelay"/>, or
        /// is canceled when <paramref name="cancellationToken"/> is, whichever
        /// is first. -1 (Timeout.Infinite): only when canceled.
        /// </summary>
        public static Task Delay(int millisecondsDelay, CancellationToken cancellationToken)
        {
            if (millisecondsDelay < -1)
                throw new ArgumentOutOfRangeException(nameof(millisecondsDelay));
            if (cancellationToken.IsCancellationRequested)
                return FromCanceled(cancellationToken);
            if (millisecondsDelay == 0)
                return CompletedTask;
            if (!cancellationToken.CanBeCanceled)
                return millisecondsDelay == -1 ? new Task() : DelayTimer.Add(millisecondsDelay);
            DelayTimer task = millisecondsDelay == -1 ? new DelayTimer() : DelayTimer.Add(millisecondsDelay);
            task.Registration = cancellationToken.Register(s_cancelDelay, task);
            return task;
        }

        /// <summary>Delay(milliseconds, cancellationToken), with the delay rounded up to milliseconds.</summary>
        public static Task Delay(TimeSpan delay, CancellationToken cancellationToken) => Delay(DelayTimer.Milliseconds(delay), cancellationToken);

        /// <summary>A task that completes after <paramref name="delay"/> by <paramref name="timeProvider"/>'s clock.</summary>
        public static Task Delay(TimeSpan delay, TimeProvider timeProvider) => Delay(delay, timeProvider, default);

        /// <summary>
        /// A task that completes after <paramref name="delay"/> by
        /// <paramref name="timeProvider"/>'s clock (a timer it creates), or is
        /// canceled when <paramref name="cancellationToken"/> is.
        /// TimeProvider.System is the same as Delay(delay, cancellationToken).
        /// </summary>
        public static Task Delay(TimeSpan delay, TimeProvider timeProvider, CancellationToken cancellationToken)
        {
            if (timeProvider == null)
                throw new ArgumentNullException(nameof(timeProvider));
            if (timeProvider == TimeProvider.System)
                return Delay(delay, cancellationToken);
            if (delay != Timeout.InfiniteTimeSpan && delay < TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(delay));
            if (cancellationToken.IsCancellationRequested)
                return FromCanceled(cancellationToken);
            if (delay == TimeSpan.Zero)
                return CompletedTask;
            var task = new ProviderDelay();
            task.Start(delay, timeProvider, cancellationToken);
            return task;
        }

        /// <summary>Runs <paramref name="action"/> on a new fiber.</summary>
        public static Task Run(Action action) => Run(action, default);

        // As above: made by the static constructor (scripts/static-stores).
        static readonly CatchAction<RunState<Action, Task>> s_runBody = static (ref RunState<Action, Task> s) => s.Body();

        // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores).
        static readonly Action<RunState<Action, Task>> s_runAction = static r =>
        {
            if (r.Token.IsCancellationRequested)
            {
                r.Task.Complete(true);
                return;
            }
            Exception? thrown = Catch.Run(ref r, s_runBody);
            if (thrown != null)
                r.Task.Fail(thrown);
            else
                r.Task.Complete();
        };

        /// <summary>
        /// Runs <paramref name="action"/> on a new fiber, unless
        /// <paramref name="cancellationToken"/> is canceled before the fiber
        /// starts: then the task is canceled. A running action isn't stopped.
        /// </summary>
        public static Task Run(Action action, CancellationToken cancellationToken)
        {
            Task task = new Task();
            Fiber.Spawn(new RunState<Action, Task>(action, task, cancellationToken), s_runAction);
            return task;
        }

        /// <summary>Runs <paramref name="function"/> on a new fiber: the task has its result.</summary>
        public static Task<TResult> Run<TResult>(Func<TResult> function) => Run(function, default);

        // As above, in a class of its own for the method's type parameter (scripts/static-stores).
        static class RunValue<TResult>
        {
            internal static readonly Action<RunState<Func<TResult>, Task<TResult>>> Body = static r =>
            {
                if (r.Token.IsCancellationRequested)
                {
                    r.Task.Complete(true);
                    return;
                }
                Exception? thrown = Catch.Run(r.Body, out TResult? result);
                if (thrown != null)
                    r.Task.Fail(thrown);
                else
                    r.Task.TrySetResult(result!);
            };
        }

        /// <summary>Run, canceled instead if <paramref name="cancellationToken"/> is before the fiber starts.</summary>
        public static Task<TResult> Run<TResult>(Func<TResult> function, CancellationToken cancellationToken)
        {
            Task<TResult> task = new Task<TResult>();
            Fiber.Spawn(new RunState<Func<TResult>, Task<TResult>>(function, task, cancellationToken), RunValue<TResult>.Body);
            return task;
        }

        /// <summary>Runs <paramref name="function"/> (an async lambda) on a new fiber, and completes (or is canceled) when its task does.</summary>
        public static Task Run(Func<Task> function) => Run(function, default);

        // As above: made by the static constructor (scripts/static-stores).
        static readonly Action<RunState<Func<Task>, Task>> s_runAsync = static r =>
        {
            if (r.Token.IsCancellationRequested)
            {
                r.Task.Complete(true);
                return;
            }
            // A lambda that isn't async can throw here, before it has a task.
            Exception? thrown = Catch.Run(r.Body, out Task? inner);
            if (thrown != null)
            {
                r.Task.Fail(thrown);
                return;
            }
            inner!.WaitDone();
            r.Task.CompleteAs(inner);
        };

        /// <summary>Run, canceled instead if <paramref name="cancellationToken"/> is before the fiber starts.</summary>
        public static Task Run(Func<Task> function, CancellationToken cancellationToken)
        {
            Task task = new Task();
            Fiber.Spawn(new RunState<Func<Task>, Task>(function, task, cancellationToken), s_runAsync);
            return task;
        }

        /// <summary>Runs <paramref name="function"/> (an async lambda) on a new fiber: the task has its task's result.</summary>
        public static Task<TResult> Run<TResult>(Func<Task<TResult>> function) => Run(function, default);

        // As above, in a class of its own for the method's type parameter (scripts/static-stores).
        static class RunAsync<TResult>
        {
            internal static readonly Action<RunState<Func<Task<TResult>>, Task<TResult>>> Body = static r =>
            {
                if (r.Token.IsCancellationRequested)
                {
                    r.Task.Complete(true);
                    return;
                }
                Exception? thrown = Catch.Run(r.Body, out Task<TResult>? inner);
                if (thrown != null)
                {
                    r.Task.Fail(thrown);
                    return;
                }
                inner!.WaitDone();
                if (inner.IsCompletedSuccessfully)
                    r.Task.TrySetResult(inner._result);
                else
                    r.Task.CompleteAs(inner);
            };
        }

        /// <summary>Run, canceled instead if <paramref name="cancellationToken"/> is before the fiber starts.</summary>
        public static Task<TResult> Run<TResult>(Func<Task<TResult>> function, CancellationToken cancellationToken)
        {
            Task<TResult> task = new Task<TResult>();
            Fiber.Spawn(new RunState<Func<Task<TResult>>, Task<TResult>>(function, task, cancellationToken), RunAsync<TResult>.Body);
            return task;
        }

        readonly struct RunState<TBody, TTask>(TBody body, TTask task, CancellationToken token)
        {
            public readonly TBody Body = body;
            public readonly TTask Task = task;
            public readonly CancellationToken Token = token;
        }

        /// <summary>Awaiting it lets the fibers that are ready run first.</summary>
        public static YieldAwaitable Yield() => default;

        // What YieldAwaiter hands the builder: the fiber yields instead of
        // waiting. Never completes.
        internal static readonly Task YieldMarker = new Task();

        /// <summary>A task that completes when all of <paramref name="tasks"/> have.</summary>
        public static Task WhenAll(params Task[] tasks)
        {
            WhenAllTask all = new WhenAllTask();
            all.Watch(tasks);
            return all;
        }

        /// <summary>A task that completes when all of <paramref name="tasks"/> have, with their results in order.</summary>
        public static Task<TResult[]> WhenAll<TResult>(params Task<TResult>[] tasks)
        {
            WhenAllTask<TResult> all = new WhenAllTask<TResult>(tasks);
            all.Watch(tasks);
            return all;
        }

        /// <summary>A task that completes when the first of <paramref name="tasks"/> does: its result is that task.</summary>
        public static Task<Task> WhenAny(params Task[] tasks)
        {
            WhenAnyTask<Task> any = new WhenAnyTask<Task>(tasks);
            any.Watch();
            return any;
        }

        /// <summary>A task that completes when the first of <paramref name="tasks"/> does: its result is that task.</summary>
        public static Task<Task<TResult>> WhenAny<TResult>(params Task<TResult>[] tasks)
        {
            WhenAnyTask<Task<TResult>> any = new WhenAnyTask<Task<TResult>>(tasks);
            any.Watch();
            return any;
        }

        /// <summary>Waits for all of <paramref name="tasks"/>. Ends the program if one was canceled.</summary>
        public static void WaitAll(params Task[] tasks)
        {
            foreach (Task t in tasks)
                t.Wait();
        }
    }

    /// <summary>A Task with a result.</summary>
    public class Task<TResult> : Task
    {
        internal TResult _result = default!;

        internal Task() { }
        internal Task(TResult result) : base(true) { _result = result; }

        /// <summary>The result, waiting for it first as Wait does, which throws if the task faulted or was canceled.</summary>
        public TResult Result
        {
            get
            {
                Wait();
                return _result;
            }
        }

        /// <summary>A task that completes with this one's result, or is canceled when <paramref name="cancellationToken"/> is, whichever is first.</summary>
        public new Task<TResult> WaitAsync(CancellationToken cancellationToken)
        {
            if (IsCompleted || !cancellationToken.CanBeCanceled)
                return this;
            if (cancellationToken.IsCancellationRequested)
                return FromCanceled<TResult>(cancellationToken);
            var wait = new WaitAsyncTask<TResult>(this);
            wait.Start(cancellationToken);
            return wait;
        }

        internal bool TrySetResult(TResult result)
        {
            if (IsCompleted)
                return false;
            _result = result;
            return Complete();
        }

        public new TaskAwaiter<TResult> GetAwaiter() => new TaskAwaiter<TResult>(this);

        /// <summary>Returns something to await, as in .NET. The argument changes nothing.</summary>
        public new ConfiguredTaskAwaitable<TResult> ConfigureAwait(bool continueOnCapturedContext) => new ConfiguredTaskAwaitable<TResult>(this, ConfigureAwaitOptions.None);

        /// <summary>
        /// Returns something to await. ForceYielding: the await lets the others
        /// run even if the task is done. SuppressThrowing isn't allowed (there
        /// would be no result to return), as in .NET: await the task as a Task.
        /// </summary>
        public new ConfiguredTaskAwaitable<TResult> ConfigureAwait(ConfigureAwaitOptions options)
        {
            if ((options & ConfigureAwaitOptions.SuppressThrowing) != 0)
                throw new ArgumentOutOfRangeException(nameof(options), "ConfigureAwaitOptions.SuppressThrowing isn't supported by Task<TResult>: cast the task to Task first.");
            return new ConfiguredTaskAwaitable<TResult>(this, options);
        }
    }

    /// <summary>A task completed by hand: SetResult.</summary>
    public class TaskCompletionSource
    {
        readonly Task _task = new Task();

        /// <summary>Creates a task that this source will complete.</summary>
        public TaskCompletionSource() { }

        /// <summary>Creates a promise with the requested task options.</summary>
        public TaskCompletionSource(TaskCreationOptions creationOptions) => _task.SetPromiseOptions(creationOptions);

        // The thread that made it: only that one may complete it.
        readonly nint _thread = OwnThread.Current;

        public Task Task => _task;

        /// <summary>Completes the task. Stops the program if it already was.</summary>
        public void SetResult()
        {
            OwnThread.Check(_thread);
            if (!_task.Complete())
                Environment.FailFast("TaskCompletionSource.SetResult: the task has already completed");
        }

        /// <summary>Completes the task. False if it already was.</summary>
        public bool TrySetResult() => OwnThread.Check(_thread) && _task.Complete();

        /// <summary>Cancels the task. Stops the program if it had already completed.</summary>
        public void SetCanceled() => SetCanceled(default);

        /// <summary>Cancels the task. Stops the program if it had already completed.</summary>
        public void SetCanceled(CancellationToken cancellationToken)
        {
            OwnThread.Check(_thread);
            if (!_task.Complete(true))
                Environment.FailFast("TaskCompletionSource.SetCanceled: the task has already completed");
        }

        /// <summary>Cancels the task. False if it had already completed.</summary>
        public bool TrySetCanceled() => OwnThread.Check(_thread) && _task.Complete(true);

        /// <summary>Cancels the task. False if it had already completed.</summary>
        public bool TrySetCanceled(CancellationToken cancellationToken) => OwnThread.Check(_thread) && _task.Complete(true);

        /// <summary>Faults the task with <paramref name="exception"/> (an OperationCanceledException cancels it). Stops the program if it had already completed.</summary>
        public void SetException(Exception exception)
        {
            OwnThread.Check(_thread);
            if (!_task.Fail(exception ?? throw new ArgumentNullException(nameof(exception))))
                Environment.FailFast("TaskCompletionSource.SetException: the task has already completed");
        }

        /// <summary>Faults the task. False if it had already completed.</summary>
        public bool TrySetException(Exception exception) => OwnThread.Check(_thread) && _task.Fail(exception ?? throw new ArgumentNullException(nameof(exception)));
    }

    /// <summary>A task with a result, completed by hand: SetResult.</summary>
    public class TaskCompletionSource<TResult>
    {
        readonly Task<TResult> _task = new Task<TResult>();

        /// <summary>Creates a task that this source will complete.</summary>
        public TaskCompletionSource() { }

        /// <summary>Creates a promise with the requested task options.</summary>
        public TaskCompletionSource(TaskCreationOptions creationOptions) => _task.SetPromiseOptions(creationOptions);

        // The thread that made it: only that one may complete it.
        readonly nint _thread = OwnThread.Current;

        public Task<TResult> Task => _task;

        /// <summary>Completes the task with <paramref name="result"/>. Stops the program if it already was.</summary>
        public void SetResult(TResult result)
        {
            OwnThread.Check(_thread);
            if (!_task.TrySetResult(result))
                Environment.FailFast("TaskCompletionSource.SetResult: the task has already completed");
        }

        /// <summary>Completes the task with <paramref name="result"/>. False if it already was.</summary>
        public bool TrySetResult(TResult result) => OwnThread.Check(_thread) && _task.TrySetResult(result);

        /// <summary>Cancels the task. Stops the program if it had already completed.</summary>
        public void SetCanceled() => SetCanceled(default);

        /// <summary>Cancels the task. Stops the program if it had already completed.</summary>
        public void SetCanceled(CancellationToken cancellationToken)
        {
            OwnThread.Check(_thread);
            if (!_task.Complete(true))
                Environment.FailFast("TaskCompletionSource.SetCanceled: the task has already completed");
        }

        /// <summary>Cancels the task. False if it had already completed.</summary>
        public bool TrySetCanceled() => OwnThread.Check(_thread) && _task.Complete(true);

        /// <summary>Cancels the task. False if it had already completed.</summary>
        public bool TrySetCanceled(CancellationToken cancellationToken) => OwnThread.Check(_thread) && _task.Complete(true);

        /// <summary>Faults the task with <paramref name="exception"/> (an OperationCanceledException cancels it). Stops the program if it had already completed.</summary>
        public void SetException(Exception exception)
        {
            OwnThread.Check(_thread);
            if (!_task.Fail(exception ?? throw new ArgumentNullException(nameof(exception))))
                Environment.FailFast("TaskCompletionSource.SetException: the task has already completed");
        }

        /// <summary>Faults the task. False if it had already completed.</summary>
        public bool TrySetException(Exception exception) => OwnThread.Check(_thread) && _task.Fail(exception ?? throw new ArgumentNullException(nameof(exception)));
    }


    // Which thread made a TaskCompletionSource. Tasks belong to their thread
    // and nothing in them is locked, so completing one from another thread
    // (a C library's callback thread, say) would corrupt it: stopped here.
    static partial class OwnThread
    {
        [ThreadStatic] static byte t_marker;

        // This thread, by an address only it has.
        internal static nint Current
        {
#if ZERO_DOTNET
            get => Fiber.ThreadIdentity; // real .NET: each fiber is a thread, and they count as one
#else
            get { unsafe { return (nint)Unsafe.AsPointer(ref t_marker); } } // SAFETY: only compared, never read through
#endif
        }

        internal static bool Check(nint owner)
        {
            if (owner != Current)
                Environment.FailFast("TaskCompletionSource: completed from another thread than the one that made it; use ThreadCompletionSource (lib/ThreadCompletion.cs), which any thread may complete");
            return true;
        }
    }

    /// <summary>What a task is doing (only the states a task here can be in).</summary>
    public enum TaskStatus
    {
        Created,
        WaitingForActivation,
        WaitingToRun,
        Running,
        WaitingForChildrenToComplete,
        RanToCompletion,
        Canceled,
        Faulted,
    }

    /// <summary>How ConfigureAwait awaits (.NET 8's flags).</summary>
    [Flags]
    public enum ConfigureAwaitOptions
    {
        /// <summary>A plain await.</summary>
        None = 0,
        /// <summary>Changes nothing here: there's no context to return to.</summary>
        ContinueOnCapturedContext = 1,
        /// <summary>Awaiting a canceled task returns instead of ending the program.</summary>
        SuppressThrowing = 2,
        /// <summary>The await lets the others run first even if the task is done.</summary>
        ForceYielding = 4,
    }

    // Task.Delay's tasks, in the order they're due, and the one fiber per
    // thread that completes them: it sleeps until the earliest is due, and
    // ends when there are none left, so Fiber.Run can return. A canceled
    // delay leaves the list, so it doesn't keep the fiber (or Run) waiting.
    // Owners that wait again and again (CancelAfter, PeriodicTimer) keep one
    // subclass, which overrides Due rather than completing, and Schedule it
    // each time: no allocation per wait.
    partial class DelayTimer : Task
    {
        long _due;
        DelayTimer? _next, _previous;
        bool _queued;
        // Task.Delay with a token: removed once the delay is over.
        internal CancellationTokenRegistration Registration;

        [ScopeSafe("this thread's list of pending Task.Delay timers: work the program started, which must finish inside the object scope that made it, as above; it empties as the timers fire", nameof(Schedule), nameof(Unlink))]
        [ThreadStatic] static DelayTimer? t_first;
        [ScopeSafe("this thread's list of pending Task.Delay timers: work the program started, which must finish inside the object scope that made it, as above; it empties as the timers fire", nameof(Schedule), nameof(Unlink))]
        [ThreadStatic] static DelayTimer? t_last;
        [ThreadStatic] static bool t_fiber;
        // The fiber is in its own sleep, until the first is due: not in one
        // a Due callback went into, which mustn't be cut short.
        [ThreadStatic] static bool t_idle;
        [ThreadStatic] static unsafe Fiber.Record* t_record;

        internal static int Milliseconds(TimeSpan delay)
        {
            if (delay.Ticks == Timeout.InfiniteTimeSpan.Ticks)
                return -1;
            if (delay.Ticks < 0)
                throw new ArgumentOutOfRangeException(nameof(delay));
            long ms = (delay.Ticks + TimeSpan.TicksPerMillisecond - 1) / TimeSpan.TicksPerMillisecond;
            if (ms > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(delay));
            return (int)ms;
        }

        internal static DelayTimer Add(int milliseconds)
        {
            DelayTimer task = new DelayTimer();
            task.Schedule(milliseconds);
            return task;
        }

        // What the timer fiber does when the delay is over: completes the task.
        internal virtual void Due() => Complete();

        // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores).
        // In a class of its own: a static constructor on a type with
        // [ThreadStatic] fields makes every read of them, on Windows, go through
        // the thread-static helper for types whose constructor hasn't run, which
        // zerocore doesn't have (ILC: "Failed to load type TypeManagerSlot").
        static class Lambdas
        {
            internal static readonly Action<int> Run = static _ => DelayTimer.Run();
        }

        // For Arena.DebugChecks: whether a delay on this thread's list is in
        // [start, end).
        internal static bool WaitingInto(byte* start, byte* end)
        {
            for (DelayTimer? t = t_first; t != null; t = t._next)
                if (AsyncMethods.Inside(t, start, end))
                    return true;
            return false;
        }

        // Puts this delay on the list, due in `milliseconds`. Not while it's on it.
        internal void Schedule(int milliseconds)
        {
            unsafe { Arena.QueuedWork.s_into = &AsyncMethods.QueuedWorkInto; } // SAFETY: a function of lib/
            DelayTimer task = this;
            task._due = Clock.Monotonic + milliseconds * 1_000_000L;
            task._queued = true;
            if (t_last != null && task._due >= t_last._due)
            {
                // The usual case, many delays of one length: due last.
                task._previous = t_last;
                t_last._next = task;
                t_last = task;
                return;
            }
            DelayTimer? before = null, after = t_first;
            while (after != null && after._due <= task._due)
            {
                before = after;
                after = after._next;
            }
            task._previous = before;
            task._next = after;
            if (before == null)
                t_first = task;
            else
                before._next = task;
            if (after == null)
                t_last = task;
            else
                after._previous = task;
            if (before == null)
            {
                // Due sooner than what the fiber sleeps for, or the first.
                if (!t_fiber)
                {
                    t_fiber = true;
                    Fiber.SpawnDetached(0, Lambdas.Run, Fiber.MinStackSize);
                }
                else
                {
                    WakeFiber();
                }
            }
        }

        // Takes a delay off the list without completing it.
        internal static void Remove(DelayTimer task)
        {
            if (!task._queued)
                return;
            bool first = task == t_first;
            Unlink(task);
            if (first)
                WakeFiber(); // to sleep until the new first, or end
        }

        // Its token was canceled.
        internal static void Cancel(DelayTimer task)
        {
            Remove(task);
            task.Complete(true);
        }

        static void Unlink(DelayTimer task)
        {
            if (task._previous != null)
                task._previous._next = task._next;
            else
                t_first = task._next;
            if (task._next != null)
                task._next._previous = task._previous;
            else
                t_last = task._previous;
            task._next = task._previous = null;
            task._queued = false;
        }

        static void WakeFiber()
        {
            unsafe
            {
                // SAFETY: the timer fiber's record, alive while t_fiber.
                if (t_idle && t_record != null && t_record != Fiber.CurrentRecord)
                    Fiber.WakeEarly(t_record);
            }
        }

        static void Run()
        {
            unsafe { t_record = Fiber.CurrentRecord; } // SAFETY: this fiber's record
            while (t_first != null)
            {
                long now = Clock.Monotonic;
                while (t_first != null && t_first._due <= now)
                {
                    DelayTimer due = t_first;
                    Unlink(due);
                    due.Registration.Dispose();
                    due.Due();
                }
                if (t_first != null)
                {
                    t_idle = true;
                    Fiber.Sleep((t_first._due - now + 999_999) / 1_000_000);
                    t_idle = false;
                }
            }
            unsafe { t_record = null; } // SAFETY: a plain store
            t_fiber = false;
        }
    }

    // Task.Delay on a TimeProvider's timer, which it disposes once done.
    sealed class ProviderDelay : Task
    {
        [ScopeSafe("Start runs in the Task.Delay call that makes the ProviderDelay", nameof(Start))]
        ITimer? _timer;
        CancellationTokenRegistration _registration;

        // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores).
        static readonly Action<object?> s_canceled = static d => ((ProviderDelay)d!).Finish(true);

        // As above: made by the static constructor (scripts/static-stores).
        static readonly TimerCallback s_due = static d => ((ProviderDelay)d!).Finish(false);

        internal void Start(TimeSpan delay, TimeProvider provider, CancellationToken token)
        {
            if (token.CanBeCanceled)
                _registration = token.Register(s_canceled, this);
            if (delay != Timeout.InfiniteTimeSpan)
                _timer = provider.CreateTimer(s_due, this, delay, Timeout.InfiniteTimeSpan);
            if (IsCompleted)
                _timer?.Dispose(); // the timer fired, or was canceled, as it was made
        }

        void Finish(bool canceled)
        {
            if (IsCompleted)
                return;
            _timer?.Dispose();
            _registration.Dispose();
            Complete(canceled);
        }
    }

    // No result: for WaitAsyncTask on a plain Task.
    struct VoidResult { }

    // Task.WaitAsync(token): completes as the task does, or is canceled with
    // the token. Task<VoidResult> stands in for a plain Task.
    sealed class WaitAsyncTask<TResult>(Task task) : Task<TResult>, IObserved
    {
        CancellationTokenRegistration _registration;

        // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores).
        static readonly Action<object?> s_canceled = static w => ((WaitAsyncTask<TResult>)w!).Canceled();

        // The token won: the task waited for no longer tells this one.
        void Canceled()
        {
            task.RemoveObserver(this);
            Complete(true);
        }

        internal void Start(CancellationToken token)
        {
            task.AddObserver(new Forward(this));
            _registration = token.Register(s_canceled, this);
        }

        public void Completed(Task done)
        {
            _registration.Dispose();
            if (!done.IsCompletedSuccessfully)
                CompleteAs(done);
            else if (done is Task<TResult> withResult)
                TrySetResult(withResult._result);
            else
                Complete();
        }
    }

    // Told when a task completes. A list per task, linked through Next, so a
    // task can be in several WhenAll/WhenAny at once (each its own Observer).
    internal abstract class Observer
    {
        internal Observer? Next;

        internal void Detach()
        {
            Next = null;
#if !ZERO_DOTNET
            Arena.PendingObservers.Remove(this);
#endif
        }

        internal abstract void Completed(Task task);
    }

    sealed class Forward(IObserved target) : Observer
    {
        internal readonly IObserved Target = target;
        internal override void Completed(Task task) => Target.Completed(task);
    }

    interface IObserved
    {
        void Completed(Task task);
    }

    // Explicit awaiter.OnCompleted captures at registration. The compiler
    // uses Suspend instead, which keeps the flow on its reusable box.
    sealed class ActionObserver(Action action, bool capture) : Observer
    {
#if ZERO_DOTNET
        readonly ExecutionContext? _flow = capture ? ExecutionContext.Capture() : null;
#else
        readonly nint _flow = capture ? AsyncFlow.Capture() : 0;
#endif
        internal override void Completed(Task task)
        {
#if ZERO_DOTNET
            if (_flow != null)
                ExecutionContext.Run(_flow, static callback => ((Action)callback!)(), action);
            else
                action();
#else
            if (!capture)
            {
                action();
                return;
            }
            nint previous = AsyncFlow.Swap(_flow);
            Exception? error = Catch.Run(action);
            AsyncFlow.Restore(previous);
            if (error != null)
                throw error;
#endif
        }
    }

    // WhenAll, once all its tasks have completed: faulted with the first
    // exception if any faulted (.NET gathers them all in an
    // AggregateException), else canceled if any was.
    sealed class WhenAllTask : Task, IObserved
    {
        int _left;
        bool _canceled;
        Exception? _first;

        internal void Watch(Task[] tasks)
        {
            foreach (Task t in tasks)
                if (!t.IsCompleted)
                {
                    _left++;
                    t.AddObserver(new Forward(this));
                }
                else
                {
                    Note(t);
                }
            if (_left == 0)
                Finish();
        }

        public void Completed(Task task)
        {
            Note(task);
            if (--_left == 0)
                Finish();
        }

        void Note(Task task)
        {
            _canceled |= task.IsCanceled;
            if (task.IsFaulted)
                _first ??= task._exception;
        }

        void Finish()
        {
            if (_first != null)
                Fail(_first);
            else
                Complete(_canceled);
        }
    }

    sealed class WhenAllTask<TResult>(Task<TResult>[] tasks) : Task<TResult[]>, IObserved
    {
        int _left;
        bool _canceled;
        Exception? _first;

        internal void Watch(Task<TResult>[] watched)
        {
            foreach (Task t in watched)
                if (!t.IsCompleted)
                {
                    _left++;
                    t.AddObserver(new Forward(this));
                }
                else
                {
                    Note(t);
                }
            if (_left == 0)
                Finish();
        }

        public void Completed(Task task)
        {
            Note(task);
            if (--_left == 0)
                Finish();
        }

        void Note(Task task)
        {
            _canceled |= task.IsCanceled;
            if (task.IsFaulted)
                _first ??= task._exception;
        }

        void Finish()
        {
            if (_first != null)
            {
                Fail(_first);
                return;
            }
            if (_canceled)
            {
                Complete(true);
                return;
            }
            TResult[] results = new TResult[tasks.Length];
            for (int i = 0; i < results.Length; i++)
                results[i] = tasks[i]._result;
            TrySetResult(results);
        }
    }

    sealed class WhenAnyTask<TTask> : Task<TTask>, IObserved where TTask : Task
    {
        // The tasks watched, to leave the others once one has completed: a
        // copy, since the caller may change its array after WhenAny returns.
        // Made in the constructor, so it's in the same memory as the task
        // (scripts/static-stores).
        TTask[]? _watched;

        internal WhenAnyTask(TTask[] tasks)
        {
            if (tasks.Length == 0)
                Environment.FailFast("Task.WhenAny: no tasks");
            var watched = new TTask[tasks.Length];
            for (int i = 0; i < watched.Length; i++)
                watched[i] = tasks[i];
            _watched = watched;
        }

        internal void Watch()
        {
            TTask[] watched = _watched!;
            foreach (TTask t in watched)
                if (t.IsCompleted)
                {
                    TrySetResult(t);
                    return;
                }
            for (int i = 0; i < watched.Length; i++)
                if (!watched[i].WatchOnce(this))
                    watched[i] = null!; // duplicate, nothing to detach
        }

        // The first to complete wins, and the others stop telling this task
        // (as .NET removes its continuations from them): this task and its
        // Forwards may be in an object scope that ends before they complete.
        // They're left before the result is set, which runs this task's own
        // callbacks: one may end that scope, or throw.
        public void Completed(Task task)
        {
            if (IsCompleted)
                return;
            TTask[]? watched = _watched;
            _watched = null;
            if (watched != null)
                foreach (TTask t in watched)
                    if (t != null && t != task)
                        t.RemoveObserver(this);
            unsafe { TrySetResult(System.Runtime.CompilerServices.Unsafe.As<TTask>(task)); } // SAFETY: only tasks of this type are given this observer
        }
    }
}

namespace System.Runtime.CompilerServices
{
    using System.Threading.Tasks;

    public interface IAsyncStateMachine
    {
        void MoveNext();
        void SetStateMachine(IAsyncStateMachine stateMachine);
    }

    public interface INotifyCompletion
    {
        void OnCompleted(Action continuation);
    }

    public interface ICriticalNotifyCompletion : INotifyCompletion
    {
        void UnsafeOnCompleted(Action continuation);
    }

    [AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
    public sealed class AsyncStateMachineAttribute(Type stateMachineType) : Attribute
    {
        public Type StateMachineType { get; } = stateMachineType;
    }

    // Marks the awaiters of this file: a struct whose one reference field is
    // the Task to wait for (the runtime lays out reference fields first). The
    // builders read it (AsyncMethods.Target) rather than register a
    // continuation.
    internal interface IFiberAwaiter { }

    // An awaiter with more fields than its task (ValueTaskAwaiter<T>): the
    // builders ask it, through a box, for the task to wait for.
    internal interface IWaitTarget
    {
        Task WaitTarget { get; }
    }

    public readonly struct TaskAwaiter : ICriticalNotifyCompletion, IFiberAwaiter
    {
        internal readonly Task m_task;

        internal TaskAwaiter(Task task) { m_task = task; }

        public bool IsCompleted => m_task.IsCompleted;
        public void GetResult() => m_task.Wait();
        public void OnCompleted(Action continuation) => AsyncMethods.OnCompleted(m_task, continuation);
        public void UnsafeOnCompleted(Action continuation) => AsyncMethods.OnCompleted(m_task, continuation, false);
    }

    public readonly struct TaskAwaiter<TResult> : ICriticalNotifyCompletion, IFiberAwaiter
    {
        internal readonly Task<TResult> m_task;

        internal TaskAwaiter(Task<TResult> task) { m_task = task; }

        public bool IsCompleted => m_task.IsCompleted;
        public TResult GetResult() => m_task.Result;
        public void OnCompleted(Action continuation) => AsyncMethods.OnCompleted(m_task, continuation);
        public void UnsafeOnCompleted(Action continuation) => AsyncMethods.OnCompleted(m_task, continuation, false);
    }

    public readonly struct ConfiguredTaskAwaitable
    {
        readonly Task _task;
        readonly ConfigureAwaitOptions _options;

        internal ConfiguredTaskAwaitable(Task task, ConfigureAwaitOptions options)
        {
            _task = task;
            _options = options;
        }

        public ConfiguredTaskAwaiter GetAwaiter() => new ConfiguredTaskAwaiter(_task, _options);

        public readonly struct ConfiguredTaskAwaiter : ICriticalNotifyCompletion, IFiberAwaiter
        {
            internal readonly Task m_task;
            readonly ConfigureAwaitOptions _options;

            internal ConfiguredTaskAwaiter(Task task, ConfigureAwaitOptions options)
            {
                m_task = task;
                _options = options;
            }

            public bool IsCompleted => m_task.IsCompleted && (_options & ConfigureAwaitOptions.ForceYielding) == 0;

            public void GetResult()
            {
                m_task.WaitDone();
                if ((_options & ConfigureAwaitOptions.SuppressThrowing) == 0)
                    m_task.ThrowIfFailed();
                else
                    m_task.Observe(); // ignoring the fault is a choice made
            }

            public void OnCompleted(Action continuation) => AsyncMethods.OnCompleted(m_task, continuation);
            public void UnsafeOnCompleted(Action continuation) => AsyncMethods.OnCompleted(m_task, continuation, false);
        }
    }

    public readonly struct ConfiguredTaskAwaitable<TResult>
    {
        readonly Task<TResult> _task;
        readonly ConfigureAwaitOptions _options;

        internal ConfiguredTaskAwaitable(Task<TResult> task, ConfigureAwaitOptions options)
        {
            _task = task;
            _options = options;
        }

        public ConfiguredTaskAwaiter GetAwaiter() => new ConfiguredTaskAwaiter(_task, _options);

        public readonly struct ConfiguredTaskAwaiter : ICriticalNotifyCompletion, IFiberAwaiter
        {
            internal readonly Task<TResult> m_task;
            readonly ConfigureAwaitOptions _options;

            internal ConfiguredTaskAwaiter(Task<TResult> task, ConfigureAwaitOptions options)
            {
                m_task = task;
                _options = options;
            }

            public bool IsCompleted => m_task.IsCompleted && (_options & ConfigureAwaitOptions.ForceYielding) == 0;
            public TResult GetResult() => m_task.Result;
            public void OnCompleted(Action continuation) => AsyncMethods.OnCompleted(m_task, continuation);
            public void UnsafeOnCompleted(Action continuation) => AsyncMethods.OnCompleted(m_task, continuation, false);
        }
    }

    /// <summary>Runs `async Task` methods (the C# compiler calls it).</summary>
    public struct AsyncTaskMethodBuilder
    {
        [ScopeSafe("the async method's task, made during the call that started the method (its first await, or its end if it never waits), in the caller's scope like the method's own state", nameof(SetException), nameof(Task))]
        Task? _task;

        public static AsyncTaskMethodBuilder Create() => default;

        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine
        {
            // The first step, on the caller's stack: a throw faults the task.
#if ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
            var work = Arena.ReserveRequestWork();
#endif
            Exception? thrown = Catch.StartStep(ref stateMachine);
            if (thrown != null)
                SetException(thrown);
#if ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
            work?.Publish(_task);
#endif
        }

        public void SetStateMachine(IAsyncStateMachine stateMachine) { }

        public Task Task => _task ??= new Task();

        // A method that ends without having waited gets the shared CompletedTask.
        public void SetResult()
        {
            if (_task == null)
                _task = Task.CompletedTask;
            else
                _task.Complete();
        }

        public void SetException(Exception exception) => AsyncMethods.FailStep(_task ??= new Task(), exception);

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
            => AsyncMethods.Suspend(Task, ref awaiter, ref stateMachine);

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine
            => AsyncMethods.Suspend(Task, ref awaiter, ref stateMachine);
    }

    /// <summary>Runs `async Task&lt;T&gt;` methods (the C# compiler calls it).</summary>
    public struct AsyncTaskMethodBuilder<TResult>
    {
        [ScopeSafe("the async method's task, made during the call that started the method (its first await, or its end if it never waits), in the caller's scope like the method's own state", nameof(SetException), nameof(SetResult), nameof(Task))]
        Task<TResult>? _task;

        public static AsyncTaskMethodBuilder<TResult> Create() => default;

        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine
        {
            // The first step, on the caller's stack: a throw faults the task.
#if ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
            var work = Arena.ReserveRequestWork();
#endif
            Exception? thrown = Catch.StartStep(ref stateMachine);
            if (thrown != null)
                SetException(thrown);
#if ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
            work?.Publish(_task);
#endif
        }

        public void SetStateMachine(IAsyncStateMachine stateMachine) { }

        public Task<TResult> Task => _task ??= new Task<TResult>();

        public void SetResult(TResult result)
        {
            if (_task == null)
                _task = new Task<TResult>(result);
            else
                _task.TrySetResult(result);
        }

        public void SetException(Exception exception) => AsyncMethods.FailStep(_task ??= new Task<TResult>(), exception);

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
            => AsyncMethods.Suspend(Task, ref awaiter, ref stateMachine);

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine
            => AsyncMethods.Suspend(Task, ref awaiter, ref stateMachine);
    }

    /// <summary>Runs `async void` methods (the C# compiler calls it). Nothing can wait for one.</summary>
    public struct AsyncVoidMethodBuilder
    {
        [ScopeSafe("the async method's task, made during the call that started the method (its first await, or its end if it never waits), in the caller's scope like the method's own state", nameof(AwaitOnCompleted), nameof(AwaitUnsafeOnCompleted))]
        Task? _task;

        public static AsyncVoidMethodBuilder Create() => default;

        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine
        {
            // The first step, on the caller's stack: a throw faults the task.
            Exception? thrown = Catch.StartStep(ref stateMachine);
            if (thrown != null)
                SetException(thrown);
        }

        public void SetStateMachine(IAsyncStateMachine stateMachine) { }

        public void SetResult() => _task?.Complete();

        // Nothing can await an async void method, so a throw in one ends the
        // program, as in .NET.
        public void SetException(Exception exception)
            => Environment.FailFast(string.Concat("Unhandled exception: ", exception.Message));

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
            => AsyncMethods.Suspend(_task ??= new Task { FaultEndsProgram = true }, ref awaiter, ref stateMachine);

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine
            => AsyncMethods.Suspend(_task ??= new Task { FaultEndsProgram = true }, ref awaiter, ref stateMachine);
    }

    /// <summary>What Task.Yield returns.</summary>
    public readonly struct YieldAwaitable
    {
        public YieldAwaiter GetAwaiter() => new YieldAwaiter(Task.YieldMarker);

        public readonly struct YieldAwaiter : ICriticalNotifyCompletion, IFiberAwaiter
        {
            readonly Task _marker; // first, as IFiberAwaiter needs

            internal YieldAwaiter(Task marker) { _marker = marker; }

            public bool IsCompleted => false;
            public void GetResult() { }
            // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores).
            static readonly Action<Action> s_yieldThenRun = static c => { Fiber.Yield(); c(); };

            public void OnCompleted(Action continuation)
            {
                ArgumentNullException.ThrowIfNull(continuation);
                Fiber.Spawn(continuation, s_yieldThenRun);
            }

            public void UnsafeOnCompleted(Action continuation)
            {
                ArgumentNullException.ThrowIfNull(continuation);
                Fiber.SpawnDetached(continuation, s_yieldThenRun);
            }
        }
    }

    /// <summary>
    /// Put [AsyncMethodBuilder(typeof(OwnFiberMethodBuilder))] on an async
    /// method (or OwnFiberMethodBuilder&lt;&gt; on one returning Task&lt;T&gt;) for
    /// the compiler to use another builder for it.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Delegate | AttributeTargets.Enum | AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
    public sealed class AsyncMethodBuilderAttribute(Type builderType) : Attribute
    {
        public Type BuilderType { get; } = builderType;
    }

    /// <summary>
    /// Runs an `async Task` method on a fiber of its own from its first wait
    /// to its end, rather than as continuations on the dispatcher:
    /// [AsyncMethodBuilder(typeof(OwnFiberMethodBuilder))]. For a method that
    /// blocks (channels, Fiber.Sleep) more than it awaits. The fiber has
    /// Fiber.DefaultStackSize.
    /// </summary>
    public struct OwnFiberMethodBuilder
    {
        [ScopeSafe("the async method's task, made during the call that started the method (its first await, or its end if it never waits), in the caller's scope like the method's own state", nameof(SetException), nameof(Task))]
        Task? _task;

        public static OwnFiberMethodBuilder Create() => default;

        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine
        {
            // The first step, on the caller's stack: a throw faults the task.
            Exception? thrown = Catch.StartStep(ref stateMachine);
            if (thrown != null)
                SetException(thrown);
        }

        public void SetStateMachine(IAsyncStateMachine stateMachine) { }

        public Task Task => _task ??= new Task();

        public void SetResult()
        {
            if (_task == null)
                _task = Task.CompletedTask;
            else
                _task.Complete();
        }

        public void SetException(Exception exception) => AsyncMethods.FailStep(_task ??= new Task(), exception);

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
            => AsyncMethods.SuspendOnFiber(Task, ref awaiter, ref stateMachine);

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine
            => AsyncMethods.SuspendOnFiber(Task, ref awaiter, ref stateMachine);
    }

    /// <summary>OwnFiberMethodBuilder for an `async Task&lt;T&gt;` method.</summary>
    public struct OwnFiberMethodBuilder<TResult>
    {
        [ScopeSafe("the async method's task, made during the call that started the method (its first await, or its end if it never waits), in the caller's scope like the method's own state", nameof(SetException), nameof(SetResult), nameof(Task))]
        Task<TResult>? _task;

        public static OwnFiberMethodBuilder<TResult> Create() => default;

        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine
        {
            // The first step, on the caller's stack: a throw faults the task.
            Exception? thrown = Catch.StartStep(ref stateMachine);
            if (thrown != null)
                SetException(thrown);
        }

        public void SetStateMachine(IAsyncStateMachine stateMachine) { }

        public Task<TResult> Task => _task ??= new Task<TResult>();

        public void SetResult(TResult result)
        {
            if (_task == null)
                _task = new Task<TResult>(result);
            else
                _task.TrySetResult(result);
        }

        public void SetException(Exception exception) => AsyncMethods.FailStep(_task ??= new Task<TResult>(), exception);

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
            => AsyncMethods.SuspendOnFiber(Task, ref awaiter, ref stateMachine);

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine
            => AsyncMethods.SuspendOnFiber(Task, ref awaiter, ref stateMachine);
    }

    // A waiting async method's state machine, boxed: told when what it awaits
    // completes, it joins the dispatcher's queue.
    internal abstract class Continuation : Observer
    {
        internal Continuation? NextReady;

        internal abstract void Resume();

        // Capture again at every wait. Consume the saved share before
        // Resume, which may immediately suspend using this same box.
#if ZERO_DOTNET
        System.Threading.ExecutionContext? _flow;
        internal void CaptureFlow() => _flow = System.Threading.ExecutionContext.Capture();
        internal void Run()
        {
            // SpawnDetached starts the dispatcher with no inherited values.
            // Even when flow was suppressed, Run must restore that clean
            // context so a write cannot escape into the next continuation.
            var flow = _flow ?? System.Threading.ExecutionContext.Capture()!;
            _flow = null;
            System.Threading.ExecutionContext.Run(flow, static box => ((Continuation)box!).Resume(), this);
        }
#else
        nint _flow;
        internal void CaptureFlow() => _flow = AsyncFlow.Capture();
        internal void Run()
        {
            nint previous = AsyncFlow.Swap(_flow);
            _flow = 0;
            Resume();
            AsyncFlow.Restore(previous);
        }
#endif

        internal override void Completed(Task task) => AsyncMethods.Ready(this);
    }

    internal static partial class AsyncMethods
    {
        // F# starts its runners directly, without a C# method builder.
        internal static void StartRunner<T>(T runner, Action<T> start)
        {
#if ZERO_DOTNET
            StepContext.Run(state => start((T)state!), runner);
#else
            nint caller = AsyncFlow.Capture();
            start(runner);
            AsyncFlow.Restore(caller);
#endif
        }

        // Called by an async method builder, never a TaskCompletionSource.
        internal static void FailStep(Task task, Exception exception)
        {
#if ZERO_DOTNET
            Catch.StepFailed(exception);
#endif
            task.Fail(exception);
        }

        class Box<TStateMachine>(TStateMachine stateMachine, Task task) : Continuation where TStateMachine : IAsyncStateMachine
        {
            TStateMachine _stateMachine = stateMachine;

            internal static Box<TStateMachine> Create(TStateMachine machine, Task owner)
            {
                Arena.AllocatorSetting allocator = Arena.CurrentAllocator();
                // SAFETY: only testing whether a custom allocator is active.
                unsafe
                {
                    return allocator.Allocate == null ? new Box<TStateMachine>(machine, owner)
                        : new ScopedBox<TStateMachine>(machine, owner, allocator);
                }
            }

            protected virtual Exception? Step() => Catch.RunStep(ref _stateMachine, task.TakeHandles());

            // A step on the dispatcher: a throw faults the method's task.
            internal override void Resume()
            {
                Exception? thrown = Step();
                if (thrown != null)
                    task.Fail(thrown);
            }
        }

        // Only a box made under a custom allocator pays for the setting.
        // Its storage must already outlive every step. RunStep catches a
        // throw, so we restore the dispatcher even when the task faults.
        sealed class ScopedBox<TStateMachine>(TStateMachine machine, Task owner, Arena.AllocatorSetting allocator)
            : Box<TStateMachine>(machine, owner) where TStateMachine : IAsyncStateMachine
        {
            protected override Exception? Step()
            {
                Arena.AllocatorSetting previous = Arena.CurrentAllocator();
                Arena.SetAllocator(allocator);
                Exception? thrown = base.Step();
                Arena.SetAllocator(previous);
                return thrown;
            }
        }

        // Continuations ready to run, and those that awaited Task.Yield, which
        // run after the other fibers have had a turn.
        [ScopeSafe("the queue of async methods ready or waiting to run on this thread: it holds work the program started, which must finish inside the object scope that made it (lib/Arena.cs: nothing made in a scope may outlive it), and it empties as it runs", nameof(Dispatch), nameof(Ready))]
        [ThreadStatic] static Continuation? t_readyHead;
        [ScopeSafe("the queue of async methods ready or waiting to run on this thread: it holds work the program started, which must finish inside the object scope that made it (lib/Arena.cs: nothing made in a scope may outlive it), and it empties as it runs", nameof(Ready))]
        [ThreadStatic] static Continuation? t_readyTail;
        [ScopeSafe("the queue of async methods ready or waiting to run on this thread: it holds work the program started, which must finish inside the object scope that made it (lib/Arena.cs: nothing made in a scope may outlive it), and it empties as it runs", nameof(Dispatch), nameof(Suspend))]
        [ThreadStatic] static Continuation? t_yieldedHead;
        [ScopeSafe("the queue of async methods ready or waiting to run on this thread: it holds work the program started, which must finish inside the object scope that made it (lib/Arena.cs: nothing made in a scope may outlive it), and it empties as it runs", nameof(Dispatch), nameof(Suspend))]
        [ThreadStatic] static Continuation? t_yieldedTail;
        [ThreadStatic] static bool t_starting; // a dispatcher spawned, not yet running

        // An await found its awaiter not done. The compiler's code has stored
        // the state and the awaiter in the state machine and returns once
        // this does. The first time, the state machine is copied into a box,
        // which then runs it; later awaits happen in the box's copy.
        internal static void Suspend<TAwaiter, TStateMachine>(Task task, ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
        {
            if (OperatingSystem.IsWasi())
                throw new PlatformNotSupportedException("WebAssembly cannot suspend an async method.");
            var box = (Continuation)(task.WaitState ??= Box<TStateMachine>.Create(stateMachine, task));
            Task target = Target(ref awaiter);
            if (target == Task.YieldMarker || target.IsCompleted) // IsCompleted: ForceYielding
            {
                Append(ref t_yieldedHead, ref t_yieldedTail, box);
                EnsureDispatcher();
            }
            else
            {
                target.AddObserver(box);
            }
            box.CaptureFlow();
            // Detach only once setup has succeeded. A throw from Target
            // must still close everything on the current step's mark.
            task.SuspendedHandles = Catch.SuspendHandles();
        }

        // Arena.QueuedWork.s_into: what of this thread's queued work lies in
        // [start, end), memory an object scope's arena is about to free.
        internal static string? QueuedWorkInto(byte* start, byte* end)
        {
            for (Continuation? box = t_readyHead; box != null; box = box.NextReady)
                if (Inside(box, start, end))
                    return "an async method";
            for (Continuation? box = t_yieldedHead; box != null; box = box.NextReady)
                if (Inside(box, start, end))
                    return "an async method (after Task.Yield)";
            return DelayTimer.WaitingInto(start, end) ? "a Task.Delay" : null;
        }

        // Whether the object is in [start, end): addresses only.
        internal static bool Inside(object? o, byte* start, byte* end)
        {
            byte* p;
            unsafe { p = *(byte**)Unsafe.AsPointer(ref o); } // SAFETY: reads the reference itself, nothing through it
            return p >= start && p < end;
        }

        internal static void Ready(Continuation box)
        {
            Append(ref t_readyHead, ref t_readyTail, box);
            EnsureDispatcher();
        }

        static void Append(ref Continuation? head, ref Continuation? tail, Continuation box)
        {
            unsafe { Arena.QueuedWork.s_into = &QueuedWorkInto; } // SAFETY: a function of this class

            box.NextReady = null;
            if (tail == null)
                head = box;
            else
                tail.NextReady = box;
            tail = box;
        }

        // 10 KB on a microcontroller, whose default fiber stack is 4 KB: each
        // step of an async method runs as a Catch.Run, whose saved registers
        // take a few hundred bytes, and an async method that calls another
        // before its first await runs both on this stack. The C64 keeps its
        // 2 KB (its jmp_buf is small and its heap can't spare 2 KB more);
        // elsewhere the default (32 KB and up) has room.
        static int DispatcherStackSize => Fiber.DefaultStackSize == 4 * 1024 ? 10 * 1024 : 0;

        // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores).
        // In a class of its own: a static constructor on a type with
        // [ThreadStatic] fields makes every read of them, on Windows, go through
        // the thread-static helper for types whose constructor hasn't run, which
        // zerocore doesn't have (ILC: "Failed to load type TypeManagerSlot").
        static class Lambdas
        {
            internal static readonly Action<int> Dispatch = static _ => AsyncMethods.Dispatch();
        }

        static void EnsureDispatcher()
        {
            bool running;
            unsafe { running = Fiber.t_dispatcher != null; } // SAFETY: a plain read
            if (running || t_starting)
                return;
            t_starting = true;
            Fiber.SpawnDetached(0, Lambdas.Dispatch, DispatcherStackSize);
        }

        // The dispatcher gave its role up to wait in a blocking call: the
        // continuations already queued need another.
        static void DispatcherLeft()
        {
            if (t_readyHead != null || t_yieldedHead != null)
                EnsureDispatcher();
        }

#if ZERO_TEST_HOOKS
        // Moves a random continuation to the front of the queue.
        static void BringForward(ref Continuation? head, ref Continuation? tail)
        {
            int count = 0;
            for (Continuation? box = head; box != null; box = box.NextReady)
                count++;
            int skip = FiberOrder.Pick(count);
            if (skip == 0)
                return;
            Continuation before = head!;
            for (int i = 1; i < skip; i++)
                before = before.NextReady!;
            Continuation chosen = before.NextReady!;
            before.NextReady = chosen.NextReady;
            if (tail == chosen)
                tail = before;
            chosen.NextReady = head;
            head = chosen;
        }
#endif

        // The dispatcher: runs continuations until there are none, then ends
        // (so Fiber.Run can return). One that waits in a blocking call stops
        // being the dispatcher (Fiber.Park and Sleep see to it); once it's
        // back, it takes the role again if nobody has.
        static void Dispatch()
        {
            unsafe
            {
                // SAFETY: this fiber's record, and plain reads and writes of
                // the thread's dispatcher.
                Fiber.Record* me = Fiber.CurrentRecord;
                t_starting = false;
                Fiber.s_dispatcherLeft = &DispatcherLeft;
                Fiber.t_dispatcher = me;
                while (true)
                {
                    if (Fiber.t_dispatcher != me)
                    {
                        if (Fiber.t_dispatcher != null || t_starting)
                            return;
                        Fiber.t_dispatcher = me;
                    }
#if ZERO_TEST_HOOKS
                    if (FiberOrder.t_random)
                        BringForward(ref t_readyHead, ref t_readyTail);
#endif
                    Continuation? box = t_readyHead;
                    if (box == null)
                    {
                        if (t_yieldedHead == null)
                            break;
                        // Let the other fibers run, then the yielded ones.
                        Fiber.Yield();
                        if (t_readyHead == null)
                        {
                            t_readyHead = t_yieldedHead;
                            t_readyTail = t_yieldedTail;
                        }
                        else
                        {
                            t_readyTail!.NextReady = t_yieldedHead;
                            t_readyTail = t_yieldedTail;
                        }
                        t_yieldedHead = t_yieldedTail = null;
                        continue;
                    }
                    t_readyHead = box.NextReady;
                    if (t_readyHead == null)
                        t_readyTail = null;
                    box.NextReady = null;
                    long stepStart = Fiber.Watching ? Clock.Monotonic : 0;
                    box.Run();
                    if (stepStart != 0)
                        Fiber.CheckTurn(stepStart, -1);
                }
                Fiber.t_dispatcher = null;
            }
        }

        // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores). In a class of its own for the method's type parameter.
        static class Resume<TStateMachine> where TStateMachine : IAsyncStateMachine
        {
            internal static readonly Action<Resumer<TStateMachine>> Body = static r => r.Run();
        }

        // OwnFiberMethodBuilder's await. The first time, on the caller's
        // stack, the state machine is copied onto a new fiber, which waits and
        // calls it again; later awaits happen on that fiber and only say what
        // to wait for next.
        internal static void SuspendOnFiber<TAwaiter, TStateMachine>(Task task, ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
        {
            Task target = Target(ref awaiter);
            task.WaitState = target.IsCompleted ? Task.YieldMarker : target; // IsCompleted: ForceYielding
            if (!task.HasFiber)
            {
                task.HasFiber = true;
                Fiber.Spawn(new Resumer<TStateMachine>(stateMachine, task), Resume<TStateMachine>.Body);
            }
            task.SuspendedHandles = Catch.SuspendHandles();
        }

        // The task to wait for. An awaiter from this file holds it; any other
        // gets a task of its own, completed by its OnCompleted callback.
        static Task Target<TAwaiter>(ref TAwaiter awaiter) where TAwaiter : INotifyCompletion
        {
            // ValueTask<int> is the reusable completion for temporary
            // requests. The interface cast below boxes on unoptimized
            // builds. Read this exact type without relying on its layout.
            if (typeof(TAwaiter) == typeof(ValueTaskAwaiter<int>))
            {
                // SAFETY: the type equality above proves the cast.
                unsafe { return Unsafe.As<TAwaiter, ValueTaskAwaiter<int>>(ref awaiter).Target; }
            }
            if (awaiter is IFiberAwaiter)
                unsafe { return Unsafe.As<TAwaiter, TaskAwaiter>(ref awaiter).m_task; } // SAFETY: an IFiberAwaiter is a struct whose one field is its task
            if (awaiter is IWaitTarget target) // boxes: ValueTask<T>'s awaiters, which hold a result too
                return target.WaitTarget;
            return Register(awaiter);
        }

        // A custom awaiter can change an async local in OnCompleted. Keep
        // those writes inside registration so both kinds of builder capture
        // the context at the await. Built-in awaiters need no callback.
        static Task Register<TAwaiter>(TAwaiter awaiter) where TAwaiter : INotifyCompletion
        {
            Task signal = new Task();
            Action register = () => awaiter.OnCompleted(() => signal.Complete());
#if ZERO_DOTNET
            StepContext.Run(static a => ((Action)a!)(), register);
#else
            nint caller = AsyncFlow.Capture();
            Exception? error = Catch.Run(register);
            AsyncFlow.Restore(caller);
            if (error != null)
                throw error;
#endif
            return signal;
        }

        internal static void OnCompleted(Task task, Action continuation, bool capture = true)
        {
            // Reject before the observer acquires a share of the current map.
            ArgumentNullException.ThrowIfNull(continuation);
            var observer = new ActionObserver(continuation, capture);
            if (task.IsCompleted)
                observer.Completed(task);
            else
                task.AddObserver(observer);
        }

        struct Resumer<TStateMachine>(TStateMachine stateMachine, Task task) where TStateMachine : IAsyncStateMachine
        {
            TStateMachine _stateMachine = stateMachine;
            readonly Arena.AllocatorSetting _allocator = Arena.CurrentAllocator();

            public void Run()
            {
                // This fiber belongs to this one method until it exits.
                Arena.SetAllocator(_allocator);
                while (task.WaitState is Task pending)
                {
                    task.WaitState = null;
                    if (pending == Task.YieldMarker)
                        Fiber.Yield();
                    else
                        pending.WaitDone(); // GetResult, in MoveNext, says what a cancel or a fault means
                    // A step on the method's own fiber: a throw faults its task.
                    Exception? thrown = Catch.RunStep(ref _stateMachine, task.TakeHandles());
                    if (thrown != null)
                    {
                        task.Fail(thrown);
                        return;
                    }
                }
            }
        }
    }
}
