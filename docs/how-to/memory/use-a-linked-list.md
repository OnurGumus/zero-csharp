---
title: Use a linked list
index: 157
---

# Use a linked list

In a `List<T>`, inserting or removing an item in the middle is slow, because all the items after it have to move. A
linked list doesn't have this problem. Each item knows its neighbours, so only those two change.

`ArenaLinkedList<T>` is a linked list for a zero program. Its members have the names of .NET's `LinkedList<T>`. The
items are unmanaged structs or numbers, and the memory comes from an
[arena](../../concepts/glossary.html#arena), a block of memory that is freed all at once.

## Add and remove

<!-- sample: samples/Links.cs linked-list -->
```csharp
var list = ArenaLinkedList<int>.Create(arena);
var two = list.AddLast(2);
list.AddFirst(1);
var four = list.AddAfter(two, 4);
list.AddBefore(four, 3);
list.AddLast(5);
list.Remove(two);
foreach (ref int item in list)
    item *= 10;                         // 10, 30, 40, 50
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs linked-list -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let list = ArenaLinkedList<int>.Create(arena)
let two = list.AddLast(2)
list.AddFirst(1) |> ignore
let four = list.AddAfter(two, 4)
list.AddBefore(four, 3) |> ignore
list.AddLast(5) |> ignore
list.Remove(two) |> ignore
let mutable node = list.First
while not node.IsNull do
    list[node].Value <- list[node].Value * 10   // 10, 30, 40, 50
    node <- list[node].Next
```

Each `Add` returns a *handle* to the new item. A handle is a small value that finds the item again. You give it to
`AddAfter`, `AddBefore` or `Remove` to say which place in the list you mean. These calls take the same time however long
the list is.

<div class="lang-text" data-lang="csharp">

`foreach` goes through the items in order. With `ref`, as here, you can change them.

</div>

<div class="lang-text" data-lang="fsharp">

The loop at the end goes from item to item and multiplies each one by 10. The next section explains how it works.

</div>

The list now contains 10, 30, 40 and 50.

## Go from item to item

The list stores each item in a *node*. A node has the item itself, `Value`, and the handles of its two neighbours,
`Next` and `Previous`. `list[handle]` gives you the node of a handle:

```text
   list.First                                        list.Last
       |                                                 |
       v                                                 v
  +----------+     +----------+     +----------+     +----------+
  | Value 10 |     | Value 30 |     | Value 40 |     | Value 50 |
  | Next ----+---> | Next ----+---> | Next ----+---> | Next     |--> null
  | Previous | <---+ Previous | <---+ Previous | <---+ Previous |
  +----------+     +----------+     +----------+     +----------+
       |
       +--> null
```

To go through the list yourself, start with `list.First` and follow `Next`. The last node has no next one, so its
`Next` is the null handle, and there the loop ends:

<!-- sample: samples/Links.cs linked-list-walk -->
```csharp
// Each node's Next is the handle of the one after it; the last
// node's Next is the null handle, which ends the walk.
int total = 0;
for (var node = list.First; !node.IsNull; node = list[node].Next)
    total += list[node].Value;          // 10 + 30 + 40 + 50
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs linked-list-walk -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Each node's Next is the handle of the one after it; the last node's
// Next is the null handle, which ends the walk.
let mutable total = 0
let mutable node = list.First
while not node.IsNull do
    total <- total + list[node].Value          // 10 + 30 + 40 + 50
    node <- list[node].Next
```

`total` is 130. To go backwards, start with `list.Last` and follow `Previous`.

## If you use a removed item

When an item is removed, its handle stops working. It doesn't matter if a new item has taken the same place in memory in
the meantime. `list.Contains(handle)` then returns `false`, and so does `list.Remove(handle)`. If you use `list[handle]`
without asking, the program stops with this message:

```text
Pool: the handle's item was removed or moved
```

(The message says `Pool` because the list stores its nodes in a [pool](remove-items-one-by-one.html).)

So take care when you remove items while you follow `Next`: read the `Next` of a node before you remove the node.

## See also

- [Remove items one by one](remove-items-one-by-one.html) explains handles in more detail. If you don't need an order, a
  `Pool<T>` is simpler.
- [Link items to each other](link-items-to-each-other.html) shows how to build a list or a tree of your own.
