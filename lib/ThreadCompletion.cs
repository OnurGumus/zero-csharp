// ThreadCompletionSource: a TaskCompletionSource whose task can be completed
// from any thread, such as a C library's callback thread or a thread you
// started, and awaited on the thread that made it.
//
//   var done = new ThreadCompletionSource<int>();       // on the fibers' thread
//   start_download(url, &OnFinished, ...);               // C calls back elsewhere
//   int status = await done.Task;
//
//   [UnmanagedCallersOnly]
//   static void OnFinished(int status) => s_done.SetResult(status); // any thread
//
// A plain TaskCompletionSource belongs to its thread, as tasks, channels
// and fibers do: nothing there is locked, so completing it from another
// thread corrupts the waiters' lists. This one is safe from any thread: the
// result goes on a lock-free list. A pipe wakes the making thread if
// it isn't already looking for a handoff. Fiber.Run
// then completes the task there, so its continuations and woken fibers run
// on their own thread. Until then the task isn't completed, even seen from
// the thread that set it.
//
// A source that isn't completed yet keeps its thread's Fiber.Run waiting
// (that's what lets it wait for the other thread), so complete or cancel
// every one you make, or the program won't end. Only the first SetResult,
// SetCanceled or Try* call wins, whichever thread makes it.
//
// Where there are no pipes or threads (DOS, UEFI, microcontrollers), the
// task completes at once, as a TaskCompletionSource's does. If a thread
// that has others can't make its pipe, completing one of its sources from
// another thread stops the program with a message. Not on WebAssembly,
// which has no fibers.

#nullable enable annotations
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace System.Threading.Tasks
{
    /// <summary>A TaskCompletionSource that any thread can complete; its task is awaited on the thread that made it.</summary>
    public sealed class ThreadCompletionSource : ThreadCompletion
    {
        readonly Task _task = new Task();

        /// <summary>The task, for the thread that made this source.</summary>
        public Task Task => _task;

        /// <summary>Completes the task (from any thread). Stops the program if it already was.</summary>
        public void SetResult()
        {
            if (!TrySetResult())
                Environment.FailFast("ThreadCompletionSource.SetResult: the task has already been completed");
        }

        /// <summary>Completes the task (from any thread); false if it already was.</summary>
        public bool TrySetResult() => Claim(canceled: false) && Post();

        /// <summary>Cancels the task (from any thread). Stops the program if it was already completed.</summary>
        public void SetCanceled()
        {
            if (!TrySetCanceled())
                Environment.FailFast("ThreadCompletionSource.SetCanceled: the task has already been completed");
        }

        /// <summary>Cancels the task (from any thread); false if it was already completed.</summary>
        public bool TrySetCanceled() => Claim(canceled: true) && Post();

        internal override void Deliver(bool canceled) => _task.Complete(canceled);
    }

    /// <summary>A TaskCompletionSource&lt;TResult&gt; that any thread can complete; its task is awaited on the thread that made it.</summary>
    public sealed class ThreadCompletionSource<TResult> : ThreadCompletion
    {
        readonly Task<TResult> _task = new Task<TResult>();
        TResult _result = default!;

        /// <summary>The task, for the thread that made this source.</summary>
        public Task<TResult> Task => _task;

        /// <summary>Completes the task with <paramref name="result"/> (from any thread). Stops the program if it already was.</summary>
        public void SetResult(TResult result)
        {
            if (!TrySetResult(result))
                Environment.FailFast("ThreadCompletionSource.SetResult: the task has already been completed");
        }

        /// <summary>Completes the task with <paramref name="result"/> (from any thread); false if it already was.</summary>
        public bool TrySetResult(TResult result)
        {
            if (!Claim(canceled: false))
                return false;
            _result = result; // before Post: the push publishes it
            return Post();
        }

        /// <summary>Cancels the task (from any thread). Stops the program if it was already completed.</summary>
        public void SetCanceled()
        {
            if (!TrySetCanceled())
                Environment.FailFast("ThreadCompletionSource.SetCanceled: the task has already been completed");
        }

        /// <summary>Cancels the task (from any thread); false if it was already completed.</summary>
        public bool TrySetCanceled() => Claim(canceled: true) && Post();

        internal override void Deliver(bool canceled)
        {
            if (canceled)
            {
                _task.Complete(true);
                return;
            }
            TResult result = _result;
            _result = default!;
            _task.TrySetResult(result);
        }
    }

    /// <summary>What the two ThreadCompletionSources share: claiming, and the trip back to the making thread.</summary>
    public abstract class ThreadCompletion
    {
        // 0: not completed; 1: claimed by a Set call, result to follow;
        // 2: canceled claim. Only the first compare-and-swap from 0 wins.
        int _state;
        // On the making thread's inbox list once claimed; null where there's
        // no inbox (no pipes or threads), and the task completes at once.
        readonly unsafe ThreadInbox.Node* _node;
        // With no inbox: the making thread, the only one that may complete it.
        readonly nint _thread;

        private protected ThreadCompletion()
        {
            unsafe
            {
                _node = ThreadInbox.Expect(this); // SAFETY: freed when delivered
                if (_node == null)
                    _thread = OwnThread.Current;
            }
        }

        // Done on the making thread: completes the task.
        internal abstract void Deliver(bool canceled);

        private protected bool Claim(bool canceled) =>
            Interlocked.CompareExchange(ref _state, canceled ? 2 : 1, 0) == 0;

        // Sends the claim to the making thread (or, with no inbox, delivers it).
        private protected bool Post()
        {
            unsafe
            {
                // SAFETY: the node is ours until pushed, the inbox's after.
                if (_node == null)
                {
                    // No inbox: fine where there's only one thread, but from
                    // another thread the task would be completed there, and
                    // its own thread never woken.
                    if (_thread != OwnThread.Current)
                        Environment.FailFast("ThreadCompletionSource: completed from another thread, but its own thread couldn't make the pipe that wakes it");
                    Deliver(Volatile.Read(ref _state) == 2);
                }
                else
                    ThreadInbox.Push(_node);
            }
            return true;
        }

        internal bool Canceled => Volatile.Read(ref _state) == 2;
    }
}

