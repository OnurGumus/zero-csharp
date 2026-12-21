#nullable enable annotations
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System.Collections.Immutable;

// A persistent AVL tree ordered by hash. Equal hashes occupy a contiguous
// range. Search returns the in-order rank, or ~rank for insertion. Edits
// copy only the search path and any nodes involved in rotations.
internal sealed class ImmutableTree<K, V>
{
    internal readonly K Key;
    internal readonly V Value;
    internal readonly int Hash, Count;
    private readonly int _height;
    private readonly ImmutableTree<K, V>? _left, _right;

    internal ImmutableTree(K key, V value, int hash,
        ImmutableTree<K, V>? left = null, ImmutableTree<K, V>? right = null)
    {
        Key = key;
        Value = value;
        Hash = hash;
        _left = left;
        _right = right;
        Count = checked(Size(left) + 1 + Size(right));
        _height = 1 + Math.Max(Height(left), Height(right));
    }

    private static int Size(ImmutableTree<K, V>? node) => node?.Count ?? 0;
    private static int Height(ImmutableTree<K, V>? node) => node?._height ?? 0;

    internal static int Find(ImmutableTree<K, V>? node, K key, int hash, IEqualityComparer<K> comparer)
    {
        if (node == null) return ~0;
        if (hash <= node.Hash)
        {
            if (hash == node.Hash && comparer.Equals(node.Key, key)) return Size(node._left);
            int left = Find(node._left, key, hash, comparer);
            if (hash < node.Hash || left >= 0) return left;
            // A rotation can leave other entries with this hash on either side.
        }
        int right = Find(node._right, key, hash, comparer);
        return CollectionBounds.OffsetRank(Size(node._left) + 1, right);
    }

    // Arena.CopyOut can change an object's identity hash. Rebuild only
    // when a key moved to another hash, preserving sharing otherwise.
    internal ImmutableTree<K, V> Rehash(IEqualityComparer<K> comparer)
    {
        for (int i = 0; i < Count; i++)
        {
            var entry = At(i);
            int hash = entry.Key is null ? 0 : comparer.GetHashCode(entry.Key);
            if (hash == entry.Hash) continue;
            ImmutableTree<K, V>? result = null;
            for (int j = 0; j < Count; j++)
            {
                var item = At(j);
                int code = item.Key is null ? 0 : comparer.GetHashCode(item.Key);
                int rank = Find(result, item.Key, code, comparer);
                result = Put(result, rank, item.Key, item.Value, code);
            }
            return result!;
        }
        return this;
    }

    internal ImmutableTree<K, V> At(int rank)
    {
        var node = this;
        while (true)
        {
            int left = Size(node._left);
            if (rank == left) return node;
            if (rank < left) node = node._left!;
            else
            {
                rank -= left + 1;
                node = node._right!;
            }
        }
    }

    // List operations use in-order position alone. Build a balanced
    // range in one pass without allocating intermediate versions.
    internal static ImmutableTree<K, V>? FromSpan(ReadOnlySpan<K> items)
    {
        if (items.Length == 0) return null;
        int mid = items.Length / 2;
        return new(items[mid], default!, 0, FromSpan(items.Slice(0, mid)), FromSpan(items.Slice(mid + 1)));
    }

    // Unlike Balance, Join accepts subtrees of arbitrary relative height.
    // Descend the taller side until the pivot fits, then rebalance on return.
    private ImmutableTree<K, V> Join(ImmutableTree<K, V>? left, ImmutableTree<K, V>? right)
    {
        if (Height(left) > Height(right) + 1)
            return left!.Balance(left._left, Join(left._right, right));
        if (Height(right) > Height(left) + 1)
            return right!.Balance(Join(left, right._left), right._right);
        return With(left, right);
    }

    internal static ImmutableTree<K, V>? Concat(ImmutableTree<K, V>? left, ImmutableTree<K, V>? right)
    {
        if (left == null) return right;
        if (right == null) return left;
        return right.At(0).Join(left, right.Remove(0));
    }

