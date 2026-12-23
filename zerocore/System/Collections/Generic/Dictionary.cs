// Dictionary<TKey, TValue>: .NET's hash map, for keys and values of any type.
//
//   var ages = new Dictionary<string, int>();
//   ages["Ada"] = 36;
//   if (ages.TryGetValue("Ada", out int age)) ...
//   foreach (var (name, years) in ages) ...
//
// The members, the order enumeration gives (the order keys were added in;
// a removed key's place is reused by the next key added, the latest freed
// first), the table sizes, and the exceptions and their messages are .NET's;
// scripts/collections-check compares them with .NET's over random operations.
// Keys are compared by the comparer given, or EqualityComparer<TKey>.Default.
//
// Memory: the keys and values are in an array of entries, with an array of
// buckets beside it, from where the dictionary itself came from (the heap, or
// an arena), whatever scope is open when it grows (CollectionMemory.cs). One
// on the heap gives back the arrays it outgrows. Removing keys doesn't give
// memory back (their entries are reused); TrimExcess does.

#nullable enable annotations
using System.Diagnostics.CodeAnalysis;
namespace System.Collections.Generic
{
    /// <summary>A map from keys to values, by hash.</summary>
    public class Dictionary<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>, IHasCollectionHome
    {
        private const int StartOfFreeList = -3;

        internal struct Entry
        {
            public uint hashCode;
            // 0-based index of the next entry in the chain, -1 at its end; for a
            // free entry, StartOfFreeList - the next free one.
            public int next;
            public TKey key;
            public TValue value;
        }

        private int[]? _buckets;       // 1-based index into _entries; 0 for none
        internal Entry[]? _entries;

        // Both arrays exist once capacity is positive. Use these only after
        // allocating storage or checking that an index is in range.
        private int[] Buckets => _buckets!;
        private Entry[] Entries => _entries!;
        private CollectionHome _home = CollectionHome.Here(); // where its arrays come from

        void IHasCollectionHome.Copied(nint arena)
        {
            _home = _home.MovedFrom(arena);
            if (_buckets == null)
                return;
            // The same buckets, refilled from hashes taken again.
            new Span<int>(_buckets).Clear();
            Entry[] entries = _entries!;
            for (int i = 0; i < _count; i++)
            {
                if (entries[i].next >= -1)
                {
                    uint hashCode = (uint)_comparer.GetHashCode(entries[i].key);
                    entries[i].hashCode = hashCode;
                    ref int bucket = ref Buckets[hashCode % (uint)Buckets.Length];
                    entries[i].next = bucket - 1;
                    bucket = i + 1;
                }
            }
        }
        private int _count;
        private int _freeList;
        private int _freeCount;
        private int _version;
        private readonly IEqualityComparer<TKey> _comparer;
        private KeyCollection? _keys;
        private ValueCollection? _values;

        /// <summary>An empty dictionary, comparing keys by EqualityComparer&lt;TKey&gt;.Default.</summary>
        public Dictionary() : this(0, null) { }

        /// <summary>An empty dictionary with room for capacity keys.</summary>
        public Dictionary(int capacity) : this(capacity, null) { }

        /// <summary>An empty dictionary comparing keys by comparer.</summary>
        public Dictionary(IEqualityComparer<TKey>? comparer) : this(0, comparer) { }

        /// <summary>An empty dictionary with room for capacity keys, comparing them by comparer.</summary>
        public Dictionary(int capacity, IEqualityComparer<TKey>? comparer)
        {
            if (capacity < 0)
                throw new ArgumentOutOfRangeException("capacity");
            if (capacity > 0)
                Initialize(capacity);
            _comparer = comparer ?? EqualityComparer<TKey>.Default;
        }

        /// <summary>A dictionary of dictionary's keys and values.</summary>
        public Dictionary(IDictionary<TKey, TValue> dictionary) : this(dictionary, null) { }

