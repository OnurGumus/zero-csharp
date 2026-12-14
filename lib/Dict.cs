// Dict<TKey, TValue>: chained hash map backed by an Arena.
//
// Like ArenaList<T>, Dict is a handle to an arena header, so copies share contents,
// and default(Dict) is "not created" (lookups miss, Set fails).
//
// Keys are compared as .NET's Dictionary compares them, by
// EqualityComparer<TKey>.Default: a type's own Equals(T) if it implements
// IEquatable<T> (every primitive does, so 0.0 and -0.0 are one key), an
// enum's value, and a struct field by field otherwise (or by its own Equals
// and GetHashCode), without boxing, except for a struct of the program's own
// that overrides Equals(object) without IEquatable<T>: it gets a real box of
// the other key per comparison (see zerocore's Boxes).
//
// Dict<TKey, TValue, TComparer> takes a comparer of your own: an unmanaged
// struct that implements IEqualityComparer<TKey>, kept in the map's header, so
// it may carry state. ByteEqualityComparer<TKey> compares raw bytes (FNV-1a),
// which is what Dict<TKey, TValue> did before:
//
//   var byLastDigit = Dict<int, int, Modulo>.Create(arena, comparer: new Modulo { By = 10 });

#nullable enable annotations
using System;
using System.Runtime.CompilerServices;
using System.Collections.Generic;

