---
title: Query data without allocating
index: 19
---

# Query data without allocating

LINQ queries, such as `numbers.Where(...).Select(...).Sum()`, work in a zero program
([zero mode](../../concepts/glossary.html#zero-mode) has them from SDK 0.22.0). But every LINQ query makes a few
small objects while it runs. A zero program has no garbage collector to remove them, so in a loop they
add up.

The library has its own query operators that make no objects. They look almost the same: write
`AsQuery()` before the first operator. This page shows how to use them, how to keep a result, and one
mistake with lambdas that brings the allocations back.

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
[arena](../../concepts/glossary.html#arena). That is a block of memory that you free all at once when you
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
[Sort and group a query](sort-and-group-a-query.html) shows them.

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
`OrderBy`, `GroupBy` or `Join` as [methods](sort-and-group-a-query.html) in that case.

<a id="from-linq-to-seq"></a>

## From LINQ to this library

The class with these operators is called `Seq`. The table says what to write for each LINQ operator:

| LINQ | Here |
|---|---|
| `xs.Where(f).Select(g)` | `xs.AsQuery().Where(f).Select(g)` |
| a lambda that captures `limit` | `Where(limit, static (l, x) => x > l)`, or a [struct](speed-up-a-query.html#make-a-query-as-fast-as-a-loop) |
| `Count`, `LongCount`, `Sum`, `Min`, `Max`, `Average`, `MinBy`, `MaxBy`, `Any`, `All`, `Aggregate` | the same names |
| `Take`, `Skip` | the same |
| `First`, `FirstOrDefault` | `TryFirst(out item)`, which returns `false` if there is none |
| `ToList()`, `ToDictionary`, `ToHashSet`, `ToLookup` | the same, with an arena as the first argument, for unmanaged items |
| `OrderBy`, `Order`, `Distinct`, `DistinctBy`, `GroupBy`, `CountBy`, `AggregateBy`, `Join`, `GroupJoin` | the same, with an arena as the first argument |
| `ThenBy`, `ThenByDescending` | the same, without an arena: they use the one from `OrderBy` |
| `new { o.Id, o.Name }` | a tuple: `(o.Id, o.Name)` |
| `AsParallel()` | [`AsQuery().AsParallel()`](speed-up-a-query.html#use-every-processor), for `Sum`, `Count`, `Min` and `Max` |
| `Single`, `Last`, `ElementAt`, `ToArray`, `SelectMany`, `Zip`, `Concat`, `Reverse`, `Contains`, `SequenceEqual`, `TakeWhile`, `SkipWhile`, `Chunk`, `Union`, `Intersect`, `Except`, `OfType`, `Cast` | not here. Use LINQ's, write a loop, or use the methods of a span: `span.Contains(x)`, `span.Reverse()`, `SequenceEqual` |

The results are the same as in .NET. Some details that can matter:

- `Sum` of `int` or `long` throws an `OverflowException` if the result doesn't fit.
- A lambda is called as many times as in .NET. If you count the results of a `Select`, its lambda runs for
  every item. If you use `Skip`, it doesn't run for the skipped ones.
- Some operators take a shortcut. Over a span, a list or `Seq.Range`, `Count` knows the answer without
  reading the items, `Skip` jumps ahead, and `ToList` makes the list the right size at once.

### If you want to keep LINQ

You can free what LINQ allocates, by running the query inside an
[object scope](run-dotnet-code-in-an-arena.html). Create the query in the scope, and also read all of its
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
so give each thread [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

The query is in a method of its own for a reason. The compiler makes the object that holds `limit` at the start of
the method that has the lambda. In `CountAboveLinq` that would be before the scope opens, so the object would stay on
the heap.

A lambda that uses nothing from outside is kept in a static field after its first run. If that first run is inside
a scope, a Debug build stops and names the mistake, and a Release build crashes. Run such a query once before you open
the first scope
([why](fix-objects-that-outlive-a-scope.html#a-lambda-that-captures-nothing-first-run-in-the-scope)).

<a id="where-a-query-can-start"></a>

## Collections you can query

`AsQuery()` works on:

- a span, an array, a `string` (its characters), and `Seq.Range`;
- .NET's `List<T>`, `Dictionary` (also its `Keys` and `Values`), `HashSet`, `Queue`, `Stack` and
  `BitArray`;
- the arena collections `ArenaList<T>`, `RefList<T>`, `ArenaQueue`, `ArenaStack`, `ArenaPriorityQueue`,
  `ArenaLinkedList`, `Dict` and `StrDict` (also their `Keys` and `Values`), `ArenaHashSet`, `Pool` (its
  items, or its `Handles`), and the characters of a `StrBuilder`;
- the [scratch](use-scratch-memory.html) collections `ScratchList`, `ScratchRefList`, `ScratchDict`,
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

`RunQueries` runs most of the queries from this page and from [Sort and group a
query](sort-and-group-a-query.html), and empties its arena at the end. `allocated` is 0. Memory in an
arena isn't counted here.

To check it in every test run, see [Test memory usage](test-memory-usage.html). The mark
[`[NoAlloc]`](noalloc-library-calls.html#other-library-calls), which checks a method while it is built,
gives a warning for a query with a lambda because of that first run.

<a id="sort-and-group-the-results-need-a-place"></a>
<a id="group-items-by-a-key"></a>
<a id="operators-that-use-an-arena"></a>
<a id="make-a-query-as-fast-as-a-loop"></a>
<a id="use-every-processor"></a>

## Where to go next

- [Sort and group a query](sort-and-group-a-query.html): `OrderBy`, `GroupBy`, `Distinct` and `Join`, and
  how to free the memory they use.
- [Make a query faster](speed-up-a-query.html): structs in place of lambdas, and all processors at once.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The operators are in `lib/Seq.cs`. In zero mode, LINQ's `Enumerable` is part of zerocore
(`zerocore/System/Linq`). `samples/Queries.cs` uses every operator, checks the answers against
.NET 11's, and checks that a thousand runs allocate nothing; most examples on this page come from
it.
