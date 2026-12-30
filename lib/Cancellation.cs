// Cancellation, as in .NET: a CancellationTokenSource hands out tokens; code
// that can stop early checks token.IsCancellationRequested or registers a
// callback, and Cancel() (or CancelAfter's timer) asks it to stop.
//
//   using var cts = new CancellationTokenSource(500);  // cancels after 500 ms
//   Task delay = Task.Delay(10_000, cts.Token);
//   await delay.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
//   if (delay.IsCanceled) ...                           // after 500 ms
//
// Zero mode has no exceptions: `throw` ends the program. So where .NET
// throws OperationCanceledException, the program ends here: awaiting a
// canceled task plainly, its Result or Wait(), and
// ThrowIfCancellationRequested. The way that doesn't end it is .NET 8's
// ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing), then a look at
// IsCanceled, or checking IsCancellationRequested in a loop. Code ported
// from .NET that catches OperationCanceledException has to be changed so.
//
// Callbacks run in Cancel, on the fiber (or stack) that calls it, the last
// registered first, as in .NET. Everything is one thread's: like the fibers,
// a source and its tokens aren't meant to be shared between threads.

using System.Threading;
using System.Threading.Tasks;

namespace System
{
    /// <summary>What .NET throws when an operation is canceled. Here, `throw` ends the program with its message.</summary>
    public class OperationCanceledException : SystemException
    {
        public OperationCanceledException() : this("The operation was canceled.") { }
        public OperationCanceledException(string message) : base(message) { }
        public OperationCanceledException(CancellationToken token) : this() { CancellationToken = token; }
        public OperationCanceledException(string message, CancellationToken token) : base(message) { CancellationToken = token; }

        public CancellationToken CancellationToken { get; }
    }
}

namespace System.Threading.Tasks
{
    /// <summary>What .NET throws when a canceled task is awaited. Here, it ends the program.</summary>
    public class TaskCanceledException : OperationCanceledException
    {
        public TaskCanceledException() : this(default(CancellationToken)) { }
        internal TaskCanceledException(CancellationToken token) : base("A task was canceled.", token) { }
        public TaskCanceledException(string message) : base(message) { }
    }
}

namespace System.Threading
{
    /// <summary>Cancels the tokens it hands out: Cancel, or CancelAfter a delay.</summary>
    public class CancellationTokenSource : IDisposable
    {
        // Parallel workers may poll this flag. Callback registration and
        // cancellation still belong to the source's own thread.
        bool _canceled;
        // Callbacks, the latest first.
        internal Registration? _callbacks;
        // CancelAfter's timer, on Task.Delay's list; or, for a source made
        // with a TimeProvider other than the system's, the provider's timer.
        DelayTimer? _timer;
        TimeProvider? _provider;
        ITimer? _providerTimer;
        // A linked source's registrations on its parents, removed by Dispose.
        CancellationTokenRegistration[]? _links;
        // CancelAfter's timer fired, and its cancel waits for its fiber's
        // turn: that fiber's block, while _pendingUses matches the block's.
        unsafe PendingCancel* _pending;
        uint _pendingUses;

        internal static readonly CancellationTokenSource s_canceled = Canceled();

        static CancellationTokenSource Canceled()
        {
            var source = new CancellationTokenSource();
            Volatile.Write(ref source._canceled, true);
            return source;
        }

        public CancellationTokenSource() { }

        /// <summary>A source that cancels itself after <paramref name="millisecondsDelay"/>.</summary>
        public CancellationTokenSource(int millisecondsDelay) => CancelAfter(millisecondsDelay);

        /// <summary>A source that cancels itself after <paramref name="delay"/>.</summary>
        public CancellationTokenSource(TimeSpan delay) => CancelAfter(delay);

        /// <summary>
        /// A source that cancels itself after <paramref name="delay"/> by
        /// <paramref name="timeProvider"/>'s clock; its later CancelAfter calls
        /// use that clock too.
        /// </summary>
        public CancellationTokenSource(TimeSpan delay, TimeProvider timeProvider)
        {
            if (timeProvider == null)
                throw new ArgumentNullException(nameof(timeProvider));
            if (timeProvider != TimeProvider.System)
                _provider = timeProvider;
            CancelAfter(delay);
        }

