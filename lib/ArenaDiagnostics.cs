#nullable enable annotations
using System;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Threading;

/// <summary>
/// Ask DotNetProve to check that references made inside OpenObjectScope
/// do not escape or get used after disposal on normal paths. Mark the
/// entry method and run dotnet-prove on its implementation assembly.
/// The attribute alone performs no runtime or SDK build check.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NoEscapeAttribute : Attribute { }

public partial struct Arena
{
    // Only the setter links the registry. Its nodes live outside the
    // arenas, so resets don't erase the creation sites.
    static delegate*<State*, string?, int, void> s_track;
    static delegate*<State*, void> s_untrack;

    /// <summary>
    /// Enable before creating the arenas to check. AssertNoLeaks reports
    /// those still alive, including pinned array arenas on .NET. Thread-owned
    /// scratch caches and borrowed pointers or spans are excluded. Turning
    /// this off stops new registrations. Destroy still removes old ones.
    /// Change this setting before starting workers or after joining them.
    /// </summary>
    public static bool LeakChecks
    {
        get { unsafe { return s_track != null; } }
        set
        {
            unsafe
            {
                if (value)
                {
                    s_untrack = &Registry.Remove;
                    s_track = &Registry.Add;
                }
                else
                    s_track = null;
            }
        }
    }

    /// <summary>
    /// At a quiet checkpoint (all workers finished), print the names,
    /// creation sites and sizes of all tracked arenas still awaiting
    /// Destroy, then stop the program if there are any.
    /// </summary>
    public static void AssertNoLeaks() => Registry.Check();

    static class Registry
    {
        struct Entry
        {
            internal Entry* Next;
            internal State* State;
            internal nint Member;
            internal int Line;
        }

        static Entry* s_head;
        static int s_lock;

        static void Enter()
        {
            while (Interlocked.CompareExchange(ref s_lock, 1, 0) != 0) { }
        }

        internal static void Add(State* state, string? member, int line)
        {
            Entry* entry = (Entry*)malloc((nuint)sizeof(Entry));
            if (entry == null)
                Environment.FailFast("Arena.LeakChecks: out of memory");
            unsafe
            {
                // SAFETY: this node belongs to the registry until Remove.
                entry->State = state;
#if ZERO_DOTNET
                entry->Member = Kept.Address(member);
#else
                entry->Member = Unsafe.As<string?, nint>(ref member);
#endif
                entry->Line = line;
                Enter();
                entry->Next = s_head;
                s_head = entry;
                Volatile.Write(ref s_lock, 0);
            }
        }

        internal static void Remove(State* state)
        {
            Enter();
            unsafe
            {
                // SAFETY: only this thread can unlink a node under the lock.
                Entry* previous = null;
                Entry* entry = s_head;
                while (entry != null && entry->State != state)
                {
                    previous = entry;
                    entry = entry->Next;
                }
                if (entry != null)
                {
                    if (previous == null)
                        s_head = entry->Next;
                    else
                        previous->Next = entry->Next;
                }
                Volatile.Write(ref s_lock, 0);
                if (entry != null)
                {
#if ZERO_DOTNET
                    Kept.Free(entry->Member);
#endif
                    free(entry);
                }
            }
        }

        internal static void Check()
        {
            Enter();
            bool leaked = s_head != null;
            unsafe
            {
                // SAFETY: Destroy unlinks a state before releasing it.
                for (Entry* entry = s_head; entry != null; entry = entry->Next)
                {
                    State* state = entry->State;
#if ZERO_DOTNET
                    string? member = (string?)Kept.Object(entry->Member);
#else
                    string? member = Unsafe.As<nint, string?>(ref entry->Member);
#endif
                    Out.Write("Arena \"");
                    Out.Write(NameOf(state) ?? "(unnamed)");
                    Out.Write("\" created in ");
                    Out.Write(member ?? "?");
                    Out.Write(':');
                    Out.Write((long)entry->Line);
                    Out.Line(", used ", (long)state->Used, " of ", (long)state->Capacity);
                }
            }
            Volatile.Write(ref s_lock, 0);
            if (leaked)
                Environment.FailFast("Arena.LeakChecks: an arena was left without Destroy");
        }
    }

