// AsParallel: a query whose Sum, Count, Min or Max runs on every processor at
// once, as PLINQ's does: over a span, a string, a List<T>, a BitArray or
// another .NET collection (Dictionary, its Keys and Values, HashSet, Queue,
// Stack) started from AsQuery() (plain AsParallel() on those is PLINQ's), and
// over a RefList<T>, an ArenaList<T>, ArenaQueue<T>, ArenaStack<T>,
// ArenaPriorityQueue or ArenaLinkedList<T>, a Dict or a StrDict (or their Keys
// or Values), an ArenaHashSet, a Pool (its items or Handles), a scratch
// collection or a StrBuilder directly.
//
//   long total = orders.AsQuery().AsParallel()
//                      .Where(static o => o.Amount > 100)
//                      .Select(static o => (long)o.Amount)
//                      .Sum();
//
// Where and Select (with a lambda, a state for it, or a struct) don't run
// anything: they record the operators. Sum then cuts the span into one
// chunk per processor (at most; a chunk is at least MinChunk items), and on
// each thread runs the same query, built the usual way (Seq.cs), over its
// chunk, so a query straight over a chunk still gets SeqSimd's vectors. The
// results of the chunks are then combined in order:
//
//   span:     [ chunk 0 ][ chunk 1 ][ chunk 2 ][ chunk 3 ]
//   threads:   caller     worker     worker     worker      (Parallel.For)
//   each:      Where -> Select -> Sum over its chunk
//   result:    ((r0 + r1) + r2) + r3
//
// As with PLINQ, the answer can depend on how many chunks there are where the
// order of adding matters: the rounding of a double Sum, and whether an int
// Sum overflows on the way (a running total checks per chunk, then the
// chunks' totals are added, checked). Where order doesn't matter (Count, Min,
// Max, a Sum that fits) it's the answer of the query run in one piece.
//
// The lambdas and struct operators run on several threads at once, so they
// must only read what they share. A throw in one ends the program, as a throw
// in any Parallel.For does (PLINQ would collect it in an AggregateException).
// Where there are no threads (WebAssembly, DOS, UEFI, the C64) or one
// processor, the query runs on the calling thread, in one piece.
//
// A Dict, a StrDict, an ArenaHashSet, a Pool or an ArenaLinkedList is cut
// into ranges of its table's or pool's slots, each chunk skipping the empty ones
// (SlotSource). A collection that can only be
// enumerated isn't cut by index: the threads take batches of items from its
// enumerator in turn (RunEnumerated).
//
// Building and running one allocates nothing: the job and the chunks' results
// live on the caller's stack, which outlives the workers, as Parallel.For's
// job does. A program that never calls AsParallel gets none of this.

#nullable enable annotations
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// One step of a <see cref="ParallelQuery{TIn, TItems, T, TStage}"/>: builds a query
/// over items of type T from one over a chunk of the span, and hands it to the
/// terminal (Sum, Count, ...). Where and Select add one each.
/// </summary>
public interface ISeqStage<TIn, T>
{
    /// <summary>Applies this stage's operators to <paramref name="query"/> and runs <paramref name="terminal"/> on the result.</summary>
    TPartial Run<TSource, TPartial, TTerminal>(Query<TIn, TSource> query, TTerminal terminal)
        where TSource : ISeqSource<TIn>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<T, TPartial>, allows ref struct;
}

/// <summary>What a parallel query ends with: its result over one chunk, and how two chunks' results combine.</summary>
public interface ISeqTerminal<T, TPartial> where TPartial : unmanaged
{
    /// <summary>The result over one chunk's query.</summary>
    TPartial Run<TSource>(Query<T, TSource> query) where TSource : ISeqSource<T>, allows ref struct;

    /// <summary>The result of two chunks, <paramref name="left"/> before <paramref name="right"/>.</summary>
    TPartial Combine(TPartial left, TPartial right);
}

/// <summary>
/// Where a <see cref="ParallelQuery{TIn, TItems, T, TStage}"/>'s items come
/// from, and how they're shared out between the threads.
/// </summary>
public interface IParallelItems<TIn>
{
    /// <summary>Runs <paramref name="stage"/> and then <paramref name="terminal"/> over the items, on every processor.</summary>
    TPartial Run<TOut, TStage, TPartial, TTerminal>(TStage stage, TTerminal terminal)
        where TStage : ISeqStage<TIn, TOut>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TOut, TPartial>, allows ref struct;
}

/// <summary>A query whose result is computed on several threads: see <see cref="Seq.AsParallel{T}(ReadOnlySpan{T})"/>.</summary>
public ref struct ParallelQuery<TIn, TItems, T, TStage>
    where TItems : IParallelItems<TIn>, allows ref struct
    where TStage : ISeqStage<TIn, T>, allows ref struct
{
    readonly TItems _items;
    readonly TStage _stage;

    internal ParallelQuery(TItems items, TStage stage)
    {
        _items = items;
        _stage = stage;
    }

    /// <summary>The items <paramref name="predicate"/> accepts. It runs on several threads at once.</summary>
    public ParallelQuery<TIn, TItems, T, WhereStage<TIn, T, TStage>> Where(Func<T, bool> predicate)
        => new(_items, new WhereStage<TIn, T, TStage>(_stage, predicate));

    /// <summary>The items <paramref name="predicate"/> accepts, with <paramref name="state"/> passed to it. It runs on several threads at once.</summary>
    public ParallelQuery<TIn, TItems, T, WhereStateStage<TIn, T, TState, TStage>> Where<TState>(TState state, Func<TState, T, bool> predicate)
        => new(_items, new WhereStateStage<TIn, T, TState, TStage>(_stage, state, predicate));

    /// <summary>The items <paramref name="predicate"/>, a struct, accepts: see <see cref="ISeqPredicate{T}"/>.</summary>
    public ParallelQuery<TIn, TItems, T, WhereStructStage<TIn, T, TPredicate, TStage>> Where<TPredicate>(TPredicate predicate)
        where TPredicate : struct, ISeqPredicate<T>, allows ref struct
        => new(_items, new WhereStructStage<TIn, T, TPredicate, TStage>(_stage, predicate));

    /// <summary>Each item turned into another by <paramref name="selector"/>. It runs on several threads at once.</summary>
    public ParallelQuery<TIn, TItems, TResult, SelectStage<TIn, T, TResult, TStage>> Select<TResult>(Func<T, TResult> selector)
        => new(_items, new SelectStage<TIn, T, TResult, TStage>(_stage, selector));

    /// <summary>Each item turned into another by <paramref name="selector"/>, with <paramref name="state"/> passed to it. It runs on several threads at once.</summary>
    public ParallelQuery<TIn, TItems, TResult, SelectStateStage<TIn, T, TState, TResult, TStage>> Select<TState, TResult>(TState state, Func<TState, T, TResult> selector)
        => new(_items, new SelectStateStage<TIn, T, TState, TResult, TStage>(_stage, state, selector));

    /// <summary>Each item turned into another by <paramref name="selector"/>, a struct: Select&lt;Square, long&gt;(new()).</summary>
    public ParallelQuery<TIn, TItems, TResult, SelectStructStage<TIn, T, TResult, TSelector, TStage>> Select<TSelector, TResult>(TSelector selector)
        where TSelector : struct, ISeqSelector<T, TResult>, allows ref struct
        => new(_items, new SelectStructStage<TIn, T, TResult, TSelector, TStage>(_stage, selector));

    /// <summary>The number of items.</summary>
    public int Count() => Run<int, CountTerminal<T>>(default);

    internal TPartial Run<TPartial, TTerminal>(TTerminal terminal)
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<T, TPartial>, allows ref struct
        => _items.Run<T, TStage, TPartial, TTerminal>(_stage, terminal);
}

// The sources. A span, a List and an ArenaList are cut into one chunk per
// processor by index; the other collections can only be enumerated, so the
// threads take turns pulling batches from one enumerator (RunEnumerated).

/// <summary>Items read by index, as a query over any range of them: the chunks of SeqParallel.RunRanges.</summary>
internal interface ISeqRanges<T, TSource> where TSource : ISeqSource<T>, allows ref struct
{
    /// <summary>How many items there are when the query starts.</summary>
    int Length { get; }

    /// <summary>The items from <paramref name="start"/> up to <paramref name="end"/>.</summary>
    TSource Range(int start, int end);
}

internal readonly ref struct SpanRanges<T> : ISeqRanges<T, SpanSource<T>>
{
    readonly ReadOnlySpan<T> _span;

    internal SpanRanges(ReadOnlySpan<T> span) => _span = span;

    public int Length => _span.Length;

    public SpanSource<T> Range(int start, int end) => new(_span.Slice(start, end - start));
}

internal readonly struct BitArrayRanges : ISeqRanges<bool, BitArraySource>
{
    readonly BitArray _bits;

    internal BitArrayRanges(BitArray bits) => _bits = bits;

    public int Length => _bits.Length;

    public BitArraySource Range(int start, int end) => new(_bits, start, end);
}

