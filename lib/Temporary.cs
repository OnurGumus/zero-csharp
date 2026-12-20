// Use one [temporary scope](../how-to/memory/temporary-scopes.html) per
// synchronous round. Use AsyncHandler for a round that suspends.
// The native Zero SDK checks these calls during the
// build. The signatures below show that SDK surface. In direct native
// bflat builds, Open, Run and AsyncHandler constructors require unsafe.
// On .NET the GC owns objects.
//
// A using block never copies a result automatically. Run can copy out a
// string or a flat array of supported elements. Keep all other references
// local to the round. The caller owns the copy.
#nullable enable annotations
using System;
using System.Threading;

/// <summary>Short-lived work with storage supplied by Zero.</summary>
public static partial class Temporary
{
#if ZERO_CHECKED_TEMPORARY
    // The SDK enables this only on the checked native build path. A raw
    // invocation against a copied SDK reference must not open a round.
    [System.Diagnostics.CodeAnalysis.FeatureSwitchDefinition("Zero.CheckedTemporary")]
    static bool CheckedBuild => false;
#endif

    /// <summary>
    /// Redirect object allocations until disposal. Use one scope per round.
    /// The caller's allocator is restored before this round is reclaimed.
    /// On .NET the GC owns the allocations and disposal does nothing.
    /// </summary>
    /// <safety>
    /// As for Arena.OpenObjectScope, no reference, pointer or handle into
    /// this scope may survive it. This includes returns, captured state,
    /// lazy static caches and queued work. Finish work synchronously and
    /// dispose in reverse order on the opening thread or fiber. Exceptions
    /// crossing a scope must follow Arena.CopyOut's graph rules.
    /// </safety>
    public static
#if !ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
        unsafe
#endif
        Scope Open()
    {
#if ZERO_DOTNET
        return default;
#else
#if ZERO_CHECKED_TEMPORARY
        if (!CheckedBuild)
            Environment.FailFast("Temporary.Open requires the Zero SDK lifetime check");
#endif
        return new Scope(Arena.TemporaryPool.Take());
#endif
    }

    /// <summary>One synchronous round. Copies share the same lifetime.</summary>
    public ref struct Scope : IDisposable
    {
#if !ZERO_DOTNET
        readonly Arena _memory;
        readonly Catch.Ticket _ticket;
        Arena.ObjectScope _objects;

        internal Scope(Arena memory)
        {
            _memory = memory;
            _ticket = Catch.Tracker.s_instance?.TrackTemporary(memory) ?? default;
            // SAFETY: The SDK checks the body. Raw callers opt into unsafe. The ticket
            // handles throws that bypass Dispose in zero mode.
            unsafe { _objects = memory.AllocateObjectsHere(); }
        }

        internal readonly T CopyResult<T>(T value) where T : class
        {
            // Run and the F# builder call this while the scope is current.
            var current = Arena.CurrentAllocator();
            Arena.AllocatorSetting parent;
            unsafe
            {
                if (!Arena.ScopeRecords.IsOpen(_objects.Record, _objects.Generation) ||
                    current.Context != _objects.State)
                    Environment.FailFast("Temporary: copy from the active scope only");
                // SAFETY: the parent remains live around this call.
                parent.Allocate = _objects.PreviousAllocate;
                parent.Context = _objects.PreviousContext;
            }
            Arena.SetAllocator(parent);
            T result = _memory.CopyOut(value);
            Arena.SetAllocator(current);
            return result;
        }
#endif

        /// <summary>End the round once, even if a copy already ended it.</summary>
        public void Dispose()
        {
#if !ZERO_DOTNET
            unsafe
            {
                // SAFETY: records outlive their scopes. Check the generation
                // before touching a possibly recycled or destroyed arena.
                if (!Arena.ScopeRecords.IsOpen(_objects.Record, _objects.Generation))
                    return;
                if (Arena.CurrentAllocator().Context != _objects.State)
                    Environment.FailFast("Temporary.Open: close the innermost scope first");
            }
            _objects.Dispose();
            Catch.Closing(_ticket);
            Arena.TemporaryPool.Return(_memory);
#endif
        }
    }

    /// <summary>Run one round and return a value such as a count.</summary>
    /// <safety>Open's rules apply. Unmanaged results can still contain pointers.</safety>
    public static
#if !ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
        unsafe
#endif
        T Run<T>(Func<T> body) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(body);
        // SAFETY: the SDK or an unsafe caller checks the result and stores.
        unsafe
        {
            using var round = Open();
            return body();
        }
    }

    /// <summary>Copy a temporary string to the caller. Preserve an outside input.</summary>
    /// <safety>Open's rules apply to all other references.</safety>
    public static
