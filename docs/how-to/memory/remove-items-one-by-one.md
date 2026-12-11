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

This example puts the pieces together: towns joined by roads, where a town can be removed and the
shortest way is found around it. What it shows about pools is that a road left pointing at a removed
town is harmless, because its handle is stale.

The map, with distances in km:

```text
             230          150          150
  harbor --------- mill -------- ford -------- lake
     |                \                        /
  260|                 +---------- 330 -------+
     |
   hill

  harbor to lake:  530 through ford;  560 once ford is removed
```

Building it and asking for the shortest way, before and after `ford` is removed:

<!-- sample: samples/Links.cs map-use -->
```csharp
Map map = Map.Create(arena);
Handle<Town> harbor = map.AddTown(1), mill = map.AddTown(2);
Handle<Town> ford = map.AddTown(3), hill = map.AddTown(4);
Handle<Town> lake = map.AddTown(5);
map.Join(harbor, mill, 230);
map.Join(mill, ford, 150);
map.Join(ford, lake, 150);
map.Join(mill, lake, 330);
map.Join(harbor, hill, 260);
int before = Distance(map, harbor, lake);   // 530, through ford
map.RemoveTown(ford);
int after = Distance(map, harbor, lake);    // 560, mill to lake
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs map-use -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let map = RoadMap(arena)
let harbor, mill = map.AddTown(1), map.AddTown(2)
let ford, hill = map.AddTown(3), map.AddTown(4)
let lake = map.AddTown(5)
map.Join(harbor, mill, 230)
map.Join(mill, ford, 150)
map.Join(ford, lake, 150)
map.Join(mill, lake, 330)
map.Join(harbor, hill, 260)
let before = distance map harbor lake   // 530, through ford
map.RemoveTown(ford)
let after = distance map harbor lake    // 560, mill to lake
```

### Towns and roads

Towns and roads live in two pools. A town has any number of roads, so it holds a handle to its first
road, and each road holds a handle to the next. Here are `mill`'s roads; every arrow is a handle:

```text
  Towns pool         Roads pool
  +-------------+    +------------+    +------------+    +------------+
  | mill        |    | To: lake   |    | To: ford   |    | To: harbor |
  | FirstRoad --+--> | 330 km     |    | 150 km     |    | 230 km     |
  +-------------+    | Next ------+--> | Next ------+--> | Next: null |
                     +------------+    +------------+    +------------+
```

<!-- sample: samples/Links.cs map -->
```csharp
// A map: towns joined by roads, in two pools. A town holds a handle to the
// first of its roads and each road one to the next, so a town has as many
// roads as it needs, and every link is a plain struct.
public struct Town
{
    public int Id;
    public Handle<Road> FirstRoad;
}

public struct Road
{
    public Handle<Town> To;
    public int Km;
    public Handle<Road> Next;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs map -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A map: towns joined by roads, in two pools. A town holds a handle to the
// first of its roads and each road one to the next, so a town has as many
// roads as it needs, and every link is a plain struct.
[<Struct>]
type Town =
    val mutable Id: int
    val mutable FirstRoad: Handle<Road>
    new(id) = { Id = id; FirstRoad = Handle<Road>() }

and [<Struct>] Road =
    val mutable To: Handle<Town>
    val mutable Km: int
    val mutable Next: Handle<Road>
    new(``to``, km, next) = { To = ``to``; Km = km; Next = next }
```

`Map` keeps the two pools. Adding a road puts it in front of its town's list:

