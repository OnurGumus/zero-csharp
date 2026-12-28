// Fibers: green threads. Many fibers share one system thread, each with its
// own stack, and take turns: a fiber runs until it yields, sleeps, waits on a
// channel or ends, and then the next one in line runs.
//
//   Fiber.Spawn(channel, static ch => { for (int i = 0; i < 3; i++) ch.Send(i); ch.Close(); });
//   Fiber.Spawn(channel, static ch => { while (ch.Receive(out int i)) Out.Line(i); });
//   Fiber.Run(); // returns when every fiber has ended
//
// Switching is cooperative, so fibers need no locks among themselves: nothing
// else runs between two of a fiber's yields. A fiber that never yields keeps
// the others waiting.
//
// Each fiber's stack comes from the C library, with a guard page at its
// bottom, so a fiber that overflows its stack stops the program with a
// segmentation fault instead of overwriting memory. Spawn takes the size.
// The stack's lowest bytes also hold a pattern that Run checks each time the
// fiber switches back: it stops the program, naming the fiber, if the
// pattern has changed. That catches an overflow where there's no guard page
// (UEFI), and a frame big enough to jump over the guard page elsewhere.
// A switch saves and restores the registers a function must keep (the
// assembly in zerocore/native) and costs a few nanoseconds; there's no
// garbage collector to tell about the stacks.
//
// The scheduler belongs to the system thread that calls Run: fibers spawned
// on a thread run on it. Each fiber has its own ObjectAllocator setting
// (AllocateObjectsHere), starting with calloc: a scope opened in one fiber
// doesn't send another's objects to its arena.
//
// Each fiber also has its own Arena.Scratch arena, made on its first Scratch
// call and destroyed when it ends, so a fiber can wait inside Scratch.
//
// A fiber can also wait on a socket (lib/Sockets.cs): when no fiber is ready
// to run, Run waits in poll(2) until a socket is, or the earliest sleeper's
// time comes, and while fibers are busy it looks, without waiting, every 64
// switches.
//
// Rules:
// - Yield, Sleep, Send and Receive (and a Pipe's Read and Write) block only
//   inside a fiber. Outside one (in Main, before or after Run), Yield
//   returns at once, Sleep sleeps the thread, and a call that would wait
//   stops the program.
// - When every fiber left is waiting on a channel or a pipe, none can ever run again:
//   Run stops the program with a message saying so.
// - Linux (x64, arm64), macOS (arm64), Windows (x64), UEFI (x64, arm64) and
//   Cortex-M microcontrollers. UEFI and microcontrollers have no guard page:
//   an overflow is only noticed when the fiber next switches back, by the
//   pattern check, and one that goes past the (unprotected) guard page may
//   already have overwritten other memory. The Pico 2's Cortex-M33 stops the
//   machine stack in hardware (arm/runtime.c).

#nullable enable annotations
using System;
using System.Diagnostics.Contracts;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.Mos;

/// <summary>Green threads: functions that take turns on one system thread, each on its own stack.</summary>
public static partial class Fiber
{
#if !ZERO_DOTNET // real .NET: threads that take turns (dotnet/ZeroCompat/Fibers.cs)
    [DllImport("*"), SuppressGCTransition]
    static unsafe extern void ZeroFiberSwitch(void** save, void* resume);

    [DllImport("*"), SuppressGCTransition]
    static unsafe extern void* ZeroFiberInit(void* top, void* bottom, delegate*<void*, void> entry, void* argument);
#endif

    [DllImport("libc")] static unsafe extern void* malloc(nuint size);
    [DllImport("libc")] static unsafe extern void free(void* memory);
    [DllImport("libc")] static unsafe extern void* calloc(nuint count, nuint size);
    [DllImport("libc")] static unsafe extern int mprotect(void* address, nuint length, int protection);
    [DllImport("libc")] static safe extern int getpagesize();
    [DllImport("libc")] static safe extern int usleep(uint microseconds);

    // mprotect's flags, the same on Linux and macOS. Windows and UEFI have no
    // mprotect: win/runtime.c's calls VirtualProtect, efi/runtime.c's does
    // nothing (the firmware's memory has no guard pages), and so do DOS's
    // and a microcontroller's.
    const int ProtectNone = 0, ProtectReadWrite = 3;

    // The pattern at the bottom of every fiber's stack, in this many words.
    const ulong Canary = 0x5AFE_57AC_CAFE_F1BE;
    const int CanaryWords = 8;

    // A machine without guard pages reports pages smaller than 4 KB: the
    // memory Spawn reserves below each stack, and a hint of how much RAM
    // there is. 256 bytes: a C64 (c64/runtime.c); 1 KB: a microcontroller
    // (arm/runtime.c); 2 KB: DOS (dos/runtime.c), a few MB.
    static bool SmallMachine => getpagesize() < 4096;

    /// <summary>
    /// Debugging aid, 0 (off) by default: a fiber that runs longer than this
    /// many milliseconds without yielding stops the program, saying which
    /// fiber and for how long. Fibers take turns on one thread, so a fiber
    /// that doesn't yield (a blocking C function, a read
    /// that isn't async, or a long computation) makes every other fiber,
    /// timer and socket on its thread wait. An async method counts from one
    /// await to the next. It catches a turn that ends: a fiber that never
    /// yields at all keeps its thread for good, and the check with it. Not on
    /// the Commodore 64, where it stays 0: there the 8 bytes of the setting
    /// alone would come out of every fiber program's heap.
    /// <code>
    /// Fiber.WatchdogMilliseconds = 100; // first thing in Main, while testing
    /// </code>
    /// </summary>
    public static int WatchdogMilliseconds
    {
        get => Watching ? (int)(Watchdog.s_nanos / 1_000_000) : 0;
        set
        {
            if (!Mos6502.IsSupported)
                Watchdog.s_nanos = value <= 0 ? 0 : value * 1_000_000L;
        }
    }

    // Whether turns are timed. Mos6502.IsSupported is a constant, so on the
    // C64 the checks and the setting leave the program: a static is data
    // before the heap, and SmallScratch's heap there has no 8 bytes to
    // spare. (Not sizeof(nuint): the C64 build compiles for wasm32, where it
    // is 4, and becomes 16-bit only after.)
    // Inlined, so that where nothing sets WatchdogMilliseconds the test
    // folds to false in the caller (ILC knows a static nothing writes), and
    // the checks, CheckTurn and the number printing it needs leave the
    // program: about 1 KB on a microcontroller. A call would keep them.
    internal static bool Watching
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => !Mos6502.IsSupported && Watchdog.s_nanos != 0;
    }

    // A class of its own: ILC lays out all of a type's statics once any is
    // used, so in Fiber this would stay even where nothing reads it.
    static class Watchdog
    {
#if ZERO_FIBER_WATCHDOG
        // Built with ZERO_FIBER_WATCHDOG=1 (build.sh): 200 ms from the start.
        internal static long s_nanos = 200 * 1_000_000L;
#else
        internal static long s_nanos;
#endif
    }

    // After a turn that began at `start` (Clock.Monotonic): stops the
    // program if it was longer than WatchdogMilliseconds. id: the fiber's,
    // or -1 for an async method's step (lib/Tasks.cs, Dispatch).
    internal static void CheckTurn(long start, int id)
    {
        long took = Clock.Monotonic - start;
        if (took <= Watchdog.s_nanos)
            return;
        if (id < 0)
            Out.Write("An async method");
        else
        {
            Out.Write("Fiber ");
            Out.Write(id);
        }
        Out.Write(" ran for ");
        Out.Write(took / 1_000_000);
        Out.Write(" ms without yielding (Fiber.WatchdogMilliseconds is ");
        Out.Write(Watchdog.s_nanos / 1_000_000);
        Out.Line(")");
        Environment.FailFast("Fiber.WatchdogMilliseconds: a fiber kept its thread too long. A blocking C call, a synchronous read or a long computation in a fiber makes every other fiber, timer and socket on the thread wait.");
    }

    /// <summary>
    /// The stack size Spawn gives a fiber unless told otherwise: 256 KB, or
    /// 32 KB on DOS, 4 KB on a microcontroller and 2 KB on a C64.
    /// </summary>
    public static int DefaultStackSize => getpagesize() switch
    {
        <= 256 => 2 * 1024,
        <= 1024 => 4 * 1024,
        < 4096 => 32 * 1024,
        _ => 256 * 1024,
    };

    /// <summary>
    /// The smallest stack Spawn gives a fiber, whatever it's asked for: 16 KB,
    /// or 4 KB on DOS, 1 KB on a microcontroller and 512 bytes on a C64.
    /// </summary>
    public static int MinStackSize => getpagesize() switch
    {
        <= 256 => 512,
        <= 1024 => 1024,
        < 4096 => 4 * 1024,
        _ => 16 * 1024,
    };

    // One fiber. It lives at the top of its own stack's memory, followed by
    // the state Spawn was given:
    //   [guard page][stack, growing down ...][Record][state]
    internal struct Record
    {
        public void* StackPointer;  // while switched out
        public byte* Memory;        // what malloc gave
        public byte* Guard;         // the guard page, the first whole page in it
        public ulong* Bottom;       // the stack's lowest bytes, just above the guard page: the pattern
        public nuint GuardSize;
        public Record* Next;        // in the one list it is on (Where)
        public long WakeAt;         // Clock.Monotonic, while sleeping; while waiting on input or
                                    // output, when that times out (0: never)
#if ZERO_DOTNET
        // This record is in malloc'd memory, where real .NET's GC neither
        // sees a reference nor updates it when the object moves: GC handles.
        nint _run, _body;
        public Runner? Run { get => (Runner?)Held(_run); set => Hold(ref _run, value); }
        public object? Body { get => Held(_body); set => Hold(ref _body, value); }
#else
        public Runner? Run;          // Runner<TState>.Instance
        public object? Body;         // the Action<TState>
#endif
        public void* State;         // where the TState is
        public delegate*<void*, nuint, void*> Allocate; // its ObjectAllocator setting
        public void* AllocateContext;
        public void* Scratch;       // its Arena.Scratch state, while switched out
        public void* Catch;         // its innermost Catch.Run, while switched out
        public void* Claims;        // its held DebugChecks claims (Arena.SwapClaims), while switched out
        public void* Format;        // its F# printf buffer, while switched out
#if !ZERO_DOTNET
        public nint Flow;           // async locals, owned while switched out
        public nint ConstructorWait; // the static constructor this fiber is waiting for
#endif
        public int Id;
        public bool Done;
        public bool Woken;          // by a channel, as opposed to closed
        public Place Where;         // the list it is on, kept only where ListsChecked
#if !ZERO_DOTNET
        public bool GuardHeap;      // this fiber's Arena.GuardHeapAllocations scope
#endif
        public void* Slot;          // while waiting on a channel: the T to send, or to receive into
        public int Fd;              // while waiting on input or output (WaitForIO): what for,
        public short Events;        // as poll(2) takes it,
        public short Revents;       // and what poll said
    }

    // The lists a record can be on, each linked through Record.Next. So a
    // record is on one at a time: putting it on a second, or on the same one
    // twice, overwrites Next, and the fibers behind it are lost or run while
    // they should wait. None: running, or not waiting for anything.
    internal enum Place : byte { None, RunQueue, Sleepers, IoWaiters, IoReady, Channel, Pipe, Task }

    // Whether Joins and Leaves check that. In the SDK's Debug builds
    // (Zero.DebugChecks), ZERO_GUARDS=1, and the guard-page and test-hook
    // builds of build.sh. Elsewhere a constant false: nothing is linked, and
    // Where takes a byte of padding. Set by the build alone, since a record
    // already on a list when checking began would have no Where.
    static bool ListsChecked =>
