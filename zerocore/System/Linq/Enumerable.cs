// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//
// LINQ to Objects: .NET 11's System.Linq.Enumerable, so code written for .NET
// with `using System.Linq;` builds in zero mode and gives the same answers.
//
// Like other ordinary .NET code it allocates: an iterator per operator, a
// closure per capturing lambda, and the buffers OrderBy, GroupBy, Distinct
// and the rest keep. Those go to the heap, or to an arena inside one of
// its object scopes (lib/Arena.cs). lib/Seq.cs's AsQuery() is the route
// that allocates nothing.
//
// The operators follow .NET's (dotnet/runtime, src/libraries/System.Linq),
// written as plain iterators rather than .NET's iterator classes, keeping
// what a program can see: the results and their order, the exceptions and
// their messages, deferred execution, and how often a lambda runs and in
// what order, where .NET's shortcuts change that for the source itself (an
// ICollection<T>'s Count, an IList<T>'s indexer) or for OrderBy (First and
// Last don't sort, Count doesn't run the key selector). .NET's shortcuts
// through one operator into the next (Select over a list answering
// ElementAt with one call of the selector) aren't taken: there the
// selector may run more often than on .NET.
//
// Nothing here has a static field: a program that doesn't use LINQ gets
// none of it.

#nullable enable annotations
using System.Collections;
using System.Collections.Generic;

namespace System.Linq
{
    public static partial class Enumerable
    {
        // ---- Filtering and projection --------------------------------------

        public static IEnumerable<TSource> Where<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (predicate == null) throw Error.ArgumentNull("predicate");
            return WhereIterator(source, predicate);
        }

        private static IEnumerable<TSource> WhereIterator<TSource>(IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            foreach (TSource element in source)
                if (predicate(element))
                    yield return element;
        }

