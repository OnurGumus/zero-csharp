// Catch.Run: get back what a `throw` threw, instead of the program ending.
//
//   Exception error = Catch.Run(() => Download(url, path));
//   if (error is IOException or SocketException)
//       Out.Line("couldn't download: ", error.Message);   // try again later
//   else if (error != null)
//       throw error;                                      // not ours: pass it on
//
// Run returns null when the callback returns, and the exception when a
// `throw` anywhere inside it, however deep, comes back here. Rethrowing goes
// to the next enclosing handler or Catch.Run, or ends the program if
// there is none. Catch.Run calls nest. Each thread and each fiber has its own:
// a throw comes back to a Catch.Run on its own stack, and a Catch.Run around
// Fiber.Run() or Parallel.For catches nothing thrown inside the fibers or
// on the other threads.
//
// The native SDK gives protected regions inside the callback their own
// recovery points. An exception reaches Run only if it escapes them.
// Direct bflat builds and SDK builds with ZeroExceptionHandling=false
// jump straight to Run, skipping intervening handlers and disposals.
// Cleanup after Run works in either mode.
//
//   Arena.Scope scope;
//   unsafe { scope = arena.OpenScope(); } // SAFETY: nothing from inside is kept
//   using (scope)
//   {
//       Exception error = Catch.Run(ref arena, static (ref Arena a) => Serve(a));
//       ...
//   }   // frees what Serve allocated, thrown or not
//
// For what a callback acquires inside, deep down, where the code around
// can't reach, Run does this after a throw:
//
// - Files and sockets: a File, FileStream or Socket opened inside the
//   callback and still open is closed, at the system's level (fclose,
//   close). Its Dispose doesn't run: the object, if anything still has it,
//   finds itself closed at its next use, and what a FileStream held in its
//   buffer is lost, as when one is never disposed. A callback that returns hands what it left
//   open to the Catch.Run around it, if any. Run can't tell a stream whose
//   using was jumped over from one the callback stored to keep, a log file
//   or a pooled connection: it closes both. Open what should outlive a
//   failure outside any Catch.Run, or take it off the list with Catch.Keep.
// - Arena.Scratch calls jumped out of free their memory.
// - Temporary scopes close after copying a thrown exception into the
//   enclosing allocator. An exception created inside can change identity.
// - Catch.Defer callbacks run newest first. They belong to the callback
//   or async method that registered them, and expire on success.
// - Objects go where they went when Run was called (AllocateObjectsHere
//   scopes opened inside are over).
// - Under Arena.DebugChecks, the arenas and collections the operations
//   jumped out of had claimed are given back (by the throw, before it
//   jumps: CatchFrames.Throw).
//
// Arena memory is the code around's to free, as always: what the callback
// allocated in an arena stays until that arena's next Restore or Reset, an
// Arena.OpenScope jumped out of included (restoring an older mark ends it).
// An arena created inside and not destroyed is lost, and so is NativeMemory
// not freed: create and free those around Run, not inside. The exception
// itself is an object like any other: made while objects went to an arena, it
// lives as long as that arena's memory. Made with nothing set, it's never
// freed, like everything `new` makes: a loop that catches and tries again
// should send each attempt's objects to an arena (AllocateObjectsHere, inside
// the callback) and Reset it after Run, or it grows with every failure.
//
// Catch.Run is for failures that come as exceptions, from the world outside:
// a missing file, a dropped connection, text that doesn't parse. Compiler
// checks such as an index out of range or a failed cast can throw too.
// A throw still stops the program if it escapes a static constructor, a
// Parallel.For iteration, or a microcontroller's interrupt handler
// (Board.StartTicks) into the code it interrupted.
//
// Async code: each step of an async method runs as a Catch.Run of its own
// (lib/Tasks.cs), so a throw in one faults the method's task, and awaiting
// the task throws again. In async code, Catch.RunAsync awaits and gives the
// exception back.
//
// On WebAssembly this needs a host with standard exception handling
// (try_table). A WebAssembly trap still ends the call.
//
// To pass data in and out without a closure (which allocates), use the
// overload with a state passed by ref and a static lambda:
//
//   Exception error = Catch.Run(ref job, static (ref Job j) => j.Bytes = Fetch(j.Url));

#nullable enable annotations
using System;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

#if ZERO_TEST_HOOKS
public static class CatchTestHooks
{
    // Guards can exhaust cleanup records without exhausting the process.
    public static bool FailRecordAllocation;
    // How many more it still gives while FailRecordAllocation is on.
    public static int RecordsLeft;
    // How many have been allocated.
    public static int RecordsMade;
}
#endif

/// <summary>The callback of <see cref="Catch.Run{TState}(ref TState, CatchAction{TState})"/>.</summary>
public delegate void CatchAction<TState>(ref TState state) where TState : allows ref struct;

/// <summary>Runs code and returns what it throws, rather than letting the program end.</summary>
public static partial class Catch
{
    /// <summary>
    /// Returns null on success or the exception that escapes <paramref name="body"/>.
    /// Native SDK handlers run first. With native handlers disabled, a throw
    /// skips intervening catch and finally blocks and using disposals.
    /// On failure, Run closes files and sockets opened inside and left open.
    /// </summary>
    public static Exception? Run(Action body)
    {
        if (body == null)
            throw new ArgumentNullException(nameof(body));
        unsafe
        {
            // SAFETY: body is a local of this frame, which outlives the call.
            return Invoke(ActionInvoker.Instance, Unsafe.AsPointer(ref body));
        }
    }

    /// <summary>
    /// The same, for a function: <paramref name="result"/> is what it
    /// returned, or default if it threw.
    /// </summary>
    public static Exception? Run<TResult>(Func<TResult> body, out TResult? result)
    {
        if (body == null)
            throw new ArgumentNullException(nameof(body));
        FuncFrame<TResult> frame = default;
        frame.Body = body;
        Exception? error;
        unsafe
        {
            // SAFETY: frame is a local of this frame, which outlives the call.
            error = Invoke(FuncInvoker<TResult>.Instance, Unsafe.AsPointer(ref frame));
        }
        result = error == null ? frame.Result : default;
        return error;
    }

    /// <summary>
    /// The same, with a state the callback can read and change, passed by
    /// ref: with a static lambda, nothing is allocated. Changes the callback
    /// made before a throw stay.
    /// </summary>
    public static Exception? Run<TState>(ref TState state, CatchAction<TState> body)
        where TState : allows ref struct
    {
        if (body == null)
            throw new ArgumentNullException(nameof(body));
        StateFrame<TState> frame;
        frame.Body = body;
        unsafe
        {
            // SAFETY: state outlives the call (the caller's), and frame is a
            // local of this frame, which does too.
#if ZERO_DOTNET
            // Real .NET: state may be a field of an object, which the GC
            // could move during the call: pinned for as long.
            fixed (byte* pinned = &Unsafe.As<TState, byte>(ref state))
            {
                frame.State = pinned;
                return Invoke(StateInvoker<TState>.Instance, Unsafe.AsPointer(ref frame));
            }
#else
            frame.State = Unsafe.AsPointer(ref state);
            return Invoke(StateInvoker<TState>.Instance, Unsafe.AsPointer(ref frame));
#endif
        }
    }

    /// <summary>
    /// Leaves <paramref name="stream"/> open whatever is thrown later: for a
    /// file opened inside a Catch.Run that should outlive a failure there,
    /// such as a log. Closing it is the program's job again. Call it once the
    /// stream is stored where the program will find it: a throw before this
    /// call still closes the file.
    /// </summary>
    public static void Keep(System.IO.FileStream stream)
    {
        if (stream == null)
            throw new ArgumentNullException(nameof(stream));
        stream.KeepOpen();
    }

    /// <summary>The same for a File handle, and every copy of it.</summary>
    public static void Keep(File file) => Kept(file.Ticket);

    /// <summary>
    /// The same for a socket, such as a connection made for a pool. For a
    /// TcpClient, a TcpListener or a UdpClient, pass its socket (Client or
    /// Server).
    /// </summary>
    public static void Keep(System.Net.Sockets.Socket socket)
    {
        if (socket == null)
            throw new ArgumentNullException(nameof(socket));
        socket.KeepOpen();
    }

