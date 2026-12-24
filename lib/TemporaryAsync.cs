// One handler per in-flight request. Its completion outlives the arena
// and is reusable only after ValueTask.GetResult (or AsTask).
#nullable enable annotations
using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

/// <summary>A clock that schedules one-shot waits on the calling thread.</summary>
public interface ITimeProvider
{
    /// <summary>
    /// Return a fresh task that completes successfully when the time is up.
    /// The duration is positive. Complete on the caller's scheduler, using
    /// ThreadCompletionSource for a callback from another thread.
    /// </summary>
    Task Schedule(int milliseconds);
}

public static partial class Temporary
{
    /// <summary>
    /// Wait for a finite number of milliseconds. Only awaiting the value
    /// starts a timer. Zero completes synchronously. Cancellation of the
    /// request does not interrupt a wait already in progress.
    /// </summary>
    public static DelayAwaitable Delay(int milliseconds)
    {
        if (milliseconds < 0)
            throw new ArgumentOutOfRangeException(nameof(milliseconds));
        return new DelayAwaitable(milliseconds);
    }

    /// <summary>A duration that starts a fresh timer at each suspension.</summary>
    public readonly struct DelayAwaitable : ICriticalNotifyCompletion
#if !ZERO_DOTNET_BCL
        , IWaitTarget
#endif
    {
        internal readonly int Milliseconds;
        internal DelayAwaitable(int milliseconds) => Milliseconds = milliseconds;

        [NoAlloc]
        public DelayAwaitable GetAwaiter() => this;
        public bool IsCompleted => Milliseconds == 0;
        public void GetResult() { }

        // The native builder requests the target only when suspending.
        // DelayTimer unlinks the timer before waking the continuation.
#if !ZERO_DOTNET_BCL
        Task IWaitTarget.WaitTarget => Task.Delay(Milliseconds);
#endif
        public void OnCompleted(Action continuation)
        {
            ArgumentNullException.ThrowIfNull(continuation);
            Task.Delay(Milliseconds).GetAwaiter().OnCompleted(continuation);
        }

        public void UnsafeOnCompleted(Action continuation)
        {
            ArgumentNullException.ThrowIfNull(continuation);
            Task.Delay(Milliseconds).GetAwaiter().UnsafeOnCompleted(continuation);
        }
    }

    /// <summary>Start a fresh wait on the provider only when awaited.</summary>
    public static ProviderDelayAwaitable Delay(int milliseconds, ITimeProvider timeProvider)
    {
        if (milliseconds < 0)
            throw new ArgumentOutOfRangeException(nameof(milliseconds));
        ArgumentNullException.ThrowIfNull(timeProvider);
        return new ProviderDelayAwaitable(milliseconds, timeProvider);
    }

    // Separate from DelayAwaitable so ordinary timers need no provider,
    // interface dispatch or registration code.
    public readonly struct ProviderDelayAwaitable : ICriticalNotifyCompletion
#if !ZERO_DOTNET_BCL
        , IWaitTarget
#endif
    {
        readonly int _milliseconds;
        readonly ITimeProvider _provider;

        internal ProviderDelayAwaitable(int milliseconds, ITimeProvider provider)
        {
            _milliseconds = milliseconds;
            _provider = provider;
        }

        [NoAlloc]
        public ProviderDelayAwaitable GetAwaiter() => this;
        public bool IsCompleted => _milliseconds == 0;
        public void GetResult() { }

        internal Task Start()
        {
            if (IsCompleted) return Task.CompletedTask;
            // A provider may keep its timer after it fires. Give it only
            // the duration, never the request's continuation. The task
            // detaches its observers before the round can be reclaimed.
#if !ZERO_DOTNET
            using var lasting = System.Runtime.ObjectAllocator.Lasting();
#endif
            return _provider.Schedule(_milliseconds);
        }

#if !ZERO_DOTNET_BCL
        Task IWaitTarget.WaitTarget => Start();
#endif
        public void OnCompleted(Action continuation)
        {
            ArgumentNullException.ThrowIfNull(continuation);
            Start().GetAwaiter().OnCompleted(continuation);
        }

        public void UnsafeOnCompleted(Action continuation)
        {
            ArgumentNullException.ThrowIfNull(continuation);
            Start().GetAwaiter().UnsafeOnCompleted(continuation);
        }
    }

