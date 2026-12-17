---
title: Find a route on a changing map
index: 10
---

# Find a route on a changing map

A town closes. Roads from other towns still point to it. How can a route planner
ignore those roads, even if another town takes the old one's place in memory?

This example uses [pools and handles](remove-items-one-by-one.html#how-a-pool-and-handles-help).
A handle identifies a particular use of a slot. The planner checks each destination's
handle before visiting it. Follow the complete examples in
[Links.cs](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Links.cs)
or [Collections.fs](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Collections.fs).

## Pick a route

The map, with distances in km:

```text
             230          150          150
  harbor --------- mill -------- ford -------- lake
     |                \                        /
  260|                 +---------- 330 -------+
     |
   hill
```

**Predict the detour.** How far is it from harbor to lake? Remove ford.
Which road replaces the two roads through ford, and how much farther is it?

<details class="lesson">
<summary>Check the distances</summary>

Going through ford takes 230 + 150 + 150 = 530 km. The direct road from mill
to lake makes it 230 + 330 = 560 km. The detour adds 30 km.

</details>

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

## Towns and roads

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

## Removing a town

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

## Finding the shortest way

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

## Sweeping out dead roads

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

## Check the result

In the [repository](../platforms/build-from-the-repository.html), run `./build.sh Links` and
`./run.sh Links`. Look for `PASS a map`. The sample checks both distances.
Try tracing the same search after removing mill instead of ford. Harbor can
still reach hill, but neither has a road to lake that avoids mill.
