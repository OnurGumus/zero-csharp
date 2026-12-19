// Seq: LINQ-style query operators (Where, Select, Sum, Count, ...) over spans,
// built so that a query allocates nothing while it runs.
//
// .NET's LINQ allocates an iterator object per operator and a closure per
// capturing lambda. Without a garbage collector that memory is never given
// back, so a query in a loop would grow the program without limit. Here:
//
// - Each operator returns a ref struct that wraps the one before it, so a
//   whole query is one value on the stack. Nothing is allocated to build it
//   or to run it, and `foreach` runs it directly.
// - Lambdas that capture nothing are allocated once, the first time they run,
//   and then reused by the compiler. Mark them `static` so a capture by
//   mistake is a compile error.
// - A lambda that needs a value from outside takes it as a state argument
//   instead of capturing it: Where(min, static (min, x) => x > min).
//
// - Where speed matters, the test or conversion can be a struct instead of
//   a lambda (ISeqPredicate, ISeqSelector): its Invoke is called directly,
//   and with every MoveNext inlined the whole query compiles to one loop, as
//   fast as one written by hand. Its fields hold what a lambda would capture.
//
// Queries start from a span (arrays included), a string's chars, a List<T>, a
// RefList<T>, a Dictionary (or its Keys or Values), a HashSet, a Queue, a
// Stack, a BitArray, an ArenaList<T>, an ArenaQueue, an ArenaStack, an
// ArenaPriorityQueue, an ArenaLinkedList, a Dict or a StrDict (or their Keys
// or Values), an ArenaHashSet, a Pool (its items, or Handles), a scratch
// collection (ScratchList, ScratchRefList, ScratchDict, ScratchHashSet,
// ScratchPool, ScratchText's chars), a StrBuilder's chars (AsQuery) or
// Seq.Range. The generic .NET collections are read as .NET reads them:
// changing one while a query runs throws, as foreach over it does. A BitArray
// is read by index (its enumerator would box each bit), the arena collections
// in the order of their foreach, and an ArenaPriorityQueue in heap order, as
// .NET's UnorderedItems.
//
// A query starts from AsQuery(). On a span (and so an array), a string and
// .NET's collections, Where, Select and AsParallel are left to .NET's LINQ
// (System.Linq, zerocore's in zero mode) and PLINQ: these would win over
// Enumerable's (a closer type, or C# 14's array to span conversion), and code
// using System.Linq would then get a Query, with no OrderBy or ToList(), and
// stop compiling. The arena and scratch
// collections, which .NET can't see, have Where, Select and AsParallel
// directly. Query syntax works too: `from x in numbers.AsQuery() where x > 2
// select x`.
// ToList(arena) is the way to keep results.
//
// Like .NET's, the operators take shortcuts where the source allows: Count of
// a span, list or range (Skip and Take included) is known without reading the
// items, Skip over them jumps instead of reading, and ToList sizes its list
// once. A lambda never runs fewer times than on .NET: Select still runs its
// selector for every item Count counts, and Where runs for every item, but
// Select doesn't run for items that Skip jumps over, as on .NET. Sum of ints
// and longs throws an OverflowException when it doesn't fit, as on .NET.
// Straight over a span or a list, Sum, Min and Max use vector instructions
// (SeqSimd.cs), Sum in the same lanes as .NET, so it overflows where .NET's
// does: a running total that overflows inside one lane, not across them.
//
// GroupBy has to collect every item before it can answer, so it takes an
// arena, like ToList, and builds the groups there: a list of (key, items)
// pairs, in the order the keys first appear. It's freed with the arena. Keys
// are compared as in Dict. Query syntax's `group ... by` can't
// pass an arena, so call GroupBy as a method. CountBy and AggregateBy take
// an arena too, but keep only one running result per key, not the items.
// ToLookup is GroupBy's groups found by key; Distinct and DistinctBy keep
// the keys seen so far in an arena set. OrderBy, ThenBy and Order copy the
// items into an arena and sort them there when the query runs, stable as
// .NET's; followed by Take(n), they keep only n positions in order
// (TopSource).
//
// A query reads its span as it runs, so the span must stay valid until it
// ends, and a query can't be stored in a field (it's a ref struct).

#nullable enable annotations
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

/// <summary>A source of items for a <see cref="Query{T, TSource}"/>, read one at a time.</summary>
public interface ISeqSource<T>
{
    /// <summary>Moves to the next item; false at the end.</summary>
    bool MoveNext();

    /// <summary>The item MoveNext moved to.</summary>
    T Current { get; }

    /// <summary>
    /// The number of items left, if the source knows it without reading them
    /// or running a lambda (a span, a list, a range, and Skip or Take on
    /// those); false if it doesn't.
    /// For Count alone, allow ordered sources to consume their input
    /// without sorting. A false result must still leave the source intact.
    /// </summary>
    bool TryGetCount(out int count, bool allowEnumeration = false);

    /// <summary>
    /// Moves past the next <paramref name="count"/> items (or to the end)
    /// without reading them, if the source can do that without running a
    /// lambda; false, having moved nowhere, if it can't.
    /// </summary>
    bool TrySkip(int count);

    /// <summary>
    /// The items left, as a span, if the source is one: a span or a list,
    /// the sources whose Sum .NET adds in vector lanes (see SeqSimd); false
    /// for any other, Skip and Take included, as on .NET.
    /// </summary>
    /// <safety>
    /// The span may be the source's own storage, as it is for a List, an
    /// ArenaList or an ArenaQueue: adding to or removing from the collection,
    /// or resetting its arena, leaves it stale or dangling. Read it before
    /// running any code of the caller's (a lambda, a comparer, a key
    /// selector), or copy it first.
    /// </safety>
    [StorageView]
    unsafe bool TryGetSpan(out ReadOnlySpan<T> span);
}

/// <summary>
/// A test for <see cref="Query{T, TSource}.Where{TPredicate}(TPredicate)"/>,
/// written as a struct instead of a lambda so the compiler can put it inside
/// the query's loop. Its fields hold what a lambda would capture.
/// </summary>
public interface ISeqPredicate<T>
{
    /// <summary>Whether the query keeps <paramref name="item"/>.</summary>
    bool Invoke(T item);
}

/// <summary>
/// A conversion for <see cref="Query{T, TSource}.Select{TSelector, TResult}(TSelector)"/>,
/// written as a struct instead of a lambda so the compiler can put it inside
/// the query's loop. Its fields hold what a lambda would capture.
/// </summary>
public interface ISeqSelector<T, TResult>
{
    /// <summary>What <paramref name="item"/> becomes.</summary>
    TResult Invoke(T item);
}

/// <summary>The selector that gives each item as it is (Distinct's key, GroupBy's element).</summary>
public struct IdentitySelector<T> : ISeqSelector<T, T>
{
    public T Invoke(T item) => item;
}

/// <summary>A selector that calls a lambda (DistinctBy's key, GroupBy's element selector).</summary>
public readonly struct FuncSelector<T, TResult> : ISeqSelector<T, TResult>
{
    readonly Func<T, TResult> _selector;

    public FuncSelector(Func<T, TResult> selector)
    {
        _selector = selector;
    }

    public TResult Invoke(T item) => _selector(item);
}

/// <summary>A query: a chain of operators over a source. Build one with <see cref="Seq"/>.</summary>
public ref struct Query<T, TSource> where TSource : ISeqSource<T>, allows ref struct
{
    TSource _source;

    internal Query(TSource source)
    {
        _source = source;
    }

    // The source, for AsParallel on a query straight from AsQuery (SeqParallel.cs).
    internal readonly TSource Source => _source;

    /// <summary>The items <paramref name="predicate"/> accepts.</summary>
    public Query<T, WhereSource<T, TSource>> Where(Func<T, bool> predicate)
        => new(new WhereSource<T, TSource>(_source, predicate));

    /// <summary>The items <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it instead of captured.</summary>
    public Query<T, WhereSource<T, TState, TSource>> Where<TState>(TState state, Func<TState, T, bool> predicate)
        => new(new WhereSource<T, TState, TSource>(_source, state, predicate));

    /// <summary>Each item turned into another by <paramref name="selector"/>.</summary>
    public Query<TResult, SelectSource<T, TResult, TSource>> Select<TResult>(Func<T, TResult> selector)
        => new(new SelectSource<T, TResult, TSource>(_source, selector));

    /// <summary>Each item turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it instead of captured.</summary>
    public Query<TResult, SelectSource<T, TResult, TState, TSource>> Select<TState, TResult>(TState state, Func<TState, T, TResult> selector)
        => new(new SelectSource<T, TResult, TState, TSource>(_source, state, selector));

    /// <summary>The items <paramref name="predicate"/> accepts, with a struct instead of a lambda: see <see cref="ISeqPredicate{T}"/>.</summary>
    public Query<T, WhereStructSource<T, TPredicate, TSource>> Where<TPredicate>(TPredicate predicate)
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => new(new WhereStructSource<T, TPredicate, TSource>(_source, predicate));

    /// <summary>
    /// Each item turned into another by <paramref name="selector"/>, a struct
    /// instead of a lambda: see <see cref="ISeqSelector{T, TResult}"/>. C#
    /// can't infer TResult from the struct, so name both: Select&lt;Square, long&gt;(new()).
    /// </summary>
    public Query<TResult, SelectStructSource<T, TResult, TSelector, TSource>> Select<TSelector, TResult>(TSelector selector)
        where TSelector : struct, ISeqSelector<T, TResult>, allows ref struct
        => new(new SelectStructSource<T, TResult, TSelector, TSource>(_source, selector));

    /// <summary>All but the first <paramref name="count"/> items.</summary>
    public Query<T, SkipSource<T, TSource>> Skip(int count)
        => new(new SkipSource<T, TSource>(_source, count));

    /// <summary>The number of items.</summary>
    public int Count()
    {
        // A span, list or range answers at once. Select doesn't: .NET runs
        // its selector for every item even when counting.
        if (_source.TryGetCount(out int count, allowEnumeration: true))
            return count;
        count = 0;
        while (_source.MoveNext())
            count = Seq.IncrementCount(count);
        return count;
    }

    /// <summary>The number of items, if it's known without reading them or running a lambda: see <see cref="ISeqSource{T}.TryGetCount"/>.</summary>
    public bool TryGetCount(out int count) => _source.TryGetCount(out count);

    // As ISeqSource.TryGetSpan, whose safety rules it carries.
    [StorageView]
    internal unsafe bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        unsafe { return _source.TryGetSpan(out span); } // SAFETY: the caller keeps the same rules.
    }

    /// <summary>Whether there is at least one item.</summary>
    public bool Any() => _source.MoveNext();

    /// <summary>Whether <paramref name="predicate"/> accepts at least one item.</summary>
    public bool Any(Func<T, bool> predicate)
    {
        while (_source.MoveNext())
        {
            if (predicate(_source.Current))
                return true;
        }
        return false;
    }

    /// <summary>Whether <paramref name="predicate"/> accepts every item (true when there are none).</summary>
    public bool All(Func<T, bool> predicate)
    {
        while (_source.MoveNext())
        {
            if (!predicate(_source.Current))
                return false;
        }
        return true;
    }

    /// <summary>The first item, if there is one.</summary>
    public bool TryFirst([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T item)
    {
        if (_source.MoveNext())
        {
            item = _source.Current;
            return true;
        }
        item = default;
        return false;
    }

    /// <summary>Combines the items, starting from <paramref name="seed"/>: Aggregate(0, static (sum, x) => sum + x).</summary>
    public TAccumulate Aggregate<TAccumulate>(TAccumulate seed, Func<TAccumulate, T, TAccumulate> combine)
    {
        TAccumulate result = seed;
        while (_source.MoveNext())
            result = combine(result, _source.Current);
        return result;
    }

    /// <summary>
    /// Combines the items, starting from <paramref name="seed"/>, and turns
    /// the result into the answer with <paramref name="resultSelector"/>.
    /// </summary>
    public TResult Aggregate<TAccumulate, TResult>(TAccumulate seed, Func<TAccumulate, T, TAccumulate> combine, Func<TAccumulate, TResult> resultSelector)
        => resultSelector(Aggregate(seed, combine));

    /// <summary>
    /// Combines the items, starting from the first: Aggregate(static (a, b) => a * b).
    /// Throws an InvalidOperationException if there are none, as .NET's does
    /// (F#'s reduce).
    /// </summary>
    public T Aggregate(Func<T, T, T> combine)
    {
        if (!_source.MoveNext())
            Seq.ThrowNoElements();
        T result = _source.Current;
        while (_source.MoveNext())
            result = combine(result, _source.Current);
        return result;
    }

    /// <summary>The number of items <paramref name="predicate"/> accepts.</summary>
    public int Count(Func<T, bool> predicate)
    {
        int count = 0;
        while (_source.MoveNext())
        {
            if (predicate(_source.Current))
                count = Seq.IncrementCount(count);
        }
        return count;
    }

    /// <summary>The number of items, as a long.</summary>
    public long LongCount()
    {
        if (_source.TryGetCount(out int known))
            return known;
        long count = 0;
        while (_source.MoveNext())
            count++;
        return count;
    }

    /// <summary>The number of items <paramref name="predicate"/> accepts, as a long.</summary>
    public long LongCount(Func<T, bool> predicate)
    {
        long count = 0;
        while (_source.MoveNext())
        {
            if (predicate(_source.Current))
                count++;
        }
        return count;
    }

    // The selector overloads run the selector on every item, one at a time,
    // as .NET's do (no vectors: the items aren't in a span of numbers).

    /// <summary>The sum of what <paramref name="selector"/> gives for each item. Throws an OverflowException if it doesn't fit in an int.</summary>
    public int Sum(Func<T, int> selector) => Select(selector).Sum();

    /// <summary>The sum of what <paramref name="selector"/> gives for each item. Throws an OverflowException if it doesn't fit in a long.</summary>
    public long Sum(Func<T, long> selector) => Select(selector).Sum();

    /// <summary>The sum of what <paramref name="selector"/> gives for each item.</summary>
    public double Sum(Func<T, double> selector) => Select(selector).Sum();

    /// <summary>The smallest of what <paramref name="selector"/> gives. Throws an InvalidOperationException if there are no items.</summary>
    public int Min(Func<T, int> selector) => Select(selector).Min();

    /// <summary>The smallest of what <paramref name="selector"/> gives. Throws an InvalidOperationException if there are no items.</summary>
    public long Min(Func<T, long> selector) => Select(selector).Min();

    /// <summary>The smallest of what <paramref name="selector"/> gives, NaN if any is NaN. Throws an InvalidOperationException if there are no items.</summary>
    public double Min(Func<T, double> selector) => Select(selector).Min();

    /// <summary>The largest of what <paramref name="selector"/> gives. Throws an InvalidOperationException if there are no items.</summary>
    public int Max(Func<T, int> selector) => Select(selector).Max();

    /// <summary>The largest of what <paramref name="selector"/> gives. Throws an InvalidOperationException if there are no items.</summary>
    public long Max(Func<T, long> selector) => Select(selector).Max();

    /// <summary>The largest of what <paramref name="selector"/> gives, leaving out NaN unless all are. Throws an InvalidOperationException if there are no items.</summary>
    public double Max(Func<T, double> selector) => Select(selector).Max();

    /// <summary>The average of what <paramref name="selector"/> gives. Throws an InvalidOperationException if there are no items.</summary>
    public double Average(Func<T, int> selector) => Select(selector).Average();

    /// <summary>The average of what <paramref name="selector"/> gives. Throws an InvalidOperationException if there are no items.</summary>
    public double Average(Func<T, long> selector) => Select(selector).Average();

    /// <summary>The average of what <paramref name="selector"/> gives. Throws an InvalidOperationException if there are no items.</summary>
    public double Average(Func<T, double> selector) => Select(selector).Average();

    /// <summary>
    /// The item whose key, from <paramref name="keySelector"/>, is smallest
    /// (the first of those, on a tie), compared with Comparer&lt;TKey&gt;.Default.
    /// As .NET's: items with a null key are left out, and with no items it
    /// throws an InvalidOperationException, or gives null if T can be null.
    /// </summary>
    public T? MinBy<TKey>(Func<T, TKey> keySelector) => By(keySelector, -1);

    /// <summary>
    /// The item whose key, from <paramref name="keySelector"/>, is largest
    /// (the first of those, on a tie); see MinBy.
    /// </summary>
    public T? MaxBy<TKey>(Func<T, TKey> keySelector) => By(keySelector, 1);

    // MinBy (sign -1) and MaxBy (sign 1), as .NET's: the first item with a
    // non-null key starts, and an item replaces it only if strictly better.
    T? By<TKey>(Func<T, TKey> keySelector, int sign)
    {
        if (!_source.MoveNext())
        {
            if (default(T) is null)
                return default;
            Seq.ThrowNoElements();
        }
        T value = _source.Current;
        TKey key = keySelector(value);
        if (default(TKey) is null && key is null)
        {
            // With only null keys, the first item.
            T first = value;
            do
            {
                if (!_source.MoveNext())
                    return first;
                value = _source.Current;
                key = keySelector(value);
            }
            while (key is null);
        }
        Comparer<TKey> comparer = Comparer<TKey>.Default;
        while (_source.MoveNext())
        {
            T next = _source.Current;
            TKey nextKey = keySelector(next);
            // The sign checked, not multiplied: a comparer may answer int.MinValue.
            int order = (default(TKey) is not null || nextKey is not null) ? comparer.Compare(nextKey, key) : 0;
            if (sign < 0 ? order < 0 : order > 0)
            {
                key = nextKey;
                value = next;
            }
        }
        return value;
    }

    /// <summary>Runs the query in a foreach loop.</summary>
    public Query<T, TSource> GetEnumerator() => this;

    /// <summary>For foreach.</summary>
    public bool MoveNext() => _source.MoveNext();

    /// <summary>For foreach.</summary>
    public T Current => _source.Current;
}

/// <summary>Starting points for queries, and the operators that need a particular item type.</summary>
public static partial class Seq
{
    /// <summary>A query over <paramref name="span"/>.</summary>
    public static Query<T, SpanSource<T>> AsQuery<T>(this ReadOnlySpan<T> span)
        => new(new SpanSource<T>(span));

    // No Where or Select on a span: they'd catch arrays (C# 14 converts an
    // array to a span for an extension) ahead of .NET's Enumerable, so a
    // query over a span or an array starts from AsQuery() (see the top).

    /// <summary>A query over the items of <paramref name="list"/>, read with Get, so adding to the list while the query runs is safe.</summary>
    public static Query<T, ArenaListSource<T>> AsQuery<T>(this ArenaList<T> list) where T : unmanaged
        => new(new ArenaListSource<T>(list));

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<T, WhereSource<T, ArenaListSource<T>>> Where<T>(this ArenaList<T> list, Func<T, bool> predicate) where T : unmanaged
        => list.AsQuery().Where(predicate);

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<T, WhereSource<T, TState, ArenaListSource<T>>> Where<T, TState>(this ArenaList<T> list, TState state, Func<TState, T, bool> predicate) where T : unmanaged
        => list.AsQuery().Where(state, predicate);

