// ArenaList<T>: growable array backed by an Arena.
//
// ArenaList<T> is a handle (one pointer) to a header that lives in the arena, so
// copies of an ArenaList share the same contents, like passing a pointer in C.
// A default(ArenaList<T>) is "not created": reads see an empty list and Add fails.
//
// Growing extends the buffer in place while it is still the arena's most
// recent allocation; otherwise it copies into a fresh buffer and the old one
// stays allocated until the arena is reset. Out-of-range Get/Set throw.

using System;
using System.Runtime.CompilerServices;

public struct ArenaList<T> where T : unmanaged
{
    const int MinCapacity = 4;

    struct Header
    {
        public Arena Arena; // where the list lives and grows
        public T* Data;
        public int Count;
        public int Capacity;
        public nint Busy; // under Arena.DebugChecks: an exclusive thread or shared setters
    }

    Header* _header;

    const string TwoThreads = "Arena.DebugChecks: an ArenaList was used by two threads at once. Give each thread its own, or take a lock around it.";

    // Under Arena.DebugChecks: stops the program if another thread is adding
    // to or changing this list right now. Returns whether to call Unclaim.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    bool Claim()
    {
        if (!Arena.ThreadsChecked || !Arena.DebugChecks)
            return false;
        DebugCheck(); // first: a freed list's header is garbage to Claim too
        unsafe { return Arena.ClaimFor(&_header->Busy, _header->Arena, TwoThreads); } // SAFETY: callers checked _header != null.
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Unclaim()
    {
        unsafe { Arena.Unclaim(&_header->Busy); } // SAFETY: as in Claim
    }

#if ZERO_DOTNET
    // The arena the list lives in (RefList's GC handles last as long as it holds them).
    internal Arena HomeArena { get { unsafe { return _header == null ? default : _header->Arena; } } } // SAFETY: a created list's header
#endif

    /// <summary>Returns a new list in <paramref name="arena"/>, or a not-created list if it is out of memory.</summary>
    public static ArenaList<T> Create(Arena arena, int initialCapacity = 16)
    {
        if (initialCapacity < MinCapacity)
            initialCapacity = MinCapacity;

        Header* header = arena.Alloc<Header>();
        T* data = arena.AllocArray<T>(initialCapacity, Arena.DefaultAlign, zero: false);
        if (header == null || data == null)
            return default;

        unsafe
        {
            // SAFETY: header was just allocated and zeroed.
            header->Arena = arena;
            header->Data = data;
            header->Capacity = initialCapacity;
        }
        return new ArenaList<T> { _header = header };
    }

    public bool IsCreated => _header != null;

    public int Count
    {
        get
        {
            if (_header == null)
                return 0;
            unsafe { return _header->Count; }
        }
    }

    public int Capacity
    {
        get
        {
            if (_header == null)
                return 0;
            unsafe { return _header->Capacity; }
        }
    }

    /// <summary>Appends an item. Returns false if the list isn't created or the arena is full.</summary>
    public bool Add(T item)
    {
        if (_header == null)
            return false;
        DebugCheck();
        bool mine = Claim();
        bool added = true;
        unsafe
        {
            // SAFETY: _header points at a live header (the arena hasn't been reset;
            // Arena.Reset() is unsafe and its caller promises that).
            if (ListStorage.IsFull(_header->Count, _header->Capacity) && !Grow(1))
                added = false;
            else
                _header->Data[_header->Count++] = item;
        }
        if (mine)
            Unclaim();
        return added;
    }

    /// <summary>
    /// Appends each of <paramref name="items"/>, growing the list once for all
    /// of them. Returns false, and adds none, if the list isn't created or the
    /// arena is full.
    /// </summary>
    public bool AddRange(ReadOnlySpan<T> items)
    {
        if (_header == null)
            return false;
        DebugCheck();
        bool mine = Claim();
        bool added = true;
        unsafe
        {
            // SAFETY: a live header, as in Add. If items is this list's own
            // AsSpan, growing leaves the old buffer allocated, so it stays readable.
            int count = _header->Count;
            if (!ListStorage.HasRoom(count, _header->Capacity, items.Length) && !Grow(items.Length))
                added = false;
            else
            {
                ListStorage.Copy(items, new Span<T>(_header->Data + count, items.Length));
                _header->Count = count + items.Length;
            }
        }
        if (mine)
            Unclaim();
        return added;
    }

    public T Get(int index)
    {
        unsafe
        {
            CheckIndex(index);
            return _header->Data[index]; // SAFETY: CheckIndex validated header and index.
        }
    }

    /// <summary>Different threads may set different items while the list stays the same size and order.</summary>
    public void Set(int index, T value)
    {
        unsafe
        {
            CheckIndex(index);
            bool check = Arena.ThreadsChecked && Arena.DebugChecks;
            if (check)
                Arena.ClaimElement(&_header->Busy, _header->Arena, TwoThreads);
            _header->Data[index] = value; // SAFETY: CheckIndex validated header and index.
            if (check)
                ListStorage.ReleaseElement(ref _header->Busy);
        }
    }

    /// <summary>Pointer to an element. Invalidated by Add (growth) and RemoveAt.</summary>
    public T* GetPtr(int index)
    {
        unsafe
        {
            CheckIndex(index);
            return &_header->Data[index];
        }
    }

    public bool RemoveAt(int index)
    {
        if (_header == null)
            return false;
        DebugCheck();
        bool mine = Claim();
        bool removed = false;
        unsafe
        {
            int count = _header->Count;
            if (ListStorage.InRange(index, count))
            {
                T* data = _header->Data;
                for (int i = index; i < count - 1; i++)
                    data[i] = data[i + 1];
                _header->Count = count - 1;
                removed = true;
            }
        }
        if (mine)
            Unclaim();
        return removed;
    }

    public void Clear()
    {
        if (_header == null)
            return;
        bool mine = Claim();
        unsafe { _header->Count = 0; }
        if (mine)
            Unclaim();
    }

    /// <summary>View of the current items.</summary>
    /// <safety>The span is invalidated by Add (growth), RemoveAt, Clear and resetting the arena.</safety>
    [StorageView]
    public unsafe Span<T> AsSpan()
    {
        if (_header == null)
            return default;
        DebugCheck();
        unsafe { return new Span<T>(_header->Data, _header->Count); }
    }

    /// <summary>
    /// Sorts the items in place. <paramref name="compare"/> returns a negative
    /// number if its first argument goes before its second, a positive one if
    /// after, and zero if either order will do:
    /// <code>
    /// static int ByAge(Person a, Person b) => a.Age - b.Age;
    /// people.Sort(&amp;ByAge);
    /// </code>
    /// Heapsort: no extra memory, and n log n comparisons however the items start
    /// out. Not stable: items that compare equal may end up in either order.
    /// </summary>
    public void Sort(delegate*<T, T, int> compare)
    {
        if (compare == null)
            return;
        Sort(new System.Collections.Generic.FunctionPointerComparer<T>(compare));
    }

    /// <summary>Sorts the items by T's IComparable&lt;T&gt; (<c>Comparer&lt;T&gt;.Default</c>).</summary>
    public void Sort() => Sort(new DefaultComparer<T>());

    /// <summary>
    /// Sorts the items by <paramref name="comparer"/>. A struct is fastest: the
    /// sort is compiled for it, and its Compare is a direct call.
    /// </summary>
    public void Sort<TComparer>(TComparer comparer) where TComparer : System.Collections.Generic.IComparer<T>
    {
        if (_header == null)
            return;
        DebugCheck();
        bool mine = Claim();
        unsafe
        {
            // SAFETY: a live header; comparer only sees items of the list, and
            // nothing changes the list during the sort.
            System.Collections.Generic.Sorting.HeapSort(new Span<T>(_header->Data, _header->Count), comparer);
        }
        if (mine)
            Unclaim();
    }

    /// <summary>
    /// Returns an independent copy in <paramref name="target"/> (this list's own
    /// arena or another one), with just enough capacity for the current items.
    /// Returns a not-created list if this one isn't created or the target is out
    /// of memory.
    /// </summary>
    /// <remarks>
    /// Items are copied as they are. An item that is, or contains, a pointer still
    /// points wherever it did: into the original's arena, if that's where it led.
    /// </remarks>
    public ArenaList<T> Clone(Arena target)
    {
        if (_header == null)
            return default;
        DebugCheck();

        int count = Count;
        ArenaList<T> copy = Create(target, count);
        if (copy._header == null)
            return default;

        unsafe
        {
            // SAFETY: both are live headers; copy has capacity for at least count items.
            ListStorage.Copy(new ReadOnlySpan<T>(_header->Data, count),
                new Span<T>(copy._header->Data, copy._header->Capacity));
            copy._header->Count = count;
        }
        return copy;
    }

    // Removes the first count items, moving the rest to the front (ArenaQueue<T>).
    internal void RemoveFirst(int count)
    {
        if (_header == null || count <= 0)
            return;
        DebugCheck();
        unsafe
        {
            // SAFETY: a live header; count is clamped to Count.
            int total = _header->Count;
            if (count > total)
                count = total;
            T* data = _header->Data;
            for (int i = count; i < total; i++)
                data[i - count] = data[i];
            _header->Count = total - count;
        }
    }

    unsafe bool Grow(int length)
    {
        unsafe
        {
            int oldCapacity = _header->Capacity;
            int count = _header->Count;
            int newCapacity = ListStorage.GrowthCapacity(count, oldCapacity, length);
            if (!Arena.TryArrayBytes(newCapacity, (uint)sizeof(T), out nuint newBytes))
                return false;
            Arena arena = _header->Arena;
            T* oldData = _header->Data;

            // Nothing was allocated after the buffer: just make it longer.
            if (arena.TryExtend(oldData, (nuint)oldCapacity * (nuint)sizeof(T), newBytes))
            {
                _header->Capacity = newCapacity;
                return true;
            }

            T* newData = arena.AllocArray<T>(newCapacity, Arena.DefaultAlign, zero: false);
            if (newData == null)
                return false;

            // Copy only the live elements. The direct loop keeps a single
            // Add from pulling in the span-copy machinery on small targets.
            for (int i = 0; i < count; i++)
                newData[i] = oldData[i];

            _header->Data = newData;
            _header->Capacity = newCapacity;
        }
        return true;
    }

    // Under Arena.DebugChecks, stops the program if the list's memory was freed.
    void DebugCheck()
    {
        if (Arena.DebugChecks)
            unsafe { Arena.CheckLive(_header->Arena, _header->Data, (nuint)_header->Capacity * (nuint)sizeof(T), &_header->Busy, (void**)&_header->Data, TwoThreads); } // SAFETY: callers checked _header != null.
    }

    unsafe void CheckIndex(int index)
    {
        unsafe
        {
            if (_header != null)
                DebugCheck();
            if (_header == null || !ListStorage.InRange(index, _header->Count))
            {
                const string Message = "Index was out of range. Must be non-negative and less than the size of the collection.";
#if ZERO_DOTNET
                throw new ArgumentOutOfRangeException(nameof(index), Message);
#else
                Internal.Runtime.CompilerHelpers.ThrowHelpers.Fail(
                    Internal.Runtime.CompilerHelpers.RuntimeFailure.ArgumentOutOfRange, Message + " (Parameter 'index')");
#endif
            }
        }
    }
}
