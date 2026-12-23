---
title: Sort and group a query
index: 21
---

# Sort and group a query

`Where`, `Select` and `Sum` look at one item at a time, so they need no memory.
([Query data without allocating](query-data.html) shows them.) Sorting is different: to give you the
smallest item first, `OrderBy` must have seen all of them. So it has to keep the items somewhere, and the
same is true for grouping, removing duplicates and joining.

A zero program has no garbage collector to clean up after them. So these operators take an
[arena](../../concepts/glossary.html#arena) as their first argument. That is a block of memory that you
create, and that you empty yourself when you don't need the results any more.

## Sort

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

## Empty the arena in a loop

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

<a id="group-items-by-a-key"></a>

## Group items by a key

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

## If the arena runs out of memory

An arena can have a size limit, and on a small machine the memory itself can run out. The operators then do
one of two things, depending on when they take their memory:

| Kind | Operators | Takes memory | If there isn't enough |
|---|---|---|---|
| a step of the query | `OrderBy`, `ThenBy`, `Order`, `Distinct`, `DistinctBy`, `Join`, `GroupJoin` | each time the query runs | throws an `OutOfMemoryException` |
| the end of a query | `GroupBy`, `CountBy`, `AggregateBy`, `ToLookup`, `ToHashSet`, `ToDictionary`, `ToList` | once, at the call | returns a result whose `IsCreated` is `false` |

A failed result of the second kind looks like an empty one. So if the arena has a limit, look at `IsCreated`
before you use the result. Or make the arena with `throwOnOutOfMemory: true`. Then the second kind throws too.
[Limit how much memory an arena uses](limit-an-arena.html) shows how to set a limit.

An operator of the second kind does its work once. You can read its result as often as you like, and nothing
is copied again.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The operators are in `lib/Seq.cs`, and `samples/Queries.cs` uses every one and checks the answers against
.NET 11's.
