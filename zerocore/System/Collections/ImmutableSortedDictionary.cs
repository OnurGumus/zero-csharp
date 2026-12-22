#nullable enable annotations
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System.Collections.Immutable;

public static class ImmutableSortedDictionary
{
    public static ImmutableSortedDictionary<TKey, TValue> Create<TKey, TValue>(
        IComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null)
        where TKey : notnull => ImmutableSortedDictionary<TKey, TValue>.Empty.WithComparers(keyComparer, valueComparer);

    public static ImmutableSortedDictionary<TKey, TValue>.Builder CreateBuilder<TKey, TValue>(
        IComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null)
        where TKey : notnull => Create<TKey, TValue>(keyComparer, valueComparer).ToBuilder();

    public static ImmutableSortedDictionary<TKey, TValue> CreateRange<TKey, TValue>(
        IEnumerable<KeyValuePair<TKey, TValue>> items) where TKey : notnull =>
        items.ToImmutableSortedDictionary();

    public static ImmutableSortedDictionary<TKey, TValue> CreateRange<TKey, TValue>(
        IComparer<TKey>? keyComparer, IEnumerable<KeyValuePair<TKey, TValue>> items)
        where TKey : notnull => items.ToImmutableSortedDictionary(keyComparer);

    public static ImmutableSortedDictionary<TKey, TValue> CreateRange<TKey, TValue>(
        IComparer<TKey>? keyComparer, IEqualityComparer<TValue>? valueComparer,
        IEnumerable<KeyValuePair<TKey, TValue>> items) where TKey : notnull =>
        items.ToImmutableSortedDictionary(keyComparer, valueComparer);

    public static ImmutableSortedDictionary<TKey, TValue> ToImmutableSortedDictionary<TKey, TValue>(
        this IEnumerable<KeyValuePair<TKey, TValue>> source, IComparer<TKey>? keyComparer = null,
        IEqualityComparer<TValue>? valueComparer = null) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source is ImmutableSortedDictionary<TKey, TValue> map) return map.WithComparers(keyComparer, valueComparer);
        return Create<TKey, TValue>(keyComparer, valueComparer).AddRange(source);
    }

    public static ImmutableSortedDictionary<TKey, TValue> ToImmutableSortedDictionary<TSource, TKey, TValue>(
        this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, Func<TSource, TValue> elementSelector,
        IComparer<TKey>? keyComparer = null, IEqualityComparer<TValue>? valueComparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(elementSelector);
        var result = Create<TKey, TValue>(keyComparer, valueComparer);
        foreach (var item in source) result = result.Put(keySelector(item), elementSelector(item), false, edit: true);
        return result.Freeze();
    }

    public static ImmutableSortedDictionary<TKey, TValue> ToImmutableSortedDictionary<TKey, TValue>(
        this ImmutableSortedDictionary<TKey, TValue>.Builder builder) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ToImmutable();
    }
}