        /// <summary>A dictionary of dictionary's keys and values, comparing keys by comparer.</summary>
        public Dictionary(IDictionary<TKey, TValue> dictionary, IEqualityComparer<TKey>? comparer)
            : this(dictionary == null ? 0 : dictionary.Count, comparer)
        {
            if (dictionary == null)
                throw new ArgumentNullException("dictionary");
            AddRange(dictionary);
        }

        /// <summary>A dictionary of collection's keys and values.</summary>
        public Dictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection) : this(collection, null) { }

        /// <summary>A dictionary of collection's keys and values, comparing keys by comparer.</summary>
        public Dictionary(IEnumerable<KeyValuePair<TKey, TValue>> collection, IEqualityComparer<TKey>? comparer)
            : this(collection is ICollection<KeyValuePair<TKey, TValue>> c ? c.Count : 0, comparer)
        {
            if (collection == null)
                throw new ArgumentNullException("collection");
            AddRange(collection);
        }

        private void AddRange(IEnumerable<KeyValuePair<TKey, TValue>> source)
        {
            unsafe
            {
                Exception? error = CollectionMemory.Fill(this, source, &Fill, _home);
                if (error == null) return;
                CollectionMemory.Free(_entries, _home);
                CollectionMemory.Free(_buckets, _home);
                throw error;
            }
        }

        private static void Fill(Dictionary<TKey, TValue> target, IEnumerable<KeyValuePair<TKey, TValue>> source) => target.Populate(source);

        private void Populate(IEnumerable<KeyValuePair<TKey, TValue>> source)
        {
            foreach (KeyValuePair<TKey, TValue> pair in source)
                Add(pair.Key, pair.Value);
        }

        /// <summary>How keys are compared.</summary>
        public IEqualityComparer<TKey> Comparer => _comparer;

        /// <summary>How many keys there are.</summary>
        public int Count => _count - _freeCount;

        /// <summary>How many keys fit before the dictionary must grow.</summary>
        public int Capacity => _entries == null ? 0 : _entries.Length;

        /// <summary>The keys, in enumeration order.</summary>
        public KeyCollection Keys
        {
            get
            {
                if (_keys == null)
                    using (_home.Enter()) // where the dictionary is (CollectionMemory.cs)
                        _keys = new KeyCollection(this);
                return _keys;
            }
        }

        /// <summary>The values, in enumeration order.</summary>
        public ValueCollection Values
        {
            get
            {
                if (_values == null)
                    using (_home.Enter())
                        _values = new ValueCollection(this);
                return _values;
            }
        }

        ICollection<TKey> IDictionary<TKey, TValue>.Keys => Keys;
        ICollection<TValue> IDictionary<TKey, TValue>.Values => Values;
        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;
        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;

        /// <summary>The value of key: KeyNotFoundException if there is none. Setting adds or replaces it.</summary>
        public TValue this[TKey key]
        {
            get
            {
                int i = FindEntry(key);
                if (i >= 0)
                    return Entries[i].value;
                throw new KeyNotFoundException("The given key '" + Show(key) + "' was not present in the dictionary.");
            }
            set => TryInsert(key, value, InsertionBehavior.OverwriteExisting);
        }

        private static string Show(TKey key)
        {
            object? k = key;
            return k == null ? "" : k.ToString();
        }

        /// <summary>Adds key with value: ArgumentException if key is already there.</summary>
        public void Add(TKey key, TValue value) => TryInsert(key, value, InsertionBehavior.ThrowOnExisting);

        /// <summary>Adds key with value unless key is already there: whether it was added.</summary>
        public bool TryAdd(TKey key, TValue value) => TryInsert(key, value, InsertionBehavior.None);

        /// <summary>Whether key is there.</summary>
        public bool ContainsKey(TKey key) => FindEntry(key) >= 0;