    /// <summary>Each of the items of <paramref name="list"/> turned into another by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<T, TResult, ArenaListSource<T>>> Select<T, TResult>(this ArenaList<T> list, Func<T, TResult> selector) where T : unmanaged
        => list.AsQuery().Select(selector);

    /// <summary>Each of the items of <paramref name="list"/> turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<T, TResult, TState, ArenaListSource<T>>> Select<T, TState, TResult>(this ArenaList<T> list, TState state, Func<TState, T, TResult> selector) where T : unmanaged
        => list.AsQuery().Select(state, selector);

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<T, WhereStructSource<T, TPredicate, ArenaListSource<T>>> Where<T, TPredicate>(this ArenaList<T> list, TPredicate predicate) where T : unmanaged
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => list.AsQuery().Where(predicate);

    /// <summary>
    /// A query over the items of <paramref name="list"/>, read with its
    /// enumerator: as on .NET, changing the list while the query runs throws
    /// an InvalidOperationException.
    /// </summary>
    public static Query<T, ListSource<T>> AsQuery<T>(this List<T> list)
        => new(new ListSource<T>(list));

    // The other collections: read with their enumerators (CollectionSource),
    // with the same Where and Select shortcuts as a span or a List.

    /// <summary>A query over the pairs of <paramref name="dictionary"/>, read with its enumerator: changing it while the query runs throws, as on .NET.</summary>
    public static Query<KeyValuePair<TKey, TValue>, CollectionSource<KeyValuePair<TKey, TValue>, Dictionary<TKey, TValue>, Dictionary<TKey, TValue>.Enumerator>> AsQuery<TKey, TValue>(this Dictionary<TKey, TValue> dictionary)
        where TKey : notnull
    {
        if (dictionary == null)
            throw new ArgumentNullException("source");
        return new(new CollectionSource<KeyValuePair<TKey, TValue>, Dictionary<TKey, TValue>, Dictionary<TKey, TValue>.Enumerator>(dictionary, dictionary.GetEnumerator()));
    }

    /// <summary>A query over the keys in <paramref name="keys"/>, read with its enumerator: changing it while the query runs throws, as on .NET.</summary>
    public static Query<TKey, CollectionSource<TKey, Dictionary<TKey, TValue>.KeyCollection, Dictionary<TKey, TValue>.KeyCollection.Enumerator>> AsQuery<TKey, TValue>(this Dictionary<TKey, TValue>.KeyCollection keys)
        where TKey : notnull
    {
        if (keys == null)
            throw new ArgumentNullException("source");
        return new(new CollectionSource<TKey, Dictionary<TKey, TValue>.KeyCollection, Dictionary<TKey, TValue>.KeyCollection.Enumerator>(keys, keys.GetEnumerator()));
    }

    /// <summary>A query over the values in <paramref name="values"/>, read with its enumerator: changing it while the query runs throws, as on .NET.</summary>
    public static Query<TValue, CollectionSource<TValue, Dictionary<TKey, TValue>.ValueCollection, Dictionary<TKey, TValue>.ValueCollection.Enumerator>> AsQuery<TKey, TValue>(this Dictionary<TKey, TValue>.ValueCollection values)
        where TKey : notnull
    {
        if (values == null)
            throw new ArgumentNullException("source");
        return new(new CollectionSource<TValue, Dictionary<TKey, TValue>.ValueCollection, Dictionary<TKey, TValue>.ValueCollection.Enumerator>(values, values.GetEnumerator()));
    }

    /// <summary>A query over the items of <paramref name="set"/>, read with its enumerator: changing it while the query runs throws, as on .NET.</summary>
    public static Query<T, CollectionSource<T, HashSet<T>, HashSet<T>.Enumerator>> AsQuery<T>(this HashSet<T> set)
    {
        if (set == null)
            throw new ArgumentNullException("source");
        return new(new CollectionSource<T, HashSet<T>, HashSet<T>.Enumerator>(set, set.GetEnumerator()));
    }

    /// <summary>A query over the items of <paramref name="queue"/>, read with its enumerator: changing it while the query runs throws, as on .NET.</summary>
    public static Query<T, CollectionSource<T, Queue<T>, Queue<T>.Enumerator>> AsQuery<T>(this Queue<T> queue)
    {
        if (queue == null)
            throw new ArgumentNullException("source");
        return new(new CollectionSource<T, Queue<T>, Queue<T>.Enumerator>(queue, queue.GetEnumerator()));
    }

    /// <summary>A query over the items of <paramref name="stack"/>, read with its enumerator: changing it while the query runs throws, as on .NET.</summary>
    public static Query<T, CollectionSource<T, Stack<T>, Stack<T>.Enumerator>> AsQuery<T>(this Stack<T> stack)
    {
        if (stack == null)
            throw new ArgumentNullException("source");
        return new(new CollectionSource<T, Stack<T>, Stack<T>.Enumerator>(stack, stack.GetEnumerator()));
    }

    /// <summary>
    /// A query over the bits of <paramref name="bits"/>, read by index (its
    /// enumerator would box each bit). .NET's LINQ reads them through
    /// bits.Cast&lt;bool&gt;(), with the same results.
    /// </summary>
    public static Query<bool, BitArraySource> AsQuery(this BitArray bits)
    {
        if (bits == null)
            throw new ArgumentNullException("source");
        return new(new BitArraySource(bits, 0, int.MaxValue));
    }

    /// <summary>The bits of <paramref name="bits"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<bool, WhereSource<bool, BitArraySource>> Where(this BitArray bits, Func<bool, bool> predicate)
        => bits.AsQuery().Where(predicate);

    /// <summary>The bits of <paramref name="bits"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<bool, WhereSource<bool, TState, BitArraySource>> Where<TState>(this BitArray bits, TState state, Func<TState, bool, bool> predicate)
        => bits.AsQuery().Where(state, predicate);

    /// <summary>Each bit of <paramref name="bits"/> turned into another value by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<bool, TResult, BitArraySource>> Select<TResult>(this BitArray bits, Func<bool, TResult> selector)
        => bits.AsQuery().Select(selector);

    /// <summary>Each bit of <paramref name="bits"/> turned into another value by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<bool, TResult, TState, BitArraySource>> Select<TState, TResult>(this BitArray bits, TState state, Func<TState, bool, TResult> selector)
        => bits.AsQuery().Select(state, selector);

    /// <summary>The bits of <paramref name="bits"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<bool, WhereStructSource<bool, TPredicate, BitArraySource>> Where<TPredicate>(this BitArray bits, TPredicate predicate)
        where TPredicate : struct, ISeqPredicate<bool>, allows ref struct
        => bits.AsQuery().Where(predicate);

    // A Dict or an ArenaHashSet: its table's slots in order, as foreach reads
    // them (SlotSource), with the same Where and Select shortcuts.

    /// <summary>A query over the pairs of <paramref name="dict"/>, in the order foreach gives. As with foreach, don't add or remove meanwhile: items move.</summary>
    public static Query<Dict<TKey, TValue>.Pair, SlotSource<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>> AsQuery<TKey, TValue>(this Dict<TKey, TValue> dict)
        where TKey : unmanaged
        where TValue : unmanaged
    {
        DictSlots<TKey, TValue> slots = new DictSlots<TKey, TValue>(dict);
        return new(new SlotSource<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>(slots, 0, slots.Length));
    }

    /// <summary>The pairs of <paramref name="dict"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<Dict<TKey, TValue>.Pair, WhereSource<Dict<TKey, TValue>.Pair, SlotSource<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>>> Where<TKey, TValue>(this Dict<TKey, TValue> dict, Func<Dict<TKey, TValue>.Pair, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        => dict.AsQuery().Where(predicate);

    /// <summary>The pairs of <paramref name="dict"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<Dict<TKey, TValue>.Pair, WhereSource<Dict<TKey, TValue>.Pair, TState, SlotSource<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>>> Where<TKey, TValue, TState>(this Dict<TKey, TValue> dict, TState state, Func<TState, Dict<TKey, TValue>.Pair, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        => dict.AsQuery().Where(state, predicate);

    /// <summary>Each of the pairs of <paramref name="dict"/> turned into another by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<Dict<TKey, TValue>.Pair, TResult, SlotSource<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>>> Select<TKey, TValue, TResult>(this Dict<TKey, TValue> dict, Func<Dict<TKey, TValue>.Pair, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        => dict.AsQuery().Select(selector);

    /// <summary>Each of the pairs of <paramref name="dict"/> turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<Dict<TKey, TValue>.Pair, TResult, TState, SlotSource<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>>> Select<TKey, TValue, TState, TResult>(this Dict<TKey, TValue> dict, TState state, Func<TState, Dict<TKey, TValue>.Pair, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        => dict.AsQuery().Select(state, selector);

    /// <summary>The pairs of <paramref name="dict"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<Dict<TKey, TValue>.Pair, WhereStructSource<Dict<TKey, TValue>.Pair, TPredicate, SlotSource<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>>> Where<TKey, TValue, TPredicate>(this Dict<TKey, TValue> dict, TPredicate predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        where TPredicate : struct, ISeqPredicate<Dict<TKey, TValue>.Pair>, allows ref struct
        => dict.AsQuery().Where(predicate);

    /// <summary>A query over the pairs of <paramref name="dict"/>, in the order foreach gives. As with foreach, don't add or remove meanwhile: items move.</summary>
    public static Query<Dict<TKey, TValue, TComparer>.Pair, SlotSource<Dict<TKey, TValue, TComparer>.Pair, DictSlots<TKey, TValue, TComparer>>> AsQuery<TKey, TValue, TComparer>(this Dict<TKey, TValue, TComparer> dict)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
    {
        DictSlots<TKey, TValue, TComparer> slots = new DictSlots<TKey, TValue, TComparer>(dict);
        return new(new SlotSource<Dict<TKey, TValue, TComparer>.Pair, DictSlots<TKey, TValue, TComparer>>(slots, 0, slots.Length));
    }

    /// <summary>The pairs of <paramref name="dict"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<Dict<TKey, TValue, TComparer>.Pair, WhereSource<Dict<TKey, TValue, TComparer>.Pair, SlotSource<Dict<TKey, TValue, TComparer>.Pair, DictSlots<TKey, TValue, TComparer>>>> Where<TKey, TValue, TComparer>(this Dict<TKey, TValue, TComparer> dict, Func<Dict<TKey, TValue, TComparer>.Pair, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => dict.AsQuery().Where(predicate);

    /// <summary>The pairs of <paramref name="dict"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<Dict<TKey, TValue, TComparer>.Pair, WhereSource<Dict<TKey, TValue, TComparer>.Pair, TState, SlotSource<Dict<TKey, TValue, TComparer>.Pair, DictSlots<TKey, TValue, TComparer>>>> Where<TKey, TValue, TComparer, TState>(this Dict<TKey, TValue, TComparer> dict, TState state, Func<TState, Dict<TKey, TValue, TComparer>.Pair, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => dict.AsQuery().Where(state, predicate);

    /// <summary>Each of the pairs of <paramref name="dict"/> turned into another by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<Dict<TKey, TValue, TComparer>.Pair, TResult, SlotSource<Dict<TKey, TValue, TComparer>.Pair, DictSlots<TKey, TValue, TComparer>>>> Select<TKey, TValue, TComparer, TResult>(this Dict<TKey, TValue, TComparer> dict, Func<Dict<TKey, TValue, TComparer>.Pair, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => dict.AsQuery().Select(selector);

    /// <summary>Each of the pairs of <paramref name="dict"/> turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<Dict<TKey, TValue, TComparer>.Pair, TResult, TState, SlotSource<Dict<TKey, TValue, TComparer>.Pair, DictSlots<TKey, TValue, TComparer>>>> Select<TKey, TValue, TComparer, TState, TResult>(this Dict<TKey, TValue, TComparer> dict, TState state, Func<TState, Dict<TKey, TValue, TComparer>.Pair, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => dict.AsQuery().Select(state, selector);

    /// <summary>The pairs of <paramref name="dict"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<Dict<TKey, TValue, TComparer>.Pair, WhereStructSource<Dict<TKey, TValue, TComparer>.Pair, TPredicate, SlotSource<Dict<TKey, TValue, TComparer>.Pair, DictSlots<TKey, TValue, TComparer>>>> Where<TKey, TValue, TComparer, TPredicate>(this Dict<TKey, TValue, TComparer> dict, TPredicate predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        where TPredicate : struct, ISeqPredicate<Dict<TKey, TValue, TComparer>.Pair>, allows ref struct
        => dict.AsQuery().Where(predicate);

    /// <summary>A query over the items of <paramref name="set"/>, in the order foreach gives. As with foreach, don't add or remove meanwhile: items move.</summary>
    public static Query<T, SlotSource<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>> AsQuery<T>(this ArenaHashSet<T> set)
        where T : unmanaged
    {
        ArenaHashSetSlots<T, DefaultEqualityComparer<T>> slots = new ArenaHashSetSlots<T, DefaultEqualityComparer<T>>(set.Set);
        return new(new SlotSource<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>(slots, 0, slots.Length));
    }

    /// <summary>The items of <paramref name="set"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<T, WhereSource<T, SlotSource<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>>> Where<T>(this ArenaHashSet<T> set, Func<T, bool> predicate)
        where T : unmanaged
        => set.AsQuery().Where(predicate);

    /// <summary>The items of <paramref name="set"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<T, WhereSource<T, TState, SlotSource<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>>> Where<T, TState>(this ArenaHashSet<T> set, TState state, Func<TState, T, bool> predicate)
        where T : unmanaged
        => set.AsQuery().Where(state, predicate);

    /// <summary>Each of the items of <paramref name="set"/> turned into another by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<T, TResult, SlotSource<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>>> Select<T, TResult>(this ArenaHashSet<T> set, Func<T, TResult> selector)
        where T : unmanaged
        => set.AsQuery().Select(selector);

    /// <summary>Each of the items of <paramref name="set"/> turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<T, TResult, TState, SlotSource<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>>> Select<T, TState, TResult>(this ArenaHashSet<T> set, TState state, Func<TState, T, TResult> selector)
        where T : unmanaged
        => set.AsQuery().Select(state, selector);

    /// <summary>The items of <paramref name="set"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<T, WhereStructSource<T, TPredicate, SlotSource<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>>> Where<T, TPredicate>(this ArenaHashSet<T> set, TPredicate predicate)
        where T : unmanaged
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => set.AsQuery().Where(predicate);

    /// <summary>A query over the items of <paramref name="set"/>, in the order foreach gives. As with foreach, don't add or remove meanwhile: items move.</summary>
    public static Query<T, SlotSource<T, ArenaHashSetSlots<T, TComparer>>> AsQuery<T, TComparer>(this ArenaHashSet<T, TComparer> set)
        where T : unmanaged
        where TComparer : unmanaged, IEqualityComparer<T>
    {
        ArenaHashSetSlots<T, TComparer> slots = new ArenaHashSetSlots<T, TComparer>(set);
        return new(new SlotSource<T, ArenaHashSetSlots<T, TComparer>>(slots, 0, slots.Length));
    }

    /// <summary>The items of <paramref name="set"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<T, WhereSource<T, SlotSource<T, ArenaHashSetSlots<T, TComparer>>>> Where<T, TComparer>(this ArenaHashSet<T, TComparer> set, Func<T, bool> predicate)
        where T : unmanaged
        where TComparer : unmanaged, IEqualityComparer<T>
        => set.AsQuery().Where(predicate);

    /// <summary>The items of <paramref name="set"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<T, WhereSource<T, TState, SlotSource<T, ArenaHashSetSlots<T, TComparer>>>> Where<T, TComparer, TState>(this ArenaHashSet<T, TComparer> set, TState state, Func<TState, T, bool> predicate)
        where T : unmanaged
        where TComparer : unmanaged, IEqualityComparer<T>
        => set.AsQuery().Where(state, predicate);

    /// <summary>Each of the items of <paramref name="set"/> turned into another by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<T, TResult, SlotSource<T, ArenaHashSetSlots<T, TComparer>>>> Select<T, TComparer, TResult>(this ArenaHashSet<T, TComparer> set, Func<T, TResult> selector)
        where T : unmanaged
        where TComparer : unmanaged, IEqualityComparer<T>
        => set.AsQuery().Select(selector);

    /// <summary>Each of the items of <paramref name="set"/> turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<T, TResult, TState, SlotSource<T, ArenaHashSetSlots<T, TComparer>>>> Select<T, TComparer, TState, TResult>(this ArenaHashSet<T, TComparer> set, TState state, Func<TState, T, TResult> selector)
        where T : unmanaged
        where TComparer : unmanaged, IEqualityComparer<T>
        => set.AsQuery().Select(state, selector);

    /// <summary>The items of <paramref name="set"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<T, WhereStructSource<T, TPredicate, SlotSource<T, ArenaHashSetSlots<T, TComparer>>>> Where<T, TComparer, TPredicate>(this ArenaHashSet<T, TComparer> set, TPredicate predicate)
        where T : unmanaged
        where TComparer : unmanaged, IEqualityComparer<T>
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => set.AsQuery().Where(predicate);

    // An ArenaQueue (oldest first) and an ArenaStack (newest first), in their
    // foreach order, with the same Where and Select shortcuts.

    /// <summary>A query over the items of <paramref name="queue"/>, oldest first, as its foreach reads them.</summary>
    public static Query<T, ArenaQueueSource<T>> AsQuery<T>(this ArenaQueue<T> queue) where T : unmanaged
        => new(new ArenaQueueSource<T>(queue));

    /// <summary>The items of <paramref name="queue"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<T, WhereSource<T, ArenaQueueSource<T>>> Where<T>(this ArenaQueue<T> queue, Func<T, bool> predicate) where T : unmanaged
        => queue.AsQuery().Where(predicate);

    /// <summary>The items of <paramref name="queue"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<T, WhereSource<T, TState, ArenaQueueSource<T>>> Where<T, TState>(this ArenaQueue<T> queue, TState state, Func<TState, T, bool> predicate) where T : unmanaged
        => queue.AsQuery().Where(state, predicate);

    /// <summary>Each of the items of <paramref name="queue"/> turned into another by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<T, TResult, ArenaQueueSource<T>>> Select<T, TResult>(this ArenaQueue<T> queue, Func<T, TResult> selector) where T : unmanaged
        => queue.AsQuery().Select(selector);

    /// <summary>Each of the items of <paramref name="queue"/> turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<T, TResult, TState, ArenaQueueSource<T>>> Select<T, TState, TResult>(this ArenaQueue<T> queue, TState state, Func<TState, T, TResult> selector) where T : unmanaged
        => queue.AsQuery().Select(state, selector);

    /// <summary>The items of <paramref name="queue"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<T, WhereStructSource<T, TPredicate, ArenaQueueSource<T>>> Where<T, TPredicate>(this ArenaQueue<T> queue, TPredicate predicate) where T : unmanaged
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => queue.AsQuery().Where(predicate);

