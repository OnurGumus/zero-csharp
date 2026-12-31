// Growable arena (bump) allocator for zero mode.
// Compiled under the C# 15 updated memory safety rules (see build.sh).
//
// An arena hands out memory by moving a pointer forward and frees everything
// at once. Create one per lifetime: one for the whole run, one per request or
// frame, one for scratch work.
//
//   Arena arena = Arena.Create();
//   Point* p = arena.Alloc<Point>();
//   ...
//   unsafe { arena.Reset(); }      // everything allocated from it is gone
//
// - Arena is a handle (one pointer), so copies refer to the same arena, like
//   passing Arena* in C. A default(Arena) is "not created": every allocation
//   from it returns null.
// - Normal blocks grow in a Fibonacci sequence: 128, 128, 256, 384, 640, ...
// - An allocation that doesn't fit the next normal block gets a dedicated
//   block of its own and leaves that sequence alone.
// - Every allocation picks its alignment (any power of two, default 16).
// - Allocations fail by returning null; arena state is untouched on failure.
//   An arena created with throwOnOutOfMemory: true throws an
//   OutOfMemoryException instead when memory runs out, so nothing has to
//   check for that: it comes back to a Catch.Run, or with none, ends the
//   program with a message.
// - Create(maxCapacity: n) caps the arena at n bytes of blocks: past that,
//   allocations fail as if memory had run out, even where malloc never
//   says no (Linux and macOS promise memory they don't have). For input you
//   don't control, and for giving each part of a small machine a budget.
// - FromBuffer() makes an arena in memory you provide (a static array,
//   stackalloc, a region of a microcontroller's RAM) and never calls malloc.
//   It can't grow: when the buffer is full, allocations fail.
// - Save() and Restore() free only what was allocated in between, for
//   temporary work in an arena that also holds longer-lived data. Don't let
//   an older collection grow in between (see Restore). OpenScope() pairs the
//   two with a using block, so they can't get out of order.
// - Reset() keeps the capacity by merging all blocks into one, so a
//   steady-state workload (one scratch arena per token, per frame, ...)
//   stops calling malloc after the first round.
// - AllocateObjectsHere() sends every ordinary allocation (new, closures,
//   strings, boxing) to the arena until the scope closes, so code that would
//   leak frees its objects with the arena. See it for the rules.
//   OpenObjectScope() also frees them when the scope closes, so objects
//   live exactly as long as a using block.
// - Not thread-safe: use one arena per thread.
// - Arena.DebugChecks = true (set it first thing in Main) makes arenas created
//   afterwards fill freed memory with 0xDD bytes, and makes ArenaList, Dict and
//   StrBuilder stop the program when used after their memory was freed. See
//   DebugChecks for what that does and doesn't catch.
// - Arena.Diagnostics = ArenaDiagnostics.Standard adds protection on systems with
//   memory protection: freed memory is taken away for good, so any use of it
//   stops the program at that very access.
// - LeakChecks tracks arenas until Destroy. AssertNoLeaks checks them at
//   a checkpoint. GuardHeapAllocations and AssertNoGrowth check hot loops.
// - For finding out what an arena does: give it a name in Create (failure
//   messages then say which arena), print its blocks with Dump(), and read
//   PeakUsed after a run to choose the first block's size.
//
// Allocating is safe: a pointer is harmless until it is dereferenced, and
// dereferencing needs an unsafe context anyway. Restore(), Reset() and
// Destroy() are the dangerous operations, so they are marked unsafe: the
// caller promises that nothing still points at the memory they free.

#nullable enable annotations
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

// F#'s arena { } builder (fsharp/control/Arena.fs) uses OpenedObjects.
[assembly: InternalsVisibleTo("FSharp.Control")]
[assembly: InternalsVisibleTo("ZeroCSharp.Pipelines")]
[assembly: InternalsVisibleTo("ZeroCSharp.Http")]
[assembly: InternalsVisibleTo("ZeroCSharp.DependencyInjection")]
[assembly: InternalsVisibleTo("ZeroCSharp.Extensions.Logging")]
[assembly: InternalsVisibleTo("ZeroCSharp.Extensions.Options")]

public partial struct Arena
{
    public const nuint DefaultAlign = 16;

    // 32 bytes, so block data starts 16-byte aligned behind malloc's pointer.
    struct Block
    {
        public Block* Next;
        public byte* Start;
        public byte* End;
        public nuint Size;
    }

    struct State
    {
        public Block* First;
        public Block* Current;
        public byte* Ptr;
        public nuint InitialSize;
        public nuint LastNormal;   // Fibonacci state for normal blocks
        public nuint PrevNormal;
        public int BlockCount;
        public uint Generation;    // bumped by Reset, to catch marks from before it
        public bool Poison;        // DebugChecks was on when the arena was created
        public bool ThrowOnOutOfMemory;
#if ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
        public bool AsyncRequest;
        public bool FailNextJoinAllocation;
#endif
        public bool InBuffer;      // from FromBuffer: the caller owns the memory
        public bool Guard;         // page protection was on when the arena was created
        public bool PerAllocation; // Overruns or Underruns: one block per allocation
        public bool Underruns;     // guard before the data instead of after it
        public bool Watched;       // on the leak report's list: Restore and Reset tell its growth watch
        public bool Pooled;        // TemporaryPool's
#if ZERO_SDK && !ZERO_DOTNET
        public Block* ScopeBlock;  // where the innermost scope that frees what is
        public byte* ScopePtr;     // made in it began, or null (BeginScopeAt)
#endif
        public nuint Used;         // bytes handed out, padding excluded
        public nuint Capacity;     // sum of all block sizes
        public nuint PeakUsed;     // the highest Used and Capacity so far;
        public nuint PeakCapacity; // Reset and Restore don't lower them
        public nint Busy;          // under DebugChecks: 0, or the thread an operation runs on (Claim)
        public nuint MaxCapacity;  // 0: no limit
        public nint Name;          // address of the name string, or 0
#if ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
        public nint AsyncWork;     // request-local list, cleared before returning to the pool
#endif
#if ZERO_DOTNET
        public nint Pinned;        // FromBuffer(byte[]): the GC handle that keeps the array where it is, or 0
        // The GC handles taken for references stored in this arena's memory
        // (RefList, RefDict: KeepObject), oldest first: freed with the memory
        // that holds them (Restore, Reset, Destroy).
        public nint* Handles;
        public int HandleCount;
        public int HandleCapacity;
        public int OpenRounds;     // Temporary scopes that will rewind this arena (InTemporary)
#endif
        // Set once an object scope has sent objects here: runs before memory
        // is freed (a mark: Restore; null: everything, for Reset or Destroy).
        // A pointer, so programs without object scopes don't link the checks.
        public delegate*<State*, Mark*, bool, void> BeforeFree;
    }

    // Only Create can list an arena. Keep the counters out of FromBuffer
    // and out of every allocation when the feature switch is off.
    static nuint CreatedStateSize
    {
        get
        {
#if !ZERO_DOTNET
            if (System.Runtime.LeakReport.Enabled)
                return (nuint)(sizeof(State) + sizeof(System.Runtime.LeakReport.Growth));
#endif
            return (nuint)sizeof(State);
        }
    }

    /// <summary>A point in an arena's history, from Save(). Restore() frees everything allocated after it.</summary>
    public struct Mark
    {
        internal void* Owner;
        internal void* Block;
        internal byte* Ptr;
        internal nuint Used;
        internal nuint LastNormal;
        internal nuint PrevNormal;
        internal uint Generation;
#if ZERO_DOTNET
        internal int HandleCount;
#elif ZERO_SDK
        internal void* ScopeBlock; // the arena's when it was saved
        internal byte* ScopePtr;
#endif
    }

    /// <summary>
    /// A Save() that restores itself: from OpenScope(), for a using block.
    /// Leaving the block, by any path, frees what was allocated inside it.
    /// </summary>
    public ref struct Scope : System.IDisposable
    {
        internal Arena Arena;
        internal Mark Mark;

        public void Dispose()
        {
            // SAFETY: OpenScope's caller promised that nothing allocated inside
            // the scope is used after it.
            unsafe { Arena.Restore(Mark); }
        }
    }

#if ZERO_DOTNET
    // Keep Arena one word even in small fixed-size scratch buffers.
    // A real state is aligned, and the debug poison ends in 01.
    State* _state
    {
        readonly get => IsBorrowHandle((nuint)field) ? ResolveBorrow((nuint)field) : field;
        set;
    }
#else
    State* _state;
#endif

    /// <summary>
    /// Debugging aid, off by default, except in the SDK's Debug builds for
    /// Linux, macOS, Windows, the iOS simulator, Android and .NET
    /// (ZeroDebugChecks in a project), where it is on from the first arena
    /// unless the program sets it first. While on:
    /// - Arenas created from then on fill memory with 0xDD bytes when it is freed
    ///   (Restore, Reset, Destroy) and when a block is first obtained. A stale
    ///   pointer then reads 0xDDDDDDDD instead of plausible old data, and so does
    ///   memory allocated with zero: false and never written.
    /// - ArenaList, Dict and StrBuilder check on every use that their buffer is still
    ///   allocated, all of it, and end the program with a message if it isn't.
    ///   That catches a collection used after its arena was reset, and one that
    ///   grew after a Save() (into a new buffer or in place) and was used after
    ///   the Restore().
    /// - For an arena an object scope has used, Reset, Restore and Destroy
    ///   first check for references into the memory they free from static
    ///   fields, the thread's culture and unfinished async work. This includes
    ///   queued continuations, observers waiting on tasks and pending delays.
    /// - On targets with threads (Linux, macOS, Windows, Android, iOS), an
    ///   arena, ArenaList or Dict used by two threads at once stops the
    ///   program: allocating, adding, setting, removing or clearing while
    ///   another thread does the same to the same one. It finds that only when
    ///   the two overlap, which a loop sharing one between Parallel.For's
    ///   threads does soon; handing one from a thread to another, one after the
    ///   other, is fine. (StrBuilder and the other collections aren't checked.)
    /// It can't catch everything: once freed memory has been handed out again,
    /// a stale pointer into it looks valid. And it costs time: a fill on every
    /// free, a check on every collection operation.
    /// </summary>
    public static bool DebugChecks
    {
        get => s_debugChecks;
        set
        {
            if (GuardsFromBuild)
                BuildGuards.Chose(BuildGuards.Checks);
            s_debugChecks = value;
        }
    }

    static bool s_debugChecks;

    // The build's switches, Zero.DebugChecks and Zero.GuardPages: the SDK's
    // ZeroDebugChecks and ZeroGuardPages properties (both on in Debug builds
    // for Linux, macOS, Windows and the iOS simulator; DebugChecks alone for
    // Android, .NET and native libraries), or ZERO_GUARDS=1 for build.sh
    // (both). With one, DebugChecks or page protection is on from the program's
    // first arena, unless the program set it before. In zero mode ILC puts
    // the switch's value in place of the property: without it the test is a
    // constant false, and nothing below is linked. On .NET no ILC runs: the
    // SDK puts the switch in the program's runtimeconfig.json, which
    // AppContext reads (page protection stays off there, see its setter).
    [System.Diagnostics.CodeAnalysis.FeatureSwitchDefinition("Zero.DebugChecks")]
    internal static bool DebugChecksFromBuild =>
#if ZERO_DOTNET
        DotnetDebugChecks.s_on;
#else
        false;
#endif

    [System.Diagnostics.CodeAnalysis.FeatureSwitchDefinition("Zero.GuardPages")]
    internal static bool GuardPagesFromBuild => false;

    // Whether either switch is on.
    internal static bool GuardsFromBuild => DebugChecksFromBuild || GuardPagesFromBuild;

#if ZERO_DOTNET
    static class DotnetDebugChecks
    {
        internal static readonly bool s_on = AppContext.TryGetSwitch("Zero.DebugChecks", out bool on) && on;
    }
#endif

    // The switch's state. In a class of its own: a static of Arena would be
    // laid out in every program that uses Arena (on the C64, in front of the
    // heap); these are only in programs built with the switch.
    static class BuildGuards
    {
        internal const int Checks = 1, Pages = 2;
        // Which of DebugChecks and PageProtection the program set itself: those
        // keep the program's value.
        internal static int s_chosen;
        // 0: not applied yet, 1: a thread is applying it, 2: applied.
        internal static int s_state;

        internal static void Chose(int which)
        {
            int chosen;
            do chosen = Volatile.Read(ref s_chosen);
            while (Interlocked.CompareExchange(ref s_chosen, chosen | which, chosen) != chosen);
        }
    }

    // Before the program's first arena (Create and FromBuffer call it):
    // DebugChecks and PageProtection on as the build's switches say, those the
    // program hasn't set. Once; a
    // thread that gets here while another applies it waits, so no arena is
    // made before both are on.
    static void ApplyBuildGuards()
    {
        if (Volatile.Read(ref BuildGuards.s_state) == 2)
            return;
        if (Interlocked.CompareExchange(ref BuildGuards.s_state, 1, 0) == 0)
        {
            int chosen = Volatile.Read(ref BuildGuards.s_chosen);
            if (DebugChecksFromBuild && (chosen & BuildGuards.Checks) == 0)
                s_debugChecks = true;
            if (GuardPagesFromBuild && (chosen & BuildGuards.Pages) == 0)
                SetPageProtection(PageProtection.UseAfterFree);
            Volatile.Write(ref BuildGuards.s_state, 2);
        }
        while (Volatile.Read(ref BuildGuards.s_state) != 2)
            LetOthersRun(); // another thread is applying it: mmap, sigaction
    }

