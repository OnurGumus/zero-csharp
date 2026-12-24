#nullable enable annotations
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System.Collections.Immutable;

public interface IImmutableSet<T> : IReadOnlyCollection<T>
{
    IImmutableSet<T> Clear();
    IImmutableSet<T> Add(T value);
    IImmutableSet<T> Remove(T value);
    IImmutableSet<T> Union(IEnumerable<T> other);
    IImmutableSet<T> Except(IEnumerable<T> other);
    IImmutableSet<T> SymmetricExcept(IEnumerable<T> other);
    IImmutableSet<T> Intersect(IEnumerable<T> other);
    bool Contains(T value);
    bool TryGetValue(T equalValue, out T actualValue);
    bool IsSubsetOf(IEnumerable<T> other);
    bool IsProperSubsetOf(IEnumerable<T> other);
    bool IsSupersetOf(IEnumerable<T> other);
    bool IsProperSupersetOf(IEnumerable<T> other);
    bool Overlaps(IEnumerable<T> other);
    bool SetEquals(IEnumerable<T> other);
}

// Equality and subset tests need distinct hits even when the input
// repeats an element. Both tree orders give each item a stable rank.
internal interface IRankedSet<T> : IReadOnlyCollection<T>
{
    int IndexOf(T item);
}

internal static class ImmutableSetRelations
{
    // A repeated element of other counts only once. Track positions in
    // the current version, using one word for sets of up to 64 items.
    internal static bool Compare<T>(IRankedSet<T> set, IEnumerable<T> other, bool equal, bool proper)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (ReferenceEquals(other, set)) return !proper;
        int count = set.Count;
        if (count == 0 && !proper && !equal) return true;
        ulong bits = 0;
        var held = new HeldBuffer<bool>(count > 64 ? count : 0, CollectionHome.Here());
        bool[] seen = held.Items;
        int hits = 0;
        bool extra = false;
        foreach (T item in other)
        {
            int i = set.IndexOf(item);
            if (i < 0)
            {
                extra = true;
                if (equal) break;
            }
            else if (count <= 64)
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
            if (!equal && hits == count && (!proper || extra)) break;
        }
        held.Free();
        return hits == count && (!equal || !extra) && (!proper || extra);
    }
}

public static class ImmutableHashSet
{
    public static ImmutableHashSet<T> Create<T>() => ImmutableHashSet<T>.Empty;
    public static ImmutableHashSet<T> Create<T>(IEqualityComparer<T>? equalityComparer) =>
        Create<T>().WithComparer(equalityComparer);
    public static ImmutableHashSet<T> Create<T>(T item) => Create<T>().Add(item);
    public static ImmutableHashSet<T> Create<T>(IEqualityComparer<T>? equalityComparer, T item) =>
        Create(equalityComparer).Add(item);
    public static ImmutableHashSet<T> Create<T>(params T[] items) => CreateRange(items);
    public static ImmutableHashSet<T> Create<T>(IEqualityComparer<T>? equalityComparer, params T[] items) =>
        CreateRange(equalityComparer, items);
    public static ImmutableHashSet<T> Create<T>(params ReadOnlySpan<T> items) => Create(null, items);
    public static ImmutableHashSet<T> Create<T>(IEqualityComparer<T>? equalityComparer, params ReadOnlySpan<T> items)
    {
        var result = Create(equalityComparer);
        foreach (var item in items) result = result.Add(item, edit: true);
        return result.Freeze();
    }

    public static ImmutableHashSet<T> CreateRange<T>(IEnumerable<T> items) => items.ToImmutableHashSet();
    public static ImmutableHashSet<T> CreateRange<T>(IEqualityComparer<T>? equalityComparer, IEnumerable<T> items) =>
        items.ToImmutableHashSet(equalityComparer);

    public static ImmutableHashSet<T>.Builder CreateBuilder<T>(IEqualityComparer<T>? equalityComparer = null) =>
        Create(equalityComparer).ToBuilder();

    public static ImmutableHashSet<T> ToImmutableHashSet<T>(this IEnumerable<T> source,
        IEqualityComparer<T>? equalityComparer = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source is ImmutableHashSet<T> set) return set.WithComparer(equalityComparer);
        return Create(equalityComparer).Union(source);
    }

    public static ImmutableHashSet<T> ToImmutableHashSet<T>(this ImmutableHashSet<T>.Builder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ToImmutable();
    }
}