    /// <summary>A query over the items of <paramref name="stack"/>, newest first, as its foreach reads them.</summary>
    public static Query<T, ArenaStackSource<T>> AsQuery<T>(this ArenaStack<T> stack) where T : unmanaged
        => new(new ArenaStackSource<T>(stack));

    /// <summary>The items of <paramref name="stack"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<T, WhereSource<T, ArenaStackSource<T>>> Where<T>(this ArenaStack<T> stack, Func<T, bool> predicate) where T : unmanaged
        => stack.AsQuery().Where(predicate);

    /// <summary>The items of <paramref name="stack"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<T, WhereSource<T, TState, ArenaStackSource<T>>> Where<T, TState>(this ArenaStack<T> stack, TState state, Func<TState, T, bool> predicate) where T : unmanaged
        => stack.AsQuery().Where(state, predicate);

    /// <summary>Each of the items of <paramref name="stack"/> turned into another by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<T, TResult, ArenaStackSource<T>>> Select<T, TResult>(this ArenaStack<T> stack, Func<T, TResult> selector) where T : unmanaged
        => stack.AsQuery().Select(selector);

    /// <summary>Each of the items of <paramref name="stack"/> turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<T, TResult, TState, ArenaStackSource<T>>> Select<T, TState, TResult>(this ArenaStack<T> stack, TState state, Func<TState, T, TResult> selector) where T : unmanaged
        => stack.AsQuery().Select(state, selector);

    /// <summary>The items of <paramref name="stack"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<T, WhereStructSource<T, TPredicate, ArenaStackSource<T>>> Where<T, TPredicate>(this ArenaStack<T> stack, TPredicate predicate) where T : unmanaged
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => stack.AsQuery().Where(predicate);

    /// <summary>
    /// A query over the elements of <paramref name="queue"/> with their
    /// priorities, in no particular order: .NET's queue.UnorderedItems.
    /// </summary>
    public static Query<(TElement Element, TPriority Priority), PriorityQueueSource<TElement, TPriority, TComparer>> AsQuery<TElement, TPriority, TComparer>(this ArenaPriorityQueue<TElement, TPriority, TComparer> queue)
        where TElement : unmanaged
        where TPriority : unmanaged
        where TComparer : unmanaged, IComparer<TPriority>
        => new(new PriorityQueueSource<TElement, TPriority, TComparer>(queue, 0, int.MaxValue));

    /// <summary>
    /// A query over the elements of <paramref name="queue"/> with their
    /// priorities, in no particular order: .NET's queue.UnorderedItems.
    /// </summary>
    public static Query<(TElement Element, TPriority Priority), PriorityQueueSource<TElement, TPriority, DefaultComparer<TPriority>>> AsQuery<TElement, TPriority>(this ArenaPriorityQueue<TElement, TPriority> queue)
        where TElement : unmanaged
        where TPriority : unmanaged
        => queue.Queue.AsQuery();

    /// <summary>The elements of <paramref name="queue"/>, with their priorities, that <paramref name="predicate"/> accepts.</summary>
    public static Query<(TElement Element, TPriority Priority), WhereSource<(TElement Element, TPriority Priority), PriorityQueueSource<TElement, TPriority, TComparer>>> Where<TElement, TPriority, TComparer>(this ArenaPriorityQueue<TElement, TPriority, TComparer> queue, Func<(TElement Element, TPriority Priority), bool> predicate)
        where TElement : unmanaged
        where TPriority : unmanaged
        where TComparer : unmanaged, IComparer<TPriority>
        => queue.AsQuery().Where(predicate);

    /// <summary>The elements of <paramref name="queue"/>, with their priorities, that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<(TElement Element, TPriority Priority), WhereSource<(TElement Element, TPriority Priority), TState, PriorityQueueSource<TElement, TPriority, TComparer>>> Where<TElement, TPriority, TComparer, TState>(this ArenaPriorityQueue<TElement, TPriority, TComparer> queue, TState state, Func<TState, (TElement Element, TPriority Priority), bool> predicate)
        where TElement : unmanaged
        where TPriority : unmanaged
        where TComparer : unmanaged, IComparer<TPriority>
        => queue.AsQuery().Where(state, predicate);

    /// <summary>Each element of <paramref name="queue"/>, with its priority, turned into something else by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<(TElement Element, TPriority Priority), TResult, PriorityQueueSource<TElement, TPriority, TComparer>>> Select<TElement, TPriority, TComparer, TResult>(this ArenaPriorityQueue<TElement, TPriority, TComparer> queue, Func<(TElement Element, TPriority Priority), TResult> selector)
        where TElement : unmanaged
        where TPriority : unmanaged
        where TComparer : unmanaged, IComparer<TPriority>
        => queue.AsQuery().Select(selector);

    /// <summary>Each element of <paramref name="queue"/>, with its priority, turned into something else by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<(TElement Element, TPriority Priority), TResult, TState, PriorityQueueSource<TElement, TPriority, TComparer>>> Select<TElement, TPriority, TComparer, TState, TResult>(this ArenaPriorityQueue<TElement, TPriority, TComparer> queue, TState state, Func<TState, (TElement Element, TPriority Priority), TResult> selector)
        where TElement : unmanaged
        where TPriority : unmanaged
        where TComparer : unmanaged, IComparer<TPriority>
        => queue.AsQuery().Select(state, selector);

    /// <summary>The elements of <paramref name="queue"/>, with their priorities, that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<(TElement Element, TPriority Priority), WhereStructSource<(TElement Element, TPriority Priority), TPredicate, PriorityQueueSource<TElement, TPriority, TComparer>>> Where<TElement, TPriority, TComparer, TPredicate>(this ArenaPriorityQueue<TElement, TPriority, TComparer> queue, TPredicate predicate)
        where TElement : unmanaged
        where TPriority : unmanaged
        where TComparer : unmanaged, IComparer<TPriority>
        where TPredicate : struct, ISeqPredicate<(TElement Element, TPriority Priority)>, allows ref struct
        => queue.AsQuery().Where(predicate);

    /// <summary>The elements of <paramref name="queue"/>, with their priorities, that <paramref name="predicate"/> accepts.</summary>
    public static Query<(TElement Element, TPriority Priority), WhereSource<(TElement Element, TPriority Priority), PriorityQueueSource<TElement, TPriority, DefaultComparer<TPriority>>>> Where<TElement, TPriority>(this ArenaPriorityQueue<TElement, TPriority> queue, Func<(TElement Element, TPriority Priority), bool> predicate)
        where TElement : unmanaged
        where TPriority : unmanaged
        => queue.AsQuery().Where(predicate);

    /// <summary>The elements of <paramref name="queue"/>, with their priorities, that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<(TElement Element, TPriority Priority), WhereSource<(TElement Element, TPriority Priority), TState, PriorityQueueSource<TElement, TPriority, DefaultComparer<TPriority>>>> Where<TElement, TPriority, TState>(this ArenaPriorityQueue<TElement, TPriority> queue, TState state, Func<TState, (TElement Element, TPriority Priority), bool> predicate)
        where TElement : unmanaged
        where TPriority : unmanaged
        => queue.AsQuery().Where(state, predicate);

    /// <summary>Each element of <paramref name="queue"/>, with its priority, turned into something else by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<(TElement Element, TPriority Priority), TResult, PriorityQueueSource<TElement, TPriority, DefaultComparer<TPriority>>>> Select<TElement, TPriority, TResult>(this ArenaPriorityQueue<TElement, TPriority> queue, Func<(TElement Element, TPriority Priority), TResult> selector)
        where TElement : unmanaged
        where TPriority : unmanaged
        => queue.AsQuery().Select(selector);

    /// <summary>Each element of <paramref name="queue"/>, with its priority, turned into something else by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<(TElement Element, TPriority Priority), TResult, TState, PriorityQueueSource<TElement, TPriority, DefaultComparer<TPriority>>>> Select<TElement, TPriority, TState, TResult>(this ArenaPriorityQueue<TElement, TPriority> queue, TState state, Func<TState, (TElement Element, TPriority Priority), TResult> selector)
        where TElement : unmanaged
        where TPriority : unmanaged
        => queue.AsQuery().Select(state, selector);

    /// <summary>The elements of <paramref name="queue"/>, with their priorities, that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<(TElement Element, TPriority Priority), WhereStructSource<(TElement Element, TPriority Priority), TPredicate, PriorityQueueSource<TElement, TPriority, DefaultComparer<TPriority>>>> Where<TElement, TPriority, TPredicate>(this ArenaPriorityQueue<TElement, TPriority> queue, TPredicate predicate)
        where TElement : unmanaged
        where TPriority : unmanaged
        where TPredicate : struct, ISeqPredicate<(TElement Element, TPriority Priority)>, allows ref struct
        => queue.AsQuery().Where(predicate);

    // An ArenaLinkedList, first to last, with the same Where and Select
    // shortcuts.

    /// <summary>A query over the items of <paramref name="list"/>, first to last, as its foreach reads them.</summary>
    public static Query<T, LinkedListSource<T>> AsQuery<T>(this ArenaLinkedList<T> list) where T : unmanaged
        => new(new LinkedListSource<T>(list));

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<T, WhereSource<T, LinkedListSource<T>>> Where<T>(this ArenaLinkedList<T> list, Func<T, bool> predicate) where T : unmanaged
        => list.AsQuery().Where(predicate);

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<T, WhereSource<T, TState, LinkedListSource<T>>> Where<T, TState>(this ArenaLinkedList<T> list, TState state, Func<TState, T, bool> predicate) where T : unmanaged
        => list.AsQuery().Where(state, predicate);

    /// <summary>Each item of <paramref name="list"/> turned into another by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<T, TResult, LinkedListSource<T>>> Select<T, TResult>(this ArenaLinkedList<T> list, Func<T, TResult> selector) where T : unmanaged
        => list.AsQuery().Select(selector);

    /// <summary>Each item of <paramref name="list"/> turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<T, TResult, TState, LinkedListSource<T>>> Select<T, TState, TResult>(this ArenaLinkedList<T> list, TState state, Func<TState, T, TResult> selector) where T : unmanaged
        => list.AsQuery().Select(state, selector);

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<T, WhereStructSource<T, TPredicate, LinkedListSource<T>>> Where<T, TPredicate>(this ArenaLinkedList<T> list, TPredicate predicate) where T : unmanaged
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => list.AsQuery().Where(predicate);

    // A Pool: its items (or, through Handles, their handles) in the order its
    // foreach gives, slot by slot, with the same Where and Select shortcuts.

    /// <summary>A query over the items of <paramref name="pool"/>, in the order its foreach gives their handles.</summary>
    public static Query<T, SlotSource<T, PoolSlots<T>>> AsQuery<T>(this Pool<T> pool) where T : unmanaged
    {
        PoolSlots<T> slots = new(pool);
        return new(new SlotSource<T, PoolSlots<T>>(slots, 0, slots.Length));
    }

    /// <summary>A query over the handles of a pool's items, as its foreach gives them.</summary>
    public static Query<Handle<T>, SlotSource<Handle<T>, PoolHandleSlots<T>>> AsQuery<T>(this PoolHandles<T> handles) where T : unmanaged
    {
        PoolHandleSlots<T> slots = new(handles.Pool);
        return new(new SlotSource<Handle<T>, PoolHandleSlots<T>>(slots, 0, slots.Length));
    }

    /// <summary>The items of <paramref name="pool"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<T, WhereSource<T, SlotSource<T, PoolSlots<T>>>> Where<T>(this Pool<T> pool, Func<T, bool> predicate) where T : unmanaged
        => pool.AsQuery().Where(predicate);

    /// <summary>The items of <paramref name="pool"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<T, WhereSource<T, TState, SlotSource<T, PoolSlots<T>>>> Where<T, TState>(this Pool<T> pool, TState state, Func<TState, T, bool> predicate) where T : unmanaged
        => pool.AsQuery().Where(state, predicate);

    /// <summary>Each item of <paramref name="pool"/> turned into another by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<T, TResult, SlotSource<T, PoolSlots<T>>>> Select<T, TResult>(this Pool<T> pool, Func<T, TResult> selector) where T : unmanaged
        => pool.AsQuery().Select(selector);

    /// <summary>Each item of <paramref name="pool"/> turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<T, TResult, TState, SlotSource<T, PoolSlots<T>>>> Select<T, TState, TResult>(this Pool<T> pool, TState state, Func<TState, T, TResult> selector) where T : unmanaged
        => pool.AsQuery().Select(state, selector);

    /// <summary>The items of <paramref name="pool"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<T, WhereStructSource<T, TPredicate, SlotSource<T, PoolSlots<T>>>> Where<T, TPredicate>(this Pool<T> pool, TPredicate predicate) where T : unmanaged
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => pool.AsQuery().Where(predicate);

    // A ScratchPool, as its Pool: its items (or, through Handles, their
    // handles) in the order its foreach gives, with the same shortcuts.

    /// <summary>A query over the items of <paramref name="pool"/>, in the order its foreach gives their handles.</summary>
    public static Query<T, SlotSource<T, PoolSlots<T>>> AsQuery<T>(this ScratchPool<T> pool) where T : unmanaged
        => pool.Pool.AsQuery();

    /// <summary>The items of <paramref name="pool"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<T, WhereSource<T, SlotSource<T, PoolSlots<T>>>> Where<T>(this ScratchPool<T> pool, Func<T, bool> predicate) where T : unmanaged
        => pool.Pool.AsQuery().Where(predicate);

    /// <summary>The items of <paramref name="pool"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<T, WhereSource<T, TState, SlotSource<T, PoolSlots<T>>>> Where<T, TState>(this ScratchPool<T> pool, TState state, Func<TState, T, bool> predicate) where T : unmanaged
        => pool.Pool.AsQuery().Where(state, predicate);

    /// <summary>Each item of <paramref name="pool"/> turned into another by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<T, TResult, SlotSource<T, PoolSlots<T>>>> Select<T, TResult>(this ScratchPool<T> pool, Func<T, TResult> selector) where T : unmanaged
        => pool.Pool.AsQuery().Select(selector);

    /// <summary>Each item of <paramref name="pool"/> turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<T, TResult, TState, SlotSource<T, PoolSlots<T>>>> Select<T, TState, TResult>(this ScratchPool<T> pool, TState state, Func<TState, T, TResult> selector) where T : unmanaged
        => pool.Pool.AsQuery().Select(state, selector);

    /// <summary>The items of <paramref name="pool"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<T, WhereStructSource<T, TPredicate, SlotSource<T, PoolSlots<T>>>> Where<T, TPredicate>(this ScratchPool<T> pool, TPredicate predicate) where T : unmanaged
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => pool.Pool.AsQuery().Where(predicate);

    // The scratch collections, as what they wrap: a ScratchList as its
    // ArenaList, a ScratchDict as its Dict, a ScratchHashSet as its
    // ArenaHashSet. They're ref structs, so their queries can't outlive the
    // Arena.Scratch callback that frees them.

    /// <summary>A query over the items of <paramref name="list"/>, as over its ArenaList.</summary>
    public static Query<T, ArenaListSource<T>> AsQuery<T>(this ScratchList<T> list) where T : unmanaged
        => list.List.AsQuery();

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<T, WhereSource<T, ArenaListSource<T>>> Where<T>(this ScratchList<T> list, Func<T, bool> predicate) where T : unmanaged
        => list.List.AsQuery().Where(predicate);

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<T, WhereSource<T, TState, ArenaListSource<T>>> Where<T, TState>(this ScratchList<T> list, TState state, Func<TState, T, bool> predicate) where T : unmanaged
        => list.List.AsQuery().Where(state, predicate);

    /// <summary>Each of the items of <paramref name="list"/> turned into another by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<T, TResult, ArenaListSource<T>>> Select<T, TResult>(this ScratchList<T> list, Func<T, TResult> selector) where T : unmanaged
        => list.List.AsQuery().Select(selector);

    /// <summary>Each of the items of <paramref name="list"/> turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<T, TResult, TState, ArenaListSource<T>>> Select<T, TState, TResult>(this ScratchList<T> list, TState state, Func<TState, T, TResult> selector) where T : unmanaged
        => list.List.AsQuery().Select(state, selector);

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<T, WhereStructSource<T, TPredicate, ArenaListSource<T>>> Where<T, TPredicate>(this ScratchList<T> list, TPredicate predicate) where T : unmanaged
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => list.List.AsQuery().Where(predicate);

    /// <summary>A query over the pairs of <paramref name="dict"/>, as over its Dict.</summary>
    public static Query<Dict<TKey, TValue>.Pair, SlotSource<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>> AsQuery<TKey, TValue>(this ScratchDict<TKey, TValue> dict)
        where TKey : unmanaged
        where TValue : unmanaged
        => dict.Map.AsQuery();

    /// <summary>The pairs of <paramref name="dict"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<Dict<TKey, TValue>.Pair, WhereSource<Dict<TKey, TValue>.Pair, SlotSource<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>>> Where<TKey, TValue>(this ScratchDict<TKey, TValue> dict, Func<Dict<TKey, TValue>.Pair, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        => dict.Map.AsQuery().Where(predicate);

    /// <summary>The pairs of <paramref name="dict"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<Dict<TKey, TValue>.Pair, WhereSource<Dict<TKey, TValue>.Pair, TState, SlotSource<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>>> Where<TKey, TValue, TState>(this ScratchDict<TKey, TValue> dict, TState state, Func<TState, Dict<TKey, TValue>.Pair, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        => dict.Map.AsQuery().Where(state, predicate);

    /// <summary>Each of the pairs of <paramref name="dict"/> turned into another by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<Dict<TKey, TValue>.Pair, TResult, SlotSource<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>>> Select<TKey, TValue, TResult>(this ScratchDict<TKey, TValue> dict, Func<Dict<TKey, TValue>.Pair, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        => dict.Map.AsQuery().Select(selector);

    /// <summary>Each of the pairs of <paramref name="dict"/> turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<Dict<TKey, TValue>.Pair, TResult, TState, SlotSource<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>>> Select<TKey, TValue, TState, TResult>(this ScratchDict<TKey, TValue> dict, TState state, Func<TState, Dict<TKey, TValue>.Pair, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        => dict.Map.AsQuery().Select(state, selector);

    /// <summary>The pairs of <paramref name="dict"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<Dict<TKey, TValue>.Pair, WhereStructSource<Dict<TKey, TValue>.Pair, TPredicate, SlotSource<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>>> Where<TKey, TValue, TPredicate>(this ScratchDict<TKey, TValue> dict, TPredicate predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        where TPredicate : struct, ISeqPredicate<Dict<TKey, TValue>.Pair>, allows ref struct
        => dict.Map.AsQuery().Where(predicate);

    /// <summary>A query over the items of <paramref name="set"/>, as over its ArenaHashSet.</summary>
    public static Query<T, SlotSource<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>> AsQuery<T>(this ScratchHashSet<T> set) where T : unmanaged
        => set.Set.AsQuery();

    /// <summary>The items of <paramref name="set"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<T, WhereSource<T, SlotSource<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>>> Where<T>(this ScratchHashSet<T> set, Func<T, bool> predicate) where T : unmanaged
        => set.Set.AsQuery().Where(predicate);

