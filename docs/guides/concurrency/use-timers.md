---
title: Run code on a timer
index: 5
---

# Run code on a timer

You want your program to do something every second, or once after a delay. .NET's timer classes
are here, and this page shows which one to pick, how to stop it, and how to test code that waits
an hour without waiting an hour.

The rule to remember: **a timer runs its code on your own thread, and only while that thread is
waiting.** In .NET a timer uses another thread, so it fires while `Main` sits in
`Console.ReadLine`. Here it fires only while the program awaits something or is inside
`Fiber.Run()`. The advantage is that the timer's code never runs at the same moment as your other
code, so the two can share data without a lock.

| You have | Use |
|---|---|
| An `async` method that repeats something | `PeriodicTimer` |
| An event handler, as in much existing .NET code | `System.Timers.Timer` |
| One callback after a delay, or a callback with a period | `System.Threading.Timer` |
| Just one pause in an `async` method | `await Task.Delay(milliseconds)` |

## Repeat something in an async method

`PeriodicTimer` is the simplest: a loop that waits for the next tick. This one ticks every 10
milliseconds, and stops itself after three ticks:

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

It prints `ticks: 3`. `WaitForNextTickAsync` gives `true` at each tick. After `Dispose` it gives
`false`, and this ends the loop. Other async methods run between the ticks, and waiting for a tick
[allocates nothing](async-memory.html), so such a loop can run for ever.

<a id="repeat-short-timers"></a>

### Repeat a short timer loop

`Dispose` stops the timer. Its memory stays allocated. For a loop that lasts the whole
program, one timer is enough. For many short runs, choose how you want to wait.
The next two examples need a newer build than SDK 0.27.0.

**For ticks at regular intervals**, use a [temporary scope](../../memory/temporary/temporary-scopes.html)
in a synchronous function. In a [fiber](use-fibers.html), `WaitForNextTick()` lets other
fibers run. Outside a fiber it sleeps the thread. This call is specific to Zero.
Import `System` and `System.Threading`.

<!-- sample: sdk/test/fixtures/temporaryrounds/Program.cs ticks -->
```csharp
static int ThreeTicks()
{
    using var scope = Temporary.Open();
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10));
    int ticks = 0;
    while (ticks < 3 && timer.WaitForNextTick()) ticks++;
    return ticks;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryrounds/Program.fs ticks -->
```fsharp no-check reason="the temporary_rounds SDK test builds and runs it"
let threeTicks () =
    use scope = Temporary.Open()
    use timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10.0))
    let mutable ticks = 0
    while ticks < 3 && timer.WaitForNextTick() do
        ticks <- ticks + 1
    ticks
```

The function returns 3. The timer is disposed first, then the scope frees it.
Keep `WaitForNextTickAsync()` outside `Temporary.Open()`. The scope must close before an
`await`.

<a id="repeat-short-delays"></a>

**For a pause between steps in an async function**, use
[`Temporary.Delay` in a handler](../../memory/temporary/temporary-async.html#wait-for-a-timer).
Each pause starts when you reach it, so time spent working adds to the interval.
Import `System.Threading.Tasks` too.

<!-- sample: sdk/test/fixtures/temporaryrounds/Program.cs delays -->
```csharp
static async Task<int> CountPauses(int count)
{
    int done = 0;
    while (done < count)
    {
        await Temporary.Delay(10);
        done++;
    }
    return done;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryrounds/Program.fs delays -->
```fsharp no-check reason="the temporary_rounds SDK test builds and runs it"
let countPauses (count: int) = task {
    let mutable doneCount = 0
    while doneCount < count do
        do! Temporary.Delay(10)
        doneCount <- doneCount + 1
    return doneCount
}
```

Make one handler before the loop with `new Temporary.AsyncHandler(CountPauses)` in C#
or `Temporary.AsyncHandler(fun n -> countPauses n)` in F#. If you call it `pauses`,
use `int ticks = await pauses.RunAsync(3);` or `let! ticks = pauses.RunAsync(3)`.
Wait for the result before calling the same handler again. Each run returns 3 and
releases its temporary objects. For a loop that runs indefinitely, keep the single
`PeriodicTimer` from the first example.

<a id="fire-on-a-timer"></a>

## Call a handler at every tick

`System.Timers.Timer` raises its `Elapsed` event every `Interval` milliseconds. This one ticks
every 20 milliseconds, and its handler stops it at the fifth tick:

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
    Console.Write("tick ")
    Console.WriteLine(ticks.Value)
    if ticks.Value = 5 then timer.Stop())
