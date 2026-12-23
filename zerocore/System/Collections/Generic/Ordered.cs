using System.Diagnostics.CodeAnalysis;

namespace System.Collections.Generic;

// Use compact ordered arrays. Lookup takes logarithmic time. Insertion
// and removal move the suffix and need no per-entry object allocation.
public class SortedSet<T> : ISet<T>, IReadOnlySet<T>
{
    private readonly List<T> _items = new();
    public IComparer<T> Comparer { get; }
    public SortedSet() : this((IComparer<T>?)null) { }
    public SortedSet(IComparer<T>? comparer) => Comparer = comparer ?? Comparer<T>.Default;
    public SortedSet(IEnumerable<T> collection, IComparer<T>? comparer = null) : this(comparer)
    {
        ArgumentNullException.ThrowIfNull(collection);
        unsafe
        {
            Exception? error = CollectionMemory.Fill(this, collection, &Fill, _items.Home);
            if (error == null) return;
            _items.Abandon();
            throw error;
        }
    }

    private static void Fill(SortedSet<T> target, IEnumerable<T> source) => target.Populate(source);

    private void Populate(IEnumerable<T> collection)
    {
        _items.AddRange(collection);
        if (Count < 2 || (collection is SortedSet<T> set && SameOrder(set))) return;
        // As in .NET, the sort decides which of several equal items stays: the
        // first of each run.
        _items.Sort(Comparer);
        int kept = 1;
        for (int i = 1; i < Count; i++)
            if (Comparer.Compare(_items[i], _items[i - 1]) != 0) _items[kept++] = _items[i];
        _items.RemoveRange(kept, Count - kept);
    }
    private bool SameOrder(SortedSet<T> other) => Comparer == other.Comparer || Comparer.Equals(other.Comparer);
    public int Count => _items.Count;
    public T? Min => Count == 0 ? default : _items[0];
    public T? Max => Count == 0 ? default : _items[Count - 1];
    bool ICollection<T>.IsReadOnly => false;
    void ICollection<T>.Add(T item) => Add(item);
    public bool Add(T item)
    {
        int i = _items.BinarySearch(item, Comparer);
        // It ends a loop over the set even if it changes nothing, as in .NET.
        _items._version++;
        if (i >= 0) return false;
        _items.Insert(~i, item);
        return true;
    }
    public bool Contains(T item) => _items.BinarySearch(item, Comparer) >= 0;
    public bool TryGetValue(T equalValue, [MaybeNullWhen(false)] out T actualValue)
    {
        int i = _items.BinarySearch(equalValue, Comparer);
        actualValue = i < 0 ? default : _items[i];
        return i >= 0;
    }
    public bool Remove(T item)
    {
        if (Count == 0) return false;
        int i = _items.BinarySearch(item, Comparer);
        _items._version++;
        if (i < 0) return false;
        _items.RemoveAt(i);
        return true;
    }
    public void Clear() => _items.Clear();
    public void UnionWith(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Count == 0 && other is SortedSet<T> || ReferenceEquals(this, other)) _items._version++;
        if (ReferenceEquals(this, other)) return;
        if (Count == 0 && other is SortedSet<T> source)
        {
            if (SameOrder(source)) { _items.AddRange(source._items); return; }
            // Sorted first, which decides which of several equal items stays.
            var items = Distinct(other);
            _items.AddRange(items.Used);
            items.Free();
            return;
        }
        // .NET merges a large enough sorted set, whose items then take the
        // place of equal ones.
        bool merge = other is SortedSet<T> set && set.Count > Count / 2 && SameOrder(set);
        foreach (var item in other)
        {
            int i = _items.BinarySearch(item, Comparer);
            if (i < 0) _items.Insert(~i, item);
            else if (merge) _items[i] = item;
        }
    }
    public void ExceptWith(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Count == 0) return;
        if (ReferenceEquals(this, other)) { Clear(); return; }
        foreach (var item in other) if (Contains(item)) Remove(item);
    }
    public void IntersectWith(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Count == 0 || ReferenceEquals(this, other)) return;
        // The other's items stay, not the equal ones of this set.
        var keep = new HeldBuffer<T>(0, CollectionHome.Here());
        foreach (var item in other) if (Contains(item)) keep.Add(item);
        Clear();
        for (int i = 0; i < keep.Count; i++) Add(keep.Items[i]);
        keep.Free();
    }
    public void SymmetricExceptWith(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Count == 0) { UnionWith(other); return; }
        if (ReferenceEquals(this, other)) { Clear(); return; }
        if (other is SortedSet<T> set && SameOrder(set))
        {
            foreach (var item in set) if (!Remove(item)) Add(item);
            return;
        }
        var items = Distinct(other);
        for (int i = 0; i < items.Count; i++)
            if (!Remove(items.Items[i])) Add(items.Items[i]);
        items.Free();
    }
    public bool Overlaps(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        foreach (var item in other) if (Contains(item)) return true;
        return false;
    }
    public bool IsSupersetOf(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        foreach (var item in other) if (!Contains(item)) return false;
        return true;
    }
    // The other's items in this set's order, without equal ones. (A set that
    // has this order already is read as it is, without a copy.)
    private HeldBuffer<T> Distinct(IEnumerable<T> other)
    {
        var items = HeldBuffer<T>.Read(other, CollectionHome.Here());
        if (items.Count < 2) return items;
        ArraySortHelper.Sort(new Span<T>(items.Items, 0, items.Count), Comparer);
        int kept = 1;
        for (int i = 1; i < items.Count; i++)
            if (Comparer.Compare(items.Items[i], items.Items[i - 1]) != 0) items.Items[kept++] = items.Items[i];
        items.Count = kept;
        return items;
    }
    // IsSupersetOf without an enumerator object.
    private bool HasAll(SortedSet<T> set)
    {
        foreach (var item in set) if (!Contains(item)) return false;
        return true;
    }
    // Whether the other has from least to most different items, and one of the
    // two sets is in the other: the one with fewer.
    private bool Nested(IEnumerable<T> other, int least, int most)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other is SortedSet<T> set && SameOrder(set))
            return set.Count >= least && set.Count <= most && (set.Count < Count
                ? HasAll(set) : set.HasAll(this));
        var items = Distinct(other);
        bool nested = items.Count >= least && items.Count <= most;
        int spare = Math.Max(0, items.Count - Count); // how many this set may lack
        for (int i = 0; nested && i < items.Count; i++)
            if (!Contains(items.Items[i]) && spare-- == 0) nested = false;
        items.Free();
        return nested;
    }
    public bool IsSubsetOf(IEnumerable<T> other) => Nested(other, Count, int.MaxValue);
    public bool IsProperSubsetOf(IEnumerable<T> other) => Nested(other, Count + 1, int.MaxValue);
    public bool IsProperSupersetOf(IEnumerable<T> other) => Nested(other, 0, Count - 1);
    public bool SetEquals(IEnumerable<T> other) => Nested(other, Count, Count);
    public void CopyTo(T[] array) => _items.CopyTo(array);
    public void CopyTo(T[] array, int index) => _items.CopyTo(array, index);
    public List<T>.Enumerator GetEnumerator() => _items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public class SortedDictionary<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue> where TKey : notnull
{
    private readonly List<KeyValuePair<TKey, TValue>> _items = new();
    public IComparer<TKey> Comparer { get; }
    public SortedDictionary() : this((IComparer<TKey>?)null) { }
    public SortedDictionary(IComparer<TKey>? comparer) => Comparer = comparer ?? Comparer<TKey>.Default;
    public SortedDictionary(IDictionary<TKey, TValue> dictionary, IComparer<TKey>? comparer = null) : this(comparer)
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        unsafe
        {
            Exception? error = CollectionMemory.Fill(this, dictionary, &Fill, _items.Home);
            if (error == null) return;
            _items.Abandon();
            throw error;
        }
    }

    private static void Fill(SortedDictionary<TKey, TValue> target, IDictionary<TKey, TValue> source) => target.Populate(source);

    private void Populate(IDictionary<TKey, TValue> dictionary)
    {
        foreach (var pair in dictionary) AddNew(pair);
    }
    public int Count => _items.Count;
    public ICollection<TKey> Keys => new KeyView(this);
    public ICollection<TValue> Values => new ValueView(this);
    IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
    IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;
    bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;
    // These three leave a null key to the comparer, as in .NET.
    void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => AddNew(item);
    private bool ContainsPair(KeyValuePair<TKey, TValue> item)
    {
        int i = Search(item.Key);
        return i >= 0 && EqualityComparer<TValue>.Default.Equals(_items[i].Value, item.Value);
    }
    bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) => ContainsPair(item);
    bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) =>
        ContainsPair(item) && RemoveAt(Search(item.Key));
    public void CopyTo(KeyValuePair<TKey, TValue>[] array, int index) => _items.CopyTo(array, index);
    public bool ContainsValue(TValue value)
    {
        foreach (var pair in _items) if (EqualityComparer<TValue>.Default.Equals(pair.Value, value)) return true;
        return false;
    }

    private abstract class View<T>(SortedDictionary<TKey, TValue> map) : ICollection<T>
    {
        protected readonly SortedDictionary<TKey, TValue> owner = map;
        public int Count => owner.Count;
        public bool IsReadOnly => true;
        public abstract bool Contains(T item);
        protected abstract T Part(KeyValuePair<TKey, TValue> pair);
        public IEnumerator<T> GetEnumerator() => Count == 0
            ? ((IEnumerable<T>)Array.Empty<T>()).GetEnumerator() : new Reader(this);
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public void CopyTo(T[] array, int arrayIndex)
        {
            ArgumentNullException.ThrowIfNull(array);
            if ((uint)arrayIndex > (uint)array.Length) throw new ArgumentOutOfRangeException(nameof(arrayIndex));
            if (array.Length - arrayIndex < Count) throw new ArgumentException();
            foreach (var item in this) array[arrayIndex++] = item;
        }
        public void Add(T item) => throw new NotSupportedException();
        public bool Remove(T item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();

        // Watches for a change from here on, not from the first MoveNext.
        private sealed class Reader(View<T> view) : IEnumerator<T>
        {
            private List<KeyValuePair<TKey, TValue>>.Enumerator _pairs = view.owner.GetEnumerator();
            public T Current => view.Part(_pairs.Current);
            object? IEnumerator.Current => view.Part((KeyValuePair<TKey, TValue>)((IEnumerator)_pairs).Current!);
            public bool MoveNext() => _pairs.MoveNext();
            public void Reset() => Restart(ref _pairs);
            private static void Restart<E>(ref E pairs) where E : IEnumerator => pairs.Reset();
            public void Dispose() { }
        }
    }
    private sealed class KeyView(SortedDictionary<TKey, TValue> map) : View<TKey>(map)
    {
        public override bool Contains(TKey item) => owner.ContainsKey(item);
        protected override TKey Part(KeyValuePair<TKey, TValue> pair) => pair.Key;
    }
    private sealed class ValueView(SortedDictionary<TKey, TValue> map) : View<TValue>(map)
    {
        public override bool Contains(TValue item) => owner.ContainsValue(item);
        protected override TValue Part(KeyValuePair<TKey, TValue> pair) => pair.Value;
    }

    private int Find(TKey key)
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
        return Search(key);
    }
    private int Search(TKey key)
    {
        int low = 0, high = Count - 1;
        while (low <= high)
        {
            int mid = low + ((high - low) >> 1);
            int order = Comparer.Compare(key, _items[mid].Key);
            if (order == 0) return mid;
            if (order < 0) high = mid - 1;
            else low = mid + 1;
        }
        return ~low;
    }
    public TValue this[TKey key]
    {
        get => TryGetValue(key, out var value) ? value :
            throw new KeyNotFoundException("The given key '" + key + "' was not present in the dictionary.");
        set
        {
            int i = Find(key);
            if (i < 0) _items.Insert(~i, new(key, value));
            else _items[i] = new(_items[i].Key, value);
        }
    }
    public void Add(TKey key, TValue value)
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
        AddNew(new(key, value));
    }
    private void AddNew(KeyValuePair<TKey, TValue> item)
    {
        int i = Search(item.Key);
        // It ends a loop even if it changes nothing, as in .NET.
        _items._version++;
        if (i >= 0)
            throw new ArgumentException("An item with the same key has already been added. Key: " + item);
        _items.Insert(~i, item);
    }
    public bool TryAdd(TKey key, TValue value)
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
        int i = Search(key);
        if (i < 0) _items.Insert(~i, new(key, value));
        return i < 0;
    }
    public bool ContainsKey(TKey key) => Find(key) >= 0;
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        int i = Find(key);
        value = i < 0 ? default : _items[i].Value;
        return i >= 0;
    }
    public bool Remove(TKey key)
    {
        return RemoveAt(Find(key));
    }
    private bool RemoveAt(int i)
    {
        if (Count == 0) return false;
        _items._version++;
        if (i < 0) return false;
        _items.RemoveAt(i);
        return true;
    }
    public void Clear() => _items.Clear();
    public List<KeyValuePair<TKey, TValue>>.Enumerator GetEnumerator() => _items.GetEnumerator();
    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => Count == 0
        ? ((IEnumerable<KeyValuePair<TKey, TValue>>)Array.Empty<KeyValuePair<TKey, TValue>>()).GetEnumerator()
        : GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<KeyValuePair<TKey, TValue>>)this).GetEnumerator();
}
