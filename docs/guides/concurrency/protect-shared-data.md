---
title: Protect shared data
index: 9
---

# Protect shared data

Two parts of your program change the same value, and sometimes one of the changes is lost. This
page shows how that happens and which tool prevents it.

First find out who shares the data, because each case needs another tool:

| Who changes the data | What you need |
|---|---|
| Async methods or fibers on one thread, with no wait in the middle of the change | Nothing. They switch only where they wait. |
| Async methods on one thread, with an `await` in the middle of the change | [`SemaphoreSlim`](#guard-state-across-an-await) |
| Several threads, and the data is one number | [`Interlocked`](#share-a-result) |
| Several threads, and the data is one dictionary, queue or stack | [A concurrent collection](#use-a-concurrent-collection) |
| Several threads, and the data is anything else | [`lock`](#lock-shared-data) |
| Several threads that each need memory to work with | [An arena for each thread](#give-each-thread-its-own-arena) |

Your code runs on several threads only if you use [`Parallel.For`](use-threads.html#run-a-loop-on-every-processor),
`AsParallel()` or [`Task.RunOnThread`](use-threads.html#run-a-blocking-call-on-another-thread), or if a C library calls you on a
thread of its own. `async`, `await`, `Task.Run` and fibers all stay on one thread.

The best protection is not to share at all: give each thread its own place for its result, and
combine the results at the end. [Run a loop on every
processor](use-threads.html#spread-a-loop) shows that.

<a id="guard-state-across-an-await"></a>

## Protect a value while you await

Async methods on one thread switch at an `await`. So the danger is code that reads a value, awaits
something, and then writes the value back. Another method can run during the wait. Here is the
mistake:

```csharp no-sample
static int s_total;

static async Task AddOne()
{
    int seen = s_total;
    await Task.Yield();     // the other calls run here
    s_total = seen + 1;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let mutable shared = 0

let addOne () =
    task {
        let seen = shared
        do! Task.Yield()     // the other calls run here
        shared <- seen + 1
    }
```

If you start ten such calls and wait for all of them, the total is 1, not 10. All ten calls read 0
before the first one writes:

```text
 call 1   reads 0, waits                      writes 1
 call 2                   reads 0, waits                writes 1
 ...                                                              total: 1
```

A `SemaphoreSlim` with a count of 1 lets one call at a time into the code between `WaitAsync` and
`Release`:

<!-- sample: samples/Tasks.cs semaphore -->
```csharp
// Reads the total, waits, writes it back: without the gate, another
// call could run in the wait and its update would be lost.
static readonly SemaphoreSlim s_gate = new(1);
static int s_total;

static async Task AddOne()
{
    await s_gate.WaitAsync();
    try
    {
        int seen = s_total;
        await Task.Yield(); // others run here
        s_total = seen + 1;
    }
    finally
    {
        s_gate.Release();
    }
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs semaphore -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Reads the total, waits, writes it back: without the gate, another call
// could run in the wait and its update would be lost.
let gate = new SemaphoreSlim(1)
let mutable shared = 0

let addOne () =
    task {
        do! gate.WaitAsync()
        try
            let seen = shared
            do! Task.Yield() // others run here
            shared <- seen + 1
        finally
            gate.Release() |> ignore
    }
```

Now ten calls give 10. The calls get in one after the other, in the order in which they asked.

Each call allocates a task. Close `Temporary.Open()` before any `await`. The SDK also
refuses this shared semaphore inside a `Temporary.AsyncHandler`. If you need this
async API for repeated batches, keep the semaphore outside an
[object scope](async-memory.html#wait-inside-an-object-scope) and wait for **all**
the tasks in the batch before closing it. For a checked alternative with fibers,
[pass the total through a channel](#pass-the-total).

C# does not allow an `await` inside a `lock`. A semaphore can stay held across the wait.

- With a larger count, that many calls may be inside at once. For example, `new SemaphoreSlim(5)`
  can limit a program to five open connections.
- `WaitAsync` also takes a timeout. It then returns `false` if the time runs out. With a
  cancellation token, the wait [can be canceled](cancel-work-and-set-timeouts.html).
- In a [fiber](use-fibers.html), `Wait()` does the same without `await`. Only that fiber waits.
- If you release more often than the maximum that you gave to the constructor, the program ends.
  .NET throws a `SemaphoreFullException` there.
- A semaphore belongs to one thread. Threads can't share it, so don't use it in a `Parallel.For`.

<a id="pass-the-total"></a>

### Take turns updating a number in fibers

On one thread, two [fibers](use-fibers.html) can take turns without sharing a
variable. Put the total in a [channel](use-channels.html#pass-values-through-channels)
with room for one number. While one fiber has the number, the other waits for it.
Even if the first one pauses between reading and writing, the second can only read
the updated value.

This example needs a newer build than SDK 0.27.0. Import `System`. Each fiber
increments the total five times, so the function returns 10.

<!-- sample: sdk/test/fixtures/temporaryrounds/Program.cs counter -->
```csharp
static void AddFive(FiberChannel<int> total)
{
    for (int i = 0; i < 5; i++)
    {
        total.Receive(out int n);
        Fiber.Sleep(1);
        total.Send(n + 1);
    }
}

static int AddTen()
{
    using var scope = Temporary.Open();
    var total = new FiberChannel<int>(1);
    total.Send(0);
    var add = new Action<FiberChannel<int>>(AddFive);
    Fiber.Spawn(total, add);
    Fiber.Spawn(total, add);
    Fiber.Run();
    total.Receive(out int result);
    return result;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryrounds/Program.fs counter -->
```fsharp no-check reason="the temporary_rounds SDK test builds and runs it"
let addFive (total: FiberChannel<int>) =
    for _ in 1 .. 5 do
        let mutable n = 0
        total.Receive(&n) |> ignore
        Fiber.Sleep(1)
        total.Send(n + 1)

let addTen () =
    use scope = Temporary.Open()
    let total = FiberChannel<int>(1)
    total.Send(0)
    let add = Action<FiberChannel<int>>(addFive)
    Fiber.Spawn(total, add) |> ignore
    Fiber.Spawn(total, add) |> ignore
    Fiber.Run()
    let mutable result = 0
    total.Receive(&result) |> ignore
    result
```

The caller puts 0 in the channel and never closes it, so every receive succeeds.
Each worker must send the number back after taking it, or the other fiber can wait
forever.
Keep the two calls to `Fiber.Spawn` and the call to `Fiber.Run()` together. When
`Run()` returns, both workers are done, so the caller can take the last number
and the [temporary scope](../../memory/temporary/temporary-scopes.html) can free the channel
and the delegate.

<a id="share-a-result"></a>

## Count or add from several threads

Threads can run at the same moment, so even `count++` isn't safe. Two threads can read the same
value, and then one of the additions is lost. `Interlocked` reads, changes and writes the value as
one action.

For repeated runs, make the delegate once and pass the counter as a separate argument.
The four-argument overload of `Parallel.For` is specific to Zero. Import `System`,
`System.Threading` and `System.Threading.Tasks`.

<!-- sample: sdk/test/fixtures/temporaryrounds/Program.cs hits -->
```csharp
static readonly Action<int[], int> addHit =
    static (hits, _) => Interlocked.Increment(ref hits[0]);

static int CountHits(int[] hits)
{
    hits[0] = 0;
    Parallel.For(0, 100_000, hits, addHit);
    return hits[0];
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryrounds/Program.fs hits -->
```fsharp no-check reason="the temporary_rounds SDK test builds and runs it"
let addHit = Action<int[], int>(fun hits _ ->
    Interlocked.Increment(&hits[0]) |> ignore)

let countHits (hits: int[]) =
    hits[0] <- 0
    Parallel.For(0, 100_000, hits, addHit)
    hits[0]
```

Make a one-element array once, with `var hits = new int[1];` in C# or
`let hits = [| 0 |]` in F#. Pass it to each call. The function resets the counter
and returns 100000. A plain read followed by a write could lose some additions.

`Parallel.For` waits for every worker before returning. Reuse the array only after
that point. Give overlapping runs separate arrays. The delegate takes the array
as an argument, so you can use the same delegate for every call. Keep the
`Parallel.For` call outside `Temporary.Open()`. The SDK cannot verify it there.

`Interlocked` also has `Add`, `Decrement`, `Exchange` and `CompareExchange`, as in .NET.

<a id="update-a-shared-snapshot"></a>

## Replace a collection that several threads read

**This needs a newer build than SDK 0.27.0.**

An [immutable collection](../../memory/collections/choose-a-collection.html#keep-a-collection-that-nobody-can-change)
never changes, so any number of threads can read it. A change makes a new version, which you put into
the same variable. But two threads can start from the same version. Each adds its own order, and the
version that is stored last replaces the other one, with its order in it.

`ImmutableInterlocked` notices that. If another thread was faster, it makes the change again, on that
thread's version:

```csharp no-sample
var counts = ImmutableDictionary<string, int>.Empty;
Parallel.For(0, 1000, i =>
    ImmutableInterlocked.AddOrUpdate(
        ref counts, "tea", 1, static (_, n) => n + 1));
Console.WriteLine(counts["tea"]);     // 1000
```

The first number, 1, is stored if "tea" isn't there yet. The function gets the old count and returns
the new one. It can run several times for one change, so don't print or save anything in it.
`ImmutableInterlocked.Update` does the same for any change to an immutable collection. In F#, pass
`&counts` and write the function as `System.Func<string, int, int>(fun _ n -> n + 1)`.

Each version takes memory, also one that was thrown away, and zero mode frees none of it before the
program ends. So use this for data that changes now and then. For a counter, use `Interlocked`. Don't
make a new version inside a temporary scope or an arena that is freed while another thread can still
read it.

<a id="use-a-concurrent-collection"></a>

## Use a concurrent collection

**This needs a newer build than SDK 0.27.0.**

`ConcurrentDictionary`, `ConcurrentQueue`, `ConcurrentStack` and `ConcurrentBag` take care of the
locking themselves, and you use them as in .NET. [.NET's
documentation](https://learn.microsoft.com/en-us/dotnet/api/system.collections.concurrent) describes them, and [what is different
here](../../from-dotnet/what-works.html#same-types) is short.

Each call is safe, but two calls in a row aren't one change. To add or change an entry, use
`AddOrUpdate` and not a read followed by a write.

Two things need care, because nothing collects garbage:

- **Make the collection outside any arena or [temporary scope](../../memory/temporary/temporary-scopes.html).** It
  takes memory from the place where you made it. If that is an arena, several threads would use the
  arena at once, which isn't safe. For the same reason, don't add objects from a scope that closes
  while the collection is still in use.
- **A `foreach` first copies all the items**, and so do `Keys` and `Values`. If you run such a loop
  again and again, open an [object scope](../../memory/temporary/temporary-scopes.html#use-an-object-scope-instead)
  each time, around that one `foreach`, so that its copy is freed. Each thread needs [an arena of its
  own](#give-each-thread-its-own-arena) for it. Don't call `AddOrUpdate` or `GetOrAdd` with a lambda
  inside the scope: C# can keep the lambda for later calls, and the scope would free it.

<a id="lock-shared-data"></a>

## Lock data that several threads change

When a change has several steps, such as adding to a list and counting it, the threads must do it
one at a time. `lock` works as in .NET. This C# class holds what the threads share:

<!-- sample: samples/Threads.cs lock -->
```csharp
// A plain counter and an array filled in turn, shared by every thread of
// a Parallel.For: `lock` lets one thread at a time in.
public sealed class Shared
{
    public readonly object Gate = new();
    public readonly Lock Gate2 = new();
    public int Count;
    public int[] Items = new int[2000];
    public int Added;
}
```

In the loop, only one thread at a time is inside the braces after `lock`:

<!-- sample: samples/Threads.cs lock-loop -->
```csharp
Parallel.For(0, 20000, shared, static (s, i) =>
{
    lock (s.Gate)
    {
        s.Count++;
        if (i % 10 == 0)
            s.Items[s.Added++] = i;
    }
});
```

Afterwards `Count` is 20000, and `Items` holds each multiple of 10 once. Without the `lock`, two
threads could read the same `Added` and write to the same place.

<div class="lang-text" data-lang="fsharp">

F# has a function for it, `lock`, which takes the object and the code to run:

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let gate = obj ()
let items = ResizeArray<int>()
Parallel.For(0, 20_000, fun i ->
    if i % 10 = 0 then lock gate (fun () -> items.Add(i)))
|> ignore
printfn "%d" items.Count     // 2000
```

</div>

- **Keep the code inside a lock short.** A thread that finds the lock taken doesn't sleep. It
  tries again and again until the lock is free, and uses its processor for that.
- You can lock any object. `System.Threading.Lock` from C# 13 (`Gate2` in the class above) does
  the same and costs less.
- The thread that holds a lock may take it again. It has to leave it as many times.
- `Monitor.TryEnter` and `Lock.TryEnter` can give up after a timeout. `Monitor.Wait` and
  `Monitor.Pulse` are not there.

### Locks between fibers

Fibers can use `lock` too. A fiber needs it if it waits in the middle of a change. If the lock is
taken, the fiber lets the other fibers run and tries again. Two mistakes would make the program
wait for ever, so it stops with a message instead:

| What happened | Message |
|---|---|
| The main program took the lock and then started the fibers, and one of them wants the same lock | `lock: a fiber waits for a lock its thread took outside the fibers, which can't run again until the fibers stop` |
| A fiber holds the lock, and code outside the fibers wants it | `lock: code outside the fibers waits for a lock one of its thread's fibers holds, which can't run while it waits` |

The fix for both is to leave the lock before the other side needs it.

<a id="what-isnt-thread-safe"></a>
<a id="dont-share-an-arena-or-a-collection-between-threads"></a>

## Don't share an arena or a collection between threads

An [arena](../../reference/glossary.html#arena) is a block of memory that hands out pieces one
after the other and frees all of them at once. Collections such as `ArenaList` and `Dict` take
their memory from an arena. Neither arenas nor collections are made for several threads. If two
threads add to one list at the same time, items get lost. It can be worse than in .NET, because
the arena also serves other parts of your program, and two threads can receive the same piece of
memory.

A Release build doesn't notice this while it runs. So while you test, turn on `Arena.DebugChecks`.
This C# loop makes the mistake on purpose:

<!-- sample: samples/Guards.cs threads-list -->
```csharp
Arena.DebugChecks = true;
Arena shared = Arena.Create(4096, "shared");
ArenaList<int> results = ArenaList<int>.Create(shared);
Parallel.For(0, 1_000_000, results, static (list, i) => list.Add(i));
```

The program stops almost at once:

```text
Arena "shared":
Arena.DebugChecks: an ArenaList was used by two threads at once. Give each thread its own, or take a lock around it.
```

- For an arena the message says `the arena was used by two threads at once`, and for a `Dict` it
  says `a Dict was used by two threads at once`. `StrBuilder` and the other collections aren't
  checked.
- The check sees two uses that overlap in time. It is fine to fill a list on one thread and then
  hand it to another.
- In a Debug build on a desktop, these checks [are already
  on](../../memory/checks/catch-arena-mistakes.html#are-they-on-already).
- The build finds most of these mistakes before you run the program, and reports them as [warning
  ZERO028](../../errors/check-at-build-time.html#check-memory-shared-by-threads).

This is what threads may and may not share:

| | May threads share it? |
|---|---|
| Arenas, `ArenaList`, `Dict`, `List<T>` and the other ordinary collections | No. Give each thread its own, or use a `lock`. |
| `SemaphoreSlim`, tasks, `TaskCompletionSource`, channels, fibers | No. They belong to one thread. |
| `ConcurrentDictionary`, `ConcurrentQueue`, `ConcurrentStack`, `ConcurrentBag` | Yes, if they were made outside any arena or scope. |
| `Console` output | It is buffered. Print the results after the loop, not inside it. |
| Creating objects with `new`, calls through interfaces, `lock`, `Interlocked`, `Volatile` | Yes. |
| Static constructors | Yes. The first thread runs the constructor, and the others wait until it is done. |

<a id="give-each-thread-its-own-arena"></a>

## Give each thread its own arena

In zero mode nothing frees the objects that you create with `new`, unless they come from an arena.
So a loop that creates many objects needs an arena, and each thread needs its own. If you turn on
an arena on your main thread, it doesn't apply to the other threads.

If the work inside a step is simple enough for the SDK to check, open
[`Temporary.Open()`](../../memory/temporary/temporary-scopes.html) at the start of the step. It gives that step
temporary memory and frees it at the end.

If the check doesn't accept your code, create the arena yourself. This C# example makes one step
for each processor. Each step creates an arena, does its work, saves one number and frees the
arena:

<!-- sample: samples/Threads.cs arena-per-part -->
```csharp
// Arenas aren't thread-safe, so split the work into one part per
// processor and give each part an arena of its own. Inside it,
// AllocateObjectsHere sends that thread's ordinary allocations to the
// part's arena too: the setting belongs to the thread that makes it.
var sums = TestData(static () => new long[Parallel.ProcessorCount]);
var parts = new Parts { Count = sums.Length, PerPart = 500, Sums = sums };
Action<Parts, int> sumPart = static (p, part) =>
{
    Arena arena = Arena.Create(4096);
    Arena.ObjectScope objects;
    // SAFETY: nothing allocated in the part outlives it.
    unsafe { objects = arena.AllocateObjectsHere(); }
    using (objects)
    {
        long sum = 0;
        for (int i = 0; i < p.PerPart; i++)
        {
            int[] scratch = new int[8]; // goes into this part's arena
            scratch[i % 8] = i;
            sum += scratch[i % 8];
        }
        p.Sums[part] = sum;
    }
    unsafe { arena.Destroy(); } // SAFETY: see above.
};
long heapBefore = GC.GetTotalAllocatedBytes(); // after creating the lambda
Parallel.For(0, parts.Count, parts, sumPart);
long heapGrowth = GC.GetTotalAllocatedBytes() - heapBefore;
```

<div class="lang-text" data-lang="fsharp">

In F#, the work of one step can look like this. Only the sum leaves the scope:

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
[<Safety "only a number leaves the scope, and the arena ends last">]
let sumPart (perPart: int) =
    let mine = Arena.Create(4096un)
    let sum =
        arena mine {
            let mutable sum = 0L
            for i in 0 .. perPart - 1 do
                let scratch: int[] = Array.zeroCreate 8
                scratch[i % 8] <- i
                sum <- sum + int64 scratch[i % 8]
            return sum
        }   // the small arrays are freed here
    mine.Destroy()
    sum

let sums: int64[] = Array.zeroCreate Parallel.ProcessorCount
// Made once, used by every loop.
let addPart = Action<int>(fun part -> sums[part] <- sumPart 500)
Parallel.For(0, sums.Length, addPart) |> ignore
```

</div>

About the C# example: `Parts` is a struct with the three values that the steps need, and `TestData` is
a helper of this sample that creates the array `sums` on the main thread. In detail:

- `arena.AllocateObjectsHere()` sends every `new` on this thread to the arena, until the end of
  the `using` block. So `new int[8]` takes its memory from there.
- `arena.Destroy()` gives all of that memory back at once.
- Only `sum`, a plain number, leaves the step. It goes to that step's own place in `Sums`. An
  object must not leave, because its memory is freed.
- The two calls are in `unsafe` blocks because the compiler can't check this rule. The `//
  SAFETY:` comment says why it holds here ([unsafe and SAFETY
  comments](../../reference/glossary.html#unsafe-and-safety-comments)).

Each sum is 124,750, and `heapGrowth` is 0. That means that all the small arrays went to the
arenas, and none was left over.

### Tasks and fibers that wait need one too

Tasks and fibers share one thread, but they have the same problem if they **wait** while a scope is
open. During the wait another one runs. If it opens a scope on the same arena, the first scope to close
frees memory that the other still needs, and the program crashes. So:

- Let a function that opens a scope take the arena as a parameter. Then its caller decides who shares it.
- Calls that use the same arena must run one after another.
- Give each task or fiber that can wait inside a scope an arena of its own, as in
  [this example with fibers](use-fibers.html#free-what-a-fiber-makes) and
  [this one with tasks](async-memory.html#wait-inside-an-object-scope).

[`Temporary.Open()`](../../memory/temporary/temporary-scopes.html) doesn't have this problem, because each scope takes
an arena of its own from a pool.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `lock`, `Monitor` and `Lock` are in `lib/Monitor.cs`, and `SemaphoreSlim` is in
  `lib/SemaphoreSlim.cs`.
- `samples/Threads.cs` tests the locks and the arenas, `samples/Tasks.cs` and `samples/Fibers.fs`
  the semaphore. The shared list is the `threads-list` case of `samples/Guards.cs`.
- `sdk/test/run.sh temporary_rounds` checks the channel and parallel counters in both languages.