// One per thread that makes ThreadCompletionSources: a lock-free list that
// any thread pushes claimed sources on, and a pipe whose byte wakes the
// thread's Fiber.Run (Fiber.IoWaiter), which takes the list and completes
// the tasks. Registered with Fiber.Run while sources are outstanding, so Run
// waits for them.
sealed partial class ThreadInbox : Fiber.IoWaiter
{
    [DllImport("libc")] static unsafe extern int* __errno_location();
    [DllImport("libc")] static unsafe extern int pipe(int* fds);
    [DllImport("libc")] static unsafe extern nint read(int fd, void* buffer, nuint count);
    [DllImport("libc")] static unsafe extern nint write(int fd, void* buffer, nuint count);
    [DllImport("libc")] static unsafe extern int poll(void* fds, nuint count, int timeout);
    [DllImport("libc")] static unsafe extern void* calloc(nuint count, nuint size);
    [DllImport("libc")] static unsafe extern void free(void* memory);

    const short POLLIN = 1;

    // A source's ticket home, made on its thread, pushed by whichever thread
    // completes it. The source holds the node; the node holds the source.
    internal struct Node
    {
        public Node* Next;
        public Shared* Inbox;
#if ZERO_DOTNET
        nint _source; // real .NET: a GC handle, since the GC neither sees a reference in calloc'd memory nor updates it when the object moves
        public System.Threading.Tasks.ThreadCompletion Source { get => (System.Threading.Tasks.ThreadCompletion)Fiber.Held(_source)!; set => Fiber.Hold(ref _source, value); }
#else
        // A one-shot ThreadCompletion owns a calloc'd node. A reusable
        // Signal embeds its node in the (non-moving) signal itself.
        public object Source;
#endif
    }

    // From calloc, kept for the program's life: other threads touch this only.
    internal struct Shared
    {
        public long Head;       // newest Node* first, or one of InboxState's empty states
        public int ReadFd, WriteFd;
    }

    [ThreadStatic] static ThreadInbox? t_inbox;
    [ThreadStatic] static bool t_none;  // no pipes here

    readonly Shared* _shared;
#if ZERO_DOTNET
    // Real .NET: the scheduler keeps this record's address, so it can't be in
    // an object the GC moves.
    readonly nint _recordMemory = Fiber.NewRecord();
    ref Fiber.Record _record { get { unsafe { return ref *(Fiber.Record*)_recordMemory; } } } // SAFETY: allocated with this object, freed by its finalizer
    ~ThreadInbox() => Fiber.FreeRecord(_recordMemory); // off the scheduler's list by now, or this object would still be referenced
#else
    Fiber.Record _record;
#endif
    int _expected;                      // sources made and not yet delivered
    bool _waiting;
    bool _delivered;
    long _lastWait;
    long _lastPoll;