    /// <summary>
    /// Prepare once, outside the request loop. Each call starts the body
    /// in fresh temporary storage. Native SDK builds check the body at
    /// the constructor call. The result is a single-consumer ValueTask.
    /// </summary>
    public sealed class AsyncHandler
    {
        readonly Func<int, CancellationToken, Task<int>> _body;
#if !ZERO_DOTNET
        internal readonly Round _round = new Round();
#endif

        /// <summary>Use a static async method or an F# task expression.</summary>
        /// <safety>Keep references local. Never launch independent work.</safety>
        public
#if !ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
            unsafe
#endif
            AsyncHandler(Func<int, Task<int>> body)
        {
#if ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
            if (!CheckedBuild)
                Environment.FailFast("Temporary.AsyncHandler requires the Zero SDK lifetime check");
#endif
            ArgumentNullException.ThrowIfNull(body);
            _body = (id, _) => body(id);
        }

        /// <summary>
        /// Prepare a parent and a child function. Each group.Run starts a
        /// separate round and joins it even if the parent ignores its task.
        /// </summary>
        /// <safety>As for the single handler. Pass only integers to children.</safety>
        public
#if !ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
            unsafe
#endif
            AsyncHandler(Func<Group, int, Task<int>> parent, Func<int, CancellationToken, Task<int>> child)
        {
#if ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
            if (!CheckedBuild)
                Environment.FailFast("Temporary.AsyncHandler requires the Zero SDK lifetime check");
#endif
            ArgumentNullException.ThrowIfNull(parent);
            ArgumentNullException.ThrowIfNull(child);
            _body = (id, token) => new Group(this, child, token).Execute(parent, id);
        }

        /// <summary>
        /// Await once before reusing this handler. Cancellation before entry
        /// skips the body. A later request cancels a successful result only
        /// after the body finishes. A fault always wins.
        /// </summary>
        public ValueTask<int> RunAsync(int id, CancellationToken cancellationToken = default)
        {
#if ZERO_DOTNET
            return Invoke(id, cancellationToken);
#else
            return new ValueTask<int>(_round.Start(id, _body, cancellationToken));
#endif
        }

#if ZERO_DOTNET
        async ValueTask<int> Invoke(int id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            int result = await _body(id, token);
            token.ThrowIfCancellationRequested();
            return result;
        }
#else
        /// <summary>Bytes in this handler's active arena, zero between requests.</summary>
        public nuint LiveCapacity => _round.LiveCapacity;
        /// <summary>Largest number of bytes allocated by a round.</summary>
        public nuint PeakUsed => _round.PeakUsed;
        /// <summary>Largest arena capacity at completion.</summary>
        public nuint PeakCapacity => _round.PeakCapacity;
        /// <summary>Rounds reclaimed, including faults and cancellations.</summary>
        public long Completed => _round.Reclaimed;
        /// <summary>Active parent and child arenas for this handler.</summary>
        public int Outstanding => _round.Active;
        /// <summary>Number of child arenas reclaimed by this handler.</summary>
        public long ChildrenCompleted => _round.Children;
        /// <summary>Number of new arenas created for async rounds across the process.</summary>
        public static long ArenasCreated => Arena.TemporaryPool.AsyncCreated;
        /// <summary>Bytes retained by the shared pool at an idle checkpoint.</summary>
        public static nuint RetainedCapacity => Arena.TemporaryPool.IdleCapacity;

        // The task's observer queues this continuation. Never reset from
        // Task.Complete itself: MoveNext or the F# runner is still on stack.
        internal sealed class Round : Continuation
        {
            readonly nint _thread = OwnThread.Current;
            readonly Arena.AllocatorSetting _home = Arena.CurrentAllocator();
            readonly Task<int> _signal;
            readonly Round _root;
            internal Round(Round? parent = null)
            {
                _root = parent ?? this;
                _signal = new Task<int> { Reusable = parent == null };
            }
            internal int Active;
            internal long Children;
            internal nuint PeakUsed;
            internal nuint PeakCapacity;
            internal nuint LiveCapacity => _memory.IsCreated ? _memory.Capacity : 0;
            internal long Reclaimed;
            Arena _memory;
            Task<int>? _pending;
            [ScopeSafe("Promoted in Finish before the request storage is reclaimed.", nameof(Start))]
            Exception? _setupError;
            CancellationToken _token;