    static void LetOthersRun()
    {
#if ZERO_DOTNET
        Thread.Yield();
#else
        sched_yield();
#endif
    }

#if !ZERO_DOTNET
    // Every target's runtime has it (zerocore's static constructors wait
    // with it too).
    [DllImport("*"), SuppressGCTransition]
    static safe extern int sched_yield();
#endif

    const byte PoisonByte = 0xDD;

    // What a pointer read from poisoned memory looks like.
    static nuint PoisonPointer => sizeof(nuint) == 8 ? unchecked((nuint)0xDDDDDDDDDDDDDDDD) : 0xDDDDDDDD;

    // Guard pages (ArenaGuard.cs). The PageProtection setter fills these in, so a
    // program that never turns them on links none of that file's code:
    // - s_guardMap returns that many bytes of new, zeroed pages (the size is
    //   a multiple of s_guardPage), or null. Set once and never cleared:
    //   arenas made with guard pages keep using it after they're turned off;
    // - GuardSetUp.s_new (ArenaGuard.cs): whether new arenas get guard pages
    //   (PageProtection). Written last and read with Volatile, so a thread that
    //   sees it set sees the rest set up too;
    // - s_guardRetire takes the pages in [from, to) away for good: any later
    //   access stops the program, and the addresses are never handed out
    //   again. `what` says who freed them (the Freed* constants).
    static delegate*<nuint, byte*> s_guardMap;
    static delegate*<State*, byte*, byte*, int, void> s_guardRetire;
    static nuint s_guardPage;

    const int FreedByRestore = 0, FreedByReset = 1, FreedByDestroy = 2, DestroyedArena = 3, NeverHandedOut = 4, PastTheEnd = 5, BeforeStart = 6;

    static bool PerAllocation(State* state)
    {
        unsafe { return sizeof(nuint) == 8 && state->PerAllocation; } // SAFETY: callers pass a live state.
    }

    // For Overruns: an allocation of T ends at the guard page only if
    // its size is a multiple of its alignment, so the default alignment (16)
    // gives way to T's own: the largest power of two up to 16 that divides
    // its size. A byte buffer then ends exactly at the guard page.
    nuint OwnAlign<T>(nuint align) where T : unmanaged
    {
        // Never on a 32-bit or smaller machine (Overruns): there the call
        // folds to align, instead of a function per T.
        if (sizeof(nuint) != 8 || align != DefaultAlign || _state == null)
            return align;
        unsafe
        {
            // SAFETY: a non-null _state is live (see BlockCount).
            if (!PerAllocation(_state) || _state->Underruns)
                return align;
        }
        nuint size = (nuint)sizeof(T), own = 1;
        while (own < DefaultAlign && (size & (own * 2 - 1)) == 0)
            own *= 2;
        return own;
    }

    // Whether the arena's blocks are pages of their own. Never on a 32-bit
    // or smaller machine, whose address space is too small to retire what
    // is freed: there the test is a constant, and the code behind it goes.
    static bool Guarded(State* state)
    {
        unsafe { return sizeof(nuint) == 8 && state->Guard; } // SAFETY: callers pass a live state.
    }

    static nuint GuardPageUp(nuint size) => (size + (s_guardPage - 1)) & ~(s_guardPage - 1);

    [DllImport("libc")]
    static safe extern void* malloc(nuint size);

    [DllImport("libc")]
    static unsafe extern void free(void* ptr);

    [DllImport("libc")]
    static unsafe extern void* calloc(nuint count, nuint size);

    [DllImport("libc")]
    static unsafe extern void* memset(void* destination, int value, nuint count);

    /// <summary>
    /// Returns a new arena with one block, or a not-created arena if malloc fails.
    /// <paramref name="name"/> is for Dump() and failure messages; the arena keeps
    /// the reference, so pass a string that outlives it, such as a literal.
    /// With <paramref name="throwOnOutOfMemory"/>, running out of memory throws
    /// an OutOfMemoryException, here and in every later allocation, instead of
    /// returning null (and instead of ArenaList.Add and the like returning false):
    /// it comes back to a Catch.Run if one is waiting, and otherwise ends the
    /// program with a message. With <paramref name="maxCapacity"/>, that makes
    /// a budget a Catch.Run can recover from: Reset the arena after it. Requests that are
    /// wrong in themselves (a bad alignment, a negative count) still return null.
    /// A nonzero <paramref name="maxCapacity"/> caps Capacity, the bytes of all
    /// blocks together (not counting a 32-byte header per block): an allocation
    /// that would need more fails as if memory had run out. Blocks shrink to
    /// fit under the cap, so it fails only when the request itself doesn't fit
    /// in what is left. A first block bigger than the cap is cut down to it.
    /// </summary>
    // Member and line identify the call without embedding the build machine's
    // source paths in every program, even on a microcontroller.
    // Not inlined: the leak report counts it as the one frame between the
    // program and its Add.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Arena Create(nuint blockSize = 4096, string? name = null, bool throwOnOutOfMemory = false,
        nuint maxCapacity = 0, [CallerMemberName] string? member = null, [CallerLineNumber] int line = 0)
    {
        if (GuardsFromBuild)
            ApplyBuildGuards();
#if ZERO_GUARD_PAGES
        // Forced test builds require at least use-after-free protection.
        if (PageProtection == PageProtection.None)
            SetPageProtection(PageProtection.UseAfterFree);
#endif
        // Snapshot the mode once, including the acquire for s_guardMap.
        PageProtection mode = PageProtection;
        bool guard = mode != PageProtection.None;
        State* state;
        unsafe
        {
            // SAFETY: a nonzero mode publishes the mapping functions.
            state = guard ? (State*)s_guardMap(GuardPageUp(CreatedStateSize)) : (State*)malloc(CreatedStateSize);
        }
        if (state == null)
        {
            if (throwOnOutOfMemory)
            {
                System.Runtime.RuntimeExports.ThrowOutOfMemoryIfCaught();
                Environment.FailFast("Arena.Create: out of memory");
            }
            return default;
        }

        unsafe
        {
            // SAFETY: Create allocated the state and any growth counters together.
            memset(state, 0, CreatedStateSize);
            state->Guard = guard;
            // Only where it can be true: on the C64 even storing false (which
            // memset left) costs 40 bytes, a null check and the store.
            if (sizeof(nuint) == 8)
            {
                state->PerAllocation = mode is PageProtection.Overruns or PageProtection.Underruns;
                state->Underruns = mode == PageProtection.Underruns;
            }
            state->InitialSize = blockSize == 0 ? 4096 : blockSize;
            if (maxCapacity != 0 && state->InitialSize > maxCapacity)
                state->InitialSize = maxCapacity;
            state->MaxCapacity = maxCapacity;
            state->LastNormal = state->InitialSize;
            state->Poison = DebugChecks;
#if ZERO_DOTNET
            state->Name = Kept.Address(name); // real .NET: a GC handle, since the GC moves strings
#else
            state->Name = Unsafe.As<string?, nint>(ref name);
#endif
            state->ThrowOnOutOfMemory = throwOnOutOfMemory;

            // With a guard per allocation, every allocation gets a block of its own: the
            // first block is empty, so it takes nothing from maxCapacity.
            if (AddBlock(state, PerAllocation(state) ? 0 : state->InitialSize) == null)
            {
                CreateFailed(state);
                return default;
            }
        }
#if !ZERO_DOTNET
        // Listed until Destroy, for the report of what Main left behind.
        if (System.Runtime.LeakReport.Enabled)
        {
            // SAFETY: Create owns the state. The report keeps only its address.
            unsafe { state->Watched = System.Runtime.LeakReport.Add(state, System.Runtime.LeakReport.Arena, 0, name, 1); }
        }
#endif
        if (s_track != null)
            unsafe { s_track(state, member, line); } // SAFETY: created above, held until Destroy
        return new Arena { _state = state };
    }

    // Lib's own memory, kept for good on purpose (each thread's scratch
    // arena and format buffer, pools of blocks reused, never freed): off
    // the leak report's list (zerocore's LeakReport), as it isn't the
    // program's to free.
    internal static unsafe void KeptForGood(void* memory)
    {
#if !ZERO_DOTNET
        if (System.Runtime.LeakReport.Enabled)
            unsafe { System.Runtime.LeakReport.Remove(memory); } // SAFETY: only forgets the address
#endif
    }

    // The same for one of lib's arenas, which its Restores and Resets then
    // don't report to the growth watch either.
    internal static void KeptForGood(Arena arena)
    {
        if (s_untrack != null && arena._state != null)
            unsafe { s_untrack(arena._state); } // SAFETY: still live and owned by the thread
#if !ZERO_DOTNET
        if (System.Runtime.LeakReport.Enabled && arena._state != null)
        {
            unsafe { arena._state->Watched = false; } // SAFETY: a live arena's state
            unsafe { KeptForGood((void*)arena._state); } // SAFETY: only forgets the address
        }
#endif
    }

    // Create's first block failed: frees the state first, as with
    // throwOnOutOfMemory the throw goes to a waiting Catch.Run and nothing
    // would free it after. Out of line: kept out of Create's own code,
    // where it once cost CreateOwnScratch 400 bytes on the C64.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static unsafe void CreateFailed(State* state)
    {
        bool throws;
        string? named;
        unsafe
        {
            // SAFETY: Create's live state, freed here and not used after.
            throws = state->ThrowOnOutOfMemory;
            named = NameOf(state);
#if ZERO_DOTNET
            Kept.Free(state->Name);
#endif
            FreeState(state);
        }
        if (throws)
        {
            System.Runtime.RuntimeExports.ThrowOutOfMemoryIfCaught();
            FailNamed(named, "Arena: out of memory");
        }
    }

    /// <summary>
    /// Returns an arena that lives in <paramref name="size"/> bytes at
    /// <paramref name="memory"/> and never calls malloc or free: for a static
    /// array, stackalloc, or a region of RAM on a machine without a heap. The
    /// arena keeps its bookkeeping at the start of the buffer (about 150 bytes
    /// on 64-bit targets), and Capacity says what is left for allocations. It
    /// can't grow: an allocation
    /// that doesn't fit in what is left fails, as out of memory does (null, or
    /// an OutOfMemoryException with <paramref name="throwOnOutOfMemory"/>).
    /// Reset, Restore and Save work as usual; Destroy just ends the handle.
    /// Returns a not-created arena if the buffer is too small for the
    /// bookkeeping.
    /// </summary>
    /// <safety>
    /// The <paramref name="size"/> bytes at <paramref name="memory"/> must be
    /// writable, used for nothing else, and outlive the arena and everything
    /// allocated from it. For stackalloc, that means the arena must not be used
    /// after the method that allocated the buffer returns.
    /// </safety>
    public static unsafe Arena FromBuffer(void* memory, nuint size, string? name = null, bool throwOnOutOfMemory = false)
    {
        if (GuardsFromBuild)
            ApplyBuildGuards();
        byte* start = (byte*)memory;
        byte* aligned = AlignUp(start, DefaultAlign);
        nuint header = (nuint)(aligned - start) + StateSize + (nuint)sizeof(Block);
        if (memory == null || aligned < start || size <= header)
        {
            if (throwOnOutOfMemory)
            {
                // Too little memory for the arena, as an allocation it can't
                // hold: into a waiting Catch.Run too.
                System.Runtime.RuntimeExports.ThrowOutOfMemoryIfCaught();
                Environment.FailFast("Arena.FromBuffer: the buffer is too small for the arena's bookkeeping");
            }
            return default;
        }

        State* state = (State*)aligned;
        Block* block = (Block*)(aligned + StateSize);
        unsafe
        {
            // SAFETY: the caller promised size writable bytes at memory, and
            // the state, the block header and the data fit in them.
            memset(state, 0, (nuint)sizeof(State));
            nuint capacity = size - header;
            state->InitialSize = capacity;
            state->LastNormal = capacity;
            state->MaxCapacity = capacity;  // which also means no other block
            state->InBuffer = true;
            state->Poison = DebugChecks;
#if ZERO_DOTNET
            state->Name = Kept.Address(name); // real .NET: a GC handle, since the GC moves strings
#else
            state->Name = Unsafe.As<string?, nint>(ref name);
#endif
            state->ThrowOnOutOfMemory = throwOnOutOfMemory;

            block->Next = null;
            block->Start = (byte*)block + sizeof(Block);
            block->End = block->Start + capacity;
            block->Size = capacity;
            Poison(state, block->Start, block->End);

            state->First = block;
            state->Current = block;
            state->Ptr = block->Start;
            state->BlockCount = 1;
            state->Capacity = capacity;
            state->PeakCapacity = capacity;
        }
        return new Arena { _state = state };
    }

#if ZERO_DOTNET
    /// <summary>FromBuffer over an array, which real .NET's GC would move: pinned until Destroy.</summary>
    /// <safety>As for FromBuffer(void*, nuint), and the arena must be destroyed to let the array go.</safety>
    public static unsafe Arena FromBuffer(byte[] buffer, string? name = null, bool throwOnOutOfMemory = false,
        [CallerMemberName] string? member = null, [CallerLineNumber] int line = 0)
    {
        if (buffer == null)
            return default;
        GCHandle pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        Arena arena;
        try
        {
            unsafe { arena = FromBuffer((void*)pin.AddrOfPinnedObject(), (nuint)buffer.Length, name, throwOnOutOfMemory); } // SAFETY: pinned for as long as the arena lives
        }
        catch
        {
            // A buffer too small throws with throwOnOutOfMemory: the pin
            // would keep the array for good.
            unsafe { pin.Free(); } // SAFETY: made above, and nothing kept it
            throw;
        }
        if (arena._state == null)
            unsafe { pin.Free(); } // SAFETY: made above, and nothing kept it
        else
            unsafe
            {
                // SAFETY: the state FromBuffer just made.
                arena._state->Pinned = GCHandle.ToIntPtr(pin);
                if (s_track != null)
                    s_track(arena._state, member, line);
            }
        return arena;
    }