public struct Dict<TKey, TValue, TComparer>
    where TKey : unmanaged
    where TValue : unmanaged
    where TComparer : unmanaged, IEqualityComparer<TKey>
{
    // As .NET's Dictionary: the entries in the order they were added, each
    // bucket the start of a chain of entries (through Next), and the entries
    // Remove freed in a list the next adds take from, the last freed first.
    // So foreach gives the order .NET's Dictionary gives.
    struct Entry
    {
        public TKey Key;
        public TValue Value;
        public uint Hash;
        // The next entry in the bucket's chain, or -1. A free entry's is
        // -3 minus the next free entry (so -2 or less).
        public int Next;
    }

    struct Header
    {
        public Arena Arena; // where the map lives and grows
        public Entry* Entries; // Capacity entries, the first Used of them handed out
        public int* Buckets; // Capacity buckets: an entry's index + 1, or 0 for none
        public nint Busy; // under Arena.DebugChecks: the thread adding or removing (see ArenaList<T>)
        public int Capacity; // always a power of two
        public int Used; // entries handed out, the free ones included
        public int FreeList; // the entry the next add takes, or -1
        public int FreeCount;
        public TComparer Comparer;
    }

    Header* _header;

    const string TwoThreads = "Arena.DebugChecks: a Dict was used by two threads at once. Give each thread its own, or take a lock around it.";

    // As in ArenaList<T>: under Arena.DebugChecks, on targets with threads, stops
    // the program if another thread is changing this map right now.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    bool Claim()
    {
        if (!Arena.ThreadsChecked || !Arena.DebugChecks)
            return false;
        unsafe { return Arena.ClaimFor(&_header->Busy, _header->Arena, TwoThreads); } // SAFETY: callers checked the header, and DebugCheck it's live
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Unclaim()
    {
        unsafe { Arena.Unclaim(&_header->Busy); } // SAFETY: as in Claim
    }

#if ZERO_DOTNET
    // The arena the map lives in (RefDict's GC handles last as long as it holds them).
    internal Arena HomeArena { get { unsafe { return _header == null ? default : _header->Arena; } } } // SAFETY: a created map's header
    internal int SlotCapacity { get { unsafe { return _header == null ? 0 : _header->Capacity; } } } // SAFETY: as above
#endif

    /// <summary>Creates a map in <paramref name="arena"/>. Returns a default map if the arena
    /// is out of memory or <paramref name="capacity"/> exceeds the largest power of two that fits in an int.</summary>
    public static Dict<TKey, TValue, TComparer> Create(Arena arena, int capacity = 32, TComparer comparer = default)
    {
        int rounded = DictStorage.InitialCapacity(capacity);
        if (rounded == 0)
            return default;

        Header* header = arena.Alloc<Header>();
        Entry* entries = arena.AllocArray<Entry>(rounded);
        int* buckets = arena.AllocArray<int>(rounded);
        if (header == null || entries == null || buckets == null)
            return default;

        unsafe
        {
            // SAFETY: header was just allocated and zeroed, the buckets too.
            header->Arena = arena;
            header->Entries = entries;
            header->Buckets = buckets;
            header->Capacity = rounded;
            header->FreeList = -1;
            header->Comparer = comparer;
        }
        return new Dict<TKey, TValue, TComparer> { _header = header };
    }

    public bool IsCreated => _header != null;

    public int Count
    {
        get
        {
            if (_header == null)
                return 0;
            unsafe { return _header->Used - _header->FreeCount; }
        }
    }

    /// <summary>Inserts or overwrites. Returns false if the map isn't created or the arena is full.</summary>
    public bool Set(TKey key, TValue value)
    {
        if (_header == null)
            return false;
        DebugCheck();
        bool mine = Claim();
        bool set = true;
        unsafe
        {
            // SAFETY: _header points at a live header (see ArenaList<T>.Add).
            set = Insert(_header, key, value, Hash(ref _header->Comparer, key), overwrite: true);
        }
        if (mine)
            Unclaim();
        return set;
    }

    /// <summary>
    /// Adds the key if it isn't there yet. Returns true if it was added; false
    /// if it was already there (its value unchanged), or the map isn't created
    /// or the arena is full.
    /// </summary>
    public bool TryAdd(TKey key, TValue value)
    {
        if (_header == null)
            return false;
        DebugCheck();
        bool mine = Claim();
        bool added = false;
        unsafe
        {
            // SAFETY: as in Set.
            uint hash = Hash(ref _header->Comparer, key);
            if (Find(_header, key, hash) == null)
                added = Insert(_header, key, value, hash, overwrite: false);
        }
        if (mine)
            Unclaim();
        return added;
    }

    public bool TryGet(TKey key, out TValue value)
    {
        if (_header != null)
        {
            DebugCheck();
            unsafe
            {
                // SAFETY: a live header.
                Entry* entry = Find(_header, key, Hash(ref _header->Comparer, key));
                if (entry != null)
                {
                    value = entry->Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    public bool ContainsKey(TKey key) => TryGet(key, out _);

    /// <summary>Removes a key. Returns false if it wasn't there.</summary>
    public bool Remove(TKey key)
    {
        if (_header == null)
            return false;
        DebugCheck();
        bool mine = Claim();
        bool removed = false;
        unsafe
        {
            // SAFETY: a live header; a bucket's index is masked into
            // [0, Capacity), and the chains hold entries below Used.
            uint hash = Hash(ref _header->Comparer, key);
            Entry* entries = _header->Entries;
            int* bucket = &_header->Buckets[DictStorage.Bucket(hash, _header->Capacity)];
            int last = -1;
            int i = DictStorage.Head(*bucket);
            while (i >= 0)
            {
                Entry* entry = &entries[i];
                if (entry->Hash == hash && _header->Comparer.Equals(entry->Key, key))
                {
                    // Out of its chain, and first in the free list.
                    ref int link = ref (last < 0 ? ref *bucket : ref entries[last].Next);
                    DictStorage.Unlink(ref link, last < 0, entry->Next);
                    entry->Key = default;
                    entry->Value = default;
                    entry->Next = DictStorage.FreeLink(_header->FreeList);
                    _header->FreeList = i;
                    _header->FreeCount++;
                    removed = true;
                    break;
                }
                last = i;
                i = entry->Next;
            }
        }
        if (mine)
            Unclaim();
        return removed;
    }

    /// <summary>Removes every key. The table keeps its capacity.</summary>
    public void Clear()
    {
        if (_header == null)
            return;
        DebugCheck();
        bool mine = Claim();
        unsafe
        {
            // SAFETY: a live header with Capacity entries and buckets.
            for (int i = 0; i < _header->Used; i++)
                _header->Entries[i] = default;
            for (int i = 0; i < _header->Capacity; i++)
                _header->Buckets[i] = 0;
            _header->Used = 0;
            _header->FreeList = -1;
            _header->FreeCount = 0;
        }
        if (mine)
            Unclaim();
    }

    // Whether both handles share one table.
    internal bool SameAs(Dict<TKey, TValue, TComparer> other) => _header == other._header;

    // Removes each key that shouldRemove(state, key) says to, and returns how
    // many. Removing frees the entry where it is; nothing moves.
    internal int RemoveWhere<TState>(TState state, delegate*<TState, TKey, bool> shouldRemove)
    {
        if (_header == null)
            return 0;
        DebugCheck();
        int removed = 0;
        unsafe
        {
            // SAFETY: a live header; i stays below Used. shouldRemove is
            // the caller's function, called with keys of the map.
            for (int i = 0; i < _header->Used; i++)
            {
                Entry* entry = &_header->Entries[i];
                if (entry->Next >= -1 && shouldRemove(state, entry->Key))
                {
                    Remove(entry->Key);
                    removed++;
                }
            }
        }
        return removed;
    }

    /// <summary>A key with its value, as foreach yields them.</summary>
    public struct Pair
    {
        public TKey Key;
        public TValue Value;
    }

    /// <summary>The keys, as .NET's Dictionary.Keys: for foreach and queries, in foreach's order.</summary>
    public DictKeys<TKey, TValue, TComparer> Keys => new(this);

    /// <summary>The values, as .NET's Dictionary.Values: for foreach and queries, in foreach's order.</summary>
    public DictValues<TKey, TValue, TComparer> Values => new(this);

    /// <summary>
    /// For foreach: every key and value, in the order .NET's Dictionary
    /// gives: the order they were added, except that an add after a Remove
    /// takes the removed entry's place.
    /// <code>foreach (var pair in scores) total += pair.Value;</code>
    /// </summary>
    /// <remarks>Don't add keys during the loop: the entries may move to a bigger table. Removing is safe, as on .NET.</remarks>
    public Enumerator GetEnumerator()
    {
        if (_header != null)
            DebugCheck();
        return new Enumerator(this);
    }

    // For AsParallel (SeqParallel.cs), which cuts the entries into ranges of
    // slots: how many entries have been handed out, and what one holds. A
    // slot index below this count stays valid while the arena lives: the
    // entries only grow, and growing keeps each where it was.
    internal int SlotCount
    {
        get
        {
            if (_header == null)
                return 0;
            DebugCheck();
            unsafe { return _header->Used; } // SAFETY: a live header.
        }
    }

    // The end of the entries as they are now, for a query over the whole
    // map (SlotSource), which reads up to it as it goes: no DebugCheck, as
    // it's read for every item.
    internal int SlotEnd
    {
        get
        {
            if (_header == null)
                return 0;
            unsafe { return _header->Used; } // SAFETY: a created map's header
        }
    }

    internal bool TryGetSlot(int slot, out TKey key, out TValue value)
    {
        unsafe
        {
            // SAFETY: slot is below a SlotCount read earlier, and the
            // entries only grow. One at or past Used now was cleared (Clear
            // zeroes them, and a zeroed Next would look in use).
            Entry* entry = &_header->Entries[slot];
            key = entry->Key;
            value = entry->Value;
            return slot < _header->Used && entry->Next >= -1;
        }
    }

    public struct Enumerator
    {
        readonly Dict<TKey, TValue, TComparer> _dict;
        int _index;

        internal Enumerator(Dict<TKey, TValue, TComparer> dict)
        {
            _dict = dict;
            _index = -1;
        }

        public bool MoveNext()
        {
            Header* header = _dict._header;
            if (header == null)
                return false;
            unsafe
            {
                // SAFETY: a live header; _index stays below Used.
                while (++_index < header->Used)
                {
                    if (header->Entries[_index].Next >= -1)
                        return true;
                }
            }
            return false;
        }

        public Pair Current
        {
            get
            {
                unsafe
                {
                    // SAFETY: MoveNext returned true, so _index names a used entry.
                    Entry* entry = &_dict._header->Entries[_index];
                    return new Pair { Key = entry->Key, Value = entry->Value };
                }
            }
        }
    }

    // Under Arena.DebugChecks, stops the program if the map's memory was freed.
    void DebugCheck()
    {
        if (Arena.DebugChecks)
            unsafe { Arena.CheckLive(_header->Arena, _header->Entries, (nuint)_header->Capacity * (nuint)sizeof(Entry), &_header->Busy, (void**)&_header->Entries, TwoThreads); } // SAFETY: callers checked _header != null.
    }

    /// <summary>
    /// Returns an independent copy in <paramref name="target"/> (this map's own
    /// arena or another one). Returns a not-created map if this one isn't created
    /// or the target is out of memory.
    /// </summary>
    /// <remarks>
    /// Keys and values are copied as they are. One that is, or contains, a pointer
    /// still points wherever it did: into the original's arena, if that's where
    /// it led.
    /// </remarks>
    public Dict<TKey, TValue, TComparer> Clone(Arena target)
    {
        if (_header == null)
            return default;
        DebugCheck();

        unsafe
        {
            // SAFETY: _header is a live header with Capacity entries and
            // buckets; the copy has as many, so every entry keeps its place.
            int capacity = _header->Capacity;
            Header* header = target.Alloc<Header>();
            Entry* entries = target.AllocArray<Entry>(capacity);
            int* buckets = target.AllocArray<int>(capacity, Arena.DefaultAlign, zero: false);
            if (header == null || entries == null || buckets == null)
                return default;

            for (int i = 0; i < _header->Used; i++)
                entries[i] = _header->Entries[i];
            for (int i = 0; i < capacity; i++)
                buckets[i] = _header->Buckets[i];

            header->Arena = target;
            header->Entries = entries;
            header->Buckets = buckets;
            header->Capacity = capacity;
            header->Used = _header->Used;
            header->FreeList = _header->FreeList;
            header->FreeCount = _header->FreeCount;
            header->Comparer = _header->Comparer;
            return new Dict<TKey, TValue, TComparer> { _header = header };
        }
    }

    // The entry holding key, or null.
    static unsafe Entry* Find(Header* header, TKey key, uint hash)
    {
        unsafe
        {
            int i = DictStorage.Head(header->Buckets[DictStorage.Bucket(hash, header->Capacity)]);
            while (i >= 0)
            {
                Entry* entry = &header->Entries[i];
                if (entry->Hash == hash && header->Comparer.Equals(entry->Key, key))
                    return entry;
                i = entry->Next;
            }
            return null;
        }
    }

    // overwrite: false when the caller knows the key isn't there (TryAdd),
    // which saves looking for it. False if the table had to grow and the
    // arena is out of memory.
    static unsafe bool Insert(Header* header, TKey key, TValue value, uint hash, bool overwrite)
    {
        unsafe
        {
            if (overwrite)
            {
                Entry* found = Find(header, key, hash);
                if (found != null)
                {
                    found->Value = value;
                    return true;
                }
            }

            // As .NET: the last entry Remove freed, else the next new one.
            int index;
            if (header->FreeCount > 0)
            {
                index = header->FreeList;
                header->FreeList = DictStorage.FreeLink(header->Entries[index].Next);
                header->FreeCount--;
            }
            else
            {
                if (header->Used == header->Capacity && !Grow(header))
                    return false;
                index = header->Used++;
            }

            Entry* entry = &header->Entries[index];
            int* bucket = &header->Buckets[DictStorage.Bucket(hash, header->Capacity)];
            entry->Key = key;
            entry->Value = value;
            entry->Hash = hash;
            entry->Next = DictStorage.Prepend(ref *bucket, index);
            return true;
        }
    }

    // Twice the entries and buckets; called only when every entry is in use.
    static unsafe bool Grow(Header* header)
    {
        unsafe
        {
            int oldCapacity = header->Capacity;
            int newCapacity = DictStorage.Grow(oldCapacity);
            if (newCapacity == 0)
                return false;

            Entry* entries = header->Arena.AllocArray<Entry>(newCapacity);
            int* buckets = header->Arena.AllocArray<int>(newCapacity);
            if (entries == null || buckets == null)
                return false;

            // The entries keep their places; only the chains change.
            for (int i = 0; i < oldCapacity; i++)
            {
                entries[i] = header->Entries[i];
                int* bucket = &buckets[DictStorage.Bucket(entries[i].Hash, newCapacity)];
                entries[i].Next = DictStorage.Prepend(ref *bucket, i);
            }
            header->Entries = entries;
            header->Buckets = buckets;
            header->Capacity = newCapacity;
        }
        return true;
    }

    // The comparer's hash code, mixed so that its low bits, which pick the slot,
    // depend on all of its bits: int's hash code is the int itself, and keys
    // that are all multiples of 64 would otherwise share a slot.
    static uint Hash(ref TComparer comparer, TKey key)
    {
        uint hash = (uint)comparer.GetHashCode(key);
        hash ^= hash >> 16;
        hash *= 0x7FEB352D;
        hash ^= hash >> 15;
        hash *= 0x846CA68B;
        hash ^= hash >> 16;
        return hash;
    }
}

// Dict<TKey, TValue>: a Dict whose keys are compared by EqualityComparer<TKey>.Default.
public struct Dict<TKey, TValue>
    where TKey : unmanaged
    where TValue : unmanaged
{
    Dict<TKey, TValue, DefaultEqualityComparer<TKey>> _map;

    /// <summary>Creates a map in <paramref name="arena"/>. Returns a default map if the arena
    /// is out of memory or <paramref name="capacity"/> exceeds the largest power of two that fits in an int.</summary>
    public static Dict<TKey, TValue> Create(Arena arena, int capacity = 32)
        => new Dict<TKey, TValue> { _map = Dict<TKey, TValue, DefaultEqualityComparer<TKey>>.Create(arena, capacity) };

    public bool IsCreated => _map.IsCreated;

    public int Count => _map.Count;

    /// <summary>Inserts or overwrites. Returns false if the map isn't created or the arena is full.</summary>
    public bool Set(TKey key, TValue value) => _map.Set(key, value);

    /// <summary>
    /// Adds the key if it isn't there yet. Returns true if it was added; false
    /// if it was already there (its value unchanged), or the map isn't created
    /// or the arena is full.
    /// </summary>
    public bool TryAdd(TKey key, TValue value) => _map.TryAdd(key, value);

    public bool TryGet(TKey key, out TValue value) => _map.TryGet(key, out value);

    public bool ContainsKey(TKey key) => _map.ContainsKey(key);

    /// <summary>Removes a key. Returns false if it wasn't there.</summary>
    public bool Remove(TKey key) => _map.Remove(key);

    /// <summary>Removes every key. The table keeps its capacity.</summary>
    public void Clear() => _map.Clear();

    /// <summary>A key with its value, as foreach yields them.</summary>
    public struct Pair
    {
        public TKey Key;
        public TValue Value;
    }

    /// <summary>
    /// For foreach: every key and value, in no particular order.
    /// <code>foreach (var pair in scores) total += pair.Value;</code>
    /// </summary>
    /// <remarks>Don't Set or Remove during the loop: entries move, so some may be skipped or seen twice.</remarks>
    /// <summary>The keys, as .NET's Dictionary.Keys: for foreach and queries, in foreach's order.</summary>
    public DictKeys<TKey, TValue, DefaultEqualityComparer<TKey>> Keys => _map.Keys;

    /// <summary>The values, as .NET's Dictionary.Values: for foreach and queries, in foreach's order.</summary>
    public DictValues<TKey, TValue, DefaultEqualityComparer<TKey>> Values => _map.Values;

    public Enumerator GetEnumerator() => new Enumerator(_map.GetEnumerator());

    internal Dict<TKey, TValue, DefaultEqualityComparer<TKey>> Map => _map; // for AsParallel

    public struct Enumerator
    {
        Dict<TKey, TValue, DefaultEqualityComparer<TKey>>.Enumerator _inner;

        internal Enumerator(Dict<TKey, TValue, DefaultEqualityComparer<TKey>>.Enumerator inner) => _inner = inner;

        public bool MoveNext() => _inner.MoveNext();

        public Pair Current
        {
            get
            {
                var pair = _inner.Current;
                return new Pair { Key = pair.Key, Value = pair.Value };
            }
        }
    }

    /// <summary>
    /// Returns an independent copy in <paramref name="target"/> (this map's own
    /// arena or another one). Returns a not-created map if this one isn't created
    /// or the target is out of memory.
    /// </summary>
    /// <remarks>
    /// Keys and values are copied as they are. One that is, or contains, a pointer
    /// still points wherever it did: into the original's arena, if that's where
    /// it led.
    /// </remarks>
    public Dict<TKey, TValue> Clone(Arena target) => new Dict<TKey, TValue> { _map = _map.Clone(target) };

#if ZERO_DOTNET
    internal Arena HomeArena => _map.HomeArena;
    internal int SlotCapacity => _map.SlotCapacity;
#endif
}

// Compares keys by their raw bytes, and hashes them with FNV-1a. Exact for
// integers and for structs without padding; not value equality for floats
// (0.0 and -0.0 differ) or for structs whose padding bytes may differ.
public struct ByteEqualityComparer<T> : IEqualityComparer<T> where T : unmanaged
{
    public bool Equals(T x, T y)
    {
        byte* pa = (byte*)&x;
        byte* pb = (byte*)&y;
        unsafe
        {
            // SAFETY: both point at local copies, sizeof(T) bytes long.
            for (int i = 0; i < sizeof(T); i++)
            {
                if (pa[i] != pb[i])
                    return false;
            }
        }
        return true;
    }

    public int GetHashCode(T value)
    {
        byte* p = (byte*)&value;
        uint hash = 2166136261;
        unsafe
        {
            // SAFETY: p points at the local copy of value, sizeof(T) bytes long.
            for (int i = 0; i < sizeof(T); i++)
                hash = (hash ^ p[i]) * 16777619;
        }
        return (int)hash;
    }
}

/// <summary>A Dict's keys, in the order its foreach gives them: see <see cref="Dict{TKey, TValue}.Keys"/>.</summary>
public readonly struct DictKeys<TKey, TValue, TComparer>
    where TKey : unmanaged
    where TValue : unmanaged
    where TComparer : unmanaged, IEqualityComparer<TKey>
{
    internal readonly Dict<TKey, TValue, TComparer> Dict;

    internal DictKeys(Dict<TKey, TValue, TComparer> dict) => Dict = dict;

    /// <summary>How many keys there are.</summary>
    public int Count => Dict.Count;

    /// <summary>For foreach: every key.</summary>
    public Enumerator GetEnumerator() => new(Dict.GetEnumerator());

    public struct Enumerator
    {
        Dict<TKey, TValue, TComparer>.Enumerator _pairs;

        internal Enumerator(Dict<TKey, TValue, TComparer>.Enumerator pairs) => _pairs = pairs;

        public bool MoveNext() => _pairs.MoveNext();

        public TKey Current => _pairs.Current.Key;
    }
}

/// <summary>A Dict's values, in the order its foreach gives them: see <see cref="Dict{TKey, TValue}.Values"/>.</summary>
public readonly struct DictValues<TKey, TValue, TComparer>
    where TKey : unmanaged
    where TValue : unmanaged
    where TComparer : unmanaged, IEqualityComparer<TKey>
{
    internal readonly Dict<TKey, TValue, TComparer> Dict;

    internal DictValues(Dict<TKey, TValue, TComparer> dict) => Dict = dict;

    /// <summary>How many values there are.</summary>
    public int Count => Dict.Count;

    /// <summary>For foreach: every value.</summary>
    public Enumerator GetEnumerator() => new(Dict.GetEnumerator());

    public struct Enumerator
    {
        Dict<TKey, TValue, TComparer>.Enumerator _pairs;

        internal Enumerator(Dict<TKey, TValue, TComparer>.Enumerator pairs) => _pairs = pairs;

        public bool MoveNext() => _pairs.MoveNext();

        public TValue Current => _pairs.Current.Value;
    }
}

// Compares keys by EqualityComparer<T>.Default, as .NET's Dictionary and
// ArenaHashSet do: what Dict<TKey, TValue> and ArenaHashSet<T> use.
public struct DefaultEqualityComparer<T> : IEqualityComparer<T>
{
    public bool Equals(T? x, T? y) => EqualityComparer<T>.Default.Equals(x, y);

    public int GetHashCode(T value) => EqualityComparer<T>.Default.GetHashCode(value!);
}

// Comparer<T>.Default as a struct, so a sort or a heap over it is compiled for
// T and the call to Compare is direct: what Sort() and
// ArenaPriorityQueue<TElement, TPriority> use, as .NET's do.
public struct DefaultComparer<T> : IComparer<T>
{
    public int Compare(T? x, T? y) => Comparer<T>.Default.Compare(x, y);
}