        /// <summary>Whether some key has value (EqualityComparer&lt;TValue&gt;.Default).</summary>
        public bool ContainsValue(TValue value)
        {
            Entry[] entries = _entries!;
            int[] buckets = _buckets!;
            Entry[]? outer = Hold(entries);
            EqualityComparer<TValue> comparer = EqualityComparer<TValue>.Default;
            bool found = false;
            for (int i = 0; i < _count; i++)
            {
                if (entries[i].next >= -1 && comparer.Equals(entries[i].value, value))
                {
                    found = true;
                    break;
                }
            }
            Release(entries, buckets, outer);
            return found;
        }

        /// <summary>The value of key, if it is there.</summary>
        public bool TryGetValue(TKey key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TValue value)
        {
            int i = FindEntry(key);
            if (i >= 0)
            {
                value = Entries[i].value;
                return true;
            }
            value = default;
            return false;
        }

        /// <summary>Removes key: whether it was there.</summary>
        public bool Remove(TKey key) => Remove(key, out _);

        /// <summary>Removes key, giving its value: whether it was there.</summary>
        public bool Remove(TKey key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TValue value)
        {
            if (key == null)
                throw new ArgumentNullException("key");
            if (_buckets != null)
            {
                uint hashCode = (uint)_comparer.GetHashCode(key);
                ref int bucket = ref Buckets[hashCode % (uint)Buckets.Length];
                Entry[] entries = _entries!;
                int[] buckets = _buckets!;
                Entry[]? outer = Hold(entries);
                int last = -1;
                int i = bucket - 1;
                while ((uint)i < (uint)entries.Length)
                {
                    ref Entry entry = ref entries[i];
                    if (entry.hashCode == hashCode && _comparer.Equals(entry.key, key))
                    {
                        value = entry.value;
                        Unlink(entries, i, last, ref bucket);
                        Release(entries, buckets, outer);
                        return true;
                    }
                    last = i;
                    i = entry.next;
                }
                Release(entries, buckets, outer);
            }
            value = default;
            return false;
        }

        /// <summary>Removes every key (the arrays stay).</summary>
        public void Clear()
        {
            int count = _count;
            if (count > 0)
            {
                new Span<int>(_buckets).Clear();
                _count = 0;
                _freeList = -1;
                _freeCount = 0;
                new Span<Entry>(_entries, 0, count).Clear();
            }
        }

        /// <summary>Makes room for at least capacity keys: the capacity.</summary>
        public int EnsureCapacity(int capacity)
        {
            if (capacity < 0)
                throw new ArgumentOutOfRangeException("capacity");
            int currentCapacity = Capacity;
            if (currentCapacity >= capacity)
                return currentCapacity;
            _version++;
            if (_buckets == null)
                return Initialize(capacity);
            int newSize = HashHelpers.GetPrime(capacity);
            Resize(newSize);
            return newSize;
        }

        /// <summary>Shrinks the arrays to the keys there are.</summary>
        public void TrimExcess() => TrimExcess(Count);

        /// <summary>Shrinks the arrays to room for capacity keys.</summary>
        public void TrimExcess(int capacity)
        {
            if (capacity < Count)
                throw new ArgumentOutOfRangeException("capacity");
            int newSize = HashHelpers.GetPrime(capacity);
            Entry[]? oldEntries = _entries;
            int[]? oldBuckets = _buckets;
            if (newSize >= (oldEntries == null ? 0 : oldEntries.Length))
                return;
            int oldCount = _count;
            _version++;
            Initialize(newSize);
            // The live entries, in order, packed at the start.
            int newCount = 0;
            for (int i = 0; i < oldCount; i++)
            {
                uint hashCode = oldEntries![i].hashCode;
                if (oldEntries![i].next >= -1)
                {
                    ref Entry entry = ref Entries[newCount];
                    entry = oldEntries![i];
                    ref int bucket = ref Buckets[hashCode % (uint)Buckets.Length];
                    entry.next = bucket - 1;
                    bucket = newCount + 1;
                    newCount++;
                }
            }
            _count = newCount;
            _freeCount = 0;
            Retire(oldEntries, oldBuckets);
        }

