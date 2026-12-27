---
title: Query data without allocating
index: 4
---

# Query data without allocating

LINQ queries, such as `numbers.Where(...).Select(...).Sum()`, work in a zero program
([zero mode](../../reference/glossary.html#zero-mode) has them from SDK 0.22.0). But every LINQ query makes a few
small objects while it runs. A zero program has no garbage collector to remove them, so in a loop they
add up.

The library has its own query operators that make no objects. They look almost the same: write
`AsQuery()` before the first operator. This page shows how to use them, how to keep a result, and one mistake with lambdas that brings the allocations back. At the end it shows how to [sort and group](#sort-and-group-a-query), and how to [make a query faster](#make-a-query-faster).

## Write a query

This program adds up the squares of the even numbers in an array:

```csharp no-sample
using System;

int[] numbers = { 5, 3, 8, 1, 9, 2, 7, 4 };
int sum = numbers.AsQuery()
                 .Where(static x => x % 2 == 0)
                 .Select(static x => x * x)
                 .Sum();
Console.WriteLine(sum);
```

```text
84
```

`Where` keeps some of the items, `Select` turns each one into something else, and `Sum` adds them up,
exactly as in LINQ:

```text
 numbers                  5   3   8   1   9   2   7   4
 Where: the even ones             8           2       4
 Select: its square              64           4      16
 Sum                             64 + 4 + 16 = 84
```

No list is made for the rows in between. The query takes one number, sends it through all the steps, adds
it to the sum, and then takes the next one. `AsQuery()` and each operator return a small struct, which is
a value on the stack and not an object on the heap.

How much does that save? We ran three versions of a query 1,000 times each, over these 8 numbers, and
measured the memory that stayed allocated (on a 64-bit Mac):

| Version | Allocated by 1,000 runs |
|---|---|
| `numbers.AsQuery().Where(...).Select(...).Sum()` | 0 bytes |
| the same with LINQ, `numbers.Where(...).Select(...).Sum()` | 288,000 bytes |
| `AsQuery()` with a lambda that [uses a local variable](#use-a-value-from-outside-the-lambda) | 72,000 bytes |

You can use both in one program. `numbers.Where(...)` is LINQ and `numbers.AsQuery().Where(...)` is the
library's.

<div class="lang-text" data-lang="fsharp">

**In F#**, `Seq` already means F#'s own module, so call the library's by its full name. Keep the lambdas
in values outside the function. An F# lambda written directly in the query becomes a new object each
time (96 bytes per call in this example):

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let isEven = Func<int, bool>(fun x -> x % 2 = 0)
let square = Func<int, int>(fun x -> x * x)

let sumOfSquares (numbers: int[]) =
    global.Seq.AsQuery(ReadOnlySpan<int>(numbers))
        .Where(isEven).Select(square).Sum()
```

The other examples on this page are in C#.

</div>

## Mark the lambdas `static`

A lambda becomes an object too. If it uses only its own parameters, the C# compiler makes that object
once, the first time the line runs, and then uses it again. That is why the table above says 0 bytes:
the first run was not measured.

Write `static` in front of such a lambda. It changes nothing in how the lambda works, but it is a
promise. If you use a local variable in it by mistake, you get a compile error, and not a slow leak.

<a id="use-a-value-from-outside-the-lambda"></a>

## Use a value from outside the lambda

Often the lambda needs a value from the method around it, such as a limit. This version works, but it
allocates on every call:

<!-- sample: samples/Queries.cs capture-method -->
```csharp
// The trap: the lambda captures `limit`, so every call of CountAbove
// allocates a closure to hold `limit`, and a delegate, never freed.
static int CountAbove(int[] numbers, int limit)
    => numbers.AsQuery().Where(x => x > limit).Count();
```

The lambda uses `limit`, which is a parameter of the method. We say that it *captures* `limit`. The
compiler has to put the value in an object that the lambda can reach, and it makes that object, and a new
object for the lambda, each time the method is called. Nothing frees them.

**Fix:** give the value to `Where` as an extra argument, in front of the lambda. `Where` hands it back to
the lambda as the first parameter, so the lambda can be `static`:

<!-- sample: samples/Queries.cs state -->
```csharp
// A value from outside goes in as state, not as a capture.
int above = numbers.AsQuery().Where(threshold, static (t, x) => x > t).Count();
```

With `threshold` 4, the result is 4: the numbers above 4 are 5, 8, 9 and 7. `Select` takes such an extra
argument in the same way. If you need several values, pass a tuple, `(low, high)`.

<a id="keep-the-results"></a>

## Keep the results in a list

A query is not a collection. It reads its source at the moment you use it, and you can't store it in a
field. To keep the items it found, copy them into a list with `ToList`.

The list needs memory, and you say where it comes from by passing an
[arena](../../reference/glossary.html#arena). That is a block of memory that you free all at once when you
don't need the list any more:

```csharp no-sample
Arena arena = Arena.Create(1024);
ArenaList<int> large = numbers.AsQuery().Where(static x => x > 4)
                              .ToList(arena);
for (int i = 0; i < large.Count; i++)
    Console.Write($"{large.Get(i)} ");      // 5 8 9 7
unsafe { arena.Reset(); } // SAFETY: large isn't used after this.
```

The last line empties the arena. In a loop, make the arena once, before the loop, and call `Reset` at the
end of each round. Without it, every round leaves another list in the arena, 96 bytes here.

The items must be of an unmanaged type: numbers, or structs that contain only such types. Text and other
objects can't be in an `ArenaList`.

If the arena has a size limit and is full, `ToList` returns a list whose `IsCreated` is `false`.

Sorting, grouping and removing duplicates also need an arena, because they have to remember items.
[Sort and group a query](#sort-and-group-a-query) shows them.

<a id="return-or-select-several-values"></a>

## Select several values

With LINQ you may write `new { o.Customer, o.Amount }`. This anonymous type is a class, so it makes an
object for each item. Use a tuple, which is a struct:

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

(`s_orders` is an array of a struct `Order` with an `Id`, a `Customer` and an `Amount`.)

A tuple is also a good way to return two results from a method:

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

A tuple can have up to seven elements in zero mode.

## Use query syntax

The `from ... where ... select` syntax of C# works too. Write `AsQuery()` after the source:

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

This finds the orders 1, 3 and 5.

You can't write `static` here, so check yourself that the conditions use no local variables. `orderby`,
`group` and `join` don't work in this syntax, because there is no place in it to name an arena. Call
`OrderBy`, `GroupBy` or `Join` as [methods](#sort-and-group-a-query) in that case.

<a id="from-linq-to-seq"></a>

## From LINQ to this library

The class with these operators is called `Seq`. The table says what to write for each LINQ operator:

| LINQ | Here |
|---|---|
| `xs.Where(f).Select(g)` | `xs.AsQuery().Where(f).Select(g)` |
| a lambda that captures `limit` | `Where(limit, static (l, x) => x > l)`, or a [struct](#make-a-query-as-fast-as-a-loop) |
| `Count`, `LongCount`, `Sum`, `Min`, `Max`, `Average`, `MinBy`, `MaxBy`, `Any`, `All`, `Aggregate` | the same names |
| `Take`, `Skip` | the same |
| `First`, `FirstOrDefault` | `TryFirst(out item)`, which returns `false` if there is none |
| `ToList()`, `ToDictionary`, `ToHashSet`, `ToLookup` | the same, with an arena as the first argument, for unmanaged items |
| `OrderBy`, `Order`, `Distinct`, `DistinctBy`, `GroupBy`, `CountBy`, `AggregateBy`, `Join`, `GroupJoin` | the same, with an arena as the first argument |
| `ThenBy`, `ThenByDescending` | the same, without an arena: they use the one from `OrderBy` |
| `new { o.Id, o.Name }` | a tuple: `(o.Id, o.Name)` |
| `AsParallel()` | [`AsQuery().AsParallel()`](#speed-up-a-query-use-every-processor), for `Sum`, `Count`, `Min` and `Max` |
| `Single`, `Last`, `ElementAt`, `ToArray`, `SelectMany`, `Zip`, `Concat`, `Reverse`, `Contains`, `SequenceEqual`, `TakeWhile`, `SkipWhile`, `Chunk`, `Union`, `Intersect`, `Except`, `OfType`, `Cast` | not here. Use LINQ's, write a loop, or use the methods of a span: `span.Contains(x)`, `span.Reverse()`, `SequenceEqual` |

The results are the same as in .NET. Some details that can matter:

- `Sum` of `int` or `long` throws an `OverflowException` if the result doesn't fit.
- A lambda is called as many times as in .NET. If you count the results of a `Select`, its lambda runs for
  every item. If you use `Skip`, it doesn't run for the skipped ones.
- Some operators take a shortcut. Over a span, a list or `Seq.Range`, `Count` knows the answer without
  reading the items, `Skip` jumps ahead, and `ToList` makes the list the right size at once.

### If you want to keep LINQ

You can free what LINQ allocates, by running the query inside an
[object scope](../arenas/run-dotnet-code-in-an-arena.html). Create the query in the scope, and also read all of its
results there. LINQ does its work only when the results are read, so reading them after the scope would use
freed memory. (`Temporary.Open()` can't be used for this, because the SDK can't check LINQ's code.)

This function counts the numbers above a limit:

```csharp no-sample
static int CountAboveLinq(Arena work, int[] numbers, int limit)
{
    Arena.ObjectScope scope;
    // SAFETY: only a number leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        return LinqAbove(numbers, limit);
}

static int LinqAbove(int[] numbers, int limit)
    => numbers.Where(x => x > limit).Count();
```

Only a number leaves the scope, and a call leaves nothing behind. `LinqAbove` alone leaves 232 bytes on each
call. The caller makes the arena once and passes it in. Calls that use the same arena must run one after another,
so give each thread [an arena of its own](../../guides/concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

The query is in a method of its own for a reason. The compiler makes the object that holds `limit` at the start of
the method that has the lambda. In `CountAboveLinq` that would be before the scope opens, so the object would stay on
the heap.

A lambda that uses nothing from outside is kept in a static field after its first run. If that first run is inside
a scope, a Debug build stops and names the mistake, and a Release build crashes. Run such a query once before you open
the first scope
([why](../arenas/fix-objects-that-outlive-a-scope.html#a-lambda-that-captures-nothing-first-run-in-the-scope)).

<a id="where-a-query-can-start"></a>

## Collections you can query

`AsQuery()` works on:

- a span, an array, a `string` (its characters), and `Seq.Range`;
- .NET's `List<T>`, `Dictionary` (also its `Keys` and `Values`), `HashSet`, `Queue`, `Stack` and
  `BitArray`;
- the arena collections `ArenaList<T>`, `RefList<T>`, `ArenaQueue`, `ArenaStack`, `ArenaPriorityQueue`,
  `ArenaLinkedList`, `Dict` and `StrDict` (also their `Keys` and `Values`), `ArenaHashSet`, `Pool` (its
  items, or its `Handles`), and the characters of a `StrBuilder`;
- the [scratch](../arenas/use-scratch-memory.html) collections `ScratchList`, `ScratchRefList`, `ScratchDict`,
  `ScratchHashSet`, `ScratchPool`, and the characters of a `ScratchText`.

The arena and scratch collections also have `Where`, `Select` and `AsParallel` directly, without
`AsQuery()`.

The items come in the order in which `foreach` gives them. Some of these are worth knowing:

| Source | Order |
|---|---|
| `ArenaQueue` | oldest first |
| `ArenaStack` | newest first |
| `ArenaLinkedList` | first to last |
| `ArenaPriorityQueue` | no particular order. The items are pairs, `(Element, Priority)`, as in .NET's `UnorderedItems` |
| `Dict`, `StrDict`, `ArenaHashSet`, `Pool` | by their position in memory |

If you change one of .NET's collections while a query reads it, the query throws an
`InvalidOperationException`, as `foreach` does. A `BitArray` is read by index, because its own enumerator
would make an object for each bit; the answers are those of .NET's `bits.Cast<bool>()`.

## Check that a loop allocates nothing

`GC.GetTotalAllocatedBytes()` returns how many bytes the program has allocated on the heap so far. Read it
before and after a loop. Run the query once before you start to measure, because the `static` lambdas are
made in the first run:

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

`RunQueries` runs most of the queries on this page, and empties its arena at the end. `allocated` is 0. Memory in an
arena isn't counted here.

To check it in every test run, see [Test memory usage](../checks/test-memory-usage.html). The mark
[`[NoAlloc]`](../checks/check-a-method-never-allocates.html#other-library-calls), which checks a method while it is built,
gives a warning for a query with a lambda because of that first run.

## Sort and group a query

`Where`, `Select` and `Sum` look at one item at a time, so they need no memory. Sorting is different: to give you the
smallest item first, `OrderBy` must have seen all of them. So it has to keep the items somewhere, and the
same is true for grouping, removing duplicates and joining.

A zero program has no garbage collector to clean up after them. So these operators take an
[arena](../../reference/glossary.html#arena) as their first argument. That is a block of memory that you
create, and that you empty yourself when you don't need the results any more.

### Sort

```csharp no-sample
int[] numbers = { 5, 3, 8, 1, 9, 2, 7, 4 };
Arena arena = Arena.Create(1024);

foreach (int x in numbers.AsQuery().Order(arena))
    Console.Write($"{x} ");         // 1 2 3 4 5 7 8 9
```

`Order` copies the numbers into the arena and sorts the copy. The array itself doesn't change.

To sort by something else, use `OrderBy` or `OrderByDescending` with a lambda that returns the key:
`orders.AsQuery().OrderByDescending(arena, static o => o.Amount)`. A `ThenBy` after it sorts the items that
have the same key. It takes no arena, because it uses the one from `OrderBy`.

If you want only the first few items, put `Take` directly after the sorting operator:

```csharp no-sample
foreach (int x in numbers.AsQuery().Order(arena).Take(3))
    Console.Write($"{x} ");         // 1 2 3
```

The query then puts only 3 items in order and leaves the rest, which is much less work for a long list. It
still copies all the items. This works only if `Take` comes directly after the sorting. If you need a
`Select`, write it after the `Take`.

<a id="empty-the-arena-after-each-run"></a>

### Empty the arena in a loop

A sorting query copies its items every time it runs. If you run it in a loop, the arena gets fuller with
each round. So reset the arena after each run, when you don't use the results any more:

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

After the loop the arena is empty. Use an arena here that contains nothing else, because `Reset` frees
everything in it. That is also why C# wants `unsafe` for `Reset`: the compiler can't check that you don't
use something from the arena afterwards.

"Every time it runs" is easy to miss. If you store a query in a variable and use it in two `foreach`
loops, it runs twice, and the items are copied twice.

<a id="sort-and-group-a-query-group-items-by-a-key"></a>

### Group items by a key

These are the orders of a shop:

| Id | Customer | Amount |
|---|---|---|
| 1 | 7 | 120 |
| 2 | 3 | 40 |
| 3 | 7 | 300 |
| 4 | 5 | 75 |
| 5 | 3 | 210 |

To get the total for each customer, group the orders by customer and then add up each group:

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

`GroupBy` returns a list of groups. Each `Group` has a `Key`, here the customer's number, and `Items`, the
orders with that key. The groups are in the order in which the keys first appear, and the items of a group
are in their original order. The list and the groups are in the arena, so they are gone when you reset it.

The keys and the items must be of unmanaged types: numbers, or structs that contain only such types. Keys
are equal when .NET's `Dictionary` would say so.

If you need only a number for each group, `CountBy` counts the items per key, and `AggregateBy` calculates a
value per key. They don't build the groups first.

<a id="operators-that-use-an-arena"></a>

### If the arena runs out of memory

An arena can have a size limit, and on a small machine the memory itself can run out. The operators then do
one of two things, depending on when they take their memory:

| Kind | Operators | Takes memory | If there isn't enough |
|---|---|---|---|
| a step of the query | `OrderBy`, `ThenBy`, `Order`, `Distinct`, `DistinctBy`, `Join`, `GroupJoin` | each time the query runs | throws an `OutOfMemoryException` |
| the end of a query | `GroupBy`, `CountBy`, `AggregateBy`, `ToLookup`, `ToHashSet`, `ToDictionary`, `ToList` | once, at the call | returns a result whose `IsCreated` is `false` |

A failed result of the second kind looks like an empty one. So if the arena has a limit, look at `IsCreated`
before you use the result. Or make the arena with `throwOnOutOfMemory: true`. Then the second kind throws too.
[Limit how much memory an arena uses](../arenas/work-with-an-arena.html#limit-how-much-memory-an-arena-uses) shows how to set a limit.

An operator of the second kind does its work once. You can read its result as often as you like, and nothing
is copied again.

## Make a query faster

A query such as `numbers.AsQuery().Where(...).Select(...).Sum()` allocates nothing, but over many items it is slower than a loop you write by
hand. There are two ways to make it faster: write the lambdas as structs, or use all the processors of the
machine. You can also do both.

<a id="make-a-query-as-fast-as-a-loop"></a>

### Write the lambda as a struct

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

<a id="speed-up-a-query-use-every-processor"></a>

### Use every processor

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

### Which collections a parallel query can read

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

### Sum, Min and Max are fast already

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

The operators are in `lib/Seq.cs`. In zero mode, LINQ's `Enumerable` is part of zerocore
(`zerocore/System/Linq`). `samples/Queries.cs` uses every operator, checks the answers against
.NET 11's, and checks that a thousand runs allocate nothing; most examples on this page come from
it.

The operators are in `lib/Seq.cs`, and `samples/Queries.cs` uses every one and checks the answers against
.NET 11's.

The code is in `lib/Seq.cs`, `lib/SeqParallel.cs` and `lib/SeqSimd.cs`. `samples/Queries.cs` checks that a
parallel query gives the same answers as the query on one thread.