timer.Start()
Fiber.Run()
```

```text
tick 1
tick 2
tick 3
tick 4
tick 5
```

`Start` only starts the clock. The ticks happen inside `Fiber.Run()`, which runs everything that
is waiting on this thread. It returns when every timer has stopped and nothing else is left to do.
In an async program you don't need that call, because an `await` in the main program does the same
job until its task is done.

<div class="lang-text" data-lang="csharp">

`Timer` in this example is `System.Timers.Timer`. `System.Threading` has a `Timer` too, so if you
import both namespaces, write the full name.

</div>

- Set `AutoReset = false` to fire only once. The timer is stopped before its handler runs, so the
  handler may start it again.
- `Stop` ends the timer at once, even in the middle of a long interval.
- A handler may use `Console`, `Fiber.Sleep` and [channels](use-channels.html). A second call of
  the handler never starts before the first one has returned.

### Run the same five ticks again

The SDK refuses `System.Timers.Timer` inside `Temporary.Open()`. To avoid allocating
a new timer and handler on every run, make one `FiveTicks` before the loop.
Its constructor attaches the handler once. Each call to `Run()` resets the counter,
restarts the timer and returns 5.

<!-- sample: sdk/test/fixtures/temporaryrounds/Program.cs events -->
```csharp
sealed class FiveTicks : IDisposable
{
    readonly System.Timers.Timer timer = new(20);
    int ticks;

    public FiveTicks()
    {
        timer.Elapsed += (_, _) =>
        {
            if (++ticks == 5) timer.Stop();
        };
    }

    public int Run()
    {
        ticks = 0;
        timer.Start();
        Fiber.Run();
        return ticks;
    }