        private int Initialize(int capacity)
        {
            int size = HashHelpers.GetPrime(capacity);
            // Both made before either is kept: running out of memory on the
            // second (caught by a Catch.Run) leaves the dictionary as it was.
            int[] buckets = CollectionMemory.NewArray<int>(size, _home);
            Entry[] entries = CollectionMemory.NewArray<Entry>(size, _home);
            _buckets = buckets;
            _entries = entries;
            _freeList = -1;
            return size;
        }

        internal int FindEntry(TKey key)
        {
            if (key == null)
                throw new ArgumentNullException("key");
            if (_buckets == null)
                return -1;
            uint hashCode = (uint)_comparer.GetHashCode(key);
            int i = Buckets[hashCode % (uint)Buckets.Length] - 1;
            Entry[] entries = _entries!;
            int[] buckets = _buckets!;
            Entry[]? outer = Hold(entries);
            uint collisions = 0;
            int found = -1;
            while ((uint)i < (uint)entries.Length)
            {
                if (entries[i].hashCode == hashCode && _comparer.Equals(entries[i].key, key))
                {
                    found = i;
                    break;
                }
                i = entries[i].next;
                if (++collisions > (uint)entries.Length)
                    throw new InvalidOperationException("Operations that change non-concurrent collections must have exclusive access. A concurrent update was performed on this collection and corrupted its state. The collection's state is no longer correct.");
            }
            Release(entries, buckets, outer);
            return found;
        }

        // Arrays the dictionary has moved out of while a method still reads
        // them: as HashSet's _held (HashSet.cs), which says why.
        private Entry[]? _held;

        private Entry[]? Hold(Entry[]? entries)
        {
            Entry[]? outer = _held;
            _held = entries;
            return outer;
        }

        private void Release(Entry[]? entries, int[]? buckets, Entry[]? outer)
        {
            _held = outer;
            if (entries != _entries)
                Retire(entries, buckets);
        }

        // Gives back arrays the dictionary has moved out of, unless a method
        // still reads them: its Release does.
        private void Retire(Entry[]? entries, int[]? buckets)
        {
            if (entries != _held)
            {
                CollectionMemory.Free(entries, _home);
                CollectionMemory.Free(buckets, _home);
            }
        }

        internal enum InsertionBehavior : byte
        {
            None,
            OverwriteExisting,
            ThrowOnExisting,
        }

        private bool TryInsert(TKey key, TValue value, InsertionBehavior behavior) => TryInsert(key, value, behavior, out _);

        // at: the entry key is in, found or added (for CollectionsMarshal).
        internal bool TryInsert(TKey key, TValue value, InsertionBehavior behavior, out int at)
        {
            if (key == null)
                throw new ArgumentNullException("key");
            if (_buckets == null)
                Initialize(0);

            // The order of the reads is .NET's: entries before the hash code,
            // the bucket before the comparer runs (HashSet.FindItemIndex).
            Entry[] entries = _entries!;
            Entry[]? held = entries;
            int[]? heldBuckets = _buckets;
            Entry[]? outer = Hold(held);
            uint hashCode = (uint)_comparer.GetHashCode(key);
            ref int bucket = ref Buckets[hashCode % (uint)Buckets.Length];
            int i = bucket - 1;
            while ((uint)i < (uint)entries.Length)
            {
                if (entries[i].hashCode == hashCode && _comparer.Equals(entries[i].key, key))
                {
                    if (behavior == InsertionBehavior.OverwriteExisting)
                        entries[i].value = value; // in held, as in .NET
                    Release(held, heldBuckets, outer);
                    at = i;
                    if (behavior == InsertionBehavior.ThrowOnExisting)
                        throw new ArgumentException("An item with the same key has already been added. Key: " + Show(key));
                    return behavior == InsertionBehavior.OverwriteExisting;
                }
                i = entries[i].next;
            }

            at = InsertNew(key, value, hashCode, ref bucket, entries, heldBuckets, outer);
            return true;
        }

