---
title: Make a query faster
index: 156
---

# Make a query faster

A query such as `numbers.AsQuery().Where(...).Select(...).Sum()` allocates nothing
([Query data without allocating](query-data.html)), but over many items it is slower than a loop you write by
hand. There are two ways to make it faster: write the lambdas as structs, or use all the processors of the
machine. You can also do both.

<a id="make-a-query-as-fast-as-a-loop"></a>

## Write the lambda as a struct

A lambda is called through a delegate, once for every item. The compiler doesn't know which code is behind
the delegate, so it can't combine it with the loop around it. When there are many items, most of the time
goes into these calls.

If you write the test as a struct with an `Invoke` method, the compiler knows exactly which code to run. It
puts that code directly into the loop, and the query runs as fast as a loop written by hand:

```text
  lambdas:  for each item: call the delegate, which tests x > limit
  structs:  for each item: if (x > Limit) sum += x * x
```

Here are a test and a conversion. A test implements `ISeqPredicate<T>`, where `T` is the type of the item. A
conversion implements `ISeqSelector<T, TResult>`:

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

Use them in place of the lambdas:

<!-- sample: samples/Queries.cs struct-query -->
```csharp
long squares = numbers.AsQuery()
                      .Where(new Above { Limit = threshold })
                      .Select<Square, long>(new())
                      .Sum();
```

With the numbers 5, 3, 8, 1, 9, 2, 7, 4 and a `threshold` of 4, `squares` is 25 + 64 + 81 + 49 = 219.

Two things are different from a lambda:

- **A value from outside goes into a field.** `Above` has a field `Limit` for the number that a lambda would
  take from the method around it. Nothing is allocated for it.
- **`Select` needs its types written out,** as in `Select<Square, long>(new())`. C# can't work out by itself
  that `Square` returns a `long`.

You can use structs and lambdas in the same query. A `ref struct` works too, and it can have a span as a
field.

<a id="use-every-processor"></a>

## Use every processor

If there are very many items, several processors can share the work. Write `AsParallel()` after `AsQuery()`:

<!-- sample: samples/Queries.cs parallel -->
```csharp
// Each processor runs the query over a chunk of `many`; the chunks'
// sums are then added in order.
long threes = many.AsQuery().AsParallel()
                  .Where(static x => x % 3 == 0)
                  .Select(static x => (long)x * x)
                  .Sum();
```

`many` is a large array. `Where` and `Select` only note what to do. When `Sum` is called, it cuts the array
into one piece for each processor. Each piece is worked on by its own thread, and at the end the results of
the pieces are combined:

```text
  array:     [ piece 0 ][ piece 1 ][ piece 2 ][ piece 3 ]
  threads:   caller     worker     worker     worker
  each:      Where -> Select -> Sum over its own piece
  answer:    ((sum 0 + sum 1) + sum 2) + sum 3
```

`Sum`, `Count`, `Min` and `Max` work like this. The query still allocates nothing.

**When is it worth it?** The threads are started for each query, and that takes time. It pays off from a few
hundred thousand items, or earlier if the lambdas do a lot of work. On a Mac with 12 processors, a `Where`,
`Select` and `Sum` over ten million `int`s ran 3 to 4 times as fast. A piece has at least 2,048 items, so a
small array runs on one thread anyway. So does every query on a target without threads (WebAssembly, DOS,
UEFI, the C64).

Before you use it, know this:

- **The lambdas run on several threads at once.** They may read shared data, but must not change it.
- **An exception ends the program,** as in any `Parallel.For`. PLINQ would collect it in an
  `AggregateException`.
- **A few results can differ from the query on one thread,** as with PLINQ. A `double` sum can be rounded
  differently, because the numbers are added in another order. An `int` sum whose result fits, but which gets
  too large on the way, may throw or not. `Count`, `Min` and `Max` are always the same.

## Which collections a parallel query can read

You can use `AsQuery().AsParallel()` on the collections below. The table says how the work is divided. It
matters for speed: where the threads have to take turns, you gain less.

| Source | How the items are divided |
|---|---|
| a span or an array, `BitArray` | into pieces by index |
| `List<T>`, `ArenaList<T>` | by index, at the moment when `Sum`, `Count`, `Min` or `Max` runs |
| `ArenaQueue`, `ArenaStack`, `ArenaPriorityQueue` | into pieces, in the order of their memory (a stack from the bottom up) |
| `Dict`, `StrDict`, `ArenaHashSet`, `Pool` | into parts of their memory, combined in the order `foreach` gives |
| `ArenaLinkedList` | into parts of its memory, so not in the order of the list |
| `Dictionary` (also its `Keys` and `Values`), `HashSet`, `Queue`, `Stack` | the threads take turns, and each takes 256 items at a time |

In the last row, it depends on timing which items are added together, so a `double` sum can be rounded
differently each time you run the program.

**Don't change the collection while the query runs.** For the .NET collections, `List<T>` included, a lambda
that adds or removes an item stops the program with the message that .NET gives for a changed collection. An
item added to an `ArenaList<T>` in this way is just not counted. The list keeps its old memory until the
arena is reset, so the other threads don't read freed memory.

## Sum, Min and Max are fast already

Modern processors have vector instructions, which add several numbers in one step. Without a `Where` or
`Skip` in front, `Sum`, `Min` and `Max` of `int`s or `long`s over a span or a list use them (NEON, SSE2 or
AVX2). With `AsParallel()`, each piece does. You don't have to do anything for it.

There is one effect you may notice. The numbers are added in several separate sums, called lanes, and each
lane is checked for overflow by itself. So a sum that gets too large on the way, but fits in the end, can
throw or not, depending on which lane the numbers are in:

```text
  int.MaxValue, 1, 0, 0, 0, -1, 0, ... (16 items or more)

  one at a time:  MaxValue + 1  overflows            -> OverflowException
  in 4 lanes:     lane 0: MaxValue + 0 + ...  = MaxValue
                  lane 1: 1 + -1 + ...        = 0
                  lanes added: MaxValue + 0   = MaxValue
```

.NET does the same, so the result is the one you would get there. Lanes are used only for at least 16 `int`s
(32 with AVX2), and for `long`s only with AVX2. Shorter lists are added one item at a time. So are lists on
targets without vector instructions (WebAssembly, DOS, the C64).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The code is in `lib/Seq.cs`, `lib/SeqParallel.cs` and `lib/SeqSimd.cs`. `samples/Queries.cs` checks that a
parallel query gives the same answers as the query on one thread.
