---
title: Find a route on a changing map
index: 7
---

# Find a route on a changing map

This page builds a small route planner. It stores towns and roads, finds the shortest way between two towns, and still
works when a town is taken off the map. You can use the same structure for any data in which items refer to each other
and can be removed: rooms and doors in a game, or tasks that wait for other tasks.

It uses two collections of the type `Pool<T>`. A pool stores structs and lets you remove them one at a time. For each item
it gives you a *handle*, a small value that finds the item again. If the item was removed, its handle finds nothing, even
if a new item has taken its place. [Remove items one by one](link-and-remove-items.html#remove-items-one-by-one) introduces both.

## The map

These are the towns, with the distances in km:

```text
             230          150          150
  harbor --------- mill -------- ford -------- lake
     |                \                        /
  260|                 +---------- 330 -------+
     |
   hill
```

The shortest way from harbor to lake goes through mill and ford: 230 + 150 + 150 = 530 km. If ford is removed, the direct
road from mill to lake is left: 230 + 330 = 560 km.

This is what the finished code looks like when you use it:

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

(`arena` is an [arena](../../reference/glossary.html#arena), a block of memory from which the pools take their space. One
made with `Arena.Create(4096)` is enough.)

Now we write the parts: the towns and roads, `Join`, `RemoveTown` and `Distance`.

## Store towns and roads

A town can have any number of roads. A struct can't contain a list that grows, so we connect the roads to each other. The
town has the handle of its first road. Each road has the handle of the next road of the same town. The last one has a null
handle.

These are the roads of mill. Every arrow is a handle:

```text
  Towns pool         Roads pool
  +-------------+    +------------+    +------------+    +------------+
  | mill        |    | To: lake   |    | To: ford   |    | To: harbor |
  | FirstRoad --+--> | 330 km     |    | 150 km     |    | 230 km     |
  +-------------+    | Next ------+--> | Next ------+--> | Next: null |
                     +------------+    +------------+    +------------+
```

In code, these are two structs:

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

A third struct has the two pools, and the methods that add to them. `Join` makes two roads, one in each direction, so that
you can go both ways. `OneWay` puts the new road at the front of the town's roads. The road that was first until now becomes
its `Next`:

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

In `OneWay`, `ref Town town` in C# and `let town = &...` in F# refer to the town in the pool. Without that, `town` would be a
copy, and the new `FirstRoad` would be lost.

## Remove a town

`RemoveTown` goes through the town's own roads and removes each one. Then it removes the town:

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

The next road is read *before* the current one is removed. Afterwards its handle would no longer work.

There is something we didn't do. The other towns still have their roads to the removed town. After `RemoveTown(ford)`, mill
still has its road to ford:

```text
  +-------------+    +------------+    +------------+    +------------+
  | mill        |    | To: lake   |    | To: ford   |    | To: harbor |
  | FirstRoad --+--> | 330 km     |    | 150 km     |    | 230 km     |
  +-------------+    | Next ------+--> | Next ------+--> | Next: null |
                     +------------+    +------------+    +------------+
                                             |
                                     this handle finds nothing now
```

This does no harm. For such a road, `Towns.Contains(road.To)` is `false`, and it stays `false` even if a new town gets
ford's place. Whoever follows the roads has to ask this question first, and skip the road if the answer is no.

<a id="finding-the-shortest-way"></a>

## Find the shortest way

`Distance` uses a well-known method, Dijkstra's algorithm. It goes like this:

1. Remember for each town the shortest distance found so far. At the beginning only the start is known, with 0 km.
2. Take the nearest town that isn't done yet. No shorter way to it can turn up later, so it is done now.
3. Look at each of its roads. If the way through this town is shorter than what is known for the town at the other end,
   remember the new distance.
4. Repeat from 2, until the nearest town is the one we want.

The two tables for this, `best` and `done`, are needed only during the search. So they are in
[scratch memory](../arenas/use-scratch-memory.html), which is freed when the search returns. Scratch memory is used inside a lambda. The
lambda can't use the variables of the method around it, so they are passed in, together in one small struct, `Trip`:

<!-- sample: samples/Links.cs trip -->
```csharp
public struct Trip
{
    public Map Map;
    public Handle<Town> From;
    public Handle<Town> To;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Collections.fs trip -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
[<Struct>]
type Trip =
    val Map: RoadMap
    val From: Handle<Town>
    val To: Handle<Town>
    new(map, from, ``to``) = { Map = map; From = from; To = ``to`` }
```

This is the search. Look for the line with `Towns.Contains`, which skips the roads to removed towns:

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

To find the nearest town, this code looks through all known towns each time. That keeps the example short, and for a small map
it is fast enough. For a large map, use a priority queue.

<a id="sweeping-out-dead-roads"></a>

## Clean up roads that lead nowhere

The roads to removed towns do no harm, but they still take up places in the `Roads` pool. If towns come and go all the time,
remove such roads now and then.

You can't just remove the road from the pool, because the road before it would still have its handle, and the next search
would stop with an error there. First, the road before it has to get the handle of the road after it:

```text
  before:
  FirstRoad --> [ To: lake | Next ] --> [ To: ford | Next ] --> [ To: harbor ]
                             ^ link       (dead)

  after:
  FirstRoad --> [ To: lake | Next ] ------------------------> [ To: harbor ]
```

<div class="lang-text" data-lang="csharp">

In the code, `link` is a `ref` to the handle that leads to the current road. This is either the town's `FirstRoad` or the
`Next` of the road before. Writing to `link` changes that handle directly:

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

On our map this removes two roads after ford is gone: the one from mill and the one from lake.

</div>

<div class="lang-text" data-lang="fsharp">

In the code, `previous` is the handle of the last good road before the current one. If there is one, its `Next` is changed.
If there is none, the dead road was the town's first, so the town's `FirstRoad` is changed:

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let pruneRoads (map: RoadMap) =
    let mutable removed = 0
    for town in map.Towns do
        let mutable previous = Handle<Road>()       // null: no road yet
        let mutable road = map.Towns[town].FirstRoad
        while not road.IsNull do
            let next = map.Roads[road].Next
            if map.Towns.Contains(map.Roads[road].To) then
                previous <- road                    // a good road: keep it
            else
                if previous.IsNull then
                    map.Towns[town].FirstRoad <- next
                else
                    map.Roads[previous].Next <- next
                map.Roads.Remove(road) |> ignore
                removed <- removed + 1
            road <- next
    removed
```

On our map `pruneRoads map` removes two roads after ford is gone: the one from mill and the one from lake.

</div>

There is another way, because here all roads go in both directions. `RemoveTown` could follow each of its roads to the town at
the other end, and remove the road back at once. Then there would be nothing to clean up.

<a id="check-the-result"></a>

## The complete program

The code is part of two larger sample programs, [Links.cs](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Links.cs)
in C# and [Collections.fs](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Collections.fs) in F#. Each is one file,
so you can copy it into the `Program.cs` or `Program.fs` of a zero project and run it.

Something to try: remove mill in place of ford. There is then no way from harbor to lake, and `Distance` returns -1. The way
from harbor to hill is still 260 km.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

Run the C# sample with `./build.sh Links` and `./run.sh Links`. The line `PASS a map` says that the distances on this page are
right.
