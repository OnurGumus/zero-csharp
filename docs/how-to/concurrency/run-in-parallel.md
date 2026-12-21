---
title: Choose threads, fibers or tasks
index: 1
---

# Choose threads, fibers or tasks

Two jobs each take a second. Can you finish both in one second?

- If each job is **waiting for a reply**, send both requests before
  waiting. One thread can handle both replies. [Async and await](use-async-and-await.html)
  and [fibers](use-fibers.html) let other work run during the wait.
- If each job **spends the whole second calculating**, taking turns on one
  processor still takes two seconds. Independent calculations can run at
  the same time on two processor cores.

This page splits a calculation across cores. In zero mode `Parallel.For`
starts system threads for the loop. Starting them costs time, so measure
a realistic amount of work before choosing it over a plain loop.

<a id="spread-a-loop"></a>

## Run a loop on every processor

Import `System.Threading.Tasks`, as in .NET. `Parallel.For` runs a loop's iterations on every
processor at once and returns when all of them are done:

<!-- sample: samples/Threads.cs parallel -->
```csharp
int[] values = new int[100];
ParallelLoopResult loop = Parallel.For(0, values.Length, i => values[i] = i);
int total = 0;
Parallel.ForEach(values, n => Interlocked.Add(ref total, n));
var options = new ParallelOptions { MaxDegreeOfParallelism = 1 };
Parallel.Invoke(options, () => total++, () => total += 2);
```

The first loop is safe because each worker writes to a different position.
The second loop has a trap. If two workers read a total of 10, one adds 3
and the other adds 5, they could write back 13 and 15. Neither is the
correct total of 18. `Interlocked.Add` makes each addition one indivisible
operation so both contributions count.

The sum of 0 through 99 is 4,950. The last two actions use one worker, so
their ordinary additions of 1 and 2 leave `total` at 4,953.
`loop.IsCompleted` is true.

```text
 Parallel.For(0, 100, ...) on four processors

 calling thread:  a chunk of i | the next chunk | ...
 worker 1:        a chunk of i | the next chunk | ...
 worker 2:        a chunk of i | the next chunk | ...
 worker 3:        a chunk of i | the next chunk | ...
                  every i done --> Parallel.For returns
```

- `For` takes an index range, `ForEach` a sequence and `Invoke` independent actions.
- The threads come from the system (pthreads on Linux, macOS and Android, Windows threads on
  Windows), and the calling thread works too. One `For` uses at most 64 threads, the calling
  thread included.
- Iterations are handed out in chunks from a shared counter, so a thread that finishes early
  takes more work. On an 8-core Mac, a loop of uneven iterations ran 6.5 times faster than a
  plain `for`.
- `MaxDegreeOfParallelism` caps the number of workers, including the calling thread. A limit of
  one is what lets the two actions of `Invoke` above update the same variable safely.
- `Parallel.ProcessorCount` is the number of processors, at least 1 and at most 64.

