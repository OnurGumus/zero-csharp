#nullable enable annotations
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System.Collections.Immutable;

public interface IImmutableDictionary<TKey, TValue> : IReadOnlyDictionary<TKey, TValue> where TKey : notnull
{
    IImmutableDictionary<TKey, TValue> Clear();
    IImmutableDictionary<TKey, TValue> Add(TKey key, TValue value);
    IImmutableDictionary<TKey, TValue> SetItem(TKey key, TValue value);
    IImmutableDictionary<TKey, TValue> Remove(TKey key);
    IImmutableDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys);
    IImmutableDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs);
    IImmutableDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items);
    bool Contains(KeyValuePair<TKey, TValue> pair);
    bool TryGetKey(TKey equalKey, out TKey actualKey);
}

public static class ImmutableDictionary
{
    public static ImmutableDictionary<TKey, TValue> Create<TKey, TValue>(
        IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null)
        where TKey : notnull => ImmutableDictionary<TKey, TValue>.Empty.WithComparers(keyComparer, valueComparer);

    public static ImmutableDictionary<TKey, TValue>.Builder CreateBuilder<TKey, TValue>(
        IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null)
        where TKey : notnull => Create<TKey, TValue>(keyComparer, valueComparer).ToBuilder();

    public static ImmutableDictionary<TKey, TValue> CreateRange<TKey, TValue>(
        IEnumerable<KeyValuePair<TKey, TValue>> items) where TKey : notnull =>
        items.ToImmutableDictionary();

    public static ImmutableDictionary<TKey, TValue> CreateRange<TKey, TValue>(
        IEqualityComparer<TKey>? keyComparer, IEnumerable<KeyValuePair<TKey, TValue>> items)
        where TKey : notnull => items.ToImmutableDictionary(keyComparer);

    public static ImmutableDictionary<TKey, TValue> CreateRange<TKey, TValue>(
        IEqualityComparer<TKey>? keyComparer, IEqualityComparer<TValue>? valueComparer,
        IEnumerable<KeyValuePair<TKey, TValue>> items) where TKey : notnull =>
        items.ToImmutableDictionary(keyComparer, valueComparer);

    public static ImmutableDictionary<TKey, TValue> CreateRangeWithOverwrite<TKey, TValue>(
        ReadOnlySpan<KeyValuePair<TKey, TValue>> items) where TKey : notnull =>
        CreateRangeWithOverwrite(null, items);

    public static ImmutableDictionary<TKey, TValue> CreateRangeWithOverwrite<TKey, TValue>(
        IEqualityComparer<TKey>? keyComparer, ReadOnlySpan<KeyValuePair<TKey, TValue>> items)
        where TKey : notnull
    {
        var result = Create<TKey, TValue>(keyComparer);
        foreach (var pair in items) result = result.Put(pair.Key, pair.Value, true, edit: true);
        return result.Freeze();
    }

    public static ImmutableDictionary<TKey, TValue> ToImmutableDictionary<TKey, TValue>(
        this IEnumerable<KeyValuePair<TKey, TValue>> source, IEqualityComparer<TKey>? keyComparer = null,
        IEqualityComparer<TValue>? valueComparer = null) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source is ImmutableDictionary<TKey, TValue> map) return map.WithComparers(keyComparer, valueComparer);
        return Create<TKey, TValue>(keyComparer, valueComparer).AddRange(source);
    }

    public static ImmutableDictionary<TKey, TSource> ToImmutableDictionary<TSource, TKey>(
        this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
        IEqualityComparer<TKey>? keyComparer = null) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(keySelector);
        var result = Create<TKey, TSource>(keyComparer);
        foreach (var item in source) result = result.Put(keySelector(item), item, false, edit: true);
        return result.Freeze();
    }

    public static ImmutableDictionary<TKey, TValue> ToImmutableDictionary<TSource, TKey, TValue>(
        this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, Func<TSource, TValue> elementSelector,
        IEqualityComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(elementSelector);
        var result = Create<TKey, TValue>(keyComparer, valueComparer);
        foreach (var item in source) result = result.Put(keySelector(item), elementSelector(item), false, edit: true);
        return result.Freeze();
    }

    public static ImmutableDictionary<TKey, TValue> ToImmutableDictionary<TKey, TValue>(
        this ImmutableDictionary<TKey, TValue>.Builder builder) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ToImmutable();
    }

    public static bool Contains<TKey, TValue>(this IImmutableDictionary<TKey, TValue> dictionary,
        TKey key, TValue value) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ArgumentNullException.ThrowIfNull(key);
        return dictionary.Contains(new(key, value));
    }
}

