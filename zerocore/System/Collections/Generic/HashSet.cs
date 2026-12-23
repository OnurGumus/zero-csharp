// HashSet<T>: .NET's hash set, for items of any type.
//
//   var seen = new HashSet<string>();
//   if (!seen.Add(word)) Console.WriteLine("again: " + word);
//
// The members, the order enumeration gives (as Dictionary's: the order items
// were added in, a removed item's place reused by the next one added), the
// table sizes, and the exceptions and their messages are .NET's;
// scripts/collections-check compares them with .NET's over random operations.
// Memory as Dictionary's (CollectionMemory.cs).

#nullable enable annotations
using System.Diagnostics.CodeAnalysis;
namespace System.Collections.Generic
{
    /// <summary>A set of distinct items, by hash.</summary>
    public class HashSet<T> : ISet<T>, IReadOnlySet<T>, IHasCollectionHome
    {
        private const int StartOfFreeList = -3;
        private const int ShrinkThreshold = 3;

        private struct Entry
        {
            public uint HashCode;
            public int Next; // as Dictionary's
            public T Value;
        }

        private CollectionHome _home = CollectionHome.Here(); // where its arrays come from

        void IHasCollectionHome.Copied(nint arena)
        {
            _home = _home.MovedFrom(arena);
            if (_buckets == null)
                return;
            // The same buckets, refilled from hashes taken again (as
            // Dictionary's).
            new Span<int>(_buckets).Clear();
            Entry[] entries = _entries!;
            for (int i = 0; i < _count; i++)
            {
                if (entries[i].Next >= -1)
                {
                    uint hashCode = entries[i].Value == null ? 0 : (uint)_comparer.GetHashCode(entries[i].Value);
                    entries[i].HashCode = hashCode;
                    ref int bucket = ref Buckets[hashCode % (uint)Buckets.Length];
                    entries[i].Next = bucket - 1;
                    bucket = i + 1;
                }
            }
        }
        private int[]? _buckets;
        private Entry[]? _entries;

        // Both arrays exist once capacity is positive. Use these only after
        // allocating storage or checking that an index is in range.
        private int[] Buckets => _buckets!;
        private Entry[] Entries => _entries!;
        private int _count;
        private int _freeList;
        private int _freeCount;
        private int _version;
        private readonly IEqualityComparer<T> _comparer;

        /// <summary>An empty set, comparing items by EqualityComparer&lt;T&gt;.Default.</summary>
        public HashSet() : this((IEqualityComparer<T>?)null) { }

        /// <summary>An empty set comparing items by comparer.</summary>
        public HashSet(IEqualityComparer<T>? comparer)
        {
            _comparer = comparer ?? EqualityComparer<T>.Default;
        }

        /// <summary>An empty set with room for capacity items.</summary>
        public HashSet(int capacity) : this(capacity, null) { }

        /// <summary>An empty set with room for capacity items, comparing them by comparer.</summary>
        public HashSet(int capacity, IEqualityComparer<T>? comparer) : this(comparer)
        {
            if (capacity < 0)
                throw new ArgumentOutOfRangeException("capacity");
            if (capacity > 0)
                Initialize(capacity);
        }

        /// <summary>A set of collection's distinct items.</summary>
        public HashSet(IEnumerable<T> collection) : this(collection, null) { }

        /// <summary>A set of collection's distinct items, compared by comparer.</summary>
        public HashSet(IEnumerable<T> collection, IEqualityComparer<T>? comparer) : this(comparer)
        {
            if (collection == null)
                throw new ArgumentNullException("collection");
            unsafe
            {
                Exception? error = CollectionMemory.Fill(this, collection, &Fill, _home);
                if (error == null) return;
                CollectionMemory.Free(_entries, _home);
                CollectionMemory.Free(_buckets, _home);
                throw error;
            }
        }

        private static void Fill(HashSet<T> target, IEnumerable<T> source) => target.Populate(source);