#endif

    /// <summary>FromBuffer over a span's memory.</summary>
    /// <safety>
    /// As for FromBuffer(void*, nuint): the span's memory must outlive the
    /// arena and everything allocated from it, and be used for nothing else.
    /// On real .NET (ZeroTarget=dotnet) it must also be memory the GC doesn't
    /// move: stackalloc, NativeMemory, a static struct's fixed buffer, or an
    /// array passed as an array (the overload above pins it). A span over a
    /// plain array is not: the GC moves the array and the arena keeps writing
    /// where it was.
    /// </safety>
    public static unsafe Arena FromBuffer(Span<byte> buffer, string? name = null, bool throwOnOutOfMemory = false)
    {
        unsafe
        {
            // SAFETY: the pointer and length come from the span; nothing moves
            // memory in zero mode, so the pointer stays valid after `fixed`,
            // for as long as the caller promised the memory lives.
            fixed (byte* p = buffer)
                return FromBuffer(p, (nuint)buffer.Length, name, throwOnOutOfMemory);
        }
    }

    // The state's size rounded up, so a buffer arena's block header and data
    // stay 16-byte aligned behind it.
    static nuint StateSize => ((nuint)sizeof(State) + (DefaultAlign - 1)) & ~(DefaultAlign - 1);

    public bool IsCreated => _state != null;

    // SAFETY (for every `unsafe` block reading _state below): a non-null _state
    // points at a live State unless the arena was destroyed, and Destroy is
    // unsafe: its caller promises no copy of the handle is used afterwards.

    public int BlockCount
    {
        get
        {
            if (_state == null)
                return 0;
            unsafe { return _state->BlockCount; }
        }
    }

    /// <summary>Bytes handed out, padding excluded.</summary>
    public nuint Used
    {
        get
        {
            if (_state == null)
                return 0;
            unsafe { return _state->Used; }
        }
    }

    /// <summary>The sum of all block sizes.</summary>
    public nuint Capacity
    {
        get
        {
            if (_state == null)
                return 0;
            unsafe { return _state->Capacity; }
        }
    }

    /// <summary>The highest Used has been since the arena was created. A good first block size.</summary>
    public nuint PeakUsed
    {
        get
        {
            if (_state == null)
                return 0;
            unsafe { return _state->PeakUsed; }
        }
    }

    /// <summary>The highest Capacity has been since the arena was created.</summary>
    public nuint PeakCapacity
    {
        get
        {
            if (_state == null)
                return 0;
            unsafe { return _state->PeakCapacity; }
        }
    }

    /// <summary>
    /// The most Capacity may reach: maxCapacity from Create, or what a
    /// FromBuffer arena holds. 0 means no limit.
    /// </summary>
    public nuint MaxCapacity
    {
        get
        {
            if (_state == null)
                return 0;
            unsafe { return _state->MaxCapacity; }
        }
    }

    /// <summary>The name given to Create, or null.</summary>
    public string? Name
    {
        get
        {
            if (_state == null)
                return null;
            unsafe { return NameOf(_state); }
        }
    }

    public nuint NextBlockSize => _state == null ? 0 : NextNormalSize(_state);

    public nuint CurrentBlockSize
    {
        get
        {
            if (_state == null)
                return 0;
            unsafe { return _state->Current->Size; }
        }
    }

    public nuint CurrentBlockFree
    {
        get
        {
            if (_state == null)
                return 0;
            unsafe { return (nuint)(_state->Current->End - _state->Ptr); }
        }
    }

    /// <summary>Returns <paramref name="size"/> bytes aligned to <paramref name="align"/>, or null.</summary>
    public void* Alloc(nuint size, nuint align = DefaultAlign, bool zero = true)
    {
        // Under DebugChecks, on targets with threads: claimed for this
        // operation (see NeedsClaim). Elsewhere a constant false: nothing.
        if (ThreadsChecked && NeedsClaim())
            return AllocClaimed(size, align, zero);
        State* state = _state;
        if (state == null || !ValidAlign(align))
            return null;

        unsafe
        {
            byte* p = AlignUp(state->Ptr, align);
            if (PerAllocation(state))
            {
                // A block of its own, next to a guard page; then the block
                // is full, so the next allocation gets one too.
                if (!TryPaddedSize(size, align, out _) || AddBlock(state, size, align) == null)
                    return OutOfMemory(state, size);
                p = state->Ptr;
                state->Ptr = state->Current->End;
                state->Used += size;
                if (state->Used > state->PeakUsed)
                    state->PeakUsed = state->Used;
                if (zero && size != 0)
                    memset(p, 0, size); // SAFETY: [p, p + size) lies inside the new block.
                return p;
            }
            if (!Fits(state->Ptr, p, state->Current->End, size))
            {
                // Worst-case padding in a fresh block.
                if (!TryPaddedSize(size, align, out nuint needed))
                    return OutOfMemory(state);

                // EndBlock can leave only a small part of maxCapacity.
                // Count the actual padding for a page-aligned end.
                if (Guarded(state) && align <= s_guardPage && size != 0)
                    needed = GuardedBlockSize(needed, align);

                nuint normal = NextNormalSize(state);
                // Under a limit, a normal block shrinks to what is left, so
                // the request fails only if it doesn't fit in that.
                if (state->MaxCapacity != 0 && normal > state->MaxCapacity - state->Capacity)
                    normal = state->MaxCapacity - state->Capacity;
                bool dedicated = needed > normal;

                nuint block = dedicated ? needed : normal;
                if (AddBlock(state, block) == null)
                    return OutOfMemory(state, block);

                if (!dedicated)
                {
                    state->PrevNormal = state->LastNormal;
                    state->LastNormal = normal;
                }
                p = AlignUp(state->Ptr, align);
            }

            state->Ptr = p + size;
            state->Used += size;
            if (state->Used > state->PeakUsed)
                state->PeakUsed = state->Used;

            if (zero && size != 0)
                memset(p, 0, size); // SAFETY: [p, p + size) lies inside the current block.

            return p;
        }
    }

    void* AllocClaimed(nuint size, nuint align, bool zero)
    {
        State* state = _state;
        bool mine;
        unsafe { mine = Claim(&state->Busy, state, ArenaTwoThreads); } // SAFETY: NeedsClaim saw a live state
        void* result = Alloc(size, align, zero); // sees this thread holding it: runs the body
        if (mine)
            unsafe { Unclaim(&state->Busy); } // SAFETY: as above
        return result;
    }

    public T* Alloc<T>(nuint align = DefaultAlign) where T : unmanaged
        => (T*)Alloc((nuint)sizeof(T), OwnAlign<T>(align));

    /// <summary>Returns room for <paramref name="count"/> elements, or null on overflow or OOM.</summary>
    public T* AllocArray<T>(int count, nuint align = DefaultAlign, bool zero = true) where T : unmanaged
    {
        if (!TryArrayBytes(count, (uint)sizeof(T), out nuint bytes))
            return null;

        return (T*)Alloc(bytes, OwnAlign<T>(align), zero);
    }

    /// <summary>Like AllocArray, wrapped in a span. Returns an empty span on failure.</summary>
    /// <safety>The span points into the arena. Don't use it after the memory is freed.</safety>
    public unsafe Span<T> AllocSpan<T>(int count, nuint align = DefaultAlign) where T : unmanaged
    {
        T* p = AllocArray<T>(count, align);
        if (p == null)
            return default;
        unsafe { return new Span<T>(p, count); }
    }

    /// <summary>
    /// Grows an allocation in place from <paramref name="oldSize"/> to
    /// <paramref name="newSize"/> bytes. This only works for the arena's most
    /// recent allocation, and only while its block has room; otherwise it returns
    /// false and changes nothing. The added bytes are not zeroed.
    /// </summary>
    /// <remarks>Lets a buffer that is still last in the arena grow without leaving its old copy behind.</remarks>
    public bool TryExtend(void* allocation, nuint oldSize, nuint newSize)
    {
        // Under DebugChecks, on targets with threads: claimed for this
        // operation (see NeedsClaim). Elsewhere a constant false: nothing.
        if (ThreadsChecked && NeedsClaim())
            return TryExtendClaimed(allocation, oldSize, newSize);
        State* state = _state;
        if (state == null)
            return false;

        unsafe
        {
            // Comparing addresses only; nothing is dereferenced through allocation.
            Block* block = state->Current;
            if (!CanExtend((byte*)allocation, oldSize, newSize, block->Start, state->Ptr, block->End))
                return false;

            state->Ptr = (byte*)allocation + newSize;
            state->Used += newSize - oldSize;
            if (state->Used > state->PeakUsed)
                state->PeakUsed = state->Used;
        }
        return true;
    }

    bool TryExtendClaimed(void* allocation, nuint oldSize, nuint newSize)
    {
        State* state = _state;
        bool mine;
        unsafe { mine = Claim(&state->Busy, state, ArenaTwoThreads); } // SAFETY: NeedsClaim saw a live state
        bool result = TryExtend(allocation, oldSize, newSize); // sees this thread holding it: runs the body
        if (mine)
            unsafe { Unclaim(&state->Busy); } // SAFETY: as above
        return result;
    }

    /// <summary>
    /// Whether <paramref name="pointer"/> points into memory this arena has
    /// handed out and not freed since. Approximate: padding between allocations
    /// counts as handed out.
    /// </summary>
    public bool IsLive(void* pointer) => IsLive(pointer, 1);

    /// <summary>
    /// Like IsLive(pointer), for all <paramref name="size"/> bytes from
    /// <paramref name="pointer"/>: false too if only the end of that range was
    /// freed, as happens to a buffer that grew in place after a Save() once the
    /// mark is restored.
    /// </summary>
    public bool IsLive(void* pointer, nuint size)
    {
        State* state = _state;
        if (state == null || pointer == null)
            return false;
        if (size == 0)
            size = 1;

        unsafe
        {
            // Comparing addresses only; nothing is dereferenced through pointer.
            byte* p = (byte*)pointer;
            for (Block* block = state->First; block != null; block = block->Next)
            {
                byte* end = block == state->Current ? state->Ptr : block->End;
                if (p >= block->Start && p < end)
                    return size <= (nuint)(end - p);
            }
        }
        return false;
    }

    const string BufferFreed = "Arena.DebugChecks: collection's buffer was freed (it grew after Save() and was used after Restore(), or its arena was reset)";

    /// <summary>
    /// For collections: under DebugChecks, ends the program if any of the
    /// <paramref name="size"/> bytes of <paramref name="buffer"/>, which the
    /// collection got from <paramref name="arena"/>, have been freed since.
    /// </summary>
    internal static void CheckLive(Arena arena, void* buffer, nuint size)
    {
        if (!DebugChecks)
            return;
#if ZERO_DOTNET
        arena = arena.OnAnyThread();
#endif
        // The collection's own header was freed and filled: its arena field is poison.
        if ((nuint)arena._state == PoisonPointer)
            Environment.FailFast("Arena.DebugChecks: collection used after its arena was reset or restored");
        if (arena._state != null && !arena.IsLive(buffer, size))
        {
            // SAFETY: the state is live; see the note above BlockCount.
            unsafe { Fail(arena._state, BufferFreed); }
        }
    }

    /// <summary>Remembers the arena's current position, for Restore().</summary>
    public Mark Save()
    {
        // Under DebugChecks, on targets with threads: claimed for this
        // operation (see NeedsClaim). Elsewhere a constant false: nothing.
        if (ThreadsChecked && NeedsClaim())
            return SaveClaimed();
        State* state = _state;
        if (state == null)
            return default;

        unsafe
        {
            // With guard pages, a mark ends the current block, so everything
            // allocated after it is in blocks of its own, which Restore
            // takes away whole.
            if (Guarded(state))
                EndBlock(state);

            return new Mark
            {
                Owner = state,
                Block = state->Current,
                Ptr = state->Ptr,
                Used = state->Used,
                LastNormal = state->LastNormal,
                PrevNormal = state->PrevNormal,
                Generation = state->Generation,
#if ZERO_DOTNET
                HandleCount = state->HandleCount,
#elif ZERO_SDK
                ScopeBlock = state->ScopeBlock,
                ScopePtr = state->ScopePtr,
#endif
            };
        }
    }

    Mark SaveClaimed()
    {
        State* state = _state;
        bool mine;
        unsafe { mine = Claim(&state->Busy, state, ArenaTwoThreads); } // SAFETY: NeedsClaim saw a live state
        Mark result = Save(); // sees this thread holding it: runs the body
        if (mine)
            unsafe { Unclaim(&state->Busy); } // SAFETY: as above
        return result;
    }

    /// <summary>
    /// Frees everything allocated since <paramref name="mark"/> was saved, and
    /// nothing from before it. Marks must be restored newest first: restoring a
    /// mark also ends every mark saved after it. A mark from another arena, from
    /// before a Reset(), or one that points past what the arena now holds (it was
    /// ended by restoring an older mark) ends the program. That last check can
    /// miss an ended mark once enough has been allocated again to cover its
    /// position; OpenScope() rules the mistake out instead.
    /// </summary>
    /// <safety>
    /// Every pointer, span and collection allocated since the mark becomes
    /// dangling. That includes the buffer of an older ArenaList, Dict or StrBuilder
    /// that grew after the mark: its new buffer is freed here while the
    /// collection still points at it, and later allocations overwrite it without
    /// any error. So between Save() and Restore(), only add to collections
    /// created after the mark. For temporary work that adds to long-lived
    /// collections, use a separate scratch arena instead.
    /// </safety>
    public unsafe void Restore(Mark mark)
    {
        // Under DebugChecks, on targets with threads: claimed for this
        // operation (see NeedsClaim). Elsewhere a constant false: nothing.
        if (ThreadsChecked && NeedsClaim())
        {
            unsafe { RestoreClaimed(mark); } // SAFETY: the caller's promise, passed on
            return;
        }
        State* state = _state;
        if (state == null)
            return;

        unsafe
        {
            if (mark.Owner != state || mark.Generation != state->Generation)
                Fail(state, "Arena.Restore: the mark doesn't belong to this arena's current contents");

            // Comparing addresses only: the mark's block is not read until it
            // has been found in the chain.
            Block* keep = state->First;
            while (keep != null && keep != (Block*)mark.Block)
                keep = keep->Next;
            if (keep == null || mark.Used > state->Used || (keep == state->Current && mark.Ptr > state->Ptr))
                Fail(state, "Arena.Restore: the mark was already freed by restoring an older one (restore marks newest first)");

#if ZERO_DOTNET
            FreeHandles(state, mark.HandleCount);
#elif ZERO_SDK
            // A scope that began since the mark is over, also if a throw left it.
            state->ScopeBlock = (Block*)mark.ScopeBlock;
            state->ScopePtr = mark.ScopePtr;
#endif
            if (state->BeforeFree != null)
                state->BeforeFree(state, &mark, false);

            // SAFETY: keep is in the chain; the blocks after it were added
            // since the mark and are freed once.
            Block* block = keep->Next;
            while (block != null)
            {
                Block* next = block->Next;
                state->BlockCount--;
                state->Capacity -= block->Size;
                FreeBlock(state, block, block->End, FreedByRestore);
                block = next;
            }
            keep->Next = null;
            // (With guard pages the mark is the end of its block: Save saw to
            // that, and nothing is left to fill.)
            Poison(state, mark.Ptr, keep == state->Current ? state->Ptr : keep->End);

            state->Current = keep;
            state->Ptr = mark.Ptr;
            state->Used = mark.Used;
            state->LastNormal = mark.LastNormal;
            state->PrevNormal = mark.PrevNormal;
#if !ZERO_DOTNET
            // Tells the growth watch the level this arena went back to.
            if (System.Runtime.LeakReport.Enabled && state->Watched)
                System.Runtime.LeakReport.Restored(state, (System.Runtime.LeakReport.Growth*)(state + 1), state->Used);
#endif
        }
    }

    unsafe void RestoreClaimed(Mark mark)
    {
        State* state = _state;
        bool mine;
        unsafe { mine = Claim(&state->Busy, state, ArenaTwoThreads); } // SAFETY: NeedsClaim saw a live state
        unsafe { Restore(mark); } // SAFETY: the caller's promise, passed on; sees this thread holding it, so runs the body
        if (mine)
            unsafe { Unclaim(&state->Busy); } // SAFETY: as above
    }

    /// <summary>
    /// Save() for a using block: leaving the block restores the mark, so the
    /// two can't be left unpaired or get out of order.
    /// <code>
    /// Arena.Scope temp;
    /// unsafe { temp = arena.OpenScope(); } // SAFETY: nothing from inside is used after the block
    /// using (temp)
    /// {
    ///     ... temporary allocations ...
    /// }
    /// </code>
    /// </summary>
    /// <safety>
    /// As for Restore: everything allocated inside the block dangles after it,
    /// including the buffer of an older collection that grew inside it.
    /// </safety>
    public unsafe Scope OpenScope() => new Scope { Arena = this, Mark = Save() };

    /// <summary>
    /// Until the returned scope is disposed, every object the program creates
    /// (new, boxing, closures, delegates, arrays, string concatenation) is
    /// allocated in this arena instead of with calloc, so resetting the arena
    /// frees it: ordinary C# stops leaking.
    /// <code>
    /// Arena frame = Arena.Create(64 * 1024);
    /// ObjectScope objects;
    /// unsafe { objects = frame.AllocateObjectsHere(); } // SAFETY: see below
    /// using (objects)
    /// {
    ///     ... code that allocates ...
    /// }
    /// unsafe { frame.Reset(); } // SAFETY: nothing from the frame is kept
    /// </code>
    /// Scopes nest: disposing one puts back whatever was in effect before it.
    /// The arena must outlive the scope. The scope applies only to the thread
    /// that opens it: other threads keep allocating as before.
    /// </summary>
    /// <safety>
    /// The objects die with the arena (Reset, Restore, Destroy), so no
    /// reference to one may be kept past that: not in a static field, not in an
    /// object from outside the scope. (What the compiler keeps for you is no
    /// concern: a C# lambda that captures nothing is made the first time it
    /// runs and cached in a static field, and the build sends it to the heap.
    /// Nor are static constructors: what one creates is allocated outside
    /// every scope, F#'s cached lambdas included.) With Arena.DebugChecks on when the
    /// arena was created, Reset, Restore and Destroy check every static field
    /// and stop the program if one points into the memory they are about to
    /// free. Statics pointing into memory that stays are fine: an object kept
    /// in a static from an arena that is never freed is no mistake.
    /// The compiler also caches delegates outside static fields: a lambda that
    /// captures a variable declared outside the scope is cached in the closure
    /// that holds that variable, an object from outside, and the check can't
    /// see that. Declare what a lambda inside the scope captures inside the
    /// scope too, or in a method called from it.
    /// </safety>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public unsafe ObjectScope AllocateObjectsHere()
    {
        if (_state == null)
            Environment.FailFast("Arena.AllocateObjectsHere: the arena was not created");
        // SAFETY: as AllocateObjectsHere's caller promised.
        unsafe { return StartObjects(3); }
    }

    // AllocateObjectsHere's work. frames: the library's calls between the
    // program and the leak report's Add (here: ScopeRecords.Take, this,
    // AllocateObjectsHere), none of them inlined, so the report's place for
    // the scope is where the program opened it; 0: not listed.
    [MethodImpl(MethodImplOptions.NoInlining)]
    unsafe ObjectScope StartObjects(int frames)
    {
        ObjectScope scope = default;
        scope.State = _state;
        scope.Open = true;
        unsafe
        {
            // SAFETY: ObjectAllocator only stores the pointers; AllocateObject
            // is given this arena's live state, which the caller keeps alive.
#if !ZERO_DOTNET
            if (_state->Poison && _state->BeforeFree == null)
                Interlocked.Increment(ref PendingObservers.CheckedArenas);
#endif
            _state->BeforeFree = &CheckObjectsBeforeFree;
            scope.Record = ScopeRecords.Take(frames);
            scope.Generation = scope.Record->Generation;
#if !ZERO_DOTNET
            System.Runtime.CompilerCache.ScopeOpened();
#endif
            System.Runtime.ObjectAllocator.Get(out scope.PreviousAllocate, out scope.PreviousContext);
#if ZERO_SDK
            scope.Record->State = _state;
            scope.Record->Parent = new AllocatorSetting
            {
                Allocate = scope.PreviousAllocate, Context = scope.PreviousContext
            };
            scope.Record->Opened = System.Runtime.ObjectAllocator.Snapshot.Open();
#endif
            System.Runtime.ObjectAllocator.Set(&AllocateObject, _state);
        }
        return scope;
    }

    /// <summary>
    /// AllocateObjectsHere() and OpenScope() in one: until the returned scope
    /// is disposed, every object the program creates is allocated in this
    /// arena, and disposing it frees them all, along with anything else
    /// allocated from the arena inside the block. Objects then live exactly
    /// as long as the using block, like stack variables:
    /// <code>
    /// Arena.ObjectScope objects;
    /// unsafe { objects = frame.OpenObjectScope(); } // SAFETY: see below
    /// using (objects)
    /// {
    ///     var items = new int[16];
    ///     string s = a + b;
    /// }   // items and s are freed here
    /// </code>
    /// The arena may hold longer-lived data from before the scope; only what
    /// was allocated inside it is freed.
    /// </summary>
    /// <safety>
    /// AllocateObjectsHere's rules and OpenScope's together: no reference to
    /// anything created inside may outlive the block (not in a static field,
    /// not in an object or closure from outside), and no collection created
    /// before the scope may grow inside it. Async work started inside (an
    /// async method that awaits, Task.Delay, Task.Run) must be awaited before
    /// the block ends: the library keeps it on a queue until it runs.
    /// </safety>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public unsafe ObjectScope OpenObjectScope()
    {
        // SAFETY: as OpenObjectScope's caller promised.
        unsafe { return OpenObjects(4); }
    }

    // OpenObjectScope's work; frames as for StartObjects (here: Take,
    // StartObjects, this, OpenObjectScope).
    [MethodImpl(MethodImplOptions.NoInlining)]
    unsafe ObjectScope OpenObjects(int frames)
    {
        if (_state == null)
            Environment.FailFast("Arena.OpenObjectScope: the arena was not created");
        Mark mark = Save();
        ObjectScope scope;
        // SAFETY: as in AllocateObjectsHere.
        unsafe { scope = StartObjects(frames); }
        scope.Mark = mark;
        scope.FreeOnDispose = true;
#if ZERO_SDK && !ZERO_DOTNET
        BeginScopeAt(scope);
#endif
        return scope;
    }

    // OpenObjectScope for F#'s arena { } (fsharp/control/Arena.fs). A builder
    // can't hold a ref struct (fsc refuses byref-like builders), and the
    // scope has to open when `arena frame` is evaluated, before the body's
    // closure is made (unoptimized fsc makes one: made first, it would be
    // outside the arena on every call). So the state goes from the builder to
    // Run as this plain struct, which Run turns back into the ObjectScope.
    internal struct OpenedObjects
    {
        internal delegate*<void*, nuint, void*> PreviousAllocate;
        internal void* PreviousContext;
        internal void* State;
        internal Mark Mark;
        internal ScopeRecord* Record; // as ObjectScope's
        internal uint Generation;
    }

    internal OpenedObjects OpenObjectsForBuilder()
    {
        ObjectScope scope;
        // SAFETY: the builder's Run closes it (ObjectsOpenedForBuilder), and
        // lets out only values that hold nothing from the arena. Not listed
        // for the leak report (0): the builder closes it, and the program's
        // frame is past the builder's, at no fixed depth.
        unsafe { scope = OpenObjects(0); }
        return new OpenedObjects
        {
            PreviousAllocate = scope.PreviousAllocate,
            PreviousContext = scope.PreviousContext,
            State = scope.State,
            Mark = scope.Mark,
            Record = scope.Record,
            Generation = scope.Generation,
        };
    }

    // The scope OpenObjectsForBuilder opened, to close. Stops the program if
    // it isn't the innermost one open (a builder kept and used again, or
    // after its scope closed).
    internal static ObjectScope ObjectsOpenedForBuilder(OpenedObjects opened)
    {
        bool current;
        unsafe
        {
            // SAFETY: only compares the allocator in effect with this scope's.
            System.Runtime.ObjectAllocator.Get(out var allocate, out var context);
            current = allocate == (delegate*<void*, nuint, void*>)&AllocateObject && context == opened.State;
        }
        if (!current)
            Environment.FailFast("arena { }: its scope isn't the one open; write `arena frame { ... }` in one piece, without keeping `arena frame` in a value");
        ObjectScope scope = default;
        scope.PreviousAllocate = opened.PreviousAllocate;
        scope.PreviousContext = opened.PreviousContext;
        scope.State = opened.State;
        scope.Mark = opened.Mark;
        scope.Record = opened.Record;
        scope.Generation = opened.Generation;
        scope.FreeOnDispose = true;
        scope.Open = true;
        return scope;
    }

    // Whether value, a reference, is an object allocated in the scope
    // OpenObjectsForBuilder opened: one closing that scope frees. For
    // Arena.DebugChecks in F#'s agents (fsharp/control): a message made in a
    // scope and still queued when it ends. A struct: false (it was copied;
    // references inside it aren't looked at).
    internal static bool IsInScope<T>(OpenedObjects scope, T value)
    {
        if (default(T) != null)
            return false; // a value type
        object? obj = value;
        if (obj == null)
            return false;
        unsafe
        {
            // SAFETY: compares addresses only. The scope's mark is the newest
            // still open (the caller is closing it), so its block is in the
            // chain, and the blocks after it were added since.
            byte* p = *(byte**)Unsafe.AsPointer(ref obj);
            State* state = (State*)scope.State;
            Block* block = (Block*)scope.Mark.Block;
            byte* start = scope.Mark.Ptr;
            while (block != null)
            {
                byte* end = block == state->Current ? state->Ptr : block->End;
                if (p >= start && p < end)
                    return true;
                block = block->Next;
                if (block != null)
                    start = block->Start;
            }
        }
        return false;
    }

    // After a throw inside F#'s Async.InArena: puts back the allocator from
    // before the scope but frees nothing, so the exception and what it points
    // at stay until the arena is reset (as with Catch.Run).
    internal static void LeaveObjectsForBuilder(OpenedObjects opened)
    {
        // SAFETY: the allocator in effect before the scope.
        unsafe { System.Runtime.ObjectAllocator.Set(opened.PreviousAllocate, opened.PreviousContext); }
        ScopeRecords.Close(opened.Record, opened.Generation);
    }

    // What says whether an object scope is still open, whichever copy of it
    // asks (`using (objects)` disposes a copy, and a scope may be closed
    // through one and disposed again through another). A record per open
    // scope, from calloc and never freed, only reused: each time it's given
    // back its Generation changes, so a copy of a scope closed already finds
    // it changed, even after a newer scope took the record. Open scopes need
    // not close in the order they opened: fibers each have their own.
    //
    // A scope opened inside a Catch.Run is on that Catch.Run's list, as an
    // open file is (Catch.cs): a throw that jumps past its Dispose gives the
    // record back there, so a loop of failing requests doesn't lose one per
    // throw.
    internal struct ScopeRecord
    {
        internal ScopeRecord* Next;  // on the free list
        internal Catch.Ticket Ticket; // its place on a Catch.Run's list, if any
        internal uint Generation;
#if ZERO_DOTNET
        // For a Temporary scope: its handle once asked for, the arena it
        // rewinds (null when closed), where to, and the scope around it.
        internal nuint BorrowId;
        internal void* BorrowState;
        internal Mark BorrowMark;
        internal ScopeRecord* PreviousTemporary;
        internal ScopeRecord* NextMade; // every record there is: set once
#endif
#if ZERO_SDK
        internal void* State;
        internal AllocatorSetting Parent;
        internal ulong Opened;
#endif
    }

