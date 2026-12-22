---
title: Run a blocking call on another thread
index: 4
---

# Run a blocking call on another thread

One call in your program is slow, and it can't be awaited: a function in a C library, for example,
or one long calculation. While it runs, everything else in the program stops, because all your
[async methods](use-async-and-await.html) and [fibers](use-fibers.html) share one thread.
`Task.RunOnThread` moves that call to another thread, so the rest goes on.

This is what `Task.Run` does in .NET. Here `Task.Run` stays on the same thread, so it doesn't help
with such a call.

<a id="run-a-blocking-call-on-another-thread"></a>

## Your first call on another thread

Counting the primes below 3 million takes a while. This program does it on another thread, and
prints a line every 10 milliseconds in the meantime:

```csharp no-sample
using System;
using System.Threading.Tasks;

Task<int> primes = Task.RunOnThread(() => CountPrimes(3_000_000));
for (int i = 1; i <= 3; i++)
{
    await Task.Delay(10);
    Console.WriteLine($"still running {i}");
}
int count = await primes;
Console.WriteLine($"{count} primes");

static int CountPrimes(int limit)
{
    int count = 0;
    for (int n = 2; n < limit; n++)
    {
        bool prime = true;
        for (int d = 2; d * d <= n && prime; d++)
            prime = n % d != 0;
        if (prime)
            count++;
    }
    return count;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
open System.Threading.Tasks

let isPrime n =
    let mutable d = 2
    while d * d <= n && n % d <> 0 do
        d <- d + 1
    d * d > n

let countPrimes limit =
    let mutable count = 0
    for n in 2 .. limit - 1 do
        if isPrime n then count <- count + 1
    count

let main =
    task {
        let primes = Task.RunOnThread(fun () -> countPrimes 3_000_000)
        for i in 1 .. 3 do
            do! Task.Delay(10)
            printfn "still running %d" i
        let! count = primes
        printfn "%d primes" count
    }

main.Wait()
```

It prints:

```text
still running 1
still running 2
still running 3
216816 primes
```

`Task.RunOnThread` starts the call and returns at once with a task. The main program goes on with
its own work, and `await primes` waits for the result only when it is needed.

```text
 your thread                               another thread
 RunOnThread(...) -----------------------> CountPrimes runs here
 other async methods and fibers run        ...
 await primes goes on  <------------------ returns 216816
```

Now use `Task.Run` in place of `Task.RunOnThread`, and look at the difference:

```csharp no-sample
Task<int> primes = Task.Run(() => CountPrimes(3_000_000));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let primes = Task.Run(fun () -> countPrimes 3_000_000)
```

The calculation then runs on your own thread. The first `Task.Delay` lets it start, and it doesn't
stop until it is finished, so the first line appears only after the calculation is over.

<a id="free-what-a-call-leaves-behind"></a>

### Free what a call leaves behind

Each call of `Task.RunOnThread` makes a task and an object for the function. In the program above that
happens once. In a loop it adds up, because Zero has no garbage collector: about 170 bytes per call.

