// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//
// OrderBy, ThenBy, Order and their Descending forms, as .NET's
// OrderedEnumerable: the sort is stable, each key selector runs once per item
// (all of the first level's keys, then all of the next's) when the query is
// first read, and the items are sorted by index through the keys. First,
// Last, Last with a test and Any don't sort: they go through the items once,
// as .NET's do (First with a test sorts), and Count doesn't run the key
// selectors at all.
//
// A comparer that throws while the items are sorted comes out wrapped in
// InvalidOperationException ("Failed to compare two elements in the
// array."), as .NET's sort wraps it; a key selector's throw comes out as it
// is. First, Last and Any go through the items once and don't wrap, as in
// .NET. ElementAt, Skip and Take compare directly to order only the
// requested range. Contains without a comparer bypasses ordering entirely.
// Wrapping matters only where a throw can be caught (lib's Catch.Run
// was called). Elsewhere the throw ends the program either way.
//
// ThenBy reaches the OrderedEnumerable it is given directly: .NET calls the
// interface's CreateOrderedEnumerable<TKey>, a generic virtual method, which
// zero mode can't call. An IOrderedEnumerable of a program's own isn't
// supported (NotSupportedException).

#nullable enable annotations
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System.Linq
{
    public interface IOrderedEnumerable<out TElement> : IEnumerable<TElement>
    {
        IOrderedEnumerable<TElement> CreateOrderedEnumerable<TKey>(Func<TElement, TKey> keySelector, IComparer<TKey>? comparer, bool descending);
    }

    public static partial class Enumerable
    {
        public static IOrderedEnumerable<TSource> Order<TSource>(this IEnumerable<TSource> source) => Order(source, null);

        public static IOrderedEnumerable<TSource> Order<TSource>(this IEnumerable<TSource> source, IComparer<TSource>? comparer)
        {
            if (source == null) throw Error.ArgumentNull("source");
            return new OrderedEnumerable<TSource, TSource>(source, null, comparer, false, null);
        }

        public static IOrderedEnumerable<TSource> OrderDescending<TSource>(this IEnumerable<TSource> source) => OrderDescending(source, null);

        public static IOrderedEnumerable<TSource> OrderDescending<TSource>(this IEnumerable<TSource> source, IComparer<TSource>? comparer)
        {
            if (source == null) throw Error.ArgumentNull("source");
            return new OrderedEnumerable<TSource, TSource>(source, null, comparer, true, null);
        }

        public static IOrderedEnumerable<TSource> OrderBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) => OrderBy(source, keySelector, null);

        public static IOrderedEnumerable<TSource> OrderBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (keySelector == null) throw Error.ArgumentNull("keySelector");
            return new OrderedEnumerable<TSource, TKey>(source, keySelector, comparer, false, null);
        }

        public static IOrderedEnumerable<TSource> OrderByDescending<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) => OrderByDescending(source, keySelector, null);

        public static IOrderedEnumerable<TSource> OrderByDescending<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (keySelector == null) throw Error.ArgumentNull("keySelector");
            return new OrderedEnumerable<TSource, TKey>(source, keySelector, comparer, true, null);
        }

        public static IOrderedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedEnumerable<TSource> source, Func<TSource, TKey> keySelector) => ThenBy(source, keySelector, null);

        public static IOrderedEnumerable<TSource> ThenBy<TSource, TKey>(this IOrderedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer)
            => ThenBy(source, keySelector, comparer, false);

        public static IOrderedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedEnumerable<TSource> source, Func<TSource, TKey> keySelector) => ThenByDescending(source, keySelector, null);

        public static IOrderedEnumerable<TSource> ThenByDescending<TSource, TKey>(this IOrderedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer)
            => ThenBy(source, keySelector, comparer, true);

        private static IOrderedEnumerable<TSource> ThenBy<TSource, TKey>(IOrderedEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey>? comparer, bool descending)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (source is not OrderedEnumerable<TSource> ordered)
                throw new NotSupportedException("ThenBy needs an IOrderedEnumerable that OrderBy made.");
            if (keySelector == null) throw Error.ArgumentNull("keySelector");
            return new OrderedEnumerable<TSource, TKey>(ordered.Source, keySelector, comparer, descending, ordered);
        }
    }

    internal abstract class OrderedEnumerable<TElement> : IOrderedEnumerable<TElement>
    {
        internal readonly IEnumerable<TElement> Source;

        protected OrderedEnumerable(IEnumerable<TElement> source) => Source = source;

        // This level's sorter, then the levels after it (next).
        internal abstract EnumerableSorter<TElement> GetSorter(EnumerableSorter<TElement>? next);

        internal abstract CachingComparer<TElement> GetComparer(CachingComparer<TElement>? child);

        public IEnumerator<TElement> GetEnumerator()
        {
            TElement[] buffer = Enumerable.ToArray(Source);
            if (buffer.Length == 0)
                yield break;
            int[] map = GetSorter(null).Sort(buffer);
            for (int i = 0; i < map.Length; i++)
                yield return buffer[map[i]];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        IOrderedEnumerable<TElement> IOrderedEnumerable<TElement>.CreateOrderedEnumerable<TKey>(Func<TElement, TKey> keySelector, IComparer<TKey>? comparer, bool descending)
            => descending ? this.ThenByDescending(keySelector, comparer) : this.ThenBy(keySelector, comparer);

        // As .NET: the source's count, without running a key selector; -1 if
        // only enumerating would tell and onlyIfCheap.
        internal int GetCount(bool onlyIfCheap)
        {
            if (Source is OrderedPartition<TElement> partition)
                return partition.GetCount(onlyIfCheap);
            if (Source is OrderedEnumerable<TElement> ordered)
                return ordered.GetCount(onlyIfCheap);
            return !onlyIfCheap || Source is ICollection<TElement> || Source is ICollection ? Enumerable.Count(Source) : -1;
        }

        internal TElement? TryGetElementAt(int index, out bool found)
        {
            if (index == 0)
                return TryGetFirst(out found);
            TElement[] buffer = Enumerable.ToArray(Source);
            found = (uint)index < (uint)buffer.Length;
            if (!found) return default;
            int[] map = GetSorter(null).PartialSort(buffer, index, index);
            return buffer[map[index]];
        }

        internal TElement? TryGetFirst(out bool found)
        {
            CachingComparer<TElement> comparer = GetComparer(null);
            using IEnumerator<TElement> e = Source.GetEnumerator();
            if (!e.MoveNext())
            {
                found = false;
                return default;
            }
            TElement value = e.Current;
            comparer.SetElement(value);
            while (e.MoveNext())
            {
                TElement x = e.Current;
                if (comparer.Compare(x, true) < 0)
                    value = x;
            }
            found = true;
            return value;
        }

        internal TElement? TryGetLast(out bool found)
        {
            CachingComparer<TElement> comparer = GetComparer(null);
            using IEnumerator<TElement> e = Source.GetEnumerator();
            if (!e.MoveNext())
            {
                found = false;
                return default;
            }
            TElement value = e.Current;
            comparer.SetElement(value);
            while (e.MoveNext())
            {
                TElement current = e.Current;
                if (comparer.Compare(current, false) >= 0)
                    value = current;
            }
            found = true;
            return value;
        }

        internal TElement? TryGetLast(Func<TElement, bool> predicate, out bool found)
        {
            CachingComparer<TElement> comparer = GetComparer(null);
            using IEnumerator<TElement> e = Source.GetEnumerator();
            TElement value;
            do
            {
                if (!e.MoveNext())
                {
                    found = false;
                    return default;
                }
                value = e.Current;
            }
            while (!predicate(value));
            comparer.SetElement(value);
            while (e.MoveNext())
            {
                TElement x = e.Current;
                if (predicate(x) && comparer.Compare(x, false) >= 0)
                    value = x;
            }
            found = true;
            return value;
        }
    }

    // Inclusive bounds keep Skip(int.MaxValue) distinct from an empty
    // slice: its first lookup must still read the source. Clamp relative
    // indices before adding the offset so chained slices cannot overflow.
    internal sealed class OrderedPartition<T> : IEnumerable<T>
    {
        private readonly OrderedEnumerable<T> _order;
        private readonly int _start, _last;

        private OrderedPartition(OrderedEnumerable<T> order, int start, int last)
        {
            _order = order;
            _start = start;
            _last = last;
        }

        internal static IEnumerable<T>? Slice(IEnumerable<T> source, int start, int last)
        {
            if (source is OrderedEnumerable<T> order)
                return new OrderedPartition<T>(order, start, last);
            if (source is not OrderedPartition<T> part)
                return null;
            int limit = part._last - part._start;
            if (start > limit)
                return [];
            return new OrderedPartition<T>(part._order, part._start + start, part._start + Math.Min(limit, last));
        }

        internal int GetCount(bool onlyIfCheap)
        {
            int count = _order.GetCount(onlyIfCheap);
            return count < 0 ? -1 : Math.Max(0, Math.Min(count - 1, _last) + 1 - _start);
        }

        internal T? TryGetElementAt(int index, out bool found)
        {
            if ((uint)index <= (uint)(_last - _start))
                return _order.TryGetElementAt(_start + index, out found);
            found = false;
            return default;
        }

        internal T? TryGetLast(out bool found)
        {
            T[] buffer = Enumerable.ToArray(_order.Source);
            found = _start < buffer.Length;
            if (!found) return default;
            if (_last < buffer.Length - 1)
            {
                int[] map = _order.GetSorter(null).PartialSort(buffer, _last, _last);
                return buffer[map[_last]];
            }

            // The slice includes the overall maximum. As in Last on the
            // whole order, only evaluate secondary keys when needed.
            CachingComparer<T> comparer = _order.GetComparer(null);
            T value = buffer[0];
            comparer.SetElement(value);
            for (int i = 1; i < buffer.Length; i++)
                if (comparer.Compare(buffer[i], false) >= 0)
                    value = buffer[i];
            return value;
        }

        public IEnumerator<T> GetEnumerator()
        {
            T[] buffer = Enumerable.ToArray(_order.Source);
            int last = Math.Min(_last, buffer.Length - 1);
            if (_start > last)
                yield break;
            int[] map = _order.GetSorter(null).PartialSort(buffer, _start, last);
            for (int i = _start; i <= last; i++)
                yield return buffer[map[i]];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // One level of the order: its key selector (null: the item is the key,
    // for Order), comparer and direction, and the level before it (parent).
    internal sealed class OrderedEnumerable<TElement, TKey> : OrderedEnumerable<TElement>
    {
        private readonly OrderedEnumerable<TElement>? _parent;
        private readonly Func<TElement, TKey>? _keySelector;
        private readonly IComparer<TKey> _comparer;
        private readonly bool _descending;

        internal OrderedEnumerable(IEnumerable<TElement> source, Func<TElement, TKey>? keySelector, IComparer<TKey>? comparer, bool descending, OrderedEnumerable<TElement>? parent)
            : base(source)
        {
            _parent = parent;
            _keySelector = keySelector;
            _comparer = comparer ?? Comparer<TKey>.Default;
            _descending = descending;
        }

        internal override EnumerableSorter<TElement> GetSorter(EnumerableSorter<TElement>? next)
        {
            EnumerableSorter<TElement> sorter = new EnumerableSorter<TElement, TKey>(_keySelector, _comparer, _descending, next);
            return _parent != null ? _parent.GetSorter(sorter) : sorter;
        }

        internal override CachingComparer<TElement> GetComparer(CachingComparer<TElement>? child)
        {
            CachingComparer<TElement> comparer = new CachingComparer<TElement, TKey>(_keySelector, _comparer, _descending, child);
            return _parent != null ? _parent.GetComparer(comparer) : comparer;
        }
    }

    internal abstract unsafe class EnumerableSorter<TElement> : ICallUnderMark
    {
        internal abstract void ComputeKeys(TElement[] elements);

        internal abstract int CompareAnyKeys(int index1, int index2);

        private int[] ComputeMap(TElement[] elements)
        {
            ComputeKeys(elements);
            int[] map = new int[elements.Length];
            for (int i = 0; i < map.Length; i++)
                map[i] = i;
            return map;
        }

        // Only positions first through last need their final indices.
        // For one position this is quickselect: only one side survives.
        internal int[] PartialSort(TElement[] elements, int first, int last)
        {
            if (last == 0)
            {
                // A one-item prefix needs one scan and no full index map.
                ComputeKeys(elements);
                int best = 0;
                for (int i = 1; i < elements.Length; i++)
                    if (CompareAnyKeys(i, best) < 0)
                        best = i;
                return [best];
            }
            int[] map = ComputeMap(elements);
            Partition(map, first, last);
            return map;
        }

        private void Partition(int[] map, int first, int last)
            => Partition(map, 0, map.Length - 1, first, last, 2 * (ArraySortHelper.Log2((uint)map.Length) + 1));

        private void Partition(int[] map, int left, int right, int first, int last, int depth)
        {
            while (left < right)
            {
                // A bad sequence of pivots must not turn a sort quadratic.
                if (depth-- == 0)
                {
                    HeapSort(map, left, right - left + 1);
                    return;
                }
                int i = left, j = right;
                int pivot = map[left + ((right - left) >> 1)];
                do
                {
                    while (i < right && CompareAnyKeys(map[i], pivot) < 0) i++;
                    while (j > left && CompareAnyKeys(map[j], pivot) > 0) j--;
                    if (i > j) break;
                    (map[i], map[j]) = (map[j], map[i]);
                    i++;
                    j--;
                } while (i <= j);

                // Skip disjoint pieces. Recurse only on the smaller side
                // when both intersect, keeping stack use logarithmic.
                if (first > j && last < i)
                    return;
                if (first > j)
                    left = i;
                else if (last < i)
                    right = j;
                else if (j - left < right - i)
                {
                    Partition(map, left, j, first, last, depth);
                    left = i;
                }
                else
                {
                    Partition(map, i, right, first, last, depth);
                    right = j;
                }
            }
        }

        // Sift indices directly in the map. Bringing in the generic span
        // sort as well would overflow the C64's memory on SmallLinq.
        private void HeapSort(int[] map, int start, int count)
        {
            int root = count >> 1;
            while (count > 1)
            {
                int item;
                if (root > 0)
                    item = map[start + --root];
                else
                {
                    item = map[start + --count];
                    map[start + count] = map[start];
                }
                int parent = root;
                while (parent < count >> 1)
                {
                    int child = 2 * parent + 1;
                    if (child + 1 < count && CompareAnyKeys(map[start + child], map[start + child + 1]) < 0)
                        child++;
                    if (CompareAnyKeys(item, map[start + child]) >= 0)
                        break;
                    map[start + parent] = map[start + child];
                    parent = child;
                }
                map[start + parent] = item;
            }
        }

        internal int[] Sort(TElement[] elements)
        {
            int[] map = ComputeMap(elements);
            // Only comparers run in the sort: the keys are made above.
            Exception? thrown = CollectionMemory.CallUnderMark(this, Unsafe.AsPointer(ref map));
            if (thrown != null)
                throw new InvalidOperationException("Failed to compare two elements in the array.", thrown);
            return map;
        }

        void ICallUnderMark.Call(void* state)
#if MOS6502 || INTERRUPTS
        {
            // Share the partition code on small targets. Equal keys
            // still compare by original index, and full sorts still wrap.
            int[] map = Unsafe.AsRef<int[]>(state);
            Partition(map, 0, map.Length - 1);
        }
#else
            => ArraySortHelper.IntrospectiveSort(new Span<int>(Unsafe.AsRef<int[]>(state)), new ByKeys(this));

        private readonly struct ByKeys : ISortComparer<int>
        {
            private readonly EnumerableSorter<TElement> _sorter;
            internal ByKeys(EnumerableSorter<TElement> sorter) => _sorter = sorter;
            public int Compare(int x, int y) => _sorter.CompareAnyKeys(x, y);
        }
#endif
    }

    internal sealed class EnumerableSorter<TElement, TKey> : EnumerableSorter<TElement>
    {
        private readonly Func<TElement, TKey>? _keySelector;
        private readonly IComparer<TKey> _comparer;
        private readonly bool _descending;
        private readonly EnumerableSorter<TElement>? _next;
        [ScopeSafe("a sorter is made for one read of an OrderBy and dropped with it, in the same scope", nameof(ComputeKeys))]
        private TKey[]? _keys;

        internal EnumerableSorter(Func<TElement, TKey>? keySelector, IComparer<TKey> comparer, bool descending, EnumerableSorter<TElement>? next)
        {
            _keySelector = keySelector;
            _comparer = comparer;
            _descending = descending;
            _next = next;
        }

        internal override void ComputeKeys(TElement[] elements)
        {
            if (_keySelector == null)
            {
                _keys = Unsafe.As<TKey[]>(elements);
            }
            else
            {
                var keys = new TKey[elements.Length];
                for (int i = 0; i < keys.Length; i++)
                    keys[i] = _keySelector(elements[i]);
                _keys = keys;
            }
            _next?.ComputeKeys(elements);
        }

        // Equal keys go to the next level, and at the last, by index: stable.
        internal override int CompareAnyKeys(int index1, int index2)
        {
            int c = _comparer.Compare(_keys![index1], _keys[index2]);
            if (c == 0)
                return _next == null ? index1 - index2 : _next.CompareAnyKeys(index1, index2);
            return _descending != (c > 0) ? 1 : -1;
        }
    }

    // First and Last of an OrderBy: the key of the best item so far, kept to
    // compare each next item with, level by level.
    internal abstract class CachingComparer<TElement>
    {
        internal abstract int Compare(TElement element, bool cacheLower);

        internal abstract void SetElement(TElement element);
    }

    internal sealed class CachingComparer<TElement, TKey> : CachingComparer<TElement>
    {
        private readonly Func<TElement, TKey>? _keySelector;
        private readonly IComparer<TKey> _comparer;
        private readonly bool _descending;
        private readonly CachingComparer<TElement>? _child;
        [ScopeSafe("a comparer is made for one First or Last of an OrderBy and dropped with it, in the same scope", nameof(Compare), nameof(SetElement))]
        private TKey? _lastKey;

        internal CachingComparer(Func<TElement, TKey>? keySelector, IComparer<TKey> comparer, bool descending, CachingComparer<TElement>? child)
        {
            _keySelector = keySelector;
            _comparer = comparer;
            _descending = descending;
            _child = child;
        }

        private TKey KeyOf(TElement element) => _keySelector != null ? _keySelector(element) : Unsafe.As<TElement, TKey>(ref element);

        internal override int Compare(TElement element, bool cacheLower)
        {
            TKey newKey = KeyOf(element);
            int c = _descending ? _comparer.Compare(_lastKey, newKey) : _comparer.Compare(newKey, _lastKey);
            if (c == 0 && _child != null)
                return _child.Compare(element, cacheLower);
            if (cacheLower == c < 0)
            {
                _lastKey = newKey;
                _child?.SetElement(element);
            }
            return c;
        }

        internal override void SetElement(TElement element)
        {
            _lastKey = KeyOf(element);
            _child?.SetElement(element);
        }
    }
}
