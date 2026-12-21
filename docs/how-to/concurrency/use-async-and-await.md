---
title: Use async and await
index: 3
---

# Use async and await

A screen needs two replies before it can draw. One takes 30 milliseconds,
the other 10. If you wait for the first reply before sending the second
request, the waits add up to 40 milliseconds. Start both first and the
waits overlap. You can have both replies in roughly 30 milliseconds.

A **task** represents a result that might still be on its way. `await`
lets the current method pause until that result is ready. While it's
paused, other methods can run on the same thread. Zero mode uses
[fibers](use-fibers.html) to let them take turns.

We'll use timers in place of the two replies so you can see which method
runs next without setting up a server. Look for the shorter request
finishing first, even though we start it second.

Async code that waits runs wherever fibers do, so not on WebAssembly ([Limits](#limits)).

<a id="write-an-async-method"></a>

## Your first async method

The `1` in the log means a request started. The `2` means it finished.
Doubling the input gives each call a result you can recognize later.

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

`Main` calls it twice and then writes to the log itself. `Main` can be `async`
(`static async Task<int> Main(string[] args)`), and needs nothing else to run async code:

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

Then `await a + await b` gives 6, and the log reads `a1 b1 main b2 a2 `. The F# program
prints `a1 b1 main b2 a2 = 2 4`. Here is the order, as in .NET:

```text
time    Twice("a", 1, 30)      Twice("b", 2, 10)      Main
 0 ms   logs "a1", waits ---------------------------> goes on
 0 ms                          logs "b1", waits ----> goes on, logs "main",
                                                      awaits a
10 ms                          logs "b2", returns 4
30 ms   logs "a2", returns 2 -----------------------> a + b is 6
```

Each call runs on its caller's stack until it awaits something that isn't done yet. Then it
returns its unfinished `Task`, and the caller goes on. The two delays run at the same time,
so `b` finishes first.

`Task.WhenAll` and `Task.WhenAny` wait for several tasks at once:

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

`all` holds 2, 4 and 6, in the order of the tasks; the F# program prints `when all: 2 4 6`.

The rest of the familiar API works as in .NET:

- `Task.Run(work)` runs `work` on a new fiber on this thread (see
  [Mix with fibers](#mix-with-fibers)).
- `Task.Yield()` lets the other async methods run first.
- `TaskCompletionSource` completes a task by hand.
- `ValueTask` and `ValueTask<T>` work, and so do `async ValueTask` methods.
- `IAsyncEnumerable<T>` works with `await foreach`.
- In F#, `let!` and `do!` take a `Task`, a `ValueTask`, `Task.Yield()` or what
  `ConfigureAwait` returns ([F# async, tasks and agents](../fsharp/fsharp-async-and-agents.html)).

## What is different from .NET

| .NET | Here |
|---|---|
| `await` continues on a thread pool thread | It continues on the same thread, after the async methods ahead of it have waited |
| `Task.Run(work)` runs `work` on the pool | It runs `work` on a new fiber, on this thread. `Task.RunOnThread` uses another thread ([Run a blocking call](run-in-parallel.html#run-a-blocking-call-on-another-thread)) |
| `.Result` and `Wait()` can deadlock by blocking the thread the task needs | They never block that thread: the other fibers keep running ([Mix with fibers](#mix-with-fibers)) |
| `catch (OperationCanceledException)` | `catch` blocks don't run in [zero mode](../../concepts/glossary.html#zero-mode): [await with `SuppressThrowing`](#cancel) and look at `IsCanceled` |
| A throw in an async method is caught with `try`/`catch` around the `await` | It is caught with `Catch.RunAsync` ([Errors in tasks](#errors-in-tasks)) |
| A faulted task that nothing awaits is ignored | It is reported on stderr when the program ends ([Errors in tasks](#errors-in-tasks)) |
| `ContinueWith`, `SynchronizationContext` | Not there. `ConfigureAwait(bool)` changes nothing, since there is no context to return to |
| `async` iterators (`yield return` in an `async` method) | Not there. `await foreach` over an `IAsyncEnumerable<T>` works |
| A timer fires on a pool thread while `Main` waits in `Console.ReadLine` | Timers fire only while the thread is in `Fiber.Run` or awaits ([Fire on a timer](#fire-on-a-timer)) |
| `System.Threading.Channels` | [Bounded and unbounded channels](#await-a-channel), without options or drop modes |
| `TaskCompletionSource` completed from any thread | Only from its own thread. `ThreadCompletionSource` from any ([Complete a task from another thread](run-in-parallel.html#complete-a-task-from-another-thread)) |
| The garbage collector frees finished tasks | Zero mode never frees them ([What waiting costs](#what-waiting-costs)) |
| Runs everywhere .NET runs | On WebAssembly an `await` can't wait ([Limits](#limits)) |

## Cancel

`CancellationTokenSource` and `CancellationToken` work as in .NET: `Cancel`, `CancelAfter`,
`Register`, linked sources, and the token overloads of `Task.Delay`, `Task.Run` and
`WaitAsync`. A timeout is a token source made with a time, such as
`new CancellationTokenSource(20)` (20 milliseconds), or one you call `CancelAfter` on.

A canceled task throws at its `await`, as in .NET: an `OperationCanceledException`, or a
`TaskCanceledException` if nothing threw one. In .NET you would catch it. In zero mode a
`catch` block never runs, so that throw ends the program unless a
[`Catch.Run`](../../concepts/glossary.html#catch.run) is waiting for it. `.Result`, `Wait()`
and `ThrowIfCancellationRequested` end the program the same way.

To carry on instead, await the task with .NET 8's `SuppressThrowing` and then look at
`IsCanceled`:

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

The F# program prints `canceled: true` after about 20 ms, not 10 s.

Or check the token between steps, so nothing is canceled by a throw:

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

Code ported from .NET that catches `OperationCanceledException` has to change to one of these
two, or to `Catch.RunAsync` ([Errors in tasks](#errors-in-tasks)).

Details:

- `SuppressThrowing` works on a `Task`, not a `Task<T>`, as in .NET: there would be no result
  to return. Cast a `Task<T>` to `Task` first.
- A canceled delay leaves its timer, so `Fiber.Run` doesn't wait for it.
- There is no `WaitAsync(timeout)` or `WaitAsync(timeout, timeProvider)`, only
  `WaitAsync(token)`. Use a token source with a time, or `Task.WhenAny` with a `Task.Delay`.
- The fibers' own waits take a token too: `Fiber.Sleep(ms, token)` and
  `channel.Receive(out value, token)` return `false` if canceled.

## Errors in tasks

A throw in an async method faults its task, as in .NET. Awaiting the task, `Wait()` or
`.Result` throws the exception again. The exception climbs the awaits until it reaches a
`Catch.Run`, or it ends the program.

A `Catch.Run` callback can't contain an `await`, so inside an async method use
`Catch.RunAsync`. It runs an async function and returns what it threw, or `null`:

<!-- sample: samples/Tasks.cs run-async -->
```csharp
Exception? error = await Catch.RunAsync(() => FailLate("late"));
// error is the IOException the method threw after its await
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs run-async -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let! (error: exn) = Catch.RunAsync(fun () -> failLate "late")
// error is the IOException the task threw after its wait
```

Here `FailLate` awaits a short delay and then throws an `IOException` with the message it was
given.

A task that faults and that nothing awaits, waits for or asks about (`IsFaulted`, `Exception`,
`Status`) is reported on stderr when `Main` returns or `Environment.Exit` is called. .NET
keeps quiet about it. The report looks like this:

```text
Unobserved task exception: a task faulted and nothing awaited it: Connection refused
```

[Recover from errors](../errors/recover-from-errors.html#async-code) has the rest: what
`Task.Exception` holds, what happens to files an async method opened, and `async void`.

## Mix with fibers

Async methods and fibers run on the same scheduler, so they can wait on each other.

`Task.Run` starts a new fiber and gives back a task for its result:

<!-- sample: samples/Tasks.cs task-run -->
```csharp
// Task.Run starts a fiber.
Task<int> run = Task.Run(() => 6 * 7);
Check("Task.Run<T>", await run == 42);
```

`Check` here is the sample's own helper: it records that the condition holds.

`Wait()` and `.Result` block, but they don't stop the thread the task needs, which is how
they deadlock in .NET. Inside a fiber they park only that fiber, and the others run. Outside
one, as in `Main`, they run the fibers until the task is done. A wait in a circle still never
ends: a method that holds a semaphore and waits for a task that needs the same semaphore
waits for ever, here as in .NET.

<!-- sample: samples/Tasks.cs wait -->
```csharp
// Wait and Result block the caller: in a fiber, only that fiber.
Task<int> later = Twice("w", 4, 10);
Check("Result waits", later.Result == 8);
Task delay = Task.Delay(10);
delay.Wait();
Check("Wait", delay.IsCompleted);
Task<int> inFiber = Task.Run(() => Twice("v", 3, 10).Result);
Check("Result in a fiber", await inFiber == 6);
```

An async method may also call a fiber's blocking waits, such as reading a channel with
`Reader.Read` or `Fiber.Sleep`, after its first `await`. This one receives from a channel
that a fiber writes to:

<!-- sample: samples/Tasks.cs blocking-receiver -->
```csharp
// Blocks on a channel after its first await: the dispatcher running it
// hands its other continuations to a new dispatcher.
static async Task<int> Receiver(Channel<int> channel)
{
    await Task.Yield();
    int total = 0;
    while (channel.Reader.Read(out int value))
        total += value;
    return total;
}
```

<!-- sample: samples/Tasks.cs fiber-sender -->
```csharp
// Async code and channels mix: an async method on its fiber receives.
var channel = Channel.CreateBounded<int>(0);
Task<int> received = Receiver(channel);
Fiber.Spawn(channel, static ch =>
{
    for (int i = 1; i <= 10; i++)
        ch.Writer.Write(i);
    ch.Writer.Complete();
});
Check("channel total", await received == 55);
```

The method that blocks keeps its fiber until it ends or awaits again. The library starts
another fiber for the other async methods, so they don't wait for it. (That fiber is the
dispatcher of [How it works](#how-it-works).)

A method that blocks more than it awaits can ask for a fiber of its own instead, from its first
wait to its end:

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

## Guard state across an await

Async methods switch only where they wait, so code that doesn't wait needs no lock. Code that
reads something, awaits, and writes it back does: another async method can run during the
await, and its update is lost. `SemaphoreSlim` works as in .NET, and with a count of 1 it is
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

Ten calls of `addOne` run with `Task.WhenAll` leave the total at 10; the F# program prints
`total: 10`.

A larger count limits how many run at once, for example how many connections are open.

- `WaitAsync` costs no fiber, and waiters get in in the order they came.
- A timeout makes `WaitAsync` return `false`, and a canceled token cancels it.
- `Wait()` blocks a fiber instead.
- Releasing past the maximum ends the program, where .NET throws `SemaphoreFullException`.
- A semaphore belongs to one thread, like the rest of the tasks. `Parallel.For`'s threads
  can't share one: they use `Interlocked`.

## Await a channel

Use a channel when a producer and a consumer run at different speeds. Import
`System.Threading.Channels` and choose how far the producer can get ahead.

| Factory | What happens when the consumer falls behind |
|---|---|
| `Channel.CreateBounded<int>(10)` | Ten items fit. The next `WriteAsync` waits for room. |
| `Channel.CreateBounded<int>(0)` | Each write waits for a reader, as in .NET 11. |
| `Channel.CreateUnbounded<int>()` | The buffer grows as needed. The writer never waits for room. |

This producer sends 1 to 10 and closes the channel. The consumer adds up what comes:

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

The F# program runs both on a `CreateBounded<int>(0)` channel and prints `channel sum: 55`.

Run both ends on one thread. An async wait on a channel uses a reusable task and costs no
fiber.

| Call | What it does |
|---|---|
| `Writer.TryWrite`, `Reader.TryRead` | Return at once, with `false` if the operation can't succeed now |
| `WaitToWriteAsync`, `WaitToReadAsync` | Signal when to retry. Another caller can take the slot or item first |
| `Writer.Complete()` | Stops new writes |
| `Writer.TryComplete()` | The same, returning `false` on a second call |
| `Writer.Complete(error)` | Passes a producer's failure to the consumer, after it drains the buffer |

After the last item, `Reader.Completion` finishes, `ReadAllAsync` ends and `WaitToReadAsync`
returns `false`. A single `ReadAsync` past the end, or a write after completion, fails with
`ChannelClosedException`, and so does an operation that was waiting.

Details:

- A [fiber](use-fibers.html#pass-values-through-channels) can use the same channel with
  `Writer.Write` and `Reader.Read(out item)`. Parked fibers go first. Those two blocking
  methods exist only here, not in .NET.
- Channel options and drop modes are not implemented.
- A .NET build with [`ZeroDotnetTypes=Net`](../../concepts/glossary.html#zerodotnettypes)
  uses the BCL's own channels.

## Keep a value across awaits

Two requests can take turns on the same thread, and even on the same fiber. A thread-static
request ID set by one request would then appear in the other's log. Use a single
`System.Threading.AsyncLocal<int>` for the ID and read its `Value` where you log. An unset
value is `default(T)`.

An async method inherits its caller's values. Assignments in the method stay with it across
waits, including `ConfigureAwait(false)`. Even an assignment before the first wait leaves the
caller's value alone. For example, if the caller sets the ID to 1 and starts two methods that
set it to 2 and 3, each sees its own ID after `await Task.Yield()`. The caller still sees 1.

| Where | Inherits the values |
|---|---|
| C# tasks and value tasks, F# `task` and `async` | yes, and so do the current cultures |
| `Task.Run`, `Fiber.Spawn` | yes, as they were when the work was started |
| `Task.RunOnThread` (another system thread) | no: pass what it needs as arguments |

Details:

- Zero mode has the parameterless constructor and `Value`. It has no value-change callbacks
  and no public `ExecutionContext` API.
- The values share storage until a write needs a private copy. Objects stay shared, so
  changing a list is visible to everyone holding it.
- Keep both keys and values alive until every operation that inherited them finishes.
- Clearing the caller's value leaves a waiting child's copy as it was.
- [Arenas](../../concepts/glossary.html#arena),
  [scratch memory](../../concepts/glossary.html#scratch-memory) and heap guards are not
  async-local values: they keep their own lifetimes.

## Fire on a timer

`System.Timers.Timer` raises `Elapsed` every `Interval` milliseconds, as in .NET, but on a
fiber of its own rather than a thread pool thread. So a timer fires only while the thread is in
`Fiber.Run`, which runs the fibers. `Fiber.Run` returns once every timer has stopped and every
other fiber has ended. F# subscribes with `timer.Elapsed.Add(fun _ -> ...)`, as it does to any
.NET event:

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

It prints `tick 1` to `tick 5`, then `Fiber.Run` returns.

A handler runs on the same thread as everything else, so it needs no locks, and two calls of
one timer's handlers never overlap. It can use `Console`, `Fiber.Sleep` and channels.
`AutoReset = false` makes a timer fire once: it is stopped before its handlers run, so a
handler can start it again. `Stop` ends the timer's fiber at once, even in the middle of a long
interval.

`System.Threading.Timer` works the same way, with a callback, a due time and a period.
`Timeout.Infinite` as the period makes a timer that fires once, and
`Change(Timeout.Infinite, Timeout.Infinite)` stops it.

`PeriodicTimer` has .NET's `WaitForNextTickAsync`, which waits on `Task.Delay`'s timer, with no
fiber of its own:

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

It prints `ticks: 3`. `PeriodicTimer` also has `WaitForNextTick()`, which blocks: in a fiber it
lets the other fibers run, and outside one it sleeps the thread, so it needs no `Fiber.Run`.

Where timers differ from .NET:

| Case | Here |
|---|---|
| `Main` waits in `Console.ReadLine` while timers fire, as .NET programs often do | Nothing fires outside `Fiber.Run`, and reading input blocks every fiber. Call `Fiber.Run` instead |
| `Main` returns while a timer is still running | The program stops with `Timer: Main returned with a timer still running. Timers fire only inside Fiber.Run(): call it after starting them, instead of waiting in Console.ReadLine. Stop timers that shouldn't fire.` `Environment.Exit` doesn't check |
| A handler takes longer than the interval | The next tick is late. The timer then fires once at once and keeps its rhythm from there, without making up every tick it missed |
| Allocation per tick | None: each timer reuses one `ElapsedEventArgs` |
| `-=` | Removes the same delegate object that `+=` added: delegates here can't be combined, so the timer keeps a list |
| `StackSize` | Sets the size of the timer's fiber's stack (0, the default, is `Fiber.DefaultStackSize`) |
| `SynchronizingObject` | Not there |
| `System.Threading.Timer` | Has .NET's `TimeSpan` overloads and `DisposeAsync`, but no `Dispose(WaitHandle)` or `ActiveCount` |

## Use another clock

Code that waits an hour is slow to test. `TimeProvider`, .NET 8's way to give code its time
from outside, fixes that. Code that waits with `Task.Delay(delay, timeProvider)`,
`new CancellationTokenSource(delay, timeProvider)` or `new PeriodicTimer(period, timeProvider)`,
and measures with `GetTimestamp` and `GetElapsedTime`, runs on the real clock when given
`TimeProvider.System`. A test can give it a fake clock instead, whose time moves only when the
test says. `ManualTime` is such a clock from the library's tests, about 80 lines, like .NET's
`FakeTimeProvider`:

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

A provider of your own overrides `GetTimestamp`, `TimestampFrequency`, `GetUtcNow` and
`CreateTimer`. The waits above then run on the timers it creates. The system's timers are
`System.Threading.Timer`s, which fire inside `Fiber.Run`.

Moving a fake clock from a test fires its timers at once, so the tasks they complete are done
when `Advance` returns. The async methods waiting on those tasks carry on at the next
`Fiber.Run`, or the next `await` outside a fiber.

Two things differ from .NET:

- There is no `LocalTimeZone` or `GetLocalNow`.
- There is no `Task.WaitAsync(timeout, timeProvider)`, only `WaitAsync(token)`. Use
  `Task.WhenAny` with `Task.Delay(timeout, timeProvider)` instead.

## What waiting costs

The table measures a native loop on the default heap. Some waits
reuse an existing task. Others leave a fresh allocation each time.
If you need temporary objects across a wait, use a
[temporary async handler](../memory/temporary-async.html) for supported
operations. A synchronous `Temporary.Open()` must close before the wait.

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

Other costs:

- A method that finishes without waiting makes nothing but its `Task<T>`. A `Task` that returns
  nothing is then a shared, already completed one, and an `async ValueTask` method allocates
  nothing at all.
- A method that waits keeps its local variables in a small box on the heap, about a hundred
  bytes, made once and reused for every `await` in it.
- A million calls waiting at once take about 250 MB, and no fiber each: `Task.Delay` has one
  timer fiber per thread for all of them.
- A timer's or a channel's `ValueTask` reuses its task. So, as in .NET, await it only once.
  Awaiting it again after the timer or channel reused it ends the program with
  `ValueTask: awaited after its operation was reused (a ValueTask from a timer or channel can be
  awaited only once, as in .NET: use AsTask() to keep it)`. `AsTask()` or `Preserve()` gives
  something to keep.

If your program allocates in an [arena](../../concepts/glossary.html#arena), a block of memory
freed all at once (see [Memory](../../concepts/memory.html)):

- An async method keeps the allocator that was current at its first `await` that waits. Its
  later steps allocate in the same arena.
- So the caller must keep that arena, and its
  [scope](../../concepts/glossary.html#scope), alive until the task and everything awaiting it
  have finished.
- A fiber started with `Task.Run` has its own allocator.

### Reuse storage between requests

For repeated integer requests on a native target with fibers, prepare a
[`Temporary.AsyncHandler`](../memory/temporary-async.html)
outside the loop. Await each result once before reusing that handler.
The request arena stays live across waits. To overlap work, register
[children](../memory/temporary-async.html#wait-for-every-child) with
`group.Run(id)`. Each child has its own arena on the same thread. A fault
or cancellation still waits for every child before the parent closes.

For a finite wait in a checked handler, use
[`Temporary.Delay`](../memory/temporary-async.html#wait-for-a-timer).
The timer examples elsewhere on this page use `Task.Delay`, which starts
immediately and remains outside the checked subset. Keep synchronous
`Temporary.Open()` scopes inside helpers that finish before the next wait.

### Await a helper inside a request

Do you need another handler every time you extract an async method?
**One handler covers the whole request.** Suppose the second dish
arrives after a wait. Move that wait into a helper. The order stays
alive while the helper runs, and the helper can await another checked
helper in turn.

This example needs a native SDK build with async helper checks. The
0.27.0 release reports `ZERO036` for these calls.

<!-- sample: sdk/test/fixtures/cstemporaryasync/Program.cs await-helper -->
```csharp
static async Task<int> LoadDishAsync(int dish)
{
    await Task.Yield();
    return dish;
}

static async Task<int> CountOrderAsync(int dish)
{
    var order = new List<int> { dish };
    order.Add(await LoadDishAsync(dish));
    return order.Count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fstemporaryasync/Program.fs await-helper -->
```fsharp no-check reason="Built and run by sdk/test/run.sh temporary_async"
let loadDishAsync (dish: int) = task {
    do! Task.Yield()
    return dish
}

let countOrderAsync (dish: int) = task {
    let order = ResizeArray<int>()
    order.Add(dish)
    let! other = loadDishAsync dish
    order.Add(other)
    return order.Count
}
```

Pass `CountOrderAsync` to `new Temporary.AsyncHandler(CountOrderAsync)`
in C# or use `Temporary.AsyncHandler(fun dish -> countOrderAsync dish)`
in F#. Await `RunAsync(7)` once. The result is **2**. Both functions
share the request's storage until the outer task finishes.

```text
RunAsync(7)    open -------------------------------------- close
CountOrder     [7] ---- wait for helper ---- [7, 7] -> 2
LoadDish                yield -> return 7
```

The native SDK checks the call site and the helper body. Use a static
method or module function in the same assembly returning `Task<int>`
with one integer argument or no arguments. Await its result directly
with `await` or `let!`. Saving the task for later, dropping it or
just taking its awaiter can leave work running when the request ends.
The checker rejects those patterns, recursive calls and calls it cannot
inspect. For overlapping work, use the registered children described above.

## Limits

Async code, channels and timers work wherever fibers do. Fibers need a way to switch stacks,
so there are none on WebAssembly. An async method still runs there while every `await` finds
its task already complete. One that has to wait, and a `Wait` or `Result` on a task that
isn't complete, throw a `PlatformNotSupportedException`.
[Run green threads](use-fibers.html) lists the targets that have fibers.

## How it works

As in .NET, the compiler turns an async method into a state machine. It starts on its caller's
stack. When it awaits a task that isn't done, its state machine is copied into a box on the
heap and the call returns.

Each thread has one fiber, the dispatcher, that runs async methods. When an awaited task
completes, the boxes waiting on it go on the dispatcher's queue. The dispatcher runs each one on
to its next `await` or its end:

```text
 Twice("a") awaits Task.Delay ---> box a waits on the delay
 Twice("b") awaits Task.Delay ---> box b waits on the delay
                                   ...
 b's delay completes ------------> box b goes on the queue
 dispatcher fiber: runs box b to its end, completes task b
```

Awaiting outside a fiber, as `Main` does, runs the fibers until the task is done. That is why an
async program needs no `Fiber.Run`.

When a method on the dispatcher blocks, as `Receiver` does above, that dispatcher stays with the
method until it ends or awaits. A new dispatcher, on a new fiber, takes over the other methods.
`OwnFiberMethodBuilder` gives a method a fiber of its own from its first wait instead.

Each step of an async method, from its start or an `await` to its next `await` or its end, runs
as a `Catch.Run` of its own. That is how a throw faults the task instead of ending the program.

## Where to go next

- [Run green threads](use-fibers.html) explains fibers, which async methods run on.
- [Choose threads, fibers or tasks](run-in-parallel.html) compares the ways to run work at the
  same time, and shows `Task.RunOnThread`.
- [Recover from errors](../errors/recover-from-errors.html) explains `Catch.Run` and
  `Catch.RunAsync`.
- [Use the network](../network/use-the-network.html) has async socket methods.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The tasks, `async`/`await` builders and the dispatcher are in `lib/Tasks.cs` (with
  `lib/ValueTasks.cs` and `lib/ThreadTasks.cs`). Cancellation is in `lib/Cancellation.cs`,
  `SemaphoreSlim` in `lib/SemaphoreSlim.cs`, timers in `lib/Timers.cs` and `TimeProvider` in
  `lib/TimeProvider.cs`.
- `samples/Tasks.cs` runs every C# example on this page except the timers, which
  `samples/Timers.cs` runs. `samples/Fibers.fs` runs the F# ones; its output is in
  `tests/expected/Fibers.fs.txt`.
- `ManualTime`, the fake clock, is a class in `samples/Timers.cs`.
- `samples/AsyncLocals.cs` checks `AsyncLocal` with zerocore's type and .NET's.
