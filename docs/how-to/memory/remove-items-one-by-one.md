---
title: Remove items one by one
index: 5
---

# Remove items one by one

An arena frees its memory all at once. That fits items that live and die together, but not jobs
that finish, enemies in a game or towns taken off a map: items that come and go one at a time.
In .NET you would keep them in a `List<T>` or a `Dictionary<int, T>` and let the garbage collector
take the removed ones; here a `Pool<T>` reuses their memory, and `Handle<T>` keeps old references
from reaching the wrong item. Every member is in the [Pool reference](../../reference/pool.html).

## The problem with removing

In an arena, each removed item would keep its space until the whole arena goes, and a program that
runs for long fills the arena with dead items:

```text
  arena:  [ build ][ test ][ ship ][ docs ][ lint ][ ...      ]
            done     done            done     done
          the dead jobs keep their space; only new space is used
```

So you want to free one item and give its space to the next. But items point at each other, and
the space being reused doesn't tell those pointers. Here `ship` waits for `test`:

```text
                     memory at one address
                    +----------+
  ship waits for    |   test   |  <--  ship.WaitsFor
  test is removed   |  (free)  |  <--  ship.WaitsFor   still points here
  docs is added     |   docs   |  <--  ship.WaitsFor   now reads docs
                    +----------+
```

`ship` now waits for `docs`, and nothing says so: no crash, no error, just a wrong answer, found
much later and far away. Clearing every pointer to `test` when it goes would fix it, but nothing
knows where all the copies are.

## How a pool and handles help

A `Pool<T>` keeps items in slots. `Remove` frees a slot and the next `Add` reuses it, so memory
stays the size of the items alive at once. That solves the first problem.

For the second, a pool gives you a `Handle<T>` instead of a pointer. A handle names the slot *and*
a generation, a count the slot moves on with every `Add` and `Remove`. An old handle carries an
old count, so it stops matching the moment its item goes, wherever its copies are:

```text
                     slot 1             ship.WaitsFor   finds
                    +-----------------+
  ship waits for    |  test     gen 1 |   slot 1/gen 1   test
  test is removed   | (free)    gen 2 |   slot 1/gen 1   nothing, 1 != 2
  docs is added     |  docs     gen 3 |   slot 1/gen 1   nothing, 1 != 3
                    +-----------------+
```

Nothing has to find and clear the copies: they go stale by themselves. A handle also carries its
pool's id, since every pool has a slot 1 and a handle must not find an item in another pool:

```text
  Handle<Job>, 12 bytes
  +-----------+-----------+--------------+
  |  pool id  |   slot    |  generation  |
  +-----------+-----------+--------------+
    which pool   where to    which item in
                 look        that slot
```

Using a stale handle fails loudly, at the line that uses it, instead of reaching the wrong item:

- `pool[handle]` stops the program with `Pool: the handle's item was removed or moved`.
- `Contains(handle)` and `TryGet(handle, out item)` ask without stopping.

## In code

The examples store jobs:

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

`Add` returns a handle, `pool[handle]` is a `ref` to the item, and `Remove` frees its slot:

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

### Items that point at each other

A handle is a plain unmanaged struct, so items can hold handles to each other, as `Job`'s
`WaitsFor` does. Here is the story from the top of this section in code:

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

`test` was in slot 1 and `docs` took it over, but `ship`'s handle still has `test`'s
generation, so it finds nothing where a pointer would have found `docs`.

### Rules

- **A handle belongs to its pool.** A handle used with another pool is refused with
  `Pool: the handle is from another pool`.
- **Items don't move.** The pool grows by chunks and never copies items, so a `ref` from
  `pool[handle]` stays good while it grows. After a `Remove`, though, the next `Add` may reuse the
  slot: take the `ref` again rather than keep one across a `Remove`.
- **Freed with the arena,** like every collection: a pool and all its items go when the arena is
  reset, restored or destroyed.

Removing while walking is fine. `foreach` gives the handles, and may `Remove` any item, the current
one included; an item added during the walk may or may not be visited:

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

### Handing an item over

`Move` gives an item a new handle and makes every copy of the old one stale, while the item stays
where it is. Use it when one part of the program hands an item to another and must not touch it
after: any copy it kept is refused.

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

`MoveTo(other, ref handle)` does the same into another pool.

### Keep a result from scratch memory

A `ScratchPool<T>` from `scratch.Pool<T>()` ([scratch memory](use-scratch-memory.html)) holds items
found by handles, as a `Pool<T>` does, and goes away when the callback returns. Its `MoveTo` moves
an item into a pool of yours, which is how a result made there is kept:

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

## A linked list you can remove from

`ArenaLinkedList<T>` is a pool underneath, with .NET's names. Each `Add` returns the node's handle, so
`AddAfter`, `AddBefore` and `Remove` take O(1), and a removed node's handle is refused rather than
unlinking whatever took its slot. `list[node]` is the node: its `Value`, `Previous` and `Next`.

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

`foreach` is the easy way through, but you can follow the links yourself. `list.First` is the
first node's handle, and each node's `Next` is the handle of the one after it, which you look up
in the list again. `Previous` goes the other way:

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

The walk stops at the null handle after the last node:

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

A handle you walk with is checked like any other: if a node is removed while you hold its handle,
`list[node]` stops the program instead of following whatever took its slot.

## A larger example: a road map

[Find a route on a changing map](road-map.html) uses two pools to store towns and roads.
See how to remove a town and find a new route while roads still point to the old one.

See also: [Choose a collection](choose-a-collection.html), and the [`Pool`](../../reference/pool.html)
reference.