    /// <summary>
    /// Catch.Run for async code: awaits what <paramref name="body"/> returns
    /// and gives back what it threw, before or after any await, or null. A
    /// canceled one gives back its OperationCanceledException. Each step of
    /// an async method runs as a Catch.Run of its own (lib/Tasks.cs), so
    /// handles opened by that method follow it across awaits until closed,
    /// kept or handed back on success. A throw closes the remaining ones
    /// and runs the method's <see cref="Defer"/> callbacks.
    /// </summary>
    public static async Task<Exception?> RunAsync(Func<Task> body)
    {
        if (body == null)
            throw new ArgumentNullException(nameof(body));
#if ZERO_DOTNET_BCL
        return await BclScope.RunAsync(body).ConfigureAwait(false);
#else
        // A lambda that isn't async can throw before it has a task.
        var start = new TaskStart { Body = body };
        Exception? thrown = Run(ref start, TaskStart.Invoke);
        if (thrown != null)
            return thrown;
        await start.Result.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Exception? error = start.Result.Failure;
        // What the callback opened closes now, and may own the text.
        return error == null ? null : StepFailed(error);
#endif
    }

#if !ZERO_DOTNET_BCL
    // A non-async factory can register cleanup and then return somebody
    // else's task. The factory's records belong to that wait. An async
    // method has already saved its own list in its builder.
    struct TaskStart
    {
        public Func<Task> Body;
        public Task Result;
        public static readonly CatchAction<TaskStart> Invoke = static (ref TaskStart start) =>
        {
            start.Result = start.Body() ?? throw new InvalidOperationException("Catch.RunAsync needs a task.");
            unsafe
            {
                // SAFETY: this Run is inside RunAsync's first MoveNext.
                // Move its records to that step before Run can discard them.
                HandOver(CatchFrames.Innermost, keepCallbacks: true);
            }
        };
    }
#endif

    // Isolate the first synchronous part too. Invoke returns even after
    // zero mode's non-unwinding throw, so the caller always gets its share
    // back. Later steps have a captured continuation or their own fiber.
    internal static Exception? StartStep<TStateMachine>(ref TStateMachine stateMachine)
        where TStateMachine : System.Runtime.CompilerServices.IAsyncStateMachine
    {
#if ZERO_DOTNET
        return RunStep(ref stateMachine, 0, true);
#else
        nint caller = AsyncFlow.Capture();
        Exception? error = RunStep(ref stateMachine, 0);
        AsyncFlow.Restore(caller);
        return error;
#endif
    }

    internal static Exception? RunStep<TStateMachine>(ref TStateMachine stateMachine, nint suspended, bool first = false)
        where TStateMachine : System.Runtime.CompilerServices.IAsyncStateMachine
    {
        unsafe
        {
            // SAFETY: the state machine is the caller's (on its stack, or in
            // a box it holds), which outlives the call.
            StepFrame step;
            step.Suspended = suspended;
#if ZERO_DOTNET
            step.First = first;
            // Real .NET: the box is an object the GC could move during the step.
            fixed (byte* pinned = &Unsafe.As<TStateMachine, byte>(ref stateMachine))
            {
                step.Machine = pinned;
                return Invoke(StepInvoker<TStateMachine>.Instance, &step);
            }
#else
            step.Machine = Unsafe.AsPointer(ref stateMachine);
            return Invoke(StepInvoker<TStateMachine>.Instance, &step);
#endif
        }
    }

    // ---- how ------------------------------------------------------------------

    // ZeroCatchCall calls a plain function with one pointer: Trampoline, with
    // a Call, which says which Invoker to run on which frame. A virtual call
    // rather than a pointer to a generic method: on the C64 such a pointer to
    // a method shared between types is a "fat" one that C can't call (see
    // Fibers.cs's Runner).
    struct Call
    {
        public Invoker Invoker;
        public unsafe void* Frame;
    }

    abstract class Invoker
    {
        public abstract unsafe void Invoke(void* frame);
    }

    static unsafe void Trampoline(void* argument)
    {
        unsafe
        {
            // SAFETY: Invoke passes a Call of its own frame.
            ref Call call = ref Unsafe.AsRef<Call>(argument);
            call.Invoker.Invoke(call.Frame);
        }
    }

    sealed class ActionInvoker : Invoker
    {
        public static readonly ActionInvoker Instance = new ActionInvoker();

        public override unsafe void Invoke(void* frame)
        {
            unsafe { Unsafe.AsRef<Action>(frame)(); } // SAFETY: Run(Action) passes its body's address.
        }
    }

    struct FuncFrame<TResult>
    {
        public Func<TResult> Body;
        public TResult Result;
    }

    sealed class FuncInvoker<TResult> : Invoker
    {
        public static readonly FuncInvoker<TResult> Instance = new FuncInvoker<TResult>();

        public override unsafe void Invoke(void* frame)
        {
            unsafe
            {
                // SAFETY: Run(Func) passes its FuncFrame's address.
                ref FuncFrame<TResult> f = ref Unsafe.AsRef<FuncFrame<TResult>>(frame);
                f.Result = f.Body();
            }
        }
    }

    struct StepFrame
    {
        public unsafe void* Machine;
        public nint Suspended;
#if ZERO_DOTNET
        public bool First;
#endif
    }

    sealed class StepInvoker<TStateMachine> : Invoker where TStateMachine : System.Runtime.CompilerServices.IAsyncStateMachine
    {
        public static readonly StepInvoker<TStateMachine> Instance = new StepInvoker<TStateMachine>();

        public override unsafe void Invoke(void* frame)
        {
            unsafe
            {
                // SAFETY: RunStep owns this frame and keeps the machine in place.
                StepFrame* step = (StepFrame*)frame;
#if ZERO_DOTNET
                CatchFrames.Innermost->AsyncStep = true;
                if (step->First)
                {
                    StepContext.Run(static address =>
                        Unsafe.AsRef<TStateMachine>((void*)(nint)address!).MoveNext(), (nint)step->Machine);
                    return;
                }
#endif
                if (step->Suspended != 0)
                    ResumeHandles((OpenHandle*)step->Suspended);
                Unsafe.AsRef<TStateMachine>(step->Machine).MoveNext();
            }
        }
    }

#if !ZERO_DOTNET
    // An exception on its way out while cleanup runs. That may close a
    // dependency injection scope, whose memory the exception can be in: it
    // is then copied to where it was going (PromoteLeaving).
    internal struct Leaving
    {
        internal Exception? Error;
        internal Arena.AllocatorSetting Home;
        internal unsafe Leaving* Next; // under the same mark
    }

    struct Cleanup
    {
        internal Leaving Leaving;
        internal Action Action;
    }

    sealed class CleanupInvoker : Invoker
    {
        public static readonly CleanupInvoker Instance = new CleanupInvoker();

        public override unsafe void Invoke(void* frame)
        {
            unsafe
            {
                // SAFETY: RunCleanup's local, which outlives this mark.
                Cleanup* cleanup = (Cleanup*)frame;
                CatchFrames.Innermost->Leaving = CatchFrames.Innermost->Around = &cleanup->Leaving;
                cleanup->Action();
            }
        }
    }

    // memory is about to go: whatever is on its way out leaves it first.
    internal static void PromoteLeaving(Arena memory)
    {
        unsafe
        {
            // SAFETY: each record is in a frame further up the stack.
            for (CatchFrame* mark = CatchFrames.Innermost; mark != null; mark = mark->Outer)
                for (Leaving* leaving = (Leaving*)mark->Leaving; leaving != null; leaving = leaving->Next)
                {
                    if (leaving->Error == null)
                        continue;
                    var current = Arena.CurrentAllocator();
                    if (!memory.Allocates(leaving->Home))
                        Arena.SetAllocator(leaving->Home);
                    leaving->Error = PromoteFromScope(memory, leaving->Error!);
                    Arena.SetAllocator(current);
                }
        }
    }
#endif

