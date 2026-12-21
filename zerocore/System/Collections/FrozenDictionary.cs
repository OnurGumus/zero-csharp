#nullable enable annotations
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace System.Collections.Frozen;

public static class FrozenDictionary
{
    public static FrozenDictionary<TKey, TValue> Create<TKey, TValue>(
        params ReadOnlySpan<KeyValuePair<TKey, TValue>> source) where TKey : notnull =>
        Create(null, source);

    public static FrozenDictionary<TKey, TValue> Create<TKey, TValue>(IEqualityComparer<TKey>? comparer,
        params ReadOnlySpan<KeyValuePair<TKey, TValue>> source) where TKey : notnull
    {
        var builder = new FrozenBuilder<TKey, TValue>(comparer ?? EqualityComparer<TKey>.Default, source.Length, true);
        foreach (var pair in source) builder.Add(pair.Key, pair.Value);
        return FrozenDictionary<TKey, TValue>.Finish(ref builder);
    }

    public static FrozenDictionary<TKey, TValue> ToFrozenDictionary<TKey, TValue>(
        this IEnumerable<KeyValuePair<TKey, TValue>> source, IEqualityComparer<TKey>? comparer = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        comparer ??= EqualityComparer<TKey>.Default;
        if (source is FrozenDictionary<TKey, TValue> frozen && frozen.Comparer.Equals(comparer)) return frozen;
        var builder = new FrozenBuilder<TKey, TValue>(comparer, FrozenTable.Capacity(source), true);
        foreach (var pair in source) builder.Add(pair.Key, pair.Value);
        return FrozenDictionary<TKey, TValue>.Finish(ref builder);
    }

    public static FrozenDictionary<TKey, TSource> ToFrozenDictionary<TSource, TKey>(
        this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
        IEqualityComparer<TKey>? comparer = null) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(keySelector);
        var builder = new FrozenBuilder<TKey, TSource>(comparer ?? EqualityComparer<TKey>.Default,
            FrozenTable.Capacity(source), true);
        foreach (TSource item in source) builder.Add(keySelector(item), item, true);
        return FrozenDictionary<TKey, TSource>.Finish(ref builder);
    }

    public static FrozenDictionary<TKey, TElement> ToFrozenDictionary<TSource, TKey, TElement>(
        this IEnumerable<TSource> source, Func<TSource, TKey> keySelector,
        Func<TSource, TElement> elementSelector, IEqualityComparer<TKey>? comparer = null) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(elementSelector);
        var builder = new FrozenBuilder<TKey, TElement>(comparer ?? EqualityComparer<TKey>.Default,
            FrozenTable.Capacity(source), true);
        foreach (TSource item in source) builder.Add(keySelector(item), elementSelector(item), true);
        return FrozenDictionary<TKey, TElement>.Finish(ref builder);
    }
}