#if ZERO_SDK && !ZERO_DOTNET
    // Notes where a scope that frees what is made in it begins. Restoring its
    // mark puts back the note of the scope around it.
    internal static void BeginScopeAt(ObjectScope scope)
    {
        // SAFETY: a scope that was just opened: its arena and record are its own.
        unsafe
        {
            State* state = (State*)scope.State;
            state->ScopeBlock = (Block*)scope.Mark.Block;
            state->ScopePtr = scope.Mark.Ptr;
        }
    }

    // Whether value is in this arena, and lives as long as what is made in it
    // now: an object from before the innermost scope lives longer.
    internal bool IsInInnermostScope(object value)
    {
        unsafe
        {
            // SAFETY: compares addresses only, along the arena's own blocks.
            byte* p = *(byte**)Unsafe.AsPointer(ref value);
            State* state = _state;
            if (state == null)
                return false; // no arena: the heap, or an allocator of the program's own
            bool begun = state->ScopeBlock == null;
            for (Block* block = state->First; block != null; block = block->Next)
            {
                byte* start = block->Start;
                if (block == state->ScopeBlock)
                {
                    begun = true;
                    start = state->ScopePtr;
                }
                byte* end = block == state->Current ? state->Ptr : block->End;
                if (begun && p >= start && p < end)
                    return true;
            }
        }
        return false;
    }
