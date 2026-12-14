---
title: Choose threads, fibers or tasks
index: 1
---

# Choose threads, fibers or tasks

A .NET program hands work to the thread pool and stops thinking about it: `Task.Run`, `async` and
`await`, `Parallel.For`, timers, all on threads the runtime manages. Zero mode has no thread pool.
One system thread runs the program, and three different tools share out the rest:

- **Fibers** ([Run green threads](use-fibers.html)): many functions on one thread, taking turns
  where they wait. `Task`, `async`/`await`, timers, sockets and channels all run on them. They need
  no locks, but they use one processor.
- **`Parallel.For`** (`lib/Threads.cs`): a loop whose iterations run on every processor at once.
- **`Task.RunOnThread`** (`lib/ThreadTasks.cs`): one call on another system thread, with a task to
  await for its result.

Picking the wrong one either wastes the other processors or stops every fiber on the thread, so
start from what the code does.

## Pick the tool

| The code | Use | Why |
|---|---|---|
| A loop over data, each step independent, CPU-bound | [`Parallel.For`](#spread-a-loop) | Runs on every processor and returns when all steps are done |
| Waits on I/O, timers or other code (sockets, `Task.Delay`, a channel) | Fibers, or [`async`/`await`](use-async-and-await.html) on them | Thousands can wait at once on one thread, at a few hundred bytes each |
| One slow call that blocks: a C library, a long computation | [`Task.RunOnThread`](#run-a-blocking-call-on-another-thread) | Keeps the fibers running while it works |
| A result that arrives on a thread you didn't start (a C library's callback) | [`ThreadCompletionSource`](#complete-a-task-from-another-thread) | The only task any thread may complete |
| Several things going on at once in a small program (blink an LED, read a button) | [Fibers](use-fibers.html) | They run everywhere but WebAssembly, the C64 and microcontrollers included |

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
| `[ThreadStatic]` | The same ([below](#give-each-thread-its-own-variable)). |
| An exception in an iteration becomes an `AggregateException` | It ends the program, whichever thread it's on. A `Catch.Run` inside the iteration catches as usual. |

## Spread a loop

`Parallel.For` runs a loop's iterations on every processor at once and returns when all of them are
done. The threads come from the system (pthreads on Linux, macOS and Android, Windows threads on
Windows), and the calling thread works too. On WebAssembly, DOS and the microcontrollers, which have no
threads, the same call runs the loop on one thread and gives the same answers (on the C64 and the X16
it isn't there at all). So does UEFI: a program there runs on the one processor the firmware started it on, and
`Parallel.ProcessorCount` is 1. `samples/Threads.cs` runs every example below.

Import `System.Threading.Tasks`. Use `For` for an index range, `ForEach` for a
sequence and `Invoke` for independent actions. Set `MaxDegreeOfParallelism` to
cap the number of workers, including the calling thread. A limit of one lets
the two actions below update the same variable safely.

<!-- sample: samples/Threads.cs parallel -->
```csharp
int[] values = new int[100];
ParallelLoopResult loop = Parallel.For(0, values.Length, i => values[i] = i);
int total = 0;
Parallel.ForEach(values, n => Interlocked.Add(ref total, n));
var options = new ParallelOptions { MaxDegreeOfParallelism = 1 };
Parallel.Invoke(options, () => total++, () => total += 2);
```

`ForEach` indexes lists directly. For other sequences the same workers
process the whole stream. One worker at a time advances the enumerator,
taking up to 16 items before releasing it and running the body. The thread
that advances the enumerator can change between batches.
Pass a `ParallelOptions` with a `CancellationToken` to
request cancellation. The loop joins its workers before reporting cancellation.
There are no loop-state overloads, custom task schedulers or aggregate exceptions.

To avoid capturing a variable, give `For` the range, the state the iterations
need, and a `static` lambda that takes both.
The sample uses `TestData` to allocate shared objects in an arena on the calling thread.
`Main` destroys the arena after all the loops return.

<!-- sample: samples/Threads.cs parallel-for -->
```csharp
// Each iteration writes its own element, so no two threads touch the
// same memory. The lambda is static: what it needs comes as state.
var squares = new Squares { Results = TestData(static () => new long[2000]) };
Parallel.For(0, 2000, squares,
    static (s, i) => s.Results[i] = SlowSquare(i));
```

The state is passed in rather than captured, so the call allocates nothing beyond the lambda, which
the compiler creates once. Starting the threads doesn't allocate either: the job they share lives on
the caller's stack.

Iterations are handed out in chunks from a shared counter, so a thread that finishes early takes more
work. On an 8-core Mac, a loop of uneven iterations ran 6.5 times faster than a plain `for`.

## Share a result

Iterations run at the same time, so they may only write memory that no other iteration touches, as
above, or go through `Interlocked`:

<!-- sample: samples/Threads.cs interlocked -->
```csharp
// A total that every iteration adds to needs Interlocked.
var counter = new Counter { Hits = TestData(static () => new int[1]) };
Parallel.For(0, 100000, counter,
    static (c, i) => Interlocked.Increment(ref c.Hits[0]));
```

## Lock shared data

When iterations share more than a counter, `lock` lets one thread at a time into a block, as in
.NET. It works on any object through `Monitor` (`lib/Monitor.cs`), and on C# 13's
`System.Threading.Lock`, which keeps its state in itself and costs less:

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

The thread that holds a lock may take it again, and must leave it as many times. `Monitor.TryEnter`
and `Lock.TryEnter` take a timeout. A thread that finds the lock taken spins until it's free, so keep
what's locked short. `Monitor.Wait` and `Pulse` aren't there.

Between fibers, the holder is the fiber, and one that finds the lock taken yields, so the others run
(see [Run green threads](use-fibers.html)). C# allows no `await` inside a `lock`. Two waits that
could never end stop the program with a message instead of hanging: a fiber waiting for a lock its
thread took outside the fibers, and code outside the fibers waiting for a lock one of its fibers holds.

## Run a blocking call on another thread

`Task.Run` starts a fiber, which shares the thread with the others: a long computation or a slow C
call inside it stops every fiber until it returns. `Task.RunOnThread` (`lib/ThreadTasks.cs`) runs the
call on another system thread instead, which is what .NET's `Task.Run` does, and gives you a task to
await. Meanwhile this thread's fibers and async methods carry on:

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

The threads come from a pool per calling thread. An idle worker takes the call. When every worker
is busy, a new one starts, up to 64, and after that calls queue on the least busy worker. `Fiber.Run`
doesn't return while calls are still running. A token is checked when the call is made; a running
call can't be stopped.

The call runs at the same time as your fibers, so the rules of `Parallel.For` apply to it, not those
of fibers. Locks become necessary again: C#'s `lock` works (`lib/Monitor.cs`, between threads and
between fibers), but `SemaphoreSlim` works within one thread only. So keep the call self-contained: pass in what it needs, return a result, and touch
nothing a fiber also uses, such as lists, dictionaries, static fields, tasks, channels or arenas. Use
`Interlocked` for a shared counter. Objects it makes with `new` are fine to return, and static
constructors are safe on any thread.

Where there are no threads (DOS, UEFI, microcontrollers) the call runs at once, on the calling
thread.

## Complete a task from another thread

A task, a `TaskCompletionSource`, a channel and a fiber all belong to their thread, and nothing there
is locked (see [Use async and await](use-async-and-await.html)). Completing a plain `TaskCompletionSource` from another thread, such as a C library's
callback thread, would corrupt its waiters, so it stops the program with a message instead.
`ThreadCompletionSource` (`lib/ThreadCompletion.cs`) is the one any thread may complete. Make it on the fibers' thread and await its task there:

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

The result goes into the inbox of the thread that made the source. During a burst of completions,
`Fiber.Run` briefly checks that inbox before blocking. Otherwise the first result in a batch wakes
the thread through a pipe. The task completes and its continuations run on the original thread.
Even the sender sees the task as incomplete until then. Any thread can call `SetResult`,
`SetCanceled` or their `Try` forms. Only the first call wins.

A source that hasn't been completed keeps its thread's `Fiber.Run` waiting: that is what lets it
wait for the other thread. So complete or cancel every source you make, or the program won't end.
Where there are no threads (DOS, UEFI, microcontrollers), the task completes at once.

## Give each thread its own arena

Arenas and `lib/`'s collections aren't thread-safe. Split the work into one part per processor and
let each part create its own arena. `AllocateObjectsHere` applies only to the thread that opens it,
so each part's ordinary allocations go to its own arena too. While testing, `Arena.DebugChecks`
stops a program whose threads change one arena, `List` or `Dict` at the same moment (see
[Catch arena mistakes](../memory/catch-arena-mistakes.html)):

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

## Give each thread its own variable

A `[ThreadStatic]` field has one copy per thread, starting at its default value on each, as in .NET:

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

Each thread's copies are allocated the first time it touches the type's thread-static fields, from
the system rather than from an arena (one reset would otherwise free them), and freed when the thread
ends. A static constructor still runs once, on whichever thread gets there first, so an initializer
on a `[ThreadStatic]` field sets only that thread's copy, as in .NET: set the value where each thread
starts instead.

## What isn't thread-safe

- **Arenas and collections**: one per thread, as above.
- **Output**: `Console` buffers, so write results after the loop rather than from inside it.

A query over a large span can also run on every processor with `AsParallel()` (see
[Query data](../memory/query-data.html)).

Allocation with `new`, interface calls, `lock`, `Interlocked`, `Volatile` and static constructors are safe
on any thread: the first thread to reach a type runs its static constructor, and the others wait for
it to finish.