    /// <summary>The items of <paramref name="set"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<T, WhereSource<T, TState, SlotSource<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>>> Where<T, TState>(this ScratchHashSet<T> set, TState state, Func<TState, T, bool> predicate) where T : unmanaged
        => set.Set.AsQuery().Where(state, predicate);

    /// <summary>Each of the items of <paramref name="set"/> turned into another by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<T, TResult, SlotSource<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>>> Select<T, TResult>(this ScratchHashSet<T> set, Func<T, TResult> selector) where T : unmanaged
        => set.Set.AsQuery().Select(selector);

    /// <summary>Each of the items of <paramref name="set"/> turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<T, TResult, TState, SlotSource<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>>> Select<T, TState, TResult>(this ScratchHashSet<T> set, TState state, Func<TState, T, TResult> selector) where T : unmanaged
        => set.Set.AsQuery().Select(state, selector);

    /// <summary>The items of <paramref name="set"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<T, WhereStructSource<T, TPredicate, SlotSource<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>>> Where<T, TPredicate>(this ScratchHashSet<T> set, TPredicate predicate) where T : unmanaged
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => set.Set.AsQuery().Where(predicate);

    /// <summary>A query over the chars of <paramref name="text"/> so far, as over its AsSpan().</summary>
    public static Query<char, SpanSource<char>> AsQuery(this ScratchText text)
        => text.AsSpan().AsQuery();

    /// <summary>The chars of <paramref name="text"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<char, WhereSource<char, SpanSource<char>>> Where(this ScratchText text, Func<char, bool> predicate)
        => text.AsSpan().AsQuery().Where(predicate);

    /// <summary>The chars of <paramref name="text"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<char, WhereSource<char, TState, SpanSource<char>>> Where<TState>(this ScratchText text, TState state, Func<TState, char, bool> predicate)
        => text.AsSpan().AsQuery().Where(state, predicate);

    /// <summary>Each char of <paramref name="text"/> turned into something else by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<char, TResult, SpanSource<char>>> Select<TResult>(this ScratchText text, Func<char, TResult> selector)
        => text.AsSpan().AsQuery().Select(selector);

    /// <summary>Each char of <paramref name="text"/> turned into something else by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<char, TResult, TState, SpanSource<char>>> Select<TState, TResult>(this ScratchText text, TState state, Func<TState, char, TResult> selector)
        => text.AsSpan().AsQuery().Select(state, selector);

    /// <summary>The chars of <paramref name="text"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<char, WhereStructSource<char, TPredicate, SpanSource<char>>> Where<TPredicate>(this ScratchText text, TPredicate predicate)
        where TPredicate : struct, ISeqPredicate<char>, allows ref struct
        => text.AsSpan().AsQuery().Where(predicate);

    // A StrBuilder's chars, as a ScratchText's: through its AsSpan().

    /// <summary>A query over the chars of <paramref name="text"/> so far, as over its AsSpan().</summary>
    public static Query<char, SpanSource<char>> AsQuery(this StrBuilder text)
        => text.AsSpan().AsQuery();

    /// <summary>The chars of <paramref name="text"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<char, WhereSource<char, SpanSource<char>>> Where(this StrBuilder text, Func<char, bool> predicate)
        => text.AsSpan().AsQuery().Where(predicate);

    /// <summary>The chars of <paramref name="text"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<char, WhereSource<char, TState, SpanSource<char>>> Where<TState>(this StrBuilder text, TState state, Func<TState, char, bool> predicate)
        => text.AsSpan().AsQuery().Where(state, predicate);

    /// <summary>Each char of <paramref name="text"/> turned into something else by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<char, TResult, SpanSource<char>>> Select<TResult>(this StrBuilder text, Func<char, TResult> selector)
        => text.AsSpan().AsQuery().Select(selector);

    /// <summary>Each char of <paramref name="text"/> turned into something else by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<char, TResult, TState, SpanSource<char>>> Select<TState, TResult>(this StrBuilder text, TState state, Func<TState, char, TResult> selector)
        => text.AsSpan().AsQuery().Select(state, selector);

    /// <summary>The chars of <paramref name="text"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<char, WhereStructSource<char, TPredicate, SpanSource<char>>> Where<TPredicate>(this StrBuilder text, TPredicate predicate)
        where TPredicate : struct, ISeqPredicate<char>, allows ref struct
        => text.AsSpan().AsQuery().Where(predicate);

    /// <summary>A query over the pairs of <paramref name="dict"/>, in the order foreach gives. As with foreach, don't add or remove meanwhile: items move.</summary>
    public static Query<StrDict<TValue>.Pair, SlotSource<StrDict<TValue>.Pair, StrDictSlots<TValue>>> AsQuery<TValue>(this StrDict<TValue> dict)
    {
        StrDictSlots<TValue> slots = new(dict);
        return new(new SlotSource<StrDict<TValue>.Pair, StrDictSlots<TValue>>(slots, 0, slots.Length));
    }

    /// <summary>The pairs of <paramref name="dict"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<StrDict<TValue>.Pair, WhereSource<StrDict<TValue>.Pair, SlotSource<StrDict<TValue>.Pair, StrDictSlots<TValue>>>> Where<TValue>(this StrDict<TValue> dict, Func<StrDict<TValue>.Pair, bool> predicate)
        => dict.AsQuery().Where(predicate);

    /// <summary>The pairs of <paramref name="dict"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<StrDict<TValue>.Pair, WhereSource<StrDict<TValue>.Pair, TState, SlotSource<StrDict<TValue>.Pair, StrDictSlots<TValue>>>> Where<TValue, TState>(this StrDict<TValue> dict, TState state, Func<TState, StrDict<TValue>.Pair, bool> predicate)
        => dict.AsQuery().Where(state, predicate);

    /// <summary>Each pair of <paramref name="dict"/> turned into something else by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<StrDict<TValue>.Pair, TResult, SlotSource<StrDict<TValue>.Pair, StrDictSlots<TValue>>>> Select<TValue, TResult>(this StrDict<TValue> dict, Func<StrDict<TValue>.Pair, TResult> selector)
        => dict.AsQuery().Select(selector);

    /// <summary>Each pair of <paramref name="dict"/> turned into something else by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<StrDict<TValue>.Pair, TResult, TState, SlotSource<StrDict<TValue>.Pair, StrDictSlots<TValue>>>> Select<TValue, TState, TResult>(this StrDict<TValue> dict, TState state, Func<TState, StrDict<TValue>.Pair, TResult> selector)
        => dict.AsQuery().Select(state, selector);

    /// <summary>The pairs of <paramref name="dict"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<StrDict<TValue>.Pair, WhereStructSource<StrDict<TValue>.Pair, TPredicate, SlotSource<StrDict<TValue>.Pair, StrDictSlots<TValue>>>> Where<TValue, TPredicate>(this StrDict<TValue> dict, TPredicate predicate)
        where TPredicate : struct, ISeqPredicate<StrDict<TValue>.Pair>, allows ref struct
        => dict.AsQuery().Where(predicate);

    // A string's chars, over its span, so a query straight over it gets
    // vectors. A null string throws, as .NET's LINQ does.

    /// <summary>A query over the chars of <paramref name="text"/>.</summary>
    public static Query<char, SpanSource<char>> AsQuery(this string text)
        => NotNullText(text).AsSpan().AsQuery();

    internal static string NotNullText(string text)
    {
        if (text == null)
            throw new ArgumentNullException("source");
        return text;
    }

    /// <summary>A query over the keys in a Dict, in the order its foreach gives.</summary>
    public static Query<TKey, SlotSource<TKey, DictKeySlots<TKey, TValue, TComparer>>> AsQuery<TKey, TValue, TComparer>(this DictKeys<TKey, TValue, TComparer> keys)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
    {
        DictKeySlots<TKey, TValue, TComparer> slots = new(keys.Dict);
        return new(new SlotSource<TKey, DictKeySlots<TKey, TValue, TComparer>>(slots, 0, slots.Length));
    }

