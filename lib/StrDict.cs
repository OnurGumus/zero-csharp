// StrDict<TValue>: hash map with string keys compared by their text, in an Arena.
// Values can be of any type: numbers, structs, strings or other references.
//
//   StrDict<int> counts = StrDict<int>.Create(keep);
//   int length = In.ReadLine(buffer);
//   ReadOnlySpan<char> word = buffer.Slice(0, length);
//   counts.TryGet(word, out int n);              // looks up a span: no allocation
//   counts.Set(word, n + 1);                     // a new key is copied into keep
//
// Keys are taken as ReadOnlySpan<char> (a string converts implicitly) and a new
// key is copied into the map's arena, so the map never depends on where its
// keys came from: a buffer that is overwritten, or a scratch arena that is
// reset. A removed key's copy stays allocated until the arena is reset.
//
// Values are stored as they are. A reference value (a string, say) points
// wherever it was allocated and must outlive the map's use of it, as in RefList.
//
// Like Dict, StrDict is a handle to a header in the arena, so copies share
// contents, and default(StrDict) is "not created" (lookups miss, Set fails).
// Laid out as Dict and .NET's Dictionary (entries in the order they were
// added, chained from buckets, Remove's freed entries reused), so foreach
// gives .NET's order. Keys are hashed with FNV-1a over their chars.

using System;
using System.Runtime.CompilerServices;

public struct StrDict<TValue>
{
    const int MinCapacity = 8;

    struct Entry
    {
        public string Key; // the map's own copy
        public TValue Value;
        public uint Hash;
        public int Next; // as in Dict: the chain's next entry or -1; free: FreeStart - the next free one
    }

    const int FreeStart = -3;

    struct Header
    {
        public Arena Arena;   // where the map, its keys and its tables live
        public byte* Entries; // Capacity entries, the first Used handed out; reached through At()
        public int* Buckets;  // Capacity buckets: an entry's index + 1, or 0 for none
        public int Capacity;  // always a power of two
        public int Used;      // entries handed out, the free ones included
        public int FreeList;  // the entry the next add takes, or -1
        public int FreeCount;
    }

    Header* _header;

    /// <summary>Returns a new map in <paramref name="arena"/>, or a not-created map if it is out of memory.</summary>
    public static StrDict<TValue> Create(Arena arena, int capacity = 32)
    {
        int rounded = MinCapacity;
        while (rounded < capacity && rounded <= int.MaxValue / 2)
            rounded *= 2;

        Header* header = arena.Alloc<Header>();
        byte* entries = AllocEntries(arena, rounded);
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
        }
        return new StrDict<TValue> { _header = header };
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

    /// <summary>
    /// Inserts or overwrites. A new key is copied into the map's arena. Returns
    /// false if the map isn't created or the arena is full.
    /// </summary>
    public bool Set(ReadOnlySpan<char> key, TValue value)
    {
        if (_header == null)
            return false;
        DebugCheck();

        uint hash = Hash(key);
        int index = Find(key, hash);
        unsafe
        {
            // SAFETY: _header points at a live header (see ArenaList<T>.Add); Find
            // returns an index below Capacity.
            if (index >= 0)
            {
                At(_header, index).Value = value;
                return true;
            }

            if (_header->FreeCount == 0 && _header->Used == _header->Capacity && !Grow(_header))
                return false;

            string copy = Str.ToArenaString(_header->Arena, key);
            if (copy is null)
                return false;
            Insert(_header, copy, value, hash);
        }
        return true;
    }

    public bool TryGet(ReadOnlySpan<char> key, out TValue value)
    {
        if (_header != null)
        {
            DebugCheck();
            int index = Find(key, Hash(key));
            if (index >= 0)
            {
                unsafe { value = At(_header, index).Value; } // SAFETY: a live header; index < Capacity.
                return true;
            }
        }

        value = default;
        return false;
    }

    public bool ContainsKey(ReadOnlySpan<char> key) => TryGet(key, out _);

    /// <summary>Removes a key. Returns false if it wasn't there.</summary>
    public bool Remove(ReadOnlySpan<char> key)
    {
        if (_header == null)
            return false;
        DebugCheck();

        uint hash = Hash(key);
        unsafe
        {
            // SAFETY: a live header; a bucket's index is masked into
            // [0, Capacity), and the chains hold entries below Used.
            int* bucket = &_header->Buckets[(int)hash & (_header->Capacity - 1)];
            int last = -1;
            int i = *bucket - 1;
            while (i >= 0)
            {
                ref Entry entry = ref At(_header, i);
                if (entry.Hash == hash && entry.Key.AsSpan().SequenceEqual(key))
                {
                    // Out of its chain, and first in the free list, as in Dict.
                    if (last < 0)
                        *bucket = entry.Next + 1;
                    else
                        At(_header, last).Next = entry.Next;
                    entry.Key = null;
                    entry.Value = default;
                    entry.Next = FreeStart - _header->FreeList;
                    _header->FreeList = i;
                    _header->FreeCount++;
                    return true;
                }
                last = i;
                i = entry.Next;
            }
        }
        return false;
    }

