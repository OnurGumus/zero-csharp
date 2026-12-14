// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//
// Enumerable's Sum, Average, Min, Max, MinBy, MaxBy and Aggregate, with
// .NET's answers: int and long sums are checked (OverflowException), float
// sums and averages add up in double, Min and Max of float and double put
// NaN below every number (Min gives NaN if there's one, Max only if all
// are), and the nullable forms skip nulls. One difference: .NET adds the
// ints or longs of a long enough array or List<T> in vector lanes, each
// checked, so where a lane's total leaves the range but the running total
// doesn't ({ int.MaxValue, -int.MaxValue, ... }, 64 of them), .NET throws
// OverflowException and this doesn't.
//
// An overload with a selector is the one without over Select(selector):
// the same checks, in the same order, and the selector runs once per item.

#nullable enable annotations
using System.Collections.Generic;

namespace System.Linq
{
    public static partial class Enumerable
    {
        // ---- Sum -----------------------------------------------------------

        // Checked additions that throw .NET's OverflowException, message
        // included (`checked` arithmetic's own exception carries only its
        // type's name in zero mode).
        private static int Add(int sum, int value)
        {
            int result = sum + value;
            if (((sum ^ result) & (value ^ result)) < 0)
                throw new OverflowException();
            return result;
        }

        private static long Add(long sum, long value)
        {
            long result = sum + value;
            if (((sum ^ result) & (value ^ result)) < 0)
                throw new OverflowException();
            return result;
        }

        public static int Sum(this IEnumerable<int> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            int sum = 0;
            foreach (int value in source)
                sum = Add(sum, value);
            return sum;
        }

        public static long Sum(this IEnumerable<long> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            long sum = 0;
            foreach (long value in source)
                sum = Add(sum, value);
            return sum;
        }

        public static float Sum(this IEnumerable<float> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            double sum = 0;
            foreach (float value in source)
                sum += value;
            return (float)sum;
        }

        public static double Sum(this IEnumerable<double> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            double sum = 0;
            foreach (double value in source)
                sum += value;
            return sum;
        }

        public static decimal Sum(this IEnumerable<decimal> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            decimal sum = 0;
            foreach (decimal value in source)
                sum += value;
            return sum;
        }

        public static int? Sum(this IEnumerable<int?> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            int sum = 0;
            foreach (int? value in source)
                if (value.HasValue)
                    sum = Add(sum, value.GetValueOrDefault());
            return sum;
        }

        public static long? Sum(this IEnumerable<long?> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            long sum = 0;
            foreach (long? value in source)
                if (value.HasValue)
                    sum = Add(sum, value.GetValueOrDefault());
            return sum;
        }

        public static float? Sum(this IEnumerable<float?> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            double sum = 0;
            foreach (float? value in source)
                if (value.HasValue)
                    sum += value.GetValueOrDefault();
            return (float)sum;
        }

        public static double? Sum(this IEnumerable<double?> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            double sum = 0;
            foreach (double? value in source)
                if (value.HasValue)
                    sum += value.GetValueOrDefault();
            return sum;
        }

        public static decimal? Sum(this IEnumerable<decimal?> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            decimal sum = 0;
            foreach (decimal? value in source)
                if (value.HasValue)
                    sum += value.GetValueOrDefault();
            return sum;
        }