    /// <summary>The keys in a Dict that <paramref name="predicate"/> accepts.</summary>
    public static Query<TKey, WhereSource<TKey, SlotSource<TKey, DictKeySlots<TKey, TValue, TComparer>>>> Where<TKey, TValue, TComparer>(this DictKeys<TKey, TValue, TComparer> keys, Func<TKey, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => keys.AsQuery().Where(predicate);

    /// <summary>The keys in a Dict that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<TKey, WhereSource<TKey, TState, SlotSource<TKey, DictKeySlots<TKey, TValue, TComparer>>>> Where<TKey, TValue, TComparer, TState>(this DictKeys<TKey, TValue, TComparer> keys, TState state, Func<TState, TKey, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => keys.AsQuery().Where(state, predicate);

    /// <summary>Each of the keys in a Dict turned into something else by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<TKey, TResult, SlotSource<TKey, DictKeySlots<TKey, TValue, TComparer>>>> Select<TKey, TValue, TComparer, TResult>(this DictKeys<TKey, TValue, TComparer> keys, Func<TKey, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => keys.AsQuery().Select(selector);

    /// <summary>Each of the keys in a Dict turned into something else by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<TKey, TResult, TState, SlotSource<TKey, DictKeySlots<TKey, TValue, TComparer>>>> Select<TKey, TValue, TComparer, TState, TResult>(this DictKeys<TKey, TValue, TComparer> keys, TState state, Func<TState, TKey, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => keys.AsQuery().Select(state, selector);

    /// <summary>The keys in a Dict that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<TKey, WhereStructSource<TKey, TPredicate, SlotSource<TKey, DictKeySlots<TKey, TValue, TComparer>>>> Where<TKey, TValue, TComparer, TPredicate>(this DictKeys<TKey, TValue, TComparer> keys, TPredicate predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        where TPredicate : struct, ISeqPredicate<TKey>, allows ref struct
        => keys.AsQuery().Where(predicate);

    /// <summary>A query over the values in a Dict, in the order its foreach gives.</summary>
    public static Query<TValue, SlotSource<TValue, DictValueSlots<TKey, TValue, TComparer>>> AsQuery<TKey, TValue, TComparer>(this DictValues<TKey, TValue, TComparer> values)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
    {
        DictValueSlots<TKey, TValue, TComparer> slots = new(values.Dict);
        return new(new SlotSource<TValue, DictValueSlots<TKey, TValue, TComparer>>(slots, 0, slots.Length));
    }

    /// <summary>The values in a Dict that <paramref name="predicate"/> accepts.</summary>
    public static Query<TValue, WhereSource<TValue, SlotSource<TValue, DictValueSlots<TKey, TValue, TComparer>>>> Where<TKey, TValue, TComparer>(this DictValues<TKey, TValue, TComparer> values, Func<TValue, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => values.AsQuery().Where(predicate);

    /// <summary>The values in a Dict that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<TValue, WhereSource<TValue, TState, SlotSource<TValue, DictValueSlots<TKey, TValue, TComparer>>>> Where<TKey, TValue, TComparer, TState>(this DictValues<TKey, TValue, TComparer> values, TState state, Func<TState, TValue, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => values.AsQuery().Where(state, predicate);

    /// <summary>Each of the values in a Dict turned into something else by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<TValue, TResult, SlotSource<TValue, DictValueSlots<TKey, TValue, TComparer>>>> Select<TKey, TValue, TComparer, TResult>(this DictValues<TKey, TValue, TComparer> values, Func<TValue, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => values.AsQuery().Select(selector);

    /// <summary>Each of the values in a Dict turned into something else by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<TValue, TResult, TState, SlotSource<TValue, DictValueSlots<TKey, TValue, TComparer>>>> Select<TKey, TValue, TComparer, TState, TResult>(this DictValues<TKey, TValue, TComparer> values, TState state, Func<TState, TValue, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => values.AsQuery().Select(state, selector);

    /// <summary>The values in a Dict that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<TValue, WhereStructSource<TValue, TPredicate, SlotSource<TValue, DictValueSlots<TKey, TValue, TComparer>>>> Where<TKey, TValue, TComparer, TPredicate>(this DictValues<TKey, TValue, TComparer> values, TPredicate predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        where TPredicate : struct, ISeqPredicate<TValue>, allows ref struct
        => values.AsQuery().Where(predicate);

    /// <summary>A query over the keys in a ScratchDict, as over its Dict's.</summary>
    public static Query<TKey, SlotSource<TKey, DictKeySlots<TKey, TValue, DefaultEqualityComparer<TKey>>>> AsQuery<TKey, TValue>(this ScratchDictKeys<TKey, TValue> keys)
        where TKey : unmanaged
        where TValue : unmanaged
        => keys.Keys.AsQuery();

    /// <summary>The keys in a ScratchDict that <paramref name="predicate"/> accepts.</summary>
    public static Query<TKey, WhereSource<TKey, SlotSource<TKey, DictKeySlots<TKey, TValue, DefaultEqualityComparer<TKey>>>>> Where<TKey, TValue>(this ScratchDictKeys<TKey, TValue> keys, Func<TKey, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        => keys.Keys.AsQuery().Where(predicate);

    /// <summary>The keys in a ScratchDict that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<TKey, WhereSource<TKey, TState, SlotSource<TKey, DictKeySlots<TKey, TValue, DefaultEqualityComparer<TKey>>>>> Where<TKey, TValue, TState>(this ScratchDictKeys<TKey, TValue> keys, TState state, Func<TState, TKey, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        => keys.Keys.AsQuery().Where(state, predicate);

    /// <summary>Each of the keys in a ScratchDict turned into something else by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<TKey, TResult, SlotSource<TKey, DictKeySlots<TKey, TValue, DefaultEqualityComparer<TKey>>>>> Select<TKey, TValue, TResult>(this ScratchDictKeys<TKey, TValue> keys, Func<TKey, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        => keys.Keys.AsQuery().Select(selector);

    /// <summary>Each of the keys in a ScratchDict turned into something else by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<TKey, TResult, TState, SlotSource<TKey, DictKeySlots<TKey, TValue, DefaultEqualityComparer<TKey>>>>> Select<TKey, TValue, TState, TResult>(this ScratchDictKeys<TKey, TValue> keys, TState state, Func<TState, TKey, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        => keys.Keys.AsQuery().Select(state, selector);

    /// <summary>The keys in a ScratchDict that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<TKey, WhereStructSource<TKey, TPredicate, SlotSource<TKey, DictKeySlots<TKey, TValue, DefaultEqualityComparer<TKey>>>>> Where<TKey, TValue, TPredicate>(this ScratchDictKeys<TKey, TValue> keys, TPredicate predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        where TPredicate : struct, ISeqPredicate<TKey>, allows ref struct
        => keys.Keys.AsQuery().Where(predicate);

    /// <summary>A query over the values in a ScratchDict, as over its Dict's.</summary>
    public static Query<TValue, SlotSource<TValue, DictValueSlots<TKey, TValue, DefaultEqualityComparer<TKey>>>> AsQuery<TKey, TValue>(this ScratchDictValues<TKey, TValue> values)
        where TKey : unmanaged
        where TValue : unmanaged
        => values.Values.AsQuery();

    /// <summary>The values in a ScratchDict that <paramref name="predicate"/> accepts.</summary>
    public static Query<TValue, WhereSource<TValue, SlotSource<TValue, DictValueSlots<TKey, TValue, DefaultEqualityComparer<TKey>>>>> Where<TKey, TValue>(this ScratchDictValues<TKey, TValue> values, Func<TValue, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        => values.Values.AsQuery().Where(predicate);

    /// <summary>The values in a ScratchDict that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<TValue, WhereSource<TValue, TState, SlotSource<TValue, DictValueSlots<TKey, TValue, DefaultEqualityComparer<TKey>>>>> Where<TKey, TValue, TState>(this ScratchDictValues<TKey, TValue> values, TState state, Func<TState, TValue, bool> predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        => values.Values.AsQuery().Where(state, predicate);

    /// <summary>Each of the values in a ScratchDict turned into something else by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<TValue, TResult, SlotSource<TValue, DictValueSlots<TKey, TValue, DefaultEqualityComparer<TKey>>>>> Select<TKey, TValue, TResult>(this ScratchDictValues<TKey, TValue> values, Func<TValue, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        => values.Values.AsQuery().Select(selector);

    /// <summary>Each of the values in a ScratchDict turned into something else by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<TValue, TResult, TState, SlotSource<TValue, DictValueSlots<TKey, TValue, DefaultEqualityComparer<TKey>>>>> Select<TKey, TValue, TState, TResult>(this ScratchDictValues<TKey, TValue> values, TState state, Func<TState, TValue, TResult> selector)
        where TKey : unmanaged
        where TValue : unmanaged
        => values.Values.AsQuery().Select(state, selector);

    /// <summary>The values in a ScratchDict that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<TValue, WhereStructSource<TValue, TPredicate, SlotSource<TValue, DictValueSlots<TKey, TValue, DefaultEqualityComparer<TKey>>>>> Where<TKey, TValue, TPredicate>(this ScratchDictValues<TKey, TValue> values, TPredicate predicate)
        where TKey : unmanaged
        where TValue : unmanaged
        where TPredicate : struct, ISeqPredicate<TValue>, allows ref struct
        => values.Values.AsQuery().Where(predicate);

    /// <summary>A query over the keys in a StrDict, in the order its foreach gives.</summary>
    public static Query<string, SlotSource<string, StrDictKeySlots<TValue>>> AsQuery<TValue>(this StrDictKeys<TValue> keys)
    {
        StrDictKeySlots<TValue> slots = new(keys.Dict);
        return new(new SlotSource<string, StrDictKeySlots<TValue>>(slots, 0, slots.Length));
    }

    /// <summary>The keys in a StrDict that <paramref name="predicate"/> accepts.</summary>
    public static Query<string, WhereSource<string, SlotSource<string, StrDictKeySlots<TValue>>>> Where<TValue>(this StrDictKeys<TValue> keys, Func<string, bool> predicate)
        => keys.AsQuery().Where(predicate);

    /// <summary>The keys in a StrDict that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<string, WhereSource<string, TState, SlotSource<string, StrDictKeySlots<TValue>>>> Where<TValue, TState>(this StrDictKeys<TValue> keys, TState state, Func<TState, string, bool> predicate)
        => keys.AsQuery().Where(state, predicate);

    /// <summary>Each of the keys in a StrDict turned into something else by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<string, TResult, SlotSource<string, StrDictKeySlots<TValue>>>> Select<TValue, TResult>(this StrDictKeys<TValue> keys, Func<string, TResult> selector)
        => keys.AsQuery().Select(selector);

    /// <summary>Each of the keys in a StrDict turned into something else by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<string, TResult, TState, SlotSource<string, StrDictKeySlots<TValue>>>> Select<TValue, TState, TResult>(this StrDictKeys<TValue> keys, TState state, Func<TState, string, TResult> selector)
        => keys.AsQuery().Select(state, selector);

    /// <summary>The keys in a StrDict that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<string, WhereStructSource<string, TPredicate, SlotSource<string, StrDictKeySlots<TValue>>>> Where<TValue, TPredicate>(this StrDictKeys<TValue> keys, TPredicate predicate)
        where TPredicate : struct, ISeqPredicate<string>, allows ref struct
        => keys.AsQuery().Where(predicate);

    /// <summary>A query over the values in a StrDict, in the order its foreach gives.</summary>
    public static Query<TValue, SlotSource<TValue, StrDictValueSlots<TValue>>> AsQuery<TValue>(this StrDictValues<TValue> values)
    {
        StrDictValueSlots<TValue> slots = new(values.Dict);
        return new(new SlotSource<TValue, StrDictValueSlots<TValue>>(slots, 0, slots.Length));
    }

    /// <summary>The values in a StrDict that <paramref name="predicate"/> accepts.</summary>
    public static Query<TValue, WhereSource<TValue, SlotSource<TValue, StrDictValueSlots<TValue>>>> Where<TValue>(this StrDictValues<TValue> values, Func<TValue, bool> predicate)
        => values.AsQuery().Where(predicate);

    /// <summary>The values in a StrDict that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<TValue, WhereSource<TValue, TState, SlotSource<TValue, StrDictValueSlots<TValue>>>> Where<TValue, TState>(this StrDictValues<TValue> values, TState state, Func<TState, TValue, bool> predicate)
        => values.AsQuery().Where(state, predicate);

    /// <summary>Each of the values in a StrDict turned into something else by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<TValue, TResult, SlotSource<TValue, StrDictValueSlots<TValue>>>> Select<TValue, TResult>(this StrDictValues<TValue> values, Func<TValue, TResult> selector)
        => values.AsQuery().Select(selector);

    /// <summary>Each of the values in a StrDict turned into something else by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<TValue, TResult, TState, SlotSource<TValue, StrDictValueSlots<TValue>>>> Select<TValue, TState, TResult>(this StrDictValues<TValue> values, TState state, Func<TState, TValue, TResult> selector)
        => values.AsQuery().Select(state, selector);

    /// <summary>The values in a StrDict that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<TValue, WhereStructSource<TValue, TPredicate, SlotSource<TValue, StrDictValueSlots<TValue>>>> Where<TValue, TPredicate>(this StrDictValues<TValue> values, TPredicate predicate)
        where TPredicate : struct, ISeqPredicate<TValue>, allows ref struct
        => values.AsQuery().Where(predicate);

    /// <summary>A query over the references in <paramref name="list"/>, in order, read with Get.</summary>
    public static Query<T, RefListSource<T>> AsQuery<T>(this RefList<T> list) where T : class?
        => new(new RefListSource<T>(list, 0, int.MaxValue));

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<T, WhereSource<T, RefListSource<T>>> Where<T>(this RefList<T> list, Func<T, bool> predicate) where T : class?
        => list.AsQuery().Where(predicate);

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<T, WhereSource<T, TState, RefListSource<T>>> Where<T, TState>(this RefList<T> list, TState state, Func<TState, T, bool> predicate) where T : class?
        => list.AsQuery().Where(state, predicate);

    /// <summary>Each item of <paramref name="list"/> turned into something else by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<T, TResult, RefListSource<T>>> Select<T, TResult>(this RefList<T> list, Func<T, TResult> selector) where T : class?
        => list.AsQuery().Select(selector);

    /// <summary>Each item of <paramref name="list"/> turned into something else by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<T, TResult, TState, RefListSource<T>>> Select<T, TState, TResult>(this RefList<T> list, TState state, Func<TState, T, TResult> selector) where T : class?
        => list.AsQuery().Select(state, selector);

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<T, WhereStructSource<T, TPredicate, RefListSource<T>>> Where<T, TPredicate>(this RefList<T> list, TPredicate predicate) where T : class?
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => list.AsQuery().Where(predicate);

    /// <summary>A query over the references in <paramref name="list"/>, as over its RefList; it can't outlive the callback.</summary>
    public static Query<T, RefListSource<T>> AsQuery<T>(this ScratchRefList<T> list) where T : class?
        => list.List.AsQuery();

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/> accepts.</summary>
    public static Query<T, WhereSource<T, RefListSource<T>>> Where<T>(this ScratchRefList<T> list, Func<T, bool> predicate) where T : class?
        => list.List.AsQuery().Where(predicate);

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it.</summary>
    public static Query<T, WhereSource<T, TState, RefListSource<T>>> Where<T, TState>(this ScratchRefList<T> list, TState state, Func<TState, T, bool> predicate) where T : class?
        => list.List.AsQuery().Where(state, predicate);

    /// <summary>Each item of <paramref name="list"/> turned into something else by <paramref name="selector"/>.</summary>
    public static Query<TResult, SelectSource<T, TResult, RefListSource<T>>> Select<T, TResult>(this ScratchRefList<T> list, Func<T, TResult> selector) where T : class?
        => list.List.AsQuery().Select(selector);

    /// <summary>Each item of <paramref name="list"/> turned into something else by <paramref name="selector"/>, with <paramref name="state"/> passed to it.</summary>
    public static Query<TResult, SelectSource<T, TResult, TState, RefListSource<T>>> Select<T, TState, TResult>(this ScratchRefList<T> list, TState state, Func<TState, T, TResult> selector) where T : class?
        => list.List.AsQuery().Select(state, selector);

    /// <summary>The items of <paramref name="list"/> that <paramref name="predicate"/>, a struct, accepts.</summary>
    public static Query<T, WhereStructSource<T, TPredicate, RefListSource<T>>> Where<T, TPredicate>(this ScratchRefList<T> list, TPredicate predicate) where T : class?
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => list.List.AsQuery().Where(predicate);

    /// <summary>The <paramref name="count"/> numbers from <paramref name="start"/> up.</summary>
    public static Query<int, RangeSource> Range(int start, int count)
    {
        // As .NET: no negative count, and no numbers past int.MaxValue.
        if (count < 0 || (long)start + count - 1 > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(count));
        return new(new RangeSource(start, count));
    }

    /// <summary>The sum of the items. Throws an OverflowException if it doesn't fit in an int, as .NET's Sum does.</summary>
    public static int Sum<TSource>(this Query<int, TSource> query) where TSource : ISeqSource<int>, allows ref struct
    {
        // Straight over a span, in vector lanes as on .NET (SeqSimd).
        ReadOnlySpan<int> span;
        bool spanned;
        // SAFETY: read at once by SeqSimd.SumInts, which runs none of the caller's code.
        unsafe { spanned = query.TryGetSpan(out span); }
        if (spanned)
            return SeqSimd.SumInts(span);
        int sum = 0;
        foreach (int item in query)
        {
            int next = sum + item;
            // Overflow: both inputs have the same sign and the result doesn't.
            if (((sum ^ next) & (item ^ next)) < 0)
                ThrowOverflow();
            sum = next;
        }
        return sum;
    }

    /// <summary>The sum of the items. Throws an OverflowException if it doesn't fit in a long, as .NET's Sum does.</summary>
    public static long Sum<TSource>(this Query<long, TSource> query) where TSource : ISeqSource<long>, allows ref struct
    {
        ReadOnlySpan<long> span;
        bool spanned;
        // SAFETY: read at once by SeqSimd.SumLongs, which runs none of the caller's code.
        unsafe { spanned = query.TryGetSpan(out span); }
        if (spanned)
            return SeqSimd.SumLongs(span);
        long sum = 0;
        foreach (long item in query)
        {
            long next = sum + item;
            if (((sum ^ next) & (item ^ next)) < 0)
                ThrowOverflow();
            sum = next;
        }
        return sum;
    }

    // The items left in a source whose position is `at` (one before the
    // next item; it starts one before the first) and which ends before `end`.
    internal static int Left(int end, int at) => at >= end - 1 ? 0 : end - 1 - at;

    internal static void ThrowNoElements() => throw new InvalidOperationException("Sequence contains no elements");

    /// <summary>The sum of the items.</summary>
    public static double Sum<TSource>(this Query<double, TSource> query) where TSource : ISeqSource<double>, allows ref struct
    {
        double sum = 0;
        foreach (double item in query)
            sum += item;
        return sum;
    }

    /// <summary>The smallest item. Throws an InvalidOperationException if there are none, as .NET's Min does.</summary>
    public static int Min<TSource>(this Query<int, TSource> query) where TSource : ISeqSource<int>, allows ref struct
    {
        ReadOnlySpan<int> span;
        bool spanned;
        // SAFETY: read at once by SeqSimd.MinInts, which runs none of the caller's code.
        unsafe { spanned = query.TryGetSpan(out span); }
        if (spanned)
            return SeqSimd.MinInts(span);
        if (!query.MoveNext())
            ThrowNoElements();
        int min = query.Current;
        while (query.MoveNext())
            min = Math.Min(min, query.Current);
        return min;
    }

    /// <summary>The largest item. Throws an InvalidOperationException if there are none, as .NET's Max does.</summary>
    public static int Max<TSource>(this Query<int, TSource> query) where TSource : ISeqSource<int>, allows ref struct
    {
        ReadOnlySpan<int> span;
        bool spanned;
        // SAFETY: read at once by SeqSimd.MaxInts, which runs none of the caller's code.
        unsafe { spanned = query.TryGetSpan(out span); }
        if (spanned)
            return SeqSimd.MaxInts(span);
        if (!query.MoveNext())
            ThrowNoElements();
        int max = query.Current;
        while (query.MoveNext())
            max = Math.Max(max, query.Current);
        return max;
    }

    /// <summary>The smallest item. Throws an InvalidOperationException if there are none, as .NET's Min does.</summary>
    public static long Min<TSource>(this Query<long, TSource> query) where TSource : ISeqSource<long>, allows ref struct
    {
        ReadOnlySpan<long> span;
        bool spanned;
        // SAFETY: read at once by SeqSimd.MinLongs, which runs none of the caller's code.
        unsafe { spanned = query.TryGetSpan(out span); }
        if (spanned)
            return SeqSimd.MinLongs(span);
        if (!query.MoveNext())
            ThrowNoElements();
        long min = query.Current;
        while (query.MoveNext())
            min = Math.Min(min, query.Current);
        return min;
    }

    /// <summary>The largest item. Throws an InvalidOperationException if there are none, as .NET's Max does.</summary>
    public static long Max<TSource>(this Query<long, TSource> query) where TSource : ISeqSource<long>, allows ref struct
    {
        ReadOnlySpan<long> span;
        bool spanned;
        // SAFETY: read at once by SeqSimd.MaxLongs, which runs none of the caller's code.
        unsafe { spanned = query.TryGetSpan(out span); }
        if (spanned)
            return SeqSimd.MaxLongs(span);
        if (!query.MoveNext())
            ThrowNoElements();
        long max = query.Current;
        while (query.MoveNext())
            max = Math.Max(max, query.Current);
        return max;
    }

    /// <summary>
    /// The smallest item; NaN if any item is NaN, as on .NET, which orders
    /// NaN below every number. Throws an InvalidOperationException if there are none.
    /// </summary>
    public static double Min<TSource>(this Query<double, TSource> query) where TSource : ISeqSource<double>, allows ref struct
    {
        if (!query.MoveNext())
            ThrowNoElements();
        double min = query.Current;
        if (double.IsNaN(min))
            return min;
        while (query.MoveNext())
        {
            double x = query.Current;
            if (x < min)
                min = x;
            else if (double.IsNaN(x))
                return x;
        }
        return min;
    }

    /// <summary>
    /// The largest item, leaving out NaN unless every item is NaN, as on
    /// .NET. Throws an InvalidOperationException if there are none.
    /// </summary>
    public static double Max<TSource>(this Query<double, TSource> query) where TSource : ISeqSource<double>, allows ref struct
    {
        if (!query.MoveNext())
            ThrowNoElements();
        double max = query.Current;
        while (double.IsNaN(max))
        {
            if (!query.MoveNext())
                return max;
            max = query.Current;
        }
        while (query.MoveNext())
        {
            double x = query.Current;
            if (x > max)
                max = x;
        }
        return max;
    }

    /// <summary>
    /// The items grouped by the key <paramref name="keySelector"/> gives each,
    /// as a list in <paramref name="arena"/> with one <see cref="Group{TKey, T}"/>
    /// per key, in the order the keys first appear. A not-created list if the
    /// arena is out of memory.
    /// </summary>
    public static ArenaList<Group<TKey, T>> GroupBy<T, TKey, TSource>(this Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector)
        where T : unmanaged where TKey : unmanaged where TSource : ISeqSource<T>, allows ref struct
        => Build<T, TKey, T, IdentitySelector<T>, TSource>(ref query, arena, keySelector, default).List;

    /// <summary>
    /// The items grouped by key, as the other GroupBy, each turned into the
    /// group's element by <paramref name="elementSelector"/>.
    /// </summary>
    public static ArenaList<Group<TKey, TElement>> GroupBy<T, TKey, TElement, TSource>(this Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector, Func<T, TElement> elementSelector)
        where TKey : unmanaged where TElement : unmanaged where TSource : ISeqSource<T>, allows ref struct
        => Build<T, TKey, TElement, FuncSelector<T, TElement>, TSource>(ref query, arena, keySelector, new(elementSelector)).List;

    /// <summary>
    /// The items grouped by the key <paramref name="keySelector"/> gives, as
    /// GroupBy, in a lookup that also finds a key's items: lookup[key].
    /// A not-created lookup if the arena is out of memory.
    /// </summary>
    public static ArenaLookup<TKey, T> ToLookup<T, TKey, TSource>(this Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector)
        where T : unmanaged where TKey : unmanaged where TSource : ISeqSource<T>, allows ref struct
        => Build<T, TKey, T, IdentitySelector<T>, TSource>(ref query, arena, keySelector, default);

    /// <summary>The items grouped by key in a lookup, as the other ToLookup, each turned into the group's element by <paramref name="elementSelector"/>.</summary>
    public static ArenaLookup<TKey, TElement> ToLookup<T, TKey, TElement, TSource>(this Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector, Func<T, TElement> elementSelector)
        where TKey : unmanaged where TElement : unmanaged where TSource : ISeqSource<T>, allows ref struct
        => Build<T, TKey, TElement, FuncSelector<T, TElement>, TSource>(ref query, arena, keySelector, new(elementSelector));

    // GroupBy and ToLookup: the groups in the order their keys first appear,
    // and where each key's group is.
    static ArenaLookup<TKey, TElement> Build<T, TKey, TElement, TSelector, TSource>(ref Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector, TSelector elementSelector)
        where TKey : unmanaged where TElement : unmanaged where TSelector : struct, ISeqSelector<T, TElement>
        where TSource : ISeqSource<T>, allows ref struct
    {
        ArenaList<Group<TKey, TElement>> groups = ArenaList<Group<TKey, TElement>>.Create(arena);
        Dict<TKey, int> indexOf = Dict<TKey, int>.Create(arena);
        // Both, even with no items, when the loop below checks nothing.
        if (!groups.IsCreated || !indexOf.IsCreated)
            return default;
        foreach (T item in query)
        {
            TKey key = keySelector(item);
            if (!indexOf.TryGet(key, out int index))
            {
                index = groups.Count;
                Group<TKey, TElement> group = new() { Key = key, Items = ArenaList<TElement>.Create(arena, 4) };
                if (!groups.Add(group) || !indexOf.Set(key, index))
                    return default;
            }
            if (!groups.Get(index).Items.Add(elementSelector.Invoke(item)))
                return default;
        }
        return new ArenaLookup<TKey, TElement>(groups, indexOf);
    }

    /// <summary>
    /// The items, each once: the first of equal ones, compared with
    /// EqualityComparer&lt;T&gt;.Default, in their order, as .NET's Distinct.
    /// The ones seen so far are kept in a set in <paramref name="arena"/>, as
    /// the query runs; if the arena runs out of memory, it throws an
    /// OutOfMemoryException.
    /// </summary>
    public static Query<T, DistinctSource<T, T, IdentitySelector<T>, TSource>> Distinct<T, TSource>(this Query<T, TSource> query, Arena arena)
        where T : unmanaged where TSource : ISeqSource<T>, allows ref struct
        => new(new DistinctSource<T, T, IdentitySelector<T>, TSource>(query.Source, arena, default));

    /// <summary>
    /// The items, one for each key <paramref name="keySelector"/> gives: the
    /// first with it, in their order, as .NET's DistinctBy. The keys seen so
    /// far are kept in <paramref name="arena"/>; see Distinct.
    /// </summary>
    public static Query<T, DistinctSource<T, TKey, FuncSelector<T, TKey>, TSource>> DistinctBy<T, TKey, TSource>(this Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector)
        where TKey : unmanaged where TSource : ISeqSource<T>, allows ref struct
        => new(new DistinctSource<T, TKey, FuncSelector<T, TKey>, TSource>(query.Source, arena, new(keySelector)));

    // Join and GroupJoin: on the first MoveNext the inner items are grouped
    // by key in the arena (a lookup, as .NET builds), every inner key first;
    // then the outer items are read one at a time. Keys compare by
    // EqualityComparer<TKey>.Default. (.NET's null keys match nothing; an
    // unmanaged key is never null.) Each run builds its own lookup; an arena
    // that runs out throws an OutOfMemoryException.

    /// <summary>
    /// For each item, <paramref name="resultSelector"/> of it with each item of
    /// <paramref name="inner"/> whose key is equal, in the order of the items,
    /// then of the inner ones: .NET's Join (an inner join).
    /// </summary>
    public static Query<TResult, JoinSource<T, TSource, TInner, TInnerSource, TKey, TResult>> Join<T, TSource, TInner, TInnerSource, TKey, TResult>(this Query<T, TSource> outer, Arena arena, Query<TInner, TInnerSource> inner, Func<T, TKey> outerKeySelector, Func<TInner, TKey> innerKeySelector, Func<T, TInner, TResult> resultSelector)
        where TInner : unmanaged where TKey : unmanaged
        where TSource : ISeqSource<T>, allows ref struct where TInnerSource : ISeqSource<TInner>, allows ref struct
        => new(new JoinSource<T, TSource, TInner, TInnerSource, TKey, TResult>(outer.Source, inner.Source, arena, outerKeySelector, innerKeySelector, resultSelector));

    /// <summary>
    /// For each item, <paramref name="resultSelector"/> of it and the items of
    /// <paramref name="inner"/> whose key is equal (none, for an item without
    /// a match), in their order: .NET's GroupJoin. The inner items are passed
    /// read only, as other items with the same key get them too.
    /// </summary>
    public static Query<TResult, GroupJoinSource<T, TSource, TInner, TInnerSource, TKey, TResult>> GroupJoin<T, TSource, TInner, TInnerSource, TKey, TResult>(this Query<T, TSource> outer, Arena arena, Query<TInner, TInnerSource> inner, Func<T, TKey> outerKeySelector, Func<TInner, TKey> innerKeySelector, Func<T, ReadOnlyArenaList<TInner>, TResult> resultSelector)
        where TInner : unmanaged where TKey : unmanaged
        where TSource : ISeqSource<T>, allows ref struct where TInnerSource : ISeqSource<TInner>, allows ref struct
        => new(new GroupJoinSource<T, TSource, TInner, TInnerSource, TKey, TResult>(outer.Source, inner.Source, arena, outerKeySelector, innerKeySelector, resultSelector));

    // The inner items' lookup for Join and GroupJoin, built when a run starts.
    internal static ArenaLookup<TKey, TInner> JoinLookup<TInner, TInnerSource, TKey>(TInnerSource inner, Arena arena, Func<TInner, TKey> innerKeySelector)
        where TInner : unmanaged where TKey : unmanaged where TInnerSource : ISeqSource<TInner>, allows ref struct
    {
        Query<TInner, TInnerSource> items = new(inner);
        ArenaLookup<TKey, TInner> lookup = Build<TInner, TKey, TInner, IdentitySelector<TInner>, TInnerSource>(ref items, arena, innerKeySelector, default);
        if (!lookup.IsCreated)
            throw new OutOfMemoryException();
        return lookup;
    }

    // OrderBy and its kin: on the first MoveNext the items are copied into
    // the arena, each level's keys computed once per item (as .NET does),
    // and their positions sorted by key, then by position, so the order is
    // stable as .NET's. Each run sorts afresh (a run works on a copy of the
    // query). If the arena runs out, the run throws an OutOfMemoryException.
    // Unlike .NET's, Count and First of an ordered query run the key
    // selectors too (never fewer times than .NET, as everywhere in Seq).

    /// <summary>The items ordered by the key <paramref name="keySelector"/> gives, smallest first (Comparer&lt;TKey&gt;.Default), stable; sorted in <paramref name="arena"/> when the query runs.</summary>
    public static Query<T, OrderSource<T, TSource, SortLevel<T, TKey, FuncSelector<T, TKey>>>> OrderBy<T, TKey, TSource>(this Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector)
        where T : unmanaged where TKey : unmanaged where TSource : ISeqSource<T>, allows ref struct
        => new(new OrderSource<T, TSource, SortLevel<T, TKey, FuncSelector<T, TKey>>>(query.Source, arena, new(new(keySelector), false)));

    /// <summary>The items ordered by key, largest first, stable; see OrderBy.</summary>
    public static Query<T, OrderSource<T, TSource, SortLevel<T, TKey, FuncSelector<T, TKey>>>> OrderByDescending<T, TKey, TSource>(this Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector)
        where T : unmanaged where TKey : unmanaged where TSource : ISeqSource<T>, allows ref struct
        => new(new OrderSource<T, TSource, SortLevel<T, TKey, FuncSelector<T, TKey>>>(query.Source, arena, new(new(keySelector), true)));

    /// <summary>The items in order, smallest first (Comparer&lt;T&gt;.Default), stable; see OrderBy.</summary>
    public static Query<T, OrderSource<T, TSource, SortLevel<T, T, IdentitySelector<T>>>> Order<T, TSource>(this Query<T, TSource> query, Arena arena)
        where T : unmanaged where TSource : ISeqSource<T>, allows ref struct
        => new(new OrderSource<T, TSource, SortLevel<T, T, IdentitySelector<T>>>(query.Source, arena, new(default, false)));

    /// <summary>The items in order, largest first, stable; see OrderBy.</summary>
    public static Query<T, OrderSource<T, TSource, SortLevel<T, T, IdentitySelector<T>>>> OrderDescending<T, TSource>(this Query<T, TSource> query, Arena arena)
        where T : unmanaged where TSource : ISeqSource<T>, allows ref struct
        => new(new OrderSource<T, TSource, SortLevel<T, T, IdentitySelector<T>>>(query.Source, arena, new(default, true)));

    /// <summary>Items with equal keys in an ordered query, ordered further by <paramref name="keySelector"/>, smallest first.</summary>
    public static Query<T, OrderSource<T, TSource, ThenLevel<T, TLevels, SortLevel<T, TKey, FuncSelector<T, TKey>>>>> ThenBy<T, TSource, TLevels, TKey>(this Query<T, OrderSource<T, TSource, TLevels>> query, Func<T, TKey> keySelector)
        where T : unmanaged where TKey : unmanaged where TSource : ISeqSource<T>, allows ref struct where TLevels : struct, ISortLevel<T>
        => new(query.Source.Then(new SortLevel<T, TKey, FuncSelector<T, TKey>>(new(keySelector), false)));

    /// <summary>Items with equal keys in an ordered query, ordered further by <paramref name="keySelector"/>, largest first.</summary>
    public static Query<T, OrderSource<T, TSource, ThenLevel<T, TLevels, SortLevel<T, TKey, FuncSelector<T, TKey>>>>> ThenByDescending<T, TSource, TLevels, TKey>(this Query<T, OrderSource<T, TSource, TLevels>> query, Func<T, TKey> keySelector)
        where T : unmanaged where TKey : unmanaged where TSource : ISeqSource<T>, allows ref struct where TLevels : struct, ISortLevel<T>
        => new(query.Source.Then(new SortLevel<T, TKey, FuncSelector<T, TKey>>(new(keySelector), true)));

    // Take is here, not on Query, so that an ordered query's Take, more
    // specific, is chosen for it.

    /// <summary>The first <paramref name="count"/> items.</summary>
    public static Query<T, TakeSource<T, TSource>> Take<T, TSource>(this Query<T, TSource> query, int count)
        where TSource : ISeqSource<T>, allows ref struct
        => new(new TakeSource<T, TSource>(query.Source, count));

    /// <summary>
    /// The first <paramref name="count"/> items of an ordered query. As .NET's,
    /// only those are put in order: the items are copied and each key computed
    /// once, as for OrderBy, but the sort keeps only <paramref name="count"/>
    /// positions. Taken from a query that has started (TryFirst), the items
    /// after the ones it gave.
    /// </summary>
    public static Query<T, TopSource<T, TSource, TLevels>> Take<T, TSource, TLevels>(this Query<T, OrderSource<T, TSource, TLevels>> query, int count)
        where T : unmanaged where TSource : ISeqSource<T>, allows ref struct where TLevels : struct, ISortLevel<T>
        => new(query.Source.Top(count));

    /// <summary>The items in a new set in <paramref name="arena"/> (a not-created set if it is out of memory).</summary>
    public static ArenaHashSet<T> ToHashSet<T, TSource>(this Query<T, TSource> query, Arena arena)
        where T : unmanaged where TSource : ISeqSource<T>, allows ref struct
    {
        ArenaHashSet<T> set = ArenaHashSet<T>.Create(arena);
        foreach (T item in query)
        {
            if (!set.Add(item) && !set.Contains(item))
                return default;
        }
        return set;
    }

    // ToDictionary: like .NET's, a key that comes twice throws an
    // ArgumentException. The map is a Dict, whose foreach gives its pairs in
    // the order its own comment describes.

    /// <summary>
    /// The items in a new map in <paramref name="arena"/>, under the key
    /// <paramref name="keySelector"/> gives each. Throws an ArgumentException
    /// if two items have the same key, as .NET's ToDictionary. A not-created
    /// map if the arena is out of memory.
    /// </summary>
    public static Dict<TKey, T> ToDictionary<T, TKey, TSource>(this Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector)
        where T : unmanaged where TKey : unmanaged where TSource : ISeqSource<T>, allows ref struct
    {
        Dict<TKey, T> dict = Dict<TKey, T>.Create(arena);
        foreach (T item in query)
        {
            if (!Add(ref dict, keySelector(item), item))
                return default;
        }
        return dict;
    }

    /// <summary>
    /// The values <paramref name="elementSelector"/> gives in a new map in
    /// <paramref name="arena"/>, under the keys <paramref name="keySelector"/>
    /// gives; see the other ToDictionary.
    /// </summary>
    public static Dict<TKey, TValue> ToDictionary<T, TKey, TValue, TSource>(this Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector, Func<T, TValue> elementSelector)
        where TKey : unmanaged where TValue : unmanaged where TSource : ISeqSource<T>, allows ref struct
    {
        Dict<TKey, TValue> dict = Dict<TKey, TValue>.Create(arena);
        foreach (T item in query)
        {
            if (!Add(ref dict, keySelector(item), elementSelector(item)))
                return default;
        }
        return dict;
    }

    /// <summary>The pairs in a new map in <paramref name="arena"/> (CountBy's, for one); see the other ToDictionary.</summary>
    public static Dict<TKey, TValue> ToDictionary<TKey, TValue, TSource>(this Query<KeyValuePair<TKey, TValue>, TSource> query, Arena arena)
        where TKey : unmanaged where TValue : unmanaged where TSource : ISeqSource<KeyValuePair<TKey, TValue>>, allows ref struct
    {
        Dict<TKey, TValue> dict = Dict<TKey, TValue>.Create(arena);
        foreach (KeyValuePair<TKey, TValue> pair in query)
        {
            if (!Add(ref dict, pair.Key, pair.Value))
                return default;
        }
        return dict;
    }

    /// <summary>The (key, value) tuples in a new map in <paramref name="arena"/>; see the other ToDictionary.</summary>
    public static Dict<TKey, TValue> ToDictionary<TKey, TValue, TSource>(this Query<(TKey Key, TValue Value), TSource> query, Arena arena)
        where TKey : unmanaged where TValue : unmanaged where TSource : ISeqSource<(TKey Key, TValue Value)>, allows ref struct
    {
        Dict<TKey, TValue> dict = Dict<TKey, TValue>.Create(arena);
        foreach ((TKey key, TValue value) in query)
        {
            if (!Add(ref dict, key, value))
                return default;
        }
        return dict;
    }

    // Adds to ToDictionary's map: false if the arena is out of memory.
    static bool Add<TKey, TValue>(ref Dict<TKey, TValue> dict, TKey key, TValue value)
        where TKey : unmanaged where TValue : unmanaged
    {
        if (dict.TryAdd(key, value))
            return true;
        if (dict.ContainsKey(key))
            throw new ArgumentException("An item with the same key has already been added. Key: " + key.ToString());
        return false;
    }

    /// <summary>
    /// How many items have each key <paramref name="keySelector"/> gives, as
    /// a list in <paramref name="arena"/> of (key, count) pairs, in the order
    /// the keys first appear, as .NET's CountBy. Unlike GroupBy it keeps no
    /// items. A not-created list if the arena is out of memory.
    /// </summary>
    public static ArenaList<KeyValuePair<TKey, int>> CountBy<T, TKey, TSource>(this Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector)
        where TKey : unmanaged where TSource : ISeqSource<T>, allows ref struct
        => query.AccumulateBy<T, TKey, int, FixedSeed<TKey, int>, CountOne<T>, TSource>(arena, keySelector, new(0), default);

    /// <summary>
    /// The items of each key <paramref name="keySelector"/> gives, combined
    /// by <paramref name="combine"/> starting from <paramref name="seed"/>, as
    /// a list in <paramref name="arena"/> of (key, result) pairs, in the order
    /// the keys first appear, as .NET's AggregateBy. Only the running results
    /// are kept, not the items. A not-created list if the arena is out of memory.
    /// </summary>
    public static ArenaList<KeyValuePair<TKey, TAccumulate>> AggregateBy<T, TKey, TAccumulate, TSource>(this Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector, TAccumulate seed, Func<TAccumulate, T, TAccumulate> combine)
        where TKey : unmanaged where TAccumulate : unmanaged where TSource : ISeqSource<T>, allows ref struct
        => query.AccumulateBy<T, TKey, TAccumulate, FixedSeed<TKey, TAccumulate>, CombineCall<TAccumulate, T>, TSource>(arena, keySelector, new(seed), new(combine));

    /// <summary>
    /// As the other AggregateBy, with each key's starting value from
    /// <paramref name="seedSelector"/>, called the first time the key appears.
    /// </summary>
    public static ArenaList<KeyValuePair<TKey, TAccumulate>> AggregateBy<T, TKey, TAccumulate, TSource>(this Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector, Func<TKey, TAccumulate> seedSelector, Func<TAccumulate, T, TAccumulate> combine)
        where TKey : unmanaged where TAccumulate : unmanaged where TSource : ISeqSource<T>, allows ref struct
        => query.AccumulateBy<T, TKey, TAccumulate, SeedCall<TKey, TAccumulate>, CombineCall<TAccumulate, T>, TSource>(arena, keySelector, new(seedSelector), new(combine));

    // AggregateBy and CountBy, with the seed and the combining step as
    // structs: no lambda of their own (a static lambda is cached the first
    // time it runs, which scripts/static-stores doesn't allow in lib/).
    static ArenaList<KeyValuePair<TKey, TAccumulate>> AccumulateBy<T, TKey, TAccumulate, TSeed, TCombine, TSource>(this Query<T, TSource> query, Arena arena, Func<T, TKey> keySelector, TSeed seed, TCombine combine)
        where TKey : unmanaged where TAccumulate : unmanaged
        where TSeed : struct, ISeed<TKey, TAccumulate> where TCombine : struct, ICombine<TAccumulate, T>
        where TSource : ISeqSource<T>, allows ref struct
    {
        ArenaList<KeyValuePair<TKey, TAccumulate>> results = ArenaList<KeyValuePair<TKey, TAccumulate>>.Create(arena);
        Dict<TKey, int> indexOf = Dict<TKey, int>.Create(arena);
        foreach (T item in query)
        {
            TKey key = keySelector(item);
            TAccumulate value;
            if (indexOf.TryGet(key, out int index))
            {
                // The key as it first came, as .NET's: an equal one may differ
                // (-0.0 and 0.0).
                KeyValuePair<TKey, TAccumulate> stored = results.Get(index);
                key = stored.Key;
                value = stored.Value;
            }
            else
            {
                index = results.Count;
                value = seed.For(key);
                if (!results.Add(new KeyValuePair<TKey, TAccumulate>(key, value)) || !indexOf.Set(key, index))
                    return default;
            }
            results.Set(index, new KeyValuePair<TKey, TAccumulate>(key, combine.With(value, item)));
        }
        return results;
    }

    interface ISeed<TKey, TAccumulate>
    {
        TAccumulate For(TKey key);
    }

    interface ICombine<TAccumulate, T>
    {
        TAccumulate With(TAccumulate result, T item);
    }

    readonly struct FixedSeed<TKey, TAccumulate>(TAccumulate seed) : ISeed<TKey, TAccumulate>
    {
        public TAccumulate For(TKey key) => seed;
    }

    readonly struct SeedCall<TKey, TAccumulate>(Func<TKey, TAccumulate> seedSelector) : ISeed<TKey, TAccumulate>
    {
        public TAccumulate For(TKey key) => seedSelector(key);
    }

    readonly struct CombineCall<TAccumulate, T>(Func<TAccumulate, T, TAccumulate> combine) : ICombine<TAccumulate, T>
    {
        public TAccumulate With(TAccumulate result, T item) => combine(result, item);
    }

    readonly struct CountOne<T> : ICombine<int, T>
    {
        public int With(int count, T item) => count + 1;
    }

    /// <summary>The average of the items. Throws an InvalidOperationException if there are none, as .NET's Average does.</summary>
    public static double Average<TSource>(this Query<int, TSource> query) where TSource : ISeqSource<int>, allows ref struct
    {
        // As .NET: the sum in a long, so it can't overflow.
        long sum = 0;
        long count = 0;
        foreach (int item in query)
        {
            sum += item;
            count++;
        }
        if (count == 0)
            ThrowNoElements();
        return (double)sum / count;
    }

    /// <summary>
    /// The average of the items. Throws an InvalidOperationException if there
    /// are none, and an OverflowException if their sum doesn't fit in a long,
    /// as .NET's Average does.
    /// </summary>
    public static double Average<TSource>(this Query<long, TSource> query) where TSource : ISeqSource<long>, allows ref struct
    {
        // Straight over a span, .NET adds in vector lanes, as Sum does.
        ReadOnlySpan<long> span;
        bool spanned;
        // SAFETY: read at once by SeqSimd.SumLongs, which runs none of the caller's code.
        unsafe { spanned = query.TryGetSpan(out span); }
        if (spanned)
        {
            if (span.Length == 0)
                ThrowNoElements();
            return (double)SeqSimd.SumLongs(span) / span.Length;
        }
        long sum = 0;
        long count = 0;
        foreach (long item in query)
        {
            long next = sum + item;
            if (((sum ^ next) & (item ^ next)) < 0)
                ThrowOverflow();
            sum = next;
            count++;
        }
        if (count == 0)
            ThrowNoElements();
        return (double)sum / count;
    }

    /// <summary>The average of the items. Throws an InvalidOperationException if there are none, as .NET's Average does.</summary>
    public static double Average<TSource>(this Query<double, TSource> query) where TSource : ISeqSource<double>, allows ref struct
    {
        // As .NET: over a span, the sum starts from 0; one item at a time, it
        // starts from the first item, so items that are all -0.0 average to
        // -0.0 there and to 0.0 over a span.
        ReadOnlySpan<double> span;
        bool spanned;
        // SAFETY: read at once by the loop below, which runs none of the caller's code.
        unsafe { spanned = query.TryGetSpan(out span); }
        if (spanned)
        {
            if (span.Length == 0)
                ThrowNoElements();
            double total = 0;
            foreach (double item in span)
                total += item;
            return total / span.Length;
        }
        if (!query.MoveNext())
            ThrowNoElements();
        double sum = query.Current;
        long count = 1;
        while (query.MoveNext())
        {
            sum += query.Current;
            count++;
        }
        return sum / count;
    }

    /// <summary>The items of <paramref name="span"/> grouped by key; see the other GroupBy.</summary>
    public static ArenaList<Group<TKey, T>> GroupBy<T, TKey>(this ReadOnlySpan<T> span, Arena arena, Func<T, TKey> keySelector)
        where T : unmanaged where TKey : unmanaged
        => span.AsQuery().GroupBy(arena, keySelector);

    /// <summary>The items in a new list in <paramref name="arena"/> (a not-created list if it is out of memory).</summary>
    public static ArenaList<T> ToList<T, TSource>(this Query<T, TSource> query, Arena arena) where T : unmanaged where TSource : ISeqSource<T>, allows ref struct
    {
        // When the count is known, the list is made the right size at once.
        ArenaList<T> list = query.TryGetCount(out int count) && count > 0
            ? ArenaList<T>.Create(arena, count)
            : ArenaList<T>.Create(arena);
        foreach (T item in query)
        {
            if (!list.Add(item))
                return default;
        }
        return list;
    }
}

/// <summary>One group from GroupBy: a key, and the items that have it, in their original order.</summary>
public struct Group<TKey, T> where TKey : unmanaged where T : unmanaged
{
    /// <summary>The key these items share.</summary>
    public TKey Key;

    /// <summary>The items, in the arena GroupBy was given.</summary>
    public ArenaList<T> Items;
}

/// <summary>
/// ToLookup's groups: GroupBy's list, in the order the keys first appear,
/// and each key's items, found by key.
/// </summary>
public readonly struct ArenaLookup<TKey, T> where TKey : unmanaged where T : unmanaged
{
    readonly ArenaList<Group<TKey, T>> _groups;
    readonly Dict<TKey, int> _indexOf;

    internal ArenaLookup(ArenaList<Group<TKey, T>> groups, Dict<TKey, int> indexOf)
    {
        _groups = groups;
        _indexOf = indexOf;
    }

    /// <summary>False if the arena ran out of memory while ToLookup built it.</summary>
    public bool IsCreated => _groups.IsCreated;

    /// <summary>The number of keys.</summary>
    public int Count => _groups.Count;

    // GroupBy's result: the list itself, which GroupBy's caller owns.
    internal ArenaList<Group<TKey, T>> List => _groups;

    /// <summary>
    /// The groups, in the order their keys first appear, as a query (read
    /// only: the list itself isn't handed out, so changing it can't leave
    /// the lookup's index pointing at the wrong group).
    /// </summary>
    public Query<Group<TKey, T>, ArenaListSource<Group<TKey, T>>> AsQuery() => _groups.AsQuery();

    /// <summary>For foreach: the groups, in the order their keys first appear, as .NET's lookup gives them.</summary>
    public Query<Group<TKey, T>, ArenaListSource<Group<TKey, T>>> GetEnumerator() => _groups.AsQuery();

    /// <summary>Whether some item has <paramref name="key"/>.</summary>
    public bool Contains(TKey key) => _indexOf.ContainsKey(key);

    /// <summary>The items with <paramref name="key"/>, in their order; none (a not-created list) if no item has it, as .NET's lookup gives an empty sequence.</summary>
    public ArenaList<T> this[TKey key] => _indexOf.TryGet(key, out int index) ? _groups.Get(index).Items : default;
}

/// <summary>The items of an ArenaList, in order, read with Get.</summary>
public struct ArenaListSource<T> : ISeqSource<T> where T : unmanaged
{
    readonly ArenaList<T> _list;
    int _index;

    internal ArenaListSource(ArenaList<T> list)
    {
        _list = list;
        _index = -1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext() => ++_index < _list.Count;
    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _list.Get(_index);
    }

    [StorageView]
    public unsafe bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        int left = Seq.Left(_list.Count, _index);
        // SAFETY: callers of this unsafe member keep TryGetSpan's rules: they
        // read the span at once (Sum, Min, Max, Average, the parallel Min/Max
        // terminals) and run no code of the caller's, so nothing can add to
        // the list or reset its arena meanwhile.
        unsafe { span = _list.AsSpan().Slice(_list.Count - left, left); }
        return true;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = Seq.Left(_list.Count, _index);
        return true;
    }

    public bool TrySkip(int count)
    {
        _index += Math.Min(count, Seq.Left(_list.Count, _index));
        return true;
    }
}

/// <summary>
/// The items of a List, in order, read with the list's enumerator, so a
/// change to the list stops the query with .NET's InvalidOperationException.
/// </summary>
public struct ListSource<T> : ISeqSource<T>
{
    readonly List<T> _list;
    List<T>.Enumerator _items;
    int _read;

    internal List<T> List => _list; // for AsParallel

    internal ListSource(List<T> list)
    {
        if (list == null)
            throw new ArgumentNullException("source");
        _list = list;
        _items = list.GetEnumerator();
        _read = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        if (!_items.MoveNext())
            return false;
        _read++;
        return true;
    }

    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _items.Current;
    }

    // As .NET's Sum, Min and Max over a List: its array, not checked for
    // changes, since they run none of the caller's code while they read.
    [StorageView]
    public unsafe bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        ReadOnlySpan<T> all = CollectionsMarshal.AsSpan(_list);
        span = all.Slice(Math.Min(_read, all.Length));
        return true;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = Math.Max(_list.Count - _read, 0);
        return true;
    }

    // Past the items through the enumerator, keeping its check for changes,
    // but running no lambda on them: Skip over a Select doesn't run the
    // selector for the items it skips, as on .NET.
    public bool TrySkip(int count)
    {
        while (count-- > 0 && _items.MoveNext())
            _read++;
        return true;
    }
}

/// <summary>
/// The items of a collection that can only be enumerated (a Dictionary, its
/// Keys or Values, a HashSet, a Queue, a Stack), read with its enumerator, so
/// a change to it stops the query with .NET's InvalidOperationException.
/// </summary>
public struct CollectionSource<T, TCollection, TEnumerator> : ISeqSource<T>
    where TCollection : class, IReadOnlyCollection<T>
    where TEnumerator : struct, IEnumerator<T>
{
    readonly TCollection _collection;
    TEnumerator _items;
    int _read;

    internal TCollection Collection => _collection; // for AsParallel
    internal TEnumerator Items => _items;

    internal CollectionSource(TCollection collection, TEnumerator items)
    {
        _collection = collection;
        _items = items;
        _read = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        if (!_items.MoveNext())
            return false;
        _read++;
        return true;
    }

    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _items.Current;
    }