        public static IEnumerable<TSource> Where<TSource>(this IEnumerable<TSource> source, Func<TSource, int, bool> predicate)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (predicate == null) throw Error.ArgumentNull("predicate");
            return WhereIterator(source, predicate);
        }

        private static IEnumerable<TSource> WhereIterator<TSource>(IEnumerable<TSource> source, Func<TSource, int, bool> predicate)
        {
            int index = -1;
            foreach (TSource element in source)
            {
                checked { index++; }
                if (predicate(element, index))
                    yield return element;
            }
        }

        public static IEnumerable<TResult> Select<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, TResult> selector)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (selector == null) throw Error.ArgumentNull("selector");
            return SelectIterator(source, selector);
        }

        private static IEnumerable<TResult> SelectIterator<TSource, TResult>(IEnumerable<TSource> source, Func<TSource, TResult> selector)
        {
            foreach (TSource element in source)
                yield return selector(element);
        }

        public static IEnumerable<TResult> Select<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, int, TResult> selector)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (selector == null) throw Error.ArgumentNull("selector");
            return SelectIterator(source, selector);
        }

        private static IEnumerable<TResult> SelectIterator<TSource, TResult>(IEnumerable<TSource> source, Func<TSource, int, TResult> selector)
        {
            int index = -1;
            foreach (TSource element in source)
            {
                checked { index++; }
                yield return selector(element, index);
            }
        }

        public static IEnumerable<TResult> SelectMany<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, IEnumerable<TResult>> selector)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (selector == null) throw Error.ArgumentNull("selector");
            return SelectManyIterator(source, selector);
        }

        private static IEnumerable<TResult> SelectManyIterator<TSource, TResult>(IEnumerable<TSource> source, Func<TSource, IEnumerable<TResult>> selector)
        {
            foreach (TSource element in source)
                foreach (TResult subElement in selector(element))
                    yield return subElement;
        }

        public static IEnumerable<TResult> SelectMany<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, int, IEnumerable<TResult>> selector)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (selector == null) throw Error.ArgumentNull("selector");
            return SelectManyIterator(source, selector);
        }

        private static IEnumerable<TResult> SelectManyIterator<TSource, TResult>(IEnumerable<TSource> source, Func<TSource, int, IEnumerable<TResult>> selector)
        {
            int index = -1;
            foreach (TSource element in source)
            {
                checked { index++; }
                foreach (TResult subElement in selector(element, index))
                    yield return subElement;
            }
        }

        public static IEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(this IEnumerable<TSource> source, Func<TSource, IEnumerable<TCollection>> collectionSelector, Func<TSource, TCollection, TResult> resultSelector)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (collectionSelector == null) throw Error.ArgumentNull("collectionSelector");
            if (resultSelector == null) throw Error.ArgumentNull("resultSelector");
            return SelectManyIterator(source, collectionSelector, resultSelector);
        }

        private static IEnumerable<TResult> SelectManyIterator<TSource, TCollection, TResult>(IEnumerable<TSource> source, Func<TSource, IEnumerable<TCollection>> collectionSelector, Func<TSource, TCollection, TResult> resultSelector)
        {
            foreach (TSource element in source)
                foreach (TCollection subElement in collectionSelector(element))
                    yield return resultSelector(element, subElement);
        }

        public static IEnumerable<TResult> SelectMany<TSource, TCollection, TResult>(this IEnumerable<TSource> source, Func<TSource, int, IEnumerable<TCollection>> collectionSelector, Func<TSource, TCollection, TResult> resultSelector)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (collectionSelector == null) throw Error.ArgumentNull("collectionSelector");
            if (resultSelector == null) throw Error.ArgumentNull("resultSelector");
            return SelectManyIterator(source, collectionSelector, resultSelector);
        }

        private static IEnumerable<TResult> SelectManyIterator<TSource, TCollection, TResult>(IEnumerable<TSource> source, Func<TSource, int, IEnumerable<TCollection>> collectionSelector, Func<TSource, TCollection, TResult> resultSelector)
        {
            int index = -1;
            foreach (TSource element in source)
            {
                checked { index++; }
                foreach (TCollection subElement in collectionSelector(element, index))
                    yield return resultSelector(element, subElement);
            }
        }

        public static IEnumerable<TResult> Cast<TResult>(this IEnumerable source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            // `source is IEnumerable<TResult>` would need generic variance (a
            // List<object> tested as an IEnumerable<string>), which zero mode
            // stops for; a source that is one without variance is returned
            // itself, as .NET does, and the rest cast element by element.
            unsafe
            {
                if (System.Runtime.TypeCast.Implements(source.m_pEEType, Internal.Runtime.MethodTable.Of<IEnumerable<TResult>>()))
                    return (IEnumerable<TResult>)source;
            }
            return CastIterator<TResult>(source);
        }

        private static IEnumerable<TResult> CastIterator<TResult>(IEnumerable source)
        {
            foreach (object? obj in source)
                yield return (TResult)obj!;
        }

        public static IEnumerable<TResult> OfType<TResult>(this IEnumerable source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            return OfTypeIterator<TResult>(source);
        }

        private static IEnumerable<TResult> OfTypeIterator<TResult>(IEnumerable source)
        {
            foreach (object? obj in source)
                if (obj is TResult result)
                    yield return result;
        }

        public static IEnumerable<TSource> AsEnumerable<TSource>(this IEnumerable<TSource> source) => source;

        public static IEnumerable<(int Index, TSource Item)> Index<TSource>(this IEnumerable<TSource> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            return IndexIterator(source);
        }

        private static IEnumerable<(int Index, TSource Item)> IndexIterator<TSource>(IEnumerable<TSource> source)
        {
            int index = -1;
            foreach (TSource element in source)
            {
                checked { index++; }
                yield return (index, element);
            }
        }

        // ---- Partitioning --------------------------------------------------

        public static IEnumerable<TSource> Take<TSource>(this IEnumerable<TSource> source, int count)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (count <= 0) return [];
            return OrderedPartition<TSource>.Slice(source, 0, count - 1) ?? TakeIterator(source, count);
        }

        private static IEnumerable<TSource> TakeIterator<TSource>(IEnumerable<TSource> source, int count)
        {
            foreach (TSource element in source)
            {
                yield return element;
                if (--count == 0)
                    break;
            }
        }

        public static IEnumerable<TSource> Take<TSource>(this IEnumerable<TSource> source, Range range)
        {
            if (source == null) throw Error.ArgumentNull("source");
            Index start = range.Start, end = range.End;
            int startIndex = start.Value, endIndex = end.Value;
            if (start.IsFromEnd)
            {
                if (startIndex == 0 || (end.IsFromEnd && endIndex >= startIndex))
                    return [];
            }
            else if (!end.IsFromEnd)
            {
                return startIndex >= endIndex ? [] : TakeRangeIterator(source, startIndex, endIndex);
            }
            return TakeRangeFromEndIterator(source, start.IsFromEnd, startIndex, end.IsFromEnd, endIndex);
        }

        private static IEnumerable<TSource> TakeRangeIterator<TSource>(IEnumerable<TSource> source, int startIndex, int endIndex)
            => OrderedPartition<TSource>.Slice(source, startIndex, endIndex - 1) ?? TakeUnorderedRangeIterator(source, startIndex, endIndex);

        private static IEnumerable<TSource> TakeUnorderedRangeIterator<TSource>(IEnumerable<TSource> source, int startIndex, int endIndex)
        {
            using IEnumerator<TSource> e = source.GetEnumerator();
            int index = 0;
            while (index < startIndex && e.MoveNext())
                index++;
            if (index < startIndex)
                yield break;
            while (index < endIndex && e.MoveNext())
            {
                yield return e.Current;
                index++;
            }
        }

        private static IEnumerable<TSource> TakeRangeFromEndIterator<TSource>(IEnumerable<TSource> source, bool isStartIndexFromEnd, int startIndex, bool isEndIndexFromEnd, int endIndex)
        {
            int count;
            if (TryGetNonEnumeratedCount(source, out count))
            {
                startIndex = Math.Max(0, isStartIndexFromEnd ? count - startIndex : startIndex);
                endIndex = Math.Min(count, isEndIndexFromEnd ? count - endIndex : endIndex);
                if (startIndex < endIndex)
                    foreach (TSource element in TakeRangeIterator(source, startIndex, endIndex))
                        yield return element;
                yield break;
            }

            Queue<TSource> queue;
            if (isStartIndexFromEnd)
            {
                // As TakeLast: the source is let go before the first item is given.
                using (IEnumerator<TSource> e = source.GetEnumerator())
                {
                    if (!e.MoveNext())
                        yield break;
                    queue = new Queue<TSource>();
                    queue.Enqueue(e.Current);
                    count = 1;
                    while (e.MoveNext())
                    {
                        if (count < startIndex)
                        {
                            queue.Enqueue(e.Current);
                            count++;
                        }
                        else
                        {
                            do
                            {
                                queue.Dequeue();
                                queue.Enqueue(e.Current);
                                checked { count++; }
                            }
                            while (e.MoveNext());
                            break;
                        }
                    }
                }
                startIndex = Math.Max(0, count - startIndex);
                endIndex = Math.Min(count, isEndIndexFromEnd ? count - endIndex : endIndex);
                for (int i = startIndex; i < endIndex; i++)
                    yield return queue.Dequeue();
            }
            else
            {
                // As SkipLast: the source is let go at the end.
                using IEnumerator<TSource> e = source.GetEnumerator();
                count = 0;
                while (count < startIndex && e.MoveNext())
                    count++;
                if (count == startIndex)
                {
                    queue = new Queue<TSource>();
                    while (e.MoveNext())
                    {
                        if (queue.Count == endIndex)
                        {
                            do
                            {
                                queue.Enqueue(e.Current);
                                yield return queue.Dequeue();
                            }
                            while (e.MoveNext());
                            break;
                        }
                        queue.Enqueue(e.Current);
                    }
                }
            }
        }

        public static IEnumerable<TSource> Skip<TSource>(this IEnumerable<TSource> source, int count)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (count <= 0 && (source is OrderedEnumerable<TSource> || source is OrderedPartition<TSource>))
                return source;
            return OrderedPartition<TSource>.Slice(source, count, int.MaxValue) ?? SkipIterator(source, count);
        }

        private static IEnumerable<TSource> SkipIterator<TSource>(IEnumerable<TSource> source, int count)
        {
            using IEnumerator<TSource> e = source.GetEnumerator();
            while (count > 0 && e.MoveNext())
                count--;
            if (count <= 0)
                while (e.MoveNext())
                    yield return e.Current;
        }

        public static IEnumerable<TSource> TakeWhile<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (predicate == null) throw Error.ArgumentNull("predicate");
            return TakeWhileIterator(source, predicate);
        }

        private static IEnumerable<TSource> TakeWhileIterator<TSource>(IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            foreach (TSource element in source)
            {
                if (!predicate(element))
                    break;
                yield return element;
            }
        }

        public static IEnumerable<TSource> TakeWhile<TSource>(this IEnumerable<TSource> source, Func<TSource, int, bool> predicate)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (predicate == null) throw Error.ArgumentNull("predicate");
            return TakeWhileIterator(source, predicate);
        }

        private static IEnumerable<TSource> TakeWhileIterator<TSource>(IEnumerable<TSource> source, Func<TSource, int, bool> predicate)
        {
            int index = -1;
            foreach (TSource element in source)
            {
                checked { index++; }
                if (!predicate(element, index))
                    break;
                yield return element;
            }
        }

        public static IEnumerable<TSource> SkipWhile<TSource>(this IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (predicate == null) throw Error.ArgumentNull("predicate");
            return SkipWhileIterator(source, predicate);
        }

        private static IEnumerable<TSource> SkipWhileIterator<TSource>(IEnumerable<TSource> source, Func<TSource, bool> predicate)
        {
            using IEnumerator<TSource> e = source.GetEnumerator();
            while (e.MoveNext())
            {
                TSource element = e.Current;
                if (!predicate(element))
                {
                    yield return element;
                    while (e.MoveNext())
                        yield return e.Current;
                    yield break;
                }
            }
        }

        public static IEnumerable<TSource> SkipWhile<TSource>(this IEnumerable<TSource> source, Func<TSource, int, bool> predicate)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (predicate == null) throw Error.ArgumentNull("predicate");
            return SkipWhileIterator(source, predicate);
        }

        private static IEnumerable<TSource> SkipWhileIterator<TSource>(IEnumerable<TSource> source, Func<TSource, int, bool> predicate)
        {
            using IEnumerator<TSource> e = source.GetEnumerator();
            int index = -1;
            while (e.MoveNext())
            {
                checked { index++; }
                TSource element = e.Current;
                if (!predicate(element, index))
                {
                    yield return element;
                    while (e.MoveNext())
                        yield return e.Current;
                    yield break;
                }
            }
        }

        public static IEnumerable<TSource> TakeLast<TSource>(this IEnumerable<TSource> source, int count)
        {
            if (source == null) throw Error.ArgumentNull("source");
            return count <= 0 ? [] : TakeLastIterator(source, count);
        }

        private static IEnumerable<TSource> TakeLastIterator<TSource>(IEnumerable<TSource> source, int count)
        {
            Queue<TSource> queue;
            using (IEnumerator<TSource> e = source.GetEnumerator())
            {
                if (!e.MoveNext())
                    yield break;
                queue = new Queue<TSource>();
                queue.Enqueue(e.Current);
                while (e.MoveNext())
                {
                    if (queue.Count < count)
                    {
                        queue.Enqueue(e.Current);
                    }
                    else
                    {
                        do
                        {
                            queue.Dequeue();
                            queue.Enqueue(e.Current);
                        }
                        while (e.MoveNext());
                        break;
                    }
                }
            }
            do
            {
                yield return queue.Dequeue();
            }
            while (queue.Count > 0);
        }

        public static IEnumerable<TSource> SkipLast<TSource>(this IEnumerable<TSource> source, int count)
        {
            if (source == null) throw Error.ArgumentNull("source");
            return count <= 0 ? SkipIterator(source, 0) : SkipLastIterator(source, count);
        }

        private static IEnumerable<TSource> SkipLastIterator<TSource>(IEnumerable<TSource> source, int count)
        {
            var queue = new Queue<TSource>();
            using IEnumerator<TSource> e = source.GetEnumerator();
            while (e.MoveNext())
            {
                if (queue.Count == count)
                {
                    do
                    {
                        yield return queue.Dequeue();
                        queue.Enqueue(e.Current);
                    }
                    while (e.MoveNext());
                    break;
                }
                queue.Enqueue(e.Current);
            }
        }

        public static IEnumerable<TSource[]> Chunk<TSource>(this IEnumerable<TSource> source, int size)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (size < 1) throw Error.ArgumentOutOfRange("size");
            return ChunkIterator(source, size);
        }

        private static IEnumerable<TSource[]> ChunkIterator<TSource>(IEnumerable<TSource> source, int size)
        {
            using IEnumerator<TSource> e = source.GetEnumerator();
            if (!e.MoveNext())
                yield break;
            int i;
            do
            {
                TSource[] chunk = new TSource[Math.Min(size, 4)];
                chunk[0] = e.Current;
                for (i = 1; i < size && e.MoveNext(); i++)
                {
                    if (i == chunk.Length)
                        chunk = Resize(chunk, (int)Math.Min((uint)size, 2 * (uint)chunk.Length));
                    chunk[i] = e.Current;
                }
                if (i != chunk.Length)
                    chunk = Resize(chunk, i);
                yield return chunk;
            }
            while (i >= size && e.MoveNext());
        }

        // ---- Concatenation, set operations ---------------------------------

        public static IEnumerable<TSource> Concat<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second)
        {
            if (first == null) throw Error.ArgumentNull("first");
            if (second == null) throw Error.ArgumentNull("second");
            return ConcatIterator(first, second);
        }

        private static IEnumerable<TSource> ConcatIterator<TSource>(IEnumerable<TSource> first, IEnumerable<TSource> second)
        {
            foreach (TSource element in first)
                yield return element;
            foreach (TSource element in second)
                yield return element;
        }

        public static IEnumerable<TSource> Append<TSource>(this IEnumerable<TSource> source, TSource element)
        {
            if (source == null) throw Error.ArgumentNull("source");
            return AppendIterator(source, element);
        }

        private static IEnumerable<TSource> AppendIterator<TSource>(IEnumerable<TSource> source, TSource element)
        {
            foreach (TSource item in source)
                yield return item;
            yield return element;
        }

        public static IEnumerable<TSource> Prepend<TSource>(this IEnumerable<TSource> source, TSource element)
        {
            if (source == null) throw Error.ArgumentNull("source");
            return PrependIterator(source, element);
        }

        private static IEnumerable<TSource> PrependIterator<TSource>(IEnumerable<TSource> source, TSource element)
        {
            yield return element;
            foreach (TSource item in source)
                yield return item;
        }

        public static IEnumerable<TSource?> DefaultIfEmpty<TSource>(this IEnumerable<TSource> source) => DefaultIfEmpty(source, default(TSource));

        public static IEnumerable<TSource> DefaultIfEmpty<TSource>(this IEnumerable<TSource> source, TSource defaultValue)
        {
            if (source == null) throw Error.ArgumentNull("source");
            return DefaultIfEmptyIterator(source, defaultValue);
        }

        private static IEnumerable<TSource> DefaultIfEmptyIterator<TSource>(IEnumerable<TSource> source, TSource defaultValue)
        {
            using IEnumerator<TSource> e = source.GetEnumerator();
            if (e.MoveNext())
            {
                do
                {
                    yield return e.Current;
                }
                while (e.MoveNext());
            }
            else
            {
                yield return defaultValue;
            }
        }

        public static IEnumerable<TSource> Distinct<TSource>(this IEnumerable<TSource> source) => Distinct(source, null);

        public static IEnumerable<TSource> Distinct<TSource>(this IEnumerable<TSource> source, IEqualityComparer<TSource>? comparer)
        {
            if (source == null) throw Error.ArgumentNull("source");
            return DistinctIterator(source, comparer);
        }

        private static IEnumerable<TSource> DistinctIterator<TSource>(IEnumerable<TSource> source, IEqualityComparer<TSource>? comparer)
        {
            using IEnumerator<TSource> e = source.GetEnumerator();
            if (!e.MoveNext())
                yield break;
            var set = new HashSet<TSource>(DefaultSetCapacity, comparer);
            do
            {
                TSource element = e.Current;
                if (set.Add(element))
                    yield return element;
            }
            while (e.MoveNext());
        }

        public static IEnumerable<TSource> DistinctBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) => DistinctBy(source, keySelector, null);

        public static IEnumerable<TSource> DistinctBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? comparer)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (keySelector == null) throw Error.ArgumentNull("keySelector");
            return DistinctByIterator(source, keySelector, comparer);
        }

        private static IEnumerable<TSource> DistinctByIterator<TSource, TKey>(IEnumerable<TSource> source, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? comparer)
        {
            using IEnumerator<TSource> e = source.GetEnumerator();
            if (!e.MoveNext())
                yield break;
            var set = new HashSet<TKey>(DefaultSetCapacity, comparer);
            do
            {
                TSource element = e.Current;
                if (set.Add(keySelector(element)))
                    yield return element;
            }
            while (e.MoveNext());
        }

        public static IEnumerable<TSource> Union<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second) => Union(first, second, null);

        public static IEnumerable<TSource> Union<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource>? comparer)
        {
            if (first == null) throw Error.ArgumentNull("first");
            if (second == null) throw Error.ArgumentNull("second");
            return UnionIterator(first, second, comparer);
        }

        private static IEnumerable<TSource> UnionIterator<TSource>(IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource>? comparer)
        {
            var set = new HashSet<TSource>(DefaultSetCapacity, comparer);
            foreach (TSource element in first)
                if (set.Add(element))
                    yield return element;
            foreach (TSource element in second)
                if (set.Add(element))
                    yield return element;
        }

        public static IEnumerable<TSource> UnionBy<TSource, TKey>(this IEnumerable<TSource> first, IEnumerable<TSource> second, Func<TSource, TKey> keySelector) => UnionBy(first, second, keySelector, null);

        public static IEnumerable<TSource> UnionBy<TSource, TKey>(this IEnumerable<TSource> first, IEnumerable<TSource> second, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? comparer)
        {
            if (first == null) throw Error.ArgumentNull("first");
            if (second == null) throw Error.ArgumentNull("second");
            if (keySelector == null) throw Error.ArgumentNull("keySelector");
            return UnionByIterator(first, second, keySelector, comparer);
        }

        private static IEnumerable<TSource> UnionByIterator<TSource, TKey>(IEnumerable<TSource> first, IEnumerable<TSource> second, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? comparer)
        {
            var set = new HashSet<TKey>(DefaultSetCapacity, comparer);
            foreach (TSource element in first)
                if (set.Add(keySelector(element)))
                    yield return element;
            foreach (TSource element in second)
                if (set.Add(keySelector(element)))
                    yield return element;
        }

        public static IEnumerable<TSource> Intersect<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second) => Intersect(first, second, null);

        public static IEnumerable<TSource> Intersect<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource>? comparer)
        {
            if (first == null) throw Error.ArgumentNull("first");
            if (second == null) throw Error.ArgumentNull("second");
            return IntersectIterator(first, second, comparer);
        }

        private static IEnumerable<TSource> IntersectIterator<TSource>(IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource>? comparer)
        {
            var set = new HashSet<TSource>(second, comparer);
            foreach (TSource element in first)
                if (set.Remove(element))
                    yield return element;
        }

        public static IEnumerable<TSource> IntersectBy<TSource, TKey>(this IEnumerable<TSource> first, IEnumerable<TKey> second, Func<TSource, TKey> keySelector) => IntersectBy(first, second, keySelector, null);

        public static IEnumerable<TSource> IntersectBy<TSource, TKey>(this IEnumerable<TSource> first, IEnumerable<TKey> second, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? comparer)
        {
            if (first == null) throw Error.ArgumentNull("first");
            if (second == null) throw Error.ArgumentNull("second");
            if (keySelector == null) throw Error.ArgumentNull("keySelector");
            return IntersectByIterator(first, second, keySelector, comparer);
        }

        private static IEnumerable<TSource> IntersectByIterator<TSource, TKey>(IEnumerable<TSource> first, IEnumerable<TKey> second, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? comparer)
        {
            var set = new HashSet<TKey>(second, comparer);
            foreach (TSource element in first)
                if (set.Remove(keySelector(element)))
                    yield return element;
        }

        public static IEnumerable<TSource> Except<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second) => Except(first, second, null);

        public static IEnumerable<TSource> Except<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource>? comparer)
        {
            if (first == null) throw Error.ArgumentNull("first");
            if (second == null) throw Error.ArgumentNull("second");
            return ExceptIterator(first, second, comparer);
        }

        private static IEnumerable<TSource> ExceptIterator<TSource>(IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource>? comparer)
        {
            var set = new HashSet<TSource>(second, comparer);
            foreach (TSource element in first)
                if (set.Add(element))
                    yield return element;
        }

        public static IEnumerable<TSource> ExceptBy<TSource, TKey>(this IEnumerable<TSource> first, IEnumerable<TKey> second, Func<TSource, TKey> keySelector) => ExceptBy(first, second, keySelector, null);

        public static IEnumerable<TSource> ExceptBy<TSource, TKey>(this IEnumerable<TSource> first, IEnumerable<TKey> second, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? comparer)
        {
            if (first == null) throw Error.ArgumentNull("first");
            if (second == null) throw Error.ArgumentNull("second");
            if (keySelector == null) throw Error.ArgumentNull("keySelector");
            return ExceptByIterator(first, second, keySelector, comparer);
        }

        private static IEnumerable<TSource> ExceptByIterator<TSource, TKey>(IEnumerable<TSource> first, IEnumerable<TKey> second, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? comparer)
        {
            var set = new HashSet<TKey>(second, comparer);
            foreach (TSource element in first)
                if (set.Add(keySelector(element)))
                    yield return element;
        }

        // ---- Zip, Reverse --------------------------------------------------

        public static IEnumerable<TResult> Zip<TFirst, TSecond, TResult>(this IEnumerable<TFirst> first, IEnumerable<TSecond> second, Func<TFirst, TSecond, TResult> resultSelector)
        {
            if (first == null) throw Error.ArgumentNull("first");
            if (second == null) throw Error.ArgumentNull("second");
            if (resultSelector == null) throw Error.ArgumentNull("resultSelector");
            return ZipIterator(first, second, resultSelector);
        }

        private static IEnumerable<TResult> ZipIterator<TFirst, TSecond, TResult>(IEnumerable<TFirst> first, IEnumerable<TSecond> second, Func<TFirst, TSecond, TResult> resultSelector)
        {
            using IEnumerator<TFirst> e1 = first.GetEnumerator();
            using IEnumerator<TSecond> e2 = second.GetEnumerator();
            while (e1.MoveNext() && e2.MoveNext())
                yield return resultSelector(e1.Current, e2.Current);
        }

        public static IEnumerable<(TFirst First, TSecond Second)> Zip<TFirst, TSecond>(this IEnumerable<TFirst> first, IEnumerable<TSecond> second)
        {
            if (first == null) throw Error.ArgumentNull("first");
            if (second == null) throw Error.ArgumentNull("second");
            return ZipIterator(first, second);
        }

        private static IEnumerable<(TFirst First, TSecond Second)> ZipIterator<TFirst, TSecond>(IEnumerable<TFirst> first, IEnumerable<TSecond> second)
        {
            using IEnumerator<TFirst> e1 = first.GetEnumerator();
            using IEnumerator<TSecond> e2 = second.GetEnumerator();
            while (e1.MoveNext() && e2.MoveNext())
                yield return (e1.Current, e2.Current);
        }

        public static IEnumerable<(TFirst First, TSecond Second, TThird Third)> Zip<TFirst, TSecond, TThird>(this IEnumerable<TFirst> first, IEnumerable<TSecond> second, IEnumerable<TThird> third)
        {
            if (first == null) throw Error.ArgumentNull("first");
            if (second == null) throw Error.ArgumentNull("second");
            if (third == null) throw Error.ArgumentNull("third");
            return ZipIterator(first, second, third);
        }

        private static IEnumerable<(TFirst First, TSecond Second, TThird Third)> ZipIterator<TFirst, TSecond, TThird>(IEnumerable<TFirst> first, IEnumerable<TSecond> second, IEnumerable<TThird> third)
        {
            using IEnumerator<TFirst> e1 = first.GetEnumerator();
            using IEnumerator<TSecond> e2 = second.GetEnumerator();
            using IEnumerator<TThird> e3 = third.GetEnumerator();
            while (e1.MoveNext() && e2.MoveNext() && e3.MoveNext())
                yield return (e1.Current, e2.Current, e3.Current);
        }

        public static IEnumerable<TSource> Reverse<TSource>(this IEnumerable<TSource> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            return ReverseIterator(source);
        }

        // .NET 10's: without it, C# 14 binds array.Reverse() to
        // MemoryExtensions.Reverse(Span<T>), which reverses the array in place.
        public static IEnumerable<TSource> Reverse<TSource>(this TSource[] array)
        {
            if (array == null) throw Error.ArgumentNull("source");
            return array.Length == 0 ? [] : ReverseIterator(array);
        }

        private static IEnumerable<TSource> ReverseIterator<TSource>(IEnumerable<TSource> source)
        {
            TSource[] buffer = ToArray(source);
            for (int i = buffer.Length - 1; i >= 0; i--)
                yield return buffer[i];
        }

        // ---- Generation ----------------------------------------------------

        public static IEnumerable<TResult> Empty<TResult>() => Array.Empty<TResult>();

        public static IEnumerable<int> Range(int start, int count)
        {
            long max = (long)start + count - 1;
            if (count < 0 || max > int.MaxValue)
                throw Error.ArgumentOutOfRange("count");
            return count == 0 ? [] : RangeIterator(start, count);
        }

        private static IEnumerable<int> RangeIterator(int start, int count)
        {
            for (int i = 0; i < count; i++)
                yield return start + i;
        }

        public static IEnumerable<TResult> Repeat<TResult>(TResult element, int count)
        {
            if (count < 0)
                throw Error.ArgumentOutOfRange("count");
            return count == 0 ? [] : RepeatIterator(element, count);
        }

        private static IEnumerable<TResult> RepeatIterator<TResult>(TResult element, int count)
        {
            for (int i = 0; i < count; i++)
                yield return element;
        }

        // ---- Conversion ----------------------------------------------------

        public static TSource[] ToArray<TSource>(this IEnumerable<TSource> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (source is ICollection<TSource> collection)
            {
                int count = collection.Count;
                if (count == 0)
                    return [];
                var array = new TSource[count];
                collection.CopyTo(array, 0);
                return array;
            }
            TSource[] buffer = [];
            int length = 0;
            foreach (TSource item in source)
            {
                if (length == buffer.Length)
                    buffer = Resize(buffer, length == 0 ? 4 : checked(length * 2));
                buffer[length++] = item;
            }
            return length == buffer.Length ? buffer : Resize(buffer, length);
        }

        public static List<TSource> ToList<TSource>(this IEnumerable<TSource> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            return new List<TSource>(source);
        }

        public static HashSet<TSource> ToHashSet<TSource>(this IEnumerable<TSource> source) => ToHashSet(source, null);

        public static HashSet<TSource> ToHashSet<TSource>(this IEnumerable<TSource> source, IEqualityComparer<TSource>? comparer)
        {
            if (source == null) throw Error.ArgumentNull("source");
            return new HashSet<TSource>(source, comparer);
        }

        public static Dictionary<TKey, TSource> ToDictionary<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) where TKey : notnull
            => ToDictionary(source, keySelector, (IEqualityComparer<TKey>?)null);

        public static Dictionary<TKey, TSource> ToDictionary<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? comparer) where TKey : notnull
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (keySelector == null) throw Error.ArgumentNull("keySelector");
            var d = new Dictionary<TKey, TSource>(source is ICollection<TSource> collection ? collection.Count : 0, comparer);
            foreach (TSource element in source)
                d.Add(keySelector(element), element);
            return d;
        }

        public static Dictionary<TKey, TElement> ToDictionary<TSource, TKey, TElement>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, Func<TSource, TElement> elementSelector) where TKey : notnull
            => ToDictionary(source, keySelector, elementSelector, null);

        public static Dictionary<TKey, TElement> ToDictionary<TSource, TKey, TElement>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, Func<TSource, TElement> elementSelector, IEqualityComparer<TKey>? comparer) where TKey : notnull
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (keySelector == null) throw Error.ArgumentNull("keySelector");
            if (elementSelector == null) throw Error.ArgumentNull("elementSelector");
            var d = new Dictionary<TKey, TElement>(source is ICollection<TSource> collection ? collection.Count : 0, comparer);
            foreach (TSource element in source)
                d.Add(keySelector(element), elementSelector(element));
            return d;
        }

        public static Dictionary<TKey, TValue> ToDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source) where TKey : notnull
            => ToDictionary(source, null);

        public static Dictionary<TKey, TValue> ToDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> source, IEqualityComparer<TKey>? comparer) where TKey : notnull
        {
            if (source == null) throw Error.ArgumentNull("source");
            return new Dictionary<TKey, TValue>(source, comparer);
        }

        public static Dictionary<TKey, TValue> ToDictionary<TKey, TValue>(this IEnumerable<(TKey Key, TValue Value)> source) where TKey : notnull
            => ToDictionary(source, null);

        public static Dictionary<TKey, TValue> ToDictionary<TKey, TValue>(this IEnumerable<(TKey Key, TValue Value)> source, IEqualityComparer<TKey>? comparer) where TKey : notnull
        {
            if (source == null) throw Error.ArgumentNull("source");
            var d = new Dictionary<TKey, TValue>(source is ICollection<(TKey, TValue)> collection ? collection.Count : 0, comparer);
            foreach ((TKey key, TValue value) in source)
                d.Add(key, value);
            return d;
        }

        public static bool TryGetNonEnumeratedCount<TSource>(this IEnumerable<TSource> source, out int count)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (source is ICollection<TSource> collection)
            {
                count = collection.Count;
                return true;
            }
            if (source is OrderedPartition<TSource> partition)
            {
                count = partition.GetCount(onlyIfCheap: true);
                if (count >= 0) return true;
                count = 0;
                return false;
            }
            if (source is OrderedEnumerable<TSource> ordered)
            {
                // -1 when only enumerating would tell: .NET's count is 0 then.
                count = ordered.GetCount(onlyIfCheap: true);
                if (count >= 0)
                    return true;
                count = 0;
                return false;
            }
            if (source is ICollection untyped)
            {
                count = untyped.Count;
                return true;
            }
            count = 0;
            return false;
        }

        // ---- Shared --------------------------------------------------------

        // .NET's first size for the sets Distinct and Union keep.
        private const int DefaultSetCapacity = 7;

        private static T[] Resize<T>(T[] array, int length)
        {
            var resized = new T[length];
            int n = Math.Min(length, array.Length);
            for (int i = 0; i < n; i++)
                resized[i] = array[i];
            return resized;
        }
    }

    // The exceptions, with .NET's messages and parameter names.
    internal static class Error
    {
        internal static Exception ArgumentNull(string paramName) => new ArgumentNullException(paramName);

        internal static Exception ArgumentOutOfRange(string paramName) => new ArgumentOutOfRangeException(paramName);

        internal static Exception NoElements() => new InvalidOperationException("Sequence contains no elements");

        internal static Exception NoMatch() => new InvalidOperationException("Sequence contains no matching element");

        internal static Exception MoreThanOneElement() => new InvalidOperationException("Sequence contains more than one element");

        internal static Exception MoreThanOneMatch() => new InvalidOperationException("Sequence contains more than one matching element");
    }
}
