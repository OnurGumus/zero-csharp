// Use one [temporary scope](../../memory/temporary/temporary-scopes.html) per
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
#if ZERO_DOTNET
using System.Runtime.CompilerServices;
#endif
using System.Threading;

/// <summary>Short-lived work with pooled or caller-owned storage.</summary>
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
    /// On .NET the GC owns objects. Explicit arena allocations still
    /// belong to the scope.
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
#if ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
        if (!CheckedBuild)
            Environment.FailFast("Temporary.Open requires the Zero SDK lifetime check");
#endif
        return new Scope(Arena.TemporaryPool.Take());
    }

    /// <summary>
    /// Use an existing arena for one synchronous round. On disposal, restore
    /// the previous allocator and reclaim only allocations made since entry.
    /// The caller keeps the arena. On .NET the GC owns object allocations.
    /// </summary>
    /// <safety>
    /// Open's lifetime rules apply. Keep the arena alive and exclusive to
    /// this round. Do not reset it, share it with another fiber or task, or
    /// grow collections that already use it while the round is open.
    /// </safety>
    public static
#if !ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
        unsafe
#endif
        Scope Open(Arena arena)
    {
#if ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
        if (!CheckedBuild)
            Environment.FailFast("Temporary.Open requires the Zero SDK lifetime check");
#endif
        if (!arena.IsCreated)
            throw new ArgumentException("The arena was not created.", nameof(arena));
        return new Scope(arena, arena.Save());
    }

    /// <summary>One synchronous round. Copies share the same lifetime.</summary>
    public ref struct Scope : IDisposable
    {
        readonly Arena _memory;
#if !ZERO_DOTNET
        readonly Catch.Ticket _ticket;
#endif
        Arena.ObjectScope _objects;

        /// <summary>The arena used by this round. Pass it to synchronous helpers.</summary>
        /// <safety>Borrow only while this scope is open. Do not keep, reset or destroy it.</safety>
        public readonly Arena Arena
        {
            get
            {
                // SAFETY: records outlive all copies of the scope. Check
                // before returning an arena that may already be reused.
                unsafe
                {
                    if (!Arena.ScopeRecords.IsOpen(_objects.Record, _objects.Generation))
                        throw new ObjectDisposedException(nameof(Scope));
#if ZERO_DOTNET
                    return Arena.Borrow(_objects.Record);
#else
                    return _memory;
#endif
                }
            }
        }

        internal Scope(Arena memory, Arena.Mark mark = default)
        {
            _memory = memory;
#if !ZERO_DOTNET
            // Save precedes the cleanup ticket, which lives in the round too.
            // Only a caller-owned arena has a mark. Its ordinary object scope
            // rewinds that mark instead of returning the arena to the pool.
#if ZERO_CHECKED_TEMPORARY
            Catch.EnsureScopeTracker();
#endif
            _ticket = Catch.Tracker.s_instance?.TrackTemporary(memory, mark) ?? default;
#endif
            unsafe
            {
                // SAFETY: the SDK checks the body. Raw callers opt into unsafe.
                _objects = memory.AllocateObjectsHere();
                _objects.Mark = mark;
                _objects.FreeOnDispose = mark.Owner != null;
#if ZERO_DOTNET
                Arena.OpenTemporary(_objects.Record, _objects.State, mark);
#elif ZERO_SDK
                if (_objects.FreeOnDispose) Arena.BeginScopeAt(_objects);
#endif
            }
        }

#if !ZERO_DOTNET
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
            // A string or flat array that predates the mark survives
            // Restore unchanged, even when it lives in the same arena.
            if (_objects.FreeOnDispose && !_memory.CreatedSince(value, _objects.Mark))
                return value;
            // If the caller is allocating in this same arena, a copy there
            // would be reclaimed by Restore too. Use the heap in that case,
            // as for an exception leaving a caller-owned round.
            Arena.SetAllocator(_memory.Allocates(parent) ? default : parent);
            T result = _memory.CopyOut(value);
            Arena.SetAllocator(current);
            return result;
        }
