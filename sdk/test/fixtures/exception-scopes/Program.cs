using System;

static class Program
{
    static int index = 1;

    static void Work(Arena arena)
    {
        // SAFETY: no objects escape the scope, even on failure.
        unsafe
        {
            var scope = arena.AllocateObjectsHere();
            int value = (new int[1])[index];
            scope.Dispose();
        }
    }

    static void LeaveOpen(Arena arena)
    {
        // SAFETY: the caller throws before any object can escape.
        unsafe { _ = arena.AllocateObjectsHere(); }
    }

    static bool HandOverToParent(Arena arena)
    {
        int completed = 0;
        for (int i = 0; i < 5; i++)
        {
            try
            {
                try { LeaveOpen(arena); }
                finally { completed++; }
                _ = (new int[1])[index];
            }
            catch (IndexOutOfRangeException) { }
        }
        // ZeroLeakReport also verifies all five records were retired.
        return completed == 5;
    }

    static void ThrowInScope(Arena arena, bool rewindObjects)
    {
        // SAFETY: the using cleanup promotes the exception before rewinding.
        unsafe
        {
            if (rewindObjects)
            {
                using (arena.OpenObjectScope())
                    throw new FormatException("object" + index);
            }
            using (arena.AllocateObjectsHere())
            using (arena.OpenScope())
                throw new FormatException("raw" + index);
        }
    }

    static Arena.ObjectScope Open(Arena arena)
    {
        // SAFETY: the caller closes the returned scope.
        unsafe { return arena.OpenObjectScope(); }
    }

#if OUT_SCOPE
    static void Assign(Arena arena, out Arena.ObjectScope scope) => scope = Open(arena);
#elif REF_SCOPE
    static void Assign(Arena arena, ref Arena.ObjectScope scope) => scope = Open(arena);
#endif

    static string CopyFromCatch(Arena arena)
    {
        Arena.ObjectScope objects = default;
#if REF_ALIAS
        ref Arena.ObjectScope alias = ref objects;
#endif
        try
        {
            // SAFETY: only the copy in the parent leaves the scope.
#if OUT_SCOPE
            Assign(arena, out objects);
#elif REF_SCOPE
            Assign(arena, ref objects);
#else
            objects = Open(arena);
#endif
            throw new FormatException("caught" + index);
        }
        catch (FormatException e)
        {
            nuint before = arena.Used;
            string message = e.Message + index;
            if (arena.Used <= before) return "wrong allocator";
#if REF_ALIAS
            return alias.CopyOut(message);
        }
        finally { alias.Dispose(); }
#else
            return objects.CopyOut(message);
        }
        finally { objects.Dispose(); }
#endif
    }

    static bool Nested(Arena first, Arena second, bool closeInner, bool reverse)
    {
        Arena.ObjectScope a = default, b = default;
        try
        {
            // SAFETY: the handler never exports an arena reference.
            unsafe
            {
                if (reverse)
                {
                    b = first.OpenObjectScope();
                    a = second.OpenObjectScope();
                }
                else
                {
                    a = first.OpenObjectScope();
                    b = second.OpenObjectScope();
                }
            }
            if (closeInner)
            {
                if (reverse) a.Dispose();
                else b.Dispose();
            }
            // The abandoned callee deliberately switches back to the
            // first arena. Its allocations belong to the outer rewind.
            Work(first);
            return false;
        }
        catch (IndexOutOfRangeException)
        {
            var live = closeInner ? first : second;
            nuint before = live.Used;
            string text = "nested" + index;
            return text == "nested1" && live.Used > before;
        }
        finally
        {
            if (reverse) { a.Dispose(); b.Dispose(); }
            else { b.Dispose(); a.Dispose(); }
        }
    }

    static bool CopiedScope(Arena first, Arena second, bool closeInner)
    {
        Arena.ObjectScope copy = default, inner = default;
        try
        {
            var original = Open(first);
            inner = Open(second);
            copy = original;
            if (closeInner) inner.Dispose();
            Work(first);
            return false;
        }
        catch (IndexOutOfRangeException)
        {
            var active = closeInner ? first : second;
            nuint before = active.Used;
            string text = "copy" + index;
            return active.Used > before && text == "copy1";
        }
        finally { inner.Dispose(); copy.Dispose(); }
    }

    static string AcrossLoop(Arena arena)
    {
        Arena.ObjectScope scope = default;
        string message = null;
        while (true)
        {
            if (message != null)
            {
                string copy = scope.CopyOut(message);
                scope.Dispose();
                return copy;
            }
            try
            {
                scope = Open(arena);
                throw new FormatException("loop" + index);
            }
            catch (FormatException e) { message = e.Message; }
        }
    }

#if FIELD_SCOPE || WRAPPED_SCOPE || WRAPPED_CALL
    ref struct Holder { public Arena.ObjectScope Objects; }