    // User code to run after mark's Run caught something. It has its own
    // recovery point: its failure must not interrupt the rest, or replace
    // the first one.
    static unsafe void RunCleanup(CatchFrame* mark, Action action)
    {
#if ZERO_DOTNET
        Run(action);
#else
        unsafe
        {
            // SAFETY: cleanup is this frame's, which outlives Invoke.
            Cleanup cleanup = default;
            cleanup.Action = action;
            cleanup.Leaving.Error = mark->Exception;
            cleanup.Leaving.Home = Arena.CurrentAllocator();
            // mark was a cleanup's, which failed: the exception it cleaned
            // up after is on its way out, too.
            cleanup.Leaving.Next = (Leaving*)mark->Around;
            Invoke(CleanupInvoker.Instance, &cleanup);
            mark->Exception = cleanup.Leaving.Error;
        }
#endif
    }

    // For try ... finally in F#'s async and task, which has caught error:
    // runs the finally part, and gives back what to pass on, error or its
    // copy. A throw from cleanup goes on instead of it.
    internal static Exception CleanUp(Exception error, Action cleanup)
    {
#if ZERO_DOTNET
        cleanup();
        return error;
#else
        unsafe
        {
            // SAFETY: the mark is of a frame further up, and lets go of the
            // record before this returns. After a throw nobody reads it.
            CatchFrame* mark = CatchFrames.Innermost;
            if (mark == null)
            {
                cleanup();
                return error;
            }
            Leaving leaving;
            leaving.Error = error;
            leaving.Home = Arena.CurrentAllocator();
            leaving.Next = (Leaving*)mark->Leaving;
            mark->Leaving = &leaving;
            cleanup();
            mark->Leaving = leaving.Next;
            return leaving.Error!;
        }
#endif
    }

    // RunAsync observed a failed task, or .NET's compiler-generated catch
    // in MoveNext handled the throw before the step's mark saw it.
    // Gives back the exception, or its copy if it was in what closed.
    internal static Exception StepFailed(Exception error)
    {
        unsafe
        {
            // SAFETY: only the active MoveNext owns this step's list.
            CatchFrame* mark = CatchFrames.Innermost;
#if ZERO_DOTNET
            if (mark == null || !mark->AsyncStep)
                return error;
            CloseAll(mark);
#else
            mark->Exception = error;
            CloseAll(mark);
            error = mark->Exception!;
            mark->Exception = null;
#endif
            return error;
        }
    }

    // A pointer rather than a ref field, which can't refer to a ref struct.
    struct StateFrame<TState> where TState : allows ref struct
    {
        public unsafe void* State;
        public CatchAction<TState> Body;
    }

    sealed class StateInvoker<TState> : Invoker where TState : allows ref struct
    {
        public static readonly StateInvoker<TState> Instance = new StateInvoker<TState>();

        public override unsafe void Invoke(void* frame)
        {
            unsafe
            {
                // SAFETY: Run(ref TState) passes its StateFrame's address,
                // whose State is the caller's state.
                ref StateFrame<TState> f = ref Unsafe.AsRef<StateFrame<TState>>(frame);
                f.Body(ref Unsafe.AsRef<TState>(f.State));
            }
        }
    }

