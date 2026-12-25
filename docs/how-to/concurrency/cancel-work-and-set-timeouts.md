---
title: Cancel work and set timeouts
index: 7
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

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../errors/without-catch-blocks.html).

</div>

<div class="lang-text" data-lang="fsharp">

A handler directly inside `task { }` or `async { }`, as here, works in SDK 0.27.0 too. Any other handler needs a newer
SDK. In 0.27.0, [`with` and `finally` never run](../errors/without-catch-blocks.html) there.

</div>

After about 20 milliseconds it prints `canceled`.

- `new CancellationTokenSource(20)` makes a source that cancels by itself after 20 milliseconds.
- `cts.Token` is the token. `Task.Delay` watches it and ends early when it is canceled.
- `OperationCanceledException` is the exception to catch. `Task.Delay` really throws a
  `TaskCanceledException`, which is a special kind of it.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The source and the task stay in memory, although `using`
disposes the source. Run it in a function with an [object scope](#free-what-a-timeout-leaves-behind).

</div>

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again**, about 1 KB per call in C#. You can't free that memory
at once either, because `Load` still uses it in the background. Pass the token to the operation, as
[below](#free-what-a-timeout-leaves-behind).

</div>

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

<div class="leak-note">

⚠️ **This leaks too if it runs again and again.** Here nothing stops the loser, so prefer a token that the
operation itself gets, as in the next section.

</div>

<a id="free-what-a-timeout-leaves-behind"></a>

### Free what a timeout leaves behind

Zero has no garbage collector. So the source, the tasks and the page of every request stay in memory
until the program ends. A program that asks a server every few seconds should free them.

To do that, open an [object scope](../../concepts/glossary.html#object-scope) in
an ordinary function. While it is open, all new objects go into an
[arena](../../concepts/glossary.html#arena), a block of memory that the caller made before.
When it closes, they are freed. By then the work must have **ended**, not only the waiting. So `Load`
now takes the token and stops when it is canceled:

```csharp no-sample
static void PrintNews(Arena work, int limit)
{
    Arena.ObjectScope scope;
    // SAFETY: the token ends the wait, so the task ends in the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        using var source = new CancellationTokenSource(limit);
        try
        {
            Console.WriteLine(Load("news", 50, source.Token)
                .GetAwaiter().GetResult());
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("gave up");
        }
    }   // the source, the task and the page are freed here
}

static async Task<string> Load(
    string name, int milliseconds, CancellationToken token)
{
    await Task.Delay(milliseconds, token);
    return $"{name} page";
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let load (name: string) (milliseconds: int) (token: CancellationToken) =
    task {
        do! Task.Delay(milliseconds, token)
        return name + " page"
    }

// Prints the page, or says that it took too long.
let tryPrint (limit: int) =
    use source = new CancellationTokenSource(limit)
    try
        printfn "%s" ((load "news" 50 source.Token).GetAwaiter().GetResult())
    with :? OperationCanceledException ->
        printfn "gave up"

[<Safety "the token ends the wait, so the task ends in the scope">]
let printNews (work: Arena) (limit: int) =
    arena work {
        tryPrint limit
    }   // the source, the task and the page are freed here
```

```csharp no-sample
Arena work = Arena.Create(16 * 1024);     // once, before any loop
PrintNews(work, 20);      // gave up
PrintNews(work, 200);     // news page
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let work = Arena.Create(16un * 1024un)     // once, before any loop
printNews work 20      // gave up
printNews work 200     // news page
```

A hundred calls leave nothing on the heap.

- `.Result` waits like `await`, but in an ordinary function. A scope can't stay open across an
  `await`.
- In F#, `arena { }` can't contain a `try ... with`, so `tryPrint` is a function of its own.
- Don't use `WaitAsync` or `WhenAny` for a timeout inside the scope. They give up while the work goes
  on, and it would then use freed memory.
- If the request itself can fail, catch its exception in the same place. Don't let an exception
  [leave the scope](async-memory.html#wait-inside-an-object-scope).
- Calls that use the same arena must run one after another, or the program crashes. Give each task,
  fiber or thread that calls the function
  [an arena of its own](async-memory.html#wait-inside-an-object-scope).

SDK 0.27.0 doesn't accept `Task.Delay` in a [temporary scope](../memory/temporary-async.html)
(`ZERO036`), so this example uses an arena.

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

<div class="leak-note">

⚠️ **The loop leaks a little in every round**, because each `Task.Delay` is a new task. If it runs for a
long time, wait with a [`PeriodicTimer`](async-memory.html#what-waiting-costs), which allocates nothing
per round. If you start such a loop again and again, run it in an
[object scope](#free-what-a-timeout-leaves-behind).

</div>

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