    public bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        span = default;
        return false;
    }

    // The collection's Count, as .NET's Count() of one.
    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = Math.Max(_collection.Count - _read, 0);
        return true;
    }

    // As on .NET, Skip over a Select of one of these runs the selector for
    // the items it skips (unlike over a List), so Skip moves item by item.
    public bool TrySkip(int count) => false;
}

/// <summary>
/// The bits of a BitArray, in order, read with Get. Each read checks the
/// index against the array's Length then, so a bit set meanwhile is read as
/// it is, and a shorter array ends the query early.
/// </summary>
public struct BitArraySource : ISeqSource<bool>
{
    readonly BitArray _bits;
    readonly int _end; // int.MaxValue: up to the array's Length

    internal BitArray Bits => _bits; // for AsParallel
    int _index;

    internal BitArraySource(BitArray bits, int start, int end)
    {
        _bits = bits;
        _index = start - 1;
        _end = end;
    }

    int End => Math.Min(_end, _bits.Length);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext() => ++_index < End;

    public bool Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _bits.Get(_index);
    }

    public bool TryGetSpan(out ReadOnlySpan<bool> span)
    {
        span = default;
        return false;
    }

    // The array's Count, as .NET's Count() of bits.Cast<bool>().
    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = Math.Max(End - (_index + 1), 0);
        return true;
    }

    // As .NET 11's bits.Cast<bool>(): Skip over a Select doesn't run the
    // selector for the bits it skips.
    public bool TrySkip(int count)
    {
        _index += Math.Min(count, Math.Max(End - (_index + 1), 0));
        return true;
    }
}