<!-- sample: samples/Links.cs map-join -->
```csharp
public Pool<Town> Towns;
public Pool<Road> Roads;

public static Map Create(Arena arena) => new Map
{
    Towns = Pool<Town>.Create(arena),
    Roads = Pool<Road>.Create(arena),
};

public Handle<Town> AddTown(int id) => Towns.Add(new Town { Id = id });

// A road both ways.
public void Join(Handle<Town> a, Handle<Town> b, int km)
{
    OneWay(a, b, km);
    OneWay(b, a, km);
}

// The new road goes in front of the town's chain of roads.
void OneWay(Handle<Town> from, Handle<Town> to, int km)
{
    ref Town town = ref Towns[from];
    town.FirstRoad = Roads.Add(
        new Road { To = to, Km = km, Next = town.FirstRoad });
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs map-join -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
[<Struct>]
type RoadMap =
    val Towns: Pool<Town>
    val Roads: Pool<Road>
    new(arena: Arena) =
        { Towns = Pool<Town>.Create(arena); Roads = Pool<Road>.Create(arena) }

    member this.AddTown(id) = this.Towns.Add(Town(id))

    // The new road goes in front of the town's chain of roads.
    member this.OneWay(from: Handle<Town>, ``to``: Handle<Town>, km) =
        let town = &this.Towns[from]
        town.FirstRoad <- this.Roads.Add(Road(``to``, km, town.FirstRoad))

    // A road both ways.
    member this.Join(a, b, km) =
        this.OneWay(a, b, km)
        this.OneWay(b, a, km)
```

### Removing a town

`RemoveTown` walks the town's own roads, removes each, then removes the town:

<!-- sample: samples/Links.cs map-remove -->
```csharp
// The town and its own roads go. Roads to it from other towns stay,
// but their handle no longer finds it.
public void RemoveTown(Handle<Town> town)
{
    Handle<Road> road = Towns[town].FirstRoad;
    while (!road.IsNull)
    {
        Handle<Road> next = Roads[road].Next;
        Roads.Remove(road);
        road = next;
    }
    Towns.Remove(town);
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs map-remove -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The town and its own roads go. Roads to it from other towns stay,
// but their handle no longer finds it.
member this.RemoveTown(town: Handle<Town>) =
    let mutable road = this.Towns[town].FirstRoad
    while not road.IsNull do
        let next = this.Roads[road].Next
        this.Roads.Remove(road) |> ignore
        road <- next
    this.Towns.Remove(town) |> ignore
```

It doesn't touch the roads *to* the town from other towns. After `RemoveTown(ford)`, `mill` still
has its road to `ford`:

```text
  +-------------+    +------------+    +------------+    +------------+
  | mill        |    | To: lake   |    | To: ford   |    | To: harbor |
  | FirstRoad --+--> | 330 km     |    | 150 km     |    | 230 km     |
  +-------------+    | Next ------+--> | Next ------+--> | Next: null |
                     +------------+    +------------+    +------------+
                                             |
                                     a stale handle: ford was removed
```

That road is harmless. Its `To` is stale, so `Towns.Contains(road.To)` is false, even after a new
town takes `ford`'s slot. Code that follows roads checks that and skips the road.

### Finding the shortest way

`Distance` does that check. The rest is an ordinary shortest-path search (Dijkstra's, with a scan
instead of a priority queue), whose tables are [scratch memory](use-scratch-memory.html)
keyed by handle and gone when it returns. `Trip` is a struct carrying the map and both towns into
the scratch block:

