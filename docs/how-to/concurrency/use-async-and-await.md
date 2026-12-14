---
title: Use async and await
index: 3
---

# Use async and await

In .NET, `await` hands the rest of a method to the thread pool, and a `Task` is finished by
whichever pool thread gets there. Zero mode has no thread pool. `lib/Tasks.cs` builds `Task`,
`Task<T>`, `ValueTask` and `async`/`await` on [fibers](use-fibers.html) instead: every async method
of a thread runs on that thread, taking turns where it waits. The code you write is the code you
would write for .NET. What changes is what runs where, and a few things .NET code leans on:

| .NET | Here |
|---|---|
| `await` continues on a thread pool thread | It continues on the same thread, on a fiber, after the methods ahead of it in line have waited |
| `Task.Run(work)` runs `work` on the pool | It runs `work` on a new fiber, on this thread. `Task.RunOnThread` uses another thread ([Run a blocking call](run-in-parallel.html#run-a-blocking-call-on-another-thread)) |
| `.Result` and `Wait()` can deadlock | They're safe: they park the fiber, or run the fibers until the task is done |
| `catch (OperationCanceledException)` | No `catch` outside `Catch.Run`: [await with `SuppressThrowing`](#cancel) and look at `IsCanceled` |
| `ContinueWith`, `SynchronizationContext` | Not there; `ConfigureAwait(bool)` changes nothing |
| `async` iterators (`yield return` in an `async` method) | Not there; `await foreach` over an `IAsyncEnumerable<T>` works |
| A timer fires on a pool thread while `Main` waits in `Console.ReadLine` | Timers fire only while the thread is in `Fiber.Run` or awaits ([Fire on a timer](#fire-on-a-timer)) |
| `System.Threading.Channels` | [Bounded and unbounded channels](#await-a-channel) on one scheduler |
| `TaskCompletionSource` completed from any thread | Only from its own thread; `ThreadCompletionSource` from any ([Complete a task from another thread](run-in-parallel.html#complete-a-task-from-another-thread)) |

All of it works where fibers do, so not on WebAssembly. `samples/Tasks.cs` runs every C# example
below, `samples/Timers.cs` the timers, and `samples/Fibers.fs` the F# ones.

## Write an async method

As in .NET, an async method
starts on its caller's stack and runs until it awaits something that isn't done yet. Then its state
machine is copied into a small box on the heap, about a hundred bytes, and the call returns, so the
caller goes on. In F#, `task { }` runs the same way on the same fibers: `let!` and `do!` take a
`Task`, a `ValueTask`, `Task.Yield()` or what `ConfigureAwait` returns, as they do in .NET
([F# async, tasks and agents](../fsharp/fsharp-async-and-agents.html)):

<!-- sample: samples/Tasks.cs order -->
```csharp
static async Task<int> Twice(string name, int value, int delay)
{
    s_log += name + "1 ";
    await Task.Delay(delay);
    s_log += name + "2 ";
    return value * 2;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs order -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let twice (name: string) value (delay: int) =
    task {
        steps <- steps + name + "1 "
        do! Task.Delay(delay)
        steps <- steps + name + "2 "
        return value * 2
    }
```

<!-- sample: samples/Tasks.cs await -->
```csharp
// Each call runs until its first await, then returns, and the
// caller goes on: a and b wait at the same time, on fibers.
Task<int> a = Twice("a", 1, 30), b = Twice("b", 2, 10);
s_log += "main ";
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs await -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Each call runs until its first wait, then returns, and the caller
// goes on: a and b wait at the same time, on fibers.
let a = twice "a" 1 30
let b = twice "b" 2 10
steps <- steps + "main "
```

When the awaited task completes, the box goes on a queue that one fiber per thread, the dispatcher,
works through: it runs each method on to its next await or its end. `Task.WhenAll` and
`Task.WhenAny` wait for several tasks at once:

<!-- sample: samples/Tasks.cs when-all -->
```csharp
// Three delays of 50 ms side by side take about 50 ms, not 150.
int[] all = await Task.WhenAll(
    Twice("x", 1, 50), Twice("y", 2, 50), Twice("z", 3, 50));
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs when-all -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Three delays of 50 ms side by side take about 50 ms, not 150.
let! (all: int[]) = Task.WhenAll(twice "x" 1 50, twice "y" 2 50, twice "z" 3 50)
```

`Main` can be `async`. Awaiting outside a fiber, as `Main` does, runs the fibers until the task is
done, so an async program needs no `Fiber.Run`. `samples/Tasks.cs` runs these examples and more.

- A method that finishes without waiting makes no box. Its `Task<T>` is the only allocation, and a
  `Task` that returns nothing is a shared, already completed one. A million calls waiting at once
  take about 250 MB, and no fiber each: `Task.Delay` has one timer fiber per thread for all of them.
- `Task.Run` runs its function on a new fiber, `Task.Yield` lets the other fibers run first, and
  `TaskCompletionSource` completes a task by hand.
- `Wait()` and `.Result` are safe here, unlike in .NET: in a fiber they park only that fiber, and
  outside one they run the fibers until the task is done. An async method may also block on a
  channel or call `Fiber.Sleep` after its first await. The dispatcher that runs into such a call
  keeps that method until it ends or awaits, and a new dispatcher (a new fiber) takes over the
  others.
- A method that blocks more than it awaits can have a fiber of its own instead, from its first wait
  to its end:

<div class="lang-text" data-lang="csharp">

<!-- sample: samples/Tasks.cs own-fiber -->
```csharp
// A fiber of its own from the first await to the end, for a method
// that mostly blocks.
[AsyncMethodBuilder(typeof(OwnFiberMethodBuilder<>))]
static async Task<int> Sleeper(int times)
{
    await Task.Yield();
    for (int i = 0; i < times; i++)
        Fiber.Sleep(1);
    return times;
}
```

</div>

<div class="lang-text" data-lang="fsharp">

This one is C# only: `[AsyncMethodBuilder]` chooses how a C# `async` method runs. An F# `task { }` that mostly blocks can run on a fiber of its own with `Fiber.Spawn`, and give its result through a `TaskCompletionSource`.

</div>

- `ValueTask` and `ValueTask<T>` work as in .NET, and so do `async ValueTask` methods: one that
  finishes without waiting allocates nothing at all. A timer's or a channel's `ValueTask` reuses
  its task, so, as in .NET, it can be awaited only once: awaiting it again after the timer or
  channel has reused it ends the program with a message. `AsTask()` or `Preserve()` gives
  something to keep. `IAsyncEnumerable<T>` works with `await foreach`, but there are no async
  iterators (`yield return` in an async method).
- A throw in an async method faults its task, and awaiting it, `Wait()` or `.Result` throws the
  exception again, as in .NET; see [Recover from errors](../errors/recover-from-errors.html#async-code).
  A faulted task that nothing awaited is reported on stderr when `Main` returns or `Environment.Exit` is called. There's no `ContinueWith` or `SynchronizationContext`. `ConfigureAwait(bool)` changes nothing, since there's no synchronization context to
  return to.
- Tasks are ordinary objects, and zero mode never frees them. An async method's box is made once
  and reused for every await in it, and timers and channels reuse their tasks. But `Task.Delay`
  and an async method that waits return a new `Task` each time, which stays allocated:

  | Each round of a loop | Bytes |
  |---|---|
  | `await Task.Yield()` | 0 |
  | `await timer.WaitForNextTickAsync(token)` | 0 |
  | `await channel.ReceiveAsync(token)`, `SendAsync`, `await foreach` | 0 |
  | `channel.Receive` and `Fiber.Sleep` in a fiber | 0 |
  | `await Task.Delay(1)` | 96 |
  | `await` an async method that waits | 120 |

  That's fine for a program that does its work and ends. A loop that never ends, on a
  microcontroller above all, should wait on a timer or a channel, or with the fibers' own calls,
  rather than `Task.Delay`.
- An async method keeps the allocator that made its box at the first incomplete await.
  Later steps allocate in the same arena, even on the dispatcher. The caller must keep the
  arena and its scope alive until the task and its awaiters have finished. A new fiber
  started with `Task.Run` has its own allocator.

## Keep a value across awaits

Two requests can take turns on the same thread and even the same dispatcher fiber.
A thread-static request ID set by one request would then appear in the other's log.
Use a single `System.Threading.AsyncLocal<int>` for the ID and read its `Value`
where you log. An unset value is `default(T)`.

An async method inherits the caller's values. Assignments in the method stay with
it across waits, including `ConfigureAwait(false)`. Even an assignment before the
first wait leaves the caller's value alone. For example, if the caller sets the ID
to 1 and starts two methods that set it to 2 and 3, each sees its own ID after
`await Task.Yield()`. The caller still sees 1.

This works for C# tasks and value tasks, F# `task` and `async`, and the current
cultures. `Task.Run` and `Fiber.Spawn` inherit the values at submission.
Work sent to another native thread with `Task.RunOnThread` needs explicit arguments.
Zero mode supports the parameterless constructor and `Value`. It has no value-change
callbacks or public `ExecutionContext` API.

The values share storage until a write needs a private copy. Objects stay shared,
so mutating a list is visible to everyone holding it. Keep both keys and values
alive until every operation that inherited them finishes. Clearing the caller's
value leaves a waiting child's copy intact. Arena allocators, scratch space and
heap guards keep their own lifetimes.

## Await a channel

Use a channel when a producer and a consumer run at different speeds. Import
`System.Threading.Channels` and choose how far the producer can get ahead.

| Factory | What happens when the consumer falls behind |
|---|---|
| `Channel.CreateBounded<int>(10)` | Ten items fit. The next `WriteAsync` waits for room. |
| `Channel.CreateBounded<int>(0)` | Each write waits for a reader, as in .NET 11. |
| `Channel.CreateUnbounded<int>()` | The buffer grows as needed. The writer never waits for room. |

`Writer.TryWrite` and `Reader.TryRead` return immediately. Both return false if the
operation cannot succeed now. `WaitToWriteAsync` and `WaitToReadAsync` signal when to
retry. Another caller can take the slot or item first.

Run both ends on one thread. An async wait uses a reusable task and costs no
fiber. A [fiber](use-fibers.html#pass-values-through-channels) can use the same
channel with `Writer.Write` and `Reader.Read(out item)`. Parked fibers have priority.
Those two blocking methods are specific to zero. The .NET build with
`ZeroDotnetTypes=Net` uses the BCL's own channels.

<!-- sample: samples/Tasks.cs channel-async -->
```csharp
// Sends 1..10 and closes; the reader's await foreach ends there.
static async Task Produce(Channel<int> channel)
{
    for (int i = 1; i <= 10; i++)
        await channel.Writer.WriteAsync(i);
    channel.Writer.Complete();
}

static async Task<int> Consume(Channel<int> channel)
{
    int sum = 0;
    await foreach (int value in channel.Reader.ReadAllAsync())
        sum += value;
    return sum;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs channel-async -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Sends 1..10 and closes; the reader's loop ends there.
let produce (channel: Channel<int>) =
    task {
        for i in 1 .. 10 do
            do! channel.Writer.WriteAsync(i)
        channel.Writer.Complete()
    }

let consume (channel: Channel<int>) =
    task {
        let mutable sum = 0
        let mutable more = true
        while more do
            let! waiting = channel.Reader.WaitToReadAsync()
            let mutable value = 0
            if waiting && channel.Reader.TryRead(&value) then sum <- sum + value
            else more <- waiting
        return sum
    }
```

`Writer.Complete()` stops new writes. `TryComplete()` returns false on a second call.
After the last item, `Reader.Completion` finishes, `ReadAllAsync` ends and
`WaitToReadAsync` returns false. A single `ReadAsync` past the end or a write after
completion fails with `ChannelClosedException`, including a pending operation.
Pass an exception to `Complete(error)` to propagate a producer failure to the
consumer after it drains the buffer. Channel options and drop modes are not
implemented.

## Guard state across an await

Fibers switch only where code waits, so code that doesn't wait needs no lock. Code that reads
something, awaits, and writes it back does: another async method can run during the await and its
update is lost. `SemaphoreSlim` (`lib/SemaphoreSlim.cs`) works as in .NET, and with a count of 1 it's
the lock for that:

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

A larger count limits how many run at once, for example how many connections are open. `WaitAsync`
costs no fiber, and waiters get in in the order they came. A timeout makes it return `false`, and a
canceled token cancels it. `Wait()` blocks a fiber instead. Releasing past the maximum ends the
program, as .NET's `SemaphoreFullException` would. A semaphore belongs to one thread, like the rest of
the tasks, so `Parallel.For`'s threads can't share one: they use `Interlocked`.

## Cancel

`CancellationTokenSource` and `CancellationToken` (`lib/Cancellation.cs`) work as in .NET: `Cancel`,
`CancelAfter`, `Register`, linked sources, and token overloads of `Task.Delay`, `Task.Run` and
`WaitAsync`. A canceled delay leaves the timer, so `Fiber.Run` doesn't wait for it.

A canceled task throws at its awaiter, as in .NET: an `OperationCanceledException` (a
`TaskCanceledException` if nothing threw one). Zero mode has no `catch` blocks, so outside a
[`Catch.Run`](../errors/recover-from-errors.html) that ends the program, and so do `.Result`, `Wait()` and
`ThrowIfCancellationRequested`. To carry on instead, await with .NET 8's `SuppressThrowing` and look
at `IsCanceled`:

<!-- sample: samples/Tasks.cs cancel -->
```csharp
// A delay of 10 s, canceled after 20 ms: SuppressThrowing makes the
// await return (a plain await would end the program).
using (var cts = new CancellationTokenSource(20))
{
    Task pause = Task.Delay(10_000, cts.Token);
    await pause.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    Console.WriteLine($"canceled: {pause.IsCanceled}");
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs cancel -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A delay of 10 s, canceled after 20 ms: SuppressThrowing makes the
// wait return (a plain one would end the program).
use cts = new CancellationTokenSource(20)
let pause = Task.Delay(10_000, cts.Token)
do! pause.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing)
printfn "canceled: %b" pause.IsCanceled
```

Or check the token between steps:

<!-- sample: samples/Tasks.cs cancel-loop -->
```csharp
// Works until canceled, checking the token between steps; returns how
// many steps it did.
static async Task<int> Work(CancellationToken token)
{
    int steps = 0;
    while (!token.IsCancellationRequested)
    {
        await Task.Delay(5);
        steps++;
    }
    return steps;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs cancel-loop -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Works until canceled, checking the token between steps; returns how many
// steps it did.
let work (token: CancellationToken) =
    task {
        let mutable count = 0
        while not token.IsCancellationRequested do
            do! Task.Delay(5)
            count <- count + 1
        return count
    }
```

Code ported from .NET that catches `OperationCanceledException` has to be changed to one of these,
or to `Catch.RunAsync` ([Recover from errors](../errors/recover-from-errors.html#async-code)).
`SuppressThrowing` works on a `Task`, not a `Task<T>` (there would be no result to return), as in
.NET: cast to `Task` first. Fibers' own waits take a token too: `Fiber.Sleep(ms, token)` and
`channel.Receive(out value, token)` return `false` if canceled.

## Fire on a timer

`System.Timers.Timer` (`lib/Timers.cs`) raises `Elapsed` every `Interval` milliseconds, as in .NET,
but on a fiber of its own rather than a thread pool thread. So a timer fires only while the thread
is in `Fiber.Run`, and `Run` returns once every timer has stopped and every other fiber has ended.
F# subscribes with `timer.Elapsed.Add(fun _ -> ...)`, as it does to any .NET event:

<!-- sample: samples/Timers.cs timer -->
```csharp
// Fires every 20 ms, on a fiber of its own, until its handler
// stops it. Fiber.Run returns once every timer has stopped.
var timer = new Timer(20);
int ticks = 0;
timer.Elapsed += (sender, e) =>
{
    Console.WriteLine($"tick {++ticks}");
    if (ticks == 5)
        timer.Stop();
};
timer.Start();
Fiber.Run();
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs timer -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Fires every 20 ms, on a fiber of its own, until its handler stops it.
// Fiber.Run returns once every timer has stopped.
let timer = new System.Timers.Timer(20.0)
let ticks = ref 0
timer.Elapsed.Add(fun _ ->
    ticks.Value <- ticks.Value + 1
    printfn "tick %d" ticks.Value
    if ticks.Value = 5 then timer.Stop())
timer.Start()
Fiber.Run()
```

`System.Threading.Timer` works the same way, with a callback, a due time and a period
(`Timeout.Infinite` for a timer that fires once, or `Change(Timeout.Infinite, Timeout.Infinite)` to
stop it).

`PeriodicTimer` has .NET's `WaitForNextTickAsync`, and also `WaitForNextTick()`, which blocks. In a
fiber it lets the other fibers run; outside one it sleeps the thread, so it needs no `Fiber.Run`.
The async one waits on `Task.Delay`'s timer, with no fiber of its own:

<!-- sample: samples/Tasks.cs periodic-async -->
```csharp
// Ticks every 10 ms without a fiber of its own; Dispose ends the loop.
using (var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10)))
{
    int ticks = 0;
    while (await timer.WaitForNextTickAsync())
        if (++ticks == 3)
            timer.Dispose();
    Console.WriteLine($"ticks: {ticks}");
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs periodic-async -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Ticks every 10 ms without a fiber of its own; Dispose ends the loop.
use timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10.0))
let mutable ticked = 0
let mutable running = true
while running do
    let! tick = timer.WaitForNextTickAsync()
    if tick then
        ticked <- ticked + 1
        if ticked = 3 then timer.Dispose()
    else running <- false
printfn "ticks: %d" ticked
```

A handler runs on the same thread as everything else, so it needs no locks, and two calls of one
timer's handlers never overlap. It can use `Console`, `Fiber.Sleep` and channels. `AutoReset = false`
makes a timer fire once: it is stopped before its handlers run, so a handler can start it again.
`Stop` ends the timer's fiber at once, even in the middle of a long interval.

Where it differs from .NET:

- Nothing fires outside `Fiber.Run`. A program that waits in `Console.ReadLine` while its timers
  fire, as .NET programs often do, has to call `Fiber.Run` instead. Reading input blocks every
  fiber, the timers' included. So that the .NET way doesn't go quietly wrong, `Main` returning
  while a timer is still running stops the program with a message saying to call `Fiber.Run`.
  `Environment.Exit` doesn't check.
- A handler that takes longer than the interval delays the next tick. The timer then fires once
  straight away and keeps its rhythm from there, rather than making up every tick it missed.
- Each timer reuses one `ElapsedEventArgs`, so a tick allocates nothing.
- `-=` removes the same delegate object that `+=` added: delegates here can't be combined, so the
  timer keeps a list.
- `StackSize` sets the size of the timer's fiber's stack (0, the default, is
  `Fiber.DefaultStackSize`). There's no `SynchronizingObject`, and `System.Threading.Timer` has
  .NET's `TimeSpan` overloads and `DisposeAsync` but no `Dispose(WaitHandle)` or `ActiveCount`.

## Use another clock

`TimeProvider` (`lib/TimeProvider.cs`) is .NET 8's way to give code its time from outside. Code that
waits with `Task.Delay(delay, timeProvider)`, `new CancellationTokenSource(delay, timeProvider)` or
`new PeriodicTimer(period, timeProvider)`, and measures with `GetTimestamp` and `GetElapsedTime`, runs on
the real clock when given `TimeProvider.System`. A test can give it a fake clock instead, whose time moves
only when the test says, so code that waits an hour is checked at once. `ManualTime` in
`samples/Timers.cs` is one, in some 80 lines, like .NET's `FakeTimeProvider`:

<div class="lang-text" data-lang="csharp">

<!-- sample: samples/Timers.cs fake-time -->
```csharp
var time = new ManualTime();
Task delay = Task.Delay(TimeSpan.FromHours(1), time);
time.Advance(TimeSpan.FromMinutes(59));
bool early = delay.IsCompleted;     // false
time.Advance(TimeSpan.FromMinutes(1));
bool done = delay.IsCompleted;      // true
```

</div>

<div class="lang-text" data-lang="fsharp">

`ManualTime` is a class of the C# sample (a `TimeProvider` whose clock moves only when told). F# can derive from `TimeProvider` the same way, and pass it to `Task.Delay` and the timers just as C# does.

</div>

A provider of your own overrides `GetTimestamp`, `TimestampFrequency`, `GetUtcNow` and `CreateTimer`.
The waits above then run on the timers it creates. The system's timers are `System.Threading.Timer`s,
which fire inside `Fiber.Run`. Driving a fake clock from a test fires the timers at once, so the
tasks they complete are done when `Advance` returns. The async methods waiting on them carry on at the
next `Fiber.Run`, or the next `await` outside a fiber.

Two things differ from .NET. There's no `LocalTimeZone` or `GetLocalNow`. And there's no
`Task.WaitAsync(timeout, timeProvider)` (only `WaitAsync(token)`). Use `Task.WhenAny` with `Task.Delay(timeout, timeProvider)` instead.
