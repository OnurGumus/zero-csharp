// Fibers on real .NET. Zero mode switches stacks (zerocore/native's
// ZeroFiberSwitch and ZeroFiberInit); under real .NET's GC that can't be done:
// it walks each thread's stack, and wouldn't find a fiber's. So here each
// fiber is a thread, and they take turns: a switch wakes the next one and
// waits. Only one runs at a time, in the order lib/Fibers.cs's scheduler
// chooses, as in zero mode, and everything above these functions (the
// scheduler, Channel, Pipe, Sleep) is lib/'s own code, unchanged.
//
// What differs: a switch costs a thread handoff (microseconds, not
// nanoseconds), a fiber's stack is a thread's (the size Spawn was given is
// only a minimum, and the guard page and overflow check of lib/Fibers.cs
// watch memory nothing uses), and a fiber that blocks in the system (a
// BCL socket's Receive, Thread.Sleep) blocks them all: the BCL doesn't know
// to switch. Waits inside .NET itself do switch: a lock another fiber holds,
// SemaphoreSlim.Wait, Task.Wait, a wait handle (see ZeroContext in Async.cs).
using System;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Threading;

public static partial class Fiber
{
    // A thread's turn. lib/Fibers.cs keeps a GC handle to it where zero mode
    // keeps a saved stack pointer.
    sealed class Turn
    {
        // Spins a little before sleeping: fibers that pass the turn back and
        // forth find each other still awake, which is 50 times faster.
        readonly ManualResetEventSlim _go = new ManualResetEventSlim(false, spinCount: 400);
        public void Give() => _go.Set();
        public void Wait()
        {
            t_waitingForTurn = true;
            _go.Wait();
            t_waitingForTurn = false;
            _go.Reset();
        }
        public nint Handle;
        public Carried Carried;
        public bool IsFiber;
    }