#endif

    // In a class of its own, so programs without object scopes don't lay out
    // the list (on the C64 statics sit in front of the heap).
    internal static class ScopeRecords
    {
        // The records not in use, every thread's: a list changed only by
        // atomic swaps. Taking empties it and puts back the rest, so no record
        // can be taken twice.
        static nint s_free;

        // The first record of the list, or null if it's empty now.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ScopeRecord* Pop()
        {
            unsafe
            {
                // SAFETY: records are never freed; a list taken with Exchange
                // is this thread's alone until it's put back.
                ScopeRecord* record = (ScopeRecord*)System.Threading.Interlocked.Exchange(ref s_free, 0);
#if ZERO_TEST_HOOKS
                if (ArenaTestHooks.ScopeListTaken != null)
                    ArenaTestHooks.ScopeListTaken();
#endif
                if (record != null)
                {
                    ScopeRecord* rest = record->Next;
                    // Usually still empty, and the rest goes back as it is.
                    if (rest != null && System.Threading.Interlocked.CompareExchange(ref s_free, (nint)rest, 0) != 0)
                    {
                        ScopeRecord* last = rest;
                        while (last->Next != null)
                            last = last->Next;
                        Push(rest, last);
                    }
                }
                return record;
            }
        }

        // For the targets with threads. While one takes, the others find the
        // list empty. Making a record each time that happens would leave the
        // list longer and longer, and slower to put back. So they look again.
        static class Shared
        {
            // The low half counts the threads taking now, the high half those
            // that are done.
            static int s_takers;
            const int Done = 0x10000;

            internal static ScopeRecord* Pop()
            {
                for (int tries = 0; ; tries++)
                {
                    int before = System.Threading.Interlocked.Increment(ref s_takers);
                    ScopeRecord* record = ScopeRecords.Pop();
                    int after = System.Threading.Interlocked.Add(ref s_takers, Done - 1);
                    // No other thread was taking at any time since before: the
                    // list has none. The tries are bounded, as the other
                    // thread may be stopped, or this be a signal handler that
                    // interrupted it.
                    if (record != null || tries == 1000
                        || ((ushort)before == 1 && after == unchecked(before + (Done - 1))))
                        return record;
#if ZERO_TEST_HOOKS
                    unsafe
                    {
                        // SAFETY: a test's static method
                        if (ArenaTestHooks.ScopeListBusy != null)
                            ArenaTestHooks.ScopeListBusy();
                    }
#endif
                    if (tries > 50)
                        LetOthersRun();
                }
            }
        }

        [System.Runtime.InteropServices.DllImport("libc")] static unsafe extern void* calloc(nuint count, nuint size);

        // frames: for the leak report, as StartObjects's.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static ScopeRecord* Take(int frames)
        {
            unsafe
            {
                // SAFETY: the record is this scope's until Close.
                ScopeRecord* record = ThreadsChecked ? Shared.Pop() : Pop();
                if (record == null)
                {
#if ZERO_TEST_HOOKS
                    System.Threading.Interlocked.Increment(ref ArenaTestHooks.ScopeRecordsMade);
#endif
                    // Bookkeeping, as Catch.Run's records are: straight from
                    // the C library, not counted as objects.
                    record = (ScopeRecord*)calloc(1, (nuint)sizeof(ScopeRecord));
                    if (record == null)
                        Environment.FailFast("Arena.AllocateObjectsHere: out of memory");
#if ZERO_DOTNET
                    ListMade(record);
#endif
                }
                record->Next = null;
#if ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
                // The SDK has local handlers and temporary scopes. A
                // scope must retire on the mark that owns its storage.
                Catch.EnsureScopeTracker();
                record->Ticket = Catch.Tracker.s_instance?.TrackScope((nint)record, &Abandoned) ?? default;
#else
                record->Ticket = Catch.Opened((nint)record, &Abandoned);
#endif
#if !ZERO_DOTNET
                if (System.Runtime.LeakReport.Enabled && frames > 0)
                    System.Runtime.LeakReport.Add(record, System.Runtime.LeakReport.Scope, 0, null, frames);
#endif
                return record;
            }
        }

        static void Push(ScopeRecord* first, ScopeRecord* last)
        {
            unsafe
            {
                // SAFETY: [first, last] is a chain no one else holds.
                nint head;
                do
                {
                    head = System.Threading.Volatile.Read(ref s_free);
                    last->Next = (ScopeRecord*)head;
                }
                while (System.Threading.Interlocked.CompareExchange(ref s_free, (nint)first, head) != head);
            }
        }

        // Whether the scope whose record and generation these are is open.
        internal static bool IsOpen(ScopeRecord* record, uint generation)
        {
            unsafe { return record != null && record->Generation == generation; } // SAFETY: never freed
        }

        // Closes the scope whose record and generation these are, if it is
        // still open: true then, false if it was closed already.
        internal static bool Close(ScopeRecord* record, uint generation)
        {
            if (!IsOpen(record, generation))
                return false;
            unsafe
            {
                // SAFETY: as in Take. Off its Catch.Run's list first, so no
                // throw gives it back too.
                Catch.Closing(record->Ticket);
#if ZERO_SDK
                System.Runtime.ObjectAllocator.Snapshot.Close(record->Opened, &AllocateObject,
                    record->State, record->Parent.Allocate, record->Parent.Context);
#endif
                record->Generation = generation + 1;
#if !ZERO_DOTNET
                if (System.Runtime.LeakReport.Enabled)
                    System.Runtime.LeakReport.Remove(record);
#endif
                Push(record, record);
                return true;
            }
        }

        // A Catch.Run's, for a scope a throw jumped out of: Catch.Run has
        // put back the allocator from before it.
        static void Abandoned(nint value)
        {
            unsafe
            {
                // SAFETY: value is a record Take listed, still open.
                ScopeRecord* record = (ScopeRecord*)value;
#if ZERO_DOTNET
                if (record->BorrowState != null)
                    AbandonTemporary(record);
#endif
                record->Generation++;
#if !ZERO_DOTNET
                if (System.Runtime.LeakReport.Enabled)
                    System.Runtime.LeakReport.Remove(record);
#endif
                Push(record, record);
            }
        }
    }

    // The object allocator in effect, as a value F#'s async code keeps across
    // waits (fsharp/control/Control.fs): a computation in Async.InArena
    // allocates in the arena in each of its pieces, and the objects for its
    // waits come from where it started.
    internal struct AllocatorSetting
    {
        internal delegate*<void*, nuint, void*> Allocate;
        internal void* Context;
    }

    // The arena objects made under setting go to, or default.
    internal static Arena Of(AllocatorSetting setting)
    {
        unsafe
        {
            // SAFETY: AllocateObject's context is an arena's state.
            delegate*<void*, nuint, void*> inArena = &AllocateObject;
            return setting.Allocate == inArena ? new Arena { _state = (State*)setting.Context } : default;
        }
    }

    // Whether objects made under setting go to this arena.
    internal readonly bool Allocates(AllocatorSetting setting)
    {
        unsafe { return setting.Context == _state; } // SAFETY: compared only
    }

    internal static AllocatorSetting CurrentAllocator()
    {
        AllocatorSetting setting = default;
        // SAFETY: only reads the setting.
        unsafe { System.Runtime.ObjectAllocator.Get(out setting.Allocate, out setting.Context); }
        return setting;
    }

    // Puts a setting from CurrentAllocator back.
    internal static void SetAllocator(AllocatorSetting setting)
    {
        // SAFETY: a setting CurrentAllocator read, whose arena (if any) the
        // caller keeps alive while it's in effect.
        unsafe { System.Runtime.ObjectAllocator.Set(setting.Allocate, setting.Context); }
    }

    // A copy of text made by that allocator.
    internal static string? CopyStringWith(AllocatorSetting setting, string text)
    {
        if (text == null)
            return null;
        AllocatorSetting current = CurrentAllocator();
        SetAllocator(setting);
        string copy = string.Concat(text, null); // a new string, always
        SetAllocator(current);
        return copy;
    }

    // ObjectAllocator's function: objects are zeroed and 8-byte aligned (a
    // long or double in an object needs it on 32-bit targets).
    static unsafe void* AllocateObject(void* context, nuint size)
    {
#if ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
        // Test only. Fail the caller's first allocation after a helper suspends.
        unsafe
        {
            // SAFETY: AllocateObjectsHere installed this live arena state.
            if ((TestJoinFailure || TestFileJoinFailure) && ((State*)context)->FailNextJoinAllocation)
            {
                ((State*)context)->FailNextJoinAllocation = false;
                return null;
            }
        }
#endif
        return new Arena { _state = (State*)context }.Alloc(size, 8, zero: true);
    }

    /// <summary>
    /// From AllocateObjectsHere or OpenObjectScope, for a using block: disposing
    /// it puts back the allocator that was in effect before, and for
    /// OpenObjectScope frees what was allocated inside.
    /// </summary>
    public ref struct ObjectScope : System.IDisposable
    {
        internal delegate*<void*, nuint, void*> PreviousAllocate;
        internal void* PreviousContext;
        internal void* State; // the arena's State*
        internal Mark Mark;
        internal bool FreeOnDispose; // from OpenObjectScope
        internal bool Open;          // until the first Dispose of this copy
        internal ScopeRecord* Record; // whether the scope is open, for every copy
        internal uint Generation;     // the Record's when the scope opened

        /// <summary>
        /// A copy of <paramref name="text"/> made outside the scope, by the
        /// allocator in effect before it, so it outlives the scope: how a
        /// string made inside gets out. Null stays null.
        /// <code>
        /// string name;
        /// using (objects) { name = objects.CopyOut(first + " " + last); }
        /// </code>
        /// </summary>
        [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
        public readonly string? CopyOut(string? text)
        {
            if (!Open || !ScopeRecords.IsOpen(Record, Generation))
                Environment.FailFast("Arena.ObjectScope.CopyOut: the scope is closed");
            if (text == null)
                return null;
            unsafe
            {
                // SAFETY: the allocator before the scope, then this scope's
                // again, as Dispose and AllocateObjectsHere set them.
                System.Runtime.ObjectAllocator.Get(out var allocate, out var context);
                System.Runtime.ObjectAllocator.Set(PreviousAllocate, PreviousContext);
                string copy = string.Concat(text, null); // a new string, always
                System.Runtime.ObjectAllocator.Set(allocate, context);
                return copy;
            }
        }

        /// <summary>
        /// Puts back the previous allocator. From OpenObjectScope, then frees
        /// everything allocated inside. A second Dispose, or one of a scope
        /// that was never opened, does nothing, on any copy of the scope:
        /// after <c>using (objects) { }</c>, <c>objects.Dispose()</c> too.
        /// </summary>
        public void Dispose()
        {
            if (!Open)
                return;
            Open = false;
            if (!ScopeRecords.Close(Record, Generation))
                return; // closed already, through another copy
            // SAFETY: puts back what AllocateObjectsHere found.
            unsafe { System.Runtime.ObjectAllocator.Set(PreviousAllocate, PreviousContext); }
            if (FreeOnDispose)
            {
                // SAFETY: OpenObjectScope's caller promised that nothing created
                // inside the scope is used after it.
                unsafe { new Arena { _state = (State*)State }.Restore(Mark); }
            }
        }
    }

    // Set by lib/Tasks.cs the first time it queues work, so programs without
    // async code don't link the check: what of this thread's queued async
    // work (a continuation, a task observer or a pending Task.Delay) lies in
    // [start, end), or null. In a class of its own: a static of Arena is laid
    // out in every program that uses Arena, and on the C64 statics sit in
    // front of the heap (SmallScratch has almost none to spare, #216). Where
    // nothing sets it, the reads fold to null and the class drops out.
    internal static class QueuedWork
    {
        internal static delegate*<byte*, byte*, string?> s_into;        // async methods, Task.Delay (lib/Tasks.cs)
#if !ZERO_DOTNET
        internal static delegate*<byte*, byte*, string?> s_observers;
        internal static delegate*<byte*, byte*, string?> s_deferred;
#endif
        internal static delegate*<byte*, byte*, string?> s_threadCalls; // Task.RunOnThread (lib/ThreadTasks.cs)
        internal static delegate*<byte*, byte*, string?> s_fileJobs;    // async file I/O (lib/FileAsync.cs)
    }

#if !ZERO_DOTNET
    // Before an await can join the ready queue it may spend a long time
    // on another task's observer list. Keep just the addresses on this
    // thread, as tasks are thread-bound. No fields on tasks or observers.
    // On .NET these objects are on the GC heap and can move.
    internal static class PendingObservers
    {
        // Open addressing, at most half full. Completing WhenAll in input
        // order mustn't walk all the other observers for each removal.
        struct Table
        {
            internal nuint* Slots; // 0 is empty
            internal nuint Capacity;
            internal nuint Count;

            // Fibonacci hashing, as in ArenaCopy. Adjacent objects have
            // several low bits in common.
            readonly nuint Home(nuint address)
                => (nuint)(((ulong)address >> 2) * 0x9E3779B97F4A7C15UL >> 32) & (Capacity - 1);

            internal readonly nuint Find(nuint address)
            {
                unsafe
                {
                    // SAFETY: power-of-two capacity with at least one empty slot.
                    nuint i = Home(address);
                    while (Slots[i] != 0 && Slots[i] != address)
                        i = (i + 1) & (Capacity - 1);
                    return i;
                }
            }

            internal void Grow()
            {
                unsafe
                {
                    // SAFETY: only this thread uses either table.
                    Table old = this;
                    Capacity = old.Capacity == 0 ? 8u : old.Capacity * 2;
                    if (Capacity == 0 || Capacity > MaxSize / (nuint)sizeof(nuint))
                        Environment.FailFast(OutOfSpace);
                    Slots = (nuint*)calloc(Capacity, (nuint)sizeof(nuint));
                    if (Slots == null)
                        Environment.FailFast(OutOfSpace);
                    for (nuint i = 0; i < old.Capacity; i++)
                    {
                        nuint address = old.Slots[i];
                        if (address != 0)
                            Slots[Find(address)] = address;
                    }
                    free(old.Slots);
                }
            }

            internal void Remove(nuint address)
            {
                unsafe
                {
                    // SAFETY: Find and the mask keep indices within Slots.
                    nuint hole = Find(address);
                    if (Slots[hole] == 0)
                        return; // registered before checks started
                    if (--Count == 0)
                    {
                        free(Slots);
                        this = default;
                        return;
                    }
                    // Move only entries whose probe passed through the hole.
                    // Distances wrap at the end of the table.
                    nuint mask = Capacity - 1;
                    for (nuint i = (hole + 1) & mask; Slots[i] != 0; i = (i + 1) & mask)
                    {
                        nuint home = Home(Slots[i]);
                        if (((hole - home) & mask) < ((i - home) & mask))
                        {
                            Slots[hole] = Slots[i];
                            hole = i;
                        }
                    }
                    Slots[hole] = 0;
                }
            }
        }

        const string OutOfSpace = "Arena.DebugChecks: out of memory tracking task observers";

        // From the arena's first object scope through Destroy. A method
        // may suspend again outside the scope, or after DebugChecks was
        // turned off for subsequently created arenas.
        internal static int CheckedArenas;
        [ThreadStatic] static Table t_pending;

        internal static void Add(object observer)
        {
            if (Volatile.Read(ref CheckedArenas) == 0)
                return;
            unsafe
            {
                // SAFETY: compare addresses only. Each observer can be
                // linked to just one task at a time through Observer.Next.
                ref Table table = ref t_pending;
                if (table.Count == table.Capacity / 2)
                    table.Grow();
                nuint address = Unsafe.As<object, nuint>(ref observer);
                table.Slots[table.Find(address)] = address;
                table.Count++;
                QueuedWork.s_observers = &WaitingInto;
            }
        }

        internal static void Remove(object observer)
        {
            // The last checked arena may have gone since registration.
            if (QueuedWork.s_observers == null || t_pending.Count == 0)
                return;
            unsafe
            {
                // SAFETY: remove by address before the callback can reuse it.
                t_pending.Remove(Unsafe.As<object, nuint>(ref observer));
            }
        }

        static string? WaitingInto(byte* start, byte* end)
        {
            unsafe
            {
                // SAFETY: no callbacks or table changes during this scan.
                Table table = t_pending;
                for (nuint i = 0; i < table.Capacity; i++)
                    if (table.Slots[i] >= (nuint)start && table.Slots[i] < (nuint)end)
                        return "a task observer";
            }
            return null;
        }
    }
#endif

    // State.BeforeFree for an arena an object scope has used, before Restore
    // frees what came after `mark` (null: Reset or Destroy, everything).
    // Destroy: stops the program if this thread's open scope still sends
    // objects here. With debug checks on: stops it if a static field,
    // current culture, or this thread's unfinished async work (a continuation,
    // task observer, Task.Delay, Task.RunOnThread call or async file operation)
    // points into memory about to be freed. Only an object created inside an
    // object scope can make that happen; statics that point into memory that
    // stays are fine.
    static unsafe void CheckObjectsBeforeFree(State* state, Mark* mark, bool destroying)
    {
        unsafe
        {
            string name = mark != null ? "Arena.Restore" : destroying ? "Arena.Destroy" : "Arena.Reset";
            if (destroying)
            {
                System.Runtime.ObjectAllocator.Get(out _, out void* current);
                if (current == state)
                    Fail(state, name + ": the arena is in use by an object scope that is still open on this thread");
            }
#if ZERO_SDK
            // A finally can rewind this arena before the enclosing catch
            // runs. A tracked LockOwner can be inside the discarded tail.
            if (Catch.ReleaseLocksIn != null)
            {
                Block* first = mark == null ? state->First : (Block*)mark->Block;
                for (Block* b = first; b != null; b = b->Next)
                {
                    byte* low = mark != null && b == first ? mark->Ptr : b->Start;
                    byte* high = b == state->Current ? state->Ptr : b->End;
                    if (low < high) Catch.ReleaseLocksIn(low, high);
                }
            }
#endif
            if (!state->Poison)
                return;
#if !ZERO_DOTNET
            if (destroying)
                Interlocked.Decrement(ref PendingObservers.CheckedArenas);
#endif
            // SAFETY: Restore has checked that the mark's block is in the
            // chain and its pointer inside it.
            Block* block = mark != null ? (Block*)mark->Block : state->First;
            byte* from = mark != null ? mark->Ptr : null;
            for (; block != null; block = block->Next, from = null)
            {
                byte* start = from != null ? from : block->Start;
                byte* end = block == state->Current ? state->Ptr : block->End;
                if (start < end && System.Runtime.ObjectAllocator.StaticsReferInto(start, end))
                    // FailFast keeps 255 bytes: keep this short.
                    Fail(state, name + ": a static field points at an object it is about to free, such as "
                        + "a cache filled in an object scope (make it in ObjectAllocator.Lasting()).");
#if !ZERO_DOTNET
                string? local = start < end ? System.Runtime.ObjectAllocator.FlowReferInto(start, end) : null;
                if (local != null)
                    Fail(state, name + ": " + local + " points at an object it is about to free. Restore the previous value and finish child work before the scope ends.");
#endif
                // Each set by the first use of what it looks at.
                string? work = null;
                if (start < end && QueuedWork.s_into != null)
                    work = QueuedWork.s_into(start, end);
#if !ZERO_DOTNET
                if (work == null && start < end && QueuedWork.s_observers != null)
                    work = QueuedWork.s_observers(start, end);
                if (start < end && QueuedWork.s_deferred != null)
                {
                    string? problem = QueuedWork.s_deferred(start, end);
                    if (problem != null)
                        Fail(state, name + problem);
                }
#endif
                if (work == null && start < end && QueuedWork.s_threadCalls != null)
                    work = QueuedWork.s_threadCalls(start, end);
                if (work == null && start < end && QueuedWork.s_fileJobs != null)
                    work = QueuedWork.s_fileJobs(start, end);
                if (work != null)
                    Fail(state, name + ": " + work + " hasn't finished, and memory it uses is about to be freed. Await it first.");
            }
        }
    }

    /// <summary>
    /// Prints the arena's name, how full it is and its blocks to standard output:
    /// <code>
    /// Arena "frame": 920 of 1152 bytes used (peak 920 of 1152), 3 blocks
    ///   block 1: 128 bytes
    ///   block 2: 256 bytes
    ///   block 3: 768 bytes, 88 free (current)
    /// </code>
    /// Many small blocks mean the first block is too small for the workload;
    /// PeakUsed is the size that would have held everything.
    /// </summary>
    public void Dump()
    {
        State* state = _state;
        if (state == null)
        {
            Out.Line("Arena: not created");
            return;
        }

        unsafe
        {
            // SAFETY: the state is live (see above) and its blocks are read, not written.
            string? name = NameOf(state);
            Out.Write("Arena");
            if (name != null)
            {
                Out.Write(" \"");
                Out.Write(name);
                Out.Write("\"");
            }
            Out.Write(": ");
            Out.Write((long)state->Used);
            Out.Write(" of ");
            Out.Write((long)state->Capacity);
            Out.Write(" bytes used (peak ");
            Out.Write((long)state->PeakUsed);
            Out.Write(" of ");
            Out.Write((long)state->PeakCapacity);
            Out.Write("), ");
            Out.Write(state->BlockCount);
            Out.Write(state->BlockCount == 1 ? " block" : " blocks");
            if (state->InBuffer)
                Out.Write(", in a buffer");
            else if (state->MaxCapacity != 0)
            {
                Out.Write(", limit ");
                Out.Write((long)state->MaxCapacity);
            }
            Out.Line();

            int index = 1;
            for (Block* block = state->First; block != null; block = block->Next)
            {
                Out.Write("  block ");
                Out.Write(index++);
                Out.Write(": ");
                Out.Write((long)block->Size);
                Out.Write(" bytes");
                if (block == state->Current)
                {
                    Out.Write(", ");
                    Out.Write((long)(block->End - state->Ptr));
                    Out.Write(" free (current)");
                }
                Out.Line();
            }
        }
    }

    /// <summary>
    /// Frees every allocation at once. With <paramref name="keepCapacity"/> the blocks are
    /// merged into a single block of the same total size; otherwise the arena shrinks back
    /// to one initial-size block and the growth sequence restarts.
    /// </summary>
    /// <safety>Every pointer, span and collection that points into the arena becomes dangling.</safety>
    public unsafe void Reset(bool keepCapacity = true)
    {
        // Under DebugChecks, on targets with threads: claimed for this
        // operation (see NeedsClaim). Elsewhere a constant false: nothing.
        if (ThreadsChecked && NeedsClaim())
        {
            unsafe { ResetClaimed(keepCapacity); } // SAFETY: the caller's promise, passed on
            return;
        }
        State* state = _state;
        if (state == null)
            return;

        unsafe
        {
#if ZERO_DOTNET
            FreeHandles(state, 0);
#elif ZERO_SDK
            state->ScopeBlock = null;
            state->ScopePtr = null;
#endif
            if (state->BeforeFree != null)
                state->BeforeFree(state, null, false);
            state->Used = 0;
            state->Generation++;
#if !ZERO_DOTNET
            if (System.Runtime.LeakReport.Enabled && state->Watched)
                System.Runtime.LeakReport.Restored(state, (System.Runtime.LeakReport.Growth*)(state + 1), 0);
#endif

            // With guard pages the block is never used again: the arena gets
            // new pages below.
            if (!Guarded(state) && state->BlockCount == 1 && (keepCapacity || state->Capacity == state->InitialSize))
            {
                Poison(state, state->First->Start, state->Ptr);
                state->Ptr = state->First->Start;
                if (!keepCapacity)
                {
                    state->LastNormal = state->InitialSize;
                    state->PrevNormal = 0;
                }
                return;
            }

            nuint total = state->Capacity;
            // Save, with guard pages, takes the rest of a block out of the
            // capacity. With a guard per allocation, every allocation gets a block of
            // its own: the one after Reset is empty, like Create's.
            if (total < state->InitialSize && Guarded(state))
                total = state->InitialSize;
            if (PerAllocation(state))
                total = 0;
            FreeAllBlocks(state, FreedByReset);

            if (keepCapacity && AddBlock(state, total) != null)
            {
                state->LastNormal = total;
                state->PrevNormal = 0;
                return;
            }

            // Shrink back (or fall back when the merged block can't be allocated).
            state->LastNormal = state->InitialSize;
            state->PrevNormal = 0;
            if (AddBlock(state, PerAllocation(state) ? 0 : state->InitialSize) == null)
                Fail(state, "Arena.Reset: out of memory");
        }
    }

    unsafe void ResetClaimed(bool keepCapacity)
    {
        State* state = _state;
        bool mine;
        unsafe { mine = Claim(&state->Busy, state, ArenaTwoThreads); } // SAFETY: NeedsClaim saw a live state
        unsafe { Reset(keepCapacity); } // SAFETY: the caller's promise, passed on; sees this thread holding it, so runs the body
        if (mine)
            unsafe { Unclaim(&state->Busy); } // SAFETY: as above
    }

    /// <summary>Returns all memory to the system. This handle becomes not-created.</summary>
    /// <safety>
    /// Every pointer, span and collection that points into the arena becomes
    /// dangling, and so does every other copy of this handle.
    /// </safety>
    public unsafe void Destroy()
    {
        State* state = _state;
        if (state == null)
            return;
        // Under DebugChecks: no other thread may be inside. Not released,
        // as the state is freed below, but off the list of held claims: a
        // later throw would give back a busy word in freed memory.
        unsafe
        {
            // SAFETY: a non-null state is live.
            if (ThreadsChecked && state->Poison && Claim(&state->Busy, state, ArenaTwoThreads))
                Forget(&state->Busy);
        }

#if !ZERO_DOTNET
        if (System.Runtime.LeakReport.Enabled)
            unsafe { System.Runtime.LeakReport.Remove(state); } // SAFETY: only forgets the address
#endif
        unsafe
        {
            if (state->BeforeFree != null)
                state->BeforeFree(state, null, true);
            if (s_untrack != null)
                s_untrack(state);
#if ZERO_DOTNET
            // The GC handles this arena holds: its name, the array under it,
            // and those for references in its memory.
            FreeHandles(state, 0);
            if (state->Handles != null)
                unsafe { NativeMemory.Free(state->Handles); } // SAFETY: from NativeMemory.Realloc in KeepObject, freed once
            state->Handles = null;
            Kept.Free(state->Name);
            state->Name = 0;
            nint pinned = state->Pinned;
            state->Pinned = 0;
#endif
            if (state->InBuffer)
            {
                // The memory is the caller's: nothing to free, but a stale
                // pointer into it should still stand out.
                Poison(state, state->First->Start, state->Ptr);
#if ZERO_DOTNET
                if (pinned != 0)
                    unsafe { GCHandle.FromIntPtr(pinned).Free(); } // SAFETY: from FromBuffer(byte[]), freed once
#endif
            }
            else
            {
                // SAFETY: the state and its blocks come from malloc and are freed exactly once here.
                FreeAllBlocks(state, FreedByDestroy);
                FreeState(state);
            }
        }
        _state = null;
    }

#if ZERO_DOTNET
    /// <summary>
    /// On .NET, where the GC moves objects and frees what it sees nothing refer
    /// to: a GC handle for <paramref name="value"/>, as a number to store in this
    /// arena's memory (RefList, RefDict). It lasts as long as that memory: Restore
    /// past this point, Reset and Destroy free it. 0 for null, or if the arena
    /// isn't created.
    /// </summary>
    // How many handles KeepObject has out (dotnet/'s checks).
    internal int KeptHandleCount { get { unsafe { return _state == null ? 0 : _state->HandleCount; } } } // SAFETY: a created arena's state

    internal nint KeepObject(object? value)
    {
        State* state = _state;
        if (value is null || state == null)
            return 0;
        unsafe
        {
            if (state->HandleCount == state->HandleCapacity)
            {
                int capacity = state->HandleCapacity == 0 ? 16 : state->HandleCapacity * 2;
                // SAFETY: Handles is null or from an earlier Realloc of HandleCapacity entries.
                state->Handles = (nint*)NativeMemory.Realloc(state->Handles, (nuint)capacity * (nuint)sizeof(nint));
                state->HandleCapacity = capacity;
            }
            nint handle = GCHandle.ToIntPtr(GCHandle.Alloc(value));
            state->Handles[state->HandleCount++] = handle;
            return handle;
        }
    }

    /// <summary>
    /// Lets go of the object behind a handle from KeepObject (an item removed or
    /// overwritten): the GC may free it now. The handle itself is freed with
    /// the arena's memory.
    /// </summary>
    internal static void LetGo(nint handle)
    {
        if (handle != 0)
        {
            GCHandle kept;
            unsafe { kept = GCHandle.FromIntPtr(handle); } // SAFETY: from KeepObject, not yet freed
            kept.Target = null;
        }
    }

    // Frees the handles taken since there were `keep` of them.
    static unsafe void FreeHandles(State* state, int keep)
    {
        unsafe
        {
            while (state->HandleCount > keep)
            {
                // SAFETY: each entry is a handle from KeepObject, freed once as it leaves the stack.
                GCHandle.FromIntPtr(state->Handles[--state->HandleCount]).Free();
            }
        }
    }
#endif

    // For Save() with guard pages: ends the current block where the arena
    // stands, so the next allocation gets a new block. The whole pages
    // nothing was allocated in go back to the system; the bytes left on the
    // last page in use are never handed out. Neither counts as capacity any
    // more, so a block's Size is then what it holds, and a maxCapacity stays
    // a limit on memory the arena can still use.
    static unsafe void EndBlock(State* state)
    {
        unsafe
        {
            // SAFETY: callers pass a live, guarded state. A guarded block
            // ends on a page boundary, so the cut is inside it.
            Block* block = state->Current;
            byte* ptr = state->Ptr;
            if (ptr == block->End)
                return;
            byte* cut = AlignUp(ptr, s_guardPage);
            if (cut < block->End)
                s_guardRetire(state, cut, block->End, NeverHandedOut);
            nuint left = (nuint)(block->End - ptr);
            block->End = cut;
            block->Size -= left;
            state->Capacity -= left;
            state->Ptr = cut;
            // The block isn't full, so the next one isn't a step up: it gets
            // the last one's size, and growth starts again from there.
            // Otherwise a loop that saves, allocates outside the scope and
            // restores (the mark keeps the grown size) takes one step of the
            // Fibonacci growth a pass: a terabyte of blocks after 40 passes.
            state->PrevNormal = 0;
        }
    }

    // Frees a state whose blocks are gone.
    static unsafe void FreeState(State* state)
    {
        unsafe
        {
            // SAFETY: the state came from s_guardMap or malloc in Create, and
            // is freed once.
            if (Guarded(state))
                s_guardRetire(state, (byte*)state, (byte*)state + GuardPageUp(CreatedStateSize), DestroyedArena);
            else
                free(state);
        }
    }

    // Frees one block, of which [Start, usedEnd) may have been handed out.
    static unsafe void FreeBlock(State* state, Block* block, byte* usedEnd, int what)
    {
        unsafe
        {
            // SAFETY: the block came from s_guardMap or malloc in AddBlock,
            // and its callers free it once.
            if (Guarded(state))
            {
                s_guardRetire(state, (byte*)block, AlignUp(block->End, s_guardPage), what);
                return;
            }
            Poison(state, block->Start, usedEnd);
            free(block);
        }
    }

    static unsafe void FreeAllBlocks(State* state, int what)
    {
        unsafe
        {
            // SAFETY: blocks come from malloc in AddBlock and are freed exactly once here.
            Block* block = state->First;
            while (block != null)
            {
                Block* next = block->Next;
                FreeBlock(state, block, block == state->Current ? state->Ptr : block->End, what);
                block = next;
            }
            state->First = null;
            state->Current = null;
            state->Ptr = null;
            state->BlockCount = 0;
            state->Capacity = 0;
        }
    }

    // align: alignment of the data for a guard per allocation.
    static unsafe Block* AddBlock(State* state, nuint size, nuint align = 1)
    {
        nuint bytes;
        unsafe
        {
            // SAFETY: callers pass a live state.
            if (!TryBlockBytes(size, (nuint)sizeof(Block), state->Capacity, state->MaxCapacity, out bytes))
                return null; // over the limit: leave the arena exactly as it was
        }

        byte* memory;
        byte* start;
        if (Guarded(state))
        {
            // For underruns put the header on a separate page. The data
            // starts on a page boundary, even with a larger alignment:
            // [header + padding][no access][data + final page padding].
            bool before;
            unsafe { before = state->Underruns; } // SAFETY: live state
            bool after = PerAllocation(state) && !before;
            nuint padding = before ? (align > s_guardPage ? align : s_guardPage) - s_guardPage : align - 1;
            nuint overhead = before ? 2 * s_guardPage : (nuint)sizeof(Block) + (after ? s_guardPage : 0);
            if (padding > MaxSize - overhead - (s_guardPage - 1) ||
                size > MaxSize - overhead - padding - (s_guardPage - 1))
                return null;
            nuint mapped = GuardPageUp(overhead + padding + size);
            unsafe { memory = s_guardMap(mapped); } // SAFETY: ArenaGuard.cs's MapPages.
            if (memory == null)
                return null;
            byte* end = memory + mapped;
            if (before)
            {
                start = AlignUp(memory + 2 * s_guardPage, align);
                byte* tail = start + GuardPageUp(size);
                unsafe
                {
                    // SAFETY: the mapping includes both pages before start.
                    s_guardRetire(state, start - s_guardPage, start, BeforeStart);
                    if (tail < end)
                        s_guardRetire(state, tail, end, NeverHandedOut);
                }
            }
            else
            {
                byte* limit = after ? end - s_guardPage : end;
                start = (byte*)((nuint)(limit - size) & ~(align - 1));
                if (after)
                {
                    // An alignment larger than a page can leave several
                    // whole pages after the allocation. Retire all of them.
                    byte* tail = AlignUp(start + size, s_guardPage);
                    unsafe { s_guardRetire(state, tail, end, PastTheEnd); } // SAFETY: pages just mapped
                }
            }
        }
        else
        {
            memory = (byte*)malloc(bytes);
            start = memory + sizeof(Block);
        }
        if (memory == null)
            return null; // leave the arena exactly as it was

        Block* block = (Block*)memory;
        unsafe
        {
            // SAFETY: memory holds sizeof(Block) + size bytes, and the size
            // bytes from start are the last of them.
            block->Next = null;
            block->Start = start;
            block->End = block->Start + size;
            block->Size = size;
            Poison(state, block->Start, block->End);

            if (state->Current == null)
                state->First = block;
            else
                state->Current->Next = block;

            state->Ptr = block->Start;
            state->Current = block;
            state->BlockCount++;
            state->Capacity += size;
            if (state->Capacity > state->PeakCapacity)
                state->PeakCapacity = state->Capacity;
        }
        return block;
    }

    static unsafe string? NameOf(State* state)
    {
        // SAFETY: Name holds null or the address of the string given to Create,
        // which the caller keeps alive. In zero mode a reference is its address.
#if ZERO_DOTNET
        unsafe { return (string?)Kept.Object(state->Name); }
#else
        unsafe { return Unsafe.As<nint, string?>(ref state->Name); }
#endif
    }

    // What a failed allocation returns: null, unless the arena was created to
    // throw instead (into a waiting Catch.Run, or with none, the end of the
    // program). block is the size of the block that couldn't
    // be added, if any: the message blames maxCapacity only if that block
    // was over it, not when malloc said no.
    // Out of line: inlined, it grew every Alloc caller on the C64.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static unsafe void* OutOfMemory(State* state, nuint block = 0)
    {
        unsafe
        {
            // SAFETY: callers pass a live state.
            if (state->ThrowOnOutOfMemory)
            {
                // Into a Catch.Run, if one is waiting: nothing changed in the
                // arena (the claim under DebugChecks, Catch.Run gives back).
                System.Runtime.RuntimeExports.ThrowOutOfMemoryIfCaught();
                if (state->InBuffer)
                    Fail(state, "Arena: out of memory (its buffer is full)");
                if (block != 0 && state->MaxCapacity != 0 && block > state->MaxCapacity - state->Capacity)
                    Fail(state, "Arena: out of memory (it reached its maxCapacity)");
                Fail(state, "Arena: out of memory");
            }
        }
        return null;
    }

    // Under DebugChecks: an operation on an arena or a collection, which
    // stops the program if another thread is inside one on the same thing.
    // busy holds 0, or the thread inside (ThreadIdentity). It
    // doesn't wait, so it finds two threads only when their operations
    // overlap; a hot loop over a shared arena or list does that soon.
    // Handing one from a thread to another, one after the other, is fine,
    // and so is the same thread coming back in (a failure message that
    // allocates in an object scope's arena). Returns whether this call
    // claimed it, and so must Unclaim. message: a constant string, as
    // making one would allocate, maybe in this very arena.
    static bool Claim(nint* busy, State* state, string message)
    {
        nint me = ThreadIdentity();
        nint seen;
        unsafe { seen = System.Threading.Interlocked.CompareExchange(ref *busy, me, 0); } // SAFETY: busy points into live bookkeeping
        if (seen == 0)
        {
            unsafe { Hold(busy); } // SAFETY: as above
            return true;
        }
        if (seen != me)
            unsafe { StopTwoThreads(state, message); } // SAFETY: as Claim's state
        return false;
    }

    // Ends the program for two threads at once. More than one thread can
    // find it at once (each that came in while another was inside): only the
    // first reports, or their reports run into each other
    // ("Arena "ssharedred":"). The others wait for it to end the program.
    static void StopTwoThreads(State* state, string message)
    {
        int stopping;
        unsafe { stopping = System.Threading.Interlocked.CompareExchange(ref TwoThreadsStop.s_set, 1, 0); } // SAFETY: a static field
        if (stopping != 0)
            while (true) { }
        if (state == null || (nuint)state == PoisonPointer)
            Environment.FailFast(message);
        unsafe { Fail(state, message); } // SAFETY: a live arena
    }

    /// <summary>
    /// CheckLive for a collection that also has a two-threads claim: a buffer
    /// found freed while another thread holds <paramref name="busy"/>, or
    /// after the collection's buffer pointer (<paramref name="current"/>)
    /// moved on, was freed by that thread growing it: two threads at once,
    /// which is what gets reported, not a stale buffer. Where ThreadsChecked
    /// is a constant false this is CheckLive.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void CheckLive(Arena arena, void* buffer, nuint size, nint* busy, void** current, string twoThreads)
    {
        if (ThreadsChecked && DebugChecks)
            unsafe { CheckLiveOrTwoThreads(arena, buffer, size, busy, current, twoThreads); } // SAFETY: the caller's live header
        else
            CheckLive(arena, buffer, size);
    }

    // One look at the buffer decides both messages. Looking twice (two
    // threads first, then freed) let another thread grow the collection and
    // free the buffer in between: the second look reported a stale buffer
    // for what was two threads at once.
    static void CheckLiveOrTwoThreads(Arena arena, void* buffer, nuint size, nint* busy, void** current, string twoThreads)
    {
#if ZERO_DOTNET
        arena = arena.OnAnyThread();
#endif
        if ((nuint)arena._state == PoisonPointer)
            Environment.FailFast("Arena.DebugChecks: collection used after its arena was reset or restored");
        if (arena._state == null || arena.IsLive(buffer, size))
            return;
        nint holder;
        unsafe { holder = System.Threading.Volatile.Read(ref *busy); } // SAFETY: busy points into the live header
        void* now;
        unsafe { now = (void*)System.Threading.Volatile.Read(ref *(nint*)current); } // SAFETY: as busy
        if ((holder != 0 && holder != ThreadIdentity()) || now != buffer)
            unsafe { StopTwoThreads(arena._state, twoThreads); } // SAFETY: a live state
        // A thread that finds the buffer freed while another is reporting two
        // threads at once is seeing that thread's growth: let it report.
        int stopping;
        unsafe { stopping = System.Threading.Volatile.Read(ref TwoThreadsStop.s_set); } // SAFETY: a static field
        if (stopping != 0)
            while (true) { }
        unsafe { Fail(arena._state, BufferFreed); } // SAFETY: a live state
    }

    // Set by the first thread that finds two threads at once (Claim). In a
    // class of its own: a static of Arena would be laid out in every program
    // that uses Arena, and on the C64 statics sit in front of the heap, where
    // 4 bytes were enough to run SmallScratch out of memory. Here it is only
    // in programs that can reach the 64-bit branch above.
    static class TwoThreadsStop
    {
        internal static int s_set;
    }

    // Whether DebugChecks looks for two threads at once, and ScopeRecords
    // expects them: only on 64-bit targets, which are the ones with threads (Linux, macOS, Windows,
    // Android, iOS). Everywhere else (WebAssembly, DOS, UEFI,
    // microcontrollers, the C64) there is one thread, fibers taking turns on
    // it, and this is a constant false: the checks compile to nothing.
    internal static bool ThreadsChecked => sizeof(nuint) == 8;

    // Whether an operation must claim this arena first: DebugChecks is on
    // for it and this thread doesn't hold it already. The Claimed methods
    // (AllocClaimed and the rest) claim it, call the operation again, which
    // finds it held and runs its body, and release it. So each operation's
    // body is written once, and where ThreadsChecked is a constant false it
    // is all the method is.
    bool NeedsClaim()
    {
        State* state = _state;
        unsafe { return state != null && state->Poison && state->Busy != ThreadIdentity(); } // SAFETY: a non-null state is live
    }

    // Claim for a collection in `arena`: the message names the arena.
    internal static bool ClaimFor(nint* busy, Arena arena, string message)
    {
#if ZERO_DOTNET
        arena = arena.OnAnyThread();
#endif
        unsafe { return Claim(busy, arena._state, message); } // SAFETY: Claim reads the state only to name it
    }

    internal static void ClaimElement(nint* busy, Arena arena, string message)
    {
        unsafe
        {
            // SAFETY: the list has checked that its header is live.
            if (ListStorage.TryClaimElement(ref *busy)) return;
#if ZERO_DOTNET
            arena = arena.OnAnyThread();
#endif
            StopTwoThreads(arena._state, message);
        }
    }

    internal static void Unclaim(nint* busy)
    {
        unsafe
        {
            // SAFETY: as in Claim.
            System.Threading.Volatile.Write(ref *busy, 0);
        }
        Forget(busy);
    }

    // Takes busy off this thread's (or fiber's) list of held claims, if it
    // is there, without giving the claim up: Unclaim, and Destroy, whose
    // claim ends with the state it is in.
    static void Forget(nint* busy)
    {
        unsafe
        {
            // SAFETY: the list is this thread's own; busy is only compared.
            if (!System.Threading.Volatile.Read(ref HeldList.s_any))
                return;
            HeldClaims* held = Held(make: false);
            if (held == null)
                return;
            for (int i = held->Count - 1; i >= 0; i--)
            {
                if (held->Busy[i] == (long)busy)
                {
                    for (int j = i + 1; j < held->Count; j++)
                        held->Busy[j - 1] = held->Busy[j];
                    held->Count--;
                    return;
                }
            }
        }
    }

    // The claims a thread holds, oldest first: a throw jumps over the
    // Unclaim after an operation (no finally block runs), so Catch.Run gives
    // back what the operations it jumped out of held (ReleaseClaims), or the
    // next thread to use that arena or collection would find two threads.
    // More than MaxHeld at once (operations nested that deep, as through a
    // comparer that sets in another Dict) stops the program. Only where
    // ThreadsChecked: one thread elsewhere. Each fiber has its own list, as
    // it has its own Catch.Run marks, whose counts index it (SwapClaims).
    struct HeldClaims
    {
        public const int MaxHeld = 16;
        public int Count;
        public fixed long Busy[MaxHeld];
    }

    // In a class of its own, as ScopeRecords: programs that never claim
    // don't lay out its statics.
    static partial class HeldList
    {
        // Set once any thread lists a claim: until then Catch.Run reads nothing.
        internal static bool s_any;
#if ZERO_DOTNET
        [ThreadStatic] internal static HeldClaims* t_held;
#endif
    }

    // Where this thread keeps its list (the running fiber's, between
    // switches).
    static void** HeldSlot()
    {
        unsafe
        {
#if ZERO_DOTNET
            fixed (HeldClaims** own = &HeldList.t_held)
                return (void**)own; // SAFETY: a thread static's address, which doesn't move
#else
            // SAFETY: the record stays live until this thread exits.
            return System.Runtime.ObjectAllocator.ClaimsOf(System.Runtime.ObjectAllocator.CurrentThreadRecord());
#endif
        }
    }

    // For Fibers, on every switch: puts list (a fiber's, or null for none
    // yet) in place of the thread's and returns what was there. Nothing to
    // do until some thread lists a claim, nor where claims don't exist.
    internal static void* SwapClaims(void* list)
    {
        if (!ThreadsChecked || (list == null && !System.Threading.Volatile.Read(ref HeldList.s_any)))
            return null;
        unsafe
        {
            void** slot = HeldSlot(); // SAFETY: this thread's own
            void* previous = *slot;
            *slot = list;
            return previous;
        }
    }

    // A finished fiber's list.
    internal static void FreeClaims(void* list)
    {
        if (list != null)
            unsafe { free(list); } // SAFETY: from calloc in Held, the fiber's alone
    }

    // This thread's list, made by the first claim; null if it has none.
    static HeldClaims* Held(bool make)
    {
        unsafe
        {
            void** slot = HeldSlot(); // SAFETY: this thread's own
            if (*slot == null && make)
            {
                *slot = calloc(1, (nuint)sizeof(HeldClaims));
                System.Runtime.CatchFrames.s_claimCount = &HeldClaimCount;
                System.Runtime.CatchFrames.s_releaseClaims = &ReleaseClaims;
                System.Threading.Volatile.Write(ref HeldList.s_any, true);
            }
            return (HeldClaims*)*slot;
        }
    }

    static void Hold(nint* busy)
    {
#if ZERO_DOTNET
        unsafe { if (System.Runtime.CatchFrames.Innermost == null) return; } // SAFETY: only compared
#else
        unsafe { if (System.Runtime.CatchFrames.s_throw == null) return; } // SAFETY: only compared. No Catch.Run yet: nothing to give claims back to
#endif
        unsafe
        {
            // SAFETY: the list is this thread's own.
            // A claim not listed would stay held after a throw, and the
            // next thread to use its arena or collection would stop on it:
            // stop now instead, saying why.
            HeldClaims* held = Held(make: true);
            if (held == null)
                Environment.FailFast("Arena.DebugChecks: out of memory for the list of held claims");
            if (held->Count == HeldClaims.MaxHeld)
                Environment.FailFast("Arena.DebugChecks: more than 16 arena or collection operations inside each other");
            held->Busy[held->Count++] = (long)busy;
        }
    }

    // For a Catch.Run mark (CatchFrames.RunInner): how many claims this
    // thread holds now.
    internal static int HeldClaimCount()
    {
        if (!ThreadsChecked || !System.Threading.Volatile.Read(ref HeldList.s_any))
            return 0;
        unsafe
        {
            HeldClaims* held = Held(make: false); // SAFETY: this thread's own
            return held == null ? 0 : held->Count;
        }
    }

    // For a throw, before it jumps to its Catch.Run (zerocore's Throw; on
    // .NET the catch filter): gives back the claims taken since the mark had
    // count, which the operations it jumps out of would have. Before the
    // jump, so a busy word in a stackalloc'd arena is still where it was.
    internal static void ReleaseClaims(int count)
    {
        if (!ThreadsChecked || !System.Threading.Volatile.Read(ref HeldList.s_any))
            return;
        unsafe
        {
            // SAFETY: the list is this thread's own; each busy word is in the
            // bookkeeping of an arena or collection in use when the throw
            // came, on a stack the jump hasn't left yet.
            HeldClaims* held = Held(make: false);
            if (held == null)
                return;
            nint me = ThreadIdentity();
            for (int i = held->Count - 1; i >= count; i--)
            {
                nint* busy = (nint*)held->Busy[i];
                if (System.Threading.Volatile.Read(ref *busy) == me)
                    System.Threading.Volatile.Write(ref *busy, 0);
            }
            if (held->Count > count)
                held->Count = count;
        }
    }

    // Something different for each thread running, never 0, for Claim.
    // Not a [ThreadStatic]: zerocore makes those the first time a thread
    // uses them, and in an object scope that allocation would be counted
    // against the scope (and go in its arena). zerocore's record of the
    // thread is calloc'd once and kept.
    static nint ThreadIdentity()
    {
#if ZERO_DOTNET
        // List.Set reserves odd values for the number of concurrent
        // setters. Native thread records are already pointer-aligned.
        return (nint)Environment.CurrentManagedThreadId << 1;
#else
        unsafe { return (nint)System.Runtime.ObjectAllocator.CurrentThreadRecord(); } // SAFETY: only its address is kept
#endif
    }

    const string ArenaTwoThreads = "Arena.DebugChecks: the arena was used by two threads at once. Give each thread its own arena, or take a lock around it.";

    // Ends the program, saying first which arena it was if that one has a name.
    static unsafe void Fail(State* state, string message)
    {
        string? name;
        unsafe { name = NameOf(state); } // SAFETY: callers pass a live state.
        FailNamed(name, message);
    }

    // The same with the name already read (the state may be gone). Out of
    // line: each inlined copy cost the C64 some 150 bytes.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void FailNamed(string? name, string message)
    {
        if (name != null)
        {
            Out.Write("Arena \"");
            Out.Write(name);
            Out.Line("\":");
        }
        Environment.FailFast(message);
    }

    // Fills [start, end) so that stale and uninitialized reads stand out.
    static unsafe void Poison(State* state, byte* start, byte* end)
    {
        unsafe
        {
            // SAFETY: callers pass a range inside one of the arena's blocks.
            if (state->Poison && end > start)
                memset(start, PoisonByte, (nuint)(end - start));
        }
    }

    static nuint NextNormalSize(State* state)
    {
        unsafe
        {
            nuint next = state->LastNormal + state->PrevNormal;
            if (next < state->LastNormal) // overflow
                next = state->LastNormal;
            return next == 0 ? state->InitialSize : next;
        }
    }
}