        private int InsertNew(TKey key, TValue value, uint hashCode, ref int bucket,
            Entry[] entries, int[]? heldBuckets, Entry[]? outer)
        {
            Entry[] held = entries;
            bool holding = true;
            int index;
            if (_freeCount > 0)
            {
                index = _freeList;
                _freeList = StartOfFreeList - entries[_freeList].next;
                _freeCount--;
            }
            else
            {
                int count = _count;
                if (count == entries.Length)
                {
                    // Nothing reads the held arrays from here on: given back
                    // before Resize, so running out of memory there (caught
                    // by a Catch.Run) doesn't leave them held for good.
                    Release(held, heldBuckets, outer);
                    holding = false;
                    Resize(HashHelpers.ExpandPrime(count));
                    bucket = ref Buckets[hashCode % (uint)Buckets.Length];
                }
                index = count;
                _count = count + 1;
                entries = _entries!;
            }

            ref Entry entry = ref entries[index];
            entry.hashCode = hashCode;
            entry.next = bucket - 1;
            entry.key = key;
            entry.value = value;
            bucket = index + 1;
            if (holding)
                Release(held, heldBuckets, outer); // the bucket may be in held's
            _version++;
            return index;
        }

        private void Unlink(Entry[] entries, int i, int last, ref int bucket)
        {
            ref Entry entry = ref entries[i];
            if (last < 0)
                bucket = entry.next + 1;
            else
                entries[last].next = entry.next;
            entry.next = StartOfFreeList - _freeList;
            entry.key = default!;
            entry.value = default!;
            _freeList = i;
            _freeCount++;
        }

        public AlternateLookup<TAlternateKey> GetAlternateLookup<TAlternateKey>()
            where TAlternateKey : allows ref struct =>
            TryGetAlternateLookup<TAlternateKey>(out var lookup) ? lookup :
                throw new InvalidOperationException("The collection's comparer does not support the requested operation.");

        public bool TryGetAlternateLookup<TAlternateKey>(out AlternateLookup<TAlternateKey> lookup)
            where TAlternateKey : allows ref struct
        {
            var comparer = System.Runtime.TypeCast.AsInterface<IAlternateEqualityComparer<TAlternateKey, TKey>>(_comparer);
            if (comparer != null)
            {
                lookup = new(this, comparer);
                return true;
            }
            lookup = default;
            return false;
        }