    ThreadInbox(Shared* shared) => _shared = shared;

    // A node for a new source, counted as outstanding; null where there are
    // no pipes (the source then completes at once).
    internal static Node* Expect(System.Threading.Tasks.ThreadCompletion source)
    {
        ThreadInbox? inbox = t_inbox ?? Start();
        if (inbox == null)
            return null;
        unsafe
        {
            // SAFETY: freed in Ready, once delivered.
            Node* node = (Node*)calloc(1, (nuint)sizeof(Node));
            if (node == null)
                Environment.FailFast("ThreadCompletionSource: out of memory");
            node->Source = source;
            inbox.Arm(node);
            return node;
        }
    }

    void Arm(Node* node)
    {
        unsafe { node->Inbox = _shared; } // SAFETY: the inbox lives for the thread's lifetime.
        _expected++;
        if (!_waiting) Wait();
    }

#if !ZERO_DOTNET
    // For a single outstanding operation at a time. The caller provides
    // mutual exclusion and must call Send exactly once after each Listen.
    // Finish on the listening thread even when the other end is a worker.
    internal abstract class Signal
    {
        Node _node;
        nint _thread;

        internal void Listen()
        {
            _thread = System.Threading.Tasks.OwnThread.Current;
            ThreadInbox? inbox = t_inbox ?? Start();
            _node.Source = this;
            unsafe
            {
                // SAFETY: zero objects never move. The operation keeps
                // this signal alive until its delivery.
                if (inbox == null) _node.Inbox = null;
                else inbox.Arm((Node*)Unsafe.AsPointer(ref _node));
            }
        }

        internal void Send()
        {
            unsafe
            {
                // SAFETY: only the winner of the operation may post. It
                // stops accessing the node as soon as it is on the list.
                if (_thread != System.Threading.Tasks.OwnThread.Current)
                {
                    if (_node.Inbox == null)
                        Environment.FailFast("Thread inbox unavailable for cross-thread completion");
                    Push((Node*)Unsafe.AsPointer(ref _node));
                    return;
                }
                // Local delivery needs neither a byte nor a poll. A Ready
                // already dequeued by PollIO must still drain its byte.
                if (_node.Inbox != null)
                {
                    ThreadInbox inbox = t_inbox!;
                    if (--inbox._expected == 0 && inbox._waiting &&
                        Fiber.StopWaitingForIO((Fiber.Record*)Unsafe.AsPointer(ref inbox._record)))
                        inbox._waiting = false;
                }
            }
            Deliver();
        }

        internal abstract void Deliver();
    }
#endif

    static ThreadInbox? Start()
    {
        if (t_none)
            return null;
        unsafe
        {
            // SAFETY: Shared is from calloc and never freed; the fds are its.
            Shared* shared = (Shared*)calloc(1, (nuint)sizeof(Shared));
            int* fds = stackalloc int[2];
            if (shared == null || pipe(fds) != 0)
            {
                t_none = true;
                return null;
            }
            shared->ReadFd = fds[0];
            shared->WriteFd = fds[1];
            if (Fiber.Poll == null)
                Fiber.Poll = &Poll;
            Fiber.TryInbox = &TryHandoff;
            // Kept for the thread's life: made outside any object scope the
            // program has open now (scripts/static-stores).
            using (System.Runtime.ObjectAllocator.Lasting())
                return t_inbox = new ThreadInbox(shared);
        }
    }

    static int Poll(void* fds, nuint count, int timeout)
    {
        unsafe { return poll(fds, count, timeout); } // SAFETY: Fiber.Run's array of count entries
    }