        private void Populate(IEnumerable<T> collection)
        {
            if (collection is HashSet<T> other && EqualityComparersAreEqual(this, other))
            {
                ConstructFrom(other);
            }
            else
            {
                if (collection is ICollection<T> c)
                {
                    int count = c.Count;
                    if (count > 0)
                        Initialize(count);
                }
                UnionWith(collection);
                if (_count > 0 && _entries!.Length / _count > ShrinkThreshold)
                    TrimExcess();
            }
        }

        // A copy of source: its arrays as they are (gaps and all) when they
        // aren't much too big, else its items packed.
        private void ConstructFrom(HashSet<T> source)
        {
            if (source.Count == 0)
                return;
            int capacity = source._buckets!.Length;
            int threshold = HashHelpers.ExpandPrime(source.Count + 1);
            CollectionMemory.Free(_buckets, _home);
            CollectionMemory.Free(_entries, _home);
            _buckets = null;
            _entries = null;
            if (threshold >= capacity)
            {
                _buckets = CollectionMemory.NewArray<int>(capacity, _home);
                new ReadOnlySpan<int>(source._buckets).CopyTo(_buckets);
                _entries = CollectionMemory.NewArray<Entry>(source._entries!.Length, _home);
                new ReadOnlySpan<Entry>(source._entries).CopyTo(_entries);
                _freeList = source._freeList;
                _freeCount = source._freeCount;
                _count = source._count;
            }
            else
            {
                Initialize(source.Count);
                // The comparer, source's too, may move source (as Hold).
                Entry[] entries = source._entries!;
                int[] buckets = source._buckets!;
                Entry[]? outer = source.Hold(entries);
                for (int i = 0; i < source._count; i++)
                    if (entries[i].Next >= -1)
                        AddIfNotPresent(entries[i].Value, out _);
                source.Release(entries, buckets, outer);
            }
        }

        private static bool EqualityComparersAreEqual(HashSet<T> a, HashSet<T> b) => a._comparer.Equals(b._comparer);

        /// <summary>How items are compared.</summary>
        public IEqualityComparer<T> Comparer => _comparer;

        /// <summary>How many items there are.</summary>
        public int Count => _count - _freeCount;

        /// <summary>How many items fit before the set must grow.</summary>
        public int Capacity => _entries == null ? 0 : _entries!.Length;

        bool ICollection<T>.IsReadOnly => false;

        private int Initialize(int capacity)
        {
            int size = HashHelpers.GetPrime(capacity);
            // Both made before either is kept: running out of memory on the
            // second (caught by a Catch.Run) leaves the set as it was.
            int[] buckets = CollectionMemory.NewArray<int>(size, _home);
            Entry[] entries = CollectionMemory.NewArray<Entry>(size, _home);
            _buckets = buckets;
            _entries = entries;
            _freeList = -1;
            _freeCount = 0;
            return size;
        }

        // Arrays the set has moved out of while a method still reads them
        // (below): what .NET's garbage collector would keep for that method.
        //
        // A comparer or a predicate is code that isn't the set's, and it can
        // change the set: an Add that makes it grow, EnsureCapacity,
        // TrimExcess. The set then moves to new arrays. A method that called
        // it goes on reading the arrays it had, as .NET's does, so it gives
        // .NET's answer and throws only where .NET's throws. So those arrays
        // must not be freed yet: such a method holds them (Hold) until it
        // ends (Release), and Retire, which frees the arrays the set moves
        // out of, leaves the held ones to Release.
        //
        // _held is the entries array the innermost holding method reads (a
        // comparer can call another such method on the same set); each saves
        // the one before and puts it back. A throw out of a comparer skips
        // Release: the held arrays then stay allocated for good (a leak, never
        // memory used after it was freed). Running out of memory while growing
        // doesn't: an add gives them back before Resize.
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