    internal static void Split(ImmutableTree<K, V>? node, int index,
        out ImmutableTree<K, V>? prefix, out ImmutableTree<K, V>? suffix)
    {
        if (index == 0) { prefix = null; suffix = node; return; }
        if (index == node!.Count) { prefix = node; suffix = null; return; }
        int left = Size(node._left);
        if (index <= left)
        {
            Split(node._left, index, out prefix, out var rest);
            suffix = node.Join(rest, node._right);
        }
        else
        {
            Split(node._right, index - left - 1, out var first, out suffix);
            prefix = node.Join(node._left, first);
        }
    }

    internal ImmutableTree<K, V> Reverse() =>
        Count == 1 ? this : With(_right?.Reverse(), _left?.Reverse());

    // A value-type cursor holds the snapshot root and its current rank.
    // No stack allocation or mutable links are needed on shared nodes.
    internal struct Cursor
    {
        private readonly ImmutableTree<K, V>? _root;
        private readonly bool _reverse;
        private int _index;

        internal Cursor(ImmutableTree<K, V>? root, bool reverse = false)
        {
            _root = root;
            _reverse = reverse;
            _index = -1;
        }
        internal ImmutableTree<K, V> Current
        {
            get
            {
                if (_root == null || (uint)_index >= (uint)_root.Count) throw new InvalidOperationException();
                return _root.At(_reverse ? CollectionBounds.ReverseRank(_root.Count, _index) : _index);
            }
        }
        internal bool MoveNext()
        {
            if (_root == null) return false;
            if (_index < _root.Count) _index++;
            return _index < _root.Count;
        }
    }

    internal int Search(int start, int end, K item, IComparer<K> comparer)
    {
        var node = this;
        int offset = 0;
        while (node != null && start < end)
        {
            int rank = offset + Size(node._left);
            if (rank < start)
            {
                offset = rank + 1;
                node = node._right;
                continue;
            }
            if (rank >= end) { node = node._left; continue; }
            int order = comparer.Compare(item, node.Key);
            if (order == 0) return rank;
            if (order < 0)
            {
                end = rank;
                node = node._left;
            }
            else
            {
                start = offset = rank + 1;
                node = node._right;
            }
        }
        return ~start;
    }

    internal void CopyKeys(K[] array, int index)
    {
        _left?.CopyKeys(array, index);
        int current = index + Size(_left);
        array[current] = Key;
        _right?.CopyKeys(array, current + 1);
    }

    private ImmutableTree<K, V> With(ImmutableTree<K, V>? left, ImmutableTree<K, V>? right) =>
        new(Key, Value, Hash, left, right);

    private ImmutableTree<K, V> Balance(ImmutableTree<K, V>? left, ImmutableTree<K, V>? right)
    {
        int difference = Height(left) - Height(right);
        if (difference > 1)
        {
            if (Height(left!._left) >= Height(left._right))
                return left.With(left._left, With(left._right, right));
            var middle = left._right!;
            return middle.With(left.With(left._left, middle._left), With(middle._right, right));
        }
        if (difference < -1)
        {
            if (Height(right!._right) >= Height(right._left))
                return right.With(With(left, right._left), right._right);
            var middle = right._left!;
            return middle.With(With(left, middle._left), right.With(middle._right, right._right));
        }
        return With(left, right);
    }

    // Use the result of Find directly. A nonnegative rank replaces an
    // existing entry, a complemented rank adds a new one.
    internal static ImmutableTree<K, V> Put(ImmutableTree<K, V>? node, int rank, K key, V value, int hash)
    {
        if (node == null) return new(key, value, hash);
        int left = Size(node._left);
        if (rank == left) return new(key, value, hash, node._left, node._right);
        if (rank >= 0 ? rank < left : ~rank <= left)
            return node.Balance(Put(node._left, rank, key, value, hash), node._right);
        int right = CollectionBounds.OffsetRank(-left - 1, rank);
        return node.Balance(node._left, Put(node._right, right, key, value, hash));
    }

    internal ImmutableTree<K, V>? Remove(int rank)
    {
        int left = Size(_left);
        if (rank < left) return Balance(_left!.Remove(rank), _right);
        if (rank > left) return Balance(_left, _right!.Remove(rank - left - 1));
        if (_left == null) return _right;
        if (_right == null) return _left;
        return _right.At(0).Balance(_left, _right.Remove(0));
    }
}
