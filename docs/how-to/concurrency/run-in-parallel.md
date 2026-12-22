---
title: Run a loop on every processor
index: 3
---

# Run a loop on every processor

You have a loop that calculates for a long time, and only one processor core is busy. If the steps
of the loop don't need each other's results, `Parallel.For` can share them out to all cores, so
the loop is done sooner. On this page you'll write such a loop, collect its results, and learn
when it helps.

`Parallel.For` is for **calculating**. If your program mostly waits for a server or a timer, more
cores don't help. Use [`async` and `await`](use-async-and-await.html) then.

<a id="spread-a-loop"></a>

## Your first parallel loop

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

## Add to one total from every step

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

## Other forms of the loop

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

### Cancel a loop

Put a [cancellation token](cancel-work-and-set-timeouts.html) into the options: `new
ParallelOptions { CancellationToken = token }`. When the token is canceled, the loop starts no new
steps, waits for the steps that are running, and then throws an `OperationCanceledException`. An
exception ends the program in [zero mode](../../concepts/glossary.html#zero-mode), so put the loop
inside a [`Catch.Run`](../../concepts/glossary.html#catch.run) if you want to go on after it.

### Pass data in instead of capturing it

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

## When it is worth it

Starting threads takes time, and `Parallel.For` starts them for each loop. For a loop that is over
in a moment, a plain `for` is faster. So measure both with the amount of work you really have.

You don't need to cut the work into equal parts. Steps are handed out a few at a time, and a
thread that finishes early takes more. In one measurement on a Mac with 8 cores, a loop with
uneven steps ran 6.5 times faster than a plain `for`.

Don't write to the console from inside the loop. Output from several threads arrives in any order.
Save the results, as the first example does, and print them after the loop.

<a id="run-a-query-on-every-processor"></a>

## Run a query on every processor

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
uses. [Use every processor](../memory/speed-up-a-query.html#use-every-processor) says which collections
it accepts and when it is worth it.

## Mistakes to avoid

- **An exception in one step ends the whole program**, whichever thread it is on. .NET would
  collect such exceptions in an `AggregateException`. A `Catch.Run` around the loop doesn't help.
  Put a `Catch.Run` inside the function that may fail.
- **Don't add to one `List<T>`, `Dict` or other collection from several threads.** Items get lost
  or worse. Use an array with a place for each step, or [protect the
  collection](protect-shared-data.html).
- **Don't use an [arena](../../concepts/glossary.html#arena) from several threads.** An arena is a
  block of memory that your program hands out in pieces. [Give each thread its
  own](protect-shared-data.html#give-each-thread-its-own-arena).

## Where it runs

| Target | What `Parallel.For` and `AsParallel()` do |
|---|---|
| Linux, macOS, Windows, Android, the iOS simulator | Use a system thread on each processor |
| .NET (`ZeroTarget=dotnet`) | Use threads |
| WebAssembly, DOS, UEFI, microcontrollers | Run everything on one thread, with the same results. (UEFI starts a program on one processor, so `Parallel.ProcessorCount` is 1.) |
| Commodore 64, Commander X16 | There is no `Parallel.For`. A parallel query runs in one piece on the only processor |

There are no loop-state overloads (`Break`, `Stop`), no custom task schedulers and no
`AggregateException`. On a real Pico 2 board, the second core has an API of its own ([Use the Pico
2's second core](../platforms/use-the-second-core.html)).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `Parallel` is in `lib/Threads.cs`, and parallel queries are in `lib/SeqParallel.cs`.
- `samples/Threads.cs` tests the loops.