            struct Invocation
            {
                internal int Id;
                internal Func<int, CancellationToken, Task<int>> Body;
                internal CancellationToken Token;
                internal Task<int>? Task;
            }

            static readonly CatchAction<Invocation> s_invoke =
                static (ref Invocation call) => call.Task = call.Body(call.Id, call.Token);

            internal Task<int> Start(int id, Func<int, CancellationToken, Task<int>> body, CancellationToken token)
            {
                if (OwnThread.Current != _thread || _signal.Owned)
                    throw new InvalidOperationException("Await the previous request on the owning thread before reuse.");
                if (token.IsCancellationRequested)
                {
                    _signal.Reset();
                    _signal.Complete(true);
                    return _signal;
                }

                _memory = Arena.TemporaryPool.TakeAsync();
                _root.Active++;
                _signal.Reset();
                _token = token;
                var call = new Invocation { Body = body, Id = id, Token = token };
                // Open only for the first step. ScopedBox and Runner save
                // the allocator, and the arena itself stays alive until Finish.
                Exception? error;
                unsafe
                {
                    // SAFETY: the SDK verifies all steps. The only escaping
                    // task is private to this round and cleared before return.
                    using var scope = _memory.AllocateObjectsHere();
#if ZERO_CHECKED_TEMPORARY
                    _memory.BeginRequest();
#endif
                    error = Catch.Run(ref call, s_invoke);
                }
                _pending = call.Task;
                _setupError = error;
                Resume();
                return _signal;
            }

            internal override void Resume()
            {
                if (_pending is { IsCompleted: false } parent)
                {
                    parent.AddObserver(this);
                    return;
                }
#if ZERO_CHECKED_TEMPORARY
                // A helper or file job can still be running if the caller
                // could not allocate its awaiter box or F# continuation. Drain
                // without allocating, including work started during the drain.
                if (_memory.PendingRequestTask() is { } pending)
                {
                    pending.AddObserver(this);
                    return;
                }
#endif
                var done = _pending;
                var error = _setupError;
                _pending = null;
                _setupError = null;
                if (error != null)
                    Finish(0, error);
                else if (done == null)
                    Finish(0, new InvalidOperationException("Temporary handler returned null."));
                else
                    Finish(done._result, done.Failure);
            }

            void Finish(int result, Exception? error)
            {
                bool canceled = _token.IsCancellationRequested;
                _token = default;
                if (error != null)
                {
                    var previous = Arena.CurrentAllocator();
                    Arena.SetAllocator(_home);
                    error = Catch.PromoteTemporary(_memory, error);
                    Arena.SetAllocator(previous);
                }
                if (_memory.Used > _root.PeakUsed) _root.PeakUsed = _memory.Used;
                if (_memory.Capacity > _root.PeakCapacity) _root.PeakCapacity = _memory.Capacity;
                Arena.TemporaryPool.ReturnAsync(_memory);
                _root.Active--;
                if (this == _root) Reclaimed++;
                else _root.Children++;
                _memory = default;
                if (error != null)
                    _signal.Fail(error);
                else if (canceled)
                    _signal.Complete(true);
                else
                    _signal.TrySetResult(result);
            }
        }
#endif
    }

    /// <summary>Child operations belonging to one invocation of a handler.</summary>
    public sealed class Group
    {
        readonly AsyncHandler _owner;
        readonly Func<int, CancellationToken, Task<int>> _child;
        readonly CancellationTokenSource _stop;
#if !ZERO_DOTNET
        [ScopeSafe("Only the checked parent body registers children, in the group arena. Execute joins and clears them before the arena is returned.", nameof(Run))]
#endif
        Child? _children;
        bool _sealed;

        internal Group(AsyncHandler owner, Func<int, CancellationToken, Task<int>> child, CancellationToken token)
        {
            _owner = owner;
            _child = child;
            _stop = token.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(token)
                                        : new CancellationTokenSource();
        }

        // Parent storage holds the registration, signal and observer.
        // Only the body of the child runs in child storage.
        sealed class Child
        {
            internal Child? Next;
            internal Task<int>? Task;
        }