#endif

        /// <summary>End the round once, even if a copy already ended it.</summary>
        public void Dispose()
        {
            unsafe
            {
                // SAFETY: records outlive their scopes. Check the generation
                // before touching a possibly recycled or destroyed arena.
                if (!Arena.ScopeRecords.IsOpen(_objects.Record, _objects.Generation))
                    return;
                if (Arena.CurrentAllocator().Context != _objects.State)
#if ZERO_DOTNET
                    // No build check has made sure that a using closes them.
                    Environment.FailFast("Temporary.Open: close the innermost scope first (open each with using: an exception skips a Dispose call of your own)");
#else
                    Environment.FailFast("Temporary.Open: close the innermost scope first");
#endif
#if ZERO_DOTNET
                Arena.CloseTemporary(_objects.Record);
#endif
            }
#if !ZERO_DOTNET
            Catch.Closing(_ticket);
#endif
            _objects.Dispose();
            if (!_objects.FreeOnDispose)
                Arena.TemporaryPool.Return(_memory);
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

    /// <summary>Run in the caller's arena and rewind it after the callback.</summary>
    /// <safety>Open(arena)'s rules apply. Unmanaged results can still contain pointers.</safety>
    public static
#if !ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
        unsafe
#endif
        T Run<T>(Arena arena, Func<T> body) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(body);
        // SAFETY: the SDK or an unsafe caller checks the result and stores.
        unsafe
        {
            using var round = Open(arena);
            return body();
        }
    }

    /// <summary>Copy a string out of the round. Preserve an existing input.</summary>
    /// <safety>Open(arena)'s rules apply to all other references.</safety>
    public static
#if !ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
        unsafe
#endif
        string Run(Arena arena, Func<string> body) => Keep(arena, body);

    /// <summary>Copy an array out of the round. Preserve an existing input.</summary>
    /// <safety>Open(arena)'s rules apply, including to pointers in array elements.</safety>
    public static
#if !ZERO_CHECKED_TEMPORARY && !ZERO_DOTNET
        unsafe
#endif
        T[] Run<T>(Arena arena, Func<T[]> body) where T : unmanaged => Keep(arena, body);

    static T Keep<T>(Arena arena, Func<T> body) where T : class
    {
        ArgumentNullException.ThrowIfNull(body);
        // SAFETY: copy the only escaping result before the arena rewinds.
        unsafe
        {
            using var round = Open(arena);
#if ZERO_DOTNET
            return body();
#else
            return round.CopyResult(body());
#endif
        }
    }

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

public partial struct Arena
{
#if ZERO_DOTNET
    // .NET doesn't check lifetimes at build time. A borrowed handle names
    // an open round on this thread, never the potentially recycled state.
    [ThreadStatic] static ScopeRecord* t_temporary;
    static long s_lastBorrow;

    internal static void OpenTemporary(ScopeRecord* record, void* state, Mark mark)
    {
        unsafe
        {
            // SAFETY: the object scope keeps the record until CloseTemporary.
            record->PreviousTemporary = t_temporary;
            record->BorrowState = state;
            record->BorrowMark = mark;
            t_temporary = record;
            ((State*)state)->OpenRounds++;
        }
    }

    internal static Arena Borrow(ScopeRecord* record)
    {
        unsafe
        {
            // SAFETY: the getter checked this record's generation.
            if (record->BorrowId == 0)
            {
                nuint id = BorrowHandle((ulong)Interlocked.Increment(ref s_lastBorrow));
                if (id == 0)
                    Environment.FailFast("Temporary.Open: no more arena handles");
                Volatile.Write(ref record->BorrowId, id); // OnAnyThread reads it
            }
            return new Arena { _state = (State*)record->BorrowId };
        }
    }

    // Whether an open round will rewind this arena. A parallel query's workers
    // ask too, on threads that can't resolve a borrowed handle: that there is
    // one is the answer then.
    internal readonly bool InTemporary
    {
        get
        {
            Arena self = this;
            // SAFETY: an Arena is one word; any other than a borrowed handle
            // is the address of its live state.
            unsafe { return IsBorrowHandle(Unsafe.As<Arena, nuint>(ref self)) || _state->OpenRounds != 0; }
        }
    }

    static State* ResolveBorrow(nuint id)
    {
        unsafe
        {
            // SAFETY: only open scopes on this thread are linked here.
            for (var record = t_temporary; record != null; record = record->PreviousTemporary)
                if (record->BorrowId == id) return (State*)record->BorrowState;
            if (FindBorrow(id) != null)
                throw new InvalidOperationException("Temporary.Open: only the thread or fiber that opened the scope can use its arena");
        }
        throw new ObjectDisposedException(nameof(Temporary.Scope));
    }

    internal static void CloseTemporary(ScopeRecord* record)
    {
        if (record != t_temporary)
            Environment.FailFast("Temporary.Open: close the innermost scope first");
        unsafe
        {
            // SAFETY: unlink before the object scope returns its record.
            t_temporary = record->PreviousTemporary;
            Forget(record);
        }
    }

    static unsafe void Forget(ScopeRecord* record)
    {
        unsafe
        {
            // SAFETY: the caller's open record, whose arena is still live.
            ((State*)record->BorrowState)->OpenRounds--;
            Volatile.Write(ref record->BorrowId, 0);
            record->BorrowState = null;
        }
    }

