---
title: Query data without allocating
index: 6
---

# Query data without allocating

Suppose the next frame of a chart needs the sum of the squares of the even
readings. You have eight readings. You want one number.

```text
Readings                 5   3   8   1   9   2   7   4
Keep the even ones               8           2       4
Square each                     64           4      16
Add them                        64 + 4 + 16 = 84
```

We can process one reading at a time. When we reach 8, add 64 to a running
total and move on. There's no need to store either of the middle rows.

An ordinary LINQ query works in [zero mode](../../concepts/glossary.html#zero-mode)
from SDK 0.22.0. It can create small objects to track the steps. In a loop
without a garbage collector, those objects add up. `AsQuery()` lets you
express the same steps using values that live on the stack. We'll also see
why sorting and grouping still need storage.

## Write a query

Start from `AsQuery()` and chain operators as in LINQ. Here `numbers` is the array
`{ 5, 3, 8, 1, 9, 2, 7, 4 }`:

<!-- sample: samples/Queries.cs operators -->
```csharp
// Operators chain like LINQ's. `static` lambdas are allocated once,
// the first time they run, and reused after that.
int evenSquares = numbers.AsQuery()
                         .Where(static x => x % 2 == 0)
                         .Select(static x => x * x)
                         .Sum();
int big = numbers.AsQuery().Where(static x => x > 4).Count();
```

`evenSquares` is 84 (64 + 4 + 16) and `big` is 4, as LINQ gives.

Each operator returns a small struct that wraps the one before it, so the whole query is one
value on the stack. `Sum`, `Count` or a `foreach` runs it. Nothing is allocated to build it or
run it.

Mark lambdas `static`. The compiler allocates a lambda that captures nothing once, the first
time it runs, and reuses it after that. `static` makes sure it stays that way: a lambda that
captures a local by mistake becomes a compile error instead of a leak.

The operators answer as .NET's do, shortcuts included:

- Over a span, a list or `Seq.Range`, `Count` knows the answer without reading the items, `Skip`
  jumps instead of reading, and `ToList` makes its list the right size at once. `Skip` and
  `Take` keep that.
- A lambda runs as many times as on .NET: `Select`'s selector runs for every item `Count`
  counts, but not for the items `Skip` jumps over.
- `Sum` of ints or longs throws an `OverflowException` when the total doesn't fit, as on .NET.

### Sort and group: the results need a place

Sorting and grouping can't work one item at a time, so those operators keep items somewhere.
Without a garbage collector you say where: they take an
[arena](../../concepts/glossary.html#arena), a block of memory that you free all at once.
`GroupBy` builds its groups there:

<!-- sample: samples/Queries.cs group-by -->
```csharp
ArenaList<Group<int, Order>> byCustomer =
    s_orders.GroupBy(arena, static o => o.Customer);
foreach (Group<int, Order> group in byCustomer.AsQuery())
{
    int sum = group.Items.AsQuery().Select(static o => o.Amount).Sum();
    Console.WriteLine($"customer {group.Key}: total {sum}, "
        + $"count {group.Items.Count}");
}
```

```text
customer 7: total 420, count 2
customer 3: total 250, count 2
customer 5: total 75, count 1
```

Here `arena` was made with `Arena.Create(1024)`. The rest of this page says which operators
need an arena and how to free it: [Keep the results](#keep-the-results) and
[Operators that use an arena](#operators-that-use-an-arena).

## From LINQ to `Seq`

The library's query operators are called `Seq`. This table maps LINQ to them:

| LINQ | Here |
|---|---|
| `using System.Linq;` | keep it, or not: the library is referenced; start each query with `AsQuery()` |
| `xs.Where(f).Select(g)` | `xs.AsQuery().Where(f).Select(g)`; mark the lambdas `static` |
| a lambda that captures `limit` | `Where(limit, static (l, x) => x > l)`, or a [struct](#make-a-query-as-fast-as-a-loop) |
| `Count`, `LongCount`, `Sum`, `Min`, `Max`, `Average`, `MinBy`, `MaxBy`, `Any`, `All`, `Aggregate` | the same names |
| `Take`, `Skip` | the same |
| `First`, `FirstOrDefault` | `TryFirst(out item)` |
| `ToList()`, `ToDictionary`, `ToHashSet`, `ToLookup` | the same, with an arena first: `ToList(arena)`, for unmanaged items |
| `OrderBy`, `Order`, `Distinct`, `DistinctBy`, `GroupBy`, `CountBy`, `AggregateBy`, `Join`, `GroupJoin` | the same, with an arena first |
| `ThenBy`, `ThenByDescending` | the same, with no arena: they use the `OrderBy`'s |
| `new { o.Id, o.Name }` | a tuple: `(o.Id, o.Name)` |
| `AsParallel()` (PLINQ) | `AsQuery().AsParallel()`, for `Sum`, `Count`, `Min` and `Max` |
| `Single`, `Last`, `ElementAt`, `ToArray`, `SelectMany`, `Zip`, `Concat`, `Reverse`, `Contains`, `SequenceEqual`, `TakeWhile`, `SkipWhile`, `Chunk`, `Union`, `Intersect`, `Except`, `OfType`, `Cast` | not in `Seq`: use `System.Linq`'s, write the loop, or use the span methods (`span.Contains(x)`, `span.Reverse()`, `SequenceEqual`) |

`System.Linq` and `AsQuery()` live side by side, in zero mode and on the
[.NET target](../../concepts/glossary.html#zerotargetdotnet) alike: `orders.Where(...)` is
LINQ's and allocates, `orders.AsQuery().Where(...)` is this library's and doesn't. In zero mode,
LINQ's `Enumerable` comes with the SDK; on .NET it is .NET's own.

Why `System.Linq` allocates: each operator makes an iterator, each lambda that captures a
variable makes a closure, and `ToList` a list. Without a garbage collector none of that comes
back on its own. For the running sum above, `AsQuery()` needs no scope.
If you keep the LINQ version, the temporary checker can't follow its
iterators. An [explicit object scope](run-dotnet-code-in-an-arena.html)
can cover both building and enumerating the query. Finish reading it
before the scope closes because LINQ can defer work until enumeration.

## Keep the results

A query reads its source as it runs and can't be stored in a field. To keep what it found, copy
it into a list in an arena with `ToList(arena)`. It returns a not-created list if the arena runs
out of memory.

## Group items by a key

`GroupBy` has to see every item before it can return a group, so it takes an arena, like
`ToList`, and builds the groups there (the [example above](#sort-and-group-the-results-need-a-place)):

- It returns an `ArenaList` of `Group<TKey, T>`, each a `Key` and the `Items` that have it.
- The groups come in the order the keys first appear, and each group's items keep their order.
- Resetting the arena frees them all.
- The keys and the items must be unmanaged types, as in `ArenaList` and `Dict`.
- Keys are compared as `Dict` compares them, which is as .NET's `Dictionary` does.

`AsQuery()` turns an `ArenaList`, here each group's items, into a query.

## Operators that use an arena

`Where`, `Select` and `Sum` look at one item at a time and keep nothing, so a query of them can
run a thousand times in a loop without using any memory. Sorting, grouping, removing duplicates
and joining can't work that way:

- `OrderBy` has to see every item before it can give the first.
- `Distinct` has to remember the items it has seen.
- `Join` groups the inner items by key before it reads the outer ones.

So these operators take an arena and keep what they need there. They come in two kinds, which
run out of memory differently:

| Kind | Operators | When it takes memory | Out of memory |
|---|---|---|---|
| Part of a query | `OrderBy`, `ThenBy`, `Order`, `Distinct`, `DistinctBy`, `Join`, `GroupJoin` | each time the query runs | throws an `OutOfMemoryException` |
| Ends a query | `GroupBy`, `CountBy`, `AggregateBy`, `ToLookup`, `ToHashSet`, `ToDictionary`, `ToList` | once, there and then | returns a result that is not created |

### Operators that are part of a query

They take their memory when the query runs, afresh each time. A query that is run twice (two
`foreach` loops, or `Sum` and then `Count`) copies its items twice, so the second run gives the
same answer as the first.

Nothing gives that memory back but the arena. A loop that runs such a query keeps filling the
arena until a run throws an `OutOfMemoryException`, soon on a microcontroller or the C64. Give
the query an arena of its own and reset it after each run, once nothing from it is still in use:

<!-- sample: samples/Queries.cs sort-in-loop -->
```csharp
Arena sorting = Arena.Create(1024);
int top = 0;
for (int round = 0; round < 1000; round++)
{
    // Each run copies the items into the arena: reset it after.
    top += s_sales.AsQuery()
        .OrderByDescending(sorting, static o => o.Amount)
        .Take(1).Select(static o => o.Amount).Sum();
    unsafe { sorting.Reset(); } // SAFETY: nothing from it is kept
}
```

After the loop the arena holds nothing. `Reset` is `unsafe` because anything still pointing into
the arena would then point at freed memory
([Reset and Destroy](../../concepts/glossary.html#reset-and-destroy)).

When only the first few items in order are wanted, put `Take` straight after `OrderBy` (or after
its `ThenBy`s). As on .NET, the query then keeps only that many in order instead of sorting them
all. It still copies the items and computes a key for each, but
`OrderByDescending(arena, ...).Take(3)` over 500 items sorts three positions, not 500. A `Select`
in between hides the `Take` from the sort, so select after taking.

### Operators that end a query

They run the query once, there and then, and return what they built, in the arena. Reading that
result again doesn't build it again.

If the arena runs out while they build it, they don't throw: the result is not created. An empty
result and a failed one look alike unless you ask, so check `IsCreated` before using one. Reset
the arena once you are done with the result, not before.

## Use a value from outside the lambda

A lambda that reads a local variable or a parameter captures it. The compiler then allocates a
closure to hold the variable each time the code that declares it runs, and a delegate with it.
In a method called in a loop, that's every call, and none of it is freed.

Pass the value as state instead. `Where` and `Select` take it as a first argument and hand it to
the lambda:

<!-- sample: samples/Queries.cs state -->
```csharp
// A value from outside goes in as state, not as a capture.
int above = numbers.AsQuery().Where(threshold, static (t, x) => x > t).Count();
```

With `threshold` 4, `above` is 4. For comparison, this is what the state argument avoids:

<!-- sample: samples/Queries.cs capture-method -->
```csharp
// The trap: the lambda captures `limit`, so every call of CountAbove
// allocates a closure to hold `limit`, and a delegate, never freed.
static int CountAbove(int[] numbers, int limit)
    => numbers.AsQuery().Where(x => x > limit).Count();
```

The sample measures it:

<!-- sample: samples/Queries.cs capture -->
```csharp
before = GC.GetTotalAllocatedBytes();
for (int i = 0; i < 1000; i++)
    checksum += CountAbove(numbers, threshold);
long captured = GC.GetTotalAllocatedBytes() - before;
```

`captured` is at least 16 bytes per call, on any target: a closure and a delegate each time.

## Make a query as fast as a loop

A lambda is called through a delegate, once per item. The compiler can't see inside it, so it
can't fold the test into the loop around it, and in a query over many items the calls are most
of the time.

Where speed matters, write the test or the conversion as a struct instead. `Where` and `Select`
then call its `Invoke` directly, the compiler puts that inside the query's loop, and the query
runs as fast as the loop you'd write by hand:

```text
  lambdas:  Sum ── MoveNext ──▶ delegate call ──▶ x > limit     (per item)
  structs:  Sum { for each x: if (x > Limit) sum += x * x }     (one loop)
```

<!-- sample: samples/Queries.cs struct-operators -->
```csharp
// The test and the conversion as structs: the compiler puts their Invoke
// inside the query's loop, as if the loop were written by hand. A field
// holds what a lambda would capture, so nothing is allocated for it.
public struct Above : ISeqPredicate<int>
{
    public int Limit;
    public bool Invoke(int x) => x > Limit;
}

public struct Square : ISeqSelector<int, long>
{
    public long Invoke(int x) => (long)x * x;
}
```

The struct's fields hold what a lambda would capture, so the value from outside needs no state
argument and nothing is allocated. A `ref struct` works too, and can hold a span.

<!-- sample: samples/Queries.cs struct-query -->
```csharp
long squares = numbers.AsQuery()
                      .Where(new Above { Limit = threshold })
                      .Select<Square, long>(new())
                      .Sum();
```

`squares` is 219 (25 + 64 + 81 + 49).

C# can't work out what a struct's `Select` returns, so name both types:
`Select<Square, long>(new())`. It goes after `AsQuery()`, as every operator does. Struct and
lambda operators mix in one query.

## Use every processor

A query over a large span can run on all the processors at once. `AsQuery().AsParallel()`
starts it, like PLINQ's `AsParallel()`. `Where` and `Select` then only record what to do. `Sum`,
`Count`, `Min` or `Max` cuts the span into one chunk per processor, runs the query over each
chunk on its own thread, and combines the chunks' answers in order:

```text
  span:     [ chunk 0 ][ chunk 1 ][ chunk 2 ][ chunk 3 ]
  threads:   caller     worker     worker     worker
  each:      Where -> Select -> Sum over its chunk
  answer:    ((sum 0 + sum 1) + sum 2) + sum 3
```

<!-- sample: samples/Queries.cs parallel -->
```csharp
// Each processor runs the query over a chunk of `many`; the chunks'
// sums are then added in order.
long threes = many.AsQuery().AsParallel()
                  .Where(static x => x % 3 == 0)
                  .Select(static x => (long)x * x)
                  .Sum();
```

It allocates nothing. Struct operators and the state forms of `Where` and `Select` work too, and
`AsQuery().AsParallel().Sum()` with no `Where` or `Select` still sums each chunk with vector
instructions.

What to know:

- **Small inputs run in one piece.** A chunk is at least 2048 items, so a small span runs on the
  calling thread, as does every query where there are no threads (WebAssembly, DOS, UEFI, the
  C64).
- **Lambdas run on several threads at once,** so they must only read what they share. A `throw`
  in one ends the program, as in any `Parallel.For` (PLINQ would collect it in an
  `AggregateException`).
- **Answers.** `Count`, `Min`, `Max` and a `Sum` that fits give the same answer as the query in
  one piece. As with PLINQ, a `double` `Sum` can round differently, and an `int` `Sum` that only
  overflows on the way can throw or not, depending on how many chunks there are.
- **When it pays off.** Threads are started for each query, so it pays off from a few hundred
  thousand items, or fewer when the lambdas do more work. On a 12-core Mac a `Where`, `Select`
  and `Sum` over ten million ints ran 3 to 4 times as fast.

Collections other than spans work too: see
[What a parallel query can read](#what-a-parallel-query-can-read).

## Use query syntax

`from`, `where` and `select` work, because the compiler only looks for methods named `Where` and
`Select`. Start from `AsQuery()` there too. Without it, the query doesn't compile in zero mode,
and is .NET's LINQ on the .NET target:

<!-- sample: samples/Queries.cs query-syntax -->
```csharp
// Query syntax: the compiler turns this into Where and Select calls.
// Its lambdas can't be marked static, but these capture nothing.
var largeOrders = from order in s_orders.AsQuery()
                  where order.Amount > 100
                  select order.Id;
foreach (int id in largeOrders)
    checksum += id;
```

This gives the ids 1, 3 and 5.

- Query syntax can't mark its lambdas `static`, so keep them free of captures yourself.
- `orderby`, `group` and `join` aren't supported in query syntax: they need to collect the items
  somewhere, and the syntax has no way to say where. For grouping, call `GroupBy` with an arena
  ([above](#group-items-by-a-key)).

## Return or select several values

Anonymous types (`new { Name, Age }`) work, but each one is a class, so a query that selects one
allocates an object per item, never freed. Tuples do the same job as structs, without
allocating. A method can return one:

<!-- sample: samples/Queries.cs tuples -->
```csharp
// A tuple return: two results without an out parameter or a new type.
static (int Count, int Total) Totals(ReadOnlySpan<Order> orders, int customer)
{
    int count = 0, total = 0;
    foreach (Order order in orders)
    {
        if (order.Customer == customer)
        {
            count++;
            total += order.Amount;
        }
    }
    return (count, total);
}
```

And a query can select one where LINQ would use an anonymous type:

<!-- sample: samples/Queries.cs tuple-select -->
```csharp
// A tuple where LINQ would use an anonymous type.
foreach (var (customer, amount) in s_orders.AsQuery()
             .Select(static o => (o.Customer, o.Amount))
             .Where(static p => p.Amount < 100))
{
    checksum += customer * amount;
}
```

Tuples are structs, so they don't allocate either. Zero mode defines them with up to seven
elements.

## Check that a loop allocates nothing

A query with a `static` lambda can trigger
[`[NoAlloc]`](check-a-method-never-allocates.html#other-library-calls) because the compiler
creates a delegate on first use. Measure after warm-up to distinguish that one-time cost
from the closure that `CountAbove` allocates on every call.

`GC.GetTotalAllocatedBytes()` counts every byte allocated so far with `new`, boxing, closures,
delegates and string concatenation (arena blocks don't count). Compare it before and after:

<!-- sample: samples/Queries.cs allocation-check -->
```csharp
Arena scratch = Arena.Create(1024);
int expected = RunQueries(numbers, threshold, scratch); // allocates the lambdas
long before = GC.GetTotalAllocatedBytes();
int checksum = 0;
for (int i = 0; i < 1000; i++)
    checksum += RunQueries(numbers, threshold, scratch);
long allocated = GC.GetTotalAllocatedBytes() - before;
```

`RunQueries` runs most of the queries on this page (operators, state, query syntax, tuples,
structs and a `GroupBy`) and resets its arena at the end. The first run is outside the
measurement on purpose: that's when the compiler allocates the `static` lambdas. After that, the thousand runs allocate nothing: `allocated` is 0.

## Details

### Where a query can start

Queries start from:

- a span, an array, a `string` (its chars) or `Seq.Range`;
- a `List<T>`, a `Dictionary` (or its `Keys` or `Values`), a `HashSet`, a `Queue`, a `Stack` or
  a `BitArray`;
- an `ArenaList<T>` (through `AsQuery()` or `AsSpan()`), a `RefList<T>`, an `ArenaQueue`, an
  `ArenaStack`, an `ArenaPriorityQueue`, an `ArenaLinkedList`, a `Dict` or a `StrDict` (or their
  `Keys` or `Values`), an `ArenaHashSet`, a `Pool` (its items, or its `Handles`) or a
  `StrBuilder`'s chars;
- a [scratch](use-scratch-memory.html) collection: `ScratchList`, `ScratchRefList`,
  `ScratchDict`, `ScratchHashSet`, `ScratchPool`, or a `ScratchText`'s chars.

A query starts from `AsQuery()`. The arena and scratch collections also have `Where`, `Select`
and `AsParallel` directly.

How each is read:

| Source | Read |
|---|---|
| The generic .NET collections | As .NET reads them: changing one while a query over it runs throws an `InvalidOperationException`, as `foreach` over it does, and the selector runs as often as on .NET. |
| `BitArray` | By index (its enumerator would box each bit), with the answers of .NET's `bits.Cast<bool>()`. Its `Where` and `Select` are this library's own, since .NET's LINQ needs the `Cast<bool>()` first. |
| `ArenaQueue` | oldest first |
| `ArenaStack` | newest first |
| `ArenaLinkedList` | first to last |
| `Dict`, `StrDict`, `ArenaHashSet`, `Pool` | slot by slot |
| `ArenaPriorityQueue` | its elements with their priorities, as `(Element, Priority)` pairs in no particular order, as .NET's `UnorderedItems` does |

The arena collections are read in the order their `foreach` gives.

### Sum, Min and Max in vector instructions

Straight over a span or a list, `Sum`, `Min` and `Max` of ints and longs use the processor's
vector instructions (NEON, SSE2 or AVX2), several items at a time. `Sum` adds in the same lanes
as .NET does, so it overflows where .NET's does.

That isn't always where adding one item at a time would. Each lane checks its own running
total, so a total that overflows and comes back inside one lane throws, and one that does it
across lanes doesn't:

```text
  int.MaxValue, 1, 0, 0, 0, -1, 0, ... (16 items or more)

  one at a time:  MaxValue + 1  overflows            -> OverflowException
  in 4 lanes:     lane 0: MaxValue + 0 + ...  = MaxValue
                  lane 1: 1 + -1 + ...        = 0
                  lanes added: MaxValue + 0   = MaxValue   (as .NET)
```

.NET adds in lanes only over a span of at least four vectors: 16 ints with NEON or SSE2, 32 with
AVX2; longs only with AVX2. Items are added one at a time:

- below that length,
- after `Skip` or `Where`,
- where there are no vector instructions (WebAssembly, DOS, the C64).

### What a parallel query can read

| Source | How it is split |
|---|---|
| a span | into chunks by index |
| `List<T>` | `list.AsQuery().AsParallel()` reads the items by index when `Sum`, `Count`, `Min` or `Max` runs, as PLINQ does |
| `ArenaList<T>` | the same, from its own `AsParallel()` |
| `ArenaQueue`, `ArenaStack`, `ArenaPriorityQueue` | into chunks as a span is (a stack's from the bottom up, a priority queue's in heap order) |
| `BitArray` (`bits.AsQuery().AsParallel()`) | into chunks by index, as a span is |
| `Dict`, `StrDict`, `ArenaHashSet`, `Pool` | into ranges of its slots, combined in the order `foreach` gives |
| `ArenaLinkedList` | into ranges of its nodes' slots, in the order they sit in memory rather than the list's |
| `Dictionary` (or its `Keys` or `Values`), `HashSet`, `Queue`, `Stack` | can only be read through its enumerator, so it can't be cut by index: from `AsQuery().AsParallel()`, its threads take batches of 256 items from the one enumerator in turn, as PLINQ does with such a collection |

Changing the collection while a parallel query runs:

- **`List<T>` and the enumerated .NET collections:** a lambda that adds to or removes from it
  meanwhile is a mistake, and the program stops with the message .NET gives for a changed
  collection.
- **`ArenaList<T>`:** an item a lambda adds during the run is not counted. A grown `ArenaList`
  keeps its old buffer until the arena is reset, so the threads still read valid memory.

For the collections read through an enumerator, which items end up together depends on timing,
so a `double` `Sum` can round differently from one run to the next.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The operators are in `lib/Seq.cs`. In zero mode, LINQ's `Enumerable` is part of zerocore
(`zerocore/System/Linq`). `samples/Queries.cs` uses every operator, checks the answers against
.NET 11's, and checks that a thousand runs allocate nothing; the examples on this page come from
it.