#if ZERO_GUARD_PAGES || ZERO_TEST_HOOKS
        true;
#else
        Arena.DebugChecksFromBuild;
#endif

    // Called by the code that links f into a list, or unlinks it from one.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Joins(Record* f, Place list)
    {
        if (ListsChecked)
            Move(f, Place.None, list);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Leaves(Record* f, Place list)
    {
        if (ListsChecked)
            Move(f, list, Place.None);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Move(Record* f, Place from, Place to)
    {
        unsafe
        {
            // SAFETY: a record its caller is linking or unlinking.
            if (f->Where != from)
                WrongList(f, to != Place.None ? " was put on " : " was taken off ", to != Place.None ? to : from);
            f->Where = to;
        }
    }

    // Stops the program: a mistake in lib/, not in the program. All the text
    // is made here, in a method that doesn't return: scripts/no-alloc would
    // count it against every method that moves a fiber, and warn SDK users
    // about Timer.Stop in a handler (ZERO027).
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void WrongList(Record* f, string what, Place list = Place.None)
    {
        int id;
        Place at;
        unsafe
        {
            // SAFETY: as in Move.
            id = f->Id;
            at = f->Where;
        }
        Span<char> digits = stackalloc char[Fmt.MaxChars]; // int.ToString reads the culture
        string text = "Fiber: " + (id == 0 ? "an async operation" : "fiber " + new string(digits.Slice(0, Fmt.Int(id, digits)))) + what;
        if (list != Place.None)
            text += Name(list);
        if (list != Place.None || at != Place.None)
            text += " while on " + Name(at);
        Environment.FailFast(text + " (a mistake in the library's scheduler: please report it)");
    }

    static string Name(Place list) => list switch
    {
        Place.RunQueue => "the run queue",
        Place.Sleepers => "the list of sleepers",
        Place.IoWaiters => "the list waiting for input or output",
        Place.IoReady => "the list whose input or output is ready",
        Place.Channel => "a channel's waiters",
        Place.Pipe => "a pipe's waiters",
        Place.Task => "a task's waiters",
        _ => "no list",
    };

    // Someone waiting on input or output without a fiber: an async socket
    // operation (lib/Sockets.cs). Its record (from malloc, not a fiber's)
    // goes on the same list as the fibers waiting in WaitForIO, with Body
    // this object and Run null; when poll says the socket is ready, PollIO
    // calls Ready instead of waking a fiber.
    internal abstract class IoWaiter
    {
        internal abstract void Ready(short revents);
    }

    // One per system thread that runs fibers.
    struct Scheduler
    {
        public Record* Current;     // null: the thread's own stack (in Run, or outside it)
        public void* MainStack;     // Run's stack pointer, while a fiber runs
        public Record* RunHead, RunTail;
        public Record* Sleepers;    // in WakeAt order
        public int Live;            // spawned and not yet ended
        public int Waiting;         // on a channel
        public int NextId;
        public long Switches;
        public Record* IoWaiters;   // waiting on input or output (WaitForIO), newest first
        public int IoWaiting;
        public void* PollFds;       // the array PollIO hands poll(2), from malloc
        public int PollCapacity;    // in entries
        public int AsyncWaiting;    // async operations among the IoWaiters, counted in Live too
    }

    // The first socket or worker pipe wait installs poll(2). A program
    // that only uses fibers doesn't need to link it. Each pollfd holds
    // { int fd; short events; short revents; }.
    internal static delegate*<void*, nuint, int, int> Poll;

    // revents uses the low bits only. Save a failed poll's errno in the
    // record itself, since other fibers can change errno before it resumes.
    // Only EINTR has no result. Fall back to EIO for an invalid errno.
    [NoAlloc, NoThrow]
    internal static short PollFailure(int error)
    {
        Contract.Ensures(error == 4 ? Contract.Result<short>() == 0 :
            Contract.Result<short>() < 0);
        Contract.Ensures(error < 1 || error > 32767 || error == 4 ||
            Contract.Result<short>() == -error);
        if (error == 4) return 0;
        return error is > 0 and <= 32767 ? (short)-error : (short)-5;
    }

    // A worker still owns the job's buffers until it signals completion.
    // Reading a blocking pipe or releasing those buffers would be unsafe.
    internal static void CheckCompletionPipe(short revents)
    {
        if (revents < 0)
            Environment.FailFast("Fiber.Run: poll failed on a worker completion pipe");
    }

    // PollIO, set by the first WaitForIO. Run calls it through this pointer,
    // so a program that never waits on input or output doesn't carry its
    // code (1.3 KB on a C64).
    static delegate*<Scheduler*, bool, void> s_pollIO;

    // Installed only on threads with an inbox. Like Poll, keep the
    // implementation out of programs that never use it.
    [ThreadStatic] internal static delegate*<bool, bool> TryInbox;

    [ThreadStatic] static Scheduler* t_scheduler;

    // The fiber that runs async methods' continuations on this thread
    // (lib/Tasks.cs), if any. A fiber that waits (Park, Sleep, WaitForIO)
    // gives the role up, keeping the continuation it was running, and Tasks
    // starts another dispatcher for the continuations queued or due
    // meanwhile.
    [ThreadStatic] internal static Record* t_dispatcher;

    // What Tasks does when the dispatcher gives the role up: set by the
    // dispatcher itself, so programs without async methods link none of it.
    internal static delegate*<void> s_dispatcherLeft;

    // Yield, set by Spawn: code that may run in a fiber, or not (lock, in
    // lib/Monitor.cs), yields through this, so a program that never spawns
    // a fiber, and so is never in one, doesn't link the stack switch
    // (WebAssembly has none).
    internal static delegate*<void> s_yield;

#if !ZERO_DOTNET
    static nint* ConstructorWaitSlot()
    {
        unsafe
        {
            Scheduler* scheduler = t_scheduler;
            Record* current = scheduler == null ? null : scheduler->Current;
            return current == null ? null : &current->ConstructorWait;
        }
    }

    static void WaitForInitialization()
    {
        // A continuation waiting here mustn't monopolize the dispatcher.
        unsafe { LeaveDispatcher(t_scheduler->Current); }
        Yield();
    }

    // For a Lazy<T> or a static constructor that another fiber is still
    // making: what zerocore asks (see FiberExecution).
    sealed class InitializationHooks : System.Runtime.FiberExecution.Hooks
    {
        internal static readonly InitializationHooks Instance = new InitializationHooks();

        internal override unsafe nint* Current() => ConstructorWaitSlot();
        internal override void Wait() => WaitForInitialization();
    }
#endif

    // A microcontroller's interrupt mask, kept by each stack across a switch
    // (zerocore's FiberExecution); nothing elsewhere.
#if ZERO_DOTNET
    static uint HoldInterrupts() => 0;
    static void ReleaseInterrupts(uint mask) { }
    static void StartInterrupts() { }
#else
    static uint HoldInterrupts() => System.Runtime.FiberExecution.HoldInterrupts();
    static void ReleaseInterrupts(uint mask) => System.Runtime.FiberExecution.ReleaseInterrupts(mask);
    static void StartInterrupts() => System.Runtime.FiberExecution.StartInterrupts();
#endif

    static void LeaveDispatcher(Record* current)
    {
        if (current != t_dispatcher)
            return;
        t_dispatcher = null;
        unsafe
        {
            // SAFETY: set before t_dispatcher ever was, to a static method.
            s_dispatcherLeft();
        }
    }

    static Scheduler* This
    {
        [AllocatesOnce] // one per thread, kept in t_scheduler
        get
        {
            Scheduler* s = t_scheduler;
            if (s == null)
            {
                unsafe
                {
                    // SAFETY: calloc'd and kept for the thread's lifetime.
                    s = (Scheduler*)calloc(1, (nuint)sizeof(Scheduler));
                }
                t_scheduler = s;
            }
            return s;
        }
    }

    /// <summary>
    /// Starts <paramref name="body"/>(<paramref name="state"/>) as a fiber. It
    /// runs once Run is called (or, from a fiber, when that fiber next yields).
    /// Pass what the fiber needs as <paramref name="state"/> and use a static
    /// lambda: Spawn copies the state onto the fiber's stack and allocates
    /// nothing else. <paramref name="stackSize"/> 0 means DefaultStackSize.
    /// The fiber inherits the caller's async locals, including its current
    /// cultures. Its allocator and scratch arena are independent.
    /// Returns the fiber's id, from 1.
    /// </summary>
    // Spawn, Yield, Sleep and Park aren't inlined: a call costs little next
    // to what they do, and one copy of each keeps a small machine's program
    // smaller.
    public static int Spawn<TState>(TState state, Action<TState> body, int stackSize = 0)
        => StartFiber(state, body, stackSize, true);

    // Shared dispatcher and timer fibers must not retain their first user's
    // context for the lifetime of unrelated waits.
    internal static int SpawnDetached<TState>(TState state, Action<TState> body, int stackSize = 0)
        => StartFiber(state, body, stackSize, false);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int StartFiber<TState>(TState state, Action<TState> body, int stackSize, bool inherit)
    {
        Scheduler* s = This;
        unsafe
        {
            s_yield = &Yield;
#if !ZERO_DOTNET
            System.Runtime.FiberExecution.Install(InitializationHooks.Instance);
#endif
            // SAFETY: the memory holds the record and the state at its top and
            // the stack below them; it's freed only once the fiber has ended
            // and the scheduler is back on its own stack.
            nuint page = (nuint)getpagesize();
            nuint stateSize = ((nuint)sizeof(TState) + 15) & ~(nuint)15;
            nuint recordSize = ((nuint)sizeof(Record) + 15) & ~(nuint)15;
            if (stackSize == 0)
                stackSize = DefaultStackSize;
            nuint stack = ((nuint)Math.Max(stackSize, MinStackSize) + page - 1) & ~(page - 1);
            // A page more than needed, so the guard page can start on a page
            // boundary (posix_memalign would do it, but Windows hasn't one).
            // A microcontroller has nothing to protect a page with, so its
            // guard needs no aligning, and its RAM no page to spare.
            nuint slack = SmallMachine ? 0 : page;
            byte* memory = (byte*)malloc(slack + page + stack + recordSize + stateSize);
            if (memory == null)
                Environment.FailFast("Fiber.Spawn: out of memory");
            byte* guard = SmallMachine ? memory : (byte*)(((nuint)memory + page - 1) & ~(page - 1));
            if (mprotect(guard, page, ProtectNone) != 0)
                Environment.FailFast("Fiber.Spawn: can't make the guard page");

            byte* top = guard + page + stack;
            Record* f = (Record*)top;
            *f = default;
            f->Memory = memory;
            f->Guard = guard;
            f->GuardSize = page;
            f->State = top + recordSize;
#if ZERO_DOTNET
            // The state may hold references too: kept in an object, with the body.
            f->Body = new Start<TState>(body, state);
#else
            f->Flow = inherit ? System.Runtime.AsyncFlow.Capture() : 0;
            *(TState*)f->State = state;
            f->Body = body;
#endif
            f->Run = Runner<TState>.Instance;
            f->Id = ++s->NextId;
            f->Bottom = (ulong*)(guard + page);
            for (int i = 0; i < CanaryWords; i++)
                f->Bottom[i] = Canary;
#if ZERO_DOTNET
            f->StackPointer = ZeroFiberInit(top, guard + page, &Entry, f, inherit);
#else
            f->StackPointer = ZeroFiberInit(top, guard + page, &Entry, f);
#endif
            s->Live++;
            Enqueue(s, f);
            return f->Id;
        }
    }

    /// <summary>The running fiber's id, or 0 outside a fiber.</summary>
    public static int Id
    {
        get
        {
            unsafe
            {
                // SAFETY: the thread's scheduler, and a live fiber's record.
                Record* current = This->Current;
                return current == null ? 0 : current->Id;
            }
        }
    }

    /// <summary>Fibers spawned on this thread that haven't ended yet.</summary>
    // Live also counts the async operations waiting on input or output
    // (WaitForIOAsync), which aren't fibers.
    public static int Count { get { unsafe { return This->Live - This->AsyncWaiting; } } } // SAFETY: the thread's scheduler

    /// <summary>How many times this thread has switched to a fiber: for measuring.</summary>
    public static long Switches { get { unsafe { return This->Switches; } } } // SAFETY: the thread's scheduler

    /// <summary>
    /// Runs the fibers spawned on this thread, and the ones they spawn, until
    /// all have ended.
    /// </summary>
    public static void Run() => RunUntil(null);

    // Run, stopping early once `until` has completed. Awaiting a task outside
    // a fiber (in an async Main, say) runs the fibers this way until the task
    // is done (lib/Tasks.cs).
    internal static void RunUntil(System.Threading.Tasks.Task? until)
    {
        Scheduler* s = This;
        unsafe
        {
            if (s->Current != null)
                Environment.FailFast("Fiber.Run: called from a fiber");
            // SAFETY: every record in the queues is a live fiber's; a fiber's
            // memory is freed here, on Run's own stack, after it has ended.
#if ZERO_DOTNET_BCL
            // Real .NET's tasks: async methods' continuations run here, between
            // fibers, and Run goes on while timers and tasks are still out
            // (dotnet/ZeroCompat/Async.cs).
            while ((s->Live > 0 || WorkOutside()) && (until == null || !until.IsCompleted))
#else
            while (s->Live > 0 && (until == null || !until.IsCompleted))
#endif
            {
#if ZERO_DOTNET_BCL
                if (!BeforeRound(s, until))
                    break;
#endif
                Record* f = Dequeue(s);
                if (f == null)
                {
                    if (s->IoWaiters != null)
                    {
                        // Nothing to run: wait for input or output, or until
                        // the earliest sleeper's time.
                        s_pollIO(s, true);
                        if (s->Sleepers != null)
                            WakeSleepers(s, wait: false);
                        continue;
                    }
                    if (s->Sleepers == null)
                        Environment.FailFast(until == null
                            ? "Fiber.Run: every fiber is waiting on a channel or a task, so none can run again"
                            : "await: every fiber is waiting on a channel or a task, so the awaited task can never complete");
                    WakeSleepers(s, wait: true);
                    continue;
                }

                System.Runtime.ObjectAllocator.Get(out var mainAllocate, out void* mainContext);
                if (f->Allocate != mainAllocate || f->AllocateContext != mainContext)
                    System.Runtime.ObjectAllocator.Set(f->Allocate, f->AllocateContext);
#if !ZERO_DOTNET
                nint mainFlow = System.Runtime.AsyncFlow.Swap(f->Flow);
                bool mainGuard = false;
                if (System.Runtime.ObjectAllocator.HeapGuard.Enabled)
                {
                    mainGuard = System.Runtime.ObjectAllocator.HeapGuard.Active;
                    System.Runtime.ObjectAllocator.HeapGuard.Active = f->GuardHeap;
                }
#endif
                void* mainScratch = Arena.SwapScratch(f->Scratch);
                // Null in a program that never calls Catch.Run (Catch.cs).
                delegate*<void*, void*> swapCatch = System.Runtime.CatchFrames.s_swap;
                void* mainCatch = swapCatch != null ? swapCatch(f->Catch) : null;
                // Its own claims too, which its marks count (64-bit only).
                void* mainClaims = Arena.ThreadsChecked ? Arena.SwapClaims(f->Claims) : null;
                // Null in a program that never formats with F#'s printf (Scratch.cs).
                delegate*<void*, void*> swapFormat = Arena.FormatBuffers.s_swap;
                void* mainFormat = swapFormat != null ? swapFormat(f->Format) : null;
                s->Current = f;
                s->Switches++;
                long turnStart = Watching ? Clock.Monotonic : 0;
                // Each stack keeps its own interrupt mask on a
                // microcontroller (FiberExecution.HoldInterrupts): a fiber
                // that yields inside a static constructor, which holds them
                // off, doesn't hold them off for the others.
                uint mask = HoldInterrupts();
                ZeroFiberSwitch(&s->MainStack, f->StackPointer);
                ReleaseInterrupts(mask);
                s->Current = null;
                // The async dispatcher's turn holds many steps: Dispatch
                // checks each instead.
                if (turnStart != 0 && f != t_dispatcher)
                    CheckTurn(turnStart, f->Id);
                for (int i = 0; i < CanaryWords; i++)
                    if (f->Bottom[i] != Canary)
                        StackOverflowed(f);
#if !ZERO_DOTNET
                f->Flow = System.Runtime.AsyncFlow.Swap(mainFlow);
                if (f->Done)
                    System.Runtime.AsyncFlow.Release(f->Flow);
                // This fiber may have installed the first heap guard.
                if (System.Runtime.ObjectAllocator.HeapGuard.Enabled)
                {
                    f->GuardHeap = System.Runtime.ObjectAllocator.HeapGuard.Active;
                    System.Runtime.ObjectAllocator.HeapGuard.Active = mainGuard;
                }
#endif
                f->Scratch = Arena.SwapScratch(mainScratch);
                // The fiber may have been the first to call Catch.Run.
                if (swapCatch == null && (swapCatch = System.Runtime.CatchFrames.s_swap) != null)
                    mainCatch = null;
                if (swapCatch != null)
                    f->Catch = swapCatch(mainCatch);
                if (Arena.ThreadsChecked)
                    f->Claims = Arena.SwapClaims(mainClaims);
                // Or to printf.
                if (swapFormat == null && (swapFormat = Arena.FormatBuffers.s_swap) != null)
                    mainFormat = null;
                if (swapFormat != null)
                    f->Format = swapFormat(mainFormat);
                System.Runtime.ObjectAllocator.Get(out f->Allocate, out f->AllocateContext);
                if (f->Allocate != mainAllocate || f->AllocateContext != mainContext)
                    System.Runtime.ObjectAllocator.Set(mainAllocate, mainContext);

                if (f->Done)
                {
                    // Freed below: a list it's still on would keep its address.
                    if (ListsChecked && f->Where != Place.None)
                        WrongList(f, " ended");
                    Arena.FreeScratch(f->Scratch);
                    if (Arena.ThreadsChecked)
                        Arena.FreeClaims(f->Claims);
                    if (swapFormat != null)
                        Arena.FormatBuffers.Free(f->Format);
                    mprotect(f->Guard, f->GuardSize, ProtectReadWrite);
                    free(f->Memory);
                }
                if (s->Sleepers != null)
                    WakeSleepers(s, wait: false);
                // Busy fibers don't keep the waiting ones from their input:
                // a look, without waiting, every 64 switches.
                if (s->IoWaiters != null && (s->Switches & 63) == 0)
                    s_pollIO(s, false);
            }
            if (until != null && !until.IsCompleted)
                Environment.FailFast("await: no fiber is left that could complete the awaited task");
        }
    }

    // Blocks the current fiber until fd is ready for `events` (poll(2)'s
    // POLLIN, POLLOUT...), letting the others run. Returns what poll said,
    // or 0 outside a fiber, where the caller waits by itself. With a
    // deadline (Clock.Monotonic; 0: none), TimedOut once it has passed.
    // A permanent poll failure returns the negated errno.
    internal static short WaitForIO(int fd, short events, long deadline = 0)
    {
        Scheduler* s = This;
        unsafe
        {
            // SAFETY: the current fiber's record, parked until PollIO wakes it.
            Record* current = s->Current;
            if (current == null)
                return 0;
            // A continuation waiting for a socket keeps its fiber; the other
            // continuations get a new dispatcher (as in Park and Sleep).
            LeaveDispatcher(current);
            s_pollIO = &PollIO;
            AddIoWaiter(s, current, fd, events, deadline);
            SwitchToScheduler(s, current);
            return current->Revents;
        }
    }

    static void AddIoWaiter(Scheduler* s, Record* r, int fd, short events, long deadline)
    {
        unsafe
        {
            // SAFETY: a parked fiber's record, or an IoWaiter's from malloc.
            Joins(r, Place.IoWaiters);
            r->Fd = fd;
            r->Events = events;
            r->Revents = 0;
            r->WakeAt = deadline;
            r->Next = s->IoWaiters;
            s->IoWaiters = r;
            s->IoWaiting++;
        }
    }

    // Takes a waiter off the list (it was found ready, timed out, or is
    // being cancelled).
    static void RemoveIoWaiter(Scheduler* s, Record** link)
    {
        unsafe
        {
            // SAFETY: *link is on the list.
            Record* r = *link;
            Leaves(r, Place.IoWaiters);
            *link = r->Next;
            r->Next = null;
            s->IoWaiting--;
            if (r->Run == null)
            {
                s->Live--; // an async operation: see WaitForIOAsync
                s->AsyncWaiting--;
            }
        }
    }

    // What WaitForIO returns, and Ready gets, when the deadline passed
    // first: not one of poll's bits.
    internal const short TimedOut = 0x2000;

    // An async operation's record (r->Body its IoWaiter) waits for fd to be
    // ready for events, without a fiber: Ready is called, from Fiber.Run,
    // when it is, or with TimedOut, Cancelled or a negative errno. The record
    // goes off the list before Ready is called, so Ready can wait again.
    internal static void WaitForIOAsync(Record* r, int fd, short events, long deadline = 0)
    {
        Scheduler* s = This;
        unsafe
        {
            s_pollIO = &PollIO;
            // SAFETY: the operation's record, kept until it ends.
            r->Run = null;
            AddIoWaiter(s, r, fd, events, deadline);
            // Counted as live while it waits, so Run goes on without a
            // fiber, and a program with no sockets pays nothing for it.
            s->Live++;
            s->AsyncWaiting++;
        }
    }

    // Takes an async operation's record off the list (its token was
    // canceled): false if it wasn't on it.
    internal static bool StopWaitingForIO(Record* r)
    {
        Scheduler* s = This;
        unsafe
        {
            // SAFETY: the waiters' records.
            Record** link = &s->IoWaiters;
            while (*link != null && *link != r)
                link = &(*link)->Next;
            if (*link == null)
                return false;
            RemoveIoWaiter(s, link);
#if ZERO_DOTNET
            r->Body = null; // its GC handle, as in PollIO
#endif
            return true;
        }
    }

    // A waiter is done waiting: a fiber goes back in the run queue, an async
    // operation goes on `ready`, for its Ready once the list is consistent.
    static void Finish(Scheduler* s, Record* r, short revents, ref Record* ready)
    {
        unsafe
        {
            // SAFETY: a record just taken off the list.
            r->Revents = revents;
            if (r->Run == null)
            {
                Joins(r, Place.IoReady);
                r->Next = ready;
                ready = r;
            }
            else
            {
                Enqueue(s, r);
            }
        }
    }

    // Calls Ready for the async operations PollIO or CancelIO took off the
    // list, in the order they were found.
    static void CallReady(Record* ready)
    {
        unsafe
        {
            // SAFETY: async operations' records, off every list.
            Record* reversed = null;
            while (ready != null)
            {
                Record* next = ready->Next;
                ready->Next = reversed;
                reversed = ready;
                ready = next;
            }
            while (reversed != null)
            {
                Record* r = reversed;
                reversed = r->Next;
                r->Next = null;
                Leaves(r, Place.IoReady);
#if ZERO_DOTNET
                // Real .NET: Body is a GC handle that keeps the operation
                // alive while it waits; freed now (it sets Body again if
                // it waits again).
                IoWaiter waiter = (IoWaiter)r->Body!;
                r->Body = null;
                waiter.Ready(r->Revents);
#else
                ((IoWaiter)r->Body!).Ready(r->Revents);
#endif
            }
        }
    }

    // What WaitForIO returns to a fiber whose socket was closed while it
    // waited (CancelIO): not one of poll's bits.
    internal const short Cancelled = 0x4000;

    // Wakes the fibers waiting on fd, with Cancelled, before it's closed: the
    // system may give the number to the next socket opened, and a waiter left
    // in the list would wake for that one's input.
    internal static void CancelIO(int fd)
    {
        Scheduler* s = This;
        unsafe
        {
            // SAFETY: the waiters are parked fibers' records, or async
            // operations' records.
            Record* ready = null;
            Record** link = &s->IoWaiters;
            while (*link != null)
            {
                Record* f = *link;
                if (f->Fd != fd)
                {
                    link = &f->Next;
                    continue;
                }
                RemoveIoWaiter(s, link);
                Finish(s, f, Cancelled, ref ready);
            }
            CallReady(ready);
        }
    }

    // Asks poll which waiters' input or output is ready, and puts those back
    // in the run queue. With wait, waits until one is, or until the earliest
    // sleeper's time; without, only looks. A failed poll gives no readiness
    // information. Still honor closes and deadlines before polling again.
    static void PollIO(Scheduler* s, bool wait)
    {
        unsafe
        {
            long until = !wait ? 0 : s->Sleepers == null ? long.MaxValue : s->Sleepers->WakeAt;
            // SAFETY: the waiters are parked fibers' records; PollFds has
            // room for PollCapacity entries of 8 bytes.
            int n = s->IoWaiting;
#if ZERO_TEST_HOOKS
            if (n > 0 && System.Net.Sockets.SocketTestHooks.BeforeWakePipe != null)
                unsafe { System.Net.Sockets.SocketTestHooks.BeforeWakePipe(); } // SAFETY: a test's static method
#endif
            // This thread's wake pipe, last in the array: Socket.Close on
            // another thread writes to it (Closing).
            int wake = Closing.WakeFd != null ? Closing.WakeFd() : -1;
            // A close of one of these, listed before the pipe existed (or
            // before this look), wrote to no pipe of ours: don't wait.
            bool listed = false;
            if (Closing.Any)
                for (Record* f = s->IoWaiters; f != null && !listed; f = f->Next)
                    listed = Closing.Contains(f->Fd);
            if (n + 1 > s->PollCapacity)
            {
                int capacity = Math.Max(n + 1, s->PollCapacity * 2);
                free(s->PollFds);
                s->PollFds = malloc((nuint)capacity * 8);
                if (s->PollFds == null)
                    Environment.FailFast("Fiber.Run: out of memory for the poll array");
                s->PollCapacity = capacity;
            }
            byte* fds = (byte*)s->PollFds;
            int i = 0;
            bool deadlines = false;
            for (Record* f = s->IoWaiters; f != null; f = f->Next, i++)
            {
                *(int*)(fds + i * 8) = f->Fd;
                *(short*)(fds + i * 8 + 4) = f->Events;
                *(short*)(fds + i * 8 + 6) = 0;
                if (f->WakeAt != 0)
                {
                    deadlines = true;
                    if (f->WakeAt < until)
                        until = f->WakeAt;
                }
            }
            int timeout = until == long.MaxValue ? -1 : until == 0 ? 0 : MillisecondsUntil(until);
            int count = n;
            if (wake >= 0)
            {
                *(int*)(fds + n * 8) = wake;
                *(short*)(fds + n * 8 + 4) = 1; // POLLIN
                *(short*)(fds + n * 8 + 6) = 0;
                count++;
            }
            else if (Closing.WakeFd != null && (uint)timeout > Closing.LookMilliseconds)
            {
                // Sockets, but no wake pipe: look for closes now and then.
                timeout = Closing.LookMilliseconds;
            }
            if (listed)
                timeout = 0;
            // No runnable work, sleepers or I/O deadlines. An inbox
            // delivery may change the waiter list, so rebuild it next time.
            if (timeout == -1 && TryInbox != null && TryInbox(count > 1))
                return;
            int ready = Poll(fds, (nuint)count, timeout);
            // The 6502 keyboard poll never fails and the C64 has no errno.
            // Use EIO if a replacement poll nevertheless reports failure.
            short failure = ready < 0
                ? PollFailure(Mos6502.IsSupported ? 5 : *FileSystem.__errno_location())
                : (short)0;
            if (wake >= 0 && ready > 0 && *(short*)(fds + n * 8 + 6) != 0)
                Closing.Woken();
            bool closing = Closing.Any;
            if (ready <= 0 && failure == 0 && !deadlines && !closing)
                return;
            long now = deadlines ? Clock.Monotonic : 0;
            Record* done = null;
            Record** link = &s->IoWaiters;
            i = 0;
            while (*link != null)
            {
                Record* f = *link;
                short revents = ready <= 0 ? (short)0 : *(short*)(fds + i * 8 + 6);
                i++;
                if (revents == 0 && f->WakeAt != 0 && f->WakeAt <= now)
                    revents = TimedOut;
                if (revents == 0)
                    revents = failure;
                if (closing && Closing.Contains(f->Fd))
                    revents = Cancelled;
                if (revents == 0)
                {
                    link = &f->Next;
                    continue;
                }
                RemoveIoWaiter(s, link);
                Finish(s, f, revents, ref done);
            }
            CallReady(done);
        }
    }

    // The sockets being closed while a thread may still wait on them: a
    // Socket.Close from another thread, or a Catch.Run's. The closer puts
    // the number here and writes to every waiting thread's wake pipe (lib/
    // Sockets.cs), which each thread polls along with its sockets (PollIO,
    // and a socket's own wait outside a fiber); woken, a wait on a number
    // here gives up with Cancelled, and the last of them closes the socket.
    // Its number stays open until then, so no other socket or file can get
    // it while it's on this list, or on a waiting thread's poll list.
    internal static class Closing
    {
        // Without a wake pipe (pipe failed), how often a wait looks here.
        internal const int LookMilliseconds = 100;
        static int s_lock, s_count, s_capacity;
        static int* s_fds;

        // Set by the first socket made (null before: nothing can be on the
        // list): this thread's wake pipe to poll, or -1; and what to call
        // once it has been written to.
        internal static delegate*<int> WakeFd;
        internal static delegate*<void> Woken;

        internal static bool Any => System.Threading.Volatile.Read(ref s_count) != 0;

        static void Lock()
        {
            while (System.Threading.Interlocked.CompareExchange(ref s_lock, 1, 0) != 0) { }
        }

        static void Unlock() => System.Threading.Volatile.Write(ref s_lock, 0);

        internal static void Add(int fd)
        {
            Lock();
            unsafe
            {
                // SAFETY: s_fds has room for s_capacity numbers, from malloc.
                if (s_count == s_capacity)
                {
                    int capacity = s_capacity == 0 ? 8 : s_capacity * 2;
                    int* grown = (int*)malloc((nuint)capacity * sizeof(int));
                    if (grown == null)
                        Environment.FailFast("Socket.Close: out of memory");
                    for (int i = 0; i < s_count; i++)
                        grown[i] = s_fds[i];
                    free(s_fds);
                    s_fds = grown;
                    s_capacity = capacity;
                }
                s_fds[s_count] = fd;
                System.Threading.Volatile.Write(ref s_count, s_count + 1);
            }
            Unlock();
        }

        internal static void Remove(int fd)
        {
            if (!Any)
                return;
            Lock();
            unsafe
            {
                // SAFETY: s_count numbers in s_fds.
                for (int i = 0; i < s_count; i++)
                {
                    if (s_fds[i] != fd)
                        continue;
                    s_fds[i] = s_fds[s_count - 1];
                    System.Threading.Volatile.Write(ref s_count, s_count - 1);
                    break;
                }
            }
            Unlock();
        }

        internal static bool Contains(int fd)
        {
            if (!Any)
                return false;
            bool found = false;
            Lock();
            unsafe
            {
                // SAFETY: s_count numbers in s_fds.
                for (int i = 0; i < s_count && !found; i++)
                    found = s_fds[i] == fd;
            }
            Unlock();
            return found;
        }
    }

    // Milliseconds from now to a Clock.Monotonic time, rounded up; 0 if past.
    // * 1074 / 2^30 is a hair more than / 1000000, without the code for
    // 64-bit division (as in WakeSleepers). At most 1000 s at a time; Run's
    // loop comes back.
    internal static int MillisecondsUntil(long time)
    {
        long nanos = Math.Min(time - Clock.Monotonic, 1_000_000_000_000L);
        if (nanos <= 0)
            return 0;
        return (int)((nanos * 1074 >> 30) + 1);
    }

    static void StackOverflowed(Record* f)
    {
        int id;
        unsafe { id = f->Id; } // SAFETY: the record of the fiber that just switched back
        Environment.FailFast("Fiber " + id.ToString() + " overflowed its stack: give it a bigger one (Spawn's stackSize)");
    }

    /// <summary>Lets the other fibers that are ready run before this one carries on.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Yield()
    {
        Scheduler* s = This;
        Record* current;
        unsafe { current = s->Current; } // SAFETY: the thread's scheduler
        if (current == null)
            return;
        Enqueue(s, current);
        SwitchToScheduler(s, current);
    }

    /// <summary>Lets the other fibers run for at least <paramref name="milliseconds"/>.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Sleep(long milliseconds)
    {
        Scheduler* s = This;
        Record* current;
        unsafe { current = s->Current; } // SAFETY: the thread's scheduler
        if (current == null)
        {
            if (milliseconds > 0)
                usleep((uint)(milliseconds * 1000));
            return;
        }
        LeaveDispatcher(current);
        unsafe
        {
            // SAFETY: the sleepers are live fibers' records.
            Joins(current, Place.Sleepers);
            current->WakeAt = Clock.Monotonic + milliseconds * 1_000_000;
            Record** link = &s->Sleepers;
            while (*link != null && (*link)->WakeAt <= current->WakeAt)
                link = &(*link)->Next;
            current->Next = *link;
            *link = current;
        }
        SwitchToScheduler(s, current);
    }

    // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores).
    // In a class of its own: a static constructor on a type with
    // [ThreadStatic] fields makes every read of them, on Windows, go through
    // the thread-static helper for types whose constructor hasn't run, which
    // zerocore doesn't have (ILC: "Failed to load type TypeManagerSlot").
    static class Lambdas
    {
        internal static readonly Action<object?> WakeEarly = static w => ((Waker)w!).WakeEarly();
    }

    /// <summary>
    /// Sleep, ending early if <paramref name="cancellationToken"/> is canceled:
    /// true if it slept the whole time, false if canceled (before or during).
    /// Outside a fiber, the thread sleeps and the token is only checked
    /// before.
    /// </summary>
    public static bool Sleep(long milliseconds, System.Threading.CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return false;
        Record* current;
        unsafe { current = This->Current; } // SAFETY: the thread's scheduler
        if (current == null || !cancellationToken.CanBeCanceled)
        {
            Sleep(milliseconds);
            return true;
        }
        var waker = new Waker(current);
        using (cancellationToken.Register(Lambdas.WakeEarly, waker))
            Sleep(milliseconds);
        return !cancellationToken.IsCancellationRequested;
    }

    // A sleeping fiber, for a cancellation callback to wake.
    sealed class Waker(Record* fiber)
    {
        public void WakeEarly() => Fiber.WakeEarly(fiber);
    }

    // Moves the sleepers whose time has come to the run queue; with wait, first
    // sleeps until the earliest's.
    static void WakeSleepers(Scheduler* s, bool wait)
    {
        unsafe
        {
            // SAFETY: the sleepers are live fibers' records.
            long now = Clock.Monotonic;
            if (wait && s->Sleepers->WakeAt > now)
            {
                // Nanoseconds to microseconds, rounded up: * 1049 / 2^20 is a
                // hair more than / 1000 (by 0.04%), and saves a small
                // machine the code for 64-bit division (1 KB on a C64).
                // At most 1000 s at a time; the loop in Run comes back.
                long nanos = Math.Min(s->Sleepers->WakeAt - now, 1_000_000_000_000L);
                usleep((uint)((nanos * 1049 >> 20) + 1));
                now = Clock.Monotonic;
            }
            while (s->Sleepers != null && s->Sleepers->WakeAt <= now)
            {
                Record* f = s->Sleepers;
                s->Sleepers = f->Next;
                Leaves(f, Place.Sleepers);
                Enqueue(s, f);
            }
        }
    }

    // The current fiber stops until something puts it back in the run queue.
    static void SwitchToScheduler(Scheduler* s, Record* current)
    {
        uint mask = HoldInterrupts();
        unsafe { ZeroFiberSwitch(&current->StackPointer, s->MainStack); } // SAFETY: Run's stack is waiting in its switch
        ReleaseInterrupts(mask);
    }

    // Blocks the current fiber until Wake. Called by FiberChannel with the fiber
    // already on its list of waiters. Returns what Wake was told.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool Park(string operation)
    {
        Scheduler* s = This;
        Record* current;
        unsafe { current = s->Current; } // SAFETY: the thread's scheduler
        if (current == null)
            Environment.FailFast(operation);
        LeaveDispatcher(current);
        unsafe
        {
            // SAFETY: the current fiber's record.
            current->Woken = false;
            s->Waiting++;
            SwitchToScheduler(s, current);
            return current->Woken;
        }
    }

    internal static void Wake(Record* f, bool woken)
    {
        Scheduler* s = This;
        unsafe
        {
            // SAFETY: a parked fiber's record, which Park keeps alive.
            if (ListsChecked && f == s->Current)
                WrongList(f, " was woken while running");
            f->Woken = woken;
            s->Waiting--;
            Enqueue(s, f);
        }
    }

    // Ends a sleeping fiber's Sleep early: it goes back in the run queue now.
    // Does nothing to a fiber that isn't sleeping (running, ready, or waiting
    // on a channel). System.Timers.Timer's Stop uses it, so a stopped timer's
    // fiber ends at once rather than when its interval would have.
    internal static void WakeEarly(Record* f)
    {
        Scheduler* s = This;
        unsafe
        {
            // SAFETY: the sleepers are live fibers' records.
            Record** link = &s->Sleepers;
            while (*link != null && *link != f)
                link = &(*link)->Next;
            if (*link == null)
                return;
            *link = f->Next;
            Leaves(f, Place.Sleepers);
            Enqueue(s, f);
        }
    }

    // Taking an ordinary lock asks whether it runs on a fiber. Don't
    // allocate a scheduler on every short-lived worker just to answer no.
    internal static Record* CurrentRecord
    {
        get
        {
            Scheduler* scheduler = t_scheduler;
            // SAFETY: a non-null value is this thread's live scheduler.
            unsafe { return scheduler == null ? null : scheduler->Current; }
        }
    }

    static void Enqueue(Scheduler* s, Record* f)
    {
        unsafe
        {
            // SAFETY: live fibers' records.
            Joins(f, Place.RunQueue);
            f->Next = null;
            if (s->RunTail == null)
                s->RunHead = f;
            else
                s->RunTail->Next = f;
            s->RunTail = f;
        }
    }

    static Record* Dequeue(Scheduler* s)
    {
        unsafe
        {
            // SAFETY: live fibers' records.
#if ZERO_TEST_HOOKS
            if (FiberOrder.t_random)
                BringForward(s);
#endif
            Record* f = s->RunHead;
            if (f != null)
            {
                s->RunHead = f->Next;
                if (s->RunHead == null)
                    s->RunTail = null;
                f->Next = null;
                Leaves(f, Place.RunQueue);
            }
            return f;
        }
    }

#if ZERO_TEST_HOOKS
    // Moves a random fiber to the front of the run queue.
    static void BringForward(Scheduler* s)
    {
        unsafe
        {
            // SAFETY: live fibers' records, all on the run queue.
            int count = 0;
            for (Record* f = s->RunHead; f != null; f = f->Next)
                count++;
            int skip = FiberOrder.Pick(count);
            if (skip == 0)
                return;
            Record* before = s->RunHead;
            for (int i = 1; i < skip; i++)
                before = before->Next;
            Record* chosen = before->Next;
            before->Next = chosen->Next;
            if (s->RunTail == chosen)
                s->RunTail = before;
            chosen->Next = s->RunHead;
            s->RunHead = chosen;
        }
    }
#endif

    // Where a fiber starts, on its own stack (ZeroFiberStart calls it). It
    // never returns: the last switch leaves the stack for Run to free.
    //
    // An ordinary C# method, not [UnmanagedCallersOnly]: compiled to native
    // code, its convention is C's (one pointer argument), and compiled to
    // bitcode (DOS, microcontrollers, the C64) it takes its shadow stack
    // first, which ZeroFiberStart passes it: the fiber's own. Leaving the
    // runtime's entry from native code alone matters there: it hands every
    // entry the same shadow stack, which lets the optimizer build that
    // address into all the code (2 KB smaller on a C64).
    static void Entry(void* record)
    {
        unsafe
        {
            // SAFETY: Spawn's record, alive until Run frees it after this switch.
            Record* f = (Record*)record;
            // Run held interrupts off for the switch: this fiber starts with Run's mask.
            StartInterrupts();
            f->Run!.Run(f);
            f->Done = true;
            f->Body = null;
            Scheduler* s = This;
            s->Live--;
#if ZERO_DOTNET
            f->Run = null; // frees its GC handle, as Body = null did
            ZeroFiberEnd(s->MainStack); // and this returns: the fiber's thread ends
#else
            HoldInterrupts(); // Run puts its own mask back
            ZeroFiberSwitch(&f->StackPointer, s->MainStack);
#endif
        }
    }

    // Calls a fiber's body with its state, which Spawn knew the type of. A
    // class per type, called virtually, rather than a pointer to a generic
    // RunBody<TState>: for a class TState that would be a "fat" pointer (to
    // code shared by all classes, plus which class), whose mark, the top bit
    // of 32, a C64's 16-bit pointers can't keep.
    internal abstract class Runner
    {
        public abstract void Run(Record* f);
    }

    sealed class Runner<TState> : Runner
    {
        public static readonly Runner<TState> Instance = new Runner<TState>();

        public override void Run(Record* f)
        {
#if ZERO_DOTNET
            Start<TState> start;
            unsafe { start = (Start<TState>)f->Body!; } // SAFETY: Spawn stored it
            start.Body(start.State);
#else
            Action<TState> body;
            TState state;
            unsafe
            {
                // SAFETY: Spawn stored an Action<TState> and a TState here.
                body = System.Runtime.CompilerServices.Unsafe.As<Action<TState>>(f->Body!);
                state = *(TState*)f->State;
            }
            body(state);
#endif
        }
    }
}

/// <summary>
/// A queue that fibers pass values through: Send waits while it's full,
/// Receive while it's empty. Capacity 0 makes every Send wait for a Receive.
/// </summary>
public sealed class FiberChannel<T>
{
    readonly T[] _items;
    int _head, _count;
    bool _closed;
    // Fibers waiting, in order. Each one's Slot points into its own stack: the
    // value a sender waits to send, or the variable a receiver waits to fill.
    // A value moves straight into or out of a slot, so a woken fiber finds its
    // work done and nothing can take its place in the meantime.
    unsafe Fiber.Record* _senders, _receivers;
    // Only System.Threading.Channels installs these hooks. A fiber-only
    // program (in particular SmallChannels on the C64) links no task code.
    readonly AsyncWaiters? _async;

    internal abstract class AsyncWaiters
    {
        internal abstract bool HasSender { get; }
        internal abstract bool HasReceiver { get; }
        internal abstract bool Give(T value);
        internal abstract bool Take([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value);
        internal abstract void Readable();
        internal abstract void Parking();
        internal abstract void Refill();
        internal abstract void Closed();
    }

    internal FiberChannel(int capacity, AsyncWaiters waiters) : this(capacity) => _async = waiters;

    internal bool CanSend
    {
        get
        {
            unsafe
            {
                return !_closed && (_count < Capacity || _receivers != null
                    || (_async != null && _async.HasReceiver));
            }
        }
    }

    internal bool CanReceive
    {
        get { unsafe { return _count > 0 || _senders != null || (_async != null && _async.HasSender); } }
    }

    internal bool TryPeek([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value)
    {
        if (_count != 0)
        {
            value = _items[_head];
            return true;
        }
        unsafe
        {
            // SAFETY: the sender's slot stays on its stack while parked.
            if (_senders != null)
            {
                value = *(T*)_senders->Slot;
                return true;
            }
        }
        value = default;
        return false;
    }

    /// <summary>A channel that holds up to <paramref name="capacity"/> values before Send waits.</summary>
    public FiberChannel(int capacity = 0)
    {
        Capacity = capacity < 0 ? 0 : capacity;
        _items = new T[Capacity < 1 ? 1 : Capacity];
    }

    /// <summary>How many values the channel holds before Send waits.</summary>
    public int Capacity { get; }

    /// <summary>Values sent and not yet received.</summary>
    public int Count => _count;

    /// <summary>Whether Close has been called.</summary>
    public bool IsClosed => _closed;

    /// <summary>
    /// Sends <paramref name="value"/>, waiting while the channel is full (with
    /// capacity 0, until a fiber receives it). Sending on a closed channel
    /// stops the program.
    /// </summary>
    public void Send(T value)
    {
        if (_closed)
            Environment.FailFast("FiberChannel.Send: the channel is closed");
        unsafe
        {
            // SAFETY: the waiter lists hold parked fibers' records, alive
            // while parked; their slots point into their parked stacks.
            if (_receivers != null)
            {
                Fiber.Record* receiver = Take(ref _receivers);
                *(T*)receiver->Slot = value;
                Fiber.Wake(receiver, true);
                return;
            }
            if (_async != null && _async.Give(value))
                return;
            if (_count < Capacity)
            {
                Push(value);
                _async?.Readable();
                return;
            }
            Fiber.Record* current = Fiber.CurrentRecord;
            if (current != null)
                current->Slot = System.Runtime.CompilerServices.Unsafe.AsPointer(ref value);
            Append(ref _senders, current);
            _async?.Parking();
            if (!Fiber.Park("FiberChannel.Send: the channel is full, and only a fiber can wait"))
                Environment.FailFast("FiberChannel.Send: the channel was closed while sending");
        }
    }

    /// <summary>
    /// Receives the next value, waiting while the channel is empty. Returns
    /// false, with the default value, once the channel is closed and empty.
    /// </summary>
    public bool Receive([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value)
    {
        unsafe
        {
            // SAFETY: as in Send.
            if (_count > 0)
            {
                value = Pop();
                if (_senders != null)
                {
                    // A sender waits for room: its value goes in at the back.
                    Fiber.Record* sender = Take(ref _senders);
                    Push(*(T*)sender->Slot);
                    Fiber.Wake(sender, true);
                }
                else
                    _async?.Refill();
                return true;
            }
            if (_senders != null)
            {
                // Unbuffered: take the waiting sender's value.
                Fiber.Record* sender = Take(ref _senders);
                value = *(T*)sender->Slot;
                Fiber.Wake(sender, true);
                return true;
            }
            if (_async != null && _async.Take(out value))
                return true;
            value = default!;
            if (_closed)
                return false;
            Fiber.Record* current = Fiber.CurrentRecord;
#if ZERO_DOTNET
            // Real .NET: `value` may be a field of an object (a variable an
            // async method or a lambda keeps), which the GC can move while
            // this fiber waits. A local of this method doesn't move.
            T slot = default!;
            if (current != null)
                current->Slot = System.Runtime.CompilerServices.Unsafe.AsPointer(ref slot);
            Append(ref _receivers, current);
            _async?.Parking();
            bool got = Fiber.Park("FiberChannel.Receive: the channel is empty, and only a fiber can wait");
            value = slot;
            return got;
#else
            if (current != null)
                current->Slot = System.Runtime.CompilerServices.Unsafe.AsPointer(ref value);
            Append(ref _receivers, current);
            _async?.Parking();
            return Fiber.Park("FiberChannel.Receive: the channel is empty, and only a fiber can wait");
#endif
        }
    }

    // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores).
    static readonly Action<object?> s_cancelReceive = static w => ((CanceledReceiver)w!).Cancel();

    /// <summary>
    /// Receive, giving up when <paramref name="cancellationToken"/> is
    /// canceled: false, with the default value, if canceled (before or while
    /// waiting) or once the channel is closed and empty. Look at the token
    /// to tell which.
    /// </summary>
    public bool Receive([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value, System.Threading.CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            value = default;
            return false;
        }
        if (_count > 0 || _closed || !cancellationToken.CanBeCanceled)
            return Receive(out value);
        unsafe
        {
            // SAFETY: as in Receive; the registration is removed before the
            // waiter's record and slot can go.
            if (_senders != null || (_async != null && _async.HasSender))
                return Receive(out value);
            Fiber.Record* current = Fiber.CurrentRecord;
            if (current == null)
                Environment.FailFast("FiberChannel.Receive: the channel is empty, and only a fiber can wait");
            value = default!;
#if ZERO_DOTNET
            T slot = default!; // as in Receive(out T)
            current->Slot = System.Runtime.CompilerServices.Unsafe.AsPointer(ref slot);
#else
            current->Slot = System.Runtime.CompilerServices.Unsafe.AsPointer(ref value);
#endif
            Append(ref _receivers, current);
            _async?.Parking();
            var waiter = new CanceledReceiver(this, current);
            bool received;
            using (cancellationToken.Register(s_cancelReceive, waiter))
                received = Fiber.Park("FiberChannel.Receive: the channel is empty, and only a fiber can wait");
#if ZERO_DOTNET
            value = slot;
#endif
            return received;
        }
    }

    // A fiber waiting in Receive(out, token): canceling takes it off the
    // waiters and wakes it with false, unless a sender got to it first.
    sealed class CanceledReceiver(FiberChannel<T> channel, Fiber.Record* fiber)
    {
        public void Cancel()
        {
            if (channel.RemoveReceiver(fiber))
                Fiber.Wake(fiber, false);
        }
    }

    bool RemoveReceiver(Fiber.Record* f)
    {
        unsafe
        {
            // SAFETY: parked fibers' records.
            ref Fiber.Record* link = ref _receivers;
            while (link != null && link != f)
                link = ref link->Next;
            if (link == null)
                return false;
            link = f->Next;
            f->Next = null;
            Fiber.Leaves(f, Fiber.Place.Channel);
            return true;
        }
    }

    /// <summary>Takes a value if one is ready, without waiting. False when there's none.</summary>
    public bool TryReceive([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value)
    {
        if (CanReceive)
            return Receive(out value);
        value = default;
        return false;
    }

    /// <summary>
    /// Closes the channel: Receive drains what's left and then returns false,
    /// and fibers waiting to receive wake up with false.
    /// </summary>
    public void Close()
    {
        if (_closed)
            return;
        _closed = true;
        unsafe
        {
            // SAFETY: as in Send.
            while (_receivers != null)
                Fiber.Wake(Take(ref _receivers), false);
            while (_senders != null)
                Fiber.Wake(Take(ref _senders), false);
        }
        _async?.Closed();
    }

    // Also called by the async waiter list after a buffered read frees a slot.
    internal void Push(T value)
    {
        _items[WorkBounds.Slot(_head, _count, _items.Length)] = value;
        _count++;
    }

    T Pop()
    {
        T value = _items[_head];
        _items[_head] = default!;
        _head = WorkBounds.Next(_head, _items.Length);
        _count--;
        return value;
    }

    // Park stops the program before a null (outside a fiber) is ever followed.
    static void Append(ref Fiber.Record* list, Fiber.Record* f)
    {
        if (f == null)
            return;
        unsafe
        {
            // SAFETY: parked fibers' records.
            Fiber.Joins(f, Fiber.Place.Channel);
            f->Next = null;
            ref Fiber.Record* link = ref list;
            while (link != null)
                link = ref link->Next;
            link = f;
        }
    }

    static Fiber.Record* Take(ref Fiber.Record* list)
    {
        unsafe
        {
            // SAFETY: parked fibers' records.
            Fiber.Record* f = list;
            list = f->Next;
            f->Next = null;
            Fiber.Leaves(f, Fiber.Place.Channel);
            return f;
        }
    }
}

/// <summary>
/// A stream of bytes between fibers, through a buffer of fixed size taken
/// from an arena: Write waits while the buffer is full, Read while it's empty.
/// </summary>
// One ring of bytes, allocated once, so a pipe never holds more than its
// capacity however fast one side runs ahead: the writer waits for the reader.
// Waiters are woken together and check again, rather than being handed
// their bytes as FiberChannel's are: a write can be bigger than the ring, so it
// goes in as room appears, and a woken fiber that finds the room taken by
// another simply waits again. Writes from several fibers can interleave
// where one waits partway through.
public sealed class Pipe
{
    readonly unsafe byte* _buffer;
    int _head, _count;
    bool _closed;
    unsafe Fiber.Record* _readers, _writers;

    /// <summary>
    /// A pipe that holds up to <paramref name="capacity"/> bytes, taken from
    /// <paramref name="arena"/>. The arena must outlive every fiber that uses
    /// the pipe: not a fiber's Arena.Scratch, which goes when that fiber ends.
    /// </summary>
    public Pipe(Arena arena, int capacity)
    {
        if (capacity < 1)
            Environment.FailFast("Pipe: the capacity must be at least 1");
        Capacity = capacity;
        unsafe
        {
            // SAFETY: capacity bytes, alive as long as the arena.
            _buffer = arena.AllocArray<byte>(capacity, 1, false);
            if (_buffer == null)
                Environment.FailFast("Pipe: the arena has no room for the buffer");
        }
    }

    /// <summary>How many bytes the pipe holds before Write waits.</summary>
    public int Capacity { get; }

    /// <summary>Bytes written and not yet read.</summary>
    public int Count => _count;

    /// <summary>Whether Close has been called.</summary>
    public bool IsClosed => _closed;

    /// <summary>
    /// Writes all of <paramref name="bytes"/>, waiting while the pipe is full.
    /// Returns false if the pipe is closed before all of it went in: what did
    /// go in stays readable.
    /// </summary>
    public bool Write(ReadOnlySpan<byte> bytes)
    {
        while (true)
        {
            if (_closed)
                return false;
            int n = Math.Min(bytes.Length, Capacity - _count);
            if (n > 0)
            {
                Put(bytes.Slice(0, n));
                bytes = bytes.Slice(n);
                unsafe { WakeAll(ref _readers, true); } // SAFETY: parked fibers' records
            }
            if (bytes.IsEmpty)
                return true;
            unsafe { Wait(ref _writers, "Pipe.Write: the pipe is full, and only a fiber can wait"); } // SAFETY: as above
        }
    }

    /// <summary>Writes text as UTF-8, as Write(bytes) does.</summary>
    public bool Write(ReadOnlySpan<char> text)
    {
        Span<byte> chunk = stackalloc byte[256];
        int next = 0;
        while (next < text.Length)
        {
            int length = Utf8.Encode(text, ref next, chunk);
            if (!Write((ReadOnlySpan<byte>)chunk.Slice(0, length)))
                return false;
        }
        return true;
    }

    /// <summary>Writes a string as UTF-8, as Write(bytes) does.</summary>
    public bool Write(string text) => Write(text.AsSpan());

    /// <summary>
    /// The pipe as a System.IO.Stream, for code that takes one: Read and Write
    /// wait as the pipe's do, letting the other fibers run. It can't seek.
    /// Writing to a closed pipe ends the program (IOException); disposing the
    /// stream closes the pipe.
    /// </summary>
    public System.IO.Stream AsStream() => new PipeStream(this);

    /// <summary>
    /// Reads up to buffer.Length bytes and returns how many it read, waiting
    /// while the pipe is empty: at least 1, or 0 once the pipe is closed and
    /// empty (or the buffer is empty).
    /// </summary>
    public int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty)
            return 0;
        while (_count == 0)
        {
            if (_closed)
                return 0;
            unsafe { Wait(ref _readers, "Pipe.Read: the pipe is empty, and only a fiber can wait"); } // SAFETY: parked fibers' records
        }
        int n = Take(buffer);
        unsafe { WakeAll(ref _writers, true); } // SAFETY: as above
        return n;
    }

    /// <summary>
    /// Closes the pipe, from either end: Read drains what's left and then
    /// returns 0, and Write returns false. Waiting fibers wake up.
    /// </summary>
    public void Close()
    {
        if (_closed)
            return;
        _closed = true;
        unsafe
        {
            // SAFETY: parked fibers' records.
            WakeAll(ref _readers, false);
            WakeAll(ref _writers, false);
        }
    }

    void Put(ReadOnlySpan<byte> bytes)
    {
        int tail = (_head + _count) % Capacity;
        int first = Math.Min(bytes.Length, Capacity - tail);
        unsafe
        {
            // SAFETY: both pieces lie inside the ring's Capacity bytes.
            bytes.Slice(0, first).CopyTo(new Span<byte>(_buffer + tail, first));
            bytes.Slice(first).CopyTo(new Span<byte>(_buffer, bytes.Length - first));
        }
        _count += bytes.Length;
    }

    int Take(Span<byte> buffer)
    {
        int n = Math.Min(buffer.Length, _count);
        int first = Math.Min(n, Capacity - _head);
        unsafe
        {
            // SAFETY: both pieces lie inside the ring's Capacity bytes.
            new ReadOnlySpan<byte>(_buffer + _head, first).CopyTo(buffer);
            new ReadOnlySpan<byte>(_buffer, n - first).CopyTo(buffer.Slice(first));
        }
        _head = (_head + n) % Capacity;
        _count -= n;
        return n;
    }

    // Joins the end of the list, so waiters wake in the order they came.
    // Park stops the program, with the message, outside a fiber.
    static void Wait(ref Fiber.Record* list, string operation)
    {
        Fiber.Record* current = Fiber.CurrentRecord;
        if (current != null)
        {
            unsafe
            {
                // SAFETY: the current fiber's record, parked until woken.
                Fiber.Joins(current, Fiber.Place.Pipe);
                current->Next = null;
                ref Fiber.Record* link = ref list;
                while (link != null)
                    link = ref link->Next;
                link = current;
            }
        }
        Fiber.Park(operation);
    }

    static void WakeAll(ref Fiber.Record* list, bool woken)
    {
        unsafe
        {
            // SAFETY: parked fibers' records.
            while (list != null)
            {
                Fiber.Record* f = list;
                list = f->Next;
                f->Next = null;
                Fiber.Leaves(f, Fiber.Place.Pipe);
                Fiber.Wake(f, woken);
            }
        }
    }
}

// Pipe.AsStream's stream.
sealed class PipeStream : System.IO.Stream
{
    readonly Pipe _pipe;

    public PipeStream(Pipe pipe) => _pipe = pipe;

    public override bool CanRead => true;
    public override bool CanWrite => !_pipe.IsClosed;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException("a pipe has no length");
    public override long Position
    {
        get => throw new NotSupportedException("a pipe has no position");
        set => throw new NotSupportedException("a pipe has no position");
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        return _pipe.Read(new Span<byte>(buffer, offset, count));
    }

    public override int Read(Span<byte> buffer) => _pipe.Read(buffer);

    public override void Write(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        Write(new ReadOnlySpan<byte>(buffer, offset, count));
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (!_pipe.Write(buffer))
            throw new System.IO.IOException("Pipe: written after it was closed");
    }

    public override void Flush() { }
    public override long Seek(long offset, System.IO.SeekOrigin origin) => throw new NotSupportedException("a pipe can't seek");
    public override void SetLength(long value) => throw new NotSupportedException("a pipe has no length");
    protected override void Dispose(bool disposing) => _pipe.Close();
}

#if ZERO_TEST_HOOKS
// Test-only (ZERO_TEST_HOOKS, see lib/TestHooks.cs): the scheduler mistakes
// that Joins and Leaves must stop. samples/Guards.cs makes one per run.
public static class FiberTestHooks
{
    static Fiber.Record* s_waiting;

    static readonly Action<bool> s_wait = static sleeps =>
    {
        s_waiting = Fiber.CurrentRecord;
        if (sleeps)
            Fiber.Sleep(60_000);
        else
            Fiber.Park("FiberTestHooks: only a fiber can wait");
    };

    static readonly Action<int> s_wake = static times =>
    {
        for (int i = 0; i < times; i++)
            Fiber.Wake(s_waiting, true);
    };

    static readonly Action<int> s_wakeItself = static _ => Fiber.Wake(Fiber.CurrentRecord, true);

    // From now on this thread runs its ready fibers, and its async methods
    // that can go on, in an order that depends only on the seed, instead of
    // first come, first served. 0: in the usual order again. A program with
    // no timers, input or output does the same each time with the same seed.
    public static void RandomOrder(ulong seed)
    {
        FiberOrder.t_random = seed != 0;
        FiberOrder.t_numbers = new SeededRandom(seed);
    }

    static readonly Action<int> s_endListed = static _ => Fiber.Joins(Fiber.CurrentRecord, Fiber.Place.Channel);

    // Wakes a waiting fiber twice before it runs.
    public static void WakeTwice() => WakeOther(sleeps: false, times: 2);

    // Wakes a sleeping fiber as if it waited on a channel: it stays among
    // the sleepers.
    public static void WakeSleeping() => WakeOther(sleeps: true, times: 1);

    static void WakeOther(bool sleeps, int times)
    {
        Fiber.Spawn(sleeps, s_wait);
        Fiber.Spawn(times, s_wake);
        Fiber.Run();
    }

    public static void WakeItself()
    {
        Fiber.Spawn(0, s_wakeItself);
        Fiber.Run();
    }

    // Ends while still among a channel's waiters.
    public static void EndListed()
    {
        Fiber.Spawn(0, s_endListed);
        Fiber.Run();
    }
}

// RandomOrder's state. In a class of its own: a static constructor beside
// a [ThreadStatic] field makes its reads fail to compile for Windows.
static class FiberOrder
{
    [ThreadStatic] internal static bool t_random;
    [ThreadStatic] internal static SeededRandom t_numbers;

    // A number from 0 to count - 1. With nothing to choose it takes none from
    // the generator, so how often an idle thread looks doesn't matter.
    internal static int Pick(int count) => count < 2 ? 0 : t_numbers.Next(count);
}
#endif