[CollectionBuilder(typeof(ImmutableHashSet), nameof(ImmutableHashSet.Create))]
public sealed class ImmutableHashSet<T> : IImmutableSet<T>, ISet<T>, IReadOnlySet<T>, IRankedSet<T>, IHasCollectionHome
{
    [ScopeSafe("CopyOut makes the tree under the copy's allocator, and that of an object it only mends in the same arena or on the heap.",
        "System.Collections.Generic.IHasCollectionHome.Copied")]
    private ImmutableTree<T, byte>? _root;
    void IHasCollectionHome.Copied(nint arena) => _root = _root?.Rehash(KeyComparer);
    public IEqualityComparer<T> KeyComparer { get; }
    public static readonly ImmutableHashSet<T> Empty = new(null, EqualityComparer<T>.Default);
    private ImmutableHashSet(ImmutableTree<T, byte>? root, IEqualityComparer<T> comparer)
    {
        _root = root;
        KeyComparer = comparer;
    }

    public int Count => _root?.Count ?? 0;
    public bool IsEmpty => _root == null;
    public ImmutableHashSet<T> Clear() => IsEmpty ? this : Empty.WithComparer(KeyComparer);
    public ImmutableHashSet<T> WithComparer(IEqualityComparer<T>? equalityComparer)
    {
        equalityComparer ??= EqualityComparer<T>.Default;
        if (KeyComparer == equalityComparer) return this;
        var result = new ImmutableHashSet<T>(null, equalityComparer);
        return IsEmpty ? result : result.Union(this);
    }

    private int Find(T item, out int hash)
    {
        hash = item is null ? 0 : KeyComparer.GetHashCode(item);
        return ImmutableTree<T, byte>.Find(_root, item, hash, KeyComparer);
    }
    public bool Contains(T item) => Find(item, out _) >= 0;
    public bool TryGetValue(T equalValue, out T actualValue)
    {
        int rank = Find(equalValue, out _);
        actualValue = rank < 0 ? equalValue : _root!.At(rank).Key;
        return rank >= 0;
    }

    // An edit from a builder or a bulk operation can change this object,
    // until Freeze publishes it.
    private bool _edit;
    private ImmutableHashSet<T> With(ImmutableTree<T, byte> root, bool edit)
    {
        if (!edit || !_edit) return new(root, KeyComparer) { _edit = edit };
        _root = root;
        return this;
    }
    internal ImmutableHashSet<T> Freeze()
    {
        if (_edit) _edit = false;
        _root?.Freeze();
        return this;
    }

    public ImmutableHashSet<T> Add(T item) => Add(item, false);
    internal ImmutableHashSet<T> Add(T item, bool edit)
    {
        int rank = Find(item, out int hash);
        return rank >= 0 ? this :
            With(ImmutableTree<T, byte>.Put(_root, rank, item, 0, hash, edit), edit);
    }
    public ImmutableHashSet<T> Remove(T item)
    {
        int rank = Find(item, out _);
        return rank < 0 ? this : Count == 1 ? Clear() : new(_root!.Remove(rank), KeyComparer);
    }
    public ImmutableHashSet<T> Union(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var result = this;
        foreach (var item in other) result = result.Add(item, edit: true);
        return result.Freeze();
    }
    public ImmutableHashSet<T> Except(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var result = this;
        foreach (var item in other) result = result.Remove(item);
        return result;
    }
    public ImmutableHashSet<T> Intersect(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var result = Clear();
        foreach (var item in other) if (Contains(item)) result = result.Add(item, edit: true);
        return result.Freeze();
    }
    public ImmutableHashSet<T> SymmetricExcept(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var result = this;
        foreach (var item in other.ToImmutableHashSet(KeyComparer))
            result = Contains(item) ? result.Remove(item) : result.Add(item);
        return result;
    }

    int IRankedSet<T>.IndexOf(T item) => Find(item, out _);
    public bool IsSubsetOf(IEnumerable<T> other) => ImmutableSetRelations.Compare(this, other, false, false);
    public bool IsProperSubsetOf(IEnumerable<T> other) => ImmutableSetRelations.Compare(this, other, false, true);
    public bool IsProperSupersetOf(IEnumerable<T> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        // ImmutableHashSet in .NET 11 counts every matching input here,
        // including repeats. SetEquals and IsProperSubsetOf count distinct hits.
        int count = 0;
        foreach (T item in other)
        {
            if (count == Count || !Contains(item)) return false;
            count++;
        }
        return count < Count;
    }
    public bool SetEquals(IEnumerable<T> other) => ImmutableSetRelations.Compare(this, other, true, false);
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