/// <summary>
/// The items of an ArenaQueue, oldest first, as its foreach reads them: by
/// index, so enqueuing while the query runs is safe (the new items are read).
/// </summary>
public struct ArenaQueueSource<T> : ISeqSource<T> where T : unmanaged
{
    readonly ArenaQueue<T> _queue;
    int _index;

    internal ArenaQueueSource(ArenaQueue<T> queue)
    {
        _queue = queue;
        _index = -1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext() => ++_index < _queue.Count;

    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _queue.ItemAt(_index);
    }

    [StorageView]
    public unsafe bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        ReadOnlySpan<T> all;
        unsafe { all = _queue.ItemsNow(); } // SAFETY: this member's callers keep ItemsNow's rules.
        span = all.Slice(Math.Min(_index + 1, all.Length));
        return true;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = Seq.Left(_queue.Count, _index);
        return true;
    }

    public bool TrySkip(int count)
    {
        _index += Math.Min(count, Seq.Left(_queue.Count, _index));
        return true;
    }
}

/// <summary>The items of an ArenaStack, newest first, as its foreach reads them.</summary>
public struct ArenaStackSource<T> : ISeqSource<T> where T : unmanaged
{
    readonly ArenaList<T> _items;
    int _index; // the item read last; counts down

    internal ArenaStackSource(ArenaStack<T> stack)
    {
        _items = stack.Items;
        _index = _items.Count;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext() => --_index >= 0;

    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _items.Get(_index);
    }

    // Newest first is backwards in memory, so no span.
    public bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = Math.Max(_index, 0);
        return true;
    }

    public bool TrySkip(int count)
    {
        _index -= Math.Min(count, Math.Max(_index, 0));
        return true;
    }
}

/// <summary>
/// The elements of an ArenaPriorityQueue with their priorities, in heap
/// order: no particular order, the order of .NET's UnorderedItems. Read by
/// index up to the queue's Count then, all of them (AsQuery) or one chunk.
/// </summary>
public struct PriorityQueueSource<TElement, TPriority, TComparer> : ISeqSource<(TElement Element, TPriority Priority)>
    where TElement : unmanaged
    where TPriority : unmanaged
    where TComparer : unmanaged, IComparer<TPriority>
{
    readonly ArenaPriorityQueue<TElement, TPriority, TComparer> _queue;
    readonly int _end; // int.MaxValue: up to the queue's Count
    int _index;

    internal PriorityQueueSource(ArenaPriorityQueue<TElement, TPriority, TComparer> queue, int start, int end)
    {
        _queue = queue;
        _index = start - 1;
        _end = end;
    }

    int End => Math.Min(_end, _queue.Count);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext() => ++_index < End;

    public (TElement Element, TPriority Priority) Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _queue.ItemAt(_index);
    }

    public bool TryGetSpan(out ReadOnlySpan<(TElement Element, TPriority Priority)> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = Math.Max(End - (_index + 1), 0);
        return true;
    }

    public bool TrySkip(int count)
    {
        _index += Math.Min(count, Math.Max(End - (_index + 1), 0));
        return true;
    }
}

/// <summary>The items of an ArenaLinkedList, first to last, as its foreach reads them.</summary>
public struct LinkedListSource<T> : ISeqSource<T> where T : unmanaged
{
    readonly Pool<ArenaLinkedListNode<T>> _nodes;
    Handle<ArenaLinkedListNode<T>> _next;
    int _read;
    T _current;

    internal LinkedListSource(ArenaLinkedList<T> list)
    {
        _nodes = list.Nodes;
        _next = list.First;
        _read = 0;
        _current = default!;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        if (_next.IsNull)
            return false;
        ref ArenaLinkedListNode<T> node = ref _nodes[_next];
        _current = node.Value;
        _next = node._next;
        _read++;
        return true;
    }

    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _current;
    }

    public bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = Math.Max(_nodes.Count - _read, 0);
        return true;
    }

    // Follows the links without reading values or running a lambda.
    public bool TrySkip(int count)
    {
        while (count-- > 0 && !_next.IsNull)
        {
            _next = _nodes[_next]._next;
            _read++;
        }
        return true;
    }
}

/// <summary>
/// The references in a RefList, in order, read with Get up to its Count
/// then: all of them (AsQuery) or one chunk (AsParallel).
/// </summary>
public struct RefListSource<T> : ISeqSource<T> where T : class?
{
    readonly RefList<T> _list;
    readonly int _end; // int.MaxValue: up to the list's Count
    int _index;

    internal RefListSource(RefList<T> list, int start, int end)
    {
        _list = list;
        _index = start - 1;
        _end = end;
    }

    int End => Math.Min(_end, _list.Count);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext() => ++_index < End;

    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _list.Get(_index);
    }

    public bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = Math.Max(End - (_index + 1), 0);
        return true;
    }

    public bool TrySkip(int count)
    {
        _index += Math.Min(count, Math.Max(End - (_index + 1), 0));
        return true;
    }
}

/// <summary>The items of a span, in order.</summary>
public ref struct SpanSource<T> : ISeqSource<T>
{
    readonly ReadOnlySpan<T> _span;
    int _index;

    internal SpanSource(ReadOnlySpan<T> span)
    {
        _span = span;
        _index = -1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext() => ++_index < _span.Length;
    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _span[_index];
    }

    public bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        int left = Seq.Left(_span.Length, _index);
        span = _span.Slice(_span.Length - left, left);
        return true;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = Seq.Left(_span.Length, _index);
        return true;
    }

    public bool TrySkip(int count)
    {
        _index += Math.Min(count, Seq.Left(_span.Length, _index));
        return true;
    }
}

/// <summary>Consecutive numbers.</summary>
public struct RangeSource : ISeqSource<int>
{
    int _current;
    int _left; // numbers not yet moved to

    // Range has checked that start + count - 1 fits in an int; counting
    // down, not up to an end, works up to int.MaxValue itself.
    internal RangeSource(int start, int count)
    {
        _current = unchecked(start - 1);
        _left = count;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        if (_left <= 0)
            return false;
        _left--;
        _current = unchecked(_current + 1);
        return true;
    }

    public int Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _current;
    }

    public bool TryGetSpan(out ReadOnlySpan<int> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = _left;
        return true;
    }

    public bool TrySkip(int count)
    {
        int skip = Math.Min(count, _left);
        _left -= skip;
        _current = unchecked(_current + skip);
        return true;
    }
}

/// <summary>Where's source.</summary>
public ref struct WhereSource<T, TSource> : ISeqSource<T> where TSource : ISeqSource<T>, allows ref struct
{
    TSource _source;
    readonly Func<T, bool> _predicate;

    internal WhereSource(TSource source, Func<T, bool> predicate)
    {
        _source = source;
        _predicate = predicate;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        while (_source.MoveNext())
        {
            if (_predicate(_source.Current))
                return true;
        }
        return false;
    }

    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _source.Current;
    }

    // Which items are left depends on the predicate, which has to run.
    public bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = 0;
        return false;
    }

    public bool TrySkip(int count) => false;
}

/// <summary>Where's source, with state.</summary>
public ref struct WhereSource<T, TState, TSource> : ISeqSource<T> where TSource : ISeqSource<T>, allows ref struct
{
    TSource _source;
    readonly TState _state;
    readonly Func<TState, T, bool> _predicate;

    internal WhereSource(TSource source, TState state, Func<TState, T, bool> predicate)
    {
        _source = source;
        _state = state;
        _predicate = predicate;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        while (_source.MoveNext())
        {
            if (_predicate(_state, _source.Current))
                return true;
        }
        return false;
    }

    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _source.Current;
    }

    // Which items are left depends on the predicate, which has to run.
    public bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = 0;
        return false;
    }

    public bool TrySkip(int count) => false;
}

/// <summary>Select's source.</summary>
public ref struct SelectSource<T, TResult, TSource> : ISeqSource<TResult> where TSource : ISeqSource<T>, allows ref struct
{
    TSource _source;
    readonly Func<T, TResult> _selector;
    [ScopeSafe("the program's selector's result for the current item, kept by the enumerator that the enumeration made and uses", nameof(MoveNext))]
    TResult _current;

    internal SelectSource(TSource source, Func<T, TResult> selector)
    {
        _source = source;
        _selector = selector;
        _current = default!;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        if (!_source.MoveNext())
            return false;
        _current = _selector(_source.Current);
        return true;
    }

    public TResult Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _current;
    }

    // .NET runs the selector for every item even to count them.
    public bool TryGetSpan(out ReadOnlySpan<TResult> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = 0;
        return false;
    }

    // .NET skips over a Select without running the selector for the skipped
    // items, when what's under it can skip (an array, a list, a range).
    public bool TrySkip(int count) => _source.TrySkip(count);
}

/// <summary>Select's source, with state.</summary>
public ref struct SelectSource<T, TResult, TState, TSource> : ISeqSource<TResult> where TSource : ISeqSource<T>, allows ref struct
{
    TSource _source;
    readonly TState _state;
    readonly Func<TState, T, TResult> _selector;
    [ScopeSafe("the program's selector's result for the current item, kept by the enumerator that the enumeration made and uses", nameof(MoveNext))]
    TResult _current;

    internal SelectSource(TSource source, TState state, Func<TState, T, TResult> selector)
    {
        _source = source;
        _state = state;
        _selector = selector;
        _current = default!;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        if (!_source.MoveNext())
            return false;
        _current = _selector(_state, _source.Current);
        return true;
    }

    public TResult Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _current;
    }

    // .NET runs the selector for every item even to count them.
    public bool TryGetSpan(out ReadOnlySpan<TResult> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = 0;
        return false;
    }

    // .NET skips over a Select without running the selector for the skipped
    // items, when what's under it can skip (an array, a list, a range).
    public bool TrySkip(int count) => _source.TrySkip(count);
}

/// <summary>Where's source, with a struct predicate.</summary>
public ref struct WhereStructSource<T, TPredicate, TSource> : ISeqSource<T>
    where TPredicate : struct, ISeqPredicate<T>, allows ref struct
    where TSource : ISeqSource<T>, allows ref struct
{
    TSource _source;
    TPredicate _predicate; // not readonly: a call on a readonly field would copy it each time

    internal WhereStructSource(TSource source, TPredicate predicate)
    {
        _source = source;
        _predicate = predicate;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        while (_source.MoveNext())
        {
            if (_predicate.Invoke(_source.Current))
                return true;
        }
        return false;
    }

    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _source.Current;
    }

    public bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = 0;
        return false;
    }

    public bool TrySkip(int count) => false;
}

/// <summary>Select's source, with a struct selector.</summary>
public ref struct SelectStructSource<T, TResult, TSelector, TSource> : ISeqSource<TResult>
    where TSelector : struct, ISeqSelector<T, TResult>, allows ref struct
    where TSource : ISeqSource<T>, allows ref struct
{
    TSource _source;
    TSelector _selector; // not readonly, as in WhereStructSource
    [ScopeSafe("the program's selector's result for the current item, kept by the enumerator that the enumeration made and uses", nameof(MoveNext))]
    TResult _current;

    internal SelectStructSource(TSource source, TSelector selector)
    {
        _source = source;
        _selector = selector;
        _current = default!;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        if (!_source.MoveNext())
            return false;
        _current = _selector.Invoke(_source.Current);
        return true;
    }

    public TResult Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _current;
    }

    // As SelectSource: the selector runs for every item counted, not for
    // the items Skip jumps over.
    public bool TryGetSpan(out ReadOnlySpan<TResult> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = 0;
        return false;
    }

    public bool TrySkip(int count) => _source.TrySkip(count);
}

/// <summary>Take's source.</summary>
public ref struct TakeSource<T, TSource> : ISeqSource<T> where TSource : ISeqSource<T>, allows ref struct
{
    TSource _source;
    int _left;

    internal TakeSource(TSource source, int count)
    {
        _source = source;
        _left = count;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        if (_left <= 0)
            return false;
        _left--;
        return _source.MoveNext();
    }

    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _source.Current;
    }

    public bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        if (_left <= 0)
        {
            count = 0;
            return true;
        }
        if (!_source.TryGetCount(out count, allowEnumeration))
            return false;
        if (count > _left)
            count = _left;
        return true;
    }

    public bool TrySkip(int count)
    {
        if (_left <= 0)
            return true;
        if (!_source.TrySkip(Math.Min(count, _left)))
            return false;
        _left = count >= _left ? 0 : _left - count;
        return true;
    }
}