WebAssembly, DOS, UEFI and the microcontrollers have no threads: they run the same loop on one
thread and give the same answers. The Commodore 64 and the X16 have no `Parallel.For` at all
([Where it runs](#where-it-runs)).

### Pass state instead of capturing it

To avoid capturing a variable, give `For` the range, the state the iterations need, and a
`static` lambda that takes both:

<!-- sample: samples/Threads.cs parallel-for -->
```csharp
// Each iteration writes its own element, so no two threads touch the
// same memory. The lambda is static: what it needs comes as state.
var squares = new Squares { Results = TestData(static () => new long[2000]) };
Parallel.For(0, 2000, squares,
    static (s, i) => s.Results[i] = SlowSquare(i));
```

Afterwards `Results[i]` is `i * i` for every `i`. `Squares` is the sample's class holding the
array, `SlowSquare` computes a square the slow way, and `TestData` makes the array in an
[arena](../../concepts/glossary.html#arena) on the calling thread, which `Main` destroys after
all the loops return.

The state is passed in rather than captured, so the call allocates nothing beyond the lambda,
which the compiler creates once. Starting the threads doesn't allocate either: the job they
share lives on the caller's stack.

### Details of `ForEach` and cancellation

- `ForEach` indexes lists directly. For other sequences the same workers process the whole
  stream. One worker at a time advances the enumerator, taking up to 16 items before releasing
  it and running the body. The thread that advances the enumerator can change between batches.
- Pass a `ParallelOptions` with a `CancellationToken` to request cancellation. The loop joins
  its workers before reporting cancellation.
- There are no loop-state overloads, custom task schedulers or aggregate exceptions.

## Pick the tool

| The code | Use | Why |
|---|---|---|
| A loop over data, each step independent, CPU-bound | [`Parallel.For`](#spread-a-loop) | Runs on every processor and returns when all steps are done |
| A query over a large span or collection | [`AsParallel()`](#run-a-query-on-every-processor) | Cuts the data into one chunk per processor |
| Waits on I/O, timers or other code (sockets, `Task.Delay`, a channel) | [Fibers](use-fibers.html), or [`async`/`await`](use-async-and-await.html) on them | Thousands can wait at once on one thread: an async method costs about a hundred bytes while it waits, a fiber its stack |
| One slow call that blocks: a C library, a long computation | [`Task.RunOnThread`](#run-a-blocking-call-on-another-thread) | Keeps the fibers running while it works |
| A result that arrives on a thread you didn't start (a C library's callback) | [`ThreadCompletionSource`](#complete-a-task-from-another-thread) | The only task any thread may complete |
| Several things going on at once in a small program (blink an LED, read a button) | [Fibers](use-fibers.html) | They run everywhere but WebAssembly, the C64 and microcontrollers included |

Picking the wrong one either wastes the other processors or stops every fiber on the thread.

## Share a result

Iterations run at the same time, so they may only write memory that no other iteration
touches, as above, or go through `Interlocked`:

<!-- sample: samples/Threads.cs interlocked -->
```csharp
// A total that every iteration adds to needs Interlocked.
var counter = new Counter { Hits = TestData(static () => new int[1]) };
Parallel.For(0, 100000, counter,
    static (c, i) => Interlocked.Increment(ref c.Hits[0]));
```

`Hits[0]` ends at 100000. A plain `c.Hits[0]++` could lose increments when two threads add at
the same moment.

## Update a shared snapshot

Suppose two workers each add a tea order to the same immutable dictionary.
If both read a count of 3, each can build a new dictionary with 4 orders.
Saving both versions in turn still leaves you with 4. Use
`ImmutableInterlocked.AddOrUpdate(ref counts, "tea", 1, static (_, n) => n + 1)`
from `System.Collections.Immutable`. The second worker retries with the
first worker's result, bringing the count to 5. In F#, pass `&counts`
for a mutable binding and use `System.Func<string, int, int>(fun _ n -> n + 1)`
for the update.

Use `ImmutableInterlocked.Update` for a change to an immutable array or
a reference such as an immutable list. Returning the same snapshot leaves
the location alone. While workers are active, use atomic operations for
all accesses to that location. After `Parallel.For` returns you can read
the result directly.

Keep side effects such as printing a receipt outside the update function.
`Update` and `AddOrUpdate` can call it several times. A `GetOrAdd` factory
runs at most once per call, but another worker can win. Use the returned
value.

In zero mode, even an update that loses a race can allocate. Heap allocations
stay until exit. For a busy counter, prefer `Interlocked.Increment`.
Keep [shared collection storage](../memory/choose-a-collection.html) alive
until every reader has finished. A newer version can share nodes with an
older one. Never publish a snapshot from a worker's temporary scope or
arena that closes while another worker can still use it.

## Lock shared data

When iterations share more than a counter, `lock` lets one thread at a time into a block, as in
.NET. It works on any object through `Monitor`, and on C# 13's `System.Threading.Lock`, which
keeps its state in itself and costs less:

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

`Count` ends at 20000, and `Items` holds each multiple of 10 once.

- The thread that holds a lock may take it again, and must leave it as many times.
- `Monitor.TryEnter` and `Lock.TryEnter` take a timeout.
- A thread that finds the lock taken spins until it's free, so keep what's locked short.
- `Monitor.Wait` and `Pulse` aren't there.

Between [fibers](use-fibers.html), the holder is the fiber, and one that finds the lock taken
yields, so the others run. C# allows no `await` inside a `lock`. Two waits that could never end
stop the program with a message instead of hanging:

| The wait | Message |
|---|---|
| A fiber waits for a lock its thread took outside the fibers | `lock: a fiber waits for a lock its thread took outside the fibers, which can't run again until the fibers stop` |
| Code outside the fibers waits for a lock one of its fibers holds | `lock: code outside the fibers waits for a lock one of its thread's fibers holds, which can't run while it waits` |

<a id="what-isnt-thread-safe"></a>

## Don't share an arena or a collection between threads

An [arena](../../concepts/glossary.html#arena) is a block of memory that hands out pieces from
front to back and frees all of them at once. Arenas and the library's collections aren't
thread-safe. In .NET a race on a `List<T>` corrupts only that list. Here an `ArenaList` or a
`Dict` takes its memory from an arena that the rest of the program shares, so two threads
growing one at once lose items or receive the same memory twice, and nothing says so.

This loop adds to one list from every thread:

<!-- sample: samples/Guards.cs threads-list -->
```csharp
Arena.DebugChecks = true;
Arena shared = Arena.Create(4096, "shared");
ArenaList<int> results = ArenaList<int>.Create(shared);
Parallel.For(0, 1_000_000, results, static (list, i) => list.Add(i));
```

With `Arena.DebugChecks` on, the program stops almost at once:

```text
Arena "shared":
Arena.DebugChecks: an ArenaList was used by two threads at once. Give each thread its own, or take a lock around it.
```

- The same check catches an arena (`the arena was used by two threads at once`) and a `Dict`
  (`a Dict was used by two threads at once`). `StrBuilder` and the other collections aren't
  checked.
- It sees two operations that overlap in time. Handing a list from one thread to another, one
  after the other, is fine.
- Debug builds have debug checks on for the desktop targets
  ([Are they on already?](../memory/catch-arena-mistakes.html#are-they-on-already)).
- The build finds most of these before the program runs, as warning ZERO028
  ([An arena or list shared between threads](../errors/check-at-build-time.html#an-arena-or-list-shared-between-threads-zero028)).

Other things threads must not share, and what they may:

| Shared between threads | |
|---|---|
| Arenas, `ArenaList`, `Dict` and the library's other collections | No: one per thread, as below |
| `Console` output | Buffered: write results after the loop rather than from inside it |
| `SemaphoreSlim`, tasks, `TaskCompletionSource`, channels, fibers | No: they belong to one thread |
| Allocation with `new`, interface calls, `lock`, `Interlocked`, `Volatile` | Safe on any thread |
| Static constructors | Safe: the first thread to reach a type runs its static constructor, and the others wait for it to finish |

## Give each thread its own arena

A scope on the calling thread doesn't cover allocations on the workers.
For a short calculation that the SDK can check, open
[`Temporary.Open()`](../memory/temporary-scopes.html) inside the worker.

Here each worker runs a loop and writes a sum to a shared array. The
temporary checker can't verify the loop inside one scope. The sample
gives each part its own arena and frees it when the part finishes.
Each part adds 0 through 499, so every entry in `sums` should be 124,750.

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

Every part's sum comes out right, and `heapGrowth` is 0: the workers' arrays all went to their
own arenas. Each part writes only its own element of `Sums`, and the results are gathered
after the loop. (The `unsafe` blocks and `// SAFETY:` comments are explained in
[unsafe and SAFETY comments](../../concepts/glossary.html#unsafe-and-safety-comments).)

## Give each thread its own variable

A `[ThreadStatic]` field has one copy per thread, starting at its default value on each, as in
.NET:

<!-- sample: samples/Threads.cs thread-static -->
```csharp
// Each thread has its own copy of a [ThreadStatic] field, starting at the
// default value.
public static class PerThread
{
    [ThreadStatic] public static int Index;
    [ThreadStatic] public static string? Name;
}
```

<!-- sample: samples/Threads.cs thread-static-loop -->
```csharp
// Each iteration stores its index, works, and finds it unchanged: no
// other thread writes this thread's copy. A plain static would be
// overwritten by the other threads now and then.
var clobbered = TestData(static () => new Clobbered());
Parallel.For(0, 2000, clobbered, static (c, i) =>
{
    PerThread.Index = i;
    SlowSquare(i);
    if (PerThread.Index != i)
        Interlocked.Increment(ref c.Count);
});
```

`c.Count` stays 0.

- Each thread's copies are allocated the first time it touches the type's thread-static fields,
  from the system rather than from an arena (one reset would otherwise free them), and freed
  when the thread ends.
- A static constructor still runs once, on whichever thread gets there first. So an initializer
  on a `[ThreadStatic]` field sets only that thread's copy, as in .NET: set the value where each
  thread starts instead.

## Run a query on every processor

A query over a large span can also run on every processor, with `AsQuery().AsParallel()`, like
PLINQ's `AsParallel()`:

<!-- sample: samples/Queries.cs parallel -->
```csharp
// Each processor runs the query over a chunk of `many`; the chunks'
// sums are then added in order.
long threes = many.AsQuery().AsParallel()
                  .Where(static x => x % 3 == 0)
                  .Select(static x => (long)x * x)
                  .Sum();
```

It runs on `Parallel.For`'s threads, so the rules above apply to its lambdas.
[Use every processor](../memory/query-data.html#use-every-processor) has the rest: which
collections it takes, how big a chunk is, and when it pays off.

## Run a blocking call on another thread

`Task.Run` starts a fiber, which shares the thread with the others: a long computation or a slow
C call inside it stops every fiber until it returns. `Task.RunOnThread` runs the call on another
system thread instead, which is what .NET's `Task.Run` does, and gives you a task to await.
Meanwhile this thread's fibers and async methods carry on:

<!-- sample: samples/Tasks.cs run-on-thread -->
```csharp
// Busy for `ms` milliseconds without waiting: on a fiber this would
// stop every other fiber; on another thread it doesn't.
static int Spin(int ms)
{
    long end = Clock.Monotonic + ms * 1_000_000L;
    int turns = 0;
    while (Clock.Monotonic < end)
        turns++;
    return turns;
}

static async Task<int> SpinElsewhere()
{
    int turns = await Task.RunOnThread(() => Spin(50));
    return turns;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs run-on-thread -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Busy for ms milliseconds without waiting: on a fiber this would stop
// every other fiber; on another thread it doesn't.
let spin ms =
    let finish = Clock.Monotonic + int64 ms * 1_000_000L
    let mutable turns = 0
    while Clock.Monotonic < finish do
        turns <- turns + 1
    turns

let spinElsewhere () = task { return! Task.RunOnThread(fun () -> spin 50) }
```

```text
 this thread                              another thread
 SpinElsewhere: await RunOnThread ------> Spin(50) runs here
 other fibers and async methods run       ...
 SpinElsewhere carries on    <----------- returns turns
```

The call runs at the same time as your fibers, so the rules of `Parallel.For` apply to it, not
those of fibers. Keep the call self-contained: pass in what it needs and return a result.

- Touch nothing a fiber also uses, such as lists, dictionaries, static fields, tasks, channels
  or arenas. Use `Interlocked` for a shared counter.
- Locks become necessary again. C#'s `lock` works, between threads and between fibers, but
  `SemaphoreSlim` works within one thread only.
- Objects it makes with `new` are fine to return, and static constructors are safe on any
  thread.
- The threads come from a pool per calling thread. An idle worker takes the call. When every
  worker is busy, a new one starts, up to 64, and after that calls queue on the least busy
  worker.
- `Fiber.Run` doesn't return while calls are still running.
- A token is checked when the call is made; a running call can't be stopped.

## Complete a task from another thread

A task, a `TaskCompletionSource`, a channel and a fiber all belong to their thread, and nothing
there is locked (see [Use async and await](use-async-and-await.html)). Completing a plain
`TaskCompletionSource` from another thread, such as a C library's callback thread, would corrupt
its waiters, so it stops the program instead:

```text
TaskCompletionSource: completed from another thread than the one that made it; use ThreadCompletionSource (lib/ThreadCompletion.cs), which any thread may complete
```

`ThreadCompletionSource` is the one any thread may complete. Make it on the fibers' thread and
await its task there:

<!-- sample: samples/Tasks.cs thread-completion-await -->
```csharp
s_one = new ThreadCompletionSource<int>();
StartThread(0); // calls CompleteElsewhere there
int answer = await s_one.Task;
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs thread-completion-await -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let one = ThreadCompletionSource<int>()
Task.RunOnThread(fun () -> completeElsewhere one) |> ignore
let! answer = one.Task
```

and complete it anywhere:

<!-- sample: samples/Tasks.cs thread-completion -->
```csharp
// Runs on another thread: completes the source made on this one.
static void CompleteElsewhere()
{
    BusyFor(20);
    s_one!.SetResult(42);
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs thread-completion -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Runs on another thread: completes the source made on this one.
let completeElsewhere (source: ThreadCompletionSource<int>) =
    spin 20 |> ignore
    source.SetResult(42)
```

`answer` is 42; the F# program prints `from another thread: 42`. `StartThread` is the C#
sample's own helper that starts a system thread.

- Any thread can call `SetResult`, `SetCanceled` or their `Try` forms. Only the first call
  wins.
- The task completes, and its continuations run, on the thread that made the source. Even the
  sender sees the task as incomplete until then.
- A source that hasn't been completed keeps its thread's `Fiber.Run` waiting: that is what lets
  it wait for the other thread. So complete or cancel every source you make, or the program
  won't end.

## What .NET code becomes

| .NET | Here |
|---|---|
| `Task.Run(work)` | Runs `work` on a new **fiber**, on the same thread. For another thread, `Task.RunOnThread(work)`. |
| `new Thread(...)`, `ThreadPool.QueueUserWorkItem` | Not there. `Task.RunOnThread` for a call, `Parallel.For` for a loop. |
| `Parallel.For(0, n, i => results[i] = F(i))` | The same. The explicit-state overload also accepts a static lambda. |
| `Parallel.ForEach`, `Parallel.Invoke`, `ParallelOptions` | Supported for simple actions, with cancellation and a limit on the number of workers. |
| `AsParallel` over `IEnumerable` | Use [`AsParallel()`](../memory/query-data.html) over a span. |
| `Interlocked`, `Volatile` | The same. The full .NET 11 `Interlocked` (`And`, `Or`, `Read`, generic and reference `Exchange` and `CompareExchange`, every primitive type) comes with SDK 0.22.0; 0.21.0 has `Add`, `Increment`, `Decrement`, `Exchange` and `CompareExchange` on `int`, `long` and `nint`. |
| `lock`, `Monitor.Enter`/`TryEnter`, `System.Threading.Lock` | The same, between threads and between fibers. No `Monitor.Wait` or `Pulse`. |
| `SemaphoreSlim` | The same API, but for fibers and `async` methods on one thread: threads can't share one. |
| `System.Threading.Channels` | [Bounded and unbounded channels](use-async-and-await.html#await-a-channel) on one thread. |
| `[ThreadStatic]` | The same ([above](#give-each-thread-its-own-variable)). |
| An exception in an iteration becomes an `AggregateException` | It ends the program, whichever thread it's on. A [`Catch.Run`](../../concepts/glossary.html#catch.run) inside the iteration catches as usual. |

## Where it runs

| Target | `Parallel.For` and parallel queries | `Task.RunOnThread`, `ThreadCompletionSource` |
|---|---|---|
| Linux, macOS, Windows, Android, the iOS simulator | system threads, on every processor | another system thread |
| WebAssembly | the loop runs on one thread and gives the same answers | no: they need fibers, and on WebAssembly a task that isn't complete can't be waited for ([Limits](use-async-and-await.html#limits)) |
| DOS, microcontrollers | the loop runs on one thread and gives the same answers | the call runs at once, on the calling thread; the task completes at once |
| UEFI | one thread: a program runs on the one processor the firmware started it on, and `Parallel.ProcessorCount` is 1 | the call runs at once, on the calling thread; the task completes at once |
| Commodore 64, Commander X16 | `Parallel.For` isn't there; a parallel query runs in one piece on the calling thread | no threads |
| .NET (`ZeroTarget=dotnet`) | threads | threads |

- On the real Pico 2 board, the second core has an API of its own
  ([What works where](../../concepts/targets.html#what-works-where)).
- Debug checks see two threads only where there are threads.

## How it works

A `ThreadCompletionSource`'s result goes into the inbox of the thread that made the source.
During a burst of completions, `Fiber.Run` briefly checks that inbox before blocking. Otherwise
the first result in a batch wakes the thread through a pipe. The task then completes, and its
continuations run, on that thread.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `Parallel` is in `lib/Threads.cs`, `Task.RunOnThread` in `lib/ThreadTasks.cs`,
  `ThreadCompletionSource` in `lib/ThreadCompletion.cs`, `lock` and `Monitor` in
  `lib/Monitor.cs`, and parallel queries in `lib/SeqParallel.cs`.
- `samples/Threads.cs` runs the `Parallel`, lock, arena and `[ThreadStatic]` examples;
  `samples/Tasks.cs` and `samples/Fibers.fs` the `Task.RunOnThread` and
  `ThreadCompletionSource` ones. The shared-list mistake is the `threads-list` case of
  `samples/Guards.cs`.
