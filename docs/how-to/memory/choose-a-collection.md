---
title: Choose a collection
index: 2
---

# Choose a collection

A café needs to keep the dishes on a ticket, send tickets to the kitchen in
order, and count how many soups it sold. Which collection should you reach for?

| What you need to ask | What to keep | Why |
|---|---|---|
| What was the third dish? | `List<string>` | Read the entry at index 2. |
| Which ticket came first? | `Queue` of tickets | Each removal gives you the oldest waiting ticket. |
| How many soups? | `Dictionary<string, int>` | Look up a count by dish name. |
| What's the price of a dish on today's fixed menu? | `FrozenDictionary<string, int>` | Look up a price in cents without changing the menu. |
| What did a dish cost when the customer ordered it? | `ImmutableDictionary<string, int>` | Keep the earlier menu when a price changes. |
| Have we seen this ticket number before? | `HashSet<int>` | One entry per distinct number is enough. |

These ordinary .NET collections work in zero mode. Now decide **when you can
discard the contents**. For a list you only count, try a
[temporary scope](temporary-scopes.html). If tickets wait in a queue until
lunch ends, their storage must last through the last order. You can give
the whole lunch an [explicit object scope](run-dotnet-code-in-an-arena.html). If the counts go into an evening report, keep them
longer. [Check ownership and borrowing](check-ownership.html) shows why a
queue can still lose the dishes on a ticket.

If the menu stays the same for the whole shift, build it once with
`prices.ToFrozenDictionary()`. For a list of allowed dishes, use
`dishes.ToFrozenSet()`. Both are in `System.Collections.Frozen`. Pass
`StringComparer.OrdinalIgnoreCase` if “Soup” and “soup” should match.
You can change the original collections without changing these snapshots.

Freezing copies entries. A dish object inside an entry is still the same
object. Keep the snapshot and everything it refers to alive until the
last reader finishes. For example, create the menu before opening a
short-lived arena scope for each ticket.

If the price changes during lunch, keep the menu that applied to each
ticket. With an `ImmutableDictionary<string, int>`, the call
`menu.SetItem("Soup", 650)` returns a new menu. Assign it to a new
variable for later orders. Earlier tickets can still use `menu` and see
the original price.

The same idea works for a set of available dishes with
`ImmutableHashSet<string>` and an ordered list with
`ImmutableArray<string>`. All three live in `System.Collections.Immutable`.
To group several edits, call `ToBuilder()`, edit the builder and call
`ToImmutable()` to take a snapshot. Later edits leave the snapshot alone.

For a ticket that changes often, an `ImmutableList<string>` lets you
insert a dish at any position and keep the old ticket for comparison.
The old and new lists share the branches of the tree that didn't change.

Two more types in the same namespace help when the order matters.
Suppose tickets 1, 2 and 3 arrive in that order.

| What you want | Operation | What you get |
|---|---|---|
| Serve the oldest ticket | `waiting.Dequeue(out int first)` on an `ImmutableQueue<int>` | `first` is 1. The returned queue starts with 2. |
| Undo the most recent entry | `history.Pop(out int last)` on an `ImmutableStack<int>` | `last` is 3. The returned stack starts with 2. |

Save the returned collection to continue from that point. Calling
`waiting.Peek()` on the original queue still gives 1. Check `IsEmpty`
before removing an item. Both operations throw on an empty collection.

If the café prints each menu in alphabetical order, use
`ImmutableSortedDictionary<string, int>`. Pass
`StringComparer.OrdinalIgnoreCase` to treat “Tea” and “tea” as one key.
The key comparer controls both the order and which keys count as equal.
A separate value comparer tells the dictionary whether a price changed.

For a list of distinct ticket numbers in order, use `ImmutableSortedSet<int>`.
Suppose tickets 1, 3 and 7 are waiting. Then `tickets.Min` is 1,
`tickets.Max` is 7 and `tickets[1]` is 3. A call to `tickets.IndexOf(4)`
returns −3. The negative result means 4 is missing. Its bitwise complement,
2, is the position where 4 would go. Both sorted collections return a new
version when you add an entry.

