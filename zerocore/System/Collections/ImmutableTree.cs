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
