---
title: Link items and remove them one by one
index: 3
---

# Link items and remove them one by one

Most lists only grow, or are emptied all at once. Some data doesn't work that way: enemies in a game die one by
one, orders are canceled, and a town on a map points at its neighbors. An arena can't free a single item, so the
library has types that use a removed item's place again.

| What your data does | Use |
|---|---|
| Items come and go one by one, and other data has to find them later | [`Pool<T>` and its handles](#remove-items-one-by-one) |
| Items stay in an order, and you insert and remove in the middle | [`ArenaLinkedList<T>`](#use-a-linked-list) |
| Your own structs point at each other, as in a tree, and are all freed together | [`Ptr<T>`](#link-items-to-each-other) |

If you only need to add items and look them up, a list or a dictionary is simpler:
[choose a collection](choose-a-collection.html) first.

<a id="the-problem-with-removing"></a>

## Remove items one by one

An [arena](../../reference/glossary.html#arena) frees all of its memory at once. That is right for items that
you no longer need at the same time, such as everything that belongs to one request. But some items come and
go one at a time: jobs that finish, or enemies in a game. If you keep those in an arena, the finished ones
take up space until you empty the whole arena.

`Pool<T>` solves this. It is a collection in which you can remove a single item, and the next item you add
takes its place. It also protects you from a typical mistake: using an item that was removed. This part shows
how to add, use and remove items, and how items can refer to each other.

### Add, use and remove

The items of a pool are structs. This one is a job, and each job can wait for another job:

<!-- sample: samples/Links.cs task -->
```csharp
// A task that waits for another: items in a pool point at each other with
// handles, which are plain structs too.
public struct Job
{
    public int Id;
    public Handle<Job> WaitsFor;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs task -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A task that waits for another: items in a pool point at each other with
// handles, which are plain structs too.
[<Struct>]
type Job =
    val mutable Id: int
    val mutable WaitsFor: Handle<Job>
    new(id, waitsFor) = { Id = id; WaitsFor = waitsFor }
    new(id) = Job(id, Handle<Job>())
```

The struct must be unmanaged. This means that its fields are numbers, `bool`s or other such structs, and not
strings or objects.

<!-- sample: samples/Links.cs pool-basics -->
```csharp
var jobs = Pool<Job>.Create(arena);
Handle<Job> build = jobs.Add(new Job { Id = 1 });
jobs[build].Id = 10;          // a ref: changes the job in place
jobs.Remove(build);           // its slot is free again
Handle<Job> lint = jobs.Add(new Job { Id = 5 });  // reuses it
bool found = jobs.Contains(build);    // false: build is stale
// jobs[build] here would stop the program.
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs pool-basics -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let jobs = Pool<Job>.Create(arena)
let build = jobs.Add(Job(1))
jobs[build].Id <- 10          // a ref: changes the job in place
jobs.Remove(build) |> ignore  // its slot is free again
let lint = jobs.Add(Job(5))   // reuses it
let found = jobs.Contains(build)  // false: build is stale
// jobs[build] here would stop the program.
```

- **`Pool<Job>.Create(arena)`** makes an empty pool. It takes its memory from the arena.
- **`Add`** puts an item into the pool and returns a `Handle<Job>`. You use the handle to find
  the item again.
- **`jobs[build]`** is the item itself and not a copy, so `jobs[build].Id = 10` changes the job in the pool.
- **`Remove`** takes the item out. Its place is free, and the next `Add` uses it. So a pool needs only as much
  memory as the largest number of items it had at one time.
- **`Contains`** says whether the item of a handle is still there.

<a id="how-a-pool-and-handles-help"></a>

### Why a handle and not a pointer

Suppose job `ship` waits for job `test`. Then `test` is removed, and a new job, `docs`, gets its place. If `ship`
remembered a pointer to `test`, that is, its address in memory, it would now find `docs` there:

```text
                     memory at one address
                    +----------+
  ship waits for    |   test   |  <--  ship.WaitsFor
  test is removed   |  (free)  |  <--  ship.WaitsFor   still points here
  docs is added     |   docs   |  <--  ship.WaitsFor   now reads docs
                    +----------+
```

The program would go on with the wrong job, and nothing would tell you.

A handle doesn't have this problem. Besides the place, it contains a number, called the *generation*. The
pool also has a generation for each place, and changes it at every `Add` and every `Remove`. The handle finds its
item only while the two numbers are the same:

```text
                     place 1            ship.WaitsFor   finds
                    +-----------------+
  ship waits for    |  test     gen 1 |   place 1/gen 1  test
  test is removed   | (free)    gen 2 |   place 1/gen 1  nothing, 1 != 2
  docs is added     |  docs     gen 3 |   place 1/gen 1  nothing, 1 != 3
                    +-----------------+
```

So when an item is removed, all handles to it stop working by themselves, wherever you stored them. We call such a
handle *stale*. Here are the same steps in code:

<!-- sample: samples/Links.cs pool -->
```csharp
var jobs = Pool<Job>.Create(arena);
Handle<Job> build = jobs.Add(new Job { Id = 1 });
Handle<Job> test = jobs.Add(new Job { Id = 2, WaitsFor = build });
Handle<Job> ship = jobs.Add(new Job { Id = 3, WaitsFor = test });
jobs.Remove(test);
Handle<Job> docs = jobs.Add(new Job { Id = 4 });  // test's old slot
// ship.WaitsFor is test's handle: it finds nothing, not docs.
bool waiting = jobs.Contains(jobs[ship].WaitsFor);   // false
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs pool -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let jobs = Pool<Job>.Create(arena)
let build = jobs.Add(Job(1))
let test = jobs.Add(Job(2, build))
let ship = jobs.Add(Job(3, test))
jobs.Remove(test) |> ignore
let docs = jobs.Add(Job(4))   // test's old slot
// ship's WaitsFor is test's handle: it finds nothing, not docs.
let waiting = jobs.Contains(jobs[ship].WaitsFor)   // false
```

A handle is a small struct of 12 bytes, so it can be a field of an item, as `WaitsFor` is. Besides the place and
the generation it contains the number of its pool. This way a handle can't find an item in a different pool:

```text
  Handle<Job>, 12 bytes
  +-----------+-----------+--------------+
  |  pool id  |   place   |  generation  |
  +-----------+-----------+--------------+
```

### Check a handle before you use it

If it is normal in your program that the item may be gone, ask first. `TryGet` returns `false` if the item was
removed. Otherwise it returns `true` and gives you a copy of the item:

```csharp no-sample
if (jobs.TryGet(jobs[ship].WaitsFor, out Job found))
    Console.WriteLine($"waits for job {found.Id}");
else
    Console.WriteLine("the job it waited for is gone");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let mutable found = Job()
if jobs.TryGet(jobs[ship].WaitsFor, &found) then
    printfn "waits for job %d" found.Id
else
    printfn "the job it waited for is gone"
```

After the code above, this prints `the job it waited for is gone`.

If you use `jobs[handle]` without asking and the handle is no good, the program stops at that line. This happens in
every build, Release included. The message says what was wrong:

| Message | Reason |
|---|---|
| `Pool: the handle's item was removed or moved` | the handle is stale |
| `Pool: the handle is from another pool` | the handle came from a different pool |
| `Pool: null handle` | the handle was never set. `handle.IsNull` tells you so |

### Remove items in a loop

A `foreach` over a pool gives you the handles. You may remove any item during the loop, also the current one. This
loop removes the odd numbers from a pool of `int`s:

<!-- sample: samples/Links.cs remove-while-walking -->
```csharp
foreach (Handle<int> number in numbers)
    if (numbers[number] % 2 == 1)
        numbers.Remove(number);      // allowed while walking
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs remove-while-walking -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
for number in numbers do
    if numbers[number] % 2 = 1 then
        numbers.Remove(number) |> ignore  // allowed while walking
```

If you add an item during the loop, the loop may or may not come to it.

### Keep a `ref` only for a short time

`ref Job job = ref jobs[handle]` gives you direct access to an item. It stays correct when the pool grows, because the
pool never moves its items. But after a `Remove`, the next `Add` may put a new item in the same place, and the `ref`
then refers to the new item. So after a `Remove`, get the `ref` again from the handle.

When the arena is reset or destroyed, the pool and all its items are gone, as with every collection in an arena.

<a id="handing-an-item-over"></a>

### Give an item a new handle

Sometimes one part of a program hands an item over to another part, and must not use it afterwards. `Move` helps with
that. It gives the item a new handle, and all old handles become stale. The item itself stays where it is:

<!-- sample: samples/Links.cs move -->
```csharp
Handle<Job> mine = jobs.Add(new Job { Id = 7 });
Handle<Job> copy = mine;
Handle<Job> theirs = jobs.Move(ref mine);
// mine is now null, and every copy of it is refused: only the new
// owner reaches the job.
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs move -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let mutable mine = jobs.Add(Job(7))
let copy = mine
let theirs = jobs.Move(&mine)
// mine is now null, and every copy of it is refused: only the new owner
// reaches the job.
```

If the first part kept a copy of the old handle and uses it by mistake, the program stops with
`the handle's item was removed or moved`.

`jobs.MoveTo(other, ref handle)` does the same, and also puts the item into another pool.

<a id="keep-a-result-from-scratch-memory"></a>

### Keep a result from scratch memory

[Scratch memory](../arenas/use-scratch-memory.html) is memory for one calculation. You get it inside a callback, and it is freed
when the callback returns. It has a pool too, `ScratchPool<T>`. Its `MoveTo` puts an item into a normal pool of yours, so
you can keep the result and let everything else go.

This example makes 20 jobs in scratch memory and keeps the one with the largest `Id`:

<!-- sample: samples/Links.cs scratch-pool -->
```csharp
// Work in a scratch pool, then move the one result to keep into a
// pool of yours; the rest goes with the scratch memory.
var results = Pool<Job>.Create(arena);
Handle<Job> best = Arena.Scratch(ref results,
    static (scoped ScratchScope scratch, scoped ref Pool<Job> keep) =>
    {
        ScratchPool<Job> tries = scratch.Pool<Job>();
        Handle<Job> top = default;
        for (int id = 1; id <= 20; id++)
        {
            Handle<Job> next = tries.Add(new Job { Id = id * 7 % 20 });
            if (top.IsNull || tries[next].Id > tries[top].Id)
                top = next;
        }
        return tries.MoveTo(keep, ref top);
    });
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs scratch-pool -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A job that waits for another: items in a pool point at each other with
// handles, which are plain structs too.
[<Struct>]
type Job =
    val mutable Id: int
    val mutable WaitsFor: Handle<Job>
    new(id) = { Id = id; WaitsFor = Unchecked.defaultof<Handle<Job>> }

// Work in a scratch pool, then move the one result to keep into a pool of
// yours; the rest goes with the scratch memory.
let bestJob =
    ScratchFuncIn<Pool<Job>, Handle<Job>>(fun scratch keep ->
        let tries = scratch.Pool<Job>()
        let mutable top = Unchecked.defaultof<Handle<Job>>
        for id in 1 .. 20 do
            let next = tries.Add(Job(id * 7 % 20))
            if top.IsNull || tries[next].Id > tries[top].Id then
                top <- next
        tries.MoveTo(keep, &top))

let jobs = Pool<Job>.Create(yours)
let best = Arena.Scratch(jobs, bestJob)
```

After this, `best` is a handle in your pool, and the job it finds has the `Id` 19.

<a id="a-linked-list-you-can-remove-from"></a>

## Use a linked list

In a `List<T>`, inserting or removing an item in the middle is slow, because all the items after it have to move. A
linked list doesn't have this problem. Each item knows its neighbours, so only those two change.

`ArenaLinkedList<T>` is a linked list for a zero program. Its members have the names of .NET's `LinkedList<T>`. The
items are unmanaged structs or numbers, and the memory comes from an
[arena](../../reference/glossary.html#arena), a block of memory that is freed all at once.

### Add and remove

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

### Go from item to item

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

### If you use a removed item

When an item is removed, its handle stops working. It doesn't matter if a new item has taken the same place in memory in
the meantime. `list.Contains(handle)` then returns `false`, and so does `list.Remove(handle)`. If you use `list[handle]`
without asking, the program stops with this message:

```text
Pool: the handle's item was removed or moved
```

(The message says `Pool` because the list stores its nodes in a [pool](#remove-items-one-by-one).)

So take care when you remove items while you follow `Next`: read the `Next` of a node before you remove the node.

## Link items to each other

In a linked list, each item knows which item comes next. In a tree, each item knows its children. With
classes you write this without thinking about it, because a field can hold a reference to another object
of the same class. A struct can't do that: a struct is stored inside whatever holds it, so a struct that
contains itself would never end.

`Ptr<T>` solves this. It is a small value that points to a struct in an
[arena](../../reference/glossary.html#arena), a block of memory that you free in one step. A struct can
have a `Ptr` to another struct of its own type as a field. This part builds a linked list with it, and
then shows the same idea for a tree.

Do you need structs at all? Classes that refer to each other work in Zero as in .NET. Use `Ptr<T>` when
you want the items in an arena of your own, for example on a small machine. If you often remove items and
want to use their memory again, use a [pool](#remove-items-one-by-one) instead, because one item in an
arena can't be freed alone.

### Describe one item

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

### Build the list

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

### Use it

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

### Build a tree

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

### What to know about `Ptr`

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

- [Find a route on a changing map](road-map.html): a larger example with two pools, one for towns and one for roads.
- [Choose a collection](choose-a-collection.html): the other collections.
- The [`Pool` reference](../../reference/library/pool.html) lists every member.
- [Catch arena mistakes](../checks/catch-arena-mistakes.html): what the debug checks find.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples are in `samples/Links.cs` and `samples/Collections.fs`. `Ptr<T>` is in `lib/Ptr.cs`.