// The keys or values of an immutable dictionary, in its order. Contains asks
// the dictionary, whose comparers decide what is equal.
internal sealed class DictionaryItems<T>(T[] items, Func<T, bool> contains) : ICollection<T>, ICollection
{
    public int Count => items.Length;
    public bool IsReadOnly => true;
    public bool Contains(T item) => contains(item);
    public void CopyTo(T[] array, int arrayIndex)
    {
        ArgumentNullException.ThrowIfNull(array);
        if ((uint)arrayIndex > (uint)array.Length || Count > array.Length - arrayIndex)
            throw new ArgumentOutOfRangeException(nameof(arrayIndex));
        foreach (T item in items) array[arrayIndex++] = item;
    }
    void ICollection.CopyTo(Array array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        if ((uint)index > (uint)array.Length || Count > array.Length - index)
            throw new ArgumentOutOfRangeException(nameof(index));
        new ImmutableArray<T>(items).CopyItemsTo(array, index);
    }
    public void Add(T item) => throw new NotSupportedException();
    public bool Remove(T item) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    bool ICollection.IsSynchronized => true;
    object ICollection.SyncRoot => this;
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

[CollectionBuilder(typeof(ImmutableDictionary), nameof(ImmutableDictionary.CreateRangeWithOverwrite))]
public sealed class ImmutableDictionary<TKey, TValue> :
    IImmutableDictionary<TKey, TValue>, IDictionary<TKey, TValue>, IHasCollectionHome where TKey : notnull
{
    [ScopeSafe("CopyOut makes the tree under the copy's allocator, and that of an object it only mends in the same arena or on the heap.",
        "System.Collections.Generic.IHasCollectionHome.Copied")]
    private ImmutableTree<TKey, TValue>? _root;
    void IHasCollectionHome.Copied(nint arena) => _root = _root?.Rehash(KeyComparer);
    public IEqualityComparer<TKey> KeyComparer { get; }
    public IEqualityComparer<TValue> ValueComparer { get; }
    public static readonly ImmutableDictionary<TKey, TValue> Empty =
        new(null, EqualityComparer<TKey>.Default, EqualityComparer<TValue>.Default);

    private ImmutableDictionary(ImmutableTree<TKey, TValue>? root, IEqualityComparer<TKey> keys,
        IEqualityComparer<TValue> values)
    {
        _root = root;
        KeyComparer = keys;
        ValueComparer = values;
    }

    public int Count => _root?.Count ?? 0;
    public bool IsEmpty => _root == null;
    public TValue this[TKey key]
    {
        get
        {
            ArgumentNullException.ThrowIfNull(key);
            return ValueOf(key);
        }
    }
    internal TValue ValueOf(TKey key) => Read(key, out var value) ? value :
        throw new KeyNotFoundException("The given key '" + key + "' was not present in the dictionary.");

    // Only the dictionary's own members refuse a null key. Its builder, Contains
    // and RemoveRange ask the comparer about it, as in .NET.
    internal int Find(TKey key, out int hash)
    {
        hash = KeyComparer.GetHashCode(key);
        return ImmutableTree<TKey, TValue>.Find(_root, key, hash, KeyComparer);
    }

    public bool ContainsKey(TKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Find(key, out _) >= 0;
    }
    public bool ContainsValue(TValue value)
    {
        foreach (var pair in this) if (ValueComparer.Equals(pair.Value, value)) return true;
        return false;
    }
    public bool Contains(KeyValuePair<TKey, TValue> pair) =>
        Read(pair.Key, out var value) && ValueComparer.Equals(value, pair.Value);

    public bool TryGetKey(TKey equalKey, out TKey actualKey)
    {
        ArgumentNullException.ThrowIfNull(equalKey);
        return ReadKey(equalKey, out actualKey);
    }
    internal bool ReadKey(TKey equalKey, out TKey actualKey)
    {
        int rank = Find(equalKey, out _);
        actualKey = rank < 0 ? equalKey : _root!.At(rank).Key;
        return rank >= 0;
    }

    public bool TryGetValue(TKey key, out TValue value)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Read(key, out value);
    }
    internal bool Read(TKey key, out TValue value)
    {
        int rank = Find(key, out _);
        value = rank < 0 ? default! : _root!.At(rank).Value;
        return rank >= 0;
    }

    public ImmutableDictionary<TKey, TValue> Clear() =>
        IsEmpty ? this : Empty.WithComparers(KeyComparer, ValueComparer);

    public ImmutableDictionary<TKey, TValue> WithComparers(IEqualityComparer<TKey>? keyComparer) =>
        WithComparers(keyComparer, ValueComparer);

