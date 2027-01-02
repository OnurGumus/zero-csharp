---
title: Use several threads
index: 8
---

# Use several threads

Async methods and fibers take turns on one thread, which is right for work that waits. Two kinds of work need more
threads:

- [A long calculation](#run-a-loop-on-every-processor), which can use every processor. `Parallel.For` works as in
  .NET.
- [A call that blocks](#run-a-blocking-call-on-another-thread), such as a function of a C library that takes a second
  and would stop all the other tasks.

Other threads must not change your data at the same time. [Protect shared data](protect-shared-data.html) shows how
to make that safe.

## Run a loop on every processor

You have a loop that calculates for a long time, and only one processor core is busy. If the steps
of the loop don't need each other's results, `Parallel.For` can share them out to all cores, so
the loop is done sooner. Here you'll write such a loop, collect its results, and learn
when it helps.

`Parallel.For` is for **calculating**. If your program mostly waits for a server or a timer, more
cores don't help. Use [`async` and `await`](use-async-and-await.html) then.

<a id="spread-a-loop"></a>

### Your first parallel loop

This program counts the prime numbers below 8 million. It cuts the range into eight blocks of one
million numbers, and each step of the loop counts one block:

```csharp no-sample
using System;
using System.Threading.Tasks;

const int Blocks = 8, Size = 1_000_000;
int[] counts = new int[Blocks];

Parallel.For(0, Blocks, i =>
{
    counts[i] = CountPrimes(i * Size, (i + 1) * Size);
});

int total = 0;
foreach (int count in counts)
    total += count;
Console.WriteLine($"{total} primes below {Blocks * Size}");

static int CountPrimes(int from, int to)
{
    int count = 0;
    for (int n = Math.Max(from, 2); n < to; n++)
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
    n >= 2 && d * d > n

let countPrimes first last =
    let mutable count = 0
    for n in first .. last do
        if isPrime n then count <- count + 1
    count

let blocks, size = 8, 1_000_000
let counts: int[] = Array.zeroCreate blocks

Parallel.For(0, blocks, fun i ->
    counts[i] <- countPrimes (i * size) ((i + 1) * size - 1))
|> ignore

let mutable total = 0
for count in counts do
    total <- total + count
printfn "%d primes below %d" total (blocks * size)
```

It prints:

```text
539777 primes below 8000000
```

`Parallel.For(0, Blocks, ...)` calls the function once for each `i` from 0 to 7, as an ordinary
`for` would. The difference is that several calls run at the same time, each on its own system
thread. The order of the calls isn't fixed. `Parallel.For` returns when all of them are done, so
the code after it can safely read `counts`.

```text
 Parallel.For on four processors

 your thread:  one step | the next free step | ...
 thread 2:     one step | the next free step | ...
 thread 3:     one step | the next free step | ...
 thread 4:     one step | the next free step | ...
               all steps done --> Parallel.For returns
```

Each call writes only to **its own place** in the array, `counts[i]`. That is what makes the loop
correct. Two threads never write to the same memory, so nothing has to be protected. The sum is
calculated after the loop, on one thread.

### Add to one total from every step

What if every step adds to the same variable? This looks right, but it gives a wrong and changing
result:

```csharp no-sample
int count = 0;
Parallel.For(0, 1_000_000, i => count++);     // wrong
Console.WriteLine(count);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
// A lambda can't change a "let mutable", so use an array of one.
let count = [| 0 |]
Parallel.For(0, 1_000_000, fun _ ->
    count[0] <- count[0] + 1) |> ignore     // wrong
printfn "%d" count[0]
```

One run of the C# code printed `750618` instead of `1000000`. `count++` is really three actions:
read the value, add one, write it back. If two threads read the same value at the same time, both
write back the same number, and one of the two additions is lost.

`Interlocked.Increment` does the three actions as one, so no other thread can come between them:

```csharp no-sample
int count = 0;
Parallel.For(0, 1_000_000, i => Interlocked.Increment(ref count));
Console.WriteLine(count);     // 1000000
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let count = [| 0 |]
Parallel.For(0, 1_000_000, fun _ ->
    Interlocked.Increment(&count[0]) |> ignore) |> ignore
printfn "%d" count[0]     // 1000000
```

`Interlocked` is in `System.Threading`. `Interlocked.Add` adds any number. If the threads share
more than a number, for example a list, they need a
[lock](protect-shared-data.html#lock-shared-data).

### Other forms of the loop

`Parallel.ForEach` runs a function for each item of a collection, and `Parallel.Invoke` runs a few
different functions. `ParallelOptions` limits the number of threads. This C# example uses all
three:

<!-- sample: samples/Threads.cs parallel -->
```csharp
int[] values = new int[100];
ParallelLoopResult loop = Parallel.For(0, values.Length, i => values[i] = i);
int total = 0;
Parallel.ForEach(values, n => Interlocked.Add(ref total, n));
var options = new ParallelOptions { MaxDegreeOfParallelism = 1 };
Parallel.Invoke(options, () => total++, () => total += 2);
```

The first loop fills the array with 0 to 99, and the second adds the numbers up, which gives
4,950. The last line runs two functions with a limit of one thread. They run one after the other
then, so both may change `total` without `Interlocked`, and `total` ends at 4,953.

- `MaxDegreeOfParallelism` is the largest number of threads to use, your own thread included.
- `loop.IsCompleted` is `true` when every step has run.
- `Parallel.ProcessorCount` tells you how many processors there are. It is at least 1 and at most
  64, and one loop uses at most that many threads.
- `ForEach` works with any sequence. If it isn't a list or an array, one thread at a time takes up
  to 16 items from it, and then processes them while another thread takes the next ones.

#### Cancel a loop

Put a [cancellation token](cancel-work-and-set-timeouts.html) into the options: `new
ParallelOptions { CancellationToken = token }`. When the token is canceled, the loop starts no new
steps, waits for the steps that are running, and then throws an `OperationCanceledException`. It is
thrown on the thread that called the loop, so put `try` and `catch` around the loop to go on after
it.

#### Pass data in instead of capturing it

The functions above use variables from around them, such as `counts`. The compiler makes a small
object for this, which is said to *capture* the variables. Zero mode has no garbage collector to
free that object. In a program that runs such loops again and again, use the form that takes the
data as a parameter:

<!-- sample: samples/Threads.cs parallel-for -->
```csharp
// Each iteration writes its own element, so no two threads touch the
// same memory. The lambda is static: what it needs comes as state.
var squares = new Squares { Results = TestData(static () => new long[2000]) };
Parallel.For(0, 2000, squares,
    static (s, i) => s.Results[i] = SlowSquare(i));
```

`squares` is passed to every call as `s`. The word `static` makes the compiler refuse a function
that captures anything by mistake. Such a loop allocates nothing after the first time. `Squares`
is a struct with the array in it, `SlowSquare` calculates a square slowly, and `TestData` is a
helper of this sample that creates the array.

### When it is worth it

Starting threads takes time, and `Parallel.For` starts them for each loop. For a loop that is over
in a moment, a plain `for` is faster. So measure both with the amount of work you really have.

You don't need to cut the work into equal parts. Steps are handed out a few at a time, and a
thread that finishes early takes more. In one measurement on a Mac with 8 cores, a loop with
uneven steps ran 6.5 times faster than a plain `for`.

Don't write to the console from inside the loop. Each line comes out whole, but lines from several threads arrive in any order.
Save the results, as the first example does, and print them after the loop.

<a id="run-a-query-on-every-processor"></a>

### Run a query on every processor

A query over a large span can use all processors too. Add `AsParallel()` after `AsQuery()`, which
is similar to PLINQ in .NET. `many` is a large array of numbers here:

<!-- sample: samples/Queries.cs parallel -->
```csharp
// Each processor runs the query over a chunk of `many`; the chunks'
// sums are then added in order.
long threes = many.AsQuery().AsParallel()
                  .Where(static x => x % 3 == 0)
                  .Select(static x => (long)x * x)
                  .Sum();
```

It adds up the squares of all numbers that can be divided by 3. The functions in the query run on
several threads, so they follow the same rule: they must not change anything that another thread
uses. [Use every processor](../../memory/collections/query-data.html#speed-up-a-query-use-every-processor) says which collections
it accepts and when it is worth it.

### Mistakes to avoid

- **An exception in one step ends the whole program**, whichever thread it is on. .NET would
  collect such exceptions in an `AggregateException`. A `try` around the loop doesn't help. Put the
  [`try` and `catch`](../../errors/recover-from-errors.html) inside the function that may fail.
- **Don't add to one `List<T>`, `Dict` or other collection from several threads.** Items get lost
  or worse. Use an array with a place for each step, or [protect the
  collection](protect-shared-data.html).
- **Don't use an [arena](../../reference/glossary.html#arena) from several threads.** An arena is a
  block of memory that your program hands out in pieces. [Give each thread its
  own](protect-shared-data.html#give-each-thread-its-own-arena).

### Where it runs

| Target | What `Parallel.For` and `AsParallel()` do |
|---|---|
| Linux, macOS, Windows, Android, the iOS simulator | Use a system thread on each processor |
| .NET (`ZeroTarget=dotnet`) | Use threads |
| WebAssembly, DOS, UEFI, microcontrollers | Run everything on one thread, with the same results. (UEFI starts a program on one processor, so `Parallel.ProcessorCount` is 1.) |
| Commodore 64, Commander X16 | There is no `Parallel.For`. A parallel query runs in one piece on the only processor |

There are no loop-state overloads (`Break`, `Stop`), no custom task schedulers and no
`AggregateException`. On a real Pico 2 board, the second core has an API of its own ([Use the Pico
2's second core](../../platforms/microcontrollers/use-pico2-hardware.html#use-the-pico-2s-second-core)).

## Run a blocking call on another thread

One call in your program is slow, and it can't be awaited: a function in a C library, for example,
or one long calculation. While it runs, everything else in the program stops, because all your
[async methods](use-async-and-await.html) and [fibers](use-fibers.html) share one thread.
`Task.RunOnThread` moves that call to another thread, so the rest goes on.

This is what `Task.Run` does in .NET. Here `Task.Run` stays on the same thread, so it doesn't help
with such a call.

<a id="run-a-blocking-call-on-another-thread"></a>

### Your first call on another thread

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

#### Free what a call leaves behind

Each call of `Task.RunOnThread` makes a task and an object for the function. In the program above that
happens once. In a loop it adds up, because Zero has no garbage collector: about 170 bytes per call.

For repeated calls, open a [temporary scope](../../memory/temporary/temporary-scopes.html)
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

#### Errors in the call

If the call throws, awaiting its task throws the same exception on your thread, as with any other
task. [Catch it there](use-async-and-await.html#errors-in-tasks). In a function like
`PrimesBelow`, [catch it inside the scope](async-memory.html#wait-inside-an-object-scope).

### What the call may use

The call runs **at the same time** as your other code. So it must not touch anything that your
other code uses in the meantime: no lists, dictionaries, static variables, tasks, channels or
arenas that they share. The easy way to follow this rule is to pass in what the call needs, and to
return a result. It may create objects with `new` and return them.

If you can't avoid sharing, see [Protect shared data](protect-shared-data.html). `lock` and
`Interlocked` work between threads. `SemaphoreSlim` doesn't: it is for one thread only.

An [`AsyncLocal` value](keep-a-value-per-request.html), such as a request number, doesn't come
along to the other thread. Pass it as an argument.

<a id="complete-a-task-from-another-thread"></a>

### Get a result from a thread you didn't start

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

#### Free the source and the worker together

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

### Details

- You can pass a [cancellation token](cancel-work-and-set-timeouts.html). It is checked once,
  before the call starts. A running call can't be stopped from outside.
- `Fiber.Run` doesn't return while such calls are still running.
- The first call starts a thread, which is then kept and used again. When all threads are busy, a
  new one starts, up to 64. After that, calls wait until a thread is free.
- To use all processors for one large calculation, use [`Parallel.For`](#run-a-loop-on-every-processor)
  instead.

<a id="run-a-blocking-call-where-it-runs"></a>

### Where it runs

| Target | What `Task.RunOnThread` does |
|---|---|
| Linux, macOS, Windows, Android, the iOS simulator | Runs the call on another system thread |
| .NET (`ZeroTarget=dotnet`) | Uses another thread |
| DOS, UEFI, microcontrollers | There is only one thread. The call runs at once, before `RunOnThread` returns, so nothing else runs in the meantime |
| Commodore 64, Commander X16 | No threads |
| WebAssembly | Not available, because a program [can't wait for a task](use-async-and-await.html#limits) there |

### How a result comes back

The other thread doesn't complete the task itself. It puts the result into a list, the inbox, that
belongs to the thread that made the source, and wakes that thread through a pipe if it is asleep.
`Fiber.Run` then takes the result out, completes the task, and continues the code that waits for
it. During a burst of results, `Fiber.Run` looks into the inbox for a short time before it goes to
sleep, so that not every result has to wake it.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `Parallel` is in `lib/Threads.cs`, and parallel queries are in `lib/SeqParallel.cs`.
- `samples/Threads.cs` tests the loops.

- `Task.RunOnThread` is in `lib/ThreadTasks.cs` and `ThreadCompletionSource` in
  `lib/ThreadCompletion.cs`. `samples/Tasks.cs` and `samples/Fibers.fs` test both.
- `sdk/test/run.sh temporary_threads` runs the checked C# and F# examples.