        public bool IsCancellationRequested => Volatile.Read(ref _canceled);

        public CancellationToken Token => new CancellationToken(this);

        /// <summary>Cancels: runs the callbacks, the last registered first. Does nothing the second time.</summary>
        public void Cancel()
        {
            if (IsCancellationRequested)
                return;
            Volatile.Write(ref _canceled, true);
            StopTimer();
            while (_callbacks != null)
            {
                Registration r = _callbacks;
                Unlink(r);
                r.Invoke();
            }
        }

        /// <summary>Cancel. The argument changes nothing: a callback that throws ends the program.</summary>
        public void Cancel(bool throwOnFirstException) => Cancel();

        /// <summary>Cancel, returning a completed task.</summary>
        public Task CancelAsync()
        {
            Cancel();
            return Task.CompletedTask;
        }

        // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores).
        static readonly TimerCallback s_cancelOnTimer = static s => ((CancellationTokenSource)s!).Cancel();

        /// <summary>
        /// Cancels after <paramref name="millisecondsDelay"/>, counting from now
        /// in place of any earlier CancelAfter: 0 cancels now, -1 (Timeout.Infinite)
        /// only stops the earlier timer. The timer runs on Task.Delay's fiber,
        /// so Fiber.Run waits for it: Dispose the source to stop it. The
        /// callbacks then run on a fiber of their own.
        /// </summary>
        public void CancelAfter(int millisecondsDelay)
        {
            if (millisecondsDelay < -1)
                throw new ArgumentOutOfRangeException(nameof(millisecondsDelay));
            if (IsCancellationRequested)
                return;
            StopTimer();
            if (millisecondsDelay == -1)
                return;
            if (millisecondsDelay == 0)
            {
                Cancel();
                return;
            }
            if (_provider != null)
            {
                _providerTimer ??= _provider.CreateTimer(s_cancelOnTimer, this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _providerTimer.Change(TimeSpan.FromMilliseconds(millisecondsDelay), Timeout.InfiniteTimeSpan);
                return;
            }
            _timer ??= new CancelTimer(this);
            _timer.Schedule(millisecondsDelay);
        }

        /// <summary>CancelAfter, with the delay rounded up to milliseconds.</summary>
        public void CancelAfter(TimeSpan delay) => CancelAfter(DelayTimer.Milliseconds(delay));

        /// <summary>Stops CancelAfter's timer, if the source hasn't been canceled: false if it has.</summary>
        public bool TryReset()
        {
            if (IsCancellationRequested)
                return false;
            StopTimer();
            return true;
        }

        /// <summary>Stops CancelAfter's timer, and a linked source's links to its parents.</summary>
        public void Dispose()
        {
            StopTimer();
            _providerTimer?.Dispose();
            _providerTimer = null;
            if (_links != null)
            {
                foreach (CancellationTokenRegistration link in _links)
                    link.Dispose();
                _links = null;
            }
        }

        void StopTimer()
        {
            if (_timer != null)
                DelayTimer.Remove(_timer); // kept, to schedule again
            unsafe
            {
                // SAFETY: blocks are never freed, only reused; the use count
                // says whether it's still the one this source's timer made.
                if (_pending != null && _pending->Uses == _pendingUses)
                    _pending->Source = null; // its fiber then cancels nothing
                _pending = null;
            }
            _providerTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        // CancelAfter's timer, one per source, scheduled again by each call.
        // Cancel runs the callbacks on a fiber of its own, with the default
        // stack, as a timer's handlers do: not on Task.Delay's fiber, whose
        // stack is the smallest, and which a callback that blocks would stop
        // with every other delay on the thread waiting.
        //
        // Until that fiber runs, StopTimer (TryReset, CancelAfter, Dispose)
        // can still stop it, and the source may be freed (an object scope
        // that ends): so the fiber doesn't keep the source, but a block of
        // native memory, never freed, only reused, that StopTimer cuts loose.
        sealed class CancelTimer(CancellationTokenSource source) : DelayTimer
        {
            internal override void Due()
            {
                unsafe
                {
                    // SAFETY: a block from the pool, the fiber's until it gives it back.
                    PendingCancel* pending = PendingCancel.Take();
                    pending->Source = source;
                    source._pending = pending;
                    source._pendingUses = pending->Uses;
                    Fiber.Spawn((nint)pending, s_cancelOnFiber);
                }
            }
        }

        // As above: made by the static constructor (scripts/static-stores).
        static readonly Action<nint> s_cancelOnFiber = static p =>
        {
            unsafe
            {
                // SAFETY: Due's block, this fiber's.
                PendingCancel* pending = (PendingCancel*)p;
                CancellationTokenSource? source = pending->Source;
                PendingCancel.Give(pending);
                source?.Cancel();
            }
        };

        internal struct PendingCancel
        {
            public PendingCancel* NextFree;     // in the pool, while spare
            public uint Uses;                   // goes up each time it's given back
#if ZERO_DOTNET
            // Real .NET: native memory, which the GC doesn't see: a GC handle.
            nint _source;
            public CancellationTokenSource? Source { get => (CancellationTokenSource?)Fiber.Held(_source); set => Fiber.Hold(ref _source, value!); }
#else
            public CancellationTokenSource? Source; // null once StopTimer cut it loose
#endif

            internal static PendingCancel* Take() => PendingPool.Take();
            internal static void Give(PendingCancel* pending) => PendingPool.Give(pending);
        }

        // Spare blocks, from every thread. In a class of its own, without a
        // static constructor, so these are plain statics.
        static class PendingPool
        {
            static PendingCancel* s_free;
            static int s_lock;

            internal static PendingCancel* Take()
            {
                unsafe
                {
                    // SAFETY: spare blocks are this list's alone, under the lock.
                    while (Interlocked.CompareExchange(ref s_lock, 1, 0) != 0) { }
                    PendingCancel* pending = s_free;
                    if (pending != null)
                        s_free = pending->NextFree;
                    Volatile.Write(ref s_lock, 0);
                    if (pending == null)
                    {
                        pending = (PendingCancel*)System.Runtime.InteropServices.NativeMemory.AllocZeroed((nuint)sizeof(PendingCancel));
                        Arena.KeptForGood(pending);
                        return pending;
                    }
                    pending->NextFree = null;
                    return pending;
                }
            }

            internal static void Give(PendingCancel* pending)
            {
                unsafe
                {
                    // SAFETY: the fiber's block, which it no longer uses.
                    pending->Source = null;
                    pending->Uses++;
                    while (Interlocked.CompareExchange(ref s_lock, 1, 0) != 0) { }
                    pending->NextFree = s_free;
                    s_free = pending;
                    Volatile.Write(ref s_lock, 0);
                }
            }
        }

        // As above: made by the static constructor (scripts/static-stores).
        static readonly Action<object?> s_cancelLinked = static s => ((CancellationTokenSource)s!).Cancel();

        /// <summary>A source canceled when any of <paramref name="tokens"/> is (or Cancel is called).</summary>
        public static CancellationTokenSource CreateLinkedTokenSource(params CancellationToken[] tokens)
        {
            var linked = new CancellationTokenSource();
            var links = new CancellationTokenRegistration[tokens.Length];
            for (int i = 0; i < tokens.Length; i++)
                links[i] = tokens[i].Register(s_cancelLinked, linked);
            linked._links = links;
            return linked;
        }

        /// <summary>A source canceled when <paramref name="token1"/> or <paramref name="token2"/> is.</summary>
        public static CancellationTokenSource CreateLinkedTokenSource(CancellationToken token1, CancellationToken token2)
            => CreateLinkedTokenSource([token1, token2]);

        /// <summary>A source canceled when <paramref name="token"/> is.</summary>
        public static CancellationTokenSource CreateLinkedTokenSource(CancellationToken token)
            => CreateLinkedTokenSource([token]);

        internal Registration? Register(Action? action, Action<object?>? withState, object? state)
        {
            if (IsCancellationRequested)
            {
                if (action != null)
                    action();
                else
                    withState!(state);
                return null;
            }
            var r = new Registration(this, action, withState, state);
            Link(r);
            return r;
        }

        // Puts a kept registration (not on a list) on this source's: false,
        // having run it, if the source is canceled already.
        internal bool Attach(Registration r)
        {
            if (IsCancellationRequested)
            {
                r.Invoke();
                return false;
            }
            r.Source = this;
            Link(r);
            return true;
        }

        void Link(Registration r)
        {
            r.Removed = false;
            r.Previous = null;
            r.Next = _callbacks;
            if (_callbacks != null)
                _callbacks.Previous = r;
            _callbacks = r;
        }

        internal void Unlink(Registration r)
        {
            if (r.Previous != null)
                r.Previous.Next = r.Next;
            else
                _callbacks = r.Next;
            if (r.Next != null)
                r.Next.Previous = r.Previous;
            r.Next = r.Previous = null;
            r.Removed = true;
        }
    }

    // A callback on a source's list. Timers and channels keep one each and
    // attach it again for every wait (CancellationToken.Attach), so waiting
    // with a token allocates nothing.
    internal sealed class Registration(CancellationTokenSource? source, Action? action, Action<object?>? withState, object? state)
    {
        internal CancellationTokenSource? Source = source;
        internal Registration? Next, Previous;
        internal bool Removed = true;

        internal void Invoke()
        {
            if (action != null)
                action();
            else
                withState!(state);
        }
    }

    /// <summary>Asks code to stop early: look at IsCancellationRequested, or Register a callback.</summary>
    public readonly struct CancellationToken : IEquatable<CancellationToken>, IKeepsNoArgument
    {
        readonly CancellationTokenSource? _source;

        internal CancellationToken(CancellationTokenSource source) { _source = source; }

        /// <summary>A token that is canceled already (true), or never will be (false).</summary>
        public CancellationToken(bool canceled) { _source = canceled ? CancellationTokenSource.s_canceled : null; }

        /// <summary>A token that is never canceled.</summary>
        public static CancellationToken None => default;

        public bool IsCancellationRequested => _source != null && _source.IsCancellationRequested;

        public bool CanBeCanceled => _source != null;

        /// <summary>
        /// Runs <paramref name="callback"/> when the token is canceled, at once if
        /// it is already. Dispose the result to remove it.
        /// </summary>
        public CancellationTokenRegistration Register(Action callback)
            => new CancellationTokenRegistration(_source?.Register(callback, null, null));

        /// <summary>Register, with a state for the callback (no closure needed).</summary>
        public CancellationTokenRegistration Register(Action<object?> callback, object? state)
            => new CancellationTokenRegistration(_source?.Register(null, callback, state));

        // Attaches a kept registration (see Registration): what Dispose removes.
        internal CancellationTokenRegistration Attach(Registration registration)
            => _source != null && _source.Attach(registration) ? new CancellationTokenRegistration(registration) : default;

        /// <summary>Ends the program, with OperationCanceledException's message, if the token is canceled.</summary>
        public void ThrowIfCancellationRequested()
        {
            if (IsCancellationRequested)
                throw new OperationCanceledException(this);
        }

        public bool Equals(CancellationToken other) => _source == other._source;
        public override bool Equals(object? obj) => obj is CancellationToken other && Equals(other);
        public override int GetHashCode() => _source == null ? 0 : _source.GetHashCode();
        public static bool operator ==(CancellationToken left, CancellationToken right) => left.Equals(right);
        public static bool operator !=(CancellationToken left, CancellationToken right) => !left.Equals(right);
    }

    /// <summary>A callback registered on a token: Dispose removes it.</summary>
    public readonly struct CancellationTokenRegistration : IDisposable
    {
        readonly Registration? _registration;

        internal CancellationTokenRegistration(Registration? registration) { _registration = registration; }

        /// <summary>The token the callback was registered on.</summary>
        public CancellationToken Token => _registration?.Source == null ? default : new CancellationToken(_registration.Source);

        /// <summary>Removes the callback, if it hasn't run.</summary>
        public void Dispose() => Unregister();

        /// <summary>Removes the callback: false if it had already run or been removed.</summary>
        public bool Unregister()
        {
            if (_registration == null || _registration.Removed)
                return false;
            _registration.Source!.Unlink(_registration);
            return true;
        }
    }
}
