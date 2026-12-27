---
title: Use the arena collections
index: 2
---

# Use the arena collections

The **arena collections** are Zero's own lists, dictionaries, sets and queues. Each one keeps its items
in an [arena](../../reference/glossary.html#arena), a block of memory that you create and later free in
one step. This page shows how to create one, put things in, find them, sort them and copy them.

Are you not sure that you need them? [Choose a collection](choose-a-collection.html) comes first. In
most programs, .NET's `List<T>` and `Dictionary` are enough.

## Create one and use it

Every arena collection has a method `Create` that takes an arena. Here a `Dict` keeps a score for each
player number:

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

`Set` adds the key, or changes its value if the key is there already. In F# it returns a `bool`, which
`ignore` throws away. More about that value [below](#check-whether-an-add-worked).

To read a value, use `TryGet`. It tells you whether the key was there, and gives you the value if it
was:

<!-- sample: samples/Collections.cs dict-lookup -->
```csharp
if (scores.TryGet(2, out int value))
    Console.WriteLine($"scores[2] = {value}");
if (scores.TryGet(-42, out value))
    Console.WriteLine($"scores[-42] = {value}");
if (!scores.TryGet(99, out value))
    Console.WriteLine("scores[99] not found");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="the lookups of the C# example"
let found, value = scores.TryGet(2)
if found then printfn "scores[2] = %d" value
```

The C# program prints:

```text
scores[2] = 250
scores[-42] = 999
scores[99] not found
```

## Free the items

The items stay in the arena until you empty it. If a function needs a collection only while it runs, let it
open a [scope](../../reference/glossary.html#scope) on the arena. When the scope closes, it frees everything
that was taken from the arena since it opened:

```csharp no-sample
static int CountDistinct(Arena work, ReadOnlySpan<int> ids)
{
    Arena.Scope scope;
    // SAFETY: seen isn't used after the block.
    unsafe { scope = work.OpenScope(); }
    using (scope)
    {
        var seen = ArenaHashSet<int>.Create(work);
        foreach (int id in ids)
            seen.Add(id);
        return seen.Count;
    }   // the set is freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "seen isn't used after the function returns">]
let countDistinct (work: Arena) (ids: int[]) =
    use _ = work.OpenScope()
    let seen = ArenaHashSet<int>.Create(work)
    for id in ids do
        seen.Add(id) |> ignore
    seen.Count   // the set is freed here
```

For the numbers 3, 1, 4 and 1 it returns 3. The caller makes the arena once and passes it in, and every call uses
the same memory again. Without the scope, each call would leave its set in the arena.

Calls that use the same arena must run one after another. Give each thread
[an arena of its own](../../guides/concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

To free everything in the arena at once, call `Reset()`, or `Destroy()` if you don't need the arena any more
([Work with an arena](../arenas/work-with-an-arena.html)).

## Copies share the same items

An arena collection is a small struct that holds one pointer to its data in the arena. Zero's pages call
such a struct a [handle](../../reference/glossary.html#handle). When you assign it to another variable or
pass it to a method, you copy the pointer and not the items. So both variables see the same list, as two
variables that refer to one `List<T>` do in .NET:

```csharp no-sample
var orders = ArenaList<int>.Create(arena);
var same = orders;
same.Add(5);
Console.WriteLine(orders.Count);   // 1
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let orders = ArenaList<int>.Create(arena)
let same = orders
same.Add(5) |> ignore
printfn "%d" orders.Count   // 1
```

To get a second list with items of its own, use [`Clone`](#copy-into-another-arena).

There is one more thing to know about this struct. A variable that you never gave a value from `Create`
holds no collection. Reading it works as if it were empty, and `Add` returns false. The property
`IsCreated` tells you whether there is a collection.

## Check whether an add worked

`Add` on a list, and `Set` on a dictionary, can need more memory from the arena. If the arena can't get
any, they return false and the collection stays as it was. On a desktop you will rarely see that. It
matters on a small machine, or when you gave the arena [a limit](../arenas/work-with-an-arena.html#limit-how-much-memory-an-arena-uses).

If you don't want to check every call, make the arena with `throwOnOutOfMemory: true`. Then an add that
fails throws an `OutOfMemoryException`:

```csharp no-sample
Arena arena = Arena.Create(4096, throwOnOutOfMemory: true);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let arena = Arena.Create(4096un, throwOnOutOfMemory = true)
```

A position that doesn't exist is a different kind of mistake. `Get` and `Set` on an `ArenaList` or a
`RefList` throw `ArgumentOutOfRangeException` for it. `RemoveAt` returns false.

## Loop over the items

`foreach` in C#, and `for ... in` in F#, work on every arena collection except `ArenaList` and
`ArenaPriorityQueue`. For an `ArenaList`, count from 0 and call `Get`:

```csharp no-sample
for (int i = 0; i < orders.Count; i++)
    Console.WriteLine(orders.Get(i));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
for i in 0 .. orders.Count - 1 do
    Console.WriteLine(orders.Get(i))
```

Dictionaries and sets give their items in the same order as .NET's `Dictionary` and `HashSet`: the order
in which you added them, except that an item you add after a `Remove` takes the place of the removed one.
You can remove items during the loop. Don't add any, because the items may then move to a bigger table.

## Sort

`Sort()` puts the items of an `ArenaList`, a `RefList` or a span in order: numbers by size, and strings
by the code of their characters, so capital letters come first. A
[span](../../reference/glossary.html#span) is a view of items that something else holds, for example an
array.

For another order, pass a comparer. Write it as a struct with a `Compare` method that says which of two
items comes first. This one puts the largest number first:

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

`unsorted` is a list that holds a few numbers, and `values` is an array with the same numbers:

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

<div class="lang-text" data-lang="csharp">

```text
Sort():     [3, 7, 7, 19, 42, 61, 88]
Descending: [88, 61, 42, 19, 7, 7, 3]
BinarySearch(19): 3, (20) would go at 4
```

</div>

<div class="lang-text" data-lang="fsharp">

```text
Sort():     3 7 19 25 42 
Descending: 42 25 19 7 3 
BinarySearch(19): 2, (20) would go at 3
```

</div>

`BinarySearch` finds an item quickly in a span that is sorted already. If the item isn't there, it
returns a negative number. Turn that around with `~` (`~~~` in F#), and you get the position where the
item would belong.

Why a struct for the comparer? The compiler then builds a version of the sort just for it, which calls
`Compare` directly. You can also pass a lambda to sort a span, or the address of a static method to sort
a list, `list.Sort(&Compare)`. Those are a little slower, because every comparison goes through a pointer
to the method.

Items that compare as equal can end up in any order. If you need them in their old order, compare a
second field too.

## Take items from a queue, a stack or a priority queue

`ArenaQueue<T>` gives items back in the order you added them, and `ArenaStack<T>` gives the last one
first. .NET's `Dequeue` and `Pop` throw an exception when there is nothing left. Here you use
`TryDequeue`, `TryPop` and `TryPeek` instead, which return false in that case. This makes the usual loop
short:

```csharp no-sample
var kitchen = ArenaQueue<int>.Create(arena);
kitchen.Enqueue(41);
kitchen.Enqueue(42);
while (kitchen.TryDequeue(out int ticket))
    Console.WriteLine($"Ticket {ticket}");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let kitchen = ArenaQueue<int>.Create(arena)
kitchen.Enqueue(41) |> ignore
kitchen.Enqueue(42) |> ignore
let mutable ticket = 0
while kitchen.TryDequeue(&ticket) do
    printfn "Ticket %d" ticket
```

It prints `Ticket 41` and then `Ticket 42`. A queue uses the memory of removed items again, so a queue
that you empty as fast as you fill it doesn't keep growing.

`ArenaPriorityQueue<TElement, TPriority>` gives back the item with the smallest priority first, whatever
the order you added them in:

<!-- sample: samples/Collections.cs priority-queue -->
```csharp
var tasks = ArenaPriorityQueue<char, int>.Create(more);
tasks.Enqueue('c', 3);
tasks.Enqueue('a', 1);
tasks.Enqueue('d', 4);
tasks.Enqueue('b', 2);
Console.Write("By priority:");
while (tasks.TryDequeue(out char task, out int priority))
    Console.Write($" {task}{priority}");
Console.WriteLine();
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs priority-queue -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let tasks = ArenaPriorityQueue<char, int>.Create(more)
tasks.Enqueue('c', 3) |> ignore
tasks.Enqueue('a', 1) |> ignore
tasks.Enqueue('d', 4) |> ignore
tasks.Enqueue('b', 2) |> ignore
printf "By priority:"
let mutable task = ' '
let mutable priority = 0
while tasks.TryDequeue(&task, &priority) do
    printf " %c%d" task priority
printfn ""
```

```text
By priority: a1 b2 c3 d4
```

Items with equal priorities come out in no particular order. For another order of priorities, such as
the largest first, name a comparer struct as a third type argument. With the struct from the last
section, that is `ArenaPriorityQueue<char, int, Descending>`.

## Combine two sets

`ArenaHashSet<T>` holds each item once. `Add` returns false for an item that is there already.
`UnionWith`, `IntersectWith` and `ExceptWith` work as on .NET's `HashSet`, and change the set you call
them on. The example makes copies first, so that `seen` stays as it is:

<!-- sample: samples/Collections.cs hashset -->
```csharp
var seen = ArenaHashSet<int>.Create(more);
int duplicates = 0;
foreach (int id in new[] { 3, 1, 4, 1, 5, 9, 2, 6, 5, 3, 5 })
{
    if (!seen.Add(id))
        duplicates++;
}
Console.WriteLine($"{seen.Count} distinct, {duplicates} duplicates");

var odds = ArenaHashSet<int>.Create(more);
for (int i = 1; i < 10; i += 2)
    odds.Add(i);
var both = seen.Clone(more);
both.IntersectWith(odds);      // in seen and odds: 1, 3, 5, 9
var evens = seen.Clone(more);
evens.ExceptWith(odds);        // in seen, not odds: 2, 4, 6
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs hashset -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let seen = ArenaHashSet<int>.Create(more)
let mutable duplicates = 0
for id in [| 3; 1; 4; 1; 5; 9; 2; 6; 5; 3; 5 |] do
    if not (seen.Add id) then
        duplicates <- duplicates + 1
printfn "%d distinct, %d duplicates" seen.Count duplicates

let odds = ArenaHashSet<int>.Create(more)
for i in 1 .. 2 .. 9 do
    odds.Add(i) |> ignore
let both = seen.Clone(more)
both.IntersectWith(odds) |> ignore    // in seen and odds: 1, 3, 5, 9
let evens = seen.Clone(more)
evens.ExceptWith(odds) |> ignore      // in seen, not odds: 2, 4, 6
```

```text
7 distinct, 4 duplicates
```

## Copy into another arena

`Clone` makes a copy with items of its own, in the arena you name. Use it when a list has to live longer
than the arena it was made in:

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

After this you can destroy the first arena, and the three copies still work.

A clone copies the items, but it doesn't follow references. What does that mean for your collection?

| Collection | In the copy | Still shared with the original |
|---|---|---|
| `ArenaList`, `Dict` | the numbers and structs | what a pointer inside a struct points to |
| `StrDict` | the numbers, structs and the text of the keys | values that are references |
| `RefList`, `RefDict` | the references | the objects or strings themselves |

So the clone of a `RefList<string>` refers to the same strings as before. If those strings are in an
arena that you are about to free, copy each one with `Str.ToArenaString(target, text)`
([Keep a string](../../guides/text/keep-a-string.html)).

## Use something other than a number as the key

The keys of `Dict` and `RefDict` must be unmanaged: a number, an enum, or a struct made only of such
types. What if you want to find something by its name, or by an object?

**For a text, use `StrDict`.** It compares the characters, and it copies every new key into its arena.
[Keep a string](../../guides/text/keep-a-string.html#keys-are-copied-values-arent) has an example.

**For an object, give its class a number.** Add an `int Id` to the class, and use that as the key. A
`RefDict` then finds the object, or here a string, from the number:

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

Never give the number of a removed object to a new one. An entry that you forgot to remove would then
answer for the wrong object.

.NET's own `Dictionary<TKey, TValue>` does accept an object as a key, and works in Zero too.

## Change how keys are compared

`Dict` and `ArenaHashSet` decide whether two keys are the same as .NET's `Dictionary` and `HashSet` do. A
number is compared by its value, and a struct field by field, or with its own `Equals` if it has one.

You can set another rule with a comparer struct, which has an `Equals` and a `GetHashCode` method. In the
next example, two numbers are the same key when they leave the same remainder. With `By = 10`, that means
they have the same last digit:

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

The comparer is the third type argument of `Dict`, and the second of `ArenaHashSet`. The library has one
ready, `ByteEqualityComparer<T>`, which compares the bytes in memory. That makes a difference for the
numbers `0.0` and `-0.0`, which are equal but have different bytes:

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

```text
By bytes: 2 keys; by value: 1
Modulo 10: 1 key, [3] = 2
```

In the last line, 13 and 23 are one key, so the second `Set` replaced the first value. Looking up 3 finds
it too.

**Give a struct key `IEquatable<T>`.** If your struct has its own `Equals(object)` but doesn't implement
`IEquatable<T>`, every comparison has to put the other key into a new object first (this is called
boxing). Nothing frees those objects, unless the code runs in a scope. Implement `IEquatable<T>`, and no
object is made.

## Mistakes to avoid

**Using a span or a pointer after the list has changed.** `AsSpan()` and `GetPtr()` give you direct access
to the items in memory. When the list grows, the items can move to another place, and the old span still
shows the old one. `RemoveAt` and freeing the arena make it wrong too. Take a new span after each change.

**Letting a list grow step by step in an arena.** When a list is full, it needs a bigger piece of memory.
If its items are the last thing in the arena, it can simply take more space behind them. If something
else comes after them, the items are copied to a new place, and the old place stays in use until you
reset the arena. When you know roughly how many items there will be, say so in `Create`:

```csharp no-sample
var orders = ArenaList<int>.Create(arena, 1000);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let orders = ArenaList<int>.Create(arena, 1000)
```

**Adding to an older list inside a scope of the same arena.** The scope frees everything the arena gave out
since the scope opened. If the list had to grow in that time, its items are now in freed memory. With
debug checks on, which a Debug build does for you on a desktop, the program stops when you use the list:
[A collection that grew inside a scope](../checks/catch-arena-mistakes.html#a-collection-that-grew-inside-a-scope).

**Marking a loop over an `ArenaList` with `[NoAlloc]`.** That attribute makes the build warn about any
allocation a method can reach, and even `Get` and `AsSpan` reach one, in the list's debug checks. Take the
span in the calling method and pass it to the marked one, as
[Use library calls in a method that never allocates](../checks/check-a-method-never-allocates.html#arenas-scopes-and-collections)
shows.

## How they work inside

`ArenaList<T>` and `Dict` read and write their items through a pointer into the arena, which is why the
items must be unmanaged. In a native Zero program, a reference to an object is just the address of that
object, because no garbage collector moves objects or keeps track of them. So `RefList` and `RefDict` can
keep each reference as a number, in an `ArenaList` or a `Dict` of their own.

All the sorts here are heapsorts. A heapsort needs no extra memory, but it doesn't keep the order of equal
items. .NET's `List<T>.Sort` in Zero uses the same method as on .NET, so there equal items come out in
.NET's order.

## See also

- [Remove items one by one](link-and-remove-items.html#remove-items-one-by-one): `Pool<T>` and `ArenaLinkedList<T>`.
- [Link items to each other](link-and-remove-items.html#link-items-to-each-other): linked lists and trees with `Ptr<T>`.
- [Query data without allocating](query-data.html): filter, group and add up what a collection holds.
- The reference pages: [`ArenaList`](../../reference/library/list.html), [`Dict`](../../reference/library/dict.html),
  [`ArenaHashSet`](../../reference/library/hashset.html),
  [`ArenaQueue`, `ArenaStack` and `ArenaPriorityQueue`](../../reference/library/queue.html),
  [`RefList`](../../reference/library/reflist.html), [`StrDict`](../../reference/library/strdict.html) and
  [`RefDict`](../../reference/library/refdict.html).