        // Gives back arrays the set has moved out of, unless a method still
        // reads them: its Release does.
        private void Retire(Entry[]? entries, int[]? buckets)
        {
            if (entries != _held)
            {
                CollectionMemory.Free(entries, _home);
                CollectionMemory.Free(buckets, _home);
            }
        }

        // The order of the reads (entries before the hash code or after, the
        // bucket before the comparer runs or after) is .NET's, method by
        // method: a comparer that moves the set leaves each reading what
        // .NET's reads.
        private int FindItemIndex(T item)
        {
            if (_buckets == null)
                return -1;
            Entry[] entries = _entries!;
            int[] buckets = _buckets!;
            Entry[]? outer = Hold(entries);
            uint hashCode = item == null ? 0 : (uint)_comparer.GetHashCode(item);
            int i = Buckets[hashCode % (uint)Buckets.Length] - 1;
            uint collisions = 0;
            int found = -1;
            while ((uint)i < (uint)entries.Length)
            {
                if (entries[i].HashCode == hashCode && _comparer.Equals(entries[i].Value, item))
                {
                    found = i;
                    break;
                }
                i = entries[i].Next;
                if (++collisions > (uint)entries.Length)
                    throw new InvalidOperationException("Operations that change non-concurrent collections must have exclusive access. A concurrent update was performed on this collection and corrupted its state. The collection's state is no longer correct.");
            }
            Release(entries, buckets, outer);
            return found;
        }

        /// <summary>Whether item is there.</summary>
        public bool Contains(T item) => FindItemIndex(item) >= 0;

        /// <summary>The item there that equals equalValue, if any.</summary>
        public bool TryGetValue(T equalValue, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T actualValue)
        {
            int i = FindItemIndex(equalValue);
            if (i >= 0)
            {
                actualValue = Entries[i].Value;
                return true;
            }
            actualValue = default;
            return false;
        }

        /// <summary>Adds item: false if it was already there.</summary>
        public bool Add(T item) => AddIfNotPresent(item, out _);

        void ICollection<T>.Add(T item) => AddIfNotPresent(item, out _);

        // Adds value unless it is there: whether it was added, and where it is.
        private bool AddIfNotPresent(T value, out int location)
        {
            if (_buckets == null)
                Initialize(0);
            Entry[] entries = _entries!;
            Entry[]? held = entries;
            int[]? heldBuckets = _buckets;
            Entry[]? outer = Hold(held);
            uint hashCode = value == null ? 0 : (uint)_comparer.GetHashCode(value);
            ref int bucket = ref Buckets[hashCode % (uint)Buckets.Length];
            int i = bucket - 1;
            while ((uint)i < (uint)entries.Length)
            {
                if (entries[i].HashCode == hashCode && _comparer.Equals(entries[i].Value, value))
                {
                    location = i;
                    Release(held, heldBuckets, outer);
                    return false;
                }
                i = entries[i].Next;
            }

            location = InsertNew(value, hashCode, ref bucket, entries, heldBuckets, outer);
            return true;
        }