/// <summary>A read-only snapshot for repeated lookups. Freezing copies entries, not the objects they refer to.</summary>
[CollectionBuilder(typeof(FrozenDictionary), nameof(FrozenDictionary.Create))]
public sealed class FrozenDictionary<TKey, TValue> : IReadOnlyDictionary<TKey, TValue>,
    IDictionary<TKey, TValue>, IDictionary, IHasCollectionHome where TKey : notnull
{
    private readonly FrozenIndex<TKey> _index;
    void IHasCollectionHome.Copied(nint arena) => _index.Rehash();
    private readonly TValue[] _values;

    private FrozenDictionary(FrozenIndex<TKey> index, TValue[] values)
    {
        _index = index;
        _values = values;
    }

    public static FrozenDictionary<TKey, TValue> Empty { get; } = new(
        new FrozenIndex<TKey>(EqualityComparer<TKey>.Default, Array.Empty<TKey>(), Array.Empty<int>()),
        Array.Empty<TValue>());

    internal static FrozenDictionary<TKey, TValue> Finish(ref FrozenBuilder<TKey, TValue> builder)
    {
        var index = builder.Finish();
        return index.Items.Length == 0 && index.Comparer == EqualityComparer<TKey>.Default
            ? Empty : new FrozenDictionary<TKey, TValue>(index, builder.Values!);
    }

    public IEqualityComparer<TKey> Comparer => _index.Comparer;
    public ImmutableArray<TKey> Keys => new(_index.Items);
    public ImmutableArray<TValue> Values => new(_values);
    public int Count => _values.Length;

    private int Find(TKey key)
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
        return _index.Find(key);
    }

    public ref readonly TValue this[TKey key]
    {
        get
        {
            int i = Find(key);
            if (i < 0) throw new KeyNotFoundException("The given key '" + key + "' was not present in the dictionary.");
            return ref _values[i];
        }
    }

    public ref readonly TValue GetValueRefOrNullRef(TKey key)
    {
        int i = Find(key);
        if (i < 0) return ref Unsafe.NullRef<TValue>();
        return ref _values[i];
    }

    public bool ContainsKey(TKey key) => Find(key) >= 0;
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) =>
        TryRead(Find(key), out value);

    private bool TryRead(int index, [MaybeNullWhen(false)] out TValue value)
    {
        value = index < 0 ? default : _values[index];
        return index >= 0;
    }

    public AlternateLookup<TAlternateKey> GetAlternateLookup<TAlternateKey>()
        where TAlternateKey : notnull, allows ref struct =>
        TryGetAlternateLookup<TAlternateKey>(out var lookup) ? lookup :
            throw new InvalidOperationException(FrozenTable.Unsupported);

    public bool TryGetAlternateLookup<TAlternateKey>(out AlternateLookup<TAlternateKey> lookup)
        where TAlternateKey : notnull, allows ref struct
    {
        var comparer = System.Runtime.TypeCast.AsInterface<IAlternateEqualityComparer<TAlternateKey, TKey>>(Comparer);
        lookup = comparer == null ? default : new(this, comparer);
        return comparer != null;
    }

    public readonly struct AlternateLookup<TAlternateKey> where TAlternateKey : notnull, allows ref struct
    {
        public FrozenDictionary<TKey, TValue> Dictionary { get; }
        private readonly IAlternateEqualityComparer<TAlternateKey, TKey> _comparer;
        internal AlternateLookup(FrozenDictionary<TKey, TValue> dictionary,
            IAlternateEqualityComparer<TAlternateKey, TKey> comparer)
        {
            Dictionary = dictionary;
            _comparer = comparer;
        }
        private int Find(TAlternateKey key) => Dictionary._index.FindAlternate(key, _comparer);
        public bool ContainsKey(TAlternateKey key) => Find(key) >= 0;
        public bool TryGetValue(TAlternateKey key, [MaybeNullWhen(false)] out TValue value) =>
            Dictionary.TryRead(Find(key), out value);
        public TValue this[TAlternateKey key] =>
            TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();
    }

    public void CopyTo(KeyValuePair<TKey, TValue>[] destination, int destinationIndex)
    {
        ArgumentNullException.ThrowIfNull(destination);
        CopyTo(new Span<KeyValuePair<TKey, TValue>>(destination).Slice(destinationIndex));
    }

    public void CopyTo(Span<KeyValuePair<TKey, TValue>> destination)
    {
        if (destination.Length < Count)
            throw new ArgumentException("Capacity was less than the current Count of elements.", nameof(destination));
        for (int i = 0; i < Count; i++) destination[i] = Pair(i);
    }

    private KeyValuePair<TKey, TValue> Pair(int i) => new(_index.Items[i], _values[i]);
    public Enumerator GetEnumerator() => new(this);
    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private readonly FrozenDictionary<TKey, TValue> _owner;
        private int _position;
        internal Enumerator(FrozenDictionary<TKey, TValue> owner) { _owner = owner; _position = -1; }
        public KeyValuePair<TKey, TValue> Current =>
            (uint)_position < (uint)_owner.Count ? _owner.Pair(_position) : throw new InvalidOperationException();
        object IEnumerator.Current => Current;
        public bool MoveNext()
        {
            if (_position < _owner.Count) _position++;
            return _position < _owner.Count;
        }
        void IEnumerator.Reset() => _position = -1;
        public void Dispose() { }
    }

    TValue IReadOnlyDictionary<TKey, TValue>.this[TKey key] => this[key];
    IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
    IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;
    ICollection<TKey> IDictionary<TKey, TValue>.Keys => Keys;
    ICollection<TValue> IDictionary<TKey, TValue>.Values => Values;
    TValue IDictionary<TKey, TValue>.this[TKey key] { get => this[key]; set => throw new NotSupportedException(); }
    void IDictionary<TKey, TValue>.Add(TKey key, TValue value) => throw new NotSupportedException();
    bool IDictionary<TKey, TValue>.Remove(TKey key) => throw new NotSupportedException();
    bool ICollection<KeyValuePair<TKey, TValue>>.IsReadOnly => true;
    bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) =>
        TryGetValue(item.Key, out var value) && EqualityComparer<TValue>.Default.Equals(value, item.Value);
    void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => throw new NotSupportedException();
    bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) => throw new NotSupportedException();
    void ICollection<KeyValuePair<TKey, TValue>>.Clear() => throw new NotSupportedException();

    bool IDictionary.IsReadOnly => true;
    bool IDictionary.IsFixedSize => true;
    ICollection IDictionary.Keys => Keys;
    ICollection IDictionary.Values => Values;
    object? IDictionary.this[object key]
    {
        get
        {
            ArgumentNullException.ThrowIfNull(key);
            return key is TKey k && TryGetValue(k, out var value) ? value : null;
        }
        set => throw new NotSupportedException();
    }
    bool IDictionary.Contains(object key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key is TKey k && ContainsKey(k);
    }
    void IDictionary.Add(object key, object? value) => throw new NotSupportedException();
    void IDictionary.Remove(object key) => throw new NotSupportedException();
    void IDictionary.Clear() => throw new NotSupportedException();
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => this;
    void ICollection.CopyTo(Array array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        if (array is KeyValuePair<TKey, TValue>[] pairs) { CopyTo(pairs, index); return; }
        if ((uint)index > (uint)array.Length) throw new ArgumentOutOfRangeException(nameof(index));
        if (array.Length - index < Count) throw new ArgumentException();
        if (array is DictionaryEntry[] entries)
        {
            for (int i = 0; i < Count; i++)
                entries[index + i] = new DictionaryEntry(_index.Items[i], _values[i]);
        }
        else if (array is object[] objects && array.GetType() == typeof(object[]))
        {
            for (int i = 0; i < Count; i++) objects[index + i] = Pair(i);
        }
        else throw new ArgumentException();
    }

    IDictionaryEnumerator IDictionary.GetEnumerator() => new Entries(this);
    private sealed class Entries : IDictionaryEnumerator
    {
        private readonly FrozenDictionary<TKey, TValue> _owner;
        private Enumerator _it;
        internal Entries(FrozenDictionary<TKey, TValue> owner) { _owner = owner; _it = owner.GetEnumerator(); }
        public object Key => _it.Current.Key;
        public object? Value => _it.Current.Value;
        public DictionaryEntry Entry => new(Key, Value);
        public object Current => Entry;
        public bool MoveNext() => _it.MoveNext();
        public void Reset() => _it = _owner.GetEnumerator();
    }
}