    // A throw jumped out of a scope that no using closes, and Catch.Run gives
    // its record back: end the round too, as the native cleanup ticket does.
    // What the exception carries is the collector's (Str.HandOut).
    static unsafe void AbandonTemporary(ScopeRecord* record)
    {
        unsafe
        {
            // SAFETY: the scope is open, so its record is on this thread's list.
            var memory = new Arena { _state = (State*)record->BorrowState };
            if (t_temporary == record)
                t_temporary = record->PreviousTemporary;
            else
                for (var inner = t_temporary; inner != null; inner = inner->PreviousTemporary)
                    if (inner->PreviousTemporary == record)
                    {
                        inner->PreviousTemporary = record->PreviousTemporary;
                        break;
                    }
            Forget(record);
            if (record->BorrowMark.Owner != null)
                memory.Restore(record->BorrowMark);
            else
                TemporaryPool.Return(memory);
        }
    }

    static nint s_made; // every ScopeRecord, which are never freed

    static unsafe void ListMade(ScopeRecord* record)
    {
        unsafe
        {
            // SAFETY: a new record, which no one else has yet.
            nint head;
            do
            {
                head = Volatile.Read(ref s_made);
                record->NextMade = (ScopeRecord*)head;
            }
            while (Interlocked.CompareExchange(ref s_made, (nint)record, head) != head);
        }
    }

    // This arena for the debug checks of a collection in it. They also run on
    // threads that read the collection but didn't open the round, where a
    // borrowed handle isn't resolved for anything else.
    internal readonly Arena OnAnyThread()
    {
        unsafe
        {
            // SAFETY: an Arena is one word, and records are never freed.
            Arena self = this;
            nuint id = Unsafe.As<Arena, nuint>(ref self);
            if (!IsBorrowHandle(id)) return this;
            var record = FindBorrow(id);
            if (record != null) return new Arena { _state = (State*)record->BorrowState };
        }
        throw new ObjectDisposedException(nameof(Temporary.Scope));
    }

    // The open scope a borrowed handle names, whichever thread opened it.
    static ScopeRecord* FindBorrow(nuint id)
    {
        unsafe
        {
            // SAFETY: records are never freed.
            var record = (ScopeRecord*)Volatile.Read(ref s_made);
            while (record != null && Volatile.Read(ref record->BorrowId) != id) record = record->NextMade;
            return record;
        }
    }
#endif

    // A synchronous program still needs only one idle first block.
    // Async callers can hold a loop iteration, a request and two children
    // at once. Keep up to three more first blocks for those callers.
    internal static class TemporaryPool
    {
        static nint s_idle;

        static class Extra
        {
            internal static nint Second, Third, Fourth;
            internal static long Created;
        }

        internal static long AsyncCreated => Volatile.Read(ref Extra.Created);

        internal static nuint IdleCapacity => CapacityOf(ref s_idle) + CapacityOf(ref Extra.Second)
            + CapacityOf(ref Extra.Third) + CapacityOf(ref Extra.Fourth);

        static nuint CapacityOf(ref nint slot)
        {
            // Claim before reading. A concurrent caller could otherwise
            // take and destroy this arena under the reader.
            nint idle = Interlocked.Exchange(ref slot, 0);
            if (idle == 0) return 0;
            var memory = new Arena { _state = (State*)idle };
            nuint capacity = memory.Capacity;
            if (Interlocked.CompareExchange(ref slot, idle, 0) != 0)
            {
                // SAFETY: another thread returned a different block.
                unsafe { memory.Destroy(); }
            }
            return capacity;
        }

        static Arena Claim(nint idle, out bool created)
        {
            if (idle != 0)
            {
                var cached = new Arena { _state = (State*)idle };
                if (!DebugChecks && PageProtection == PageProtection.None)
                {
                    created = false;
                    return cached;
                }
                // SAFETY: only this thread took the idle arena.
                unsafe { cached.Destroy(); }
            }
            created = true;
            Arena memory = Create(getpagesize() <= 1024 ? 512u : 16384u,
                "temporary", throwOnOutOfMemory: true);
            unsafe { memory._state->Pooled = true; } // SAFETY: just created
            KeptForGood(memory);
            return memory;
        }

        // Whether memory is one of the pool's: what is in it goes when its
        // user is done. (A program may call an arena "temporary", too.)
        internal static bool Owns(Arena memory)
        {
            unsafe { return memory._state != null && memory._state->Pooled; } // SAFETY: a live arena's state
        }

        internal static Arena Take()
            => Claim(Interlocked.Exchange(ref s_idle, 0), out _);