An array edit copies the entries. Dictionaries and sets share unchanged
branches with earlier versions. In zero mode, dropping a variable doesn't
free its storage. If all menus expire at closing time, make them in one
[arena scope](run-dotnet-code-in-an-arena.html) for the shift. A new menu
can still refer to branches of the first menu, so keep that scope open
until the last ticket is settled.

If several workers update the same variable, use
[`ImmutableInterlocked`](../concurrency/run-in-parallel.html#update-a-shared-snapshot)
to keep one worker's change from overwriting another's.

Use the **arena collections** when you need to choose the arena explicitly.
They store their data in the arena you pass. Here are three reasons
to choose them.

- Your program has several overlapping lifetimes and one scope around a
  loop would free some data too early.
- You're working on a small machine and need to choose where each byte goes.
- You want to look up text without making a string (`StrDict`) or remove items
  while protecting against old references ([`Pool<T>`](remove-items-one-by-one.html)).

```text
               items       memory from              given back
List<T>        any type    where it was made        outgrown arrays at once (on
(.NET's)                   (heap, or an arena)      the heap); the list itself
                                                    never, or with its arena
ArenaList<T>   unmanaged   the arena you pass       with that arena
```

## .NET's collections

The choice among them is .NET's: `List<T>` by position, `Dictionary<TKey, TValue>` by key,
`HashSet<T>` for whether it's there, `Queue<T>` and `Stack<T>` for first or last in, and
`BitArray` for bits ([Limits](../../concepts/limits.html) shows one). A few things are worth
knowing:

- **A collection's arrays come from where it was made.** Made on the heap, it takes its arrays from
  the heap even when it grows inside an object scope, and gives back each array it outgrows. Made in
  an arena, it grows in that arena. See
  [.NET collections grow where they were made](run-dotnet-code-in-an-arena.html#net-collections-grow-where-they-were-made).
- **To keep one past its arena,** copy it with `Arena.CopyOut`, which copies the collection and the
  objects it holds ([Keep a result](run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout)).
- **`CollectionsMarshal`** works as in .NET: `AsSpan(list)` for a list's items in place,
  `GetValueRefOrAddDefault` and `GetValueRefOrNullRef` to change a dictionary's value without a
  second lookup. If the key is a slice of text, pass
  `wordCounts.GetAlternateLookup<ReadOnlySpan<char>>()` instead of `wordCounts`
  and use the slice directly. The dictionary creates a string only for a new key.
  Finish using the ref before adding or removing entries, resizing the dictionary
  or closing its [temporary scope](temporary-scopes.html). You can keep the lookup
  across a resize and ask it for a fresh ref.

<!-- sample: samples/NetCollections.cs collections-marshal -->
```csharp
// A value changed in place, without a second lookup.
var wordCounts = new Dictionary<string, int>();
foreach (string word in new[] { "a", "b", "a", "c", "a" })
    CollectionsMarshal.GetValueRefOrAddDefault(wordCounts, word, out _)++;
```

- **`List<T>.Sort` orders equal items as .NET does,** with .NET's introsort. Spans and the arena
  collections sort differently (see [Sort and iterate](#sort-and-iterate)).

## How the arena collections differ

They take .NET's names where they can, but they are not drop-in replacements:

| | .NET's `List<T>` and the rest | Arena collections |
|---|---|---|
| Items | any type | unmanaged types (numbers, enums, structs of them), except `RefList` and `RefDict` (references) and `StrDict` (any value, string keys) |
| Index out of range | `ArgumentOutOfRangeException` | `ArgumentOutOfRangeException` |
| Out of memory | `OutOfMemoryException` | `Add` returns false (or throws, with `throwOnOutOfMemory: true`) |
| `foreach` over a list | yes | `RefList` yes; `ArenaList` no: use `AsSpan()` or `Get` |
| Indexer | `list[i]` | `Get(i)` and `Set(i, v)` on lists, `AsSpan()[i]` |
| Taking from a queue or stack | `Dequeue`, `Pop`, `Peek` throw when empty | only `TryDequeue`, `TryPop`, `TryPeek` |
| Sorting equal items | introsort, .NET's order | heapsort: another order |
| Freed | never, or with its object scope's arena | with the arena you passed |

## Pick an arena collection by what you store

| You store | You find it by | Use | Notes |
|---|---|---|---|
| numbers, structs (unmanaged) | position | `ArenaList<T>` | `Add`, `AddRange`, `Get`, `Set`, `RemoveAt`, `Sort`, `AsSpan` |
| strings, objects, arrays | position | `RefList<T>` | `Add`, `Get`, `Set`, `RemoveAt`, `Sort`, plus `foreach` |
| unmanaged values | an unmanaged key | `Dict<TKey, TValue>` | keys compared as .NET's `Dictionary` does |
| unmanaged values | whether it's there | `ArenaHashSet<T>` | `Add`, `Contains`, `UnionWith`, `IntersectWith`, `ExceptWith` |
| unmanaged values | first in, first out | `ArenaQueue<T>` | `Enqueue`, `TryDequeue`, `TryPeek` |
| unmanaged values | last in, first out | `ArenaStack<T>` | `Push`, `TryPop`, `TryPeek` |
| unmanaged values | smallest priority | `ArenaPriorityQueue<TElement, TPriority>` | a binary heap, as .NET's |
| any value | a string's text | `StrDict<TValue>` | keys copied into the map's arena |
| strings, objects, arrays | an unmanaged key | `RefDict<TKey, TValue>` | values stored as references |
| structs that point at each other | following a link | `Ptr<T>` from `arena.New` | linked lists, trees, graphs; see below |
| structs removed one by one | a handle | `Pool<T>` and `Handle<T>` | reuses removed slots; refuses out-of-date handles |
| unmanaged values in order | a node's handle | `ArenaLinkedList<T>` | `AddFirst`, `AddLast`, `AddAfter`, `AddBefore`, `Remove`, `Find` |

`ArenaList<T>` and `Dict` take only unmanaged types because they keep items in arena memory through a `T*`.
A reference in zero mode is just an address (no garbage collector moves or tracks objects), so
`RefList` and `RefDict` store each one as an `nint` in an `ArenaList` or `Dict` underneath.

## Create it in an arena

Every collection is created in the arena you pass, and grows there:

<!-- sample: samples/Collections.cs dict -->
```csharp
var scores = Dict<int, int>.Create(arena);
scores.Set(1, 100);
scores.Set(2, 250);
scores.Set(3, 175);
scores.Set(-42, 999);
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs dict -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let scores = Dict<int, int>.Create(arena)
scores.Set(1, 100) |> ignore
scores.Set(2, 250) |> ignore
scores.Set(3, 175) |> ignore
scores.Set(-42, 999) |> ignore
```

The same rules hold for every arena collection:

- **A handle.** A collection is one pointer to a header in its arena. `var b = a` shares the contents,
  and so does passing it to a method: the callee's `Add`s are visible to the caller.
- **`default` is "not created".** Reads see an empty collection, lookups miss, and `Add` or `Set`
  return false. `IsCreated` tells you which you have.
- **Out of memory returns false.** `Add`, and `Set` on a map, return false when the arena is full, unless the
  arena was created with `throwOnOutOfMemory: true`.
- **An invalid index throws.** On an `ArenaList` or `RefList`, `Get` and `Set` throw
  `ArgumentOutOfRangeException`. `RemoveAt` returns false instead.
- **Freed with the arena.** `Reset`, `Restore` or `Destroy` on the arena frees the collection.

Items removed one at a time, `Pool<T>`, handles and `ArenaLinkedList<T>` have a page of their own:
[Remove items one by one](remove-items-one-by-one.html).

## Link items to each other

A struct can't contain itself, so a linked list, a tree or a graph needs pointers between its items.
`arena.New(value)` copies a struct into the arena and returns a `Ptr<T>` to it, and a `Ptr` can be a
field of the struct it points at:

<!-- sample: samples/Links.cs node -->
```csharp
// One item of a doubly linked list: a struct can't contain itself, but it
// can hold pointers to others of its kind.
public struct Node
{
    public int Number;
    public Ptr<Node> Prev;
    public Ptr<Node> Next;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs node -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// One item of a doubly linked list: a struct can't contain itself, but it
// can hold pointers to others of its kind.
[<Struct>]
type Node =
    val mutable Number: int
    val mutable Prev: Ptr<Node>
    val mutable Next: Ptr<Node>
    new(number, prev) = { Number = number; Prev = prev; Next = Ptr<Node>() }
```

`ptr.Value` is a `ref` to the item, to read or change in place, and no `unsafe` is needed. A
doubly linked list is then the usual code, cycles included:

<!-- sample: samples/Links.cs chain -->
```csharp
// The list itself: its two ends, and the arena its items live in.
public struct Chain
{
    public Arena Arena;
    public Ptr<Node> First;
    public Ptr<Node> Last;

    public void AddLast(int number)
    {
        Ptr<Node> node = Arena.New(new Node { Number = number, Prev = Last });
        if (Last.IsNull)
            First = node;
        else
            Last.Value.Next = node;
        Last = node;
    }

    // Takes the node out by joining its neighbours to each other.
    public void Remove(Ptr<Node> node)
    {
        ref Node n = ref node.Value;
        if (n.Prev.IsNull)
            First = n.Next;
        else
            n.Prev.Value.Next = n.Next;
        if (n.Next.IsNull)
            Last = n.Prev;
        else
            n.Next.Value.Prev = n.Prev;
        n.Prev = default;
        n.Next = default;
    }
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs chain -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The list itself: its two ends, and the arena its items live in.
[<Struct>]
type Chain =
    val mutable Arena: Arena
    val mutable First: Ptr<Node>
    val mutable Last: Ptr<Node>
    new(arena) = { Arena = arena; First = Ptr<Node>(); Last = Ptr<Node>() }

    member this.AddLast(number: int) =
        let node = this.Arena.New(Node(number, this.Last))
        if this.Last.IsNull then this.First <- node
        else this.Last.Value.Next <- node
        this.Last <- node

    // Takes the node out by joining its neighbours to each other.
    member this.Remove(node: Ptr<Node>) =
        let n = &node.Value
        if n.Prev.IsNull then this.First <- n.Next
        else n.Prev.Value.Next <- n.Next
        if n.Next.IsNull then this.Last <- n.Prev
        else n.Next.Value.Prev <- n.Prev
```

- **`default` is null.** `IsNull` tells you; `Value` on a null `Ptr` stops the program with
  `Ptr: Value of a null Ptr` instead of crashing it.
- **`==` compares the pointers,** so a walk round a ring can tell when it is back where it started.
- **Items live as long as the arena.** There is no freeing one item: removing a node from a list
  unlinks it, and its memory goes with the arena's.
- **The arena's rules apply.** Like a collection, a `Ptr` is valid until its arena is reset,
  destroyed or restored to before the item was made. Under `Arena.DebugChecks`, a `Ptr` used after
  that stops the program. A `ref` from `Value` kept in a local isn't checked, so take `Value` again
  after anything that frees memory.

## Key by an id, not by an object

`Dict` and `RefDict` keys must be unmanaged, so an object can't be a key there (.NET's
`Dictionary<TKey, TValue>` takes one, compared by reference unless its class overrides `Equals`).
Give the class an `int Id` and key by that: `RefDict<int, T>` to find the object from its id,
`Dict<int, TValue>` for data you keep about it.

<!-- sample: samples/Collections.cs refdict -->
```csharp
var byId = RefDict<int, string?>.Create(arena);
byId.Set(7, "seven");
byId.Set(3, Str.Format(arena, $"three is {3}"));
byId.Set(9, null);
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs refdict -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let byId = RefDict<int, string>.Create(arena)
byId.Set(7, "seven") |> ignore
byId.Set(3, arena.Sprintf "three is %d" 3) |> ignore
byId.Set(9, null) |> ignore
```

Hand out each id once and never reuse it. A map entry left behind for an object that is gone would
otherwise answer for the new object with the same id.

## Compare keys your way

`Dict` and `ArenaHashSet` compare keys as .NET's `Dictionary` and `HashSet` do, with
`EqualityComparer<T>.Default`: a type's own `Equals(T)` if it implements `IEquatable<T>` (every
primitive does, so `0.0` and `-0.0` are one key), an enum's value, and otherwise a struct field by
field, as .NET's `ValueType.Equals` does (a string field by its `Equals`, `0.0` equal to `-0.0`), or
by the struct's own `Equals(object)` and `GetHashCode` if it has them. None of it boxes, except one
case: a struct of yours that overrides `Equals(object)` without implementing `IEquatable<T>` gets a
real box of the other key on each comparison, which nothing frees outside an object scope.
Implement `IEquatable<T>` to avoid it.

For other rules, name a comparer: `Dict<TKey, TValue, TComparer>` and `ArenaHashSet<T, TComparer>` take an
unmanaged struct that implements `IEqualityComparer<T>`. It is kept with the collection, so it can
carry state, and its methods are called directly. `ByteEqualityComparer<T>` compares raw bytes:

<!-- sample: samples/Collections.cs modulo -->
```csharp
// A comparer with state: keys that leave the same remainder are one key.
public struct Modulo : IEqualityComparer<int>
{
    public int By;
    public bool Equals(int a, int b) => a % By == b % By;
    public int GetHashCode(int value) => value % By;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs modulo -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A comparer with state: keys that leave the same remainder are one key.
[<Struct>]
type Modulo =
    val By: int
    new(by) = { By = by }
    interface IEqualityComparer<int> with
        member m.Equals(a, b) = a % m.By = b % m.By
        member m.GetHashCode(value) = value % m.By
```

<!-- sample: samples/Collections.cs dict-comparer -->
```csharp
// As in .NET, 0.0 and -0.0 are one key; by raw bytes, they're two.
var byValue = Dict<double, int>.Create(more);
var byBytes =
    Dict<double, int, ByteEqualityComparer<double>>.Create(more);
byBytes.Set(0.0, 1);
byBytes.Set(-0.0, 2);
byValue.Set(0.0, 1);
byValue.Set(-0.0, 2);
Console.WriteLine($"By bytes: {byBytes.Count} keys; by value: {byValue.Count}");

var lastDigit =
    Dict<int, int, Modulo>.Create(more, comparer: new Modulo { By = 10 });
lastDigit.Set(13, 1);
lastDigit.Set(23, 2);  // the same key as 13
lastDigit.TryGet(3, out int atThree);
Console.WriteLine($"Modulo 10: {lastDigit.Count} key, [3] = {atThree}");
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs dict-comparer -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// As in .NET, 0.0 and -0.0 are one key; by raw bytes, they're two.
let byValue = Dict<float, int>.Create(more)
let byBytes = Dict<float, int, ByteEqualityComparer<float>>.Create(more)
byBytes.Set(0.0, 1) |> ignore
byBytes.Set(-0.0, 2) |> ignore
byValue.Set(0.0, 1) |> ignore
byValue.Set(-0.0, 2) |> ignore
printfn "By bytes: %d keys; by value: %d" byBytes.Count byValue.Count

let lastDigit = Dict<int, int, Modulo>.Create(more, comparer = Modulo(10))
lastDigit.Set(13, 1) |> ignore
lastDigit.Set(23, 2) |> ignore  // the same key as 13
let _, atThree = lastDigit.TryGet(3)
printfn "Modulo 10: %d key, [3] = %d" lastDigit.Count atThree
```

An `ArenaHashSet` is a `Dict` without values: `Add` returns false for an item that is already
there, and `UnionWith`, `IntersectWith` and `ExceptWith` work as on .NET's `HashSet`.

## Queues, stacks and priorities

`ArenaQueue<T>`, `ArenaStack<T>` and `ArenaPriorityQueue<TElement, TPriority>` have .NET's names,
but only the `Try` forms of the methods that take an item out: `TryDequeue`, `TryPop`, `TryPeek`.
An empty collection is an answer you check, not an exception. A queue reuses the memory of items
already dequeued, so one that is fed as fast as it is drained doesn't keep growing:

<!-- sample: samples/Collections.cs queue -->
```csharp
var queue = ArenaQueue<int>.Create(more);
for (int i = 1; i <= 40; i++)
    queue.Enqueue(i);
int expected = 1;
bool inOrder = true;
for (int i = 0; i < 30; i++)   // past half: the rest move to the front
{
    queue.TryDequeue(out int item);
    inOrder &= item == expected++;
}
for (int i = 41; i <= 50; i++)
    queue.Enqueue(i);
queue.TryPeek(out int front);
while (queue.TryDequeue(out int item))
    inOrder &= item == expected++;
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs queue -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let queue = ArenaQueue<int>.Create(more)
for i in 1 .. 40 do
    queue.Enqueue(i) |> ignore
let mutable expected = 1
let mutable inOrder = true
for _ in 1 .. 30 do   // past half: the rest move to the front
    let _, item = queue.TryDequeue()
    inOrder <- inOrder && item = expected
    expected <- expected + 1
for i in 41 .. 50 do
    queue.Enqueue(i) |> ignore
let _, front = queue.TryPeek()
let mutable item = 0
while queue.TryDequeue(&item) do
    inOrder <- inOrder && item = expected
    expected <- expected + 1
```

An `ArenaPriorityQueue` gives the smallest priority first, by its `IComparable<T>`, or by a comparer
struct named as a third type argument (`ArenaPriorityQueue<TElement, TPriority, TComparer>`).
Elements with equal priorities come out in no particular order.

## Sort and iterate

- `Sort()` on an `ArenaList`, a `RefList` or a span orders the items by their `IComparable<T>`, as
  `Comparer<T>.Default` does: numbers by value, strings by character code (capitals first).
- `Sort(comparer)` takes anything that implements `IComparer<T>`. Make it a struct and the sort is
  compiled for it, with a direct call to its `Compare`. A lambda (on a span) or the address of a
  static method (`list.Sort(&Compare)`) works too, at the cost of an indirect call per comparison.
- All of them are a heapsort: no extra memory, and not stable. On a sorted span, `BinarySearch`
  finds an item, or the bitwise complement of where it would go.
- `foreach` works on every arena collection but `ArenaList` and `ArenaPriorityQueue`. Maps and
  sets yield their items in the order .NET's `Dictionary` and `HashSet` do: the order they were
  added, except that an add after a `Remove` takes the removed item's place. Removing during the
  loop is safe; adding isn't (the entries may move to a bigger table). For an
  `ArenaList`, loop over `Count` with `Get`, or over `AsSpan()`.

<!-- sample: samples/Collections.cs descending -->
```csharp
// A comparer as a struct: Sort is compiled for it; Compare is a direct call.
public struct Descending : IComparer<int>
{
    public int Compare(int a, int b) => b.CompareTo(a);
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs descending -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A comparer as a struct: Sort is compiled for it; Compare is a direct call.
[<Struct>]
type Descending =
    interface IComparer<int> with
        member _.Compare(a, b) = b.CompareTo(a)
```

<!-- sample: samples/Collections.cs sort-comparers -->
```csharp
unsorted.Sort();                  // by int's IComparable<int>
Console.Write("Sort():     ");
PrintList(unsorted);
unsorted.Sort(new Descending());  // by a struct: an IComparer<int>
Console.Write("Descending: ");
PrintList(unsorted);

Span<int> span = values;          // spans sort in place too
span.Sort();
Console.WriteLine($"BinarySearch(19): {span.BinarySearch(19)}, "
    + $"(20) would go at {~span.BinarySearch(20)}");
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs sort-comparers -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
unsorted.Sort()                   // by int's IComparable<int>
printf "Sort():     "
printList unsorted
unsorted.Sort(Descending())       // by a struct: an IComparer<int>
printf "Descending: "
printList unsorted

// Spans sort in place too.
let search (values: int[]) =
    let span = Span<int>(values)
    span.Sort()
    printfn "BinarySearch(19): %d, (20) would go at %d"
        (span.BinarySearch(19)) (~~~(span.BinarySearch(20)))
search values
```

## Copy into another arena

`var b = a` doesn't copy. `Clone(target)` makes an independent copy, in the same arena or another one.
Use it to keep a result past the life of a scratch arena:

<!-- sample: samples/Collections.cs clone -->
```csharp
Arena keep = Arena.Create(4096);
StrDict<int> countsCopy = counts.Clone(keep); // keys are copied into keep too
ArenaList<int> snapshot = numbers.Clone(keep);
Dict<int, int> scoresCopy = scores.Clone(keep);
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs clone -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let keep = Arena.Create(4096un)
let countsCopy = counts.Clone(keep)   // keys are copied into keep too
let snapshot = numbers.Clone(keep)
let scoresCopy = scores.Clone(keep)
```

After this, the sample changes the originals, destroys their arena, and keeps using the clones. A
cloned `ArenaList` has just enough capacity for its items.

What a clone copies:

| Collection | Copied into the target arena | Shared with the original |
|---|---|---|
| `ArenaList`, `Dict` | the items, byte for byte | whatever a pointer inside an item points at |
| `StrDict` | the entries and the key strings | reference values |
| `RefList`, `RefDict` | the references | the objects themselves |

So a `RefList<string>` clone still points at the original strings. Copy them too, with
`Str.ToArenaString(target, s)`, if their arena goes away.

## Watch out for

- **Pointers into a list move.** `GetPtr` and `AsSpan` are invalidated when the list grows, by
  `RemoveAt`, and by resetting the arena.
- **Growth leaves old buffers behind.** A collection that grows extends its buffer in place while it is
  the arena's newest allocation; otherwise the old buffer stays until the arena is reset. A capacity
  passed to `Create` avoids that.
- **Don't grow an older collection inside a `Save`/`Restore` or a scope.** Its new buffer is freed by
  the `Restore` while the collection still points at it. `Arena.DebugChecks` catches that; see
  [Catch arena mistakes](catch-arena-mistakes.html).
- **To check a loop with `[NoAlloc]`, pass in a span.** Even `Get` and `AsSpan` on an
  existing `ArenaList<T>` can trigger ZERO027 through the list's debug checks. Get the span
  in the caller, then [pass it to the marked loop](check-a-method-never-allocates.html#arenas-scopes-and-collections).
  Keep the list intact until the loop returns.

See also: [Memory without a GC](../../concepts/memory.html), and the reference pages for
[`ArenaList`](../../reference/list.html), [`Dict`](../../reference/dict.html),
[`ArenaHashSet`](../../reference/hashset.html), [`ArenaQueue`, `ArenaStack` and `ArenaPriorityQueue`](../../reference/queue.html),
[`RefList`](../../reference/reflist.html), [`StrDict`](../../reference/strdict.html),
[`RefDict`](../../reference/refdict.html) and [`Pool`](../../reference/pool.html).
