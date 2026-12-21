---
title: Cancel work and set timeouts
index: 2
---

# Cancel work and set timeouts

A server doesn't answer, or the user no longer needs the result. You want your program to stop
waiting and go on. On this page you'll give up on a slow operation after some time, and stop a
loop from outside.

The classes are the ones you know from .NET: a `CancellationTokenSource` sends the request to
stop, and a `CancellationToken` receives it. One thing is different, and it matters: **a `catch`
block never runs in [zero mode](../../concepts/glossary.html#zero-mode)**, so you can't catch the
cancellation. You ask the task afterwards whether it was canceled.

<a id="cancel"></a>

## Cancel a wait

This code starts a wait of 10 seconds and cancels it after 20 milliseconds:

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

After about 20 milliseconds the C# code prints `canceled: True`, and the F# code prints `canceled:
true`.

- `new CancellationTokenSource(20)` makes a source that cancels by itself after 20 milliseconds.
- `cts.Token` is the token. `Task.Delay` watches it and ends early when it is canceled.
- `ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing)` tells `await` not to throw if the task
  was canceled or failed. .NET has had it since version 8. Here you need it every time you await a
  task that may be canceled.
- `pause.IsCanceled` then tells you what happened.

If you write a plain `await pause` instead, the cancellation is thrown as an exception, and
because nothing can catch it, the whole program ends:

```text
Unhandled exception: A task was canceled.
```

The same happens with `Wait()`, `.Result` and `ThrowIfCancellationRequested`. To allow such an
exception, for example in code that you ported and don't want to change, put the call inside
[`Catch.RunAsync`](use-async-and-await.html#errors-in-tasks). It returns the exception as a value.

## Give up after some time

Often the operation is a method of your own that knows nothing about tokens. `WaitAsync(token)`
wraps its task: you get a second task that ends when the first one does, or when the token is
canceled. Here `Load` stands for a slow request of 5 seconds, and we wait at most 20 milliseconds:

```csharp no-sample
using System;
using System.Threading;
using System.Threading.Tasks;

using var source = new CancellationTokenSource(20);
Task<string> page = Load("news", 5000).WaitAsync(source.Token);

// SuppressThrowing is for a Task without a result, so convert it.
await ((Task)page).ConfigureAwait(
    ConfigureAwaitOptions.SuppressThrowing);
Console.WriteLine(page.IsCanceled ? "gave up" : page.Result);

static async Task<string> Load(string name, int milliseconds)
{
    await Task.Delay(milliseconds);
    return $"{name} page";
}
```

<div class="fs-alt"></div>

```fsharp no-check reason="a zero program, built and run by hand with SDK 0.27.0" no-sample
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
        let page = (load "news" 5000).WaitAsync(source.Token)

        // SuppressThrowing is for a Task without a result: convert it.
        do! (page :> Task).ConfigureAwait(
                ConfigureAwaitOptions.SuppressThrowing)
        if page.IsCanceled then printfn "gave up"
        else printfn "%s" page.Result
    }

main.Wait()
```

It prints `gave up`. With a limit of 6000 instead of 20, it prints `news page`.

The conversion to `Task` is needed because `SuppressThrowing` can't be used on a `Task<T>`, as in
.NET. If the task was canceled, there would be no result to give back.

`WaitAsync` only stops the **waiting**. The request itself goes on in the background. If the
operation takes a token of its own, as `Task.Delay` and many methods in this library do, pass the
token there, so that the operation stops too.

.NET also has `WaitAsync(timeout)` without a token. That form is not there yet. A token source
with a time does the same, as above. So does `Task.WhenAny`, which returns the task that is done
first:

```csharp no-sample
Task<string> page = Load("news", 5000);
Task first = await Task.WhenAny(page, Task.Delay(20));
Console.WriteLine(first == page ? page.Result : "gave up");
```

<div class="fs-alt"></div>

```fsharp no-check reason="a zero program, built and run by hand with SDK 0.27.0" no-sample
let page = load "news" 5000
let! first = Task.WhenAny(page, Task.Delay(20))
if obj.ReferenceEquals(first, page) then printfn "%s" page.Result
else printfn "gave up"
```

## Stop a loop

A loop that does many small steps can look at the token between two steps. Nothing is thrown then,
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

```fsharp no-check reason="a zero program, built and run by hand with SDK 0.27.0" no-sample
use stop = new CancellationTokenSource(30)
let! steps = work stop.Token
printfn "%d steps" steps
```

To stop it at another moment, for example when the user presses a key, make the source without a
time and call `stop.Cancel()` there.

## Cancel a fiber's wait

A [fiber](use-fibers.html) is a function that can pause while others run on the same thread. Its
waits take a token too, and they never throw. They return `false` instead:

- `Fiber.Sleep(ms, token)` returns `true` if it slept the whole time, and `false` if it was
  canceled.
- `channel.Receive(out value, token)` on a
  [`FiberChannel`](use-channels.html#pass-values-through-channels) returns `false` if it was
  canceled. It also returns `false` when the channel is closed and empty, so look at the token to
  know which it was.

## What works as in .NET, and what doesn't

- `Cancel`, `CancelAfter`, `Register` and linked token sources work, and so do the token
  parameters of `Task.Delay`, `Task.Run` and `WaitAsync`.
- `Task.Run` and [`Task.RunOnThread`](run-a-blocking-call.html) look at the token only before the
  work starts. Work that is already running has to look at the token itself.
- After you cancel a long `Task.Delay`, `Fiber.Run` doesn't wait for the rest of the delay.
- Cancellation needs a method that can wait, so on WebAssembly only tokens that you check yourself
  are useful ([Limits](use-async-and-await.html#limits)).

To test a timeout without waiting for it, [use a clock that your test
controls](use-timers.html#use-another-clock).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- Cancellation is in `lib/Cancellation.cs`. `samples/Tasks.cs` and `samples/Fibers.fs` test it.