    // From any thread: puts the node on its inbox and wakes the inbox's thread.
    internal static void Push(Node* node)
    {
        unsafe
        {
            // SAFETY: the node is the pushing thread's until the exchange; the
            // inbox lives as long as the program.
            Shared* inbox = node->Inbox;
            long old;
            do
            {
                old = Volatile.Read(ref inbox->Head);
                node->Next = (Node*)InboxState.List(old);
            }
            while (Interlocked.CompareExchange(ref inbox->Head, (long)node, old) != old);
            // Only the first post to a parked owner owes a byte. Later
            // posts join the same batch until the owner takes the list.
            if (InboxState.NeedsWake(old))
            {
                byte wake = 1;
                // This is the only wake for the batch. An interrupted
                // write must retry or all later posts could wait forever.
                while (write(inbox->WriteFd, &wake, 1) != 1)
                    if (*__errno_location() != 4) // EINTR
                        Environment.FailFast("Thread inbox wake failed");
            }
        }
    }

    void Wait()
    {
        unsafe
        {
            // SAFETY: zero mode's objects don't move; the record leaves the
            // list (Ready) before it's put on again.
            _waiting = true;
            _record.Body = this;
            Fiber.WaitForIOAsync((Fiber.Record*)Unsafe.AsPointer(ref _record), _shared->ReadFd, POLLIN);
        }
    }

    // Called only just before a blocking poll. Briefly look for the next
    // post in a burst. Periodically poll any other descriptors even if
    // the inbox stays busy. All times are monotonic nanoseconds.
    static bool TryHandoff(bool otherWaiters)
    {
        ThreadInbox inbox = t_inbox!;
        if (!inbox._waiting) return false;
        long now = Clock.Monotonic;
        // Spend at most one spin per delivered batch. Frequent socket
        // wakeups alone must not keep an otherwise idle inbox spinning.
        bool spin = InboxState.CanSpin(now, inbox._lastWait, inbox._lastPoll,
            inbox._delivered, otherWaiters);
        inbox._delivered = false;
        inbox._lastWait = now;
        if (spin && inbox.TryTake(now)) return true;
        inbox._lastPoll = now;
        return false;
    }

    bool TryTake(long now)
    {
        unsafe
        {
            // SAFETY: the shared head lives for the thread's lifetime.
            // Never bypass a byte already promised by a posting thread.
            ref long head = ref _shared->Head;
            if (Interlocked.CompareExchange(ref head, InboxState.Spinning, InboxState.Parked)
                != InboxState.Parked) return false;

            // Bound the work even if the platform clock has low resolution.
            for (int i = 0; i < 16_384 && Volatile.Read(ref head) == InboxState.Spinning; i++)
                if ((i & 63) == 63 && Clock.Monotonic - now >= InboxState.SpinBudget) break;

            // A post racing the timeout either belongs to this exchange
            // or sees Parked and signals the pipe. Never inspect the node
            // until the exchange gives us ownership of the whole batch.
            long taken = InboxState.List(Interlocked.Exchange(ref head, InboxState.Parked));
            if (taken == 0) return false;
            // SAFETY: this is the owner's registered inbox record.
            Fiber.StopWaitingForIO((Fiber.Record*)Unsafe.AsPointer(ref _record));
            Deliver(taken);
            return true;
        }
    }

    internal override void Ready(short revents)
    {
        Fiber.CheckCompletionPipe(revents);
        unsafe
        {
            // SAFETY: only this thread reads the pipe. Consume the byte
            // before detaching the batch, so the next batch wakes afresh.
            byte wake;
            if (Volatile.Read(ref _shared->Head) == InboxState.Parked ||
                read(_shared->ReadFd, &wake, 1) != 1)
            {
                if (_expected > 0) Wait();
                else _waiting = false;
                return;
            }
            Deliver(Interlocked.Exchange(ref _shared->Head, InboxState.Parked));
        }
    }

    void Deliver(long taken)
    {
        _waiting = false;
        _delivered = true;
        unsafe
        {
            // SAFETY: the detached list belongs to this thread alone.
            // Latest first: reverse, so tasks complete in the order they were set.
            Node* list = null;
            for (Node* at = (Node*)taken; at != null;)
            {
                Node* next = at->Next;
                at->Next = list;
                list = at;
                at = next;
            }
            while (list != null)
            {
                Node* node = list;
                list = node->Next;
                _expected--;
#if !ZERO_DOTNET
                if (node->Source is Signal signal)
                {
                    signal.Deliver();
                    continue;
                }
#endif
                var source = (System.Threading.Tasks.ThreadCompletion)node->Source;
                node->Source = null!;
                free(node);
                source.Deliver(source.Canceled);
            }
        }
        if (_expected > 0 && !_waiting)
            Wait();
    }
}