        internal static Arena TakeAsync()
        {
            nint idle = Interlocked.Exchange(ref s_idle, 0);
            if (idle == 0) idle = Interlocked.Exchange(ref Extra.Second, 0);
            if (idle == 0) idle = Interlocked.Exchange(ref Extra.Third, 0);
            if (idle == 0) idle = Interlocked.Exchange(ref Extra.Fourth, 0);
            Arena memory = Claim(idle, out bool created);
            if (created) Interlocked.Increment(ref Extra.Created);
            return memory;
        }

        static bool Prepare(Arena memory)
        {
            // SAFETY: all steps have finished. Guarded and debug arenas
            // retain the settings they were created with and cannot pool.
            unsafe
            {
                if (memory._state->Poison || memory._state->Guard) return false;
                memory.Reset(keepCapacity: false);
            }
            return true;
        }

        static bool Store(ref nint slot, Arena memory)
            => Interlocked.CompareExchange(ref slot, (nint)memory._state, 0) == 0;

        internal static void Return(Arena memory)
        {
            if (Prepare(memory) && Store(ref s_idle, memory)) return;
            // SAFETY: the caller still owns this unclaimed arena.
            unsafe { memory.Destroy(); }
        }

        internal static void ReturnAsync(Arena memory)
        {
            if (Prepare(memory) && (Store(ref s_idle, memory) || Store(ref Extra.Second, memory)
                || Store(ref Extra.Third, memory) || Store(ref Extra.Fourth, memory))) return;
            // SAFETY: the caller still owns this unclaimed arena.
            unsafe { memory.Destroy(); }
        }
    }
}

#if !ZERO_DOTNET
public static partial class Catch
{
    // The native throw skips using. The ticket must survive the stack
    // jump, so put its data in the round itself. Copy the exception one
    // parent at a time before freeing each nested round, newest first.
    struct TemporaryCleanup
    {
        internal Arena Memory;
        internal Arena.Mark Mark;
        internal Arena.AllocatorSetting Parent;
        internal nint Before; // an Action in Memory, or 0 (Catch.CloseScopes)
        internal bool Scope;  // dependency injection's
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

    // For the memory of a dependency injection scope. The class apart, so
    // that programs without one don't have CopyOutError.
    static class PromoteMending
    {
        internal static readonly CatchAction<Promotion> Copy =
            static (ref Promotion p) => p.Error = p.Source.CopyOutError(p.Error);
    }

    internal static Exception PromoteTemporary(Arena memory, Exception error) =>
        PromoteBy(Promote.Copy, memory, error);

    internal static Exception PromoteFromScope(Arena memory, Exception error) =>
        PromoteBy(PromoteMending.Copy, memory, error);

    static Exception PromoteBy(CatchAction<Promotion> copy, Arena memory, Exception error)
    {
        var promotion = new Promotion { Source = memory, Error = error };
        // A bounded parent can run out of space. Still finish closing
        // every ticket on the original mark if the copy throws.
        return Run(ref promotion, copy) ?? promotion.Error;
    }

    static unsafe Exception? CloseTemporary(nint value, Exception? error, System.Runtime.CatchFrame* mark)
    {
        TemporaryCleanup cleanup;
        // SAFETY: copy the ticket before rewinding the storage that holds it.
        bool borrowed, inner;
        unsafe
        {
            cleanup = *(TemporaryCleanup*)value;
            borrowed = cleanup.Mark.Owner != null;
            inner = mark->Kind == System.Runtime.CatchKind.Cleanup;
        }
        if (error != null)
        {
            var current = Arena.CurrentAllocator();
            // If the caller also allocates in this arena, copying into the
            // parent would put the exception on the wrong side of the mark.
            bool same;
            unsafe { same = borrowed && cleanup.Parent.Context == cleanup.Mark.Owner; }
            // Rounds nest, but a dependency injection scope can outlive the
            // one it was opened in. Only the allocator from before the mark
            // is sure then: the current one, except in a factory cleanup.
            if (!cleanup.Scope)
                Arena.SetAllocator(same ? default : cleanup.Parent);
            else if (inner)
                unsafe { mark->Home.Use(); } // SAFETY: the caller's mark, set by who made it
            if (cleanup.Scope)
                unsafe { error = s_promoteFromScope(cleanup.Memory, error); } // SAFETY: set by ClosesScope
            else
                error = PromoteTemporary(cleanup.Memory, error);
            // Public Run and native regions restored the entry allocator.
            // A factory cleanup may still have a nested temporary allocator.
            // Leave each parent active as its child is reclaimed.
            if (!inner || same || cleanup.Scope)
                Arena.SetAllocator(inner && !cleanup.Scope ? cleanup.Parent : current);
        }
        if (borrowed)
        {
            // SAFETY: the exception has been copied and the round has ended.
            unsafe { cleanup.Memory.Restore(cleanup.Mark); }
        }
        else
            Arena.TemporaryPool.Return(cleanup.Memory);
        return error;
    }
}
#endif