        /// <summary>Start a child. Its task stays inside this group.</summary>
        public Task<int> Run(int id)
        {
            if (!TemporaryOutcome.CanStart(_sealed, _stop.IsCancellationRequested))
            {
                _stop.Token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("Temporary group is closed.");
            }
            var child = new Child { Next = _children };
            _children = child;
            // If starting throws, Execute sees a registration without a task.
            // The native start publishes a signal before returning to user code.
            child.Task = Start(id);
            return child.Task;
        }

        async Task<int> Start(int id)
        {
            Task<int>? operation = null;
            Exception? error = await Catch.RunAsync(() =>
            {
#if ZERO_DOTNET
                return operation = _child(id, _stop.Token);
#else
                return operation = new AsyncHandler.Round(_owner._round).Start(id, _child, _stop.Token);
#endif
            });
            if (error != null)
            {
                _stop.Cancel();
                throw error;
            }
            return operation!.Result;
        }

        internal async Task<int> Execute(Func<Group, int, Task<int>> body, int id)
        {
            Task<int>? parent = null;
            Exception? error = await Catch.RunAsync(() => parent = body(this, id));
            _sealed = true;
            if (error != null) _stop.Cancel();

            // Never await a possibly faulted task directly here. In Zero a
            // throw would jump past the rest of the join, even in finally.
            while (_children != null)
            {
                Child child = _children;
                _children = child.Next;
                if (child.Task == null) continue;
                Exception? failure = await Catch.RunAsync(() => child.Task);
                if (failure != null && TemporaryOutcome.Replace(error != null,
                    error is OperationCanceledException, failure is OperationCanceledException))
                    error = failure;
            }
            _stop.Dispose();
            if (error != null) throw error;
            return parent!.Result;
        }
    }
}

#if ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
public partial struct Arena
{
    [System.Diagnostics.CodeAnalysis.FeatureSwitchDefinition("Zero.Test.FailTemporaryJoin")]
    static bool TestJoinFailure => false;

    [System.Diagnostics.CodeAnalysis.FeatureSwitchDefinition("Zero.Test.FailFileJoin")]
    static bool TestFileJoinFailure => false;

    // Allocate the registration BEFORE invoking user code. Publishing a
    // returned task and waiting for it during cleanup must never allocate.
    // The allocator restored on each resumption identifies its own request,
    // even when other requests or children interleave on the same thread.
    internal sealed class RequestWork
    {
        internal RequestWork? Next;
        internal Task? Task;

        internal void Publish(Task? task, bool fileJob = false)
        {
            Task = task;
            if ((fileJob ? TestFileJoinFailure : TestJoinFailure) &&
                Next != null && task is { IsCompleted: false })
            {
                // SAFETY: ReserveRequestWork only runs under this request's allocator.
                unsafe { ((State*)CurrentAllocator().Context)->FailNextJoinAllocation = true; }
            }
        }
    }

    internal void BeginRequest()
    {
        // SAFETY: the round has exclusive use of the rented arena.
        unsafe { _state->AsyncRequest = true; }
    }

    internal static RequestWork? ReserveRequestWork()
    {
        var current = CurrentAllocator();
        // SAFETY: only AllocateObject has an arena state as its context.
        unsafe
        {
            if (current.Allocate != (delegate*<void*, nuint, void*>)&AllocateObject) return null;
            var state = (State*)current.Context;
            if (!state->AsyncRequest) return null;
            var work = new RequestWork { Next = Unsafe.As<nint, RequestWork?>(ref state->AsyncWork) };
            state->AsyncWork = Unsafe.As<RequestWork, nint>(ref work);
            return work;
        }
    }

    internal Task? PendingRequestTask()
    {
        // SAFETY: every link points into this live arena. No link survives
        // the end of the request. Reread the head on every resumption.
        unsafe
        {
            while (Unsafe.As<nint, RequestWork?>(ref _state->AsyncWork) is { } work)
            {
                if (work.Task is { IsCompleted: false } pending) return pending;
                work.Task?.Observe();
                _state->AsyncWork = Unsafe.As<RequestWork?, nint>(ref work.Next);
            }
            _state->AsyncRequest = false;
            _state->FailNextJoinAllocation = false;
            return null;
        }
    }
}
#endif
