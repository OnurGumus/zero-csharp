---
title: Cancel work and set timeouts
index: 4
---

# Cancel work and set timeouts

A server doesn't answer, or the user no longer needs the result. You want your program to stop
waiting and go on. On this page you'll give up on a slow operation after some time, and stop a
loop from outside.

The classes are the ones you know from .NET: a `CancellationTokenSource` sends the request to
stop, and a `CancellationToken` receives it. A wait that is canceled throws an
`OperationCanceledException`, and you catch it.

<a id="cancel"></a>

## Cancel a wait

This code starts a wait of 10 seconds and cancels it after 20 milliseconds:

```csharp no-sample
using System;
using System.Threading;
using System.Threading.Tasks;

using var cts = new CancellationTokenSource(20);
try
{
    await Task.Delay(10_000, cts.Token);
    Console.WriteLine("waited 10 seconds");
}
catch (OperationCanceledException)
{
    Console.WriteLine("canceled");
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.Threading
open System.Threading.Tasks

let main =
    task {
        use cts = new CancellationTokenSource(20)
        try
            do! Task.Delay(10_000, cts.Token)
            printfn "waited 10 seconds"
        with :? OperationCanceledException ->
            printfn "canceled"
    }

main.Wait()
```

<div class="lang-text" data-lang="csharp">

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../../errors/without-catch-blocks.html).

</div>

<div class="lang-text" data-lang="fsharp">

A handler directly inside `task { }` or `async { }`, as here, works in SDK 0.27.0 too. Any other handler needs a newer
SDK. In 0.27.0, [`with` and `finally` never run](../../errors/without-catch-blocks.html) there.

</div>

After about 20 milliseconds it prints `canceled`.

- `new CancellationTokenSource(20)` makes a source that cancels by itself after 20 milliseconds.
- `cts.Token` is the token. `Task.Delay` watches it and ends early when it is canceled.
- `OperationCanceledException` is the exception to catch. `Task.Delay` really throws a
  `TaskCanceledException`, which is a special kind of it.

