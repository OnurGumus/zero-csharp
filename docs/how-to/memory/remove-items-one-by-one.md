---
title: Remove items one by one
index: 18
---

# Remove items one by one

An [arena](../../concepts/glossary.html#arena) frees all of its memory at once. That is right for items that
you no longer need at the same time, such as everything that belongs to one request. But some items come and
go one at a time: jobs that finish, or enemies in a game. If you keep those in an arena, the finished ones
take up space until you empty the whole arena.

`Pool<T>` solves this. It is a collection in which you can remove a single item, and the next item you add
takes its place. It also protects you from a typical mistake: using an item that was removed. This page shows
how to add, use and remove items, and how items can refer to each other.

## Add, use and remove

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

## Why a handle and not a pointer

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

## Check a handle before you use it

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

## Remove items in a loop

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

## Keep a `ref` only for a short time

`ref Job job = ref jobs[handle]` gives you direct access to an item. It stays correct when the pool grows, because the
pool never moves its items. But after a `Remove`, the next `Add` may put a new item in the same place, and the `ref`
then refers to the new item. So after a `Remove`, get the `ref` again from the handle.

When the arena is reset or destroyed, the pool and all its items are gone, as with every collection in an arena.

<a id="handing-an-item-over"></a>

## Give an item a new handle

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

## Keep a result from scratch memory

[Scratch memory](use-scratch-memory.html) is memory for one calculation. You get it inside a callback, and it is freed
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

<a id="the-problem-with-removing"></a>
<a id="how-a-pool-and-handles-help"></a>
<a id="a-linked-list-you-can-remove-from"></a>

## See also

- [Use a linked list](use-a-linked-list.html): a list from which you can remove an item in the middle, and which keeps
  its order.
- [Find a route on a changing map](road-map.html): a larger example with two pools, one for towns and one for roads.
- [Choose a collection](choose-a-collection.html): the other collections.
- The [`Pool` reference](../../reference/pool.html) lists every member.