#if WRAPPED_SCOPE || WRAPPED_CALL
    ref struct Wrapper
    {
        public Holder Inner;
        public void Start(Arena arena) => Inner.Objects = Open(arena);
    }

    static Wrapper Make(Arena arena) =>
        new Wrapper { Inner = new Holder { Objects = Open(arena) } };

    static string WrappedScope(Arena arena)
    {
        Wrapper wrapper = default;
        try
        {
#if WRAPPED_CALL
            wrapper.Start(arena);
#else
            wrapper = Make(arena);
#endif
            throw new FormatException("wrapped" + index);
        }
        catch (FormatException e) { return wrapper.Inner.Objects.CopyOut(e.Message); }
        finally { wrapper.Inner.Objects.Dispose(); }
    }
#else
    static string FieldScope(Arena arena)
    {
        Holder holder = default;
        try
        {
            holder.Objects = Open(arena);
            throw new FormatException("field" + index);
        }
        catch (FormatException e) { return holder.Objects.CopyOut(e.Message); }
        finally { holder.Objects.Dispose(); }
    }
#endif
#endif

    ref struct Slot<T> where T : allows ref struct
    {
        public T Value;
        public int Count;
    }

    static int PlainSlot()
    {
        Slot<int> slot = default;
        try
        {
            slot.Value = index;
            slot.Count = 2;
            throw new FormatException();
        }
        catch (FormatException) { return slot.Value + slot.Count; }
    }

#if GENERIC_FIELD || NESTED_FIELD || GENERIC_REF
    ref struct Box<T> where T : allows ref struct
    {
        public Slot<T> Inner;
    }

    static void Set<T>(ref Slot<T> slot, T value) where T : allows ref struct
        => slot.Value = value;

    static Slot<T> MakeSlot<T>(T value) where T : allows ref struct
        => new Slot<T> { Value = value };

    static string GenericScope(Arena arena)
    {
#if NESTED_FIELD
        Box<Arena.ObjectScope> box = default;
#else
        Slot<Arena.ObjectScope> slot = default;
#endif
        try
        {
#if GENERIC_FIELD
            slot.Value = Open(arena);
#elif GENERIC_REF
            Set(ref slot, Open(arena));
#else
            box.Inner = MakeSlot(Open(arena));
#endif
            throw new FormatException("generic" + index);
        }
#if NESTED_FIELD
        catch (FormatException e) { return box.Inner.Value.CopyOut(e.Message); }
        finally { box.Inner.Value.Dispose(); }
#else
        catch (FormatException e) { return slot.Value.CopyOut(e.Message); }
        finally { slot.Value.Dispose(); }
#endif
    }
#endif

    static bool CloseBeforeThrow(Arena parent, Arena child, bool useCopy)
    {
        nuint initial = child.Used;
        var outer = Open(parent);
        var scope = Open(child);
        try
        {
            if (useCopy)
            {
                using (scope) throw new FormatException("nested" + index);
            }
            scope.Dispose();
            // Reuse the record before recovery. Closing the replacement
            // must not change the allocator saved for the parent.
            var replacement = Open(child);
            replacement.Dispose();
            throw new FormatException("direct" + index);
        }
        catch (FormatException e)
        {
            nuint before = parent.Used;
            string text = e.Message + index;
            return parent.Used > before && child.Used == initial &&
                text == (useCopy ? "nested11" : "direct11");
        }
        finally { outer.Dispose(); }
    }

    static bool SameArena(Arena first, Arena second)
    {
        var outer = Open(first);
        try
        {
            // Leave the middle scope for recovery. Closing the newer
            // first-arena scope must not switch the snapshot to second.
            _ = Open(second);
            var inner = Open(first);
            inner.Dispose();
            throw new FormatException();
        }
        catch (FormatException)
        {
            nuint before = first.Used;
            string text = "again" + index;
            return first.Used > before && text == "again1";
        }
        finally { outer.Dispose(); }
    }

    static bool CloseLasting(Arena arena, bool useCopy)
    {
        var objects = Open(arena);
        var lasting = System.Runtime.ObjectAllocator.Lasting();
        try
        {
            if (useCopy)
            {
                using (lasting) throw new FormatException();
            }
            lasting.Dispose();
            throw new FormatException();
        }
        catch (FormatException)
        {
            nuint before = arena.Used;
            string text = "lasting" + index;
            return arena.Used > before && text == "lasting1";
        }
        finally { objects.Dispose(); }
    }

#if LIVE_LASTING || LIVE_GUARD
    static void LiveOverride()
    {
#if LIVE_LASTING
        System.Runtime.ObjectAllocator.LastingScope scope = default;
#else
        Arena.HeapGuard scope = default;
#endif
        try
        {
#if LIVE_LASTING
            scope = System.Runtime.ObjectAllocator.Lasting();
#else
            scope = Arena.GuardHeapAllocations();
#endif
            throw new FormatException();
        }
        finally { scope.Dispose(); }
    }