    public ImmutableDictionary<TKey, TValue> WithComparers(IEqualityComparer<TKey>? keyComparer,
        IEqualityComparer<TValue>? valueComparer)
    {
        keyComparer ??= EqualityComparer<TKey>.Default;
        valueComparer ??= EqualityComparer<TValue>.Default;
        if (keyComparer == KeyComparer)
            return valueComparer == ValueComparer ? this : new(_root, keyComparer, valueComparer);
        var result = new ImmutableDictionary<TKey, TValue>(null, keyComparer, valueComparer);
        return IsEmpty ? result : result.AddRange(this);
    }

    public ImmutableDictionary<TKey, TValue> Add(TKey key, TValue value) => Put(key, value, false);
    public ImmutableDictionary<TKey, TValue> SetItem(TKey key, TValue value) => Put(key, value, true);

    // An edit from a builder or a bulk operation can change this object,
    // until Freeze publishes it.
    private bool _edit;
    private ImmutableDictionary<TKey, TValue> With(ImmutableTree<TKey, TValue> root, bool edit)
    {
        if (!edit || !_edit) return new(root, KeyComparer, ValueComparer) { _edit = edit };
        _root = root;
        return this;
    }
    internal ImmutableDictionary<TKey, TValue> Freeze()
    {
        if (_edit) _edit = false;
        _root?.Freeze();
        return this;
    }

    internal ImmutableDictionary<TKey, TValue> Put(TKey key, TValue value, bool overwrite, bool edit = false)
    {
        ArgumentNullException.ThrowIfNull(key);
        int rank = Find(key, out int hash);
        if (rank >= 0)
        {
            if (ValueComparer.Equals(_root!.At(rank).Value, value)) return this;
            if (!overwrite) throw new ArgumentException(
                "An element with the same key but a different value already exists. Key: '" + key + "'");
        }
        return With(ImmutableTree<TKey, TValue>.Put(_root, rank, key, value, hash, edit), edit);
    }

    public ImmutableDictionary<TKey, TValue> Remove(TKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Without(key);
    }
    internal ImmutableDictionary<TKey, TValue> Without(TKey key)
    {
        int rank = Find(key, out _);
        return rank < 0 ? this : Count == 1 ? Clear() : new(_root!.Remove(rank), KeyComparer, ValueComparer);
    }

