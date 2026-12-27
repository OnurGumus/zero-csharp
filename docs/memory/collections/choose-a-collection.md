---
title: Choose a collection
index: 1
---

# Choose a collection

`List<T>`, `Dictionary` and the other collections you know from .NET work in Zero, and they are the
right ones to start with. There is one more thing to decide here: when the memory of a collection is
freed, because no garbage collector does it for you.

This page helps you pick a collection by what you want to ask it. Then it explains when you would
use one of Zero's own **arena collections** instead.

## Start with .NET's collections

Say you write the program for a café. Each question below fits a different collection:

| What you want to know | Collection | Why |
|---|---|---|
| What is the third dish on this ticket? | `List<string>` | It keeps items in order, and you read one by its position. |
| Which ticket came first? | `Queue<int>` | It gives the items back in the order you put them in. |
| How many soups did we sell? | `Dictionary<string, int>` | It finds a value, the count, by a key, the name of the dish. |
| Did we see this ticket number before? | `HashSet<int>` | It holds each number once and tells you if a number is there. |
| Which plate did I put down last? | `Stack<int>` | It gives back the last item first. |
| What does a dish cost on a menu that never changes? | `FrozenDictionary<string, int>` | You build it once, and then you can only read it. |
| What did a dish cost before the price went up? | `ImmutableDictionary<string, int>` | A change makes a new menu, and you still have the old one. |

Here are the first four together. This is the code you would write for .NET:

```csharp no-sample
var ticket = new List<string> { "Soup", "Bread", "Tea" };
Console.WriteLine($"Third dish: {ticket[2]}");

var kitchen = new Queue<int>();
kitchen.Enqueue(41);
kitchen.Enqueue(42);
Console.WriteLine($"Cook first: ticket {kitchen.Dequeue()}");

var sold = new Dictionary<string, int>();
foreach (string dish in ticket)
    sold[dish] = sold.GetValueOrDefault(dish) + 1;
Console.WriteLine($"Soups sold: {sold["Soup"]}");

var seen = new HashSet<int> { 41 };
Console.WriteLine($"Ticket 41 is new: {seen.Add(41)}");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let ticket = ResizeArray<string>()
ticket.Add("Soup")
ticket.Add("Bread")
ticket.Add("Tea")
printfn "Third dish: %s" ticket[2]

let kitchen = Queue<int>()
kitchen.Enqueue(41)
kitchen.Enqueue(42)
printfn "Cook first: ticket %d" (kitchen.Dequeue())

let sold = Dictionary<string, int>()
for dish in ticket do
    sold[dish] <- sold.GetValueOrDefault(dish) + 1
printfn "Soups sold: %d" sold["Soup"]

let seen = HashSet<int>()
seen.Add(41) |> ignore
printfn "Ticket 41 is new: %b" (seen.Add(41))
```

The C# program prints this (F# writes `false` in lowercase):

```text
Third dish: Tea
Cook first: ticket 41
Soups sold: 1
Ticket 41 is new: False
```

`Add` on a `HashSet` returns false when the item is already there, which answers the last question.