public sealed class ImmutableSortedDictionary<TKey, TValue> :
    IImmutableDictionary<TKey, TValue>, IDictionary<TKey, TValue>, IDictionary where TKey : notnull
{
    private ImmutableTree<TKey, TValue>? _root;
    public IComparer<TKey> KeyComparer { get; }
    public IEqualityComparer<TValue> ValueComparer { get; }
    public static readonly ImmutableSortedDictionary<TKey, TValue> Empty =
        new(null, Comparer<TKey>.Default, EqualityComparer<TValue>.Default);

    private ImmutableSortedDictionary(ImmutableTree<TKey, TValue>? root, IComparer<TKey> keys,
        IEqualityComparer<TValue> values)
    {
        _root = root;
        KeyComparer = keys;
        ValueComparer = values;
    }

    public int Count => _root?.Count ?? 0;
    public bool IsEmpty => _root == null;
    public TValue this[TKey key] => ValueRef(key);

    private int Find(TKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _root == null ? ~0 : _root.Search(0, Count, key, KeyComparer);
    }

    public ref readonly TValue ValueRef(TKey key)
    {
        int rank = Find(key);
        if (rank < 0)
            throw new KeyNotFoundException("The given key '" + key + "' was not present in the dictionary.");
        return ref _root!.At(rank).Value;
    }

    public bool ContainsKey(TKey key) => Find(key) >= 0;
    public bool ContainsValue(TValue value)
    {
        foreach (var pair in this) if (ValueComparer.Equals(pair.Value, value)) return true;
        return false;
    }
    public bool Contains(KeyValuePair<TKey, TValue> pair) =>
        TryGetValue(pair.Key, out var value) && ValueComparer.Equals(value, pair.Value);

    public bool TryGetKey(TKey equalKey, out TKey actualKey)
    {
        int rank = Find(equalKey);
        actualKey = rank < 0 ? equalKey : _root!.At(rank).Key;
        return rank >= 0;
    }

    public bool TryGetValue(TKey key, out TValue value)
    {
        int rank = Find(key);
        value = rank < 0 ? default! : _root!.At(rank).Value;
        return rank >= 0;
    }

    public ImmutableSortedDictionary<TKey, TValue> Clear() =>
        IsEmpty ? this : Empty.WithComparers(KeyComparer, ValueComparer);

    public ImmutableSortedDictionary<TKey, TValue> WithComparers(IComparer<TKey>? keyComparer) =>
        WithComparers(keyComparer, ValueComparer);

    public ImmutableSortedDictionary<TKey, TValue> WithComparers(IComparer<TKey>? keyComparer,
        IEqualityComparer<TValue>? valueComparer)
    {
        keyComparer ??= Comparer<TKey>.Default;
        valueComparer ??= EqualityComparer<TValue>.Default;
        if (keyComparer == KeyComparer)
            return valueComparer == ValueComparer ? this : new(_root, keyComparer, valueComparer);
        var result = new ImmutableSortedDictionary<TKey, TValue>(null, keyComparer, valueComparer);
        return IsEmpty ? result : result.PutAll(this, false, false);
    }

    public ImmutableSortedDictionary<TKey, TValue> Add(TKey key, TValue value) => Put(key, value, false);
    public ImmutableSortedDictionary<TKey, TValue> SetItem(TKey key, TValue value) => Put(key, value, true);

    // An edit from a builder or a bulk operation can change this object,
    // until Freeze publishes it.
    private bool _edit;
    private ImmutableSortedDictionary<TKey, TValue> With(ImmutableTree<TKey, TValue> root, bool edit)
    {
        if (!edit || !_edit) return new(root, KeyComparer, ValueComparer) { _edit = edit };
        _root = root;
        return this;
    }
    internal ImmutableSortedDictionary<TKey, TValue> Freeze()
    {
        if (_edit) _edit = false;
        _root?.Freeze();
        return this;
    }

    internal ImmutableSortedDictionary<TKey, TValue> Put(TKey key, TValue value, bool overwrite, bool edit = false,
        bool fill = false)
    {
        int rank = Find(key);
        if (rank >= 0)
        {
            if (!(fill && overwrite) && ValueComparer.Equals(_root!.At(rank).Value, value)) return this;
            if (!overwrite) throw new ArgumentException(
                "An element with the same key but a different value already exists. Key: '" + key + "'");
            if (fill) key = _root!.At(rank).Key;
        }
        return With(ImmutableTree<TKey, TValue>.Put(_root, rank, key, value, 0, edit), edit);
    }

    public ImmutableSortedDictionary<TKey, TValue> Remove(TKey key)
    {
        int rank = Find(key);
        return rank < 0 ? this : Count == 1 ? Clear() : new(_root!.Remove(rank), KeyComparer, ValueComparer);
    }

    public ImmutableSortedDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var result = this;
        foreach (var key in keys) result = result.Remove(key);
        return result;
    }

    public ImmutableSortedDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) =>
        PutRange(pairs, false);
    public ImmutableSortedDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items) =>
        PutRange(items, true);

    private ImmutableSortedDictionary<TKey, TValue> PutRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        if (!IsEmpty) return PutAll(pairs, overwrite, false);
        if (pairs is Builder builder) pairs = builder.ToImmutable();
        if (pairs is ImmutableSortedDictionary<TKey, TValue> other)
            return other.WithComparers(KeyComparer, ValueComparer);
        // .NET fills an empty dictionary through a SortedDictionary: it keeps the
        // first of several equal keys, and refuses them in a dictionary's items.
        var result = PutAll(pairs, overwrite, true);
        if (pairs is IDictionary<TKey, TValue> map && map.Count != result.Count)
            throw new ArgumentException("An item with the same key has already been added.");
        return result;
    }
    private ImmutableSortedDictionary<TKey, TValue> PutAll(IEnumerable<KeyValuePair<TKey, TValue>> pairs,
        bool overwrite, bool fill)
    {
        var result = this;
        foreach (var pair in pairs) result = result.Put(pair.Key, pair.Value, overwrite, edit: true, fill);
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

    public IEnumerable<TKey> Keys
    {
        get { foreach (var pair in this) yield return pair.Key; }
    }
    public IEnumerable<TValue> Values
    {
        get { foreach (var pair in this) yield return pair.Value; }
    }
    private TKey[] CopyKeys()
    {
        var keys = new TKey[Count];
        _root?.CopyKeys(keys, 0);
        return keys;
    }
    private TValue[] CopyValues()
    {
        var values = new TValue[Count];
        int i = 0;
        foreach (var pair in this) values[i++] = pair.Value;
        return values;
    }

    private DictionaryItems<TKey> KeyItems => new(CopyKeys(), ContainsKey);
    private DictionaryItems<TValue> ValueItems => new(CopyValues(), ContainsValue);
    ICollection<TKey> IDictionary<TKey, TValue>.Keys => KeyItems;
    ICollection<TValue> IDictionary<TKey, TValue>.Values => ValueItems;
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

    bool IDictionary.IsReadOnly => true;
    bool IDictionary.IsFixedSize => true;
    ICollection IDictionary.Keys => KeyItems;
    ICollection IDictionary.Values => ValueItems;
    object? IDictionary.this[object key]
    {
        get => this[(TKey)key];
        set => throw new NotSupportedException();
    }
    bool IDictionary.Contains(object key) => ContainsKey((TKey)key);
    void IDictionary.Add(object key, object? value) => throw new NotSupportedException();
    void IDictionary.Remove(object key) => throw new NotSupportedException();
    void IDictionary.Clear() => throw new NotSupportedException();
    bool ICollection.IsSynchronized => true;
    object ICollection.SyncRoot => this;
    void ICollection.CopyTo(Array array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        if ((uint)index > (uint)array.Length || Count > array.Length - index)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (array is DictionaryEntry[] entries)
        {
            foreach (var pair in this) entries[index++] = new DictionaryEntry(pair.Key, pair.Value);
        }
        else if (array is object[] objects && array.GetType() == typeof(object[]))
        {
            foreach (var pair in this) objects[index++] = new DictionaryEntry(pair.Key, pair.Value);
        }
        else throw new InvalidCastException();
    }

    IDictionaryEnumerator IDictionary.GetEnumerator() => new Entries(GetEnumerator());
    private sealed class Entries : IDictionaryEnumerator
    {
        private Enumerator _it;
        internal Entries(Enumerator it) => _it = it;
        public object Key => _it.Current.Key;
        public object? Value => _it.Current.Value;
        public DictionaryEntry Entry => new(Key, Value);
        public object Current => Entry;
        public bool MoveNext() => _it.MoveNext();
        public void Reset() => _it.Reset();
    }

    public Enumerator GetEnumerator() => new(this);
    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private readonly ImmutableSortedDictionary<TKey, TValue> _source;
        private readonly Builder? _builder;
        private readonly int _version;
        private ImmutableTree<TKey, TValue>.Cursor _cursor;

        internal Enumerator(ImmutableSortedDictionary<TKey, TValue> source, Builder? builder = null)
        {
            _source = source;
            _builder = builder;
            _version = builder?._version ?? 0;
            _cursor = new(source._root);
        }
        public KeyValuePair<TKey, TValue> Current
        {
            get
            {
                var entry = _cursor.Current;
                return new(entry.Key, entry.Value);
            }
        }
        object? IEnumerator.Current => Current;
        public bool MoveNext()
        {
            if (_builder != null && _builder._version != _version)
                throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
            return _cursor.MoveNext();
        }
        // Back to the items the loop started with, as in .NET.
        public void Reset() => this = new(_source, _builder);
        public void Dispose() { }
    }

    public Builder ToBuilder() => new(this);

    public sealed class Builder : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>,
        IDictionary, IHasCollectionHome
    {
        private CollectionHome _home = CollectionHome.Here();
        void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
        private ImmutableSortedDictionary<TKey, TValue> _value;
        internal Builder(ImmutableSortedDictionary<TKey, TValue> value) => _value = value;
        public ImmutableSortedDictionary<TKey, TValue> ToImmutable() => _value.Freeze();
        public int Count => _value.Count;
        internal int _version;
        private void Update(ImmutableSortedDictionary<TKey, TValue> next)
        {
            _value = next;
            _version++;
        }
        public Enumerator GetEnumerator() => new(ToImmutable(), this);
        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => false;
        void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex) =>
            ((ICollection<KeyValuePair<TKey, TValue>>)ToImmutable()).CopyTo(array, arrayIndex);

        bool IDictionary.IsReadOnly => false;
        bool IDictionary.IsFixedSize => false;
        ICollection IDictionary.Keys => ToImmutable().CopyKeys();
        ICollection IDictionary.Values => ToImmutable().CopyValues();
        object? IDictionary.this[object key]
        {
            get => this[(TKey)key];
            set => this[(TKey)key] = (TValue)value!;
        }
        bool IDictionary.Contains(object key) => ContainsKey((TKey)key);
        void IDictionary.Add(object key, object? value) => Add((TKey)key, (TValue)value!);
        void IDictionary.Remove(object key) => Remove((TKey)key);
        IDictionaryEnumerator IDictionary.GetEnumerator() => new Entries(GetEnumerator());
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;
        void ICollection.CopyTo(Array array, int index) => ((ICollection)ToImmutable()).CopyTo(array, index);

        public void Clear() { using (_home.Enter()) Update(ToImmutable().Clear()); }

        public IComparer<TKey> KeyComparer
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
        public IEnumerable<TKey> Keys => ToImmutable().Keys;
        public IEnumerable<TValue> Values => ToImmutable().Values;
        ICollection<TKey> IDictionary<TKey, TValue>.Keys => ToImmutable().CopyKeys();
        ICollection<TValue> IDictionary<TKey, TValue>.Values => ToImmutable().CopyValues();
        public TValue this[TKey key]
        {
            get => _value[key];
            set { using (_home.Enter()) Update(_value.Put(key, value, true, edit: true)); }
        }
        public ref readonly TValue ValueRef(TKey key) => ref _value.ValueRef(key);
        public bool ContainsKey(TKey key) => _value.ContainsKey(key);
        public bool ContainsValue(TValue value) => ToImmutable().ContainsValue(value);
        public bool Contains(KeyValuePair<TKey, TValue> item) => _value.Contains(item);
        public bool TryGetValue(TKey key, out TValue value) => _value.TryGetValue(key, out value);
        public bool TryGetKey(TKey equalKey, out TKey actualKey) => _value.TryGetKey(equalKey, out actualKey);
        public TValue GetValueOrDefault(TKey key, TValue defaultValue = default!) =>
            TryGetValue(key, out var value) ? value : defaultValue;

        public void Add(TKey key, TValue value)
        {
            using (_home.Enter()) Update(_value.Put(key, value, false, edit: true));
        }
        public void Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);
        public bool Remove(TKey key)
        {
            int before = Count;
            using (_home.Enter()) Update(ToImmutable().Remove(key));
            return Count != before;
        }
        public bool Remove(KeyValuePair<TKey, TValue> item) => Contains(item) && Remove(item.Key);
        public void AddRange(IEnumerable<KeyValuePair<TKey, TValue>> items)
        {
            ArgumentNullException.ThrowIfNull(items);
            foreach (var pair in items) Add(pair);
        }
        public void RemoveRange(IEnumerable<TKey> keys)
        {
            ArgumentNullException.ThrowIfNull(keys);
            foreach (var key in keys) Remove(key);
        }
    }
}