        public static int Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, int> selector) => Sum(Select(source, selector));
        public static long Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, long> selector) => Sum(Select(source, selector));
        public static float Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, float> selector) => Sum(Select(source, selector));
        public static double Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, double> selector) => Sum(Select(source, selector));
        public static decimal Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, decimal> selector) => Sum(Select(source, selector));
        public static int? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, int?> selector) => Sum(Select(source, selector));
        public static long? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, long?> selector) => Sum(Select(source, selector));
        public static float? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, float?> selector) => Sum(Select(source, selector));
        public static double? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, double?> selector) => Sum(Select(source, selector));
        public static decimal? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, decimal?> selector) => Sum(Select(source, selector));

        // ---- Average -------------------------------------------------------

        public static double Average(this IEnumerable<int> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            using IEnumerator<int> e = source.GetEnumerator();
            if (!e.MoveNext()) throw Error.NoElements();
            long sum = e.Current;
            long count = 1;
            while (e.MoveNext())
            {
                sum = Add(sum, e.Current);
                count++;
            }
            return (double)sum / count;
        }

        public static double Average(this IEnumerable<long> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            using IEnumerator<long> e = source.GetEnumerator();
            if (!e.MoveNext()) throw Error.NoElements();
            long sum = e.Current;
            long count = 1;
            while (e.MoveNext())
            {
                sum = Add(sum, e.Current);
                count++;
            }
            return (double)sum / count;
        }

        public static float Average(this IEnumerable<float> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            // An array or a List<T> .NET sums as a span, from 0, so a lone -0
            // averages to +0 there; anything else from its first item (-0).
            bool fromZero = IsSpanSource(source);
            using IEnumerator<float> e = source.GetEnumerator();
            if (!e.MoveNext()) throw Error.NoElements();
            double sum = fromZero ? 0.0 + e.Current : e.Current;
            long count = 1;
            while (e.MoveNext())
            {
                sum += e.Current;
                count++;
            }
            return (float)(sum / count);
        }

        public static double Average(this IEnumerable<double> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            // An array or a List<T> .NET sums as a span, from 0, so a lone -0
            // averages to +0 there; anything else from its first item (-0).
            bool fromZero = IsSpanSource(source);
            using IEnumerator<double> e = source.GetEnumerator();
            if (!e.MoveNext()) throw Error.NoElements();
            double sum = fromZero ? 0.0 + e.Current : e.Current;
            long count = 1;
            while (e.MoveNext())
            {
                sum += e.Current;
                count++;
            }
            return sum / count;
        }

        public static decimal Average(this IEnumerable<decimal> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            using IEnumerator<decimal> e = source.GetEnumerator();
            if (!e.MoveNext()) throw Error.NoElements();
            decimal sum = e.Current;
            long count = 1;
            while (e.MoveNext())
            {
                sum += e.Current;
                count++;
            }
            return sum / count;
        }

        public static double? Average(this IEnumerable<int?> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            long sum = 0, count = 0;
            foreach (int? value in source)
            {
                if (value.HasValue)
                {
                    sum = Add(sum, value.GetValueOrDefault());
                    count++;
                }
            }
            return count == 0 ? null : (double)sum / count;
        }

        public static double? Average(this IEnumerable<long?> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            long sum = 0, count = 0;
            foreach (long? value in source)
            {
                if (value.HasValue)
                {
                    sum = Add(sum, value.GetValueOrDefault());
                    count++;
                }
            }
            return count == 0 ? null : (double)sum / count;
        }

        public static float? Average(this IEnumerable<float?> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            double sum = 0;
            long count = 0;
            foreach (float? value in source)
            {
                if (value.HasValue)
                {
                    // From the first value, as .NET: -0 alone stays -0.
                    sum = count == 0 ? value.GetValueOrDefault() : sum + value.GetValueOrDefault();
                    count++;
                }
            }
            return count == 0 ? null : (float)(sum / count);
        }

        public static double? Average(this IEnumerable<double?> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            double sum = 0;
            long count = 0;
            foreach (double? value in source)
            {
                if (value.HasValue)
                {
                    // From the first value, as .NET: -0 alone stays -0.
                    sum = count == 0 ? value.GetValueOrDefault() : sum + value.GetValueOrDefault();
                    count++;
                }
            }
            return count == 0 ? null : sum / count;
        }

        public static decimal? Average(this IEnumerable<decimal?> source)
        {
            if (source == null) throw Error.ArgumentNull("source");
            decimal sum = 0;
            long count = 0;
            foreach (decimal? value in source)
            {
                if (value.HasValue)
                {
                    sum += value.GetValueOrDefault();
                    count++;
                }
            }
            return count == 0 ? null : sum / count;
        }

        public static double Average<TSource>(this IEnumerable<TSource> source, Func<TSource, int> selector) => Average(Select(source, selector));
        public static double Average<TSource>(this IEnumerable<TSource> source, Func<TSource, long> selector) => Average(Select(source, selector));
        public static float Average<TSource>(this IEnumerable<TSource> source, Func<TSource, float> selector) => Average(Select(source, selector));
        public static double Average<TSource>(this IEnumerable<TSource> source, Func<TSource, double> selector) => Average(Select(source, selector));
        public static decimal Average<TSource>(this IEnumerable<TSource> source, Func<TSource, decimal> selector) => Average(Select(source, selector));
        public static double? Average<TSource>(this IEnumerable<TSource> source, Func<TSource, int?> selector) => Average(Select(source, selector));
        public static double? Average<TSource>(this IEnumerable<TSource> source, Func<TSource, long?> selector) => Average(Select(source, selector));
        public static float? Average<TSource>(this IEnumerable<TSource> source, Func<TSource, float?> selector) => Average(Select(source, selector));
        public static double? Average<TSource>(this IEnumerable<TSource> source, Func<TSource, double?> selector) => Average(Select(source, selector));
        public static decimal? Average<TSource>(this IEnumerable<TSource> source, Func<TSource, decimal?> selector) => Average(Select(source, selector));

        // ---- Min and Max ---------------------------------------------------

        // By CompareTo, which puts NaN below every number, as .NET's Min and
        // Max of float and double do.
        private static T MinMax<T>(IEnumerable<T> source, bool max) where T : struct, IComparable<T>
        {
            if (source == null) throw Error.ArgumentNull("source");
            using IEnumerator<T> e = source.GetEnumerator();
            if (!e.MoveNext()) throw NoElements(source);
            T value = e.Current;
            if (!max && IsNaN(value))
                return value;
            while (e.MoveNext())
            {
                T x = e.Current;
                int c = x.CompareTo(value);
                if (max ? c > 0 : c < 0)
                {
                    value = x;
                    if (!max && IsNaN(value))
                        return value;
                }
            }
            return value;
        }

        private static T? MinMax<T>(IEnumerable<T?> source, bool max) where T : struct, IComparable<T>
        {
            if (source == null) throw Error.ArgumentNull("source");
            T? value = null;
            foreach (T? item in source)
            {
                if (!item.HasValue)
                    continue;
                T x = item.GetValueOrDefault();
                int c = value.HasValue ? x.CompareTo(value.GetValueOrDefault()) : (max ? 1 : -1);
                if (max ? c > 0 : c < 0)
                {
                    value = x;
                    if (!max && IsNaN(x))
                        return value;
                }
            }
            return value;
        }

        // Min of float or double stops at the first NaN, which nothing is
        // below, without reading further, as .NET's does (an item after it
        // that throws isn't reached). Max goes on: NaN is below every number.
        private static bool IsNaN<T>(T value)
        {
            if (typeof(T) == typeof(float))
                return float.IsNaN(System.Runtime.CompilerServices.Unsafe.As<T, float>(ref value));
            if (typeof(T) == typeof(double))
                return double.IsNaN(System.Runtime.CompilerServices.Unsafe.As<T, double>(ref value));
            return false;
        }

        // What .NET's TryGetSpan takes: an array, or a List<T> of exactly
        // that type (not a class derived from it).
        private static unsafe bool IsSpanSource<T>(IEnumerable<T> source)
            => source is T[] || (source is List<T> list && list.m_pEEType == Internal.Runtime.MethodTable.Of<List<T>>());

        public static int Min(this IEnumerable<int> source) => MinMax(source, false);
        public static long Min(this IEnumerable<long> source) => MinMax(source, false);
        public static float Min(this IEnumerable<float> source) => MinMax(source, false);
        public static double Min(this IEnumerable<double> source) => MinMax(source, false);
        public static decimal Min(this IEnumerable<decimal> source) => MinMax(source, false);
        public static int? Min(this IEnumerable<int?> source) => MinMax(source, false);
        public static long? Min(this IEnumerable<long?> source) => MinMax(source, false);
        public static float? Min(this IEnumerable<float?> source) => MinMax(source, false);
        public static double? Min(this IEnumerable<double?> source) => MinMax(source, false);
        public static decimal? Min(this IEnumerable<decimal?> source) => MinMax(source, false);

        public static int Max(this IEnumerable<int> source) => MinMax(source, true);
        public static long Max(this IEnumerable<long> source) => MinMax(source, true);
        public static float Max(this IEnumerable<float> source) => MinMax(source, true);
        public static double Max(this IEnumerable<double> source) => MinMax(source, true);
        public static decimal Max(this IEnumerable<decimal> source) => MinMax(source, true);
        public static int? Max(this IEnumerable<int?> source) => MinMax(source, true);
        public static long? Max(this IEnumerable<long?> source) => MinMax(source, true);
        public static float? Max(this IEnumerable<float?> source) => MinMax(source, true);
        public static double? Max(this IEnumerable<double?> source) => MinMax(source, true);
        public static decimal? Max(this IEnumerable<decimal?> source) => MinMax(source, true);

        public static int Min<TSource>(this IEnumerable<TSource> source, Func<TSource, int> selector) => Min(Select(source, selector));
        public static long Min<TSource>(this IEnumerable<TSource> source, Func<TSource, long> selector) => Min(Select(source, selector));
        public static float Min<TSource>(this IEnumerable<TSource> source, Func<TSource, float> selector) => Min(Select(source, selector));
        public static double Min<TSource>(this IEnumerable<TSource> source, Func<TSource, double> selector) => Min(Select(source, selector));
        public static decimal Min<TSource>(this IEnumerable<TSource> source, Func<TSource, decimal> selector) => Min(Select(source, selector));
        public static int? Min<TSource>(this IEnumerable<TSource> source, Func<TSource, int?> selector) => Min(Select(source, selector));
        public static long? Min<TSource>(this IEnumerable<TSource> source, Func<TSource, long?> selector) => Min(Select(source, selector));
        public static float? Min<TSource>(this IEnumerable<TSource> source, Func<TSource, float?> selector) => Min(Select(source, selector));
        public static double? Min<TSource>(this IEnumerable<TSource> source, Func<TSource, double?> selector) => Min(Select(source, selector));
        public static decimal? Min<TSource>(this IEnumerable<TSource> source, Func<TSource, decimal?> selector) => Min(Select(source, selector));
        public static TResult? Min<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, TResult> selector) => Min(Select(source, selector));

        public static int Max<TSource>(this IEnumerable<TSource> source, Func<TSource, int> selector) => Max(Select(source, selector));
        public static long Max<TSource>(this IEnumerable<TSource> source, Func<TSource, long> selector) => Max(Select(source, selector));
        public static float Max<TSource>(this IEnumerable<TSource> source, Func<TSource, float> selector) => Max(Select(source, selector));
        public static double Max<TSource>(this IEnumerable<TSource> source, Func<TSource, double> selector) => Max(Select(source, selector));
        public static decimal Max<TSource>(this IEnumerable<TSource> source, Func<TSource, decimal> selector) => Max(Select(source, selector));
        public static int? Max<TSource>(this IEnumerable<TSource> source, Func<TSource, int?> selector) => Max(Select(source, selector));
        public static long? Max<TSource>(this IEnumerable<TSource> source, Func<TSource, long?> selector) => Max(Select(source, selector));
        public static float? Max<TSource>(this IEnumerable<TSource> source, Func<TSource, float?> selector) => Max(Select(source, selector));
        public static double? Max<TSource>(this IEnumerable<TSource> source, Func<TSource, double?> selector) => Max(Select(source, selector));
        public static decimal? Max<TSource>(this IEnumerable<TSource> source, Func<TSource, decimal?> selector) => Max(Select(source, selector));
        public static TResult? Max<TSource, TResult>(this IEnumerable<TSource> source, Func<TSource, TResult> selector) => Max(Select(source, selector));

        public static TSource? Min<TSource>(this IEnumerable<TSource> source) => MinMaxBy<TSource, TSource>(source, null, null, false, false);
        public static TSource? Min<TSource>(this IEnumerable<TSource> source, IComparer<TSource> comparer) => MinMaxBy<TSource, TSource>(source, null, comparer, false, false);
        public static TSource? Max<TSource>(this IEnumerable<TSource> source) => MinMaxBy<TSource, TSource>(source, null, null, true, false);
        public static TSource? Max<TSource>(this IEnumerable<TSource> source, IComparer<TSource> comparer) => MinMaxBy<TSource, TSource>(source, null, comparer, true, false);

        public static TSource? MinBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) => MinMaxBy(source, keySelector, null, false, true);
        public static TSource? MinBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey> comparer) => MinMaxBy(source, keySelector, comparer, false, true);
        public static TSource? MaxBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector) => MinMaxBy(source, keySelector, null, true, true);
        public static TSource? MaxBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, IComparer<TKey> comparer) => MinMaxBy(source, keySelector, comparer, true, true);

        // Min, Max (keySelector null: the item is its key), MinBy and MaxBy.
        // As on .NET: null keys are skipped, and with none left the answer is
        // null; for a type that can't be null, an empty source throws. Of
        // equal keys, the first item wins.
        private static TSource? MinMaxBy<TSource, TKey>(IEnumerable<TSource> source, Func<TSource, TKey>? keySelector, IComparer<TKey>? comparer, bool max, bool by)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (by && keySelector == null) throw Error.ArgumentNull("keySelector");
            comparer ??= Comparer<TKey>.Default;
            using IEnumerator<TSource> e = source.GetEnumerator();
            if (!e.MoveNext())
            {
                if (default(TSource) == null)
                    return default;
                throw by ? Error.NoElements() : NoElements(source);
            }
            TSource value = e.Current;
            TKey key = KeyOf(value, keySelector);
            if (default(TKey) == null && key == null)
            {
                TSource firstValue = value;
                do
                {
                    if (!e.MoveNext())
                        return by ? firstValue : value;
                    value = e.Current;
                    key = KeyOf(value, keySelector);
                }
                while (key == null);
            }
            while (e.MoveNext())
            {
                TSource next = e.Current;
                TKey nextKey = KeyOf(next, keySelector);
                if (default(TKey) == null && nextKey == null)
                    continue;
                int c = comparer.Compare(nextKey, key);
                if (max ? c > 0 : c < 0)
                {
                    key = nextKey;
                    value = next;
                }
            }
            return value;
        }

        // .NET's Min and Max of an array or List<T> read it as a span, and
        // say so with a full stop.
        private static Exception NoElements<T>(IEnumerable<T> source)
            => source is T[] || source is List<T> ? new InvalidOperationException("Sequence contains no elements.") : Error.NoElements();

        // Without a key selector TKey is TSource: the item itself, unboxed.
        private static TKey KeyOf<TSource, TKey>(TSource value, Func<TSource, TKey>? keySelector)
            => keySelector != null ? keySelector(value) : System.Runtime.CompilerServices.Unsafe.As<TSource, TKey>(ref value);

        // ---- Aggregate -----------------------------------------------------

        public static TSource Aggregate<TSource>(this IEnumerable<TSource> source, Func<TSource, TSource, TSource> func)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (func == null) throw Error.ArgumentNull("func");
            using IEnumerator<TSource> e = source.GetEnumerator();
            if (!e.MoveNext()) throw Error.NoElements();
            TSource result = e.Current;
            while (e.MoveNext())
                result = func(result, e.Current);
            return result;
        }

        public static TAccumulate Aggregate<TSource, TAccumulate>(this IEnumerable<TSource> source, TAccumulate seed, Func<TAccumulate, TSource, TAccumulate> func)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (func == null) throw Error.ArgumentNull("func");
            TAccumulate result = seed;
            foreach (TSource element in source)
                result = func(result, element);
            return result;
        }

        public static TResult Aggregate<TSource, TAccumulate, TResult>(this IEnumerable<TSource> source, TAccumulate seed, Func<TAccumulate, TSource, TAccumulate> func, Func<TAccumulate, TResult> resultSelector)
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (func == null) throw Error.ArgumentNull("func");
            if (resultSelector == null) throw Error.ArgumentNull("resultSelector");
            TAccumulate result = seed;
            foreach (TSource element in source)
                result = func(result, element);
            return resultSelector(result);
        }

        public static IEnumerable<KeyValuePair<TKey, int>> CountBy<TSource, TKey>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? keyComparer = null) where TKey : notnull
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (keySelector == null) throw Error.ArgumentNull("keySelector");
            return CountByIterator(source, keySelector, keyComparer);
        }

        private static IEnumerable<KeyValuePair<TKey, int>> CountByIterator<TSource, TKey>(IEnumerable<TSource> source, Func<TSource, TKey> keySelector, IEqualityComparer<TKey>? keyComparer)
        {
            using IEnumerator<TSource> e = source.GetEnumerator();
            if (!e.MoveNext())
                yield break;
            var counts = new Dictionary<TKey, int>(keyComparer);
            do
            {
                TKey key = keySelector(e.Current);
                counts.TryGetValue(key, out int count);
                counts[key] = checked(count + 1);
            }
            while (e.MoveNext());
            foreach (KeyValuePair<TKey, int> pair in counts)
                yield return pair;
        }

        public static IEnumerable<KeyValuePair<TKey, TAccumulate>> AggregateBy<TSource, TKey, TAccumulate>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, TAccumulate seed, Func<TAccumulate, TSource, TAccumulate> func, IEqualityComparer<TKey>? keyComparer = null) where TKey : notnull
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (keySelector == null) throw Error.ArgumentNull("keySelector");
            if (func == null) throw Error.ArgumentNull("func");
            return AggregateByIterator(source, keySelector, seed, null, func, keyComparer);
        }

        public static IEnumerable<KeyValuePair<TKey, TAccumulate>> AggregateBy<TSource, TKey, TAccumulate>(this IEnumerable<TSource> source, Func<TSource, TKey> keySelector, Func<TKey, TAccumulate> seedSelector, Func<TAccumulate, TSource, TAccumulate> func, IEqualityComparer<TKey>? keyComparer = null) where TKey : notnull
        {
            if (source == null) throw Error.ArgumentNull("source");
            if (keySelector == null) throw Error.ArgumentNull("keySelector");
            if (seedSelector == null) throw Error.ArgumentNull("seedSelector");
            if (func == null) throw Error.ArgumentNull("func");
            return AggregateByIterator(source, keySelector, default!, seedSelector, func, keyComparer);
        }

        private static IEnumerable<KeyValuePair<TKey, TAccumulate>> AggregateByIterator<TSource, TKey, TAccumulate>(IEnumerable<TSource> source, Func<TSource, TKey> keySelector, TAccumulate seed, Func<TKey, TAccumulate>? seedSelector, Func<TAccumulate, TSource, TAccumulate> func, IEqualityComparer<TKey>? keyComparer)
        {
            using IEnumerator<TSource> e = source.GetEnumerator();
            if (!e.MoveNext())
                yield break;
            var results = new Dictionary<TKey, TAccumulate>(keyComparer);
            do
            {
                TSource value = e.Current;
                TKey key = keySelector(value);
                if (!results.TryGetValue(key, out TAccumulate? accumulate))
                    accumulate = seedSelector != null ? seedSelector(key) : seed;
                results[key] = func(accumulate, value);
            }
            while (e.MoveNext());
            foreach (KeyValuePair<TKey, TAccumulate> pair in results)
                yield return pair;
        }
    }
}
