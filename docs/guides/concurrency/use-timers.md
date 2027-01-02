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

A `PeriodicTimer` lets you wait for each tick in a loop. Import `System`,
`System.Threading` and `System.Threading.Tasks`. This function waits for
three ticks at ten-millisecond intervals. Each successful wait returns
`true`. Disposing the timer ends any pending wait with `false`.

You can't keep `Temporary.Open()` across an `await`. For a fixed number of
ticks, the simplest option is the [synchronous temporary scope](#repeat-short-timers)
below. If you need `WaitForNextTickAsync`, use a synchronous caller with
an [object scope](../../memory/arenas/run-dotnet-code-in-an-arena.html).
Wait for the task to finish before releasing the timer and task together.

<!-- sample: sdk/test/fixtures/temporarydocs/Reminders.cs period -->
```csharp
static async Task<int> CountTicks()
{
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10));
    int ticks = 0;
    while (ticks < 3 && await timer.WaitForNextTickAsync())
        ticks++;
    return ticks;
}

static int RunTimer(Arena work)
{
    Arena.ObjectScope scope;
    // SAFETY: the timer is disposed and the task finishes here.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        return CountTicks().Result;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Reminders.fs period -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
let countTicks () =
    task {
        use timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10.0))
        let mutable ticks = 0
        let mutable running = true
        while running && ticks < 3 do
            let! tick = timer.WaitForNextTickAsync()
            if tick then ticks <- ticks + 1
            else running <- false
        return ticks
    }

[<Safety "The timer is disposed and the task finishes here">]
let runTimer (work: Arena) =
    use scope = work.OpenObjectScope()
    (countTicks ()).Result
```

`RunTimer` returns `3`. Other tasks can run between ticks. Keep the arena
private to this work until the function returns. See the
[caller below](#use-one-timer-again) for setup and cleanup.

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

`System.Timers.Timer` raises its `Elapsed` event every `Interval`
milliseconds. In the [complete example below](#run-the-same-five-ticks-again)
the handler counts five ticks, each 20 milliseconds apart, then stops the timer.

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

The SDK refuses `System.Timers.Timer` inside `Temporary.Open()`. Create one
`FiveTicks` before the loop. If you run many batches, put the timer and the
loop in one [object scope per batch](#use-one-timer-again).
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

`System.Threading.Timer` takes a callback, a value for it, the delay before
the first call and the time between later calls. A period of `Timeout.Infinite`
makes it a one-shot timer.

<a id="use-one-timer-again"></a>

### Use one timer again

SDK 0.30.0 rejects this timer callback in `Temporary.Open()` with `ZERO036`.
Use an object scope for the whole batch. Create one timer with both times
set to `Timeout.Infinite` so it starts idle. Each `Change` schedules one
reminder, and `Fiber.Run` gives it a chance to fire before the next one.

<!-- sample: sdk/test/fixtures/temporarydocs/Reminders.cs change -->
```csharp
static void Remind(Arena work, int count)
{
    Arena.ObjectScope scope;
    // SAFETY: all callbacks finish before we dispose the timer.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        using var timer = new Timer(
            _ => Console.WriteLine("done"), null,
            Timeout.Infinite, Timeout.Infinite);
        for (int i = 0; i < count; i++)
        {
            timer.Change(20, Timeout.Infinite);
            Fiber.Run();
        }
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Reminders.fs change -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
[<Safety "All callbacks finish before we dispose the timer">]
let remind (work: Arena) (count: int) =
    use scope = work.OpenObjectScope()
    use timer =
        new Timer((fun _ -> Console.WriteLine("done")), null,
                  Timeout.Infinite, Timeout.Infinite)
    for i in 1 .. count do
        timer.Change(20, Timeout.Infinite) |> ignore
        Fiber.Run()
```

Put the functions from the [periodic timer](#repeat-something-in-an-async-method)
and the reminder in the same file. This caller reuses one arena for the
two functions, then destroys it. It prints `3` and three lines of `done`.

<!-- sample: sdk/test/fixtures/temporarydocs/Reminders.cs run -->
```csharp
static void Run()
{
    Arena work = Arena.Create(16 * 1024);
    try
    {
        Console.WriteLine(RunTimer(work));
        Remind(work, 3);
    }
    finally
    {
        // SAFETY: both timers have stopped and their scopes have closed.
        unsafe { work.Destroy(); }
    }
}

Run();
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Reminders.fs run -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
[<Safety "Both timers have stopped and their scopes have closed">]
let run () =
    let work = Arena.Create(16un * 1024un)
    try
        Console.WriteLine(runTimer work)
        remind work 3
    finally
        work.Destroy()

run ()
```

Calling `Change` again before the timer fires replaces the pending reminder.
To cancel it, set both times to `Timeout.Infinite`. For several independent
reminders, create one timer per reminder.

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
- `sdk/test/run.sh temporary_docs` checks the async timer and reminders in C# and F#.
- `sdk/test/run.sh temporary_rounds` runs the short timer loops and the reusable event timer
  in C# and F# and checks heap use after warm-up.