    /// <summary>
    /// Returns an independent copy in <paramref name="target"/>, keys included, so
    /// it outlives this map's arena. Returns a not-created map if this one isn't
    /// created or the target is out of memory.
    /// </summary>
    /// <remarks>
    /// Values are copied as they are: a reference value still points at the same
    /// object, wherever that lives.
    /// </remarks>
    public StrDict<TValue> Clone(Arena target)
    {
        if (_header == null)
            return default;
        DebugCheck();

        unsafe
        {
            // SAFETY: both headers are live; the copy has as many entries and
            // buckets, so every entry keeps its place.
            int capacity = _header->Capacity;
            Header* header = target.Alloc<Header>();
            byte* entries = AllocEntries(target, capacity);
            int* buckets = target.AllocArray<int>(capacity, Arena.DefaultAlign, zero: false);
            if (header == null || entries == null || buckets == null)
                return default;

            *header = *_header;
            header->Arena = target;
            header->Entries = entries;
            header->Buckets = buckets;
            for (int i = 0; i < capacity; i++)
                buckets[i] = _header->Buckets[i];

            for (int i = 0; i < _header->Used; i++)
            {
                ref Entry source = ref At(_header, i);
                ref Entry copy = ref At(header, i);
                copy = source;
                if (source.Next < -1)
                    continue;
                copy.Key = Str.ToArenaString(target, source.Key);
                if (copy.Key is null)
                    return default;
            }
            return new StrDict<TValue> { _header = header };
        }
    }

    /// <summary>A key with its value, as foreach yields them.</summary>
    public struct Pair
    {
        public string Key; // the map's own copy: valid until the map's arena is reset
        public TValue Value;
    }

    /// <summary>The keys, as .NET's Dictionary.Keys: for foreach and queries, in foreach's order.</summary>
    public StrDictKeys<TValue> Keys => new(this);

    /// <summary>The values, as .NET's Dictionary.Values: for foreach and queries, in foreach's order.</summary>
    public StrDictValues<TValue> Values => new(this);

    /// <summary>
    /// For foreach: every key and value, in the order .NET's Dictionary gives:
    /// the order they were added, except that an add after a Remove takes the
    /// removed entry's place.
    /// </summary>
    /// <remarks>Don't add keys during the loop: the entries may move to a bigger table. Removing is safe, as on .NET.</remarks>
    public Enumerator GetEnumerator()
    {
        if (_header != null)
            DebugCheck();
        return new Enumerator(this);
    }

    // For AsQuery and AsParallel (Seq.cs, SeqParallel.cs), which read the
    // entries slot by slot: how many have been handed out, and what one holds.
    // A slot index below this count stays valid while the arena lives: the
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

    internal bool TryGetSlot(int slot, out Pair pair)
    {
        unsafe
        {
            // SAFETY: slot is below a SlotCount read earlier, and the
            // entries only grow.
            ref Entry entry = ref At(_header, slot);
            pair = new Pair { Key = entry.Key, Value = entry.Value };
            return slot < _header->Used && entry.Next >= -1; // as in Dict
        }
    }

    public struct Enumerator
    {
        readonly StrDict<TValue> _dict;
        int _index;