#if !ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
        unsafe
#endif
        string Run(Func<string> body) => Keep(body);

    /// <summary>Copy a temporary array to the caller. Preserve an outside input.</summary>
    /// <safety>Open's rules apply, including to pointers in array elements.</safety>
    public static
#if !ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
        unsafe
#endif
        T[] Run<T>(Func<T[]> body) where T : unmanaged => Keep(body);

    static T Keep<T>(Func<T> body) where T : class
    {
        ArgumentNullException.ThrowIfNull(body);
#if ZERO_DOTNET
        return body();
#else
        // SAFETY: copy the only escaping result while the source is live.
        unsafe
        {
            using var round = Open();
            return round.CopyResult(body());
        }
#endif
    }
}

#if !ZERO_DOTNET
public partial struct Arena
{
    // Each active round owns its arena. One idle first block per process.
    internal static class TemporaryPool
    {
        static nint s_idle;

        internal static nuint IdleCapacity
        {
            get
            {
                // Claim the block before reading it. A concurrent caller
                // could otherwise take and destroy it under the reader.
                nint idle = Interlocked.Exchange(ref s_idle, 0);
                if (idle == 0) return 0;
                var memory = new Arena { _state = (State*)idle };
                nuint capacity = memory.Capacity;
                if (Interlocked.CompareExchange(ref s_idle, idle, 0) != 0)
                {
                    // SAFETY: another thread returned a different block.
                    unsafe { memory.Destroy(); }
                }
                return capacity;
            }
        }

        internal static Arena Take()
        {
            nint idle = Interlocked.Exchange(ref s_idle, 0);
            if (idle != 0)
            {
                var cached = new Arena { _state = (State*)idle };
                if (!DebugChecks && PageProtection == PageProtection.None)
                    return cached;
                // SAFETY: only this thread took the idle arena.
                unsafe { cached.Destroy(); }
            }
            Arena memory = Create(getpagesize() <= 1024 ? 512u : 16384u,
                "temporary", throwOnOutOfMemory: true);
            KeptForGood(memory);
            return memory;
        }

        internal static void Return(Arena memory)
        {
            unsafe
            {
                // SAFETY: no active scope uses this storage. Guarded and
                // debug arenas retain the settings they were created with.
                if (!memory._state->Poison && !memory._state->Guard)
                {
                    memory.Reset(keepCapacity: false);
                    if (Interlocked.CompareExchange(ref s_idle, (nint)memory._state, 0) == 0)
                        return;
                }
                memory.Destroy();
            }
        }
    }
}

public static partial class Catch
{
    // The native throw skips using. The ticket must survive the stack
    // jump, so put its data in the round itself. Copy the exception one
    // parent at a time before freeing each nested round, newest first.
    struct TemporaryCleanup
    {
        internal Arena Memory;
        internal Arena.AllocatorSetting Parent;
    }

    struct Promotion
    {
        internal Arena Source;
        internal Exception Error;
    }

    static class Promote
    {
        internal static readonly CatchAction<Promotion> Copy =
            static (ref Promotion p) => p.Error = p.Source.CopyOut(p.Error);
    }

    internal static Exception PromoteTemporary(Arena memory, Exception error)
    {
        var promotion = new Promotion { Source = memory, Error = error };
        // A bounded parent can run out of space. Still finish closing
        // every ticket on the original mark if the copy throws.
        return Run(ref promotion, Promote.Copy) ?? promotion.Error;
    }

    static unsafe Exception? CloseTemporary(nint value, Exception? error, bool inner)
    {
        TemporaryCleanup cleanup;
        // SAFETY: the ticket owns this round until Return below.
        unsafe { cleanup = *(TemporaryCleanup*)value; }
        if (error != null)
        {
            var current = Arena.CurrentAllocator();
            Arena.SetAllocator(cleanup.Parent);
            error = PromoteTemporary(cleanup.Memory, error);
            // Public Catch.Run already restored its entry allocator.
            // An inner mark still has the abandoned factory's allocator.
            // Leave each parent active as its child is reclaimed.
            if (!inner)
                Arena.SetAllocator(current);
        }
        Arena.TemporaryPool.Return(cleanup.Memory);
        return error;
    }
}
#endif
