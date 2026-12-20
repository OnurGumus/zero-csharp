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
    public SortedSet(IEnumerable<T> collection, IComparer<T>? comparer = null) : this(comparer) => UnionWith(collection);
    public int Count => _items.Count;
    public T? Min => Count == 0 ? default : _items[0];
    public T? Max => Count == 0 ? default : _items[Count - 1];
    bool ICollection<T>.IsReadOnly => false;
    void ICollection<T>.Add(T item) => Add(item);
    public bool Add(T item)
    {
        int i = _items.BinarySearch(item, Comparer);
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
        int i = _items.BinarySearch(item, Comparer);
        if (i < 0) return false;
        _items.RemoveAt(i);
        return true;
    }
    public void Clear() => _items.Clear();
    public void UnionWith(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        foreach (var item in other) Add(item);
    }
    public void ExceptWith(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (ReferenceEquals(this, other)) { Clear(); return; }
        foreach (var item in other) Remove(item);
    }
    public void IntersectWith(IEnumerable<T> other)
    {
        var keep = new SortedSet<T>(other, Comparer);
        for (int i = Count - 1; i >= 0; i--) if (!keep.Contains(_items[i])) _items.RemoveAt(i);
    }
    public void SymmetricExceptWith(IEnumerable<T> other)
    {
        if (ReferenceEquals(this, other)) { Clear(); return; }
        foreach (var item in Distinct(other))
            if (!Remove(item)) Add(item);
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
    // A different comparer may consider two of the other's entries equal.
    private SortedSet<T> Distinct(IEnumerable<T> other) =>
        other is SortedSet<T> set && ReferenceEquals(set.Comparer, Comparer)
            ? set : new SortedSet<T>(other, Comparer);
    public bool IsSubsetOf(IEnumerable<T> other) => Distinct(other).IsSupersetOf(this);
    public bool IsProperSubsetOf(IEnumerable<T> other)
    {
        var set = Distinct(other);
        return Count < set.Count && set.IsSupersetOf(this);
    }
    public bool IsProperSupersetOf(IEnumerable<T> other)
    {
        var set = Distinct(other);
        return Count > set.Count && IsSupersetOf(set);
    }
    public bool SetEquals(IEnumerable<T> other)
    {
        var set = Distinct(other);
        return Count == set.Count && IsSupersetOf(set);
    }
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
        foreach (var pair in dictionary) Add(pair.Key, pair.Value);
    }
    public int Count => _items.Count;
    public ICollection<TKey> Keys => new KeyView(this);
    public ICollection<TValue> Values => new ValueView(this);
    IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
    IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;
    bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;
    void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);
    private bool ContainsPair(KeyValuePair<TKey, TValue> item) =>
        TryGetValue(item.Key, out var v) && EqualityComparer<TValue>.Default.Equals(v, item.Value);
    bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) => ContainsPair(item);
    bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) =>
        ContainsPair(item) && Remove(item.Key);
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
        public abstract IEnumerator<T> GetEnumerator();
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
    }
    private sealed class KeyView(SortedDictionary<TKey, TValue> map) : View<TKey>(map)
    {
        public override bool Contains(TKey item) => owner.ContainsKey(item);
        public override IEnumerator<TKey> GetEnumerator()
        {
            foreach (var pair in owner._items) yield return pair.Key;
        }
    }
    private sealed class ValueView(SortedDictionary<TKey, TValue> map) : View<TValue>(map)
    {
        public override bool Contains(TValue item) => owner.ContainsValue(item);
        public override IEnumerator<TValue> GetEnumerator()
        {
            foreach (var pair in owner._items) yield return pair.Value;
        }
    }

    private int Find(TKey key)
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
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
        get => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();
        set
        {
            int i = Find(key);
            if (i < 0) _items.Insert(~i, new(key, value));
            else _items[i] = new(_items[i].Key, value);
        }
    }
    public void Add(TKey key, TValue value)
    {
        if (!TryAdd(key, value)) throw new ArgumentException("An item with the same key has already been added.");
    }
    public bool TryAdd(TKey key, TValue value)
    {
        int i = Find(key);
        if (i >= 0) return false;
        _items.Insert(~i, new(key, value));
        return true;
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
        int i = Find(key);
        if (i < 0) return false;
        _items.RemoveAt(i);
        return true;
    }
    public void Clear() => _items.Clear();
    public List<KeyValuePair<TKey, TValue>>.Enumerator GetEnumerator() => _items.GetEnumerator();
    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