        public readonly struct AlternateLookup<TAlternateKey> where TAlternateKey : allows ref struct
        {
            public Dictionary<TKey, TValue> Dictionary { get; }
            private readonly IAlternateEqualityComparer<TAlternateKey, TKey> _comparer;

            internal AlternateLookup(Dictionary<TKey, TValue> owner, IAlternateEqualityComparer<TAlternateKey, TKey> comparer)
            {
                Dictionary = owner;
                _comparer = comparer;
            }

            // Keep only the owner and comparer between calls. A resize may
            // have replaced both arrays since this lookup was obtained.
            internal int Find(TAlternateKey key, out uint hash, out int previous)
            {
                var owner = Dictionary;
                previous = -1;
                hash = 0;
                if (owner._buckets == null) return -1;
                hash = (uint)_comparer.GetHashCode(key);
                int[] buckets = owner.Buckets;
                Entry[] entries = owner.Entries;
                int version = owner._version, count = owner.Count;
                int i = buckets[hash % (uint)buckets.Length] - 1;
                uint collisions = 0;
                while ((uint)i < (uint)entries.Length)
                {
                    if (entries[i].hashCode == hash)
                    {
                        bool equal = _comparer.Equals(key, entries[i].key);
                        // The callback received a copy. Check for reentrancy
                        // before touching storage it could have replaced.
                        if (entries != owner._entries || version != owner._version || count != owner.Count)
                            throw new InvalidOperationException();
                        if (equal) return i;
                    }
                    previous = i;
                    i = entries[i].next;
                    if (++collisions > (uint)entries.Length) throw new InvalidOperationException();
                }
                return -1;
            }

            public TValue this[TAlternateKey key]
            {
                get
                {
                    if (TryGetValue(key, out var value)) return value;
                    throw new KeyNotFoundException("The given key '" + Show(_comparer.Create(key)) +
                        "' was not present in the dictionary.");
                }
                set => Insert(key, value, true, out _);
            }

            public bool ContainsKey(TAlternateKey key) => Find(key, out _, out _) >= 0;
            public bool TryGetValue(TAlternateKey key, [MaybeNullWhen(false)] out TValue value) =>
                TryGetValue(key, out _, out value);

            public bool TryGetValue(TAlternateKey key, [MaybeNullWhen(false)] out TKey actualKey,
                [MaybeNullWhen(false)] out TValue value)
            {
                int i = Find(key, out _, out _);
                if (i < 0) { actualKey = default; value = default; return false; }
                ref Entry entry = ref Dictionary.Entries[i];
                actualKey = entry.key;
                value = entry.value;
                return true;
            }

            public bool Remove(TAlternateKey key) => Remove(key, out _, out _);
            public bool Remove(TAlternateKey key, [MaybeNullWhen(false)] out TKey actualKey,
                [MaybeNullWhen(false)] out TValue value)
            {
                int i = Find(key, out uint hash, out int previous);
                if (i < 0) { actualKey = default; value = default; return false; }
                var owner = Dictionary;
                actualKey = owner.Entries[i].key;
                value = owner.Entries[i].value;
                owner.Unlink(owner.Entries, i, previous, ref owner.Buckets[hash % (uint)owner.Buckets.Length]);
                return true;
            }

            public bool TryAdd(TAlternateKey key, TValue value) => Insert(key, value, false, out _);

            // Return the slot too so CollectionsMarshal never has to hash or
            // compare the alternate key a second time.
            internal bool Insert(TAlternateKey key, TValue value, bool overwrite, out int at)
            {
                var owner = Dictionary;
                if (owner._buckets == null) owner.Initialize(0);
                at = Find(key, out uint hash, out _);
                if (at >= 0)
                {
                    if (overwrite) owner.Entries[at].value = value;
                    return false;
                }
                // Only a new key needs storage. It must live as long as
                // the collection even if the caller is in a shorter scope.
                int version = owner._version;
                TKey created;
                using (owner._home.Enter()) created = _comparer.Create(key);
                if (created == null) throw new ArgumentNullException(nameof(key));
                if (version != owner._version) throw new InvalidOperationException();
                Entry[] entries = owner.Entries;
                int[] buckets = owner.Buckets;
                at = owner.InsertNew(created, value, hash, ref buckets[hash % (uint)buckets.Length],
                    entries, buckets, owner.Hold(entries));
                return true;
            }
        }

        private void Resize(int newSize)
        {
            Entry[] entries = CollectionMemory.NewArray<Entry>(newSize, _home);
            int count = _count;
            new ReadOnlySpan<Entry>(_entries, 0, count).CopyTo(entries);
            int[] buckets = CollectionMemory.NewArray<int>(newSize, _home);
            for (int i = 0; i < count; i++)
            {
                if (entries[i].next >= -1)
                {
                    ref int bucket = ref buckets[entries[i].hashCode % (uint)newSize];
                    entries[i].next = bucket - 1;
                    bucket = i + 1;
                }
            }
            Retire(_entries, _buckets);
            _entries = entries;
            _buckets = buckets;
        }