    public void Dispose() => timer.Dispose();
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryrounds/Program.fs events -->
```fsharp no-check reason="the temporary_rounds SDK test builds and runs it"
type FiveTicks() =
    let timer = new System.Timers.Timer(20.0)
    let mutable ticks = 0

    do timer.Elapsed.Add(fun _ ->
        ticks <- ticks + 1
        if ticks = 5 then timer.Stop())

    member _.Run() =
        ticks <- 0
        timer.Start()
        Fiber.Run()
        ticks

    interface IDisposable with
        member _.Dispose() = timer.Dispose()
```

Use `using var events = new FiveTicks();` in C# or `use events = new FiveTicks()`
in F# and call `events.Run()` once per round. Run the rounds one at a time.
After warm-up, ten rounds left the heap the same size in both languages.

## Call a function once after a delay

`System.Threading.Timer` takes a callback, a value for it, the time until the first call, and the
time between later calls. `Timeout.Infinite` as the last value means that there are no later
calls:

```csharp no-sample
using System;
using System.Threading;

var once = new Timer(
    _ => Console.WriteLine("done"), null, 20, Timeout.Infinite);
Fiber.Run();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
open System.Threading

let once =
    new Timer((fun _ -> printfn "done"), null, 20, Timeout.Infinite)
Fiber.Run()
```

It prints `done` after about 20 milliseconds. To stop a timer that hasn't fired, call
`once.Change(Timeout.Infinite, Timeout.Infinite)`.

<a id="use-one-timer-again"></a>

### Use one timer again

Zero has no garbage collector, so a finished timer stays in memory until the program ends. If you make
a new one for each reminder, each leaves about 90 bytes in C# and 140 in F#. Make one timer that
doesn't run yet, and start it with `Change` each time you need it:

```csharp no-sample
var reminder = new Timer(
    _ => Console.WriteLine("done"), null,
    Timeout.Infinite, Timeout.Infinite);

void RemindIn(int milliseconds)
    => reminder.Change(milliseconds, Timeout.Infinite);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
open System
open System.Threading

let reminder =
    new Timer((fun _ -> Console.WriteLine("done")), null,
              Timeout.Infinite, Timeout.Infinite)

let remindIn (milliseconds: int) =
    reminder.Change(milliseconds, Timeout.Infinite) |> ignore
```

```csharp no-sample
for (int i = 0; i < 3; i++)
{
    RemindIn(20);
    Fiber.Run();     // prints done
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
for i in 1 .. 3 do
    remindIn 20
    Fiber.Run()     // prints done
```

A hundred reminders leave nothing on the heap. One timer has one time: if you call `RemindIn` again
before it fires, the old reminder is replaced. For several reminders at once, make as many timers as you
need at the start.

If a callback builds strings or other short-lived objects, open a
[temporary scope inside the callback](use-fibers.html#free-what-a-fiber-makes).
Use the objects before returning. The timer itself must stay alive between calls.

<a id="use-another-clock"></a>

## Test code that waits, without waiting

A method that retries after an hour is slow to test, unless the test can control the clock. .NET 8
added `TimeProvider` for this: your code asks an object for the time, and the test passes in a
different object.

Three things take a `TimeProvider`: `Task.Delay(delay, timeProvider)`, `new
CancellationTokenSource(delay, timeProvider)` and `new PeriodicTimer(period, timeProvider)`. The
provider's `GetTimestamp` and `GetElapsedTime` measure time. In the real program, pass
`TimeProvider.System`, which is the ordinary clock.

<div class="lang-text" data-lang="csharp">

In a test, pass a clock that moves only when the test tells it to. Here an hour passes at once:

<!-- sample: samples/Timers.cs fake-time -->
```csharp
var time = new ManualTime();
Task delay = Task.Delay(TimeSpan.FromHours(1), time);
time.Advance(TimeSpan.FromMinutes(59));
bool early = delay.IsCompleted;     // false
time.Advance(TimeSpan.FromMinutes(1));
bool done = delay.IsCompleted;      // true
```

`ManualTime` is such a clock. It isn't part of the SDK: it is a class of about 90 lines in the
library's own tests, and you can copy it from
[samples/Timers.cs](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Timers.cs),
together with `ManualTimer` below it. It does the job of .NET's `FakeTimeProvider`.

</div>

<div class="lang-text" data-lang="fsharp">

In a test, pass a clock that moves only when the test tells it to. The SDK doesn't include one.
The library's own tests have one in C#, `ManualTime` in
[samples/Timers.cs](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Timers.cs). An F#
class can derive from `TimeProvider` in the same way.

</div>

Your own clock class derives from `TimeProvider` and overrides `GetTimestamp`,
`TimestampFrequency`, `GetUtcNow` and `CreateTimer`. All three waits above then use the timers
that your `CreateTimer` makes.

When the test moves the clock, the tasks that become due are done as soon as `Advance` returns. An
async method that awaits such a task goes on a little later: at the next `await` in the main
program, or in the next `Fiber.Run`.

## If the program stops or nothing happens

**`Timer: Main returned with a timer still running. Timers fire only inside Fiber.Run(): call it
after starting them, instead of waiting in Console.ReadLine. Stop timers that shouldn't fire.`**
The program started a timer and then ended. Call `Fiber.Run()` after `Start()`, and stop each
timer that you no longer need. (`Environment.Exit` doesn't make this check.)

**The timer never fires while the program waits for input.** Reading a line from the keyboard
blocks the whole thread, so nothing else runs. Call `Fiber.Run()` instead of `Console.ReadLine()`.

**The ticks come late.** Some other code keeps the thread busy, or the handler takes longer than
the interval. After a late tick the timer fires once immediately and then keeps its old rhythm. It
doesn't make up for every tick it missed.

## What is different from .NET

| Part | Here |
|---|---|
| `Elapsed -= handler` | Removes the same delegate object that you added with `+=`. So keep the handler in a variable if you want to remove it. |
| `ElapsedEventArgs` | Each timer uses one object again and again, so a tick allocates nothing. If you keep the object, its time changes at the next tick. |
| `StackSize` | An extra property on both `Timer` classes. A running timer has a fiber of its own, and this sets [how much stack it gets](use-fibers.html#choose-how-much-memory-a-fiber-gets). 0 is the default size. |
| `SynchronizingObject` | Not there. |
| `System.Threading.Timer` | Has the `TimeSpan` overloads and `DisposeAsync`, but no `Dispose(WaitHandle)` or `ActiveCount`. |
| `TimeProvider` | No `LocalTimeZone` or `GetLocalNow`. |
| `Task.WaitAsync(timeout, timeProvider)` | Not there. Use `Task.WhenAny` with `Task.Delay(timeout, timeProvider)`. |
| WebAssembly | Timers don't work there, because a program [can't wait](use-async-and-await.html#limits). |

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- Timers are in `lib/Timers.cs` and `TimeProvider` in `lib/TimeProvider.cs`. `samples/Timers.cs`
  tests them, except for the `PeriodicTimer` loop, which is in `samples/Tasks.cs`. The F# examples
  are in `samples/Fibers.fs`.
- `sdk/test/run.sh temporary_rounds` runs the short timer loops and the reusable event timer
  in C# and F# and checks heap use after warm-up.