    // A jump bypasses the finally blocks inside the runtime. Keep this
    // snapshot on the receiving stack, never in a scratch frame we can lose.
    internal struct Recovery
    {
#if ZERO_SDK
        internal unsafe ObjectAllocator.Snapshot* Allocator;
#else
        unsafe delegate*<void*, nuint, void*> _allocate;
        unsafe void* _context;
#if !ZERO_DOTNET
        bool _guarded;
#endif
#endif
#if !ZERO_DOTNET
        bool _interrupt;
#endif

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal unsafe void Capture(ScratchCheckpoint* scratch)
        {
            // SAFETY: pointers are restored only on the stack that saved them.
            unsafe
            {
#if !ZERO_DOTNET
                // Core 0 may still be using the allocator during a core 1 IRQ.
                _interrupt = CatchFrames.InInterrupt;
                if (_interrupt) return;
#endif
#if ZERO_SDK
                Allocator->Capture();
#else
#if !ZERO_DOTNET
                _guarded = ObjectAllocator.HeapGuard.Enabled && ObjectAllocator.HeapGuard.Active;
#endif
                ObjectAllocator.Get(out _allocate, out _context);
#endif
                ScratchForCatch? rules = ScratchForCatch.s_instance;
                if (rules != null)
                    rules.Before(scratch);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void RestoreAllocator()
        {
            // SAFETY: the saved allocator predates the protected call.
            unsafe
            {
#if !ZERO_DOTNET
                if (_interrupt) return;
#endif
#if ZERO_SDK
                Allocator->Restore();
#else
                ObjectAllocator.Get(out delegate*<void*, nuint, void*> current, out void* context);
                if (current != _allocate || context != _context)
                    ObjectAllocator.Set(_allocate, _context);
#if !ZERO_DOTNET
                if (ObjectAllocator.HeapGuard.Enabled)
                    ObjectAllocator.HeapGuard.Active = _guarded;
#endif
#endif
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal unsafe void RestoreScratch(ScratchCheckpoint* scratch, bool failed)
        {
#if !ZERO_DOTNET
            if (_interrupt) return;
#endif
            // The callback may have been the first to use Scratch.
            ScratchForCatch? rules = ScratchForCatch.s_instance;
            if (rules != null)
            {
                // SAFETY: After uses the saved key, never an abandoned buffer.
                unsafe { rules.After(scratch, failed); }
            }
        }
    }

    // Runs invoker.Invoke(frame) under a fresh mark, and after a throw puts
    // back what the code jumped over would have. To this method,
    // CatchFrames.Run is a call like any other, however it returns: the
    // registers and its own locals are as a call leaves them.
    static unsafe Exception? Invoke(Invoker invoker, void* frame)
    {
        unsafe
        {
            // SAFETY: call and mark are locals of this frame, which outlives
            // CatchFrames.Run. mark.Handles is this Run's list of OpenHandle,
            // which only the functions below touch.
            Call call;
            call.Invoker = invoker;
            call.Frame = frame;
            CatchFrame mark = default;
            // The locks the callback takes and doesn't leave (see "locks").
            HeldLocks locks = default;
            BeginLocks(&mark, &locks);
            Recovery recovery = default;
#if ZERO_SDK
            recovery.Allocator = &mark.Allocator;
#endif
            ScratchCheckpoint scratch = default;
            recovery.Capture(&scratch);
            CatchFrames.Run(&mark, &Trampoline, &call);

            Exception? error = mark.Exception;
            EndLocks(&locks, error != null);
            if (error != null)
                recovery.RestoreAllocator();
            if (mark.Handles != null)
                s_handlesAfter(&mark, error != null);
            recovery.RestoreScratch(&scratch, error != null);
            // A temporary scope may have copied the exception out.
            return mark.Exception;
        }
    }

    // ---- locks ------------------------------------------------------------------
    //
    // Native throws can skip a library's lock cleanup. Each Enter is
    // listed under the innermost Catch.Run or generated catch. Each Exit
    // removes the newest matching entry. A throw releases the remaining
    // entries in reverse order, preserving the caller's recursion count.
    // Normal returns pass outstanding entries to the enclosing catch.
    // A generated finally runs before recovery and can still call Exit.
    //
    // An entry is a Lock's LockOwner address, or a Monitor lock's object
    // address with its lowest bit set (Monitor.cs). The first InMark entries
    // live on the stack. The catch frees any overflow storage on both paths.
    // On .NET, a throw runs the library's own finally.

    internal struct HeldLocks
    {
        public const int InMark = 4;
        public int Count;               // first: CatchFrames.BeginInner reads it
        public int Capacity;            // of More
        public unsafe nint* More;       // entries past InMark
        public nint E0, E1, E2, E3;
    }

    internal static unsafe void BeginLocks(CatchFrame* mark, HeldLocks* locks)
    {
        if (Tracker.s_instance == null)
            Tracker.s_instance = RunTracker.Instance;
        // SAFETY: the caller keeps both locals alive until EndLocks.
        unsafe { mark->Locks = locks; }
    }

    internal static unsafe void EndLocks(HeldLocks* locks, bool failed)
    {
        // SAFETY: the first HoldLock installs the hook. Even an empty
        // list may still own overflow storage that the hook must free.
        unsafe
        {
            if (locks->Count != 0 || locks->More != null)
                s_locksAfter(locks, failed);
        }
    }

    // Set by the first HoldLock: what Invoke calls when its list isn't empty,
    // and how to leave an entry's lock without coming back here.
    static unsafe delegate*<HeldLocks*, bool, void> s_locksAfter;
    static unsafe delegate*<nint, void> s_leaveLock;

    static unsafe nint* Slot(HeldLocks* held, int index)
    {
        unsafe { return index < HeldLocks.InMark ? &held->E0 + index : held->More + (index - HeldLocks.InMark); } // SAFETY: E0..E3 are laid out in order; More has Capacity entries
    }

    // Only Catch.Run and generated catches own lists. Repair marks can
    // point to a shared list and finally-only marks have no list at all.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static unsafe CatchFrame* LockListing(CatchFrame* frame)
    {
#if ZERO_SDK
        // SAFETY: the marks belong to running calls on this stack.
        unsafe
        {
            while (frame != null && (frame->Kind == CatchKind.Cleanup || frame->Locks == null))
                frame = frame->Outer;
            return frame;
        }
#else
        unsafe { return Listing(frame); } // SAFETY: same live chain.
#endif
    }

    // From Monitor.cs, when a lock is taken: listed under the innermost
    // catch, if any. leave leaves it without calling LeaveLock.
    static unsafe void HoldLock(nint entry, delegate*<nint, void> leave)
    {
        unsafe
        {
            // SAFETY: the marks are in running frames of this stack; a
            // catch owns its list until EndLocks.
            CatchFrame* frame = LockListing(CatchFrames.Innermost);
            if (frame == null)
                return;
            s_leaveLock = leave;
            s_locksAfter = &LocksAfter;
#if ZERO_SDK
            ReleaseLocksIn = &LeaveRange;
#endif
            Push((HeldLocks*)frame->Locks, entry);
        }
    }

#if ZERO_SDK
    // Only linked by programs that track locks. The arena calls this while
    // all the lock owners in the half-open range are still live.
    internal static unsafe delegate*<byte*, byte*, void> ReleaseLocksIn;

    static unsafe void LeaveRange(byte* low, byte* high)
    {
        // SAFETY: each live catch owns one list. Walk from newest to oldest
        // so LeaveLock removes exactly this acquisition, including recursion.
        unsafe
        {
            for (CatchFrame* frame = LockListing(CatchFrames.Innermost); frame != null; frame = LockListing(frame->Outer))
            {
                var held = (HeldLocks*)frame->Locks;
                for (int i = held->Count - 1; i >= 0; i--)
                {
                    nint entry = *Slot(held, i);
                    byte* address = (byte*)(entry & ~(nint)1);
                    if (address < low || address >= high) continue;
                    LeaveLock(entry);
                    s_leaveLock(entry);
                }
            }
        }
    }

    // The matching Exit is in an enclosing finally. Keep this
    // acquisition with the catch outside it, leaving other locks alone.
    internal static void RetainLock(int catches)
    {
        // SAFETY: emitted only after Monitor or Lock records a successful acquisition.
        // Only the catch regions between that call and its finally count.
        unsafe
        {
            CatchFrame* frame = LockListing(CatchFrames.Innermost);
            if (frame == null || frame->Kind != CatchKind.Region) return;
            var held = (HeldLocks*)frame->Locks;
            if (held->Count == 0) return;
            nint entry = *Slot(held, held->Count - 1);
            held->Count--;
            while (catches-- > 0 && frame != null && frame->Kind == CatchKind.Region)
                frame = LockListing(frame->Outer);
            if (frame != null) Push((HeldLocks*)frame->Locks, entry);
        }
    }
#endif

    static unsafe void Push(HeldLocks* held, nint entry)
    {
        unsafe
        {
            // SAFETY: held is a live list; More is grown before it's written.
            int index = held->Count;
            if (index >= HeldLocks.InMark && index - HeldLocks.InMark == held->Capacity)
            {
                int capacity = held->Capacity == 0 ? 8 : held->Capacity * 2;
                nint* grown = (nint*)calloc((nuint)capacity, (nuint)sizeof(nint));
                if (grown == null)
                    Environment.FailFast("Catch.Run: out of memory for the locks taken inside it");
                for (int i = 0; i < held->Capacity; i++)
                    grown[i] = held->More[i];
                free(held->More);
                held->More = grown;
                held->Capacity = capacity;
            }
            *Slot(held, index) = entry;
            held->Count = index + 1;
        }
    }

    // From Monitor.cs, when a lock is left: its newest entry comes off,
    // including entries in an enclosing catch.
    static void LeaveLock(nint entry)
    {
        unsafe
        {
            // SAFETY: as in HoldLock.
            for (CatchFrame* frame = LockListing(CatchFrames.Innermost); frame != null; frame = LockListing(frame->Outer))
            {
                HeldLocks* held = (HeldLocks*)frame->Locks;
                for (int i = held->Count - 1; i >= 0; i--)
                {
                    if (*Slot(held, i) != entry)
                        continue;
                    for (int j = i + 1; j < held->Count; j++)
                        *Slot(held, j - 1) = *Slot(held, j);
                    held->Count--;
#if !ZERO_DOTNET
                    // Taken before those inner marks: one less.
                    for (CatchFrame* inner = CatchFrames.Innermost; inner != frame; inner = inner->Outer)
                        if (inner->Locks == held && inner->LocksBefore > i)
                            inner->LocksBefore--;
#endif
                    return;
                }
            }
        }
    }

#if !ZERO_DOTNET
    // An inner mark caught something: leaves the locks taken under it, newest
    // first, before its callbacks and services' Dispose run, which may want
    // them. One may also be in a scope's memory, which is about to go.
    static unsafe void LeaveLocksOf(CatchFrame* mark)
    {
        unsafe
        {
            // SAFETY: the mark has ended; the list belongs to this
            // catch or an enclosing one, or is null.
            var held = (HeldLocks*)mark->Locks;
            while (held != null && held->Count > mark->LocksBefore)
                s_leaveLock(*Slot(held, --held->Count));
        }
    }
#endif

    // Release abandoned locks or pass them to the enclosing catch.
    static unsafe void LocksAfter(HeldLocks* held, bool threw)
    {
        unsafe
        {
            // SAFETY: held is the ended Run's list; the marks around are in
            // running frames; s_leaveLock was set with the first entry.
            if (threw)
            {
                for (int i = held->Count - 1; i >= 0; i--)
                    s_leaveLock(*Slot(held, i));
            }
            else
            {
                CatchFrame* outer = LockListing(CatchFrames.Innermost);
                if (outer != null)
                    for (int i = 0; i < held->Count; i++)
                        Push((HeldLocks*)outer->Locks, *Slot(held, i));
            }
            held->Count = 0;
            free(held->More);
            held->More = null;
        }
    }

    // ---- files and sockets ------------------------------------------------------
    //
    // A File (a FileStream has one) or Socket opened inside a Catch.Run has a
    // record here until it's closed: the system's handle and the function
    // that closes it, in a list of the innermost Catch.Run's. After a throw,
    // Run closes the handles in its list.
    //
    // The records don't point at the FileStream or Socket, on purpose: that
    // object's memory may be an arena's, which the program can free at any
    // time, open stream or not (see FileStream). So a record is plain memory
    // from calloc, never given back to the system, only reused, and the
    // object finds out by itself: it keeps a Ticket, the record's address
    // and how many times the record had been used, and ClosedByThrow says
    // whether the record has moved on since.
    //
    // Another thread than the one that opened a file may close it, so every
    // change to a list is made under one lock (a spin lock, held for a few
    // pointer writes), and so is the decision of who closes a handle: its
    // owner asks first (Closing), and a Catch.Run takes the ones it's about
    // to close the same way, so each handle is closed once. What the lock
    // can't cover is a thread using a file while another's Catch.Run closes
    // it: what goes to another thread should be kept (Catch.Keep), or opened
    // there.

    internal struct OpenHandle
    {
        public unsafe OpenHandle* Next;             // in the list, newest first (or the next spare one)
        // The pointer that names this record: the preceding Next or the
        // list head. Only the first link changes when a method suspends.
        public unsafe OpenHandle** Link;           // null when unlisted
        public unsafe delegate*<nint, void> Close;  // closes Value
        public unsafe delegate*<nint, void> Wake;   // null, or wakes what waits on Value when a Catch.Run takes it while Busy (called under the lock)
        public nint Value;                   // the FILE*, or the socket's number
        public uint Uses;                    // goes up each time the record is given up
        public int Busy;                     // operations on another thread using Value (FileAsync.cs)
        public bool CloseLater;              // a Catch.Run took it while Busy: the last of them closes it
        public bool Taken;                   // a Catch.Run took it (CloseAll), as opposed to its owner closing it (Claim)
        public bool Deferred;                // a callback owned by this invocation only
#if ZERO_SDK
        public bool RegionOwned;             // scopes and callbacks follow the immediate parent
#endif
    }

    /// <summary>What a File or Socket keeps of its record, from Opened.</summary>
    internal struct Ticket
    {
        internal unsafe OpenHandle* Handle;  // null: opened outside any Catch.Run
        internal uint Uses;
    }

    /// <summary>A record made before the handle it's for, by Reserve.</summary>
    internal struct Reservation
    {
        internal unsafe OpenHandle* Handle;  // null: no Catch.Run
    }

    // As with locks, a program that catches but never tracks a handle
    // can leave the list operations out entirely.
    static unsafe delegate*<CatchFrame*, bool, void> s_handlesAfter;

    static unsafe void HandlesAfter(CatchFrame* mark, bool failed)
    {
        unsafe
        {
            // SAFETY: Invoke owns this mark until the list is empty.
            if (failed)
            {
#if !ZERO_DOTNET
                // A public Run restored its allocator before calling us.
                // RunInner closes the other marks before their owners return.
#if ZERO_SDK
                // Restore before any service cleanup can promote the error.
                // Scopes closed during the try updated this snapshot.
                if (mark->Kind == CatchKind.Region && !CatchFrames.InInterrupt)
                    mark->Allocator.Restore();
#endif
                if (mark->Kind == CatchKind.Cleanup)
                    mark->Home.Use();
                // Release locks before the scope containing them closes.
                if (mark->Inner)
                    LeaveLocksOf(mark);
#endif
                CloseAll(mark);
            }
            else
                HandOver(mark, keepCallbacks: mark->Inner);
        }
    }

    static unsafe OpenHandle* s_spare;
    static int s_lock;

    [DllImport("libc")] static unsafe extern void* calloc(nuint count, nuint size);
    [DllImport("libc")] static unsafe extern void free(void* memory);

    // Making and giving up a record are virtual methods of an object that
    // exists once a Catch.Run has run, called by File and Socket: the
    // compiler leaves a virtual method out of a program unless something
    // creates its class and something calls it, so only a program that both
    // catches and opens files or sockets has this code (see ScratchForCatch,
    // in Scratch.cs, for the same the other way round).
    internal abstract class Tracker
    {
        // Installed by a catch or the first protected scope.
        internal static Tracker? s_instance;

        internal abstract unsafe Ticket Track(nint value, delegate*<nint, void> close, delegate*<nint, void> wake, OpenHandle* reserved);
        internal abstract bool Reserve(out Reservation record);
        internal abstract void Release(Reservation record);
        internal abstract Exception NoMemory();
#if !ZERO_DOTNET
        internal abstract Ticket TrackTemporary(Arena memory, Arena.Mark mark);
        internal abstract void ClosesScope(Ticket ticket, Action close);
        internal abstract void KeepOpened();
        internal abstract bool HasCallbacks();
        internal abstract unsafe Ticket TrackScope(nint record, delegate*<nint, void> abandon);
#endif
        internal abstract bool Claim(Ticket ticket);
        internal abstract void Unlist(Ticket ticket);
        internal abstract unsafe void HoldLock(nint entry, delegate*<nint, void> leave);
        internal abstract void LeaveLock(nint entry);
    }

#if ZERO_CHECKED_TEMPORARY
    // An SDK try can be the first recovery point, before any Catch.Run.
    // Install tracking only when an object or temporary scope opens under a mark.
    internal static void EnsureScopeTracker()
    {
        // SAFETY: only tests the thread's current mark for null.
        unsafe
        {
            if (Tracker.s_instance == null && CatchFrames.s_throw != null &&
                CatchFrames.Innermost != null)
                Tracker.s_instance = RunTracker.Instance;
        }
    }
#endif

    sealed class RunTracker : Tracker
    {
        internal static readonly RunTracker Instance = new RunTracker();

        internal override unsafe Ticket Track(nint value, delegate*<nint, void> close, delegate*<nint, void> wake, OpenHandle* reserved)
        {
            unsafe { return Catch.Track(value, close, wake, reserved); } // SAFETY: Opened's caller's
        }

        internal override bool Reserve(out Reservation record)
        {
            record = default;
            unsafe
            {
                // SAFETY: from here on the record is the caller's alone, until
                // it gives it to Opened or Release.
                if (Listing(CatchFrames.Innermost) == null)
                    return true;
                record.Handle = Rent();
                return record.Handle != null;
            }
        }

        internal override void Release(Reservation record)
        {
            unsafe
            {
                // SAFETY: Reserve's record, in no list yet.
                Lock();
                record.Handle->Next = s_spare;
                s_spare = record.Handle;
                Unlock();
            }
        }

        internal override Exception NoMemory()
        {
            RuntimeExports.ThrowOutOfMemoryIfCaught(); // needs no memory for it
            return new OutOfMemoryException();
        }

#if !ZERO_DOTNET
        // Object scopes must close on the same mark as their storage.
        // Register after TrackTemporary so the record is retired before
        // the temporary arena is returned, including on a local catch.
        internal override unsafe Ticket TrackScope(nint record, delegate*<nint, void> abandon)
        {
            unsafe
            {
                // SAFETY: the record outlives the scope and is unlisted on Dispose.
                CatchFrame* frame = CatchFrames.Innermost;
                if (frame == null) return default;
                return Catch.Track(record, abandon, null, innerFrame: frame);
            }
        }

        // Only link exception graph copying if both features are used.
        internal override Ticket TrackTemporary(Arena memory, Arena.Mark mark)
        {
            unsafe
            {
                // SAFETY: the record lives until CloseTemporary or Dispose.
                CatchFrame* frame = CatchFrames.Innermost;
                if (frame == null)
                    return default;
                TemporaryCleanup* cleanup = memory.Alloc<TemporaryCleanup>();
                if (cleanup == null)
                    System.Runtime.RuntimeExports.OutOfMemory();
                cleanup->Memory = memory;
                cleanup->Mark = mark;
                cleanup->Parent = Arena.CurrentAllocator();
                cleanup->Before = 0;
                cleanup->Scope = false;
                s_closeTemporary = &CloseTemporary;
                return Catch.Track((nint)cleanup, null, null, innerFrame: frame);
            }
        }

        // The memory ticket tracks (TrackTemporary) is now a dependency
        // injection scope's: after a throw, close runs before anything the
        // failed Catch.Run opened is closed, then the memory goes. A
        // service's Dispose may still need its files. Allocates nothing.
        internal override void ClosesScope(Ticket ticket, Action close)
        {
            unsafe
            {
                // SAFETY: the caller's ticket, whose memory it still owns.
                if (ticket.Handle == null)
                    return;
                s_closeScopes = &CloseScopes;
                s_keepScopes = &UnlistScopes;
                s_promoteFromScope = &PromoteFromScope;
                Lock();
                var cleanup = (TemporaryCleanup*)ticket.Handle->Value;
                cleanup->Before = Unsafe.As<Action, nint>(ref close);
                cleanup->Scope = true;
                Unlock();
            }
        }

        // Whether Catch.Defer registered something under the innermost mark
        // that is still to run.
        internal override bool HasCallbacks()
        {
            unsafe
            {
                // SAFETY: as in KeepOpened.
                CatchFrame* mark = CatchFrames.Innermost;
                bool found = false;
                Lock();
                for (var handle = (OpenHandle*)mark->Handles; handle != null; handle = handle->Next)
                    found |= handle->Deferred;
                Unlock();
                return found;
            }
        }

        // At the end of a Catch.Run's callback: what it opened belongs to
        // an object that lives on, so no Catch.Run closes it.
        internal override void KeepOpened()
        {
            unsafe
            {
                // SAFETY: the innermost mark is the callback's own Run's,
                // and its list is changed under the lock.
                CatchFrame* mark = CatchFrames.Innermost;
                if (mark == null || mark->Handles == null)
                    return;
                Lock();
                ReleaseAll((OpenHandle*)mark->Handles);
                mark->Handles = null;
                Unlock();
            }
        }
#endif
        internal override bool Claim(Ticket ticket) => Catch.Claim(ticket);

        internal override void Unlist(Ticket ticket) => Catch.Unlist(ticket);

        internal override unsafe void HoldLock(nint entry, delegate*<nint, void> leave)
        {
            unsafe { Catch.HoldLock(entry, leave); } // SAFETY: Monitor.cs's entry and leave function
        }

        internal override void LeaveLock(nint entry) => Catch.LeaveLock(entry);
    }

    /// <summary>
    /// For File and Socket, once open: a ticket to keep, for ClosedByThrow
    /// and Closing. <paramref name="wake"/>, if given, is called when a
    /// Catch.Run takes the handle to close while it's in use (Using), so
    /// that what waits on it gives up; the last DoneUsing then closes it.
    /// Without memory for the record the program ends, as it's too late to
    /// fail: what can fail makes the record first (Reserve), and passes it.
    /// </summary>
    internal static unsafe Ticket Opened(nint value, delegate*<nint, void> close, delegate*<nint, void> wake = null, Reservation reserved = default)
    {
        Tracker? tracker = Tracker.s_instance;
        unsafe
        {
            // SAFETY: close closes value, as Track needs.
            return tracker == null ? default : tracker.Track(value, close, wake, reserved.Handle);
        }
    }

    /// <summary>
    /// Before opening something: makes the record Opened will need, so that
    /// running out of memory for it is found while nothing is open yet, and
    /// no file made or emptied. False if there's no memory; otherwise pass
    /// the record to Opened, or to Release if the open fails. (The caller has
    /// the record itself: a spare one left in the list could go to another
    /// thread or fiber.) Outside any Catch.Run it needs none, and is true.
    /// </summary>
    internal static bool Reserve(out Reservation record)
    {
        record = default;
        Tracker? tracker = Tracker.s_instance;
        return tracker == null || tracker.Reserve(out record);
    }

    /// <summary>Gives back a record that nothing was opened for.</summary>
    internal static void Release(Reservation record)
    {
        unsafe
        {
            // SAFETY: a record came from a Tracker, so there is one.
            if (record.Handle != null)
                Tracker.s_instance!.Release(record);
        }
    }

    /// <summary>
    /// What a call throws that has no other way to say that there's no memory
    /// for it, such as when Reserve failed.
    /// </summary>
    internal static Exception NoMemory()
        => Tracker.s_instance is Tracker tracker ? tracker.NoMemory() : new OutOfMemoryException();

    /// <summary>
    /// The owner puts a new handle in place of the old one (a socket renewed
    /// between connects): its own state goes from <paramref name="old"/> to
    /// <paramref name="renewed"/>, and the record closes the new handle from
    /// now on, in one step for any Catch.Run. The record stays where it was
    /// (its Catch.Run's list, or none after Catch.Keep). False, with nothing
    /// changed, if the state isn't <paramref name="old"/> any more or a
    /// Catch.Run has taken the record (the socket is closed): the new handle
    /// is then the owner's to close, and the old one isn't.
    /// </summary>
    internal static bool Reopened(Ticket ticket, nint value, ref long state, long old, long renewed)
    {
        unsafe
        {
            // SAFETY: a record is never freed; changed under the lock.
            OpenHandle* handle = ticket.Handle;
            if (handle == null)
                return Interlocked.CompareExchange(ref state, renewed, old) == old;
            Lock();
            bool done = handle->Uses == ticket.Uses
                && Interlocked.CompareExchange(ref state, renewed, old) == old;
            if (done)
                handle->Value = value;
            Unlock();
            return done;
        }
    }

    static unsafe Ticket Track(nint value, delegate*<nint, void> close, delegate*<nint, void> wake,
        OpenHandle* reserved = null, bool deferred = false, CatchFrame* innerFrame = null)
    {
        unsafe
        {
            // SAFETY: the marks are in frames still running on this stack,
            // and Invoke empties a mark's list before its frame returns.
            // Records are calloc's, and never freed.
            CatchFrame* frame = innerFrame != null ? innerFrame : Listing(CatchFrames.Innermost);
            if (frame == null)
                return default;
            // The resource is already open. Throwing here would skip its
            // cleanup just as surely as returning an empty ticket.
            OpenHandle* handle = reserved != null ? reserved : Rent();
            if (handle == null)
                Environment.FailFast("Catch.Run: out of memory tracking cleanup");
            s_handlesAfter = &HandlesAfter;
#if !ZERO_DOTNET
            CatchFrames.s_innerCleanup = &HandlesAfter;
#endif
            handle->Close = close;
            handle->Wake = wake;
            handle->Taken = false;
            handle->Deferred = deferred;
#if ZERO_SDK
            // An object scope has a Close function just like a file.
            // Remember which list the caller selected even after a move.
            handle->RegionOwned = innerFrame != null;
#endif
            handle->CloseLater = false;
            handle->Value = value;
            Lock();
            Link((OpenHandle**)&frame->Handles, handle);
            Ticket ticket = new Ticket { Handle = handle, Uses = handle->Uses };
            Unlock();
            return ticket;
        }
    }

    // The caller holds the handle lock and both pointers are live.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static unsafe void Link(OpenHandle** place, OpenHandle* handle)
    {
        unsafe
        {
            handle->Link = place;
            handle->Next = *place;
            if (handle->Next != null)
                handle->Next->Link = &handle->Next;
            *place = handle;
        }
    }

#if ZERO_SDK
    // A scope assigned in a try can belong to an enclosing finally.
    // Move its ticket and the callbacks registered under it. Other
    // scopes in abandoned callees still unwind on their original mark.
    internal static void RetainScope(Ticket ticket, int levels)
    {
        unsafe
        {
            // SAFETY: these are active regions on this stack. A copy
            // already owned by an outer frame must never move inward.
            OpenHandle* handle = ticket.Handle;
            if (handle == null) return;
            CatchFrame* frame = CatchFrames.Innermost;
            Lock();
            OpenHandle* first = null;
            while (levels-- > 0 && frame != null && frame->Kind == CatchKind.Region)
            {
                var start = (OpenHandle*)frame->Handles;
                for (var item = start; item != null; item = item->Next)
                {
                    if (item == handle)
                    {
                        first = IsScope(item) ? start : item;
                        break;
                    }
                    // Defer belongs to the nearest older service scope.
                    if (IsScope(item)) start = item->Next;
                }
                frame = frame->Outer;
            }
            if (first != null && handle->Uses == ticket.Uses)
            {
                // Insert newest first, leaving unrelated tickets in place.
                // A callback requires an enclosing Run or async step.
                var place = frame == null ? null : (OpenHandle**)&frame->Handles;
                for (var item = first; item != handle;)
                {
                    var next = item->Next;
                    if (item->Deferred && place != null)
                    {
                        Unlink(item);
                        Link(place, item);
                        place = &item->Next;
                    }
                    item = next;
                }
                Unlink(handle);
                if (place != null) Link(place, handle);
            }
            Unlock();
        }
    }
#endif

    // Ordinary resources belong to the first public Catch.Run.
    // Object and temporary scopes follow their immediate marks.
    // A Defer callback belongs to a public Run or an internal cleanup.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static unsafe CatchFrame* Listing(CatchFrame* frame)
    {
        unsafe
        {
            // SAFETY: a chain of marks in running frames.
            while (frame != null && frame->Inner)
                frame = frame->Outer;
            return frame;
        }
    }

    /// <summary>
    /// Whether a Catch.Run closed the handle after a throw (or is about
    /// to): the owner must forget it, not close it again.
    /// </summary>
    internal static bool ClosedByThrow(Ticket ticket)
    {
        unsafe
        {
            // SAFETY: a record is never freed, so a ticket can always read it.
            return ticket.Handle != null && ticket.Handle->Uses != ticket.Uses;
        }
    }

    /// <summary>
    /// For the owner, about to close the handle itself: whether it is the
    /// owner's to close. True for a handle with no record, and for one this
    /// call took off its list; false when a Catch.Run has taken it to close.
    /// </summary>
    internal static bool Closing(Ticket ticket)
    {
        unsafe
        {
            // SAFETY: a ticket with a record came from a Tracker, so there is one.
            return ticket.Handle == null || Tracker.s_instance!.Claim(ticket);
        }
    }

    static bool Claim(Ticket ticket)
    {
        unsafe
        {
            // SAFETY: under the lock, a record with this ticket's Uses is
            // this owner's, whether it is still listed or kept.
            OpenHandle* handle = ticket.Handle;
            Lock();
            bool mine = handle->Uses == ticket.Uses;
            if (mine)
            {
                Unlink(handle);
                handle->Uses++;
                handle->Busy = 0;
                handle->Next = s_spare;
                s_spare = handle;
            }
            Unlock();
            return mine;
        }
    }

    /// <summary>
    /// For Catch.Keep: no Catch.Run closes the handle from here on. The
    /// record stays, out of every list, until its owner closes: tickets to
    /// it (a File's copies have several) go on matching.
    /// </summary>
    internal static void Kept(Ticket ticket)
    {
        unsafe
        {
            // SAFETY: a ticket with a record came from a Tracker, so there is one.
            if (ticket.Handle != null)
                Tracker.s_instance!.Unlist(ticket);
        }
    }

    static void Unlist(Ticket ticket)
    {
        unsafe
        {
            // SAFETY: as in Claim.
            OpenHandle* handle = ticket.Handle;
            Lock();
            if (handle->Uses == ticket.Uses)
                Unlink(handle);
            Unlock();
        }
    }

    /// <summary>
    /// For an operation that hands the handle to another thread (FileAsync.cs):
    /// counts it as in use, so that a Catch.Run closing it after a throw
    /// meanwhile leaves the closing to DoneUsing. False if a Catch.Run has
    /// closed it already.
    /// </summary>
    internal static bool Using(Ticket ticket)
    {
        unsafe
        {
            // SAFETY: a record is never freed; changed under the lock.
            OpenHandle* handle = ticket.Handle;
            if (handle == null)
                return true;
            Lock();
            bool open = handle->Uses == ticket.Uses;
            if (open)
                handle->Busy++;
            Unlock();
            return open;
        }
    }

    /// <summary>The operation is over: closes the handle if a Catch.Run took it meanwhile.</summary>
    internal static void DoneUsing(Ticket ticket)
    {
        unsafe
        {
            // SAFETY: as in Using. A record taken while busy stays out of the
            // spare list until this closes it, so the pointer is still its.
            OpenHandle* handle = ticket.Handle;
            if (handle == null)
                return;
            Lock();
            // Not the owner's any more, and not taken by a Catch.Run either:
            // the owner closed it (Claim), and the record may serve another
            // handle by now. (Taken, not CloseLater: CloseAll marks a record
            // taken at once, and decides who closes it a moment later.)
            bool taken = handle->Uses == ticket.Uses + 1 && handle->Taken;
            if (handle->Uses != ticket.Uses && !taken)
            {
                Unlock();
                return;
            }
            handle->Busy--;
            bool closeNow = handle->CloseLater && handle->Busy == 0;
            if (closeNow)
                handle->CloseLater = false;
            Unlock();
            if (!closeNow)
                return;
            handle->Close(handle->Value);
            Lock();
            handle->Next = s_spare;
            s_spare = handle;
            Unlock();
        }
    }

    // Takes the record out of the list it's in, if any. Under the lock.
    static unsafe void Unlink(OpenHandle* handle)
    {
        unsafe
        {
            // SAFETY: under the lock, Link always names a live list slot.
            if (handle->Link != null)
            {
                *handle->Link = handle->Next;
                if (handle->Next != null)
                    handle->Next->Link = handle->Link;
                handle->Link = null;
            }
            handle->Next = null;
        }
    }

    static unsafe OpenHandle* Rent()
    {
        unsafe
        {
#if ZERO_TEST_HOOKS
            if (CatchTestHooks.FailRecordAllocation && CatchTestHooks.RecordsLeft-- <= 0)
                return null;
#endif
            // SAFETY: the spare list owns these records until removed.
            Lock();
            OpenHandle* handle = s_spare;
            if (handle != null)
                s_spare = handle->Next;
            Unlock();
            if (handle != null)
                return handle;
#if ZERO_TEST_HOOKS
            CatchTestHooks.RecordsMade++;
#endif
            return (OpenHandle*)calloc(1, (nuint)sizeof(OpenHandle));
        }
    }

    // A suspended state machine may move on .NET, and its previous stack
    // frame is gone. Use one spare record as a stable list head so Dispose
    // and Keep can still unlink even the first handle from another thread.
    // No record for an await with nothing open.
    internal static nint SuspendHandles()
    {
        unsafe
        {
            // SAFETY: the marks are still on this step's stack.
            CatchFrame* mark = CatchFrames.Innermost;
#if ZERO_SDK
            // A successful return would hand these scopes and callbacks
            // out to the step after its list was saved. Do it now, in the
            // same inside-out order, before detaching the step's list.
            while (mark != null && mark->Kind == CatchKind.Region)
            {
                HandOver(mark, keepCallbacks: true);
                mark = mark->Outer;
            }
#endif
            mark = Listing(mark);
            if (mark == null || mark->Handles == null)
                return 0;
            OpenHandle* head = Rent();
            if (head == null)
                Environment.FailFast("Catch.Run: out of memory saving handles across await");
            Lock();
            head->Next = (OpenHandle*)mark->Handles;
            mark->Handles = null;
            if (head->Next != null)
                head->Next->Link = &head->Next;
            Unlock();
            return (nint)head;
        }
    }

    static unsafe void ResumeHandles(OpenHandle* head)
    {
        unsafe
        {
            // SAFETY: this step consumes its predecessor's head exactly once.
            // No user code has run on the new mark yet.
            CatchFrame* mark = CatchFrames.Innermost;
            Lock();
            mark->Handles = head->Next;
            if (head->Next != null)
                head->Next->Link = (OpenHandle**)&mark->Handles;
            head->Next = s_spare;
            s_spare = head;
            Unlock();
        }
    }

    static void Lock()
    {
        while (Interlocked.CompareExchange(ref s_lock, 1, 0) != 0)
        {
            // another thread is changing a list
        }
    }

    static void Unlock() => Volatile.Write(ref s_lock, 0);

    // At the end of a step of an F# async or task, which goes on later: its
    // own `use` closes the dependency injection scopes it has open, not the
    // Catch.Run around this step. Files are still handed to that one.
    internal static void KeepScopes()
    {
#if !ZERO_DOTNET
        unsafe { if (s_keepScopes != null) s_keepScopes(); } // SAFETY: set by the first scope
#endif
    }

#if !ZERO_DOTNET
    static unsafe delegate*<void> s_keepScopes;

    static void UnlistScopes()
    {
        unsafe
        {
            // SAFETY: the innermost mark is the step's own Run's.
            CatchFrame* mark = CatchFrames.Innermost;
            if (mark == null)
                return;
            Lock();
            for (var handle = (OpenHandle*)mark->Handles; handle != null;)
            {
                OpenHandle* next = handle->Next;
                if (IsScope(handle))
                    Unlink(handle);
                handle = next;
            }
            Unlock();
        }
    }
#endif

    // Under the lock: no list has these any more, only their owners.
    static unsafe void ReleaseAll(OpenHandle* opened)
    {
        unsafe
        {
            // SAFETY: a list the caller has taken; records are never freed.
            while (opened != null)
            {
                OpenHandle* next = opened->Next;
                opened->Link = null;
                opened->Next = null;
                opened = next;
            }
        }
    }

    // The callback returned: what it opened and left open is the Catch.Run
    // around's to close now, if there is one. With none, the records stay
    // out of any list until their owners close.
    static unsafe void HandOver(CatchFrame* mark, bool keepCallbacks = false)
    {
        unsafe
        {
            // SAFETY: mark is the returned Run's, the outer mark is in a
            // frame still running, and the lists are changed under the lock.
            // (Only this thread adds to mark's list, so an empty one stays
            // empty: no need for the lock to see that.)
            if (mark->Handles == null)
                return;
            CatchFrame* outer = mark->Outer;
            CatchFrame* files = Listing(outer);
            Lock();
            if (!keepCallbacks && s_discard != null)
                s_discard(mark);
            OpenHandle* opened = (OpenHandle*)mark->Handles;
            mark->Handles = null;
            if (outer == null)
                ReleaseAll(opened);
            else
            {
                // In the order they are in, before what outer has. Callbacks
                // and scopes go to the next mark out, even an inner one:
                // what they use may be in a scope that ends with it.
                var place = (OpenHandle**)&outer->Handles;
                OpenHandle** filePlace = files != null ? (OpenHandle**)&files->Handles : null;
                while (opened != null)
                {
                    OpenHandle* next = opened->Next;
#if ZERO_SDK
                    bool file = outer != files && !opened->RegionOwned;
#else
                    bool file = outer != files && opened->Close != null && !opened->Deferred;
#endif
                    OpenHandle** link = file ? filePlace : place;
                    opened->Link = link;
                    if (link == null)
                    {
                        opened->Next = null; // no Catch.Run around: its owner's
                        opened = next;
                        continue;
                    }
                    opened->Next = *link;
                    if (opened->Next != null)
                        opened->Next->Link = &opened->Next;
                    *link = opened;
                    if (file)
                        filePlace = &opened->Next;
                    else
                        place = &opened->Next;
                    opened = next;
                }
            }
            Unlock();
        }
    }

#if !ZERO_DOTNET
    // Only TrackTemporary records have a null Close. They may need to
    // replace the exception before releasing its backing storage.
    static unsafe delegate*<nint, Exception?, CatchFrame*, Exception?> s_closeTemporary;

    // Set by the first ClosesScope.
    static unsafe delegate*<CatchFrame*, void> s_closeScopes;
    static unsafe delegate*<Arena, Exception, Exception> s_promoteFromScope;

    // Closes the scopes' services, newest first, and what Catch.Defer
    // registered after a scope before that scope: it may use a service. All
    // files stay open meanwhile: a service's Dispose writes to its own and
    // closes it, as on .NET. CloseAll does the rest.
    //
    // The scopes are taken before any of them closes: one that another's
    // service disposes then leaves its memory to CloseAll, which still has
    // to copy the exception out of it.
    static unsafe void CloseScopes(CatchFrame* mark)
    {
        unsafe
        {
            // SAFETY: as in CloseAll. A record without Close holds a
            // TemporaryCleanup, whose memory CloseTaken frees.
            Lock();
            for (OpenHandle* handle = (OpenHandle*)mark->Handles; handle != null; handle = handle->Next)
                if (IsScope(handle))
                {
                    handle->Uses++;
                    handle->Taken = true;
                }
            Unlock();
            while (true)
            {
                nint close = 0;
                OpenHandle* next = null; // the newest callback or scope
                Lock();
                OpenHandle* scope = (OpenHandle*)mark->Handles;
                for (; scope != null && !IsScope(scope); scope = scope->Next)
                    if (scope->Deferred && next == null)
                        next = scope;
                if (scope != null && next != null)
                {
                    Unlink(next);
                    Take(next);
                }
                else if (scope != null)
                {
                    var cleanup = (TemporaryCleanup*)scope->Value;
                    close = cleanup->Before;
                    cleanup->Before = 0;
                }
                Unlock();
                if (scope == null)
                    return;
                if (next != null)
                    CloseTaken(mark, next);
                else
                    RunCleanup(mark, Unsafe.As<nint, Action>(ref close));
            }
        }
    }

#if ZERO_SDK
    // An exceptional finally can dispose a service scope before the
    // receiving Run sees the throw. Give callbacks registered after
    // that scope the same ordering they have in CloseScopes.
    internal static void RollBackScope(Ticket ticket)
    {
        unsafe
        {
            // SAFETY: these marks belong to this stack. The ticket
            // generation and membership are checked under the list lock.
            if (ticket.Handle == null) return;
            CatchFrame* cleanup = CatchFrames.Innermost;
            while (cleanup != null && cleanup->Kind == CatchKind.Region && cleanup->Leaving == null)
                cleanup = cleanup->Outer;
            if (cleanup == null || cleanup->Kind != CatchKind.Region) return;
            for (var mark = cleanup->Outer; mark != null; mark = mark->Outer)
            {
                while (true)
                {
                    Lock();
                    OpenHandle* next = null;
                    var item = (OpenHandle*)mark->Handles;
                    for (; item != null && item != ticket.Handle; item = item->Next)
                    {
                        // A newer scope owns the callbacks above its ticket.
                        if (IsScope(item)) next = null;
                        else if (item->Deferred && next == null) next = item;
                    }
                    if (item == null || item->Uses != ticket.Uses || next == null)
                    {
                        Unlock();
                        if (item != null) return;
                        break;
                    }
                    Unlink(next);
                    Take(next);
                    Unlock();
                    CloseTaken(cleanup, next);
                }
            }
        }
    }
#endif

    // From a scope's close, run by CloseScopes: somebody else frees the
    // scope's memory later. The exception must be out of it by now.
    internal static void MemoryKept(Ticket ticket)
    {
        unsafe
        {
            // SAFETY: CloseScopes still has the record.
            Lock();
            ticket.Handle->Value = 0;
            Unlock();
        }
    }

    // Whose services aren't closed yet.
    static unsafe bool IsScope(OpenHandle* handle)
    {
        unsafe
        {
            // SAFETY: a listed record, whose memory is still there.
            return handle->Close == null && handle->Value != 0 && ((TemporaryCleanup*)handle->Value)->Before != 0;
        }
    }
#endif

    // Something threw: close what's still open, newest first. The records
    // are taken under the lock (their tickets stop matching there, so an
    // owner closing at the same moment leaves its handle to this), and the
    // handles closed outside it.
    static unsafe void CloseAll(CatchFrame* mark)
    {
        unsafe
        {
            // SAFETY: mark is the Run's that caught; each record holds an
            // open handle and its own closing function, and once taken is
            // only this function's.
            if (mark->Handles == null)
                return;
#if !ZERO_DOTNET
            if (s_closeScopes != null)
                s_closeScopes(mark);
#endif
            Lock();
            OpenHandle* taken = (OpenHandle*)mark->Handles;
            mark->Handles = null;
            Take(taken);
            Unlock();
#if ZERO_TEST_HOOKS
            if (System.Net.Sockets.SocketTestHooks.AfterTake != null)
                unsafe { System.Net.Sockets.SocketTestHooks.AfterTake(); } // SAFETY: a test's static method
#endif
            CloseTaken(mark, taken);
        }
    }

    // Under the lock: off their owners' hands.
    static unsafe void Take(OpenHandle* handle)
    {
        unsafe
        {
            // SAFETY: a list no longer reachable from its mark.
            for (; handle != null; handle = handle->Next)
            {
                handle->Link = null;
                handle->Uses++;
                handle->Taken = true;
            }
        }
    }

    static unsafe void CloseTaken(CatchFrame* mark, OpenHandle* taken)
    {
        unsafe
        {
            // SAFETY: as in CloseAll.
            while (taken != null)
            {
                OpenHandle* next = taken->Next;
                Lock();
                // In use on another thread: the last operation closes it.
                bool busy = taken->Busy > 0;
                if (busy)
                {
                    taken->CloseLater = true;
                    // Under the lock, before any DoneUsing can close it.
                    if (taken->Wake != null)
                        taken->Wake(taken->Value);
                }
                Unlock();
                if (!busy)
                {
#if !ZERO_DOTNET
                    if (taken->Close == null)
                    {
                        if (taken->Value != 0)
                            mark->Exception = s_closeTemporary(taken->Value, mark->Exception, mark);
                    }
                    else
#endif
                    if (taken->Deferred)
                        s_runDeferred(mark, taken->Value);
                    else
                        taken->Close(taken->Value);
                    Lock();
                    taken->Next = s_spare;
                    s_spare = taken;
                    Unlock();
                }
                taken = next;
            }
        }
    }
}