    public ImmutableDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var result = this;
        foreach (var key in keys) result = result.Without(key);
        return result;
    }

    public ImmutableDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) =>
        PutRange(pairs, false);
    public ImmutableDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items) =>
        PutRange(items, true);

    private ImmutableDictionary<TKey, TValue> PutRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        var result = this;
        foreach (var pair in pairs) result = result.Put(pair.Key, pair.Value, overwrite, edit: true);
        return result.Freeze();
    }

    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Clear() =>
        Clear();
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Add(TKey key, TValue value) =>
        Add(key, value);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItem(TKey key, TValue value) =>
        SetItem(key, value);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Remove(TKey key) =>
        Remove(key);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.RemoveRange(IEnumerable<TKey> keys) =>
        RemoveRange(keys);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) =>
        AddRange(pairs);
    IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items) =>
        SetItems(items);

    public IEnumerable<TKey> Keys => new ImmutableArray<TKey>(CopyKeys());
    public IEnumerable<TValue> Values => new ImmutableArray<TValue>(CopyValues());
    private TKey[] CopyKeys()
    {
        var keys = new TKey[Count];
        int i = 0;
        foreach (var pair in this) keys[i++] = pair.Key;
        return keys;
    }
    private TValue[] CopyValues()
    {
        var values = new TValue[Count];
        int i = 0;
        foreach (var pair in this) values[i++] = pair.Value;
        return values;
    }

    ICollection<TKey> IDictionary<TKey, TValue>.Keys => new DictionaryItems<TKey>(CopyKeys(), ContainsKey);
    ICollection<TValue> IDictionary<TKey, TValue>.Values =>
        new DictionaryItems<TValue>(CopyValues(), ContainsValue);
    TValue IDictionary<TKey, TValue>.this[TKey key]
    {
        get => this[key];
        set => throw new NotSupportedException();
    }
    bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => true;
    void IDictionary<TKey, TValue>.Add(TKey key, TValue value) => throw new NotSupportedException();
    bool IDictionary<TKey, TValue>.Remove(TKey key) => throw new NotSupportedException();
    void ICollection<KeyValuePair<TKey, TValue>>.Clear() => throw new NotSupportedException();
    void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) =>
        throw new NotSupportedException();
    bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) =>
        throw new NotSupportedException();

    void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex)
    {
        ArgumentNullException.ThrowIfNull(array);
        if ((uint)arrayIndex > (uint)array.Length || Count > array.Length - arrayIndex)
            throw new ArgumentOutOfRangeException(nameof(arrayIndex));
        foreach (var item in this) array[arrayIndex++] = item;
    }

    public Enumerator GetEnumerator() => new(_root);
    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private readonly ImmutableTree<TKey, TValue>? _root;
        private readonly Builder? _builder;
        private readonly int _version;
        private int _index;
        internal Enumerator(ImmutableTree<TKey, TValue>? root, Builder? builder = null)
        {
            _root = root;
            _builder = builder;
            _version = builder?._version ?? 0;
            _index = -1;
        }
        public KeyValuePair<TKey, TValue> Current
        {
            get
            {
                if (_root == null || (uint)_index >= (uint)_root.Count) throw new InvalidOperationException();
                var node = _root.At(_index);
                return new(node.Key, node.Value);
            }
        }
        object? IEnumerator.Current => Current;
        public bool MoveNext()
        {
            if (_builder != null && _builder._version != _version)
                throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
            if (_root == null) return false;
            if (_index < _root.Count) _index++;
            return _index < _root.Count;
        }
        // Back to the items the loop started with, as in .NET.
        public void Reset() => this = new(_root, _builder);
        public void Dispose() { }
    }

    public Builder ToBuilder() => new(this);

    public sealed class Builder : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>, IHasCollectionHome
    {
        private CollectionHome _home = CollectionHome.Here();
        void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
        private ImmutableDictionary<TKey, TValue> _value;
        internal Builder(ImmutableDictionary<TKey, TValue> value) => _value = value;
        public ImmutableDictionary<TKey, TValue> ToImmutable() => _value.Freeze();
        public int Count => _value.Count;
        internal int _version;
        private void Update(ImmutableDictionary<TKey, TValue> next)
        {
            _value = next;
            _version++;
        }
        public Enumerator GetEnumerator() => new(ToImmutable()._root, this);
        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;
        void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex) =>
            ((ICollection<KeyValuePair<TKey, TValue>>)ToImmutable()).CopyTo(array, arrayIndex);

        public void Clear() { using (_home.Enter()) Update(ToImmutable().Clear()); }

        public IEqualityComparer<TKey> KeyComparer
        {
            get => _value.KeyComparer;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (value == KeyComparer) return;
                using (_home.Enter()) Update(ToImmutable().WithComparers(value));
            }
        }
        public IEqualityComparer<TValue> ValueComparer
        {
            get => _value.ValueComparer;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (value == ValueComparer) return;
                // Not a change to a loop, as in .NET.
                using (_home.Enter()) _value = ToImmutable().WithComparers(KeyComparer, value);
            }
        }
        // Read as the loop goes on, as in .NET: an edit stops the loop.
        public IEnumerable<TKey> Keys { get { foreach (var pair in this) yield return pair.Key; } }
        public IEnumerable<TValue> Values { get { foreach (var pair in this) yield return pair.Value; } }
        ICollection<TKey> IDictionary<TKey, TValue>.Keys =>
            new ImmutableArray<TKey>(ToImmutable().CopyKeys());
        ICollection<TValue> IDictionary<TKey, TValue>.Values =>
            new ImmutableArray<TValue>(ToImmutable().CopyValues());
        public TValue this[TKey key]
        {
            get => _value.ValueOf(key);
            set { using (_home.Enter()) Update(_value.Put(key, value, true, edit: true)); }
        }
        public bool ContainsKey(TKey key) => _value.Find(key, out _) >= 0;
        public bool ContainsValue(TValue value) => ToImmutable().ContainsValue(value);
        public bool Contains(KeyValuePair<TKey, TValue> item) => _value.Contains(item);
        public bool TryGetValue(TKey key, out TValue value) => _value.Read(key, out value);
        public bool TryGetKey(TKey equalKey, out TKey actualKey) => _value.ReadKey(equalKey, out actualKey);
        public TValue GetValueOrDefault(TKey key, TValue defaultValue = default!)
        {
            ArgumentNullException.ThrowIfNull(key);
            return TryGetValue(key, out var value) ? value : defaultValue;
        }

        public void Add(TKey key, TValue value)
        {
            using (_home.Enter()) Update(_value.Put(key, value, false, edit: true));
        }
        public void Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);
        public bool Remove(TKey key)
        {
            int before = Count;
            using (_home.Enter()) Update(ToImmutable().Without(key));
            return Count != before;
        }
        public bool Remove(KeyValuePair<TKey, TValue> item) => Contains(item) && Remove(item.Key);
        public void AddRange(IEnumerable<KeyValuePair<TKey, TValue>> items)
        {
            ArgumentNullException.ThrowIfNull(items);
            // All or nothing. The items may come from this builder.
            var next = ToImmutable();
            foreach (var pair in items)
                using (_home.Enter()) next = next.Put(pair.Key, pair.Value, false, edit: true);
            Update(next);
        }
        public void RemoveRange(IEnumerable<TKey> keys)
        {
            ArgumentNullException.ThrowIfNull(keys);
            foreach (var key in keys) Remove(key);
        }
    }
}