    // What zero mode's fibers share because they are one thread: the
    // thread-local values of lib/ (Arena.Scratch's, behind a pthread key, and
    // where objects go). lib/Fibers.cs swaps each fiber's in and out of them
    // around a switch, so they travel with the turn: the thread giving it up
    // leaves them here, and the one taking it picks them up.
    sealed class Carried
    {
        public readonly int OwnerId = Environment.CurrentManagedThreadId;
        public readonly nint[] Values = new nint[Platform.MaxKeys + 2];
        public object[] Objects; // lib/'s [ThreadStatic] fields (ThreadStatics)
        public long[] Numbers;

#if ZERO_DOTNET_BCL
        // Async methods' continuations waiting to run on these threads, and
        // the context that brings them here (Async.cs).
        public readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback, object)> Posted = new();
        public readonly AutoResetEvent Signal = new AutoResetEvent(false);
        public volatile bool EverPosted;
        public ZeroContext Context;
#endif
    }

    [ThreadStatic] static Turn t_turn;
    [ThreadStatic] static bool t_waitingForTurn;

    static Turn Mine
    {
        get
        {
            Turn turn = t_turn;
            if (turn == null)
            {
                turn = new Turn { Carried = new Carried() };
                turn.Handle = GCHandle.ToIntPtr(GCHandle.Alloc(turn));
                t_turn = turn;
#if ZERO_DOTNET_BCL
                turn.Carried.Context = new ZeroContext(turn.Carried);
                if (SynchronizationContext.Current == null)
        #if ZERO_DOTNET_BCL
            SynchronizationContext.SetSynchronizationContext(turn.Carried.Context);
#endif
#endif
            }
            return turn;
        }
    }

    static Turn TurnOf(nint handle)
    {
        unsafe { return (Turn)GCHandle.FromIntPtr(handle).Target; } // SAFETY: a handle Mine or ZeroFiberInit made
    }

    static unsafe void* ZeroFiberInit(void* top, void* bottom, delegate*<void*, void> entry, void* argument, bool inherit)
    {
        Turn turn = new Turn { Carried = Mine.Carried, IsFiber = true };
        turn.Handle = GCHandle.ToIntPtr(GCHandle.Alloc(turn));
        nint entryAddress = (nint)entry, argumentAddress = (nint)argument, scheduler = (nint)t_scheduler;
        var thread = new Thread(() =>
        {
            t_turn = turn;
#if ZERO_DOTNET_BCL
            SynchronizationContext.SetSynchronizationContext(turn.Carried.Context);
#endif
            unsafe { t_scheduler = (Scheduler*)scheduler; } // SAFETY: the spawning thread's, which outlives its fibers
            turn.Wait();
            TakeCarried(turn.Carried);
            unsafe { ((delegate*<void*, void>)entryAddress)((void*)argumentAddress); } // SAFETY: lib/Fibers.cs's Entry and its record
        });
        thread.IsBackground = true; // a program may end with fibers still waiting
        thread.Name = "fiber";
        if (inherit)
            thread.Start();
        else
            thread.UnsafeStart();
        return (void*)turn.Handle;
    }

    static unsafe void ZeroFiberSwitch(void** save, void* resume)
    {
        Turn mine = Mine;
        unsafe { *save = (void*)mine.Handle; } // SAFETY: the caller's field for this fiber's (or Run's) saved stack
        LeaveCarried(mine.Carried);
        TurnOf((nint)resume).Give();
        mine.Wait();
        TakeCarried(mine.Carried);
    }

    // A fiber's last switch: its thread hands the turn on and ends.
    static unsafe void ZeroFiberEnd(void* resume)
    {
        Turn mine = Mine;
        LeaveCarried(mine.Carried);
        unsafe { GCHandle.FromIntPtr(mine.Handle).Free(); } // SAFETY: made by ZeroFiberInit, and not used again
        TurnOf((nint)resume).Give();
    }

    // The thread zero mode would be: what a fiber's thread and the thread
    // that runs it have in common, for lib/'s "is this the thread that made
    // it" checks (a lock's owner, a TaskCompletionSource's).
    // Merely asking for an identity must not allocate a scheduler or
    // initialize a turn. All fibers carry the original thread's ID.
    internal static nint ThreadIdentity => t_turn?.Carried.OwnerId ?? Environment.CurrentManagedThreadId;

    // lib/'s [ThreadStatic] fields: in zero mode the fibers of a thread share
    // them, being that thread (the scheduler's state, the queue of
    // continuations in lib/Tasks.cs, the timers due). Here they travel with
    // the turn like the pthread keys' values: Save copies them all out of the
    // thread giving the turn up, Restore into the thread taking it. Not this
    // file's own (each thread's turn), nor the marks of Catch.Run, which each
    // fiber has for itself in zero mode too. The code is written when
    // compiling, by sdk/ZeroCSharp.ThreadStatics, not made at run time:
    // NativeAOT, and any project that sets PublishAot, can't make code then.
    static partial class ThreadStatics
    {
        public static partial int Count { get; }
        public static partial void Save(object[] objects, long[] numbers);
        public static partial void Restore(object[] objects, long[] numbers);
    }

    static void LeaveCarried(Carried carried)
    {
        ThreadStatics.Save(carried.Objects ??= new object[ThreadStatics.Count], carried.Numbers ??= new long[ThreadStatics.Count]);
        nint[] values = carried.Values;
        int keys = Platform.KeyCount;
        unsafe
        {
            // SAFETY: keys Platform made. Cleared here, so that this thread's
            // end doesn't run a key's destructor on what the others still use.
            for (int i = 0; i < keys; i++)
            {
                values[i] = (nint)Platform.pthread_getspecific(Platform.Key(i));
                Platform.pthread_setspecific(Platform.Key(i), null);
            }
            ObjectAllocator.Get(out var allocate, out void* context);
            values[Platform.MaxKeys] = (nint)allocate;
            values[Platform.MaxKeys + 1] = (nint)context;
        }
    }

    static void TakeCarried(Carried carried)
    {
        ThreadStatics.Restore(carried.Objects, carried.Numbers);
        nint[] values = carried.Values;
        int keys = Platform.KeyCount;
        unsafe
        {
            // SAFETY: what LeaveCarried read on the thread that had the turn.
            for (int i = 0; i < keys; i++)
                Platform.pthread_setspecific(Platform.Key(i), (void*)values[i]);
            ObjectAllocator.Set((delegate*<void*, nuint, void*>)values[Platform.MaxKeys], (void*)values[Platform.MaxKeys + 1]);
        }
    }

    // The body and state of a fiber, which zero mode keeps in the fiber's
    // own memory (see Record.Body in lib/Fibers.cs).
    sealed class Start<TState>(Action<TState> body, TState state)
    {
        public readonly Action<TState> Body = body;
        public readonly TState State = state;
    }

    // An async operation's record for the scheduler's list (lib/SocketsAsync.cs
    // and the like keep theirs inside the object in zero mode): native
    // memory, which doesn't move.
    internal static nint NewRecord()
    {
        unsafe { return (nint)NativeMemory.AllocZeroed((nuint)sizeof(Record)); } // SAFETY: freed by FreeRecord
    }

    internal static void FreeRecord(nint memory)
    {
        unsafe
        {
            // SAFETY: from NewRecord, and off every list.
            Record* record = (Record*)memory;
            record->Body = null;
            record->Run = null;
            NativeMemory.Free(record);
        }
    }

    internal static object Held(nint handle)
    {
        if (handle == 0)
            return null;
        unsafe { return GCHandle.FromIntPtr(handle).Target; } // SAFETY: a handle Hold made
    }

    internal static void Hold(ref nint handle, object value)
    {
        if (handle != 0)
        {
            unsafe { GCHandle.FromIntPtr(handle).Free(); } // SAFETY: a handle Hold made, freed once
            handle = 0;
        }
        if (value != null)
            handle = GCHandle.ToIntPtr(GCHandle.Alloc(value));
    }
}