<!-- sample: samples/Links.cs distance -->
```csharp
// The shortest way by road, in km, or -1 if there is none. The search's
// own tables are scratch memory, gone when it returns.
static int Distance(Map map, Handle<Town> from, Handle<Town> to)
{
    var trip = new Trip { Map = map, From = from, To = to };
    return Arena.Scratch(ref trip,
        static (scoped ScratchScope scratch, scoped ref Trip trip) =>
        {
            var best = scratch.Dict<Handle<Town>, int>();
            var done = scratch.HashSet<Handle<Town>>();
            best.Set(trip.From, 0);
            while (true)
            {
                // The nearest town not done yet (a scan, to keep it short).
                Handle<Town> here = default;
                int km = int.MaxValue;
                foreach (var entry in best)
                    if (!done.Contains(entry.Key) && entry.Value < km)
                    {
                        here = entry.Key;
                        km = entry.Value;
                    }
                if (here.IsNull)
                    return -1;
                if (here == trip.To)
                    return km;
                done.Add(here);

                Handle<Road> road = trip.Map.Towns[here].FirstRoad;
                for (; !road.IsNull; road = trip.Map.Roads[road].Next)
                {
                    Road r = trip.Map.Roads[road];
                    if (!trip.Map.Towns.Contains(r.To))
                        continue;           // a road to a removed town
                    int via = km + r.Km;
                    if (!best.TryGet(r.To, out int known) || via < known)
                        best.Set(r.To, via);
                }
            }
        });
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs distance -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The shortest way by road, in km, or -1 if there is none. The search's own
// tables are scratch memory, gone when it returns.
let shortest =
    ScratchFuncIn<Trip, int>(fun scratch trip ->
        let best = scratch.Dict<Handle<Town>, int>()
        let done' = scratch.HashSet<Handle<Town>>()
        best.Set(trip.From, 0) |> ignore
        let mutable result = -2
        while result = -2 do
            // The nearest town not done yet (a scan, to keep it short).
            let mutable here = Handle<Town>()
            let mutable km = Int32.MaxValue
            for entry in best do
                if not (done'.Contains entry.Key) && entry.Value < km then
                    here <- entry.Key
                    km <- entry.Value
            if here.IsNull then result <- -1
            elif here = trip.To then result <- km
            else
                done'.Add(here) |> ignore
                let mutable road = trip.Map.Towns[here].FirstRoad
                while not road.IsNull do
                    let r = trip.Map.Roads[road]
                    // A road to a removed town leads nowhere.
                    if trip.Map.Towns.Contains(r.To) then
                        let mutable known = 0
                        let found = best.TryGet(r.To, &known)
                        if not found || km + r.Km < known then
                            best.Set(r.To, km + r.Km) |> ignore
                    road <- r.Next
        result)

let distance (map: RoadMap) from ``to`` =
    Arena.Scratch(Trip(map, from, ``to``), shortest)
```

### Sweeping out dead roads

The roads left behind still take slots in the `Roads` pool. Where towns come and go often, sweep
them out now and then. A dead road is still in its town's list, so the sweep unlinks it before it
removes it; `link` is a `ref` to the handle that leads to the road, the town's `FirstRoad` or the
previous road's `Next`:

```text
  link refers to the Next that leads to the dead road:

  FirstRoad --> [ To: lake | Next ] --> [ To: ford | Next ] --> [ To: harbor ]
                             ^ link       (dead)

  link = Roads[road].Next makes the chain skip it, then Roads.Remove(road):

  FirstRoad --> [ To: lake | Next ] ------------------------> [ To: harbor ]
```

<div class="lang-text" data-lang="csharp">

<!-- sample: samples/Links.cs map-prune -->
```csharp
// Takes out the roads to removed towns, and returns how many. Each is
// unlinked from its town's chain first, so no chain leads to a road
// that is gone.
public int Prune()
{
    int pruned = 0;
    foreach (Handle<Town> town in Towns)
    {
        ref Handle<Road> link = ref Towns[town].FirstRoad;
        while (!link.IsNull)
        {
            Handle<Road> road = link;
            if (Towns.Contains(Roads[road].To))
            {
                link = ref Roads[road].Next;
                continue;
            }
            link = Roads[road].Next;    // the chain skips it now
            Roads.Remove(road);
            pruned++;
        }
    }
    return pruned;
}
```

</div>

<div class="lang-text" data-lang="fsharp">

This one has no F# version: it moves a `ref` along the chain (`link = ref Roads[road].Next`), and an F# byref can't be pointed elsewhere once made. In F#, walk the chain with the previous road's handle instead, and set its `Next` (or the town's `FirstRoad`) to skip the road.

</div>

Removing the road without unlinking it would leave the list leading to a removed road, and the next
walk along it would stop the program at `Roads[road]`. Since roads here go both ways, `RemoveTown`
could instead follow each of its roads to the other end and remove the road back, and no sweep
would be needed.

See also: [Choose a collection](choose-a-collection.html), and the [`Pool`](../../reference/pool.html)
reference.