    IImmutableSet<T> IImmutableSet<T>.Clear() =>
        Clear();
    IImmutableSet<T> IImmutableSet<T>.Add(T value) =>
        Add(value);
    IImmutableSet<T> IImmutableSet<T>.Remove(T value) =>
        Remove(value);
    IImmutableSet<T> IImmutableSet<T>.Union(IEnumerable<T> other) =>
        Union(other);
    IImmutableSet<T> IImmutableSet<T>.Except(IEnumerable<T> other) =>
        Except(other);
    IImmutableSet<T> IImmutableSet<T>.SymmetricExcept(IEnumerable<T> other) =>
        SymmetricExcept(other);
    IImmutableSet<T> IImmutableSet<T>.Intersect(IEnumerable<T> other) =>
        Intersect(other);
    bool ICollection<T>.IsReadOnly => true;
    bool ISet<T>.Add(T item) => throw new NotSupportedException();
    void ICollection<T>.Add(T item) => throw new NotSupportedException();
    void ICollection<T>.Clear() => throw new NotSupportedException();
    bool ICollection<T>.Remove(T item) => throw new NotSupportedException();
    void ISet<T>.ExceptWith(IEnumerable<T> other) => throw new NotSupportedException();
    void ISet<T>.IntersectWith(IEnumerable<T> other) => throw new NotSupportedException();
    void ISet<T>.SymmetricExceptWith(IEnumerable<T> other) => throw new NotSupportedException();
    void ISet<T>.UnionWith(IEnumerable<T> other) => throw new NotSupportedException();

    void ICollection<T>.CopyTo(T[] array, int arrayIndex)
    {
        ArgumentNullException.ThrowIfNull(array);
        if ((uint)arrayIndex > (uint)array.Length || Count > array.Length - arrayIndex)
            throw new ArgumentOutOfRangeException(nameof(arrayIndex));
        foreach (var item in this) array[arrayIndex++] = item;
    }

    public Enumerator GetEnumerator() => new(_root);
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<T>
    {
        private readonly ImmutableTree<T, byte>? _root;
        private readonly Builder? _builder;
        private readonly int _version;
        private int _index;
        internal Enumerator(ImmutableTree<T, byte>? root, Builder? builder = null)
        {
            _root = root;
            _builder = builder;
            _version = builder?._version ?? 0;
            _index = -1;
        }
        public T Current
        {
            get
            {
                if (_root == null || (uint)_index >= (uint)_root.Count) throw new InvalidOperationException();
                var node = _root.At(_index);
                return node.Key;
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

    public sealed class Builder : ISet<T>, IReadOnlyCollection<T>, IHasCollectionHome
    {
        private CollectionHome _home = CollectionHome.Here();
        void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
        private ImmutableHashSet<T> _value;
        internal Builder(ImmutableHashSet<T> value) => _value = value;
        public ImmutableHashSet<T> ToImmutable() => _value.Freeze();
        public int Count => _value.Count;
        internal int _version;
        private void Update(ImmutableHashSet<T> next)
        {
            _value = next;
            _version++;
        }
        public Enumerator GetEnumerator() => new(ToImmutable()._root, this);
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        bool ICollection<T>.IsReadOnly => false;
        void ICollection<T>.CopyTo(T[] array, int arrayIndex) =>
            ((ICollection<T>)ToImmutable()).CopyTo(array, arrayIndex);

        public void Clear() { using (_home.Enter()) Update(ToImmutable().Clear()); }

        public IEqualityComparer<T> KeyComparer
        {
            get => _value.KeyComparer;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (value == KeyComparer) return;
                using (_home.Enter()) Update(ToImmutable().WithComparer(value));
            }
        }
        public bool Contains(T item) => _value.Contains(item);
        public bool TryGetValue(T equalValue, out T actualValue) => _value.TryGetValue(equalValue, out actualValue);
        void ICollection<T>.Add(T item) => Add(item);
        public bool Add(T item)
        {
            int before = Count;
            using (_home.Enter()) Update(_value.Add(item, edit: true));
            return Count != before;
        }
        public bool Remove(T item)
        {
            int before = Count;
            using (_home.Enter()) Update(ToImmutable().Remove(item));
            return Count != before;
        }
        public bool IsSubsetOf(IEnumerable<T> other) => ToImmutable().IsSubsetOf(other);
        public bool IsProperSubsetOf(IEnumerable<T> other) => ToImmutable().IsProperSubsetOf(other);
        public bool IsSupersetOf(IEnumerable<T> other) => ToImmutable().IsSupersetOf(other);
        public bool IsProperSupersetOf(IEnumerable<T> other) => ToImmutable().IsProperSupersetOf(other);
        public bool Overlaps(IEnumerable<T> other) => ToImmutable().Overlaps(other);
        public bool SetEquals(IEnumerable<T> other) => ToImmutable().SetEquals(other);
        public void UnionWith(IEnumerable<T> other)
        {
            using (_home.Enter()) Update(ToImmutable().Union(other));
        }
        public void ExceptWith(IEnumerable<T> other)
        {
            using (_home.Enter()) Update(ToImmutable().Except(other));
        }
        public void SymmetricExceptWith(IEnumerable<T> other)
        {
            using (_home.Enter()) Update(ToImmutable().SymmetricExcept(other));
        }
        public void IntersectWith(IEnumerable<T> other)
        {
            using (_home.Enter()) Update(ToImmutable().Intersect(other));
        }
    }
}