        void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> keyValuePair) => Add(keyValuePair.Key, keyValuePair.Value);

        bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> keyValuePair)
        {
            int i = FindEntry(keyValuePair.Key);
            return i >= 0 && EqualityComparer<TValue>.Default.Equals(Entries[i].value, keyValuePair.Value);
        }

        bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> keyValuePair)
        {
            int i = FindEntry(keyValuePair.Key);
            if (i >= 0 && EqualityComparer<TValue>.Default.Equals(Entries[i].value, keyValuePair.Value))
            {
                Remove(keyValuePair.Key);
                return true;
            }
            return false;
        }

        void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int index)
        {
            CheckCopyTo(array?.Length ?? -1, index, Count);
            for (int i = 0; i < _count; i++)
                if (Entries[i].next >= -1)
                    array![index++] = new KeyValuePair<TKey, TValue>(Entries[i].key, Entries[i].value);
        }

        private static void CheckCopyTo(int arrayLength, int index, int count)
        {
            if (arrayLength < 0)
                throw new ArgumentNullException("array");
            if ((uint)index > (uint)arrayLength)
                throw new ArgumentOutOfRangeException("index", "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            if (arrayLength - index < count)
                throw new ArgumentException("Destination array is not long enough to copy all the items in the collection. Check array index and length.");
        }

        /// <summary>For foreach: the keys and values in order. Adding keys during the loop throws.</summary>
        public Enumerator GetEnumerator() => new Enumerator(this);

        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() =>
            Count == 0 ? NeverStartedEnumerator<KeyValuePair<TKey, TValue>>.Instance : new Enumerator(this);

        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<KeyValuePair<TKey, TValue>>)this).GetEnumerator();

        /// <summary>The keys and values of a Dictionary, in order; a struct, so foreach allocates nothing.</summary>
        public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
        {
            private readonly Dictionary<TKey, TValue> _dictionary;
            private readonly int _version;
            private int _index;
            private KeyValuePair<TKey, TValue> _current;

            internal Enumerator(Dictionary<TKey, TValue> dictionary)
            {
                _dictionary = dictionary;
                _version = dictionary._version;
                _index = 0;
                _current = default!;
            }

            public bool MoveNext()
            {
                if (_version != _dictionary._version)
                    throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                while ((uint)_index < (uint)_dictionary._count)
                {
                    ref Entry entry = ref _dictionary.Entries[_index++];
                    if (entry.next >= -1)
                    {
                        _current = new KeyValuePair<TKey, TValue>(entry.key, entry.value);
                        return true;
                    }
                }
                _index = _dictionary._count + 1;
                _current = default!;
                return false;
            }

            public KeyValuePair<TKey, TValue> Current => _current;

            object? IEnumerator.Current
            {
                get
                {
                    CheckOnItem();
                    return _current;
                }
            }

            // For IEnumerator.Current, here and in the keys' and values'
            // enumerators: throws unless MoveNext has put it on an item.
            internal void CheckOnItem()
            {
                if (_index == 0 || _index == _dictionary._count + 1)
                    throw new InvalidOperationException("Enumeration has either not started or has already finished.");
            }

            void IEnumerator.Reset() => Reset();

            // IEnumerator.Reset, callable on a field without boxing a copy.
            internal void Reset()
            {
                if (_version != _dictionary._version)
                    throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                _index = 0;
                _current = default!;
            }

            public void Dispose() { }
        }

        /// <summary>A dictionary's keys, in its order; reading them allocates nothing.</summary>
        public sealed class KeyCollection : ICollection<TKey>, IReadOnlyCollection<TKey>
        {
            private readonly Dictionary<TKey, TValue> _dictionary;

            public KeyCollection(Dictionary<TKey, TValue> dictionary)
            {
                _dictionary = dictionary ?? throw new ArgumentNullException("dictionary");
            }

            public int Count => _dictionary.Count;
            bool ICollection<TKey>.IsReadOnly => true;
            public bool Contains(TKey item) => _dictionary.ContainsKey(item);

            public void CopyTo(TKey[] array, int index)
            {
                CheckCopyTo(array?.Length ?? -1, index, _dictionary.Count);
                Entry[] entries = _dictionary._entries!;
                for (int i = 0; i < _dictionary._count; i++)
                    if (entries[i].next >= -1)
                        array![index++] = entries[i].key;
            }

            void ICollection<TKey>.Add(TKey item) => throw new NotSupportedException("Mutating a key collection derived from a dictionary is not allowed.");
            void ICollection<TKey>.Clear() => throw new NotSupportedException("Mutating a key collection derived from a dictionary is not allowed.");
            bool ICollection<TKey>.Remove(TKey item) => throw new NotSupportedException("Mutating a key collection derived from a dictionary is not allowed.");

            public Enumerator GetEnumerator() => new Enumerator(_dictionary);
            IEnumerator<TKey> IEnumerable<TKey>.GetEnumerator() => Count == 0 ? EmptyEnumerator<TKey>.Instance : new Enumerator(_dictionary);
            IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<TKey>)this).GetEnumerator();

            public struct Enumerator : IEnumerator<TKey>
            {
                private Dictionary<TKey, TValue>.Enumerator _inner;
                private TKey _current;

                internal Enumerator(Dictionary<TKey, TValue> dictionary)
                {
                    _inner = new Dictionary<TKey, TValue>.Enumerator(dictionary);
                    _current = default!;
                }

                public bool MoveNext()
                {
                    if (_inner.MoveNext())
                    {
                        _current = _inner.Current.Key;
                        return true;
                    }
                    _current = default!;
                    return false;
                }

                public TKey Current => _current;

                object? IEnumerator.Current
                {
                    get
                    {
                        _inner.CheckOnItem();
                        return _current;
                    }
                }

                void IEnumerator.Reset()
                {
                    _inner.Reset();
                    _current = default!;
                }
                public void Dispose() { }
            }
        }

        /// <summary>A dictionary's values, in its order; reading them allocates nothing.</summary>
        public sealed class ValueCollection : ICollection<TValue>, IReadOnlyCollection<TValue>
        {
            private readonly Dictionary<TKey, TValue> _dictionary;

            public ValueCollection(Dictionary<TKey, TValue> dictionary)
            {
                _dictionary = dictionary ?? throw new ArgumentNullException("dictionary");
            }

            public int Count => _dictionary.Count;
            bool ICollection<TValue>.IsReadOnly => true;
            bool ICollection<TValue>.Contains(TValue item) => _dictionary.ContainsValue(item);

            public void CopyTo(TValue[] array, int index)
            {
                CheckCopyTo(array?.Length ?? -1, index, _dictionary.Count);
                Entry[] entries = _dictionary._entries!;
                for (int i = 0; i < _dictionary._count; i++)
                    if (entries[i].next >= -1)
                        array![index++] = entries[i].value;
            }

            void ICollection<TValue>.Add(TValue item) => throw new NotSupportedException("Mutating a value collection derived from a dictionary is not allowed.");
            void ICollection<TValue>.Clear() => throw new NotSupportedException("Mutating a value collection derived from a dictionary is not allowed.");
            bool ICollection<TValue>.Remove(TValue item) => throw new NotSupportedException("Mutating a value collection derived from a dictionary is not allowed.");

            public Enumerator GetEnumerator() => new Enumerator(_dictionary);
            IEnumerator<TValue> IEnumerable<TValue>.GetEnumerator() => Count == 0 ? EmptyEnumerator<TValue>.Instance : new Enumerator(_dictionary);
            IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<TValue>)this).GetEnumerator();

            public struct Enumerator : IEnumerator<TValue>
            {
                private Dictionary<TKey, TValue>.Enumerator _inner;
                private TValue _current;

                internal Enumerator(Dictionary<TKey, TValue> dictionary)
                {
                    _inner = new Dictionary<TKey, TValue>.Enumerator(dictionary);
                    _current = default!;
                }

                public bool MoveNext()
                {
                    if (_inner.MoveNext())
                    {
                        _current = _inner.Current.Value;
                        return true;
                    }
                    _current = default!;
                    return false;
                }

                public TValue Current => _current;

                object? IEnumerator.Current
                {
                    get
                    {
                        _inner.CheckOnItem();
                        return _current;
                    }
                }

                void IEnumerator.Reset()
                {
                    _inner.Reset();
                    _current = default!;
                }
                public void Dispose() { }
            }
        }
    }
}