/// <summary>
/// A table of slots, some holding an item: a Dict's or an ArenaHashSet's,
/// cut into ranges of slots by AsParallel. A slot index below Length must
/// stay readable while the query runs.
/// </summary>
public interface ISeqSlots<T>
{
    /// <summary>How many slots there are when the query starts.</summary>
    int Length { get; }

    /// <summary>How many slots hold an item now.</summary>
    int Count { get; }

    /// <summary>The item in <paramref name="slot"/>, if it holds one.</summary>
    bool TryGet(int slot, out T item);
}

/// <summary>
/// The items in a range of slots, in slot order (the order foreach gives):
/// a Dict's or an ArenaHashSet's, all of them (AsQuery) or one chunk.
/// </summary>
public struct SlotSource<T, TSlots> : ISeqSource<T> where TSlots : struct, ISeqSlots<T>
{
    readonly TSlots _slots;
    readonly int _end;
    readonly bool _whole; // every slot, so the count is the table's
    int _index;
    int _read;
    [ScopeSafe("the enumerator's current item, which TryGet hands back from the source; the enumerator lives for the enumeration that made it", nameof(MoveNext))]
    T _current;

    internal SlotSource(TSlots slots, int start, int end)
    {
        _slots = slots;
        _index = start - 1;
        _end = end;
        _whole = start == 0 && end == slots.Length;
        _read = 0;
        _current = default!;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MoveNext()
    {
        // The whole table reads to its end as it is now (a map's grows as
        // keys are added, and its Count, which TryGetCount gives, counts
        // them); a chunk of AsParallel reads its own range.
        int end = _whole ? _slots.Length : _end;
        while (++_index < end)
        {
            if (_slots.TryGet(_index, out _current))
            {
                _read++;
                return true;
            }
        }
        return false;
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

    // The table's Count, as for .NET's collections; a chunk's isn't known
    // without reading its slots.
    public bool TryGetCount(out int count, bool allowEnumeration = false)
    {
        count = _whole ? Math.Max(_slots.Count - _read, 0) : 0;
        return _whole;
    }

    public bool TrySkip(int count) => false;
}

internal readonly struct SlotRanges<T, TSlots> : ISeqRanges<T, SlotSource<T, TSlots>> where TSlots : struct, ISeqSlots<T>
{
    readonly TSlots _slots;

    internal SlotRanges(TSlots slots) => _slots = slots;

    public int Length => _slots.Length;

    public SlotSource<T, TSlots> Range(int start, int end) => new(_slots, start, end);
}

/// <summary>The items of a Dict or an ArenaHashSet, in chunks of slots, combined in slot order.</summary>
public readonly struct SlotItems<T, TSlots> : IParallelItems<T> where TSlots : struct, ISeqSlots<T>
{
    readonly TSlots _slots;

    internal SlotItems(TSlots slots) => _slots = slots;

    public TPartial Run<TOut, TStage, TPartial, TTerminal>(TStage stage, TTerminal terminal)
        where TStage : ISeqStage<T, TOut>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TOut, TPartial>, allows ref struct
        => SeqParallel.RunRanges<T, SlotRanges<T, TSlots>, SlotSource<T, TSlots>, TOut, TStage, TPartial, TTerminal>(new SlotRanges<T, TSlots>(_slots), stage, terminal);
}

/// <summary>The slots of a Dict with a comparer, as pairs.</summary>
public readonly struct DictSlots<TKey, TValue, TComparer> : ISeqSlots<Dict<TKey, TValue, TComparer>.Pair>
    where TKey : unmanaged
    where TValue : unmanaged
    where TComparer : unmanaged, IEqualityComparer<TKey>
{
    readonly Dict<TKey, TValue, TComparer> _dict;

    internal DictSlots(Dict<TKey, TValue, TComparer> dict)
    {
        _dict = dict;
        _ = _dict.SlotCount; // under Arena.DebugChecks, stops on a map whose memory was freed
    }

    public int Length => _dict.SlotEnd; // live: entries added since the query was made are read too

    public int Count => _dict.Count;

    public bool TryGet(int slot, out Dict<TKey, TValue, TComparer>.Pair item)
    {
        bool used = _dict.TryGetSlot(slot, out item.Key, out item.Value);
        return used;
    }
}

/// <summary>The slots of a Dict, as pairs.</summary>
public readonly struct DictSlots<TKey, TValue> : ISeqSlots<Dict<TKey, TValue>.Pair>
    where TKey : unmanaged
    where TValue : unmanaged
{
    readonly Dict<TKey, TValue, DefaultEqualityComparer<TKey>> _map;

    internal DictSlots(Dict<TKey, TValue> dict)
    {
        _map = dict.Map;
        _ = _map.SlotCount; // under Arena.DebugChecks, stops on a map whose memory was freed
    }

    public int Length => _map.SlotEnd; // live: entries added since the query was made are read too

    public int Count => _map.Count;

    public bool TryGet(int slot, out Dict<TKey, TValue>.Pair item)
    {
        bool used = _map.TryGetSlot(slot, out item.Key, out item.Value);
        return used;
    }
}

/// <summary>The slots of a StrDict, as pairs.</summary>
public readonly struct StrDictSlots<TValue> : ISeqSlots<StrDict<TValue>.Pair>
{
    readonly StrDict<TValue> _dict;

    internal StrDictSlots(StrDict<TValue> dict)
    {
        _dict = dict;
        _ = _dict.SlotCount; // under Arena.DebugChecks, stops on a map whose memory was freed
    }

    public int Length => _dict.SlotEnd; // live: entries added since the query was made are read too

    public int Count => _dict.Count;

    public bool TryGet(int slot, out StrDict<TValue>.Pair item) => _dict.TryGetSlot(slot, out item);
}

/// <summary>The slots of a Dict, as keys.</summary>
public readonly struct DictKeySlots<TKey, TValue, TComparer> : ISeqSlots<TKey>
    where TKey : unmanaged
    where TValue : unmanaged
    where TComparer : unmanaged, IEqualityComparer<TKey>
{
    readonly Dict<TKey, TValue, TComparer> _dict;

    internal DictKeySlots(Dict<TKey, TValue, TComparer> dict)
    {
        _dict = dict;
        _ = _dict.SlotCount; // under Arena.DebugChecks, stops on a map whose memory was freed
    }

    public int Length => _dict.SlotEnd; // live: entries added since the query was made are read too

    public int Count => _dict.Count;

    public bool TryGet(int slot, out TKey item) => _dict.TryGetSlot(slot, out item, out _);
}

/// <summary>The slots of a Dict, as values.</summary>
public readonly struct DictValueSlots<TKey, TValue, TComparer> : ISeqSlots<TValue>
    where TKey : unmanaged
    where TValue : unmanaged
    where TComparer : unmanaged, IEqualityComparer<TKey>
{
    readonly Dict<TKey, TValue, TComparer> _dict;

    internal DictValueSlots(Dict<TKey, TValue, TComparer> dict)
    {
        _dict = dict;
        _ = _dict.SlotCount; // under Arena.DebugChecks, stops on a map whose memory was freed
    }

    public int Length => _dict.SlotEnd; // live: entries added since the query was made are read too

    public int Count => _dict.Count;

    public bool TryGet(int slot, out TValue item) => _dict.TryGetSlot(slot, out _, out item);
}

/// <summary>The slots of a StrDict, as keys.</summary>
public readonly struct StrDictKeySlots<TValue> : ISeqSlots<string>
{
    readonly StrDict<TValue> _dict;

    internal StrDictKeySlots(StrDict<TValue> dict)
    {
        _dict = dict;
        _ = _dict.SlotCount; // under Arena.DebugChecks, stops on a map whose memory was freed
    }

    public int Length => _dict.SlotEnd; // live: entries added since the query was made are read too

    public int Count => _dict.Count;

    public bool TryGet(int slot, out string item)
    {
        bool used = _dict.TryGetSlot(slot, out StrDict<TValue>.Pair pair);
        item = pair.Key;
        return used;
    }
}

/// <summary>The slots of a StrDict, as values.</summary>
public readonly struct StrDictValueSlots<TValue> : ISeqSlots<TValue>
{
    readonly StrDict<TValue> _dict;

    internal StrDictValueSlots(StrDict<TValue> dict)
    {
        _dict = dict;
        _ = _dict.SlotCount; // under Arena.DebugChecks, stops on a map whose memory was freed
    }

    public int Length => _dict.SlotEnd; // live: entries added since the query was made are read too

    public int Count => _dict.Count;

    public bool TryGet(int slot, out TValue item)
    {
        bool used = _dict.TryGetSlot(slot, out StrDict<TValue>.Pair pair);
        item = pair.Value;
        return used;
    }
}

/// <summary>The slots of an ArenaHashSet, as items.</summary>
public readonly struct ArenaHashSetSlots<T, TComparer> : ISeqSlots<T>
    where T : unmanaged
    where TComparer : unmanaged, IEqualityComparer<T>
{
    readonly Dict<T, byte, TComparer> _map;

    internal ArenaHashSetSlots(ArenaHashSet<T, TComparer> set)
    {
        _map = set.Map;
        _ = _map.SlotCount; // under Arena.DebugChecks, stops on a map whose memory was freed
    }

    public int Length => _map.SlotEnd; // live: entries added since the query was made are read too

    public int Count => _map.Count;

    public bool TryGet(int slot, out T item) => _map.TryGetSlot(slot, out item, out _);
}

internal readonly struct PriorityQueueRanges<TElement, TPriority, TComparer> : ISeqRanges<(TElement Element, TPriority Priority), PriorityQueueSource<TElement, TPriority, TComparer>>
    where TElement : unmanaged
    where TPriority : unmanaged
    where TComparer : unmanaged, IComparer<TPriority>
{
    readonly ArenaPriorityQueue<TElement, TPriority, TComparer> _queue;

    internal PriorityQueueRanges(ArenaPriorityQueue<TElement, TPriority, TComparer> queue) => _queue = queue;

    public int Length => _queue.Count;

    public PriorityQueueSource<TElement, TPriority, TComparer> Range(int start, int end) => new(_queue, start, end);
}

/// <summary>The elements of an ArenaPriorityQueue with their priorities, in chunks of its heap, combined in heap order.</summary>
public readonly struct PriorityQueueItems<TElement, TPriority, TComparer> : IParallelItems<(TElement Element, TPriority Priority)>
    where TElement : unmanaged
    where TPriority : unmanaged
    where TComparer : unmanaged, IComparer<TPriority>
{
    readonly ArenaPriorityQueue<TElement, TPriority, TComparer> _queue;

    internal PriorityQueueItems(ArenaPriorityQueue<TElement, TPriority, TComparer> queue) => _queue = queue;

    public TPartial Run<TOut, TStage, TPartial, TTerminal>(TStage stage, TTerminal terminal)
        where TStage : ISeqStage<(TElement Element, TPriority Priority), TOut>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TOut, TPartial>, allows ref struct
        => SeqParallel.RunRanges<(TElement Element, TPriority Priority), PriorityQueueRanges<TElement, TPriority, TComparer>, PriorityQueueSource<TElement, TPriority, TComparer>, TOut, TStage, TPartial, TTerminal>(
            new PriorityQueueRanges<TElement, TPriority, TComparer>(_queue), stage, terminal);
}

/// <summary>The slots of a Pool, as items.</summary>
public readonly struct PoolSlots<T> : ISeqSlots<T> where T : unmanaged
{
    readonly Pool<T> _pool;

    internal PoolSlots(Pool<T> pool)
    {
        _pool = pool;
        Length = pool.SlotCount;
    }

    public int Length { get; }

    public int Count => _pool.Count;

    public bool TryGet(int slot, out T item) => _pool.TryGetSlot(slot, out item);
}

/// <summary>The slots of a Pool, as handles, as its foreach gives them.</summary>
public readonly struct PoolHandleSlots<T> : ISeqSlots<Handle<T>> where T : unmanaged
{
    readonly Pool<T> _pool;

    internal PoolHandleSlots(Pool<T> pool)
    {
        _pool = pool;
        Length = pool.SlotCount;
    }

    public int Length { get; }

    public int Count => _pool.Count;

    public bool TryGet(int slot, out Handle<T> item) => _pool.TryGetHandle(slot, out item);
}

/// <summary>The slots of an ArenaLinkedList's pool, as items, in slot order (not the list's).</summary>
public readonly struct LinkedListSlots<T> : ISeqSlots<T> where T : unmanaged
{
    readonly Pool<ArenaLinkedListNode<T>> _nodes;

    internal LinkedListSlots(ArenaLinkedList<T> list)
    {
        _nodes = list.Nodes;
        Length = _nodes.SlotCount;
    }

    public int Length { get; }

    public int Count => _nodes.Count;

    public bool TryGet(int slot, out T item)
    {
        bool live = _nodes.TryGetSlot(slot, out ArenaLinkedListNode<T> node);
        item = node.Value;
        return live;
    }
}

internal readonly struct RefListRanges<T> : ISeqRanges<T, RefListSource<T>> where T : class?
{
    readonly RefList<T> _list;

    internal RefListRanges(RefList<T> list) => _list = list;

    public int Length => _list.Count;

    public RefListSource<T> Range(int start, int end) => new(_list, start, end);
}

/// <summary>The references in a RefList, in chunks by index, combined in order.</summary>
public readonly struct RefListItems<T> : IParallelItems<T> where T : class?
{
    readonly RefList<T> _list;

    internal RefListItems(RefList<T> list) => _list = list;

    public TPartial Run<TOut, TStage, TPartial, TTerminal>(TStage stage, TTerminal terminal)
        where TStage : ISeqStage<T, TOut>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TOut, TPartial>, allows ref struct
        => SeqParallel.RunRanges<T, RefListRanges<T>, RefListSource<T>, TOut, TStage, TPartial, TTerminal>(new RefListRanges<T>(_list), stage, terminal);
}

/// <summary>The bits of a BitArray, in chunks.</summary>
public readonly struct BitArrayItems : IParallelItems<bool>
{
    readonly BitArray _bits;

    internal BitArrayItems(BitArray bits) => _bits = bits;

    public TPartial Run<TOut, TStage, TPartial, TTerminal>(TStage stage, TTerminal terminal)
        where TStage : ISeqStage<bool, TOut>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TOut, TPartial>, allows ref struct
        => SeqParallel.RunRanges<bool, BitArrayRanges, BitArraySource, TOut, TStage, TPartial, TTerminal>(new BitArrayRanges(_bits), stage, terminal);
}

/// <summary>The items of a span, in chunks.</summary>
public readonly ref struct SpanItems<T> : IParallelItems<T>
{
    readonly ReadOnlySpan<T> _span;

    internal SpanItems(ReadOnlySpan<T> span) => _span = span;

    public TPartial Run<TOut, TStage, TPartial, TTerminal>(TStage stage, TTerminal terminal)
        where TStage : ISeqStage<T, TOut>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TOut, TPartial>, allows ref struct
        => SeqParallel.Run<T, TOut, TStage, TPartial, TTerminal>(_span, stage, terminal);
}

/// <summary>The items of a List, in chunks, read when the query runs.</summary>
public readonly struct ListItems<T> : IParallelItems<T>
{
    readonly List<T> _list;

    internal ListItems(List<T> list) => _list = list;

    public TPartial Run<TOut, TStage, TPartial, TTerminal>(TStage stage, TTerminal terminal)
        where TStage : ISeqStage<T, TOut>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TOut, TPartial>, allows ref struct
    {
        // A List's items as they are now, as PLINQ reads a List by index. A
        // lambda that changes the list's size meanwhile is a mistake (a race
        // on .NET too): it stops the program after the run, with .NET's
        // message for a change. A lambda that grows the list moves it to a
        // new array; the chunks go on reading the old one, which the list
        // keeps until the run ends (StartRead), as .NET's GC would.
        int count = _list.Count;
        int capacity = _list.Capacity;
        TPartial result;
#if ZERO_DOTNET
        // SAFETY: .NET's GC keeps the array while the span is in use.
        unsafe { result = SeqParallel.Run<T, TOut, TStage, TPartial, TTerminal>(CollectionsMarshal.AsSpan(_list), stage, terminal); }
#else
        T[]? items = _list._items;
        T[]? outer = _list.StartRead(items!);
        // SAFETY: the span is the array StartRead keeps until EndRead.
        unsafe { result = SeqParallel.Run<T, TOut, TStage, TPartial, TTerminal>(CollectionsMarshal.AsSpan(_list), stage, terminal); }
        _list.EndRead(items!, outer);
#endif
        ListStorage.CheckUnchanged(count, capacity, _list.Count, _list.Capacity);
        return result;
    }
}

/// <summary>The items of an ArenaList, in chunks, read when the query runs.</summary>
public readonly struct ArenaListItems<T> : IParallelItems<T> where T : unmanaged
{
    readonly ArenaList<T> _list;

    internal ArenaListItems(ArenaList<T> list) => _list = list;

    public TPartial Run<TOut, TStage, TPartial, TTerminal>(TStage stage, TTerminal terminal)
        where TStage : ISeqStage<T, TOut>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TOut, TPartial>, allows ref struct
    {
        // SAFETY: an item a lambda adds meanwhile isn't read, and a grown
        // ArenaList keeps its old buffer until the arena is reset.
        int count = _list.Count;
        int previous = _list.Capacity;
        TPartial result;
        unsafe { result = SeqParallel.Run<T, TOut, TStage, TPartial, TTerminal>(_list.AsSpan(), stage, terminal); }
        ListStorage.CheckUnchanged(count, previous, _list.Count, _list.Capacity);
        return result;
    }
}

/// <summary>The items of an ArenaQueue, oldest first, in chunks, read when the query runs.</summary>
public readonly struct ArenaQueueItems<T> : IParallelItems<T> where T : unmanaged
{
    readonly ArenaQueue<T> _queue;

    internal ArenaQueueItems(ArenaQueue<T> queue) => _queue = queue;

    public TPartial Run<TOut, TStage, TPartial, TTerminal>(TStage stage, TTerminal terminal)
        where TStage : ISeqStage<T, TOut>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TOut, TPartial>, allows ref struct
    {
        // SAFETY: as ArenaListItems: an item a lambda adds meanwhile isn't
        // read, and a grown queue keeps its old buffer until the arena is reset.
        int count = _queue.Count;
        int previous = _queue.Head;
        TPartial result;
        unsafe { result = SeqParallel.Run<T, TOut, TStage, TPartial, TTerminal>(_queue.ItemsNow(), stage, terminal); }
        ListStorage.CheckUnchanged(count, previous, _queue.Count, _queue.Head);
        return result;
    }
}

/// <summary>
/// The items of an ArenaStack, in chunks from the bottom up (its foreach
/// goes from the top down), read when the query runs.
/// </summary>
public readonly struct ArenaStackItems<T> : IParallelItems<T> where T : unmanaged
{
    readonly ArenaStack<T> _stack;

    internal ArenaStackItems(ArenaStack<T> stack) => _stack = stack;

    public TPartial Run<TOut, TStage, TPartial, TTerminal>(TStage stage, TTerminal terminal)
        where TStage : ISeqStage<T, TOut>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TOut, TPartial>, allows ref struct
    {
        // SAFETY: as ArenaListItems: an item a lambda pushes meanwhile isn't
        // read, and a grown list keeps its old buffer until the arena's reset.
        unsafe { return SeqParallel.Run<T, TOut, TStage, TPartial, TTerminal>(_stack.Items.AsSpan(), stage, terminal); }
    }
}

/// <summary>
/// The items of a collection that can only be enumerated (a Dictionary, its
/// Keys or Values, a HashSet, a Queue, a Stack), pulled in batches.
/// </summary>
public readonly struct CollectionItems<T, TCollection, TEnumerator> : IParallelItems<T>
    where TCollection : class, IReadOnlyCollection<T>
    where TEnumerator : struct, IEnumerator<T>
{
    readonly TCollection _collection;
    readonly TEnumerator _items;

    internal CollectionItems(TCollection collection, TEnumerator items)
    {
        _collection = collection;
        _items = items;
    }

    public TPartial Run<TOut, TStage, TPartial, TTerminal>(TStage stage, TTerminal terminal)
        where TStage : ISeqStage<T, TOut>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TOut, TPartial>, allows ref struct
        => SeqParallel.RunEnumerated<T, TCollection, TEnumerator, TOut, TStage, TPartial, TTerminal>(_collection, _items, stage, terminal);
}

/// <summary>A min or max over one chunk, which may have had no items.</summary>
public struct SeqBest<T> where T : unmanaged
{
    /// <summary>Whether the chunk had an item.</summary>
    public bool Found;

    /// <summary>The smallest or largest item, if found.</summary>
    public T Value;
}

/// <summary>The query's start: the chunk itself.</summary>
public struct StartStage<T> : ISeqStage<T, T>
{
    public TPartial Run<TSource, TPartial, TTerminal>(Query<T, TSource> query, TTerminal terminal)
        where TSource : ISeqSource<T>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<T, TPartial>, allows ref struct
        => terminal.Run(query);
}

/// <summary>A Where in a parallel query.</summary>
public ref struct WhereStage<TIn, T, TInner> : ISeqStage<TIn, T> where TInner : ISeqStage<TIn, T>, allows ref struct
{
    readonly TInner _inner;
    readonly Func<T, bool> _predicate;

    internal WhereStage(TInner inner, Func<T, bool> predicate)
    {
        _inner = inner;
        _predicate = predicate;
    }

    public TPartial Run<TSource, TPartial, TTerminal>(Query<TIn, TSource> query, TTerminal terminal)
        where TSource : ISeqSource<TIn>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<T, TPartial>, allows ref struct
        => _inner.Run<TSource, TPartial, WhereTerminal<T, TPartial, TTerminal>>(query, new(terminal, _predicate));
}

/// <summary>A Where in a parallel query, with a state passed to its predicate.</summary>
public ref struct WhereStateStage<TIn, T, TState, TInner> : ISeqStage<TIn, T> where TInner : ISeqStage<TIn, T>, allows ref struct
{
    readonly TInner _inner;
    readonly TState _state;
    readonly Func<TState, T, bool> _predicate;

    internal WhereStateStage(TInner inner, TState state, Func<TState, T, bool> predicate)
    {
        _inner = inner;
        _state = state;
        _predicate = predicate;
    }

    public TPartial Run<TSource, TPartial, TTerminal>(Query<TIn, TSource> query, TTerminal terminal)
        where TSource : ISeqSource<TIn>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<T, TPartial>, allows ref struct
        => _inner.Run<TSource, TPartial, WhereStateTerminal<T, TState, TPartial, TTerminal>>(query, new(terminal, _state, _predicate));
}

/// <summary>A Where in a parallel query, with a struct predicate.</summary>
public ref struct WhereStructStage<TIn, T, TPredicate, TInner> : ISeqStage<TIn, T>
    where TPredicate : struct, ISeqPredicate<T>, allows ref struct
    where TInner : ISeqStage<TIn, T>, allows ref struct
{
    readonly TInner _inner;
    readonly TPredicate _predicate;

    internal WhereStructStage(TInner inner, TPredicate predicate)
    {
        _inner = inner;
        _predicate = predicate;
    }

    public TPartial Run<TSource, TPartial, TTerminal>(Query<TIn, TSource> query, TTerminal terminal)
        where TSource : ISeqSource<TIn>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<T, TPartial>, allows ref struct
        => _inner.Run<TSource, TPartial, WhereStructTerminal<T, TPredicate, TPartial, TTerminal>>(query, new(terminal, _predicate));
}

/// <summary>A Select in a parallel query.</summary>
public ref struct SelectStage<TIn, T, TResult, TInner> : ISeqStage<TIn, TResult> where TInner : ISeqStage<TIn, T>, allows ref struct
{
    readonly TInner _inner;
    readonly Func<T, TResult> _selector;

    internal SelectStage(TInner inner, Func<T, TResult> selector)
    {
        _inner = inner;
        _selector = selector;
    }

    public TPartial Run<TSource, TPartial, TTerminal>(Query<TIn, TSource> query, TTerminal terminal)
        where TSource : ISeqSource<TIn>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TResult, TPartial>, allows ref struct
        => _inner.Run<TSource, TPartial, SelectTerminal<T, TResult, TPartial, TTerminal>>(query, new(terminal, _selector));
}

/// <summary>A Select in a parallel query, with a state passed to its selector.</summary>
public ref struct SelectStateStage<TIn, T, TState, TResult, TInner> : ISeqStage<TIn, TResult> where TInner : ISeqStage<TIn, T>, allows ref struct
{
    readonly TInner _inner;
    readonly TState _state;
    readonly Func<TState, T, TResult> _selector;

    internal SelectStateStage(TInner inner, TState state, Func<TState, T, TResult> selector)
    {
        _inner = inner;
        _state = state;
        _selector = selector;
    }

    public TPartial Run<TSource, TPartial, TTerminal>(Query<TIn, TSource> query, TTerminal terminal)
        where TSource : ISeqSource<TIn>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TResult, TPartial>, allows ref struct
        => _inner.Run<TSource, TPartial, SelectStateTerminal<T, TState, TResult, TPartial, TTerminal>>(query, new(terminal, _state, _selector));
}

/// <summary>A Select in a parallel query, with a struct selector.</summary>
public ref struct SelectStructStage<TIn, T, TResult, TSelector, TInner> : ISeqStage<TIn, TResult>
    where TSelector : struct, ISeqSelector<T, TResult>, allows ref struct
    where TInner : ISeqStage<TIn, T>, allows ref struct
{
    readonly TInner _inner;
    readonly TSelector _selector;

    internal SelectStructStage(TInner inner, TSelector selector)
    {
        _inner = inner;
        _selector = selector;
    }

    public TPartial Run<TSource, TPartial, TTerminal>(Query<TIn, TSource> query, TTerminal terminal)
        where TSource : ISeqSource<TIn>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<TResult, TPartial>, allows ref struct
        => _inner.Run<TSource, TPartial, SelectStructTerminal<T, TResult, TSelector, TPartial, TTerminal>>(query, new(terminal, _selector));
}

// What each stage hands its inner stage: the terminal after it, with this
// stage's operator applied to the query first.

/// <summary>Where's step in a parallel query, run on a chunk.</summary>
public ref struct WhereTerminal<T, TPartial, TNext> : ISeqTerminal<T, TPartial>
    where TPartial : unmanaged
    where TNext : ISeqTerminal<T, TPartial>, allows ref struct
{
    TNext _next;
    readonly Func<T, bool> _predicate;

    internal WhereTerminal(TNext next, Func<T, bool> predicate)
    {
        _next = next;
        _predicate = predicate;
    }

    public TPartial Run<TSource>(Query<T, TSource> query) where TSource : ISeqSource<T>, allows ref struct
        => _next.Run(query.Where(_predicate));

    public TPartial Combine(TPartial left, TPartial right) => _next.Combine(left, right);
}

/// <summary>Where's step with a state, run on a chunk.</summary>
public ref struct WhereStateTerminal<T, TState, TPartial, TNext> : ISeqTerminal<T, TPartial>
    where TPartial : unmanaged
    where TNext : ISeqTerminal<T, TPartial>, allows ref struct
{
    TNext _next;
    readonly TState _state;
    readonly Func<TState, T, bool> _predicate;

    internal WhereStateTerminal(TNext next, TState state, Func<TState, T, bool> predicate)
    {
        _next = next;
        _state = state;
        _predicate = predicate;
    }

    public TPartial Run<TSource>(Query<T, TSource> query) where TSource : ISeqSource<T>, allows ref struct
        => _next.Run(query.Where(_state, _predicate));

    public TPartial Combine(TPartial left, TPartial right) => _next.Combine(left, right);
}

/// <summary>Where's step with a struct predicate, run on a chunk.</summary>
public ref struct WhereStructTerminal<T, TPredicate, TPartial, TNext> : ISeqTerminal<T, TPartial>
    where TPredicate : struct, ISeqPredicate<T>, allows ref struct
    where TPartial : unmanaged
    where TNext : ISeqTerminal<T, TPartial>, allows ref struct
{
    TNext _next;
    readonly TPredicate _predicate;

    internal WhereStructTerminal(TNext next, TPredicate predicate)
    {
        _next = next;
        _predicate = predicate;
    }

    public TPartial Run<TSource>(Query<T, TSource> query) where TSource : ISeqSource<T>, allows ref struct
        => _next.Run(query.Where(_predicate));

    public TPartial Combine(TPartial left, TPartial right) => _next.Combine(left, right);
}

/// <summary>Select's step in a parallel query, run on a chunk.</summary>
public ref struct SelectTerminal<T, TResult, TPartial, TNext> : ISeqTerminal<T, TPartial>
    where TPartial : unmanaged
    where TNext : ISeqTerminal<TResult, TPartial>, allows ref struct
{
    TNext _next;
    readonly Func<T, TResult> _selector;

    internal SelectTerminal(TNext next, Func<T, TResult> selector)
    {
        _next = next;
        _selector = selector;
    }

    public TPartial Run<TSource>(Query<T, TSource> query) where TSource : ISeqSource<T>, allows ref struct
        => _next.Run(query.Select(_selector));

    public TPartial Combine(TPartial left, TPartial right) => _next.Combine(left, right);
}

/// <summary>Select's step with a state, run on a chunk.</summary>
public ref struct SelectStateTerminal<T, TState, TResult, TPartial, TNext> : ISeqTerminal<T, TPartial>
    where TPartial : unmanaged
    where TNext : ISeqTerminal<TResult, TPartial>, allows ref struct
{
    TNext _next;
    readonly TState _state;
    readonly Func<TState, T, TResult> _selector;

    internal SelectStateTerminal(TNext next, TState state, Func<TState, T, TResult> selector)
    {
        _next = next;
        _state = state;
        _selector = selector;
    }

    public TPartial Run<TSource>(Query<T, TSource> query) where TSource : ISeqSource<T>, allows ref struct
        => _next.Run(query.Select(_state, _selector));

    public TPartial Combine(TPartial left, TPartial right) => _next.Combine(left, right);
}

/// <summary>Select's step with a struct selector, run on a chunk.</summary>
public ref struct SelectStructTerminal<T, TResult, TSelector, TPartial, TNext> : ISeqTerminal<T, TPartial>
    where TSelector : struct, ISeqSelector<T, TResult>, allows ref struct
    where TPartial : unmanaged
    where TNext : ISeqTerminal<TResult, TPartial>, allows ref struct
{
    TNext _next;
    readonly TSelector _selector;

    internal SelectStructTerminal(TNext next, TSelector selector)
    {
        _next = next;
        _selector = selector;
    }

    public TPartial Run<TSource>(Query<T, TSource> query) where TSource : ISeqSource<T>, allows ref struct
        => _next.Run(query.Select<TSelector, TResult>(_selector));

    public TPartial Combine(TPartial left, TPartial right) => _next.Combine(left, right);
}

// The terminals: each chunk's result with the sequential operator, then
// combined as .NET combines PLINQ's partial results.

/// <summary>Count over a chunk.</summary>
public struct CountTerminal<T> : ISeqTerminal<T, int>
{
    public int Run<TSource>(Query<T, TSource> query) where TSource : ISeqSource<T>, allows ref struct => query.Count();
    public int Combine(int left, int right) => left + right; // at most the span's length
}

/// <summary>Sum of ints over a chunk.</summary>
public struct SumIntTerminal : ISeqTerminal<int, int>
{
    public int Run<TSource>(Query<int, TSource> query) where TSource : ISeqSource<int>, allows ref struct => query.Sum();
    public int Combine(int left, int right) => SeqParallel.AddChecked(left, right);
}

/// <summary>Sum of longs over a chunk.</summary>
public struct SumLongTerminal : ISeqTerminal<long, long>
{
    public long Run<TSource>(Query<long, TSource> query) where TSource : ISeqSource<long>, allows ref struct => query.Sum();
    public long Combine(long left, long right) => SeqParallel.AddChecked(left, right);
}

/// <summary>Sum of doubles over a chunk.</summary>
public struct SumDoubleTerminal : ISeqTerminal<double, double>
{
    public double Run<TSource>(Query<double, TSource> query) where TSource : ISeqSource<double>, allows ref struct => query.Sum();
    public double Combine(double left, double right) => left + right;
}

/// <summary>Min or Max of ints over a chunk.</summary>
public struct BestIntTerminal : ISeqTerminal<int, SeqBest<int>>
{
    internal bool _max;

    public SeqBest<int> Run<TSource>(Query<int, TSource> query) where TSource : ISeqSource<int>, allows ref struct
    {
        ReadOnlySpan<int> span;
        bool spanned;
        // SAFETY: read at once by SeqSimd, which runs none of the caller's code.
        unsafe { spanned = query.TryGetSpan(out span); }
        if (spanned)
        {
            if (span.IsEmpty)
                return default;
            return new SeqBest<int> { Found = true, Value = _max ? SeqSimd.MaxInts(span) : SeqSimd.MinInts(span) };
        }
        if (!query.MoveNext())
            return default;
        int best = query.Current;
        while (query.MoveNext())
            best = _max ? Math.Max(best, query.Current) : Math.Min(best, query.Current);
        return new SeqBest<int> { Found = true, Value = best };
    }

    public SeqBest<int> Combine(SeqBest<int> left, SeqBest<int> right)
    {
        if (!left.Found)
            return right;
        if (!right.Found)
            return left;
        left.Value = _max ? Math.Max(left.Value, right.Value) : Math.Min(left.Value, right.Value);
        return left;
    }
}

/// <summary>Min or Max of longs over a chunk.</summary>
public struct BestLongTerminal : ISeqTerminal<long, SeqBest<long>>
{
    internal bool _max;

    public SeqBest<long> Run<TSource>(Query<long, TSource> query) where TSource : ISeqSource<long>, allows ref struct
    {
        ReadOnlySpan<long> span;
        bool spanned;
        // SAFETY: read at once by SeqSimd, which runs none of the caller's code.
        unsafe { spanned = query.TryGetSpan(out span); }
        if (spanned)
        {
            if (span.IsEmpty)
                return default;
            return new SeqBest<long> { Found = true, Value = _max ? SeqSimd.MaxLongs(span) : SeqSimd.MinLongs(span) };
        }
        if (!query.MoveNext())
            return default;
        long best = query.Current;
        while (query.MoveNext())
            best = _max ? Math.Max(best, query.Current) : Math.Min(best, query.Current);
        return new SeqBest<long> { Found = true, Value = best };
    }

    public SeqBest<long> Combine(SeqBest<long> left, SeqBest<long> right)
    {
        if (!left.Found)
            return right;
        if (!right.Found)
            return left;
        left.Value = _max ? Math.Max(left.Value, right.Value) : Math.Min(left.Value, right.Value);
        return left;
    }
}

internal static class SeqParallel
{
    // The fewest items a chunk gets: below that, starting a thread costs
    // more than it saves.
    internal const int MinChunk = 2048;

    // What the threads of one Run share. Lives on the caller's stack.
    ref struct Job<TRanges, TStage, TTerminal, TPartial>
        where TRanges : allows ref struct
        where TStage : allows ref struct
        where TTerminal : allows ref struct
        where TPartial : unmanaged
    {
        public TRanges Ranges;
        public int Length;
        public int Chunks;
        public TStage Stage;
        public TTerminal Terminal;
        public TPartial* Results; // one per chunk
    }

    internal static TPartial Run<TIn, T, TStage, TPartial, TTerminal>(ReadOnlySpan<TIn> span, TStage stage, TTerminal terminal)
        where TStage : ISeqStage<TIn, T>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<T, TPartial>, allows ref struct
        => RunRanges<TIn, SpanRanges<TIn>, SpanSource<TIn>, T, TStage, TPartial, TTerminal>(new SpanRanges<TIn>(span), stage, terminal);

    // Items read by index (a span, a BitArray): cut into one chunk per
    // processor, each run as a query over its range, combined in order.
    internal static TPartial RunRanges<TIn, TRanges, TSource, T, TStage, TPartial, TTerminal>(TRanges ranges, TStage stage, TTerminal terminal)
        where TRanges : ISeqRanges<TIn, TSource>, allows ref struct
        where TSource : ISeqSource<TIn>, allows ref struct
        where TStage : ISeqStage<TIn, T>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<T, TPartial>, allows ref struct
    {
        int length = ranges.Length;
        int chunks = Math.Min(Parallel.ProcessorCount, Math.Max(1, length / MinChunk));
        if (chunks == 1)
            return stage.Run<TSource, TPartial, TTerminal>(new Query<TIn, TSource>(ranges.Range(0, length)), terminal);
        unsafe
        {
            // SAFETY: job and results live until Parallel.For returns, which
            // is after every chunk has run; the workers only reach them
            // through the pointer For passes them.
            TPartial* results = stackalloc TPartial[chunks];
            Job<TRanges, TStage, TTerminal, TPartial> job = default;
            job.Ranges = ranges;
            job.Length = length;
            job.Chunks = chunks;
            job.Stage = stage;
            job.Terminal = terminal;
            job.Results = results;
            Parallel.For(0, chunks, (nint)Unsafe.AsPointer(ref job), Chunk<TIn, TRanges, TSource, T, TStage, TPartial, TTerminal>.Body);
            TPartial result = results[0];
            for (int i = 1; i < chunks; i++)
                result = terminal.Combine(result, results[i]);
            return result;
        }
    }

    // The body Parallel.For runs per chunk. A static readonly field, made by
    // the static constructor on the calling thread, not a lambda cached on
    // first use (scripts/static-stores).
    static class Chunk<TIn, TRanges, TSource, T, TStage, TPartial, TTerminal>
        where TRanges : ISeqRanges<TIn, TSource>, allows ref struct
        where TSource : ISeqSource<TIn>, allows ref struct
        where TStage : ISeqStage<TIn, T>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<T, TPartial>, allows ref struct
    {
        internal static readonly Action<nint, int> Body = static (job, chunk) => Run(job, chunk);

        static void Run(nint pointer, int chunk)
        {
            unsafe
            {
                // SAFETY: pointer is RunRanges's job, alive until every chunk ran.
                ref Job<TRanges, TStage, TTerminal, TPartial> job = ref Unsafe.AsRef<Job<TRanges, TStage, TTerminal, TPartial>>((void*)pointer);
                int start = (int)((long)job.Length * chunk / job.Chunks);
                int end = (int)((long)job.Length * (chunk + 1) / job.Chunks);
                job.Results[chunk] = job.Stage.Run<TSource, TPartial, TTerminal>(new Query<TIn, TSource>(job.Ranges.Range(start, end)), job.Terminal);
            }
        }
    }

    // A batch: what a thread takes from the shared enumerator at a time.
    internal const int Batch = 256;

    [InlineArray(Batch)]
    struct BatchBuffer<T>
    {
        T _item;
    }

    // What the threads of one RunEnumerated share. Lives on the caller's stack.
    ref struct PullJob<TIn, TEnumerator, TStage, TTerminal, TPartial>
        where TStage : allows ref struct
        where TTerminal : allows ref struct
        where TPartial : unmanaged
    {
        public TEnumerator Items;
        public bool Ended;
        public int Busy; // 1 while a thread takes a batch
        public TStage Stage;
        public TTerminal Terminal;
        public TPartial* Results; // one per thread
        public bool* Found;       // whether that thread got any batch
    }

    // A collection that can only be enumerated (a Dictionary, a HashSet, a
    // Queue, a Stack), as PLINQ's chunk partitioning: each thread takes a
    // batch of items from the shared enumerator, runs the query over it as a
    // span (vectors included), and comes back for more. Each thread combines
    // its own batches, and the threads' results are combined last, so which
    // items go together depends on timing: a double Sum can round differently
    // from run to run, and an int Sum that only overflows on the way can
    // throw or not, as with PLINQ. The enumerator still checks for changes:
    // a lambda that changes the collection stops the program with .NET's
    // message.
    internal static TPartial RunEnumerated<TIn, TCollection, TEnumerator, T, TStage, TPartial, TTerminal>(TCollection collection, TEnumerator items, TStage stage, TTerminal terminal)
        where TCollection : class, IReadOnlyCollection<TIn>
        where TEnumerator : struct, IEnumerator<TIn>
        where TStage : ISeqStage<TIn, T>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<T, TPartial>, allows ref struct
    {
        int threads = Math.Min(Parallel.ProcessorCount, Math.Max(1, collection.Count / MinChunk));
        if (threads == 1)
            return stage.Run<CollectionSource<TIn, TCollection, TEnumerator>, TPartial, TTerminal>(
                new Query<TIn, CollectionSource<TIn, TCollection, TEnumerator>>(new CollectionSource<TIn, TCollection, TEnumerator>(collection, items)), terminal);
        unsafe
        {
            // SAFETY: job and its arrays live until Parallel.For returns, which
            // is after every thread has finished; the threads only reach them
            // through the pointer For passes them.
            TPartial* results = stackalloc TPartial[threads];
            bool* found = stackalloc bool[threads];
            PullJob<TIn, TEnumerator, TStage, TTerminal, TPartial> job = default;
            job.Items = items;
            job.Stage = stage;
            job.Terminal = terminal;
            job.Results = results;
            job.Found = found;
            Parallel.For(0, threads, (nint)Unsafe.AsPointer(ref job), Pull<TIn, TEnumerator, T, TStage, TPartial, TTerminal>.Body);
            TPartial result = default;
            bool any = false;
            for (int i = 0; i < threads; i++)
            {
                if (!found[i])
                    continue;
                result = any ? terminal.Combine(result, results[i]) : results[i];
                any = true;
            }
            if (!any) // emptied meanwhile: the answer over no items
                return stage.Run<SpanSource<TIn>, TPartial, TTerminal>(ReadOnlySpan<TIn>.Empty.AsQuery(), terminal);
            return result;
        }
    }

    // The body each thread of RunEnumerated runs (see Chunk).
    static class Pull<TIn, TEnumerator, T, TStage, TPartial, TTerminal>
        where TEnumerator : struct, IEnumerator<TIn>
        where TStage : ISeqStage<TIn, T>, allows ref struct
        where TPartial : unmanaged
        where TTerminal : ISeqTerminal<T, TPartial>, allows ref struct
    {
        internal static readonly Action<nint, int> Body = static (job, thread) => Run(job, thread);

        static void Run(nint pointer, int thread)
        {
            unsafe
            {
                // SAFETY: pointer is RunEnumerated's job, alive until every thread ended.
                ref PullJob<TIn, TEnumerator, TStage, TTerminal, TPartial> job = ref Unsafe.AsRef<PullJob<TIn, TEnumerator, TStage, TTerminal, TPartial>>((void*)pointer);
                BatchBuffer<TIn> buffer = default;
                Span<TIn> batch = buffer;
                TPartial partial = default;
                bool found = false;
                while (true)
                {
                    int n = 0;
                    while (Interlocked.CompareExchange(ref job.Busy, 1, 0) != 0)
                    {
                    }
                    while (n < Batch && !job.Ended)
                    {
                        if (job.Items.MoveNext())
                            batch[n++] = job.Items.Current;
                        else
                            job.Ended = true;
                    }
                    Volatile.Write(ref job.Busy, 0);
                    if (n == 0)
                        break;
                    ReadOnlySpan<TIn> taken = batch.Slice(0, n);
                    // Through a scoped copy of the stage, not job.Stage: a
                    // call on a struct that outlives this method could keep
                    // the span of this thread's buffer in it (CS9080).
                    scoped TStage stage = job.Stage;
                    TPartial result = stage.Run<SpanSource<TIn>, TPartial, TTerminal>(taken.AsQuery(), job.Terminal);
                    partial = found ? job.Terminal.Combine(partial, result) : result;
                    found = true;
                }
                job.Results[thread] = partial;
                job.Found[thread] = found;
            }
        }
    }

    internal static int AddChecked(int left, int right)
    {
        int sum = left + right;
        if (((left ^ sum) & (right ^ sum)) < 0)
            Seq.ThrowOverflow();
        return sum;
    }

    internal static long AddChecked(long left, long right)
    {
        long sum = left + right;
        if (((left ^ sum) & (right ^ sum)) < 0)
            Seq.ThrowOverflow();
        return sum;
    }
}

public static partial class Seq
{

    /// <summary>
    /// A query over the items of <paramref name="list"/>, as AsParallel over
    /// a span. The items are read when Sum, Count, Min or Max runs.
    /// Do not modify the list during the query. A change to its count
    /// or capacity at the end of the run throws InvalidOperationException.
    /// </summary>
    public static ParallelQuery<T, ArenaListItems<T>, T, StartStage<T>> AsParallel<T>(this ArenaList<T> list) where T : unmanaged
        => new(new ArenaListItems<T>(list), default);

    /// <summary>
    /// A query over the pairs of <paramref name="dict"/> whose Sum, Count,
    /// Min or Max runs on every processor, a range of its table's slots each,
    /// combined in the order foreach gives. Its table only grows, so a pair a
    /// lambda adds meanwhile may or may not be seen, but the slots read stay
    /// valid while the arena lives.
    /// </summary>
    public static ParallelQuery<Dict<TKey, TValue>.Pair, SlotItems<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>, Dict<TKey, TValue>.Pair, StartStage<Dict<TKey, TValue>.Pair>> AsParallel<TKey, TValue>(this Dict<TKey, TValue> dict)
        where TKey : unmanaged
        where TValue : unmanaged
        => new(new SlotItems<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>(new DictSlots<TKey, TValue>(dict)), default);

    /// <summary>The pairs of a Dict with its own comparer, in parallel as AsParallel over a Dict.</summary>
    public static ParallelQuery<Dict<TKey, TValue, TComparer>.Pair, SlotItems<Dict<TKey, TValue, TComparer>.Pair, DictSlots<TKey, TValue, TComparer>>, Dict<TKey, TValue, TComparer>.Pair, StartStage<Dict<TKey, TValue, TComparer>.Pair>> AsParallel<TKey, TValue, TComparer>(this Dict<TKey, TValue, TComparer> dict)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => new(new SlotItems<Dict<TKey, TValue, TComparer>.Pair, DictSlots<TKey, TValue, TComparer>>(new DictSlots<TKey, TValue, TComparer>(dict)), default);

    /// <summary>The pairs of a StrDict, in parallel as AsParallel over a Dict.</summary>
    public static ParallelQuery<StrDict<TValue>.Pair, SlotItems<StrDict<TValue>.Pair, StrDictSlots<TValue>>, StrDict<TValue>.Pair, StartStage<StrDict<TValue>.Pair>> AsParallel<TValue>(this StrDict<TValue> dict)
        => new(new SlotItems<StrDict<TValue>.Pair, StrDictSlots<TValue>>(new StrDictSlots<TValue>(dict)), default);

    /// <summary>The keys of a Dict, in parallel as AsParallel over the Dict.</summary>
    public static ParallelQuery<TKey, SlotItems<TKey, DictKeySlots<TKey, TValue, TComparer>>, TKey, StartStage<TKey>> AsParallel<TKey, TValue, TComparer>(this DictKeys<TKey, TValue, TComparer> keys)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => new(new SlotItems<TKey, DictKeySlots<TKey, TValue, TComparer>>(new DictKeySlots<TKey, TValue, TComparer>(keys.Dict)), default);

    /// <summary>The values of a Dict, in parallel as AsParallel over the Dict.</summary>
    public static ParallelQuery<TValue, SlotItems<TValue, DictValueSlots<TKey, TValue, TComparer>>, TValue, StartStage<TValue>> AsParallel<TKey, TValue, TComparer>(this DictValues<TKey, TValue, TComparer> values)
        where TKey : unmanaged
        where TValue : unmanaged
        where TComparer : unmanaged, IEqualityComparer<TKey>
        => new(new SlotItems<TValue, DictValueSlots<TKey, TValue, TComparer>>(new DictValueSlots<TKey, TValue, TComparer>(values.Dict)), default);

    /// <summary>The keys of a ScratchDict, in parallel as AsParallel over its Dict's.</summary>
    public static ParallelQuery<TKey, SlotItems<TKey, DictKeySlots<TKey, TValue, DefaultEqualityComparer<TKey>>>, TKey, StartStage<TKey>> AsParallel<TKey, TValue>(this ScratchDictKeys<TKey, TValue> keys)
        where TKey : unmanaged
        where TValue : unmanaged
        => keys.Keys.AsParallel();

    /// <summary>The values of a ScratchDict, in parallel as AsParallel over its Dict's.</summary>
    public static ParallelQuery<TValue, SlotItems<TValue, DictValueSlots<TKey, TValue, DefaultEqualityComparer<TKey>>>, TValue, StartStage<TValue>> AsParallel<TKey, TValue>(this ScratchDictValues<TKey, TValue> values)
        where TKey : unmanaged
        where TValue : unmanaged
        => values.Values.AsParallel();

    /// <summary>The keys of a StrDict, in parallel as AsParallel over the StrDict.</summary>
    public static ParallelQuery<string, SlotItems<string, StrDictKeySlots<TValue>>, string, StartStage<string>> AsParallel<TValue>(this StrDictKeys<TValue> keys)
        => new(new SlotItems<string, StrDictKeySlots<TValue>>(new StrDictKeySlots<TValue>(keys.Dict)), default);

    /// <summary>The values of a StrDict, in parallel as AsParallel over the StrDict.</summary>
    public static ParallelQuery<TValue, SlotItems<TValue, StrDictValueSlots<TValue>>, TValue, StartStage<TValue>> AsParallel<TValue>(this StrDictValues<TValue> values)
        => new(new SlotItems<TValue, StrDictValueSlots<TValue>>(new StrDictValueSlots<TValue>(values.Dict)), default);

    /// <summary>The items of an ArenaHashSet, in parallel as AsParallel over a Dict.</summary>
    public static ParallelQuery<T, SlotItems<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>, T, StartStage<T>> AsParallel<T>(this ArenaHashSet<T> set)
        where T : unmanaged
        => new(new SlotItems<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>(new ArenaHashSetSlots<T, DefaultEqualityComparer<T>>(set.Set)), default);

    /// <summary>The items of an ArenaHashSet with its own comparer, in parallel as AsParallel over a Dict.</summary>
    public static ParallelQuery<T, SlotItems<T, ArenaHashSetSlots<T, TComparer>>, T, StartStage<T>> AsParallel<T, TComparer>(this ArenaHashSet<T, TComparer> set)
        where T : unmanaged
        where TComparer : unmanaged, IEqualityComparer<T>
        => new(new SlotItems<T, ArenaHashSetSlots<T, TComparer>>(new ArenaHashSetSlots<T, TComparer>(set)), default);

    /// <summary>
    /// A query over the items of <paramref name="queue"/>, oldest first, as
    /// AsParallel over a span: read when Sum, Count, Min or Max runs.
    /// Do not modify the queue during the query. A change to its count
    /// or head at the end of the run throws InvalidOperationException.
    /// </summary>
    public static ParallelQuery<T, ArenaQueueItems<T>, T, StartStage<T>> AsParallel<T>(this ArenaQueue<T> queue) where T : unmanaged
        => new(new ArenaQueueItems<T>(queue), default);

    /// <summary>
    /// A query over the items of <paramref name="stack"/>, as AsParallel over
    /// a span of them from the bottom up: read when Sum, Count, Min or Max
    /// runs. The order only shows where PLINQ's does (a double Sum's rounding).
    /// </summary>
    public static ParallelQuery<T, ArenaStackItems<T>, T, StartStage<T>> AsParallel<T>(this ArenaStack<T> stack) where T : unmanaged
        => new(new ArenaStackItems<T>(stack), default);

    /// <summary>
    /// A query over the elements of <paramref name="queue"/> with their
    /// priorities, in no particular order (.NET's UnorderedItems), whose Sum,
    /// Count, Min or Max runs on every processor, a chunk of its heap each.
    /// </summary>
    public static ParallelQuery<(TElement Element, TPriority Priority), PriorityQueueItems<TElement, TPriority, TComparer>, (TElement Element, TPriority Priority), StartStage<(TElement Element, TPriority Priority)>> AsParallel<TElement, TPriority, TComparer>(this ArenaPriorityQueue<TElement, TPriority, TComparer> queue)
        where TElement : unmanaged
        where TPriority : unmanaged
        where TComparer : unmanaged, IComparer<TPriority>
        => new(new PriorityQueueItems<TElement, TPriority, TComparer>(queue), default);

    /// <summary>As AsParallel over a queue with a comparer: the elements with their priorities, in no particular order.</summary>
    public static ParallelQuery<(TElement Element, TPriority Priority), PriorityQueueItems<TElement, TPriority, DefaultComparer<TPriority>>, (TElement Element, TPriority Priority), StartStage<(TElement Element, TPriority Priority)>> AsParallel<TElement, TPriority>(this ArenaPriorityQueue<TElement, TPriority> queue)
        where TElement : unmanaged
        where TPriority : unmanaged
        => queue.Queue.AsParallel();

    /// <summary>
    /// A query over the items of <paramref name="list"/> whose Sum, Count,
    /// Min or Max runs on every processor, a range of its pool's slots each:
    /// the nodes in the order they sit in memory, not the list's order, which
    /// only shows where PLINQ's order does (a double Sum's rounding).
    /// </summary>
    public static ParallelQuery<T, SlotItems<T, LinkedListSlots<T>>, T, StartStage<T>> AsParallel<T>(this ArenaLinkedList<T> list) where T : unmanaged
        => new(new SlotItems<T, LinkedListSlots<T>>(new LinkedListSlots<T>(list)), default);

    /// <summary>
    /// A query over the items of <paramref name="pool"/> whose Sum, Count,
    /// Min or Max runs on every processor, a range of its slots each,
    /// combined in the order foreach gives. Chunks never move, so a slot read
    /// stays valid while the arena lives.
    /// </summary>
    public static ParallelQuery<T, SlotItems<T, PoolSlots<T>>, T, StartStage<T>> AsParallel<T>(this Pool<T> pool) where T : unmanaged
        => new(new SlotItems<T, PoolSlots<T>>(new PoolSlots<T>(pool)), default);

    /// <summary>The items of a ScratchList, in parallel as AsParallel over its ArenaList.</summary>
    public static ParallelQuery<T, ArenaListItems<T>, T, StartStage<T>> AsParallel<T>(this ScratchList<T> list) where T : unmanaged
        => list.List.AsParallel();

    /// <summary>The pairs of a ScratchDict, in parallel as AsParallel over its Dict.</summary>
    public static ParallelQuery<Dict<TKey, TValue>.Pair, SlotItems<Dict<TKey, TValue>.Pair, DictSlots<TKey, TValue>>, Dict<TKey, TValue>.Pair, StartStage<Dict<TKey, TValue>.Pair>> AsParallel<TKey, TValue>(this ScratchDict<TKey, TValue> dict)
        where TKey : unmanaged
        where TValue : unmanaged
        => dict.Map.AsParallel();

    /// <summary>The items of a ScratchHashSet, in parallel as AsParallel over its ArenaHashSet.</summary>
    public static ParallelQuery<T, SlotItems<T, ArenaHashSetSlots<T, DefaultEqualityComparer<T>>>, T, StartStage<T>> AsParallel<T>(this ScratchHashSet<T> set) where T : unmanaged
        => set.Set.AsParallel();

    /// <summary>The chars of a ScratchText so far, in parallel as AsParallel over its AsSpan().</summary>
    public static ParallelQuery<char, SpanItems<char>, char, StartStage<char>> AsParallel(this ScratchText text)
        => text.AsSpan().AsQuery().AsParallel();

    /// <summary>The chars of a StrBuilder so far, in parallel as AsParallel over its AsSpan().</summary>
    public static ParallelQuery<char, SpanItems<char>, char, StartStage<char>> AsParallel(this StrBuilder text)
        => text.AsSpan().AsQuery().AsParallel();

    /// <summary>The references in a ScratchRefList, in parallel as AsParallel over its RefList.</summary>
    public static ParallelQuery<T, RefListItems<T>, T, StartStage<T>> AsParallel<T>(this ScratchRefList<T> list) where T : class?
        => list.List.AsParallel();

    /// <summary>The items of a ScratchPool, in parallel as AsParallel over a Pool.</summary>
    public static ParallelQuery<T, SlotItems<T, PoolSlots<T>>, T, StartStage<T>> AsParallel<T>(this ScratchPool<T> pool) where T : unmanaged
        => pool.Pool.AsParallel();

    /// <summary>The handles of a pool's items, in parallel as AsParallel over the pool.</summary>
    public static ParallelQuery<Handle<T>, SlotItems<Handle<T>, PoolHandleSlots<T>>, Handle<T>, StartStage<Handle<T>>> AsParallel<T>(this PoolHandles<T> handles) where T : unmanaged
        => new(new SlotItems<Handle<T>, PoolHandleSlots<T>>(new PoolHandleSlots<T>(handles.Pool)), default);

    /// <summary>
    /// A query over the references in <paramref name="list"/> whose Sum,
    /// Count, Min or Max runs on every processor, a range of indexes each,
    /// combined in order.
    /// </summary>
    public static ParallelQuery<T, RefListItems<T>, T, StartStage<T>> AsParallel<T>(this RefList<T> list) where T : class?
        => new(new RefListItems<T>(list), default);

    // .NET's PLINQ has AsParallel() on every IEnumerable<T>, and a span's
    // would catch arrays too, so over a span, an array, a string, a List, a
    // BitArray and .NET's other collections a parallel query starts from the
    // query AsQuery() makes: numbers.AsQuery().AsParallel(). The arena
    // collections, which .NET can't see, have AsParallel() themselves.

    /// <summary>
    /// The query <paramref name="query"/> over a span (an array, a string),
    /// run on every processor, a chunk of the span each, as PLINQ's
    /// AsParallel: numbers.AsQuery().AsParallel(). Its lambdas run on several
    /// threads at once. Where there are no threads it runs on the calling
    /// thread.
    /// </summary>
    public static ParallelQuery<T, SpanItems<T>, T, StartStage<T>> AsParallel<T>(this Query<T, SpanSource<T>> query)
    {
        ReadOnlySpan<T> span;
        // SAFETY: a SpanSource's span is the caller's own, not storage a
        // collection may move, so it stays valid while the lambdas run.
        unsafe { query.TryGetSpan(out span); }
        return new(new SpanItems<T>(span), default);
    }

    /// <summary>
    /// The query <paramref name="query"/> over a List, run as AsParallel over
    /// a span: its items are read when Sum, Count, Min or Max runs, and a
    /// lambda that adds to or removes from the list meanwhile stops the
    /// program.
    /// </summary>
    public static ParallelQuery<T, ListItems<T>, T, StartStage<T>> AsParallel<T>(this Query<T, ListSource<T>> query)
        => new(new ListItems<T>(query.Source.List), default);

    /// <summary>
    /// The query <paramref name="query"/> over a Dictionary, its Keys or
    /// Values, a HashSet, a Queue or a Stack, run on every processor: the
    /// threads take batches of items in turn, as PLINQ does with a collection
    /// it can only enumerate. A lambda that changes the collection stops the
    /// program.
    /// </summary>
    public static ParallelQuery<T, CollectionItems<T, TCollection, TEnumerator>, T, StartStage<T>> AsParallel<T, TCollection, TEnumerator>(this Query<T, CollectionSource<T, TCollection, TEnumerator>> query)
        where TCollection : class, IReadOnlyCollection<T>
        where TEnumerator : struct, IEnumerator<T>
        => new(new CollectionItems<T, TCollection, TEnumerator>(query.Source.Collection, query.Source.Items), default);

    /// <summary>The query <paramref name="query"/> over a BitArray, in chunks by index as over a span.</summary>
    public static ParallelQuery<bool, BitArrayItems, bool, StartStage<bool>> AsParallel(this Query<bool, BitArraySource> query)
        => new(new BitArrayItems(query.Source.Bits), default);

    // As .NET's ParallelEnumerable: a null source throws, naming "source".
    static TCollection NotNull<TCollection>(TCollection collection) where TCollection : class
    {
        if (collection == null)
            throw new ArgumentNullException("source");
        return collection;
    }

    /// <summary>The sum of the items, added per chunk, then the chunks' sums in order; checked, as Sum.</summary>
    public static int Sum<TIn, TItems, TStage>(this ParallelQuery<TIn, TItems, int, TStage> query) where TItems : IParallelItems<TIn>, allows ref struct where TStage : ISeqStage<TIn, int>, allows ref struct
        => query.Run<int, SumIntTerminal>(default);

    /// <summary>The sum of the items, added per chunk, then the chunks' sums in order; checked, as Sum.</summary>
    public static long Sum<TIn, TItems, TStage>(this ParallelQuery<TIn, TItems, long, TStage> query) where TItems : IParallelItems<TIn>, allows ref struct where TStage : ISeqStage<TIn, long>, allows ref struct
        => query.Run<long, SumLongTerminal>(default);

    /// <summary>The sum of the items, added per chunk, then the chunks' sums in order (so its rounding depends on the chunks).</summary>
    public static double Sum<TIn, TItems, TStage>(this ParallelQuery<TIn, TItems, double, TStage> query) where TItems : IParallelItems<TIn>, allows ref struct where TStage : ISeqStage<TIn, double>, allows ref struct
        => query.Run<double, SumDoubleTerminal>(default);

    /// <summary>The smallest item. Throws an InvalidOperationException if there are none.</summary>
    public static int Min<TIn, TItems, TStage>(this ParallelQuery<TIn, TItems, int, TStage> query) where TItems : IParallelItems<TIn>, allows ref struct where TStage : ISeqStage<TIn, int>, allows ref struct
        => Found(query.Run<SeqBest<int>, BestIntTerminal>(new BestIntTerminal { _max = false }));

    /// <summary>The largest item. Throws an InvalidOperationException if there are none.</summary>
    public static int Max<TIn, TItems, TStage>(this ParallelQuery<TIn, TItems, int, TStage> query) where TItems : IParallelItems<TIn>, allows ref struct where TStage : ISeqStage<TIn, int>, allows ref struct
        => Found(query.Run<SeqBest<int>, BestIntTerminal>(new BestIntTerminal { _max = true }));

    /// <summary>The smallest item. Throws an InvalidOperationException if there are none.</summary>
    public static long Min<TIn, TItems, TStage>(this ParallelQuery<TIn, TItems, long, TStage> query) where TItems : IParallelItems<TIn>, allows ref struct where TStage : ISeqStage<TIn, long>, allows ref struct
        => Found(query.Run<SeqBest<long>, BestLongTerminal>(new BestLongTerminal { _max = false }));

    /// <summary>The largest item. Throws an InvalidOperationException if there are none.</summary>
    public static long Max<TIn, TItems, TStage>(this ParallelQuery<TIn, TItems, long, TStage> query) where TItems : IParallelItems<TIn>, allows ref struct where TStage : ISeqStage<TIn, long>, allows ref struct
        => Found(query.Run<SeqBest<long>, BestLongTerminal>(new BestLongTerminal { _max = true }));

    static T Found<T>(SeqBest<T> best) where T : unmanaged
    {
        if (!best.Found)
            ThrowNoElements();
        return best.Value;
    }
}