So make the call in an ordinary function that opens an
[object scope](../../concepts/glossary.html#object-scope). While it is open, all new objects of your
thread go into an [arena](../../concepts/glossary.html#arena), a block of memory that
the caller made before. When it closes, they are freed:

```csharp no-sample
static int PrimesBelow(Arena work, int limit)
{
    Arena.ObjectScope scope;
    // SAFETY: the call ends in the block; only a number leaves it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        int n = limit;     // for the lambda, see below
        Task<int> primes = Task.RunOnThread(() => CountPrimes(n));
        return primes.Result;
    }   // the task and the lambda are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
[<Safety "the call ends in the scope; only a number leaves it">]
let primesBelow (work: Arena) limit =
    arena work {
        let primes = Task.RunOnThread(fun () -> countPrimes limit)
        return primes.Result
    }   // the task and the function object are freed here
```

```csharp no-sample
Arena work = Arena.Create(16 * 1024);     // once, before any loop
Console.WriteLine(PrimesBelow(work, 3_000_000));     // 216816
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
open System

let work = Arena.Create(16un * 1024un)     // once, before any loop
Console.WriteLine(primesBelow work 3_000_000)     // 216816
```

A hundred calls leave nothing on the heap. Your other async methods and fibers go on while `.Result`
waits.

<div class="lang-text" data-lang="csharp">

The variable `n` matters. The compiler makes an object for the variables that a lambda uses, at the
place where they are declared. For the parameter `limit` that is before the scope opens, and the
object would stay on the heap, 24 bytes per call.

</div>

- **The scope covers only your own thread.** Objects that the function makes on the other thread go to
  the heap and stay there. Return a number from it, or give the function
  [an arena of its own](protect-shared-data.html#give-each-thread-its-own-arena).
- **Get the result inside the scope.** If the scope closes earlier, the other thread still uses freed
  memory.
- **Calls that use the same arena must run one after another**, or the program crashes. For two calls
  at the same time, use [two arenas](async-memory.html#wait-inside-an-object-scope).

SDK 0.27.0 doesn't accept `Task.RunOnThread` in a [temporary
scope](../memory/temporary-scopes.html) (`ZERO036`), so this example uses an arena.

### Errors in the call

If the call throws, awaiting its task throws the same exception on your thread, as with any other
task. [Catch.RunAsync](use-async-and-await.html#errors-in-tasks) receives it. In a function like
`PrimesBelow`, [catch it inside the scope](async-memory.html#wait-inside-an-object-scope).

## What the call may use

The call runs **at the same time** as your other code. So it must not touch anything that your
other code uses in the meantime: no lists, dictionaries, static variables, tasks, channels or
arenas that they share. The easy way to follow this rule is to pass in what the call needs, and to
return a result. It may create objects with `new` and return them.

If you can't avoid sharing, see [Protect shared data](protect-shared-data.html). `lock` and
`Interlocked` work between threads. `SemaphoreSlim` doesn't: it is for one thread only.

An [`AsyncLocal` value](keep-a-value-per-request.html), such as a request number, doesn't come
along to the other thread. Pass it as an argument.

<a id="complete-a-task-from-another-thread"></a>

## Get a result from a thread you didn't start

Some C libraries start a thread of their own and call one of your functions on it when the work is
done. You want to await that moment. `ThreadCompletionSource` gives you a task that any thread may
complete.

Create it on your own thread and await its `Task` there. The other thread calls `SetResult`. In
this example `RunOnThread` plays the part of the library's thread:

```csharp no-sample
var source = new ThreadCompletionSource<int>();
_ = Task.RunOnThread(() => source.SetResult(42));

int answer = await source.Task;
Console.WriteLine(answer);     // 42
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let source = ThreadCompletionSource<int>()
Task.RunOnThread(fun () -> source.SetResult(42)) |> ignore

let! answer = source.Task
printfn "%d" answer     // 42
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again**, about 290 bytes per call. Do it in a function with an
[object scope](#free-what-a-call-leaves-behind), and wait there for the source's task **and** the task of
`RunOnThread`. If a C library completes the source, make the source outside the scope: you can't know
when the library's thread has finished with it.

</div>

The code after the `await` runs on your own thread, not on the thread that called `SetResult`.

You may know `TaskCompletionSource` from .NET, which does this for any thread. Here it works only
on the thread that created it. If another thread completes it, the program stops:

```text
TaskCompletionSource: completed from another thread than the one that made it; use ThreadCompletionSource (lib/ThreadCompletion.cs), which any thread may complete
```

- **Complete or cancel every source that you create.** While one is open, `Fiber.Run` keeps
  waiting for it, and the program doesn't end.
- Only the first call to `SetResult` or `SetCanceled` counts. A second one stops the program. If
  two threads may both try, use `TrySetResult` or `TrySetCanceled`, which return `false` for the
  second.

## Details

- You can pass a [cancellation token](cancel-work-and-set-timeouts.html). It is checked once,
  before the call starts. A running call can't be stopped from outside.
- `Fiber.Run` doesn't return while such calls are still running.
- The first call starts a thread, which is then kept and used again. When all threads are busy, a
  new one starts, up to 64. After that, calls wait until a thread is free.
- To use all processors for one large calculation, use [`Parallel.For`](run-in-parallel.html)
  instead.

## Where it runs

| Target | What `Task.RunOnThread` does |
|---|---|
| Linux, macOS, Windows, Android, the iOS simulator | Runs the call on another system thread |
| .NET (`ZeroTarget=dotnet`) | Uses another thread |
| DOS, UEFI, microcontrollers | There is only one thread. The call runs at once, before `RunOnThread` returns, so nothing else runs in the meantime |
| Commodore 64, Commander X16 | No threads |
| WebAssembly | Not available, because a program [can't wait for a task](use-async-and-await.html#limits) there |

## How a result comes back

The other thread doesn't complete the task itself. It puts the result into a list, the inbox, that
belongs to the thread that made the source, and wakes that thread through a pipe if it is asleep.
`Fiber.Run` then takes the result out, completes the task, and continues the code that waits for
it. During a burst of results, `Fiber.Run` looks into the inbox for a short time before it goes to
sleep, so that not every result has to wake it.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `Task.RunOnThread` is in `lib/ThreadTasks.cs` and `ThreadCompletionSource` in
  `lib/ThreadCompletion.cs`. `samples/Tasks.cs` and `samples/Fibers.fs` test both.
