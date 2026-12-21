---
title: Link items to each other
index: 106
---

# Link items to each other

In a linked list, each item knows which item comes next. In a tree, each item knows its children. With
classes you write this without thinking about it, because a field can hold a reference to another object
of the same class. A struct can't do that: a struct is stored inside whatever holds it, so a struct that
contains itself would never end.

`Ptr<T>` solves this. It is a small value that points to a struct in an
[arena](../../concepts/glossary.html#arena), a block of memory that you free in one step. A struct can
have a `Ptr` to another struct of its own type as a field. This page builds a linked list with it, and
then shows the same idea for a tree.

Do you need structs at all? Classes that refer to each other work in Zero as in .NET. Use `Ptr<T>` when
you want the items in an arena of your own, for example on a small machine. If you often remove items and
want to use their memory again, use a [pool](remove-items-one-by-one.html) instead, because one item in an
arena can't be freed alone.

## Describe one item

Each item of the list holds a number, and points to the item before it and the item after it:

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

A `Ptr` that you haven't set points to nothing, like `null`. Its property `IsNull` is true. The first item
of the list has no item before it, so its `Prev` stays that way.

## Build the list

The list itself remembers its first and last item, and the arena in which it makes new ones:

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

Two calls here are new:

- `Arena.New(...)` copies the struct into the arena and returns a `Ptr` to the copy.
- `node.Value` is the item that a `Ptr` points to. You can read it and change it in place, so
  `Last.Value.Next = node` changes the item in the arena and not a copy of it. In `Remove`, `ref Node n`
  (`let n = &node.Value` in F#) gives that item a short name.

The rest is what you would write with classes. To remove an item, connect the item before it with the
item after it:

```text
before     1 <--> 2 <--> 3
remove 2   1 <---------> 3         the 2 stays in the arena, but nothing points to it
```

## Use it

Add a few numbers and take out the second item:

<!-- sample: samples/Links.cs use -->
```csharp
var chain = new Chain { Arena = arena };
for (int i = 1; i <= 5; i++)
    chain.AddLast(i);
chain.Remove(chain.First.Value.Next);   // takes out the 2
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs use -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let mutable chain = Chain(arena)
for i in 1 .. 4 do
    chain.AddLast(i)
chain.Remove(chain.First.Value.Next)
```

Here `arena` was made with `Arena.Create(4096)` (`4096un` in F#). To visit all items, start at `First` and
follow `Next` until there is none:

<!-- sample: samples/Links.cs walk -->
```csharp
// The numbers front to back, then back to front, as one number each.
static int Forward(Chain chain)
{
    int digits = 0;
    for (Ptr<Node> p = chain.First; !p.IsNull; p = p.Value.Next)
        digits = digits * 10 + p.Value.Number;
    return digits;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs walk -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let chainText =
    let mutable node = chain.First
    let mutable text = ""
    while not node.IsNull do
        text <- text + string node.Value.Number
        node <- node.Value.Next
    text
```

The C# list held 1 to 5, so the result is `1345`. The F# list held 1 to 4, and the text is `134`.

## Build a tree

A tree works the same way. Each item points to a left and a right child:

<!-- sample: samples/Links.cs tree -->
```csharp
public struct TreeNode
{
    public int Key;
    public Ptr<TreeNode> Left;
    public Ptr<TreeNode> Right;
}
```

This method puts a key in its place in a sorted tree. It goes left for a smaller key and right for a
larger one, until it finds an empty place:

<!-- sample: samples/Links.cs insert -->
```csharp
// Recursion works as it would with classes.
static Ptr<TreeNode> Insert(Arena arena, Ptr<TreeNode> node, int key)
{
    if (node.IsNull)
        return arena.New(new TreeNode { Key = key });
    ref TreeNode n = ref node.Value;
    if (key < n.Key)
        n.Left = Insert(arena, n.Left, key);
    else
        n.Right = Insert(arena, n.Right, key);
    return node;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs insert -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Recursion works as it would with classes.
let rec insert (arena: Arena) (node: Ptr<TreeNode>) (key: int) =
    if node.IsNull then arena.New(TreeNode(key))
    else
        let n = &node.Value
        if key < n.Key then n.Left <- insert arena n.Left key
        else n.Right <- insert arena n.Right key
        node
```

The method returns the item that belongs in the place it was given. That is why the caller stores the
result in `n.Left` or `n.Right`. Start with a `Ptr<TreeNode>` that points to nothing, and store the
result of each `Insert` in it.

## What to know about `Ptr`

**Check `IsNull` before you use `Value`.** If the `Ptr` points to nothing, the program stops with this
message:

```text
Ptr: Value of a null Ptr
```

**`==` compares where two `Ptr`s point**, not the contents of the items. You need that for a list whose last
item points back to the first: you have seen every item when you are back where you started.

**A removed item keeps its memory until the arena is freed.** Removing it from the list only disconnects it.

**A `Ptr` is good until its arena is reset or destroyed.** With debug checks on, which a Debug build does
for you on a desktop, using it after a reset stops the program with
`Arena.DebugChecks: Ptr used after its item was freed`. Without them, it reads whatever is there now.

**A `ref` that you keep isn't checked.** In `ref Node n = ref node.Value`, the check happens when you call
`Value`, and not when you use `n` later. After anything that frees memory, don't use `n` again.

## See also

- [Remove items one by one](remove-items-one-by-one.html): a pool, and a linked list that is ready to use.
- [Find a route on a changing map](road-map.html): a larger example, with towns and roads that come and go.
- [Catch arena mistakes](catch-arena-mistakes.html): what the debug checks find.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples are in `samples/Links.cs` and `samples/Collections.fs`. `Ptr<T>` is in `lib/Ptr.cs`.