        private int InsertNew(T value, uint hashCode, ref int bucket,
            Entry[] entries, int[]? heldBuckets, Entry[]? outer)
        {
            Entry[] held = entries;
            bool holding = true;
            int index;
            if (_freeCount > 0)
            {
                index = _freeList;
                _freeCount--;
                _freeList = StartOfFreeList - entries[_freeList].Next;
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
            entry.HashCode = hashCode;
            entry.Next = bucket - 1;
            entry.Value = value;
            bucket = index + 1;
            _version++;
            if (holding)
                Release(held, heldBuckets, outer);
            return index;
        }

        private void Unlink(Entry[] entries, int i, int last, ref int bucket)
        {
            ref Entry entry = ref entries[i];
            if (last < 0)
                bucket = entry.Next + 1;
            else
                entries[last].Next = entry.Next;
            entry.Next = StartOfFreeList - _freeList;
            entry.Value = default!;
            _freeList = i;
            _freeCount++;
        }

        public AlternateLookup<TAlternate> GetAlternateLookup<TAlternate>()
            where TAlternate : allows ref struct =>
            TryGetAlternateLookup<TAlternate>(out var lookup) ? lookup :
                throw new InvalidOperationException("The collection's comparer does not support the requested operation.");

        public bool TryGetAlternateLookup<TAlternate>(out AlternateLookup<TAlternate> lookup)
            where TAlternate : allows ref struct
        {
            var comparer = System.Runtime.TypeCast.AsInterface<IAlternateEqualityComparer<TAlternate, T>>(_comparer);
            if (comparer != null)
            {
                lookup = new(this, comparer);
                return true;
            }
            lookup = default;
            return false;
        }

        public readonly struct AlternateLookup<TAlternate> where TAlternate : allows ref struct
        {
            public HashSet<T> Set { get; }
            private readonly IAlternateEqualityComparer<TAlternate, T> _comparer;

            internal AlternateLookup(HashSet<T> owner, IAlternateEqualityComparer<TAlternate, T> comparer)
            {
                Set = owner;
                _comparer = comparer;
            }

            // Keep only the owner and comparer between calls. A resize may
            // have replaced both arrays since this lookup was obtained.
            private int Find(TAlternate item, out uint hash, out int previous)
            {
                var owner = Set;
                previous = -1;
                hash = 0;
                if (owner._buckets == null) return -1;
                hash = (uint)_comparer.GetHashCode(item);
                int[] buckets = owner.Buckets;
                Entry[] entries = owner.Entries;
                int version = owner._version, count = owner.Count;
                int i = buckets[hash % (uint)buckets.Length] - 1;
                uint collisions = 0;
                while ((uint)i < (uint)entries.Length)
                {
                    if (entries[i].HashCode == hash)
                    {
                        bool equal = _comparer.Equals(item, entries[i].Value);
                        // The callback received a copy. Check for reentrancy
                        // before touching storage it could have replaced.
                        if (entries != owner._entries || version != owner._version || count != owner.Count)
                            throw new InvalidOperationException();
                        if (equal) return i;
                    }
                    previous = i;
                    i = entries[i].Next;
                    if (++collisions > (uint)entries.Length) throw new InvalidOperationException();
                }
                return -1;
            }

            public bool Contains(TAlternate item) => Find(item, out _, out _) >= 0;
            public bool TryGetValue(TAlternate equalValue, [MaybeNullWhen(false)] out T actualValue)
            {
                int i = Find(equalValue, out _, out _);
                if (i < 0) { actualValue = default; return false; }
                actualValue = Set.Entries[i].Value;
                return true;
            }

            public bool Remove(TAlternate item)
            {
                int i = Find(item, out uint hash, out int previous);
                if (i < 0) return false;
                var owner = Set;
                owner.Unlink(owner.Entries, i, previous, ref owner.Buckets[hash % (uint)owner.Buckets.Length]);
                return true;
            }

            public bool Add(TAlternate item)
            {
                var owner = Set;
                if (owner._buckets == null) owner.Initialize(0);
                if (Find(item, out uint hash, out _) >= 0) return false;
                // Only a new key needs storage. It must live as long as
                // the collection even if the caller is in a shorter scope.
                int version = owner._version;
                T created;
                using (owner._home.Enter()) created = _comparer.Create(item);
                if (version != owner._version) throw new InvalidOperationException();
                Entry[] entries = owner.Entries;
                int[] buckets = owner.Buckets;
                owner.InsertNew(created, hash, ref buckets[hash % (uint)buckets.Length],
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
                if (entries[i].Next >= -1)
                {
                    ref int bucket = ref buckets[entries[i].HashCode % (uint)newSize];
                    entries[i].Next = bucket - 1;
                    bucket = i + 1;
                }
            }
            Retire(_entries, _buckets);
            _entries = entries;
            _buckets = buckets;
        }

        /// <summary>Removes item: whether it was there.</summary>
        public bool Remove(T item)
        {
            bool removed = false;
            if (_buckets != null)
            {
                Entry[] entries = _entries!;
                int[] buckets = _buckets!;
                Entry[]? outer = Hold(entries);
                uint hashCode = item == null ? 0 : (uint)_comparer.GetHashCode(item);
                ref int bucket = ref Buckets[hashCode % (uint)Buckets.Length];
                int last = -1;
                int i = bucket - 1;
                while ((uint)i < (uint)entries.Length)
                {
                    ref Entry entry = ref entries[i];
                    if (entry.HashCode == hashCode && _comparer.Equals(entry.Value, item))
                    {
                        Unlink(entries, i, last, ref bucket);
                        removed = true;
                        break;
                    }
                    last = i;
                    i = entry.Next;
                }
                Release(entries, buckets, outer);
            }
            return removed;
        }

        /// <summary>Removes every item (the arrays stay).</summary>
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

        /// <summary>Removes every item match is true for: how many.</summary>
        public int RemoveWhere(Predicate<T> match)
        {
            if (match == null)
                throw new ArgumentNullException("match");
            // As .NET's: the entries it started with, to the end, though match
            // may move the set to new ones (when it grew, the index runs past
            // their end and throws, as in .NET).
            Entry[] entries = _entries!;
            int[] buckets = _buckets!;
            Entry[]? outer = Hold(entries);
            int removed = 0;
            for (int i = 0; i < _count; i++)
            {
                if (entries[i].Next >= -1)
                {
                    T value = entries[i].Value;
                    if (match(value) && Remove(value))
                        removed++;
                }
            }
            Release(entries, buckets, outer);
            return removed;
        }

        /// <summary>Makes room for at least capacity items: the capacity.</summary>
        public int EnsureCapacity(int capacity)
        {
            if (capacity < 0)
                throw new ArgumentOutOfRangeException("capacity");
            int currentCapacity = Capacity;
            if (currentCapacity >= capacity)
                return currentCapacity;
            if (_buckets == null)
                return Initialize(capacity);
            int newSize = HashHelpers.GetPrime(capacity);
            Resize(newSize);
            return newSize;
        }

        /// <summary>Shrinks the arrays to the items there are.</summary>
        public void TrimExcess() => TrimExcess(Count);

        /// <summary>Shrinks the arrays to room for capacity items.</summary>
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
            int newCount = 0;
            for (int i = 0; i < oldCount; i++)
            {
                if (oldEntries![i].Next >= -1)
                {
                    ref Entry entry = ref Entries[newCount];
                    entry = oldEntries![i];
                    ref int bucket = ref Buckets[entry.HashCode % (uint)Buckets.Length];
                    entry.Next = bucket - 1;
                    bucket = newCount + 1;
                    newCount++;
                }
            }
            _count = newCount;
            _freeCount = 0;
            Retire(oldEntries, oldBuckets);
        }

        // ---- set operations ----

        /// <summary>Adds other's items.</summary>
        public void UnionWith(IEnumerable<T> other)
        {
            if (other == null)
                throw new ArgumentNullException("other");
            // Into an empty set, another of the same kind is copied as it is, as in .NET.
            if (Count == 0 && other is HashSet<T> set && EqualityComparersAreEqual(this, set))
            {
                ConstructFrom(set);
                return;
            }
            foreach (T item in other)
                AddIfNotPresent(item, out _);
        }

        /// <summary>Keeps only the items other has too.</summary>
        public void IntersectWith(IEnumerable<T> other)
        {
            if (other == null)
                throw new ArgumentNullException("other");
            if (Count == 0 || ReferenceEquals(other, this))
                return;
            if (other is ICollection<T> c && c.Count == 0)
            {
                Clear();
                return;
            }
            // Mark the items other has, then remove the rest, in order.
            int originalCount = _count;
            var held = new HeldBuffer<bool>(MarkLength(originalCount), CollectionHome.Here());
            bool[] found = held.Items;
            foreach (T item in other)
            {
                int i = FindItemIndex(item);
                if ((uint)i < (uint)found.Length) // other may add to the set
                    found[i] = true;
            }
            for (int i = 0; i < originalCount; i++)
                if (Entries[i].Next >= -1 && !found[i])
                    Remove(Entries[i].Value);
            held.Free();
        }

        /// <summary>Removes other's items.</summary>
        public void ExceptWith(IEnumerable<T> other)
        {
            if (other == null)
                throw new ArgumentNullException("other");
            if (Count == 0)
                return;
            if (ReferenceEquals(other, this))
            {
                Clear();
                return;
            }
            foreach (T item in other)
                Remove(item);
        }

        /// <summary>Keeps the items in exactly one of the set and other.</summary>
        public void SymmetricExceptWith(IEnumerable<T> other)
        {
            if (other == null)
                throw new ArgumentNullException("other");
            if (Count == 0)
            {
                UnionWith(other);
                return;
            }
            if (ReferenceEquals(other, this))
            {
                Clear();
                return;
            }
            if (other is HashSet<T> set && EqualityComparersAreEqual(this, set))
            {
                foreach (T item in set)
                    if (!Remove(item))
                        AddIfNotPresent(item, out _);
                return;
            }
            // As .NET: mark what other adds and what it finds, then remove the
            // items found that were there before, in order.
            int originalCount = _count;
            CollectionHome here = CollectionHome.Here();
            var heldRemove = new HeldBuffer<bool>(originalCount, here);
            var heldAdded = new HeldBuffer<bool>(originalCount, here);
            bool[] toRemove = heldRemove.Items;
            bool[] added = heldAdded.Items;
            foreach (T item in other)
            {
                if (AddIfNotPresent(item, out int location))
                {
                    if (location < originalCount)
                        added[location] = true;
                }
                else if (location < originalCount && !added[location])
                {
                    toRemove[location] = true;
                }
            }
            for (int i = 0; i < originalCount; i++)
                if (toRemove[i])
                    Remove(Entries[i].Value);
            heldRemove.Free();
            heldAdded.Free();
        }

        // How many marks IntersectWith and CountFound keep for count items:
        // .NET's, which keeps them in whole ints of 32 bits. When other adds
        // to the set while they look items up, an index past them is ignored,
        // as .NET's are.
        private static int MarkLength(int count) => (count + 31) & ~31;

        // How many of the set's items other has, and whether other has items
        // the set hasn't.
        private void CountFound(IEnumerable<T> other, out int found, out bool unfound)
        {
            found = 0;
            unfound = false;
            if (_count == 0)
            {
                foreach (T item in other)
                {
                    unfound = true;
                    break;
                }
                return;
            }
            var held = new HeldBuffer<bool>(MarkLength(_count), CollectionHome.Here());
            bool[] seen = held.Items;
            foreach (T item in other)
            {
                int i = FindItemIndex(item);
                if (i < 0)
                {
                    unfound = true;
                }
                else if ((uint)i >= (uint)seen.Length) // other added it: counted each time, as in .NET
                {
                    found++;
                }
                else if (!seen[i])
                {
                    seen[i] = true;
                    found++;
                }
            }
            held.Free();
        }

        /// <summary>Whether other has every item of the set.</summary>
        public bool IsSubsetOf(IEnumerable<T> other)
        {
            if (other == null)
                throw new ArgumentNullException("other");
            if (Count == 0 || ReferenceEquals(other, this))
                return true;
            CountFound(other, out int found, out _);
            return found == Count;
        }

        /// <summary>Whether other has every item of the set, and more.</summary>
        public bool IsProperSubsetOf(IEnumerable<T> other)
        {
            if (other == null)
                throw new ArgumentNullException("other");
            if (ReferenceEquals(other, this))
                return false;
            CountFound(other, out int found, out bool unfound);
            return found == Count && unfound;
        }

        /// <summary>Whether the set has every item of other.</summary>
        public bool IsSupersetOf(IEnumerable<T> other)
        {
            if (other == null)
                throw new ArgumentNullException("other");
            if (ReferenceEquals(other, this))
                return true;
            foreach (T item in other)
                if (!Contains(item))
                    return false;
            return true;
        }

        /// <summary>Whether the set has every item of other, and more.</summary>
        public bool IsProperSupersetOf(IEnumerable<T> other)
        {
            if (other == null)
                throw new ArgumentNullException("other");
            if (Count == 0 || ReferenceEquals(other, this))
                return false;
            CountFound(other, out int found, out bool unfound);
            return !unfound && found < Count;
        }

        /// <summary>Whether the set and other have an item in common.</summary>
        public bool Overlaps(IEnumerable<T> other)
        {
            if (other == null)
                throw new ArgumentNullException("other");
            if (Count == 0)
                return false;
            if (ReferenceEquals(other, this))
                return true;
            foreach (T item in other)
                if (Contains(item))
                    return true;
            return false;
        }

        /// <summary>Whether the set and other have the same items.</summary>
        public bool SetEquals(IEnumerable<T> other)
        {
            if (other == null)
                throw new ArgumentNullException("other");
            if (ReferenceEquals(other, this))
                return true;
            CountFound(other, out int found, out bool unfound);
            return !unfound && found == Count;
        }

        // ---- copying ----

        /// <summary>Copies the items into array.</summary>
        public void CopyTo(T[] array) => CopyTo(array, 0, Count);

        /// <summary>Copies the items into array from arrayIndex.</summary>
        public void CopyTo(T[] array, int arrayIndex) => CopyTo(array, arrayIndex, Count);

        /// <summary>Copies up to count items into array from arrayIndex.</summary>
        public void CopyTo(T[] array, int arrayIndex, int count)
        {
            if (array == null)
                throw new ArgumentNullException("array");
            ArgumentOutOfRangeException.ThrowIfNegative(arrayIndex);
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            if (arrayIndex > array.Length || count > array.Length - arrayIndex)
                throw new ArgumentException("Destination array is not long enough to copy all the items in the collection. Check array index and length.");
            Entry[] entries = _entries!;
            for (int i = 0; i < _count && count != 0; i++)
            {
                if (entries[i].Next >= -1)
                {
                    array[arrayIndex++] = entries[i].Value;
                    count--;
                }
            }
        }

        /// <summary>For foreach: the items in order. Adding items during the loop throws.</summary>
        public Enumerator GetEnumerator() => new Enumerator(this);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => Count == 0 ? EmptyEnumerator<T>.Instance : new Enumerator(this);

        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)this).GetEnumerator();

        /// <summary>The items of a HashSet, in order; a struct, so foreach allocates nothing.</summary>
        public struct Enumerator : IEnumerator<T>
        {
            private readonly HashSet<T> _set;
            private readonly int _version;
            private int _index;
            private T _current;

            internal Enumerator(HashSet<T> set)
            {
                _set = set;
                _version = set._version;
                _index = 0;
                _current = default!;
            }

            public bool MoveNext()
            {
                if (_version != _set._version)
                    throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                while ((uint)_index < (uint)_set._count)
                {
                    ref Entry entry = ref _set.Entries[_index++];
                    if (entry.Next >= -1)
                    {
                        _current = entry.Value;
                        return true;
                    }
                }
                _index = _set._count + 1;
                _current = default!;
                return false;
            }

            public T Current => _current;

            object? IEnumerator.Current
            {
                get
                {
                    if (_index == 0 || _index == _set._count + 1)
                        throw new InvalidOperationException("Enumeration has either not started or has already finished.");
                    return _current;
                }
            }

            void IEnumerator.Reset()
            {
                if (_version != _set._version)
                    throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                _index = 0;
                _current = default!;
            }

            public void Dispose() { }
        }
    }
}