    /// <summary>
    /// Use in a using block after warming up the code. In zero mode stop
    /// at the first object allocated on the heap on this thread or fiber.
    /// Arena allocations are allowed. On .NET, check the current thread's
    /// managed allocations at Dispose instead. Close nested blocks in order.
    /// </summary>
    public static HeapGuard GuardHeapAllocations()
    {
#if ZERO_DOTNET
        return new HeapGuard { Open = true, Before = HeapBytes() };
#else
        var guard = new HeapGuard { Open = true, Previous = ObjectAllocator.HeapGuard.Begin() };
#if ZERO_SDK
        guard.Opened = ObjectAllocator.Snapshot.Open();
#endif
        return guard;
#endif
    }

    /// <summary>The heap check opened by GuardHeapAllocations.</summary>
    public ref struct HeapGuard : IDisposable
    {
        internal bool Open;
#if ZERO_DOTNET
        internal long Before;
#else
        internal bool Previous;
#if ZERO_SDK
        internal ulong Opened;
#endif
#endif
        /// <summary>End this check, restoring the enclosing guard if any.</summary>
        public void Dispose()
        {
            if (!Open)
                return;
            Open = false;
#if ZERO_DOTNET
            if (HeapBytes() != Before)
                Environment.FailFast("Arena.GuardHeapAllocations: an object was allocated on the heap");
#else
#if ZERO_SDK
            ObjectAllocator.Snapshot.CloseGuard(Opened, Previous);
#endif
            ObjectAllocator.HeapGuard.Active = Previous;
#endif
        }
    }

    static long HeapBytes()
    {
#if ZERO_DOTNET
        System.Runtime.Platform.PrepareThread();
        return GC.GetAllocatedBytesForCurrentThread();
#else
        return GC.GetTotalAllocatedBytes();
#endif
    }

    /// <summary>
    /// Use in a using block around a warmed-up loop. At exit, fail on an
    /// increase in Used, Capacity, .NET handle count or cumulative object
    /// heap allocations (process-wide in zero mode, this thread on .NET).
    /// Leave the arena alive until the check finishes.
    /// </summary>
    public GrowthGuard AssertNoGrowth()
    {
        if (!IsCreated)
            Environment.FailFast("Arena.AssertNoGrowth: the arena was not created");
        return new GrowthGuard
        {
            Arena = this, Used = Used, Capacity = Capacity,
#if ZERO_DOTNET
            Handles = KeptHandleCount,
#endif
            Heap = HeapBytes()
        };
    }

    /// <summary>The baseline captured by AssertNoGrowth.</summary>
    public ref struct GrowthGuard : IDisposable
    {
        internal Arena Arena;
        internal nuint Used, Capacity;
        internal long Heap;
#if ZERO_DOTNET
        internal int Handles;
#endif
        /// <summary>Compare the current usage to the baseline and report growth.</summary>
        public void Dispose()
        {
            if (!Arena.IsCreated)
                return;
            string? error = null;
            if (Arena.Used > Used)
                error = "Arena.AssertNoGrowth: more arena bytes in use";
            else if (Arena.Capacity > Capacity)
                error = "Arena.AssertNoGrowth: arena capacity grew";
#if ZERO_DOTNET
            else if (Arena.KeptHandleCount > Handles)
                error = "Arena.AssertNoGrowth: more GC handles outstanding";
#endif
            else if (HeapBytes() > Heap)
                error = "Arena.AssertNoGrowth: the object heap received allocations";
            if (error != null)
            {
                // SAFETY: the arena must outlive this scope.
                unsafe { Fail(Arena._state, error); }
            }
            Arena = default;
        }
    }
}