        internal Enumerator(StrDict<TValue> dict)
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
                    if (At(header, _index).Next >= -1)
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
                    ref Entry entry = ref At(_dict._header, _index);
                    return new Pair { Key = entry.Key, Value = entry.Value };
                }
            }
        }
    }

    // The entry holding key, or -1.
    int Find(ReadOnlySpan<char> key, uint hash)
    {
        unsafe
        {
            // SAFETY: callers checked _header != null; the chains hold
            // entries below Used.
            int i = _header->Buckets[(int)hash & (_header->Capacity - 1)] - 1;
            while (i >= 0)
            {
                ref Entry entry = ref At(_header, i);
                if (entry.Hash == hash && entry.Key.AsSpan().SequenceEqual(key))
                    return i;
                i = entry.Next;
            }
        }
        return -1;
    }

    // Adds a key known to be absent, as Dict.Insert: into the last entry
    // Remove freed, else the next new one (the caller made room).
    static unsafe void Insert(Header* header, string key, TValue value, uint hash)
    {
        unsafe
        {
            int index;
            if (header->FreeCount > 0)
            {
                index = header->FreeList;
                header->FreeList = FreeStart - At(header, index).Next;
                header->FreeCount--;
            }
            else
            {
                index = header->Used++;
            }

            ref Entry entry = ref At(header, index);
            int* bucket = &header->Buckets[(int)hash & (header->Capacity - 1)];
            entry.Key = key;
            entry.Value = value;
            entry.Hash = hash;
            entry.Next = *bucket - 1;
            *bucket = index + 1;
        }
    }

    // Twice the entries and buckets; called only when every entry is in use.
    // Keys are already the map's own copies; the entries keep their places.
    static unsafe bool Grow(Header* header)
    {
        unsafe
        {
            int oldCapacity = header->Capacity;
            if (oldCapacity > int.MaxValue / 2)
                return false;

            int newCapacity = oldCapacity * 2;
            byte* entries = AllocEntries(header->Arena, newCapacity);
            int* buckets = header->Arena.AllocArray<int>(newCapacity);
            if (entries == null || buckets == null)
                return false;

            Header old = *header;
            header->Entries = entries;
            header->Buckets = buckets;
            header->Capacity = newCapacity;
            int mask = newCapacity - 1;
            for (int i = 0; i < oldCapacity; i++)
            {
                ref Entry entry = ref At(header, i);
                entry = At(&old, i);
                int* bucket = &buckets[(int)entry.Hash & mask];
                entry.Next = *bucket - 1;
                *bucket = i + 1;
            }
        }
        return true;
    }

    // A zeroed table: every slot unused.
    static byte* AllocEntries(Arena arena, int capacity)
    {
        nuint size = (nuint)Unsafe.SizeOf<Entry>();
        nuint bytes = size * (nuint)capacity;
        if (bytes / size != (nuint)capacity)
            return null; // overflowed: possible with 32-bit pointers
        return (byte*)arena.Alloc(bytes);
    }

    // Entry i of a table. Entry holds references, so it can't be reached through
    // an Entry*; without a GC, a ref into arena memory is just as good.
    static unsafe ref Entry At(Header* header, int index)
    {
        unsafe
        {
            // SAFETY: the caller keeps index below header->Capacity.
            return ref Unsafe.AsRef<Entry>(header->Entries + (nuint)index * (nuint)Unsafe.SizeOf<Entry>());
        }
    }

    static uint Hash(ReadOnlySpan<char> key)
    {
        uint hash = 2166136261;
        for (int i = 0; i < key.Length; i++)
        {
            char c = key[i];
            hash = (hash ^ (byte)c) * 16777619;
            hash = (hash ^ (byte)(c >> 8)) * 16777619;
        }
        return hash;
    }

    // Under Arena.DebugChecks, stops the program if the map's memory was freed.
    void DebugCheck()
    {
        if (Arena.DebugChecks)
            unsafe { Arena.CheckLive(_header->Arena, _header->Entries, 1); } // SAFETY: callers checked _header != null.
    }
}

/// <summary>A StrDict's keys, in the order its foreach gives them: see <see cref="StrDict{TValue}.Keys"/>.</summary>
public readonly struct StrDictKeys<TValue>
{
    internal readonly StrDict<TValue> Dict;

    internal StrDictKeys(StrDict<TValue> dict) => Dict = dict;

    /// <summary>How many keys there are.</summary>
    public int Count => Dict.Count;

    /// <summary>For foreach: every key, each the map's own copy.</summary>
    public Enumerator GetEnumerator() => new(Dict.GetEnumerator());

    public struct Enumerator
    {
        StrDict<TValue>.Enumerator _pairs;

        internal Enumerator(StrDict<TValue>.Enumerator pairs) => _pairs = pairs;

        public bool MoveNext() => _pairs.MoveNext();

        public string Current => _pairs.Current.Key;
    }
}

/// <summary>A StrDict's values, in the order its foreach gives them: see <see cref="StrDict{TValue}.Values"/>.</summary>
public readonly struct StrDictValues<TValue>
{
    internal readonly StrDict<TValue> Dict;

    internal StrDictValues(StrDict<TValue> dict) => Dict = dict;

    /// <summary>How many values there are.</summary>
    public int Count => Dict.Count;

    /// <summary>For foreach: every value.</summary>
    public Enumerator GetEnumerator() => new(Dict.GetEnumerator());

    public struct Enumerator
    {
        StrDict<TValue>.Enumerator _pairs;

        internal Enumerator(StrDict<TValue>.Enumerator pairs) => _pairs = pairs;

        public bool MoveNext() => _pairs.MoveNext();

        public TValue Current => _pairs.Current.Value;
    }
}
