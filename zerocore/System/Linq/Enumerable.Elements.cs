// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//
// Enumerable's element operators (First, Last, Single, ElementAt), its
// quantifiers (Any, All, Contains, SequenceEqual) and Count.

#nullable enable annotations
using System.Collections;
using System.Collections.Generic;

namespace System.Linq
{
    public static partial class Enumerable
    {
        // ---- First ---------------------------------------------------------

        public static TSource First<TSource>(this IEnumerable<TSource> source)
        {
            TSource? first = TryGetFirst(source, out bool found);
            if (!found) throw Error.NoElements();
            return first!;
        }

        public static TSource First<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            TSource? first = TryGetFirst(source, predicate, out bool found);
            if (!found) throw Error.NoMatch();
            return first!;
        }

        public static TSource? FirstOrDefault<TSource>(this IEnumerable<TSource> source) => TryGetFirst(source, out _);

        public static TSource FirstOrDefault<TSource>(this IEnumerable<TSource> source, TSource defaultValue)
        {
            TSource? first = TryGetFirst(source, out bool found);
            return found ? first! : defaultValue;
        }

        public static TSource? FirstOrDefault<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate) => TryGetFirst(source, predicate, out _);

        public static TSource FirstOrDefault<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate, TSource defaultValue)
        {
            TSource? first = TryGetFirst(source, predicate, out bool found);
            return found ? first! : defaultValue;
        }

        private static TSource? TryGetFirst<TSource>(IEnumerable<TSource> source, out bool found)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (source is OrderedEnumerable<TSource> ordered)
                return ordered.TryGetFirst(out found);
            if (source is OrderedPartition<TSource> partition)
                return partition.TryGetElementAt(0, out found);
            if (source is IList<TSource> list)
            {
                if (list.Count > 0)
                {
                    found = true;
                    return list[0];
                }
            }
            else
            {
                using IEnumerator<TSource> e = source.GetEnumerator();
                if (e.MoveNext())
                {
                    found = true;
                    return e.Current;
                }
            }
            found = false;
            return default;
        }

        private static TSource? TryGetFirst<TSource>(IEnumerable<TSource> source, Func<TSource, bool> predicate, out bool found)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (predicate == null) throw Error.ArgumentNull("predicate");
            foreach (TSource element in source)
            {
                if (predicate(element))
                {
                    found = true;
                    return element!;
                }
            }
            found = false;
            return default;
        }

        // ---- Last ----------------------------------------------------------

        public static TSource Last<TSource>(this IEnumerable<TSource> source)
        {
            TSource? last = TryGetLast(source, out bool found);
            if (!found) throw Error.NoElements();
            return last!;
        }

        public static TSource Last<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            TSource? last = TryGetLast(source, predicate, out bool found);
            if (!found) throw Error.NoMatch();
            return last!;
        }

        public static TSource? LastOrDefault<TSource>(this IEnumerable<TSource> source) => TryGetLast(source, out _);

        public static TSource LastOrDefault<TSource>(this IEnumerable<TSource> source, TSource defaultValue)
        {
            TSource? last = TryGetLast(source, out bool found);
            return found ? last! : defaultValue;
        }

        public static TSource? LastOrDefault<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate) => TryGetLast(source, predicate, out _);

        public static TSource LastOrDefault<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate, TSource defaultValue)
        {
            TSource? last = TryGetLast(source, predicate, out bool found);
            return found ? last! : defaultValue;
        }

        private static TSource? TryGetLast<TSource>(IEnumerable<TSource> source, out bool found)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (source is OrderedEnumerable<TSource> ordered)
                return ordered.TryGetLast(out found);
            if (source is OrderedPartition<TSource> partition)
                return partition.TryGetLast(out found);
            if (source is IList<TSource> list)
            {
                int count = list.Count;
                if (count > 0)
                {
                    found = true;
                    return list[count - 1];
                }
            }
            else
            {
                using IEnumerator<TSource> e = source.GetEnumerator();
                if (e.MoveNext())
                {
                    TSource result;
                    do
                    {
                        result = e.Current;
                    }
                    while (e.MoveNext());
                    found = true;
                    return result;
                }
            }
            found = false;
            return default;
        }

        // A list is searched from its end, as on .NET: the predicate sees the
        // items last to first, and only up to the match.
        private static TSource? TryGetLast<TSource>(IEnumerable<TSource> source, Func<TSource, bool> predicate, out bool found)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (predicate == null) throw Error.ArgumentNull("predicate");
            if (source is OrderedEnumerable<TSource> ordered)
                return ordered.TryGetLast(predicate, out found);
            if (source is IList<TSource> list)
            {
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    TSource element = list[i];
                    if (predicate(element))
                    {
                        found = true;
                        return element!;
                    }
                }
            }
            else
            {
                using IEnumerator<TSource> e = source.GetEnumerator();
                while (e.MoveNext())
                {
                    TSource result = e.Current;
                    if (predicate(result))
                    {
                        while (e.MoveNext())
                        {
                            TSource element = e.Current;
                            if (predicate(element))
                                result = element;
                        }
                        found = true;
                        return result;
                    }
                }
            }
            found = false;
            return default;
        }

        // ---- Single --------------------------------------------------------

        public static TSource Single<TSource>(this IEnumerable<TSource> source)
        {
            TSource? single = TryGetSingle(source, out bool found);
            if (!found) throw Error.NoElements();
            return single!;
        }

        public static TSource Single<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            TSource? single = TryGetSingle(source, predicate, out bool found);
            if (!found) throw Error.NoMatch();
            return single!;
        }

        public static TSource? SingleOrDefault<TSource>(this IEnumerable<TSource> source) => TryGetSingle(source, out _);

        public static TSource SingleOrDefault<TSource>(this IEnumerable<TSource> source, TSource defaultValue)
        {
            TSource? single = TryGetSingle(source, out bool found);
            return found ? single! : defaultValue;
        }

        public static TSource? SingleOrDefault<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate) => TryGetSingle(source, predicate, out _);

        public static TSource SingleOrDefault<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate, TSource defaultValue)
        {
            TSource? single = TryGetSingle(source, predicate, out bool found);
            return found ? single! : defaultValue;
        }

        private static TSource? TryGetSingle<TSource>(IEnumerable<TSource> source, out bool found)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (source is IList<TSource> list)
            {
                switch (list.Count)
                {
                    case 0:
                        found = false;
                        return default;
                    case 1:
                        found = true;
                        return list[0];
                }
            }
            else
            {
                using IEnumerator<TSource> e = source.GetEnumerator();
                if (!e.MoveNext())
                {
                    found = false;
                    return default;
                }
                TSource result = e.Current;
                if (!e.MoveNext())
                {
                    found = true;
                    return result;
                }
            }
            throw Error.MoreThanOneElement();
        }

        private static TSource? TryGetSingle<TSource>(IEnumerable<TSource> source, Func<TSource, bool> predicate, out bool found)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (predicate == null) throw Error.ArgumentNull("predicate");
            using (IEnumerator<TSource> e = source.GetEnumerator())
            {
                while (e.MoveNext())
                {
                    TSource result = e.Current;
                    if (predicate(result))
                    {
                        while (e.MoveNext())
                            if (predicate(e.Current))
                                throw Error.MoreThanOneMatch();
                        found = true;
                        return result;
                    }
                }
            }
            found = false;
            return default;
        }

        // ---- ElementAt -----------------------------------------------------

        public static TSource ElementAt<TSource>(this IEnumerable<TSource> source, int index)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (source is IList<TSource> list)
                return list[index];
            TSource? element = TryGetElementAt(source, index, out bool found);
            if (!found) throw Error.ArgumentOutOfRange("index");
            return element!;
        }

        public static TSource ElementAt<TSource>(this IEnumerable<TSource> source, Index index)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (!index.IsFromEnd)
                return ElementAt(source, index.Value);
            if (TryGetNonEnumeratedCount(source, out int count))
                return ElementAt(source, count - index.Value);
            TSource? element = TryGetElementAtFromEnd(source, index.Value, out bool found);
            if (!found) throw Error.ArgumentOutOfRange("index");
            return element!;
        }

        public static TSource? ElementAtOrDefault<TSource>(this IEnumerable<TSource> source, int index)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (source is IList<TSource> list)
                return (uint)index < (uint)list.Count ? list[index] : default;
            return TryGetElementAt(source, index, out _);
        }

        public static TSource? ElementAtOrDefault<TSource>(this IEnumerable<TSource> source, Index index)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (!index.IsFromEnd)
                return ElementAtOrDefault(source, index.Value);
            if (TryGetNonEnumeratedCount(source, out int count))
                return ElementAtOrDefault(source, count - index.Value);
            return TryGetElementAtFromEnd(source, index.Value, out _);
        }

        private static TSource? TryGetElementAt<TSource>(IEnumerable<TSource> source, int index, out bool found)
        {
            if (index >= 0)
            {
                if (source is OrderedEnumerable<TSource> ordered)
                    return ordered.TryGetElementAt(index, out found);
                if (source is OrderedPartition<TSource> partition)
                    return partition.TryGetElementAt(index, out found);
                using IEnumerator<TSource> e = source.GetEnumerator();
                while (e.MoveNext())
                {
                    if (index == 0)
                    {
                        found = true;
                        return e.Current;
                    }
                    index--;
                }
            }
            found = false;
            return default;
        }

        private static TSource? TryGetElementAtFromEnd<TSource>(IEnumerable<TSource> source, int indexFromEnd, out bool found)
        {
            if (indexFromEnd > 0)
            {
                using IEnumerator<TSource> e = source.GetEnumerator();
                if (e.MoveNext())
                {
                    var queue = new Queue<TSource>();
                    queue.Enqueue(e.Current);
                    while (e.MoveNext())
                    {
                        if (queue.Count == indexFromEnd)
                            queue.Dequeue();
                        queue.Enqueue(e.Current);
                    }
                    if (queue.Count == indexFromEnd)
                    {
                        found = true;
                        return queue.Dequeue();
                    }
                }
            }
            found = false;
            return default;
        }

        // ---- Quantifiers ---------------------------------------------------

        public static bool Any<TSource>(this IEnumerable<TSource> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (source is ICollection<TSource> collection)
                return collection.Count != 0;
            if (source is OrderedPartition<TSource> partition)
            {
                int count = partition.GetCount(onlyIfCheap: true);
                if (count >= 0) return count != 0;
                partition.TryGetElementAt(0, out bool found);
                return found;
            }
            if (source is OrderedEnumerable<TSource> ordered)
            {
                int count = ordered.GetCount(onlyIfCheap: true);
                if (count >= 0)
                    return count != 0;
                ordered.TryGetFirst(out bool found);
                return found;
            }
            if (source is ICollection untyped)
                return untyped.Count != 0;
            using IEnumerator<TSource> e = source.GetEnumerator();
            return e.MoveNext();
        }

        public static bool Any<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (predicate == null) throw Error.ArgumentNull("predicate");
            foreach (TSource element in source)
                if (predicate(element))
                    return true;
            return false;
        }

        public static bool All<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (predicate == null) throw Error.ArgumentNull("predicate");
            foreach (TSource element in source)
                if (!predicate(element))
                    return false;
            return true;
        }

        public static bool Contains<TSource>(this IEnumerable<TSource> source, TSource value)
        {
            if (source is OrderedEnumerable<TSource> ordered)
                return Contains(ordered.Source, value);
            if (source is ICollection<TSource> collection)
                return collection.Contains(value);
            return Contains(source, value, null);
        }

        public static bool Contains<TSource>(this IEnumerable<TSource> source, TSource value, IEqualityComparer<TSource>? comparer)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (comparer == null)
            {
                foreach (TSource element in source)
                    if (EqualityComparer<TSource>.Default.Equals(element, value))
                        return true;
            }
            else
            {
                foreach (TSource element in source)
                    if (comparer.Equals(element, value))
                        return true;
            }
            return false;
        }

        public static bool SequenceEqual<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second) => SequenceEqual(first, second, null);

        public static bool SequenceEqual<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource>? comparer)
        {
            if (first == null) throw Error.ArgumentNull("first");
            if (second == null) throw Error.ArgumentNull("second");
            comparer ??= EqualityComparer<TSource>.Default;
            if (first is ICollection<TSource> c1 && second is ICollection<TSource> c2)
            {
                if (c1.Count != c2.Count)
                    return false;
                if (c1 is IList<TSource> l1 && c2 is IList<TSource> l2)
                {
                    int count = c1.Count;
                    for (int i = 0; i < count; i++)
                        if (!comparer.Equals(l1[i], l2[i]))
                            return false;
                    return true;
                }
            }
            using IEnumerator<TSource> e1 = first.GetEnumerator();
            using IEnumerator<TSource> e2 = second.GetEnumerator();
            while (e1.MoveNext())
                if (!(e2.MoveNext() && comparer.Equals(e1.Current, e2.Current)))
                    return false;
            return !e2.MoveNext();
        }

        // ---- Count ---------------------------------------------------------

        public static int Count<TSource>(this IEnumerable<TSource> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (source is ICollection<TSource> collection)
                return collection.Count;
            if (source is OrderedEnumerable<TSource> ordered)
                return ordered.GetCount(onlyIfCheap: false);
            if (source is OrderedPartition<TSource> partition)
                return partition.GetCount(onlyIfCheap: false);
            if (source is ICollection untyped)
                return untyped.Count;
            int count = 0;
            using IEnumerator<TSource> e = source.GetEnumerator();
            checked
            {
                while (e.MoveNext())
                    count++;
            }
            return count;
        }

        public static int Count<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (predicate == null) throw Error.ArgumentNull("predicate");
            int count = 0;
            foreach (TSource element in source)
                checked
                {
                    if (predicate(element))
                        count++;
                }
            return count;
        }

        public static long LongCount<TSource>(this IEnumerable<TSource> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            long count = 0;
            using IEnumerator<TSource> e = source.GetEnumerator();
            checked
            {
                while (e.MoveNext())
                    count++;
            }
            return count;
        }

        public static long LongCount<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (predicate == null) throw Error.ArgumentNull("predicate");
            long count = 0;
            foreach (TSource element in source)
                checked
                {
                    if (predicate(element))
                        count++;
                }
            return count;
        }
    }
}
