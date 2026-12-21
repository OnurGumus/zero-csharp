#nullable enable annotations
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace System.Collections.Frozen;

public static class FrozenSet
{
    public static FrozenSet<T> Create<T>(params ReadOnlySpan<T> source) => Create(null, source);

    public static FrozenSet<T> Create<T>(IEqualityComparer<T>? equalityComparer, params ReadOnlySpan<T> source)
    {
        var builder = new FrozenBuilder<T, byte>(equalityComparer ?? EqualityComparer<T>.Default, source.Length, false);
        foreach (T item in source) builder.Add(item, 0);
        return FrozenSet<T>.Finish(builder.Finish());
    }

    public static FrozenSet<T> ToFrozenSet<T>(this IEnumerable<T> source, IEqualityComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        comparer ??= EqualityComparer<T>.Default;
        if (source is FrozenSet<T> frozen && frozen.Comparer.Equals(comparer)) return frozen;
        var builder = new FrozenBuilder<T, byte>(comparer, FrozenTable.Capacity(source), false);
        foreach (T item in source) builder.Add(item, 0);
        return FrozenSet<T>.Finish(builder.Finish());
    }
}

/// <summary>A read-only snapshot of the distinct items of a sequence.</summary>
[CollectionBuilder(typeof(FrozenSet), nameof(FrozenSet.Create))]
public sealed class FrozenSet<T> : ISet<T>, IReadOnlySet<T>, ICollection, IHasCollectionHome
{
    private readonly FrozenIndex<T> _index;
    void IHasCollectionHome.Copied(nint arena) => _index.Rehash();
    private FrozenSet(FrozenIndex<T> index) => _index = index;
    public static FrozenSet<T> Empty { get; } = new(
        new FrozenIndex<T>(EqualityComparer<T>.Default, Array.Empty<T>(), Array.Empty<int>()));

    internal static FrozenSet<T> Finish(FrozenIndex<T> index) =>
        index.Items.Length == 0 && index.Comparer == EqualityComparer<T>.Default ? Empty : new(index);

    public int Count => _index.Items.Length;
    public ImmutableArray<T> Items => new(_index.Items);
    public IEqualityComparer<T> Comparer => _index.Comparer;
    public bool Contains(T item) => _index.Find(item) >= 0;
    public bool TryGetValue(T equalValue, [MaybeNullWhen(false)] out T actualValue) =>
        TryRead(_index.Find(equalValue), out actualValue);

    private bool TryRead(int index, [MaybeNullWhen(false)] out T actualValue)
    {
        actualValue = index < 0 ? default : _index.Items[index];
        return index >= 0;
    }

    public AlternateLookup<TAlternate> GetAlternateLookup<TAlternate>() where TAlternate : allows ref struct =>
        TryGetAlternateLookup<TAlternate>(out var lookup) ? lookup :
            throw new InvalidOperationException(FrozenTable.Unsupported);

    public bool TryGetAlternateLookup<TAlternate>(out AlternateLookup<TAlternate> lookup)
        where TAlternate : allows ref struct
    {
        var comparer = System.Runtime.TypeCast.AsInterface<IAlternateEqualityComparer<TAlternate, T>>(Comparer);
        lookup = comparer == null ? default : new(this, comparer);
        return comparer != null;
    }

    public readonly struct AlternateLookup<TAlternate> where TAlternate : allows ref struct
    {
        public FrozenSet<T> Set { get; }
        private readonly IAlternateEqualityComparer<TAlternate, T> _comparer;
        internal AlternateLookup(FrozenSet<T> set, IAlternateEqualityComparer<TAlternate, T> comparer)
        {
            Set = set;
            _comparer = comparer;
        }
        public bool Contains(TAlternate item) => Set._index.FindAlternate(item, _comparer) >= 0;
        public bool TryGetValue(TAlternate equalValue, [MaybeNullWhen(false)] out T actualValue) =>
            Set.TryRead(Set._index.FindAlternate(equalValue, _comparer), out actualValue);
    }

    public void CopyTo(T[] destination, int destinationIndex) => Items.CopyTo(destination, destinationIndex);
    public void CopyTo(Span<T> destination) => Items.CopyTo(destination);

    public Enumerator GetEnumerator() => new(_index.Items);
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<T>
    {
        private readonly T[] _items;
        private int _position;
        internal Enumerator(T[] items) { _items = items; _position = -1; }
        public T Current =>
            (uint)_position < (uint)_items.Length ? _items[_position] : throw new InvalidOperationException();
        object? IEnumerator.Current => Current;
        public bool MoveNext()
        {
            if (_position < _items.Length) _position++;
            return _position < _items.Length;
        }
        void IEnumerator.Reset() => _position = -1;
        public void Dispose() { }
    }

    // A repeated element of other counts only once. Track positions in
    // the frozen set, using one word for sets of up to 64 items.
    private bool Compare(IEnumerable<T> other, bool subset, bool superset, bool proper)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (ReferenceEquals(other, this)) return !proper;
        if (Count == 0 && subset && !proper && !superset) return true;
        if (Count == 0 && superset && proper) return false;
        ulong bits = 0;
        var home = CollectionHome.Here();
        bool[]? seen = Count > 64 ? new bool[Count] : null;
        int hits = 0;
        bool extra = false;
        foreach (T item in other)
        {
            int i = _index.Find(item);
            if (i < 0)
            {
                extra = true;
                if (superset) break;
            }
            else if (seen == null)
            {
                ulong bit = 1UL << i;
                if ((bits & bit) == 0) hits++;
                bits |= bit;
            }
            else if (!seen[i])
            {
                seen[i] = true;
                hits++;
            }
            if (subset && !superset && hits == Count && (!proper || extra)) break;
        }
        if (seen != null) CollectionMemory.Free(seen, home);
        return (!subset || hits == Count) && (!superset || !extra) && (!proper || extra || hits < Count);
    }

    public bool IsSubsetOf(IEnumerable<T> other) => Compare(other, true, false, false);
    public bool IsProperSubsetOf(IEnumerable<T> other) => Compare(other, true, false, true);
    public bool IsProperSupersetOf(IEnumerable<T> other) => Compare(other, false, true, true);
    public bool SetEquals(IEnumerable<T> other) => Compare(other, true, true, false);
    public bool IsSupersetOf(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        foreach (T item in other) if (!Contains(item)) return false;
        return true;
    }
    public bool Overlaps(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Count != 0)
            foreach (T item in other) if (Contains(item)) return true;
        return false;
    }

    bool ICollection<T>.IsReadOnly => true;
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => this;
    void ICollection.CopyTo(Array array, int index) => Items.CopyItemsTo(array, index);
    bool ISet<T>.Add(T item) => throw new NotSupportedException();
    void ICollection<T>.Add(T item) => throw new NotSupportedException();
    void ICollection<T>.Clear() => throw new NotSupportedException();
    bool ICollection<T>.Remove(T item) => throw new NotSupportedException();
    void ISet<T>.ExceptWith(IEnumerable<T> other) => throw new NotSupportedException();
    void ISet<T>.IntersectWith(IEnumerable<T> other) => throw new NotSupportedException();
    void ISet<T>.SymmetricExceptWith(IEnumerable<T> other) => throw new NotSupportedException();
    void ISet<T>.UnionWith(IEnumerable<T> other) => throw new NotSupportedException();
}