`BitArray` is there too, for a long row of true and false values. So are .NET's `PriorityQueue`,
`LinkedList`, `SortedDictionary` and `SortedSet`, in a newer build than SDK 0.27.0. The
[table of arena collections](#pick-an-arena-collection-by-what-you-store) below has a type for the first
two that keeps its items in an arena.

### Keep a collection that nobody can change

The last two rows of the table are for data that must not change while something still reads it.
**This needs a newer build than SDK 0.27.0.**

A **frozen** collection is a copy that you can only read. `prices.ToFrozenDictionary()` makes one from a
dictionary, and `dishes.ToFrozenSet()` from a list or a set. A later change to `prices` doesn't show in the
copy. If "Soup" and "soup" are the same dish, pass `StringComparer.OrdinalIgnoreCase`. Both methods are in
`System.Collections.Frozen`.

An **immutable** collection can't change either, but it can give you a new version of itself. Say the price
of the soup goes up during lunch. Tickets from before still need the old price:

```csharp no-sample
var menu = ImmutableDictionary<string, int>.Empty
    .Add("Soup", 600).Add("Tea", 250);
var newMenu = menu.SetItem("Soup", 650);
Console.WriteLine($"Before: {menu["Soup"]}, now: {newMenu["Soup"]}");
```

```text
Before: 600, now: 650
```

The prices are in cents. `SetItem` doesn't change `menu`: it returns the new version. The other immutable
collections, all in `System.Collections.Immutable`, work the same way:

| You need | Use |
|---|---|
| a list | `ImmutableArray<T>` to read quickly, `ImmutableList<T>` to change often |
| each item once | `ImmutableHashSet<T>` |
| the keys or the items in order | `ImmutableSortedDictionary<TKey, TValue>`, `ImmutableSortedSet<T>` |
| the first item, or the last one | `ImmutableQueue<T>`, `ImmutableStack<T>` |

For many changes at once, call `ToBuilder()`, change the builder, and call `ToImmutable()` at the end. That
makes one new version and not one for each change.

Old versions aren't freed when you stop using them. A new version also shares parts with the old one, except
in an `ImmutableArray`, which is always copied. So keep all versions in one place, such as an
[arena](../arenas/run-dotnet-code-in-an-arena.html) for the whole lunch, and free them together. If several threads
make new versions of the same collection, read
[Replace a collection that several threads read](../../guides/concurrency/protect-shared-data.html#update-a-shared-snapshot).

## Decide when its memory is freed

A collection you make with `new` is on the **heap**, the memory where .NET keeps all objects too. In
a native Zero program nothing frees an object on the heap, so the collection stays in memory until
the program ends. Is that a problem? It depends on how often you make one:

- **You make it once**, such as the menu, or the counts for the evening report. Leave it on the heap.
  It should live as long as the program anyway.
- **You make one in every round of a loop**, such as a list that you only count. Put the round in a
  [temporary scope](../temporary/temporary-scopes.html). The scope frees the list at the end of the round, and the
  SDK checks that nothing still uses it. It accepts a `List<T>`, but not a `Dictionary`. For that, use an
  object scope, as [below](#free-a-dictionary-after-each-round).
- **You need it for a while and then not any more**, such as the tickets of one lunch. Put it in an
  [arena](../arenas/run-dotnet-code-in-an-arena.html), a block of memory that you free in one step when the
  lunch is over. The collection is still an ordinary `List<T>` or `Queue<T>`.

Freeing the memory isn't the only thing that can go wrong with a shared list. If one part of the
program clears a list that is still in a queue, the ticket in the queue is empty too.
[Check ownership and borrowing](../../errors/prove/check-ownership.html) shows that mistake and how to find it.

### Free a dictionary after each round

This function counts the soups on one ticket. It needs a dictionary only while it runs. The **object
scope** puts that dictionary into an arena, and frees it when the block ends:

```csharp no-sample
static int CountSoups(Arena work, List<string> ticket)
{
    Arena.ObjectScope scope;
    // SAFETY: only a number leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        var sold = new Dictionary<string, int>();
        foreach (string dish in ticket)
            sold[dish] = sold.GetValueOrDefault(dish) + 1;
        return sold.GetValueOrDefault("Soup");
    }   // the dictionary is freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.Collections.Generic

[<Safety "only a number leaves the scope">]
let countSoups (work: Arena) (ticket: ResizeArray<string>) =
    arena work {
        let sold = Dictionary<string, int>()
        for dish in ticket do
            sold[dish] <- sold.GetValueOrDefault(dish) + 1
        return sold.GetValueOrDefault("Soup")
    }   // the dictionary is freed here
```

The caller makes the arena and passes it in. `ticket` is the list from the first example:

```csharp no-sample
Arena work = Arena.Create(4096);   // made once
Console.WriteLine($"Soups on this ticket: {CountSoups(work, ticket)}");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let work = Arena.Create(4096un)   // made once
Console.Write("Soups on this ticket: ")
Console.WriteLine(countSoups work ticket)
```

It prints `Soups on this ticket: 1`. Without the scope, each call for this ticket leaves 228 bytes. With
it, a call leaves nothing, and you can count tickets all day.

Calls that use the same arena must run one after another. Give each thread, and each task or fiber that can
wait in the middle, [an arena of its own](../../guides/concurrency/protect-shared-data.html#give-each-thread-its-own-arena).
[Run ordinary .NET code in an arena](../arenas/run-dotnet-code-in-an-arena.html) explains object scopes from the start.

## When to use an arena collection instead

An **arena** is a block of memory that hands out pieces from front to back and frees all of them at
once. Zero has its own set of collections that take an arena when you create them, and keep all their
items in it. These are the arena collections: `ArenaList<T>`, `Dict<TKey, TValue>` and others.

Here a list of numbers is created in an arena called `frame`:

<!-- sample: samples/Arena.cs second-arena -->
```csharp
// Arenas are independent: one per lifetime. Here a second arena holds a
// list for a while and is dropped without touching the first.
Arena frame = Arena.Create(256);
ArenaList<int> numbers = ArenaList<int>.Create(frame);
for (int i = 0; i < 100; i++)
    numbers.Add(i);
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs second-arena -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Arenas are independent: one per lifetime. Here a second arena holds a
// list for a while and is dropped without touching the first.
let frame = Arena.Create(256un)
let numbers = ArenaList<int>.Create(frame)
for i in 0 .. 99 do
    numbers.Add(i) |> ignore
```

`Arena.Create(256)` makes an arena that starts with 256 bytes and grows when it needs more.
`Create(frame)` makes an empty list whose items will be in that arena. When you no longer need the
list, destroy the arena. That gives its memory back, and the list goes with it. There is no way to
free only the list.

```csharp no-sample
unsafe { frame.Destroy(); }  // SAFETY: numbers isn't used after this
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "numbers isn't used after this">]
let close () = frame.Destroy()
close ()
```

The call is marked **unsafe** because the compiler can't check that nothing uses the list afterwards.
You check it, and write down why it is right: in a `SAFETY` comment in C#, or in a `[<Safety>]`
attribute in F# ([more about that](../../reference/glossary.html#unsafe-and-safety-comments)).

Most programs don't need these collections. Use one when:

- **You must know where every byte goes**, for example on a Commodore 64 or a microcontroller. An
  arena collection takes memory only from the arena you gave it, and you can limit how big that arena
  may get.
- **You have data with different lifetimes in the same code.** You pass the arena to each collection,
  so one line can add to a list that lives for a second and the next line to one that lives for an
  hour.
- **You want something .NET's collections don't do.** `StrDict` looks up a piece of text without
  making a string for it, and [`Pool<T>`](link-and-remove-items.html#remove-items-one-by-one) reuses the places of removed
  items and notices when you use an old reference to one.

The two kinds side by side:

```text
               what you can store      where its memory is     when it is freed
List<T>        anything                the heap, or the arena  at the end of the
(.NET's)                               of the open scope       program, or with
                                                               that arena

ArenaList<T>   numbers and structs     the arena you pass      with that arena
               without references
```

## Pick an arena collection by what you store

Look at the first column. Most arena collections hold only **unmanaged** types: numbers, `bool`,
`char`, enums, and structs made only of those. A type that contains a reference, such as a string, an
array or an object of a class, isn't unmanaged. There are separate collections for references.

| You store | You find it by | Use | What it can do |
|---|---|---|---|
| numbers, structs | position | `ArenaList<T>` | `Add`, `AddRange`, `Get`, `Set`, `RemoveAt`, `Sort`, `AsSpan` |
| strings, objects, arrays | position | `RefList<T>` | `Add`, `Get`, `Set`, `RemoveAt`, `Sort`, `foreach` |
| numbers, structs | a number or a struct as the key | `Dict<TKey, TValue>` | compares keys as .NET's `Dictionary` does |
| strings, objects, arrays | a number or a struct as the key | `RefDict<TKey, TValue>` | the same, with references as values |
| any value | a text as the key | `StrDict<TValue>` | copies each new key into its arena |
| numbers, structs | whether it is there | `ArenaHashSet<T>` | `Add`, `Contains`, `UnionWith`, `IntersectWith`, `ExceptWith` |
| numbers, structs | first in, first out | `ArenaQueue<T>` | `Enqueue`, `TryDequeue`, `TryPeek` |
| numbers, structs | last in, first out | `ArenaStack<T>` | `Push`, `TryPop`, `TryPeek` |
| numbers, structs | smallest priority first | `ArenaPriorityQueue<TElement, TPriority>` | `Enqueue`, `TryDequeue` |
| structs that point to each other | following a pointer | `Ptr<T>` from `arena.New` | [linked lists and trees](link-and-remove-items.html#link-items-to-each-other) |
| structs that you remove one by one | a handle you got when you added it | `Pool<T>` with `Handle<T>` | [reuses the places of removed items](link-and-remove-items.html#remove-items-one-by-one) |
| numbers, structs in an order you change | a handle | `ArenaLinkedList<T>` | [`AddFirst`, `AddLast`, `AddAfter`, `AddBefore`, `Remove`, `Find`](link-and-remove-items.html#use-a-linked-list) |

<a id="queues-stacks-and-priorities"></a>
<a id="sort-and-iterate"></a>

[Use the arena collections](use-arena-collections.html) continues from here: how to add, look up,
sort and copy, and which mistakes to avoid.

## What is different from .NET's collections

The arena collections use .NET's names where they can, but you can't just replace one with the other:

| | .NET's `List<T>` and the others | Arena collections |
|---|---|---|
| Items | any type | unmanaged types, except `RefList` and `RefDict` (references) and `StrDict` (any value, with text as the key) |
| Read or change one item | `list[i]` | `Get(i)` and `Set(i, value)` on lists |
| Position out of range | throws `ArgumentOutOfRangeException` | the same |
| `foreach` over a list | yes | `RefList` yes. `ArenaList` no: loop from 0 to `Count` and call `Get`, or use `AsSpan()`, which needs an `unsafe` block |
| Take from a queue or stack | `Dequeue`, `Pop` and `Peek` throw when it is empty | only `TryDequeue`, `TryPop` and `TryPeek`, which return false when it is empty |
| No memory left | throws `OutOfMemoryException` | `Add` returns false, or throws if you made the arena with `throwOnOutOfMemory: true` |
| Sort items that are equal | in the same order as on .NET | in another order, because it sorts with another method (heapsort) |

## More about .NET's collections in Zero

**A collection grows where it was made.** A `List<T>` keeps its items in an array, and makes a bigger
array when that one is full. A list made on the heap takes the new array from the heap, even if an
arena's scope is open at that moment, and frees the old array. A list made in an arena takes it from
that arena. [.NET collections grow where they were made](../arenas/run-dotnet-code-in-an-arena.html#net-collections-grow-where-they-were-made)
explains what this means for a list that lives longer than a scope.

**You can move one out of its arena.** `Arena.CopyOut` copies a collection and the objects in it, so
you can keep the copy after the arena is freed. See
[Keep a result](../arenas/run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout).

**You can change a dictionary's value without looking it up twice.** The usual way to count,
`sold[dish] = sold.GetValueOrDefault(dish) + 1`, searches for the key two times: once to read and once
to write. `CollectionsMarshal`, from `System.Runtime.InteropServices`, works as in .NET. Its
`GetValueRefOrAddDefault` gives you a reference to the value inside the dictionary, so `++` changes it
in place:

<!-- sample: samples/NetCollections.cs collections-marshal -->
```csharp
// A value changed in place, without a second lookup.
var wordCounts = new Dictionary<string, int>();
foreach (string word in new[] { "a", "b", "a", "c", "a" })
    CollectionsMarshal.GetValueRefOrAddDefault(wordCounts, word, out _)++;
```

`GetValueRefOrNullRef` does the same without adding a missing key, and `CollectionsMarshal.AsSpan(list)`
gives you the items of a `List<T>` in place. As in .NET, use such a reference or span only until the
collection next changes, because a change can move the items to a new array.

**You can look up a piece of a text without making a string**, in a newer build than SDK 0.27.0. If the word is a part of a longer line, call
`wordCounts.GetAlternateLookup<ReadOnlySpan<char>>()` once. The result takes a span as the key, and you can
also pass it to `GetValueRefOrAddDefault` in place of the dictionary. A string is made only when the word is
new.

## See also

- [Memory without a GC](../index.html) explains the heap, scopes and arenas.
- The reference pages: [`ArenaList`](../../reference/library/list.html), [`Dict`](../../reference/library/dict.html),
  [`ArenaHashSet`](../../reference/library/hashset.html),
  [`ArenaQueue`, `ArenaStack` and `ArenaPriorityQueue`](../../reference/library/queue.html),
  [`RefList`](../../reference/library/reflist.html), [`StrDict`](../../reference/library/strdict.html),
  [`RefDict`](../../reference/library/refdict.html) and [`Pool`](../../reference/library/pool.html).
