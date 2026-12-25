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
        for (int d = 2; d <= n / d && prime; d++)
            prime = n % d != 0;
        if (prime)
            count++;
    }
    return count;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
open System
open System.Threading.Tasks

let isPrime n =
    let mutable d = 2
    while d <= n / d && n % d <> 0 do
        d <- d + 1
    d > n / d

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

For repeated calls, open a [temporary scope](../memory/temporary-scopes.html)
before starting the worker. Read its result inside the scope. The worker
has finished by then, so Zero can free the task and the function object.
Only the count leaves the scope.

Native Zero builds newer than SDK 0.27.0 check this pattern for a worker
that reads captured integers, does arithmetic and returns an `int`. Use
the prime counter above and put the following function outside your
async code.

<!-- sample: sdk/test/fixtures/temporarythreads/Program.cs primes -->
```csharp
static int PrimesBelow(int limit)
{
    using (Temporary.Open())
    {
        int n = limit;
        var primes = Task.RunOnThread(() => CountPrimes(n));
        return primes.Result;
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarythreads/Program.fs primes -->
```fsharp no-check reason="the temporary_threads SDK test builds and runs it"
let primesBelow limit =
    use scope = Temporary.Open()
    let primes = Task.RunOnThread(fun () -> countPrimes limit)
    primes.Result
```

Call `PrimesBelow(3_000_000)` in C# or `primesBelow 3_000_000` in F#.
Both return `216816`. After the first call starts the worker pool, a
hundred more calls leave the heap the same size. Other fibers can run
while `.Result` waits.

<div class="lang-text" data-lang="csharp">

Keep `int n = limit;` inside the braces. Capturing the parameter directly
would create the object that holds it before the scope opens.

</div>

The SDK checks that you read `.Result` immediately on the task you
started. Dropping the task, waiting on a different one or branching
around the wait leaves the worker free to use reclaimed memory.

The scope covers only the calling thread. For a worker that needs its
own storage, see [Give each thread its own arena](protect-shared-data.html#give-each-thread-its-own-arena).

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

The code after the `await` runs on your own thread. Receiving the number
doesn't mean the worker has returned. It can still be inside `SetResult`.

### Free the source and the worker together

For repeated calls where you start the worker yourself, use the same
[temporary scope](#free-what-a-call-leaves-behind) for both tasks. First
wait for the worker to return. Then read the source's result so that
your thread has taken it out of the inbox.

<!-- sample: sdk/test/fixtures/temporarythreads/Program.cs answer -->
```csharp
static int GetAnswer()
{
    using (Temporary.Open())
    {
        var source = new ThreadCompletionSource<int>();
        var worker = Task.RunOnThread(() => source.SetResult(42));
        worker.Wait();
        return source.Task.Result;
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarythreads/Program.fs answer -->
```fsharp no-check reason="the temporary_threads SDK test builds and runs it"
let getAnswer () =
    use scope = Temporary.Open()
    let source = ThreadCompletionSource<int>()
    let worker = Task.RunOnThread(fun () -> source.SetResult(42))
    worker.Wait()
    source.Task.Result
```

This checked example sends a constant integer from a single worker.
If a C library owns the thread, keep the source outside the temporary
scope until the library guarantees it has finished using the source.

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
- `sdk/test/run.sh temporary_threads` runs the checked C# and F# examples.