#endif

    static bool CloseGuard()
    {
        var guard = Arena.GuardHeapAllocations();
        try
        {
            guard.Dispose();
            throw new FormatException();
        }
        catch (FormatException)
        {
            string text = "heap" + index;
            return text == "heap1";
        }
    }

    static bool FixedBuffer()
    {
        int[] values = [1, 2];
        // SAFETY: the fixed pointer stays inside the array's lifetime.
        unsafe
        {
            fixed (int* p = values)
            {
                try
                {
                    p[0] = 40;
                    throw new FormatException();
                }
                catch (FormatException) { p[0] += p[1]; }
            }
        }
        return values[0] == 42;
    }

    static void Finish(Arena arena)
    {
        // SAFETY: all callbacks have ended and no objects are retained.
        unsafe
        {
            var next = arena.AllocateObjectsHere();
            next.Dispose();
            arena.Reset();
            arena.Destroy();
        }
    }

    sealed class WithDetail : Exception
    {
        public string Detail;
        public object[] Links;
    }

    static bool MixedGraph(Arena arena)
    {
        // SAFETY: the exception survives the mark. Its later field must
        // survive too, including after the reclaimed space is overwritten.
        unsafe
        {
            using (arena.AllocateObjectsHere())
            {
                var original = new WithDetail();
                object[] links = new object[2];
                original.Links = links;
                links[0] = original;
                try
                {
                    using (arena.OpenScope())
                    {
                        original.Detail = "inside" + index;
                        links[1] = original.Detail;
                        throw original;
                    }
                }
                catch (WithDetail caught)
                {
                    string replacement = "reused" + index;
                    return ReferenceEquals(original, caught) && caught.Detail == "inside1"
                        && ReferenceEquals(links, caught.Links) && ReferenceEquals(links[0], caught)
                        && ReferenceEquals(links[1], caught.Detail) && replacement == "reused1";
                }
            }
        }
    }

    static bool RethrowExisting(Arena arena, bool objects)
    {
        // SAFETY: the exception and its message both predate the mark.
        unsafe
        {
            using (arena.AllocateObjectsHere())
            {
                var original = new FormatException("original" + index);
                using (Arena.GuardHeapAllocations())
                {
                    try
                    {
                        if (objects)
                        {
                            using (arena.OpenObjectScope())
                            {
                                _ = new byte[index];
                                throw original;
                            }
                        }
                        using (arena.OpenScope())
                        {
                            _ = new byte[64000 + index];
                            throw original;
                        }
                    }
                    catch (FormatException caught)
                    {
                        return ReferenceEquals(original, caught) && caught.Message == "original1";
                    }
                }
            }
        }
    }

    static int Main()
    {
        // The implicit finally is the first recovery point on this thread.
        bool entered = false;
        using (Arena.GuardHeapAllocations())
            entered = true;
        if (!entered) return 19;
        // No prior Catch.Run or Temporary to install the tracker.
        var arena = Arena.Create();
        for (int i = 0; i < 5; i++)
        {
            try { Work(arena); return 1; }
            catch (IndexOutOfRangeException) { }
        }
        // A stack buffer owned by the calling method survives a throw.
        Span<int> seen = stackalloc int[2];
        nuint before = arena.Used;
        for (int i = 0; i < 2; i++)
        {
            try { ThrowInScope(arena, i == 0); return 2; }
            catch (FormatException e)
            {
                seen[i] = e.Message.Length;
                if (arena.Used != before || e.Message != (i == 0 ? "object1" : "raw1"))
                    return 3;
            }
        }
        if (seen[0] != 7 || seen[1] != 4) return 4;
        if (CopyFromCatch(arena) != "caught11" || arena.Used != before) return 5;
        var second = Arena.Create();
        for (int i = 0; i < 4; i++)
            if (!Nested(arena, second, (i & 1) != 0, i >= 2)) return 6;
        if (arena.Used != before || second.Used != 0) return 7;
        if (!FixedBuffer()) return 8;
        if (AcrossLoop(arena) != "loop1" || arena.Used != before) return 9;
        if (!CloseBeforeThrow(second, arena, false)) return 10;
        if (!CloseBeforeThrow(second, arena, true)) return 11;
        if (!SameArena(second, arena)) return 12;
        if (!CloseLasting(second, false)) return 13;
        if (!CloseLasting(second, true)) return 14;
        if (!CloseGuard()) return 15;
        if (PlainSlot() != 3) return 16;
        if (!CopiedScope(arena, second, false)) return 17;
        if (!CopiedScope(arena, second, true)) return 18;
        if (!RethrowExisting(arena, false) || !RethrowExisting(arena, true)) return 20;
        if (!MixedGraph(arena)) return 21;
        if (!HandOverToParent(arena)) return 22;
        Finish(second);
        Finish(arena);
        Console.WriteLine("PASS");
        return 0;
    }
}