/// <summary>Distinct's and DistinctBy's source: the items whose key (TSelector's) it hasn't seen yet.</summary>
public ref struct DistinctSource<T, TKey, TSelector, TSource> : ISeqSource<T>
    where TKey : unmanaged
    where TSelector : struct, ISeqSelector<T, TKey>
    where TSource : ISeqSource<T>, allows ref struct
{
    TSource _source;
    readonly Arena _arena;
    ArenaHashSet<TKey> _seen; // made by the first MoveNext of each run
    TSelector _key;

    internal DistinctSource(TSource source, Arena arena, TSelector key)
    {
        _source = source;
        _arena = arena;
        _key = key;
    }

    public bool MoveNext()
    {
        // A set of its own for each run, made when it starts: the query is
        // copied for each (foreach, Sum, ...), and copies of one set would
        // share it, so a second run would find every item seen. As on .NET,
        // each run makes a new set (in the arena, freed with it).
        if (!_seen.IsCreated)
            _seen = ArenaHashSet<TKey>.Create(_arena);
        while (_source.MoveNext())
        {
            TKey key = _key.Invoke(_source.Current);
            if (_seen.Add(key))
                return true;
            // Not added and not there: the arena is out of memory (or the
            // set couldn't be made).
            if (!_seen.Contains(key))
                throw new OutOfMemoryException();
        }
        return false;
    }

    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _source.Current;
    }

    public bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        span = default;
        return false;
    }

    // Unknown without reading the items, and each must be read to be seen.
    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = 0;
        return false;
    }

    public bool TrySkip(int count) => false;
}

/// <summary>One or more levels of an ordered query's keys: see OrderBy and ThenBy.</summary>
public interface ISortLevel<T>
{
    /// <summary>Computes the keys of <paramref name="items"/>, once each, into <paramref name="arena"/>; false if it is out of memory.</summary>
    bool Prepare(ReadOnlySpan<T> items, Arena arena);

    /// <summary>How the items at two positions compare by these keys: 0 if equal.</summary>
    int Compare(int a, int b);
}

/// <summary>A level of an ordered query: a key for each item, ascending or descending.</summary>
public struct SortLevel<T, TKey, TSelector> : ISortLevel<T>
    where TKey : unmanaged
    where TSelector : struct, ISeqSelector<T, TKey>
{
    readonly TSelector _selector;
    readonly bool _descending;
    TKey* _keys;

    internal SortLevel(TSelector selector, bool descending)
    {
        _selector = selector;
        _descending = descending;
        _keys = null;
    }

    public bool Prepare(ReadOnlySpan<T> items, Arena arena)
    {
        // At least one, so an empty query isn't taken for an arena out of memory.
        _keys = arena.AllocArray<TKey>(Math.Max(items.Length, 1));
        if (_keys == null)
            return false;
        unsafe
        {
            // SAFETY: _keys holds items.Length keys.
            for (int i = 0; i < items.Length; i++)
                _keys[i] = _selector.Invoke(items[i]);
        }
        return true;
    }

    public int Compare(int a, int b)
    {
        int order;
        unsafe { order = Comparer<TKey>.Default.Compare(_keys[a], _keys[b]); } // SAFETY: a and b are positions below Prepare's count
        // As .NET: the sign only (a comparer may answer int.MinValue).
        if (order == 0)
            return 0;
        return _descending != (order > 0) ? 1 : -1;
    }
}

/// <summary>Two levels of an ordered query: the second decides where the first finds keys equal (ThenBy).</summary>
public struct ThenLevel<T, TFirst, TSecond> : ISortLevel<T>
    where TFirst : struct, ISortLevel<T>
    where TSecond : struct, ISortLevel<T>
{
    TFirst _first;
    TSecond _second;

    internal ThenLevel(TFirst first, TSecond second)
    {
        _first = first;
        _second = second;
    }

    // As .NET: every level's keys, the first level's first.
    public bool Prepare(ReadOnlySpan<T> items, Arena arena) => _first.Prepare(items, arena) && _second.Prepare(items, arena);

    public int Compare(int a, int b)
    {
        int order = _first.Compare(a, b);
        return order != 0 ? order : _second.Compare(a, b);
    }
}

/// <summary>OrderBy's source: the items, sorted when the query first moves.</summary>
public ref struct OrderSource<T, TSource, TLevels> : ISeqSource<T>
    where T : unmanaged
    where TSource : ISeqSource<T>, allows ref struct
    where TLevels : struct, ISortLevel<T>
{
    TSource _source;
    readonly Arena _arena;
    TLevels _levels;
    // Read through Get, whose checks (Arena.DebugChecks) stop a query whose
    // arena was reset or restored after its first MoveNext.
    ArenaList<T> _items;
    // The positions of the items, in sorted order: a plain array, as reading
    // _items through Get checks the arena (a garbage position fails its
    // index check).
    int* _order;
    int _index;
    bool _sorted;

    internal OrderSource(TSource source, Arena arena, TLevels levels)
    {
        _source = source;
        _arena = arena;
        _levels = levels;
        _items = default;
        _order = null;
        _index = -1;
        _sorted = false;
    }

    // Take: the first count items in order, from a source that sorts only
    // those; one already sorted (TryFirst on the query) goes on from there.
    internal TopSource<T, TSource, TLevels> Top(int count) => new(_source, _arena, _levels, count, _items, _order, _index, _sorted);

    // ThenBy: the same query with one more level, before it has run.
    internal OrderSource<T, TSource, ThenLevel<T, TLevels, TNext>> Then<TNext>(TNext next) where TNext : struct, ISortLevel<T>
        => new(_source, _arena, new ThenLevel<T, TLevels, TNext>(_levels, next));

    public bool MoveNext()
    {
        if (!_sorted)
            Sort();
        return ++_index < _items.Count;
    }

    public T Current
    {
        get
        {
            return Ordering.At(_items, _order, _index, _items.Count);
        }
    }

    // The lists are kept only once all is done: a key selector that throws
    // leaves the query with no items, not half-made ones.
    void Sort()
    {
        _sorted = true;
        ArenaList<T> items = Ordering.Collect<T, TSource>(ref _source, _arena);
        // Nothing to sort: no memory taken, as .NET's.
        if (!items.IsCreated)
            return;
        int count = items.Count;
        ReadOnlySpan<T> span;
        unsafe { span = items.AsSpan(); } // SAFETY: the list isn't changed while the span is used
        if (!_levels.Prepare(span, _arena))
            Ordering.OutOfMemory();
        int* order = Ordering.Positions(_arena, count);
        Span<int> positions;
        unsafe { positions = new Span<int>(order, count); } // SAFETY: Positions made count ints
        Sorting.HeapSort(positions, new ByPosition<T, TLevels>(_levels));
        _items = items;
        _order = order;
    }

    public bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        span = default;
        return false;
    }

    // Sorting doesn't change how many there are.
    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        if (_sorted)
        {
            count = Seq.Left(_items.Count, _index);
            return true;
        }
        return Ordering.TryCount<T, TSource>(ref _source, allowEnumeration, out count);
    }

    public bool TrySkip(int count)
    {
        if (!_sorted)
            Sort();
        int end = _items.Count;
        _index = count >= end - _index ? end : _index + count;
        return true;
    }
}

// Positions compared by the levels' keys, then by position: a total order,
// so the heapsort gives the order a stable sort would.
readonly struct ByPosition<T, TLevels>(TLevels levels) : IComparer<int> where TLevels : struct, ISortLevel<T>
{
    public int Compare(int a, int b)
    {
        int order = levels.Compare(a, b);
        return order != 0 ? order : a.CompareTo(b);
    }
}

/// <summary>OrderBy(...).Take(n)'s source: the first n items in order, the only ones sorted.</summary>
public ref struct TopSource<T, TSource, TLevels> : ISeqSource<T>
    where T : unmanaged
    where TSource : ISeqSource<T>, allows ref struct
    where TLevels : struct, ISortLevel<T>
{
    TSource _source;
    readonly Arena _arena;
    TLevels _levels;
    readonly int _limit;
    // As OrderSource's: the items, read through Get, and their positions in
    // order, a plain array of the first _end.
    ArenaList<T> _items;
    int* _order;
    int _end;
    int _index;
    bool _sorted;

    // From an OrderSource: if it has sorted already, the items after its
    // current one, count at most, as Take over it would give.
    internal TopSource(TSource source, Arena arena, TLevels levels, int count, ArenaList<T> items, int* order, int index, bool sorted)
    {
        _source = source;
        _arena = arena;
        _levels = levels;
        _limit = count;
        _items = items;
        _order = order;
        _index = index;
        _sorted = sorted;
        int left = items.Count - (index + 1);
        _end = !sorted ? 0 : count <= 0 ? index + 1 : count < left ? index + 1 + count : items.Count;
    }

    public bool MoveNext()
    {
        if (!_sorted)
        {
            // Take(0) runs nothing, as .NET's.
            if (_limit <= 0)
                return false;
            Sort();
        }
        return ++_index < _end;
    }

    public T Current
    {
        get
        {
            return Ordering.At(_items, _order, _index, _end);
        }
    }

    // As OrderSource's, but only the first _limit positions are kept, in
    // order: a heap of them takes each later position that is smaller.
    void Sort()
    {
        _sorted = true;
        // Copied first, as .NET's: a key selector that changes the source
        // (or a list it grows) can't change the items or free them.
        ArenaList<T> items = Ordering.Collect<T, TSource>(ref _source, _arena);
        // Nothing to sort: no memory taken, as .NET's.
        if (!items.IsCreated)
            return;
        int count = items.Count;
        ReadOnlySpan<T> span;
        unsafe { span = items.AsSpan(); } // SAFETY: the list isn't changed while the span is used
        if (!_levels.Prepare(span, _arena))
            Ordering.OutOfMemory();
        int take = Math.Min(_limit, count);
        int* order = Ordering.Positions(_arena, take);
        Span<int> positions;
        unsafe { positions = new Span<int>(order, take); } // SAFETY: Positions made take ints
        Sorting.Smallest(positions, count, new ByPosition<T, TLevels>(_levels));
        _items = items;
        _order = order;
        _end = take;
    }

    public bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        if (_sorted)
        {
            count = Seq.Left(_end, _index);
            return true;
        }
        if (_limit <= 0)
        {
            count = 0;
            return true;
        }
        if (!Ordering.TryCount<T, TSource>(ref _source, allowEnumeration, out count))
            return false;
        count = Math.Min(count, _limit);
        return true;
    }

    public bool TrySkip(int count)
    {
        if (!_sorted)
        {
            if (_limit <= 0)
                return true;
            Sort();
        }
        _index = count >= _end - _index ? _end : _index + count;
        return true;
    }
}

// What OrderSource and TopSource share, so a program with both has it once.
static class Ordering
{
    // Count needs every predicate result, even for a small top n. Avoid
    // computing sort keys or allocating a buffer. TryGetCount and ToList's
    // sizing pass must never consume the input or invoke a callback.
    internal static bool TryCount<T, TSource>(ref TSource source, bool allowEnumeration, out int count)
        where TSource : ISeqSource<T>, allows ref struct
    {
        if (source.TryGetCount(out count, allowEnumeration))
            return true;
        if (!allowEnumeration)
            return false;
        count = 0;
        while (source.MoveNext())
            count = Seq.IncrementCount(count);
        return true;
    }

    // The source's items, copied into the arena before any key is computed,
    // as .NET buffers them; a list not created, and no memory taken, if
    // there are none.
    internal static ArenaList<T> Collect<T, TSource>(ref TSource source, Arena arena)
        where T : unmanaged where TSource : ISeqSource<T>, allows ref struct
    {
        if (!source.MoveNext())
            return default;
        ArenaList<T> items = source.TryGetCount(out int left) && left > 0
            ? ArenaList<T>.Create(arena, left + 1)
            : ArenaList<T>.Create(arena);
        if (!items.IsCreated || !items.Add(source.Current))
            OutOfMemory();
        while (source.MoveNext())
        {
            if (!items.Add(source.Current))
                OutOfMemory();
        }
        return items;
    }

    // 0, 1, ... count - 1 in a plain arena array: the positions to sort.
    internal static int* Positions(Arena arena, int count)
    {
        int* positions = arena.AllocArray<int>(count, Arena.DefaultAlign, zero: false);
        if (positions == null)
            OutOfMemory();
        unsafe
        {
            // SAFETY: positions holds count ints.
            for (int i = 0; i < count; i++)
                positions[i] = i;
        }
        return positions;
    }

    internal static void OutOfMemory() => throw new OutOfMemoryException();

    // Current: the item at the index-th of the end positions in order, with
    // the checks ArenaList.Get makes: the list first (Arena.DebugChecks: its
    // arena not reset or restored since), then the index, so that order is
    // read only where it holds positions (Current before MoveNext, or after
    // it returned false, stops the program).
    internal static T At<T>(ArenaList<T> items, int* order, int index, int end) where T : unmanaged
    {
        ReadOnlySpan<T> span;
        unsafe { span = items.AsSpan(); } // SAFETY: only read here, while the list isn't changed
        if ((uint)index >= (uint)end)
            Environment.FailFast("ArenaList: index out of range");
        unsafe { return span[order[index]]; } // SAFETY: order holds end positions (none when end is 0), each below items.Count
    }
}

/// <summary>Join's source: each item with each inner item whose key is equal.</summary>
public ref struct JoinSource<T, TSource, TInner, TInnerSource, TKey, TResult> : ISeqSource<TResult>
    where TInner : unmanaged
    where TKey : unmanaged
    where TSource : ISeqSource<T>, allows ref struct
    where TInnerSource : ISeqSource<TInner>, allows ref struct
{
    TSource _outer;
    readonly TInnerSource _inner;
    readonly Arena _arena;
    readonly Func<T, TKey> _outerKey;
    readonly Func<TInner, TKey> _innerKey;
    readonly Func<T, TInner, TResult> _result;
    ArenaLookup<TKey, TInner> _lookup; // made by the first MoveNext of each run
    bool _started;
    T? _item;
    ArenaList<TInner> _matches;
    int _match;
    [ScopeSafe("the program's result selector's value for the current pair, kept by the enumerator that the enumeration made and uses", nameof(MoveNext))]
    TResult _current = default!;

    internal JoinSource(TSource outer, TInnerSource inner, Arena arena, Func<T, TKey> outerKey, Func<TInner, TKey> innerKey, Func<T, TInner, TResult> result)
    {
        _outer = outer;
        _inner = inner;
        _arena = arena;
        _outerKey = outerKey;
        _innerKey = innerKey;
        _result = result;
    }

    public bool MoveNext()
    {
        bool first = false;
        if (!_started)
        {
            _started = true;
            // As .NET: no outer items, no lookup made (no inner key selector
            // run, no memory taken); no inner keys, no outer key selector run.
            if (!_outer.MoveNext())
                return false;
            _lookup = Seq.JoinLookup(_inner, _arena, _innerKey);
            first = true;
        }
        if (_lookup.Count == 0)
            return false;
        while (_match >= _matches.Count)
        {
            // The first outer item was read above, before the lookup.
            if (!first && !_outer.MoveNext())
                return false;
            first = false;
            _item = _outer.Current;
            TKey key = _outerKey(_item);
            _matches = _lookup[key];
            _match = 0;
        }
        _current = _result(_item!, _matches.Get(_match++));
        return true;
    }

    public TResult Current => _current;

    public bool TryGetSpan(out ReadOnlySpan<TResult> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = 0;
        return false;
    }

    public bool TrySkip(int count) => false;
}

/// <summary>GroupJoin's source: each item with the inner items whose key is equal.</summary>
public ref struct GroupJoinSource<T, TSource, TInner, TInnerSource, TKey, TResult> : ISeqSource<TResult>
    where TInner : unmanaged
    where TKey : unmanaged
    where TSource : ISeqSource<T>, allows ref struct
    where TInnerSource : ISeqSource<TInner>, allows ref struct
{
    TSource _outer;
    readonly TInnerSource _inner;
    readonly Arena _arena;
    readonly Func<T, TKey> _outerKey;
    readonly Func<TInner, TKey> _innerKey;
    readonly Func<T, ReadOnlyArenaList<TInner>, TResult> _result;
    ArenaLookup<TKey, TInner> _lookup; // made by the first MoveNext of each run
    bool _started;
    [ScopeSafe("the program's result selector's value for the current pair, kept by the enumerator that the enumeration made and uses", nameof(MoveNext))]
    TResult _current = default!;

    internal GroupJoinSource(TSource outer, TInnerSource inner, Arena arena, Func<T, TKey> outerKey, Func<TInner, TKey> innerKey, Func<T, ReadOnlyArenaList<TInner>, TResult> result)
    {
        _outer = outer;
        _inner = inner;
        _arena = arena;
        _outerKey = outerKey;
        _innerKey = innerKey;
        _result = result;
    }

    public bool MoveNext()
    {
        // As .NET: the outer item first, and the lookup made only if there is
        // one (no inner key selector run, no memory taken, for none).
        if (!_outer.MoveNext())
            return false;
        if (!_started)
        {
            _started = true;
            _lookup = Seq.JoinLookup(_inner, _arena, _innerKey);
        }
        T item = _outer.Current;
        TKey key = _outerKey(item);
        _current = _result(item, new ReadOnlyArenaList<TInner>(_lookup[key]));
        return true;
    }

    public TResult Current => _current;

    public bool TryGetSpan(out ReadOnlySpan<TResult> span)
    {
        span = default;
        return false;
    }

    // Not known without running the selectors, which .NET's Count runs too.
    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = 0;
        return false;
    }

    public bool TrySkip(int count) => false;
}

/// <summary>
/// An ArenaList seen read only: GroupJoin's matches, which other items with
/// the same key get too. Count, Get, foreach and AsQuery, as the list's.
/// </summary>
public readonly struct ReadOnlyArenaList<T> where T : unmanaged
{
    readonly ArenaList<T> _list;

    internal ReadOnlyArenaList(ArenaList<T> list) => _list = list;

    /// <summary>The number of items (0 for none).</summary>
    public int Count => _list.Count;

    /// <summary>The item at <paramref name="index"/>.</summary>
    public T Get(int index) => _list.Get(index);

    /// <summary>A query over the items.</summary>
    public Query<T, ArenaListSource<T>> AsQuery() => _list.AsQuery();

    /// <summary>For foreach: the items, in order.</summary>
    public Query<T, ArenaListSource<T>> GetEnumerator() => _list.AsQuery();
}

/// <summary>Skip's source.</summary>
public ref struct SkipSource<T, TSource> : ISeqSource<T> where TSource : ISeqSource<T>, allows ref struct
{
    TSource _source;
    int _skip;

    internal SkipSource(TSource source, int count)
    {
        _source = source;
        _skip = count < 0 ? 0 : count; // as .NET: a negative count skips none
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        // Over a span, list or range (Select included), in one step.
        if (_skip > 0 && _source.TrySkip(_skip))
            _skip = 0;
        while (_skip > 0)
        {
            _skip--;
            if (!_source.MoveNext())
                return false;
        }
        return _source.MoveNext();
    }

    public T Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _source.Current;
    }

    public bool TryGetSpan(out ReadOnlySpan<T> span)
    {
        span = default;
        return false;
    }

    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        if (!_source.TryGetCount(out count, allowEnumeration))
            return false;
        count = count > _skip ? count - _skip : 0;
        return true;
    }

    public bool TrySkip(int count)
    {
        if (_skip > 0)
        {
            if (!_source.TrySkip(_skip))
                return false;
            _skip = 0;
        }
        return _source.TrySkip(count);
    }
}