In zero mode, disposing the source stops its timer. The source and the task still take up memory.
For repeated waits, [give each request temporary memory](#free-what-a-timeout-leaves-behind)
or [sleep in a fiber](#cancel-a-fibers-wait).

`Wait()`, `.Result` and `ThrowIfCancellationRequested` throw the same exception. If nothing catches
it, the whole program ends:

```text
Unhandled exception: A task was canceled.
```

### Cancel without an exception

If you expect the cancellation, you can also ask the task afterwards what happened to it. Then
nothing is thrown:

```csharp no-sample
using var cts = new CancellationTokenSource(20);
Task pause = Task.Delay(10_000, cts.Token);
await pause.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
Console.WriteLine($"canceled: {pause.IsCanceled}");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
use cts = new CancellationTokenSource(20)
let pause = Task.Delay(10_000, cts.Token)
do! pause.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing)
printfn "canceled: %b" pause.IsCanceled
```

- `ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing)` tells `await` not to throw if the task
  was canceled or failed. .NET has had it since version 8. It works on a `Task`, but not on a
  `Task<T>`: if the task was canceled, there would be no result to give back.
- `pause.IsCanceled` then tells you what happened.

## Give up after some time

Often the operation is a method of your own that knows nothing about tokens. `WaitAsync(token)`
wraps its task: you get a second task that ends when the first one does, or when the token is
canceled. Here `Load` stands for a slow request of 5 seconds, and we wait at most 20 milliseconds:

```csharp no-sample
using System;
using System.Threading;
using System.Threading.Tasks;

using var source = new CancellationTokenSource(20);
try
{
    Console.WriteLine(
        await Load("news", 5000).WaitAsync(source.Token));
}
catch (OperationCanceledException)
{
    Console.WriteLine("gave up");
}

static async Task<string> Load(string name, int milliseconds)
{
    await Task.Delay(milliseconds);
    return $"{name} page";
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.Threading
open System.Threading.Tasks

let load (name: string) (milliseconds: int) =
    task {
        do! Task.Delay(milliseconds)
        return name + " page"
    }

let main =
    task {
        use source = new CancellationTokenSource(20)
        try
            let! page = (load "news" 5000).WaitAsync(source.Token)
            printfn "%s" page
        with :? OperationCanceledException ->
            printfn "gave up"
    }

main.Wait()
```

It prints `gave up`. With a limit of 6000 instead of 20, it prints `news page`.

`WaitAsync` only stops the **waiting**. The request itself goes on in the background. If the
operation takes a token of its own, as `Task.Delay` and many methods in this library do, pass the
token there, so that the operation stops too.

In zero mode this C# example keeps about 1 KB per call. Keep the memory alive until
`Load` finishes, even if the caller has already printed `gave up`. The SDK refuses
`WaitAsync` inside `Temporary.Open()` for this reason.

.NET also has `WaitAsync(timeout)` without a token. That form is not there yet. A token source
with a time does the same, as above. So does `Task.WhenAny`, which returns the task that is done
first:

```csharp no-sample
Task<string> page = Load("news", 5000);
Task first = await Task.WhenAny(page, Task.Delay(20));
Console.WriteLine(first == page ? page.Result : "gave up");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let page = load "news" 5000
let! first = Task.WhenAny(page, Task.Delay(20))
if obj.ReferenceEquals(first, page) then printfn "%s" page.Result
else printfn "gave up"
```

`WhenAny` also leaves tasks in memory in zero mode. The slower task can still be running.
Wait for both tasks before freeing their memory. If you control the operation, you can
often use a single wait instead.

<a id="free-what-a-timeout-leaves-behind"></a>

### Free what a timeout leaves behind

If you make the same request over and over, give each call a time limit and its own temporary
memory. The call must finish using that memory before it returns. The examples below need a
**newer build than SDK 0.27.0** and a native target with [fibers](use-fibers.html).
Use `System`, `System.Threading` and `System.Threading.Tasks` in the examples.

#### In an async function

Here the request takes 50 milliseconds. To simulate it, `Load` waits for 50 milliseconds or
the given limit, whichever is shorter. It checks the clock again when it resumes, since another
fiber may have kept it waiting. A timeout returns zero. A successful call returns the length
of the page, so the string can be freed in either case.

<!-- sample: sdk/test/fixtures/temporarywaits/Program.cs load -->
```csharp
static async Task<int> Load(int limit)
{
    if (limit <= 0) return 0;
    long start = Environment.TickCount64;
    string page = "news page".ToUpperInvariant();
    await Temporary.Delay(limit < 50 ? limit : 50);
    if (Environment.TickCount64 - start >= limit) return 0;
    return page.Length;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarywaits/Program.fs load -->
```fsharp no-check reason="the temporary_waits SDK test builds and runs it"
let load (limit: int) = task {
    if limit <= 0 then return 0
    else
        let start = Environment.TickCount64
        let page = "news page".ToUpperInvariant()
        do! Temporary.Delay(if limit < 50 then limit else 50)
        if Environment.TickCount64 - start >= int64 limit then return 0
        else return page.Length
}
```

Create one [`Temporary.AsyncHandler`](../../memory/temporary/temporary-async.html) for the whole batch.
Await each call before starting the next. The handler frees the page after each call.

<!-- sample: sdk/test/fixtures/temporarywaits/Program.cs request -->
```csharp
static async Task<int> ReadPages()
{
    var load = new Temporary.AsyncHandler(Load);
    int first = await load.RunAsync(20);
    int second = await load.RunAsync(2000);
    return first + second;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarywaits/Program.fs request -->
```fsharp no-check reason="the temporary_waits SDK test builds and runs it"
let readPages () = task {
    let handler = Temporary.AsyncHandler(fun limit -> load limit)
    let! first = handler.RunAsync(20)
    let! second = handler.RunAsync(2000)
    return first + second
}
```

With a 20 ms limit the first call returns zero. The second has two seconds, so it normally
returns 9. In a server, keep the handler outside the request loop.

[`Temporary.Delay`](../../memory/temporary/temporary-async.html#wait-for-a-time) starts its timer
when you await it. Canceling the handler during a delay still leaves it waiting for that timer.
For a real network request, the operation itself needs to honor the deadline. A delay alone
can't interrupt it.

#### In a fiber

If the work runs in small steps, check the time left before each step. Here each part takes
10 milliseconds. A different fiber can also cancel the wait by calling `Cancel()` on the
source that supplied `stop`.

<!-- sample: sdk/test/fixtures/temporarywaits/Program.cs news -->
```csharp
static void PrintNews(string name, int limit, CancellationToken stop)
{
    using var scope = Temporary.Open();
    long start = Environment.TickCount64;
    string page = name + " page";
    for (int part = 0; part < 5; part++)
    {
        long left = limit - (Environment.TickCount64 - start);
        if (left <= 0 || !Fiber.Sleep(left < 10 ? left : 10, stop) ||
            Environment.TickCount64 - start >= limit)
        {
            Console.WriteLine("gave up");
            return;
        }
    }
    Console.WriteLine(page);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarywaits/Program.fs news -->
```fsharp no-check reason="the temporary_waits SDK test builds and runs it"
let printNews (name: string) (limit: int) (stop: CancellationToken) =
    use scope = Temporary.Open()
    let start = Environment.TickCount64
    let page = name + " page"
    let mutable part = 0
    let mutable waiting = true
    while waiting && part < 5 do
        let left = int64 limit - (Environment.TickCount64 - start)
        waiting <-
            left > 0L &&
            Fiber.Sleep((if left < 10L then left else 10L), stop) &&
            Environment.TickCount64 - start < int64 limit
        if waiting then part <- part + 1
    Console.WriteLine(if waiting then page else "gave up")
```

Run this function [in a fiber](use-fibers.html#free-what-a-fiber-makes). With the name
`"news"` and a limit of 1 millisecond it prints `gave up`. With 2000 milliseconds and no
cancellation it normally prints `news page`. The [temporary scope](../../memory/temporary/temporary-scopes.html)
frees the page on both paths. No task is left running after the timeout.

## Stop a loop

A loop that does many small steps can look at the token between two steps. Then nothing is thrown,
and the loop can finish cleanly and return what it has done so far:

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

The caller decides when the loop ends. This one lets it work for 30 milliseconds:

```csharp no-sample
using var stop = new CancellationTokenSource(30);
int steps = await Work(stop.Token);
Console.WriteLine($"{steps} steps");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
use stop = new CancellationTokenSource(30)
let! steps = work stop.Token
printfn "%d steps" steps
```

Each `Task.Delay` makes a new task. For a long async loop, use
[`PeriodicTimer.WaitForNextTickAsync`](async-memory.html#what-waiting-costs) to avoid a new
task each round.

If you're running on a fiber, you can also free the timer when the loop ends. Replace the
async `Work` above with this ordinary function and call it without `await`. It needs a newer
build than SDK 0.27.0.

<!-- sample: sdk/test/fixtures/temporarywaits/Program.cs work -->
```csharp
static int Work(CancellationToken stop)
{
    using var scope = Temporary.Open();
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(5));
    int steps = 0;
    while (!stop.IsCancellationRequested && timer.WaitForNextTick())
        if (!stop.IsCancellationRequested) steps++;
    return steps;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarywaits/Program.fs work -->
```fsharp no-check reason="the temporary_waits SDK test builds and runs it"
let work (stop: CancellationToken) =
    use scope = Temporary.Open()
    use timer = new PeriodicTimer(TimeSpan.FromMilliseconds(5.0))
    let mutable steps = 0
    while not stop.IsCancellationRequested && timer.WaitForNextTick() do
        if not stop.IsCancellationRequested then steps <- steps + 1
    steps
```

The scope owns the timer. `WaitForNextTick()` lets other fibers run, and the loop checks for
cancellation again before counting the tick. It may take until the next tick to notice a
stop request. Use the default clock and keep the timer local. An asynchronous tick or a
custom clock could keep a reference to the timer after the scope closes.

To stop it at another moment, for example when the user presses a key, make the source without a
time and call `stop.Cancel()` there.

<a id="cancel-a-fibers-wait"></a>

## Cancel a fiber's wait

A [fiber](use-fibers.html) is a function that can pause while others run on the same thread. Its
waits take a token too, and they never throw. They return `false` instead:

- `Fiber.Sleep(ms, token)` returns `true` if it slept the whole time, and `false` if it was
  canceled.
- `channel.Receive(out value, token)` on a
  [`FiberChannel`](use-channels.html#pass-values-through-channels) returns `false` if it was
  canceled. It also returns `false` when the channel is closed and empty, so look at the token to
  know which it was.

To repeat a cancelable sleep, pass in the caller's token. With a newer build than SDK 0.27.0
you can put the sleep in a temporary scope.

<!-- sample: sdk/test/fixtures/temporarywaits/Program.cs pause -->
```csharp
static bool Pause(int milliseconds, CancellationToken stop)
{
    using var scope = Temporary.Open();
    return Fiber.Sleep(milliseconds, stop);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarywaits/Program.fs pause -->
```fsharp no-check reason="the temporary_waits SDK test builds and runs it"
let pause (milliseconds: int) (stop: CancellationToken) =
    use scope = Temporary.Open()
    Fiber.Sleep(int64 milliseconds, stop)
```

On a fiber, `Fiber.Sleep` removes its wake callback before returning. The scope then frees the
objects made for that wait. If the token was already canceled, `Pause` returns `false` immediately.
Outside a fiber the token is checked only before sleeping.

Use one source for all waits that should stop together and cancel it from another fiber on
the same thread. A canceled token stays canceled. If you create a new source outside the
scope for every wait, those sources still take up memory.

## What works as in .NET, and what doesn't

- `Cancel`, `CancelAfter`, `Register` and linked token sources work, and so do the token
  parameters of `Task.Delay`, `Task.Run` and `WaitAsync`.
- `Task.Run` and [`Task.RunOnThread`](use-threads.html#run-a-blocking-call-on-another-thread) look at the token only before the
  work starts. Work that is already running has to look at the token itself.
- After you cancel a long `Task.Delay`, `Fiber.Run` doesn't wait for the rest of the delay.
- Cancellation needs a method that can wait, so on WebAssembly only tokens that you check yourself
  are useful ([Limits](use-async-and-await.html#limits)).

To test a timeout without waiting for it, [use a clock that your test
controls](use-timers.html#use-another-clock).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- Cancellation is in `lib/Cancellation.cs`. `samples/Tasks.cs` and `samples/Fibers.fs` test it.
- Run `sdk/test/run.sh temporary_waits` to test the temporary examples in C# and F#.
