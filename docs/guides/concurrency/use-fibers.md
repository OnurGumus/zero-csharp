---
title: Use fibers
index: 7
---

# Use fibers

Your program has several things to do that each wait a lot, such as three conversations with three
clients. You would like to write each one as a plain loop that reads, answers and reads again. But
if one loop waits for its client, the other two must not stand still. Give each loop a **fiber**,
and they take turns.

On this page you'll start two fibers, see when they switch, and learn what stops them from sharing
the thread fairly.

<a id="what-a-fiber-is"></a>

## What a fiber is

A fiber is a function that can pause in the middle, let another function run, and later go on from
the same place with the same local variables. .NET's threads can do that too, so compare the two:

- The **operating system** switches threads. It can happen at any moment, and several threads can
  run at once.
- The **program** switches fibers. It happens only where a fiber waits, and one fiber runs at a
  time. All of them share one thread.

Because a fiber is never interrupted between two waits, fibers can use the same variables without
a lock.

An `async` method can do the same with `await`, and async methods run on fibers here. If you
already write `async` code, or the code must also run on .NET, stay with [async and
await](use-async-and-await.html). Fibers are the better choice when the work reads best as a loop
of ordinary calls, or when the program must be very small. Neither makes a calculation faster. For
that, [run a loop on every processor](use-threads.html#run-a-loop-on-every-processor).

<a id="take-turns"></a>

## Your first fibers

Tea takes 30 milliseconds and toast takes 10. Start a fiber for each dish
and let the cooks wait at the same time. Each cook builds a label, uses
it before and after the wait, then frees it.

In a [new Zero project](../../get-started/install-with-dotnet.html), put
this program in `Program.cs` or `Program.fs` and run it with `dotnet run`.
The checked scopes in this guide work with SDK 0.30.0.

<!-- sample: sdk/test/fixtures/temporarydocs/Breakfast.cs meal -->
```csharp
using System;

static void Cook(string name, int milliseconds)
{
    using var scope = Temporary.Open();
    string label = name + " for table 4";
    Console.WriteLine(label + " started");
    Fiber.Sleep(milliseconds);
    Console.WriteLine(label + " ready");
}

static void Meal()
{
    Fiber.Spawn(30, static ms => Cook("tea", ms));
    Fiber.Spawn(10, static ms => Cook("toast", ms));
    Console.WriteLine("both created");
    Fiber.Run();
    Console.WriteLine("all done");
}

Meal();
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Breakfast.fs meal -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
open System

let cook (name: string) (milliseconds: int) =
    use scope = Temporary.Open()
    let label = name + " for table 4"
    Console.WriteLine(label + " started")
    Fiber.Sleep(int64 milliseconds)
    Console.WriteLine(label + " ready")

let tea = Action<int>(cook "tea")
let toast = Action<int>(cook "toast")

let meal () =
    Fiber.Spawn(30, tea) |> ignore
    Fiber.Spawn(10, toast) |> ignore
    Console.WriteLine("both created")
    Fiber.Run()
    Console.WriteLine("all done")

meal ()
```

A typical run looks like this.

```text
both created
tea for table 4 started
toast for table 4 started
toast for table 4 ready
tea for table 4 ready
all done
```

- `Fiber.Spawn(value, function)` schedules the function with the value as
  its argument. Neither cook runs until you call `Fiber.Run()`.
- `Fiber.Sleep` pauses the current cook. While the tea waits, the toast
  starts and usually finishes first.
- `Fiber.Run()` returns when both cooks have finished. That's why
  `all done` comes last.

<a id="free-what-a-fiber-makes"></a>

### Free what a fiber makes

A fiber gives back its stack when it ends. In native Zero, ordinary
objects such as the label can stay in memory until the program exits.
Open a [temporary scope](../../memory/temporary/temporary-scopes.html)
**inside the worker** to free them when the worker returns.

Each cook has its own scope. Finishing the toast frees its label while
the tea still needs its own. The SDK checks that the labels stay inside
the workers. Call `Meal()` in C# or `meal ()` in F# to run the same
two cooks again. The F# program creates its two actions once and reuses them.

When several fibers need the same object, [open a scope around the whole
group](#free-the-log-after-each-run) and keep it open through `Fiber.Run()`.

For a wait you can stop early, [pass a token to `Fiber.Sleep`](cancel-work-and-set-timeouts.html#cancel-a-fibers-wait).
If you manage [arenas](async-memory.html#wait-inside-an-object-scope) by hand, give each
fiber its own arena. Closing one scope in a shared arena can free objects another fiber still needs.

## When a fiber gives up its turn

A fiber keeps the thread until it waits, yields or finishes. Imagine replacing
`Fiber.Sleep` in the cook with a calculation that takes just as long.
The tea would finish before the toast could even start. The
[watchdog example](#find-a-fiber-that-keeps-the-others-waiting) shows
how to spot a calculation that holds the thread for too long.

### Free the log after each run

A long calculation can give the other fibers a turn by calling
`Fiber.Yield()`. It puts the current fiber at the end of the queue.
Here three fibers take turns writing their numbers to one log.

Open the temporary scope in the function that **starts the fibers**.
It owns the log, the nine entries and the action. All three workers
finish before that function prints the log and returns.

Use `System`. In C#, put the class and methods below inside your
`Program` class and call `PrintTurns()` from `Main`. In F#, put the
definitions in your module and call `printTurns ()` after them.

<!-- sample: sdk/test/fixtures/temporarychannels/Program.cs turns -->
```csharp
sealed class Log
{
    public readonly int[] Entries = new int[9];
    public int Started;
    public int Count;
}

static void TakeTurns(Log log)
{
    int id = ++log.Started;
    for (int round = 0; round < 3; round++)
    {
        log.Entries[log.Count++] = id;
        Fiber.Yield();
    }
}

static void PrintTurns()
{
    using var scope = Temporary.Open();
    var log = new Log();
    var worker = new Action<Log>(TakeTurns);
    Fiber.Spawn(log, worker);
    Fiber.Spawn(log, worker);
    Fiber.Spawn(log, worker);
    Fiber.Run();
    for (int i = 0; i < log.Count; i++)
        Console.Write(log.Entries[i]);
    Console.WriteLine();
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarychannels/Program.fs turns -->
```fsharp no-check reason="the temporary_channels SDK test builds and runs it"
type Log() =
    member val Entries: int[] = Array.zeroCreate 9
    member val Started = 0 with get, set
    member val Count = 0 with get, set

let takeTurns (log: Log) =
    log.Started <- log.Started + 1
    let id = log.Started
    for _ in 1 .. 3 do
        log.Entries.[log.Count] <- id
        log.Count <- log.Count + 1
        Fiber.Yield()

let printTurns () =
    use scope = Temporary.Open()
    let log = Log()
    let worker = Action<Log>(takeTurns)
    Fiber.Spawn(log, worker) |> ignore
    Fiber.Spawn(log, worker) |> ignore
    Fiber.Spawn(log, worker) |> ignore
    Fiber.Run()
    for i in 0 .. log.Count - 1 do
        Console.Write(log.Entries.[i])
    Console.WriteLine()
```

Each worker takes its number when it starts. The workers share one
thread, so each finishes writing an entry before another can start.

```text
fiber 1          fiber 2          fiber 3          log
write 1, yield                                     1
                 write 2, yield                    12
                                  write 3, yield   123
write 1, yield                                     1231
```

Each run prints `123123123`. Remove `Fiber.Yield()` and each fiber
finishes its three writes in one turn, giving `111222333`.

Keep the three `Spawn` calls together and follow them immediately with
`Fiber.Run()`. The SDK checks that the fibers finish before the scope
closes. A lone `Spawn` inside a temporary scope fails with `ZERO036`
because the fiber could outlive the log. If you need the log later,
let the caller own it and reset its counters before reusing it.

<a id="what-lets-the-other-fibers-run"></a>

## Which calls let the others run

| The other fibers run during | Everything stops during |
|---|---|
| `Fiber.Sleep`, `Fiber.Yield` | A long loop without `Fiber.Yield` |
| `Send` and `Receive` on a [channel](use-channels.html), `Read` and `Write` on a pipe | Reading a file with the ordinary calls |
| Reading from and writing to a [socket](../network/use-the-network.html) | Reading a line from the keyboard |
| The file calls that [end in `Async`](../system/read-large-files.html#read-and-write-files-with-async-and-await) | A C function that sleeps or waits |
| Waiting for [another program](../system/start-programs.html) to end | |
| `await`, `Wait()` and `.Result` on a task | |
| Waiting for a [`lock`](protect-shared-data.html#locks-between-fibers) that another fiber holds | |

If you need a call from the right column, move it to another thread with
[`Task.RunOnThread`](use-threads.html#run-a-blocking-call-on-another-thread). The other fibers then go on.

<a id="find-a-fiber-that-keeps-the-others-waiting"></a>

## Find a fiber that keeps the others waiting

If one fiber doesn't give up its turn, you get no error. Timers fire late, connections get no
answer, and the program just seems slow. To find the fiber, set a time limit while you test. This
example lets a fiber run for at most 50 milliseconds without waiting,
then deliberately keeps the first fiber busy for 200 milliseconds.
`Clock.Monotonic` counts nanoseconds. The loop works with numbers
and needs no temporary memory.

<!-- sample: sdk/test/fixtures/temporarydocs/Breakfast.cs watchdog -->
```csharp
static void Busy(int milliseconds)
{
    long until = Clock.Monotonic + milliseconds * 1_000_000L;
    while (Clock.Monotonic < until) { }
}

static void TestWatchdog()
{
    Fiber.WatchdogMilliseconds = 50;
    Fiber.Spawn(200, Busy);
    Fiber.Spawn(10, static ms => Fiber.Sleep(ms));
    Fiber.Run();
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Breakfast.fs watchdog -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
let busy (milliseconds: int) =
    let until = Clock.Monotonic + int64 milliseconds * 1_000_000L
    while Clock.Monotonic < until do ()

let testWatchdog () =
    Fiber.WatchdogMilliseconds <- 50
    Fiber.Spawn(200, busy) |> ignore
    Fiber.Spawn(10, fun ms -> Fiber.Sleep(int64 ms)) |> ignore
    Fiber.Run()
```

Run `TestWatchdog()` or `testWatchdog ()` after these definitions in a fresh
program with `System` imported.
The program stops and names the fiber. The elapsed time can vary.

```text
Fiber 1 ran for 200 ms without yielding (Fiber.WatchdogMilliseconds is 50)
Fiber.WatchdogMilliseconds: a fiber kept its thread too long. A blocking C call, a synchronous read or a long computation in a fiber makes every other fiber, timer and socket on the thread wait.
```

The number is the fiber's id, which `Fiber.Spawn` returned. Ids are counted from 1. To fix the
problem, call `Fiber.Yield()` in the loop, or move the call to another thread.

- The check is off by default, and 0 turns it off again.
- For an `async` method the time counts from one `await` to the next, and the message begins with
  `An async method`.
- The check happens when the fiber gives up its turn. A fiber that never does so isn't found.
- The Commodore 64 doesn't have this check, because its memory is too small.

<a id="sleep"></a>

## Sleep

`Fiber.Sleep(ms)` takes the place of .NET's `Thread.Sleep`. It pauses the fiber for at least that
many milliseconds, and fibers wake up in the order of their times. If every fiber is waiting, the
thread itself sleeps, so the program doesn't use the processor.

Called outside a fiber, for example directly in the main program, `Fiber.Sleep` puts the whole
thread to sleep. `Fiber.Yield` does nothing there.

`Fiber.Sleep(ms, token)` can be
[canceled](cancel-work-and-set-timeouts.html#cancel-a-fibers-wait), and returns `false` if it was.
To do something at regular times, [use a timer](use-timers.html).

## More about starting fibers

- In the C# examples, the functions given to `Fiber.Spawn` are often marked `static`. The compiler
  then makes sure that the function uses only the value it was given. A function that also uses
  variables from around it works too, but it needs an extra object, and in [zero
  mode](../../reference/glossary.html#zero-mode) nothing frees that object by itself.
- To give a fiber several values, put them in a tuple or in an object.
- `Fiber.Spawn` copies the value into the memory of the new fiber, and needs no other memory than
  the fiber's own.
- A fiber may start more fibers. `Fiber.Run` waits for them too.
- `Fiber.Count` tells how many fibers on this thread haven't ended.
- A fiber starts with its creator's [`AsyncLocal` values](keep-a-value-per-request.html) and
  cultures.

## Use fibers together with async methods

Both take turns on the same thread, so you can mix them. In a fiber, call `Wait()` or `.Result` on
a task: only that fiber waits. In an async method, `await Task.Run(work)` runs `work` on a new
fiber and waits for it. To pass values from one kind to the other, use
[`Channel<T>`](use-channels.html#await-a-channel).

In an async program you don't have to call `Fiber.Run()`. While the main program awaits a task,
the fibers run. But the program ends when the main program ends, even if a fiber isn't finished.
So await something that is done only after the fibers are.

## Fibers and threads

A fiber stays on the thread that created it, and it runs inside that thread's `Fiber.Run()`. It
never moves to another thread, so many fibers still use only one processor.

- To use several processors, start fibers inside the steps of a
  [`Parallel.For`](use-threads.html#run-a-loop-on-every-processor). Each step creates its own fibers and calls `Fiber.Run()`
  itself.
- Channels, tasks and fibers belong to their thread. A result from another thread comes back
  through [`Task.RunOnThread` or `ThreadCompletionSource`](use-threads.html#run-a-blocking-call-on-another-thread).
- If a fiber waits in the middle of changing something that others use, protect it with a
  [`lock`](protect-shared-data.html#locks-between-fibers).

## If the program stops or nothing happens

| What you see | Why, and what to do |
|---|---|
| The fibers never run, and there is no message | `Fiber.Run()` wasn't called, or the main program ended before the fibers did. |
| `Fiber.Run: called from a fiber` | A fiber called `Fiber.Run()`. Only the main program calls it. The new fibers that a fiber starts run without it. |
| `Fiber.Run: every fiber is waiting on a channel or a task, so none can run again` | Each fiber waits for another one. Look for a [channel](use-channels.html#when-a-fiberchannel-stops-the-program) that nobody closes. |
| `Fiber 1 overflowed its stack: give it a bigger one (Spawn's stackSize)`, or a segmentation fault | The fiber used more memory than it has. [Give it a larger stack](#choose-how-much-memory-a-fiber-gets). |
| `Unhandled exception:` and a message | An exception in a fiber ends the whole program. A [`try` with a `catch`](../../errors/recover-from-errors.html) inside the same fiber handles it. One around `Fiber.Run()` doesn't. |

## Where fibers run

| Target | Fibers |
|---|---|
| Linux (x64 and arm64), macOS, Windows, Android, the iOS simulator | Yes |
| UEFI, DOS | Yes |
| Raspberry Pi Pico 2, Arduino Uno R4, RISC-V | Yes, but [count the memory](#fibers-on-a-microcontroller) |
| Commodore 64, Commander X16 | Yes, but [only a few](#fibers-on-a-commodore-64) |
| .NET (`ZeroTarget=dotnet`) | Yes. Each fiber is a thread there, and they take turns ([Build for .NET](../../platforms/build-for-dotnet.html)). In a program [published with NativeAOT](../../platforms/build-for-dotnet.html#publish-with-nativeaot), this works from SDK 0.22.0 on |
| WebAssembly | No. A WebAssembly program can't switch from one function to another in the middle |

On WebAssembly an async method can still run, as long as it [never has to
wait](use-async-and-await.html#limits).

## Choose how much memory a fiber gets

Each fiber
needs memory of its own for its local variables and for the calls it makes. That memory is its
**stack**. On a desktop you rarely have to think about it. You do if a fiber's stack is too small
and the program stops, if you start thousands of fibers, or if you write for a very small machine.

<a id="choose-a-stack-size"></a>

### Set the size

To give the tea cook a 32 KB stack, pass the size in bytes to
`Fiber.Spawn`. Use the cook from [the first program](#take-turns)
and call `MakeTea()` or `makeTea ()` instead of starting both dishes.
The cook still opens its own temporary scope.

<!-- sample: sdk/test/fixtures/temporarydocs/Breakfast.cs stack -->
```csharp
static void MakeTea()
{
    Fiber.Spawn(30, static ms => Cook("tea", ms), stackSize: 32 * 1024);
    Fiber.Run();
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Breakfast.fs stack -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
let makeTea () =
    Fiber.Spawn(30, tea, stackSize = 32 * 1024) |> ignore
    Fiber.Run()
```

If you omit `stackSize`, a fiber gets `Fiber.DefaultStackSize`. If you ask for less than `Fiber.MinStackSize`,
it gets `MinStackSize`. Both depend on the machine:

| Machine | `DefaultStackSize` | `MinStackSize` | Kept free below each stack |
|---|---|---|---|
| Linux, macOS, Windows, UEFI | 256 KB | 16 KB | one page, 4 KB or more |
| DOS | 32 KB | 4 KB | 2 KB |
| Pico 2, Uno R4, RISC-V | 4 KB | 1 KB | 1 KB |
| Commodore 64, Commander X16 | 2 KB | 512 bytes | 256 bytes |

What uses the stack? Mostly deep calls, a function that calls itself many times, and `stackalloc`,
which takes memory for an array directly from the stack. A fiber that does one of these needs
more.

A fiber gives its stack back when it ends.

### When a stack is too small

What you see depends on the machine:

| Machine | What happens |
|---|---|
| Linux, macOS, Windows | The program stops at once with a segmentation fault. The memory below the stack is a **guard page**: the processor doesn't allow anyone to use it. |
| Pico 2 | The program stops at once with a fault. The processor knows the lowest address that the stack may reach. |
| UEFI, DOS, the other microcontrollers, the Commodore 64, the X16 | The program stops at the fiber's next pause, with the message below. |

```text
Fiber 1 overflowed its stack: give it a bigger one (Spawn's stackSize)
```

The machines in the last row can't protect memory. There, the library writes a pattern at the end
of each stack, and checks it each time the fiber pauses. If the pattern has changed, the fiber
used too much. But the check comes late: the fiber may already have overwritten something else. So
on these machines, give a fiber clearly more than you think it needs.

To fix it, pass a larger `stackSize`, or move large arrays out of the stack, for example into
[scratch memory](#use-scratch-memory-and-arenas).

<a id="fibers-on-a-microcontroller"></a>

### Fibers on a microcontroller

The Pico 2 has 520 KB of memory and the Uno R4 has 32 KB, so count what your fibers need. Each one
takes its stack, the memory that is kept free below it, and about a hundred bytes more. With the
default size of 4 KB, six fibers take about 30 KB. That is more than an Uno R4 can spare. Use
smaller stacks there (`stackSize: 1024`), or fewer fibers at a time.

Two things take a part of each stack:

- A quarter of it is used for the [shadow stack](../../reference/glossary.html#shadow-stack). On
  these machines, local variables that refer to objects are kept there, apart from the others.
  (DOS and the Commodore 64 have a shadow stack too, but not with a fixed size.)
- If an interrupt arrives while a fiber runs, its handler uses the fiber's stack. Leave room for
  that.

<a id="fibers-on-a-commodore-64"></a>

### Fibers on a Commodore 64

On this machine the program and all its data share 50 KB, and the code for fibers takes several KB
of that. A small test program with fibers has about 7 KB left. That is enough for seven fibers
with the smallest stack, because each one takes 900 bytes in all.

- Create them with `stackSize: Fiber.MinStackSize`.
- Create the objects that the fibers need **before** the first `Fiber.Spawn`. If you create an
  object between two fibers, it stays there in memory after the fibers have ended. The free memory
  is then cut into pieces that may be too small for the next fibers.
- Let a fiber wait near the top of its work, and not deep inside many calls. The processor of this
  machine keeps the open calls in one fixed place of 256 bytes, so every switch has to copy them
  out and in again. The deeper the calls, the slower the switch, and the more of the fiber's stack
  the copy takes.

<a id="use-scratch-memory-and-arenas"></a>

### Use scratch memory and arenas

[Scratch memory](../../reference/glossary.html#scratch-memory) is memory for the length of one
call. `Arena.Scratch` gives your function a temporary [arena](../../reference/glossary.html#arena),
a block of memory, and frees it when the function returns. It is a good place for a large array
that would not fit on a fiber's stack.

Each fiber has scratch memory of its own. So a fiber may wait inside `Arena.Scratch`, and another
fiber can't free or overwrite its memory in the meantime. In this example two fibers each fill 256
numbers, let the other one run, and check that their numbers are still
there. Pass the number directly to the worker. The only buffer comes
from `Arena.Scratch`, which already limits its lifetime to the callback.
There are no per-run objects to put in a separate temporary scope.

<!-- sample: sdk/test/fixtures/temporarydocs/Breakfast.cs scratch -->
```csharp
static void CheckBuffer(scoped ScratchScope scratch, int id)
{
    Span<int> numbers = scratch.AllocSpan<int>(256);
    numbers.Fill(id);
    Fiber.Yield();
    foreach (int value in numbers)
        if (value != id)
        {
            Console.WriteLine("buffer changed");
            return;
        }
    Console.WriteLine(id);
}

static void CheckBuffers()
{
    for (int id = 1; id <= 2; id++)
        Fiber.Spawn(id, static n => Arena.Scratch(n, CheckBuffer));
    Fiber.Run();
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Breakfast.fs scratch -->
```fsharp no-check reason="the temporary_docs SDK test builds and runs it"
let checkBuffer =
    ScratchActionIn<int>(fun scratch id ->
        let numbers = scratch.AllocSpan<int>(256)
        numbers.Fill(id)
        Fiber.Yield()
        let mutable intact = true
        for value in numbers do
            if value <> id then intact <- false
        if intact then Console.WriteLine(id)
        else Console.WriteLine("buffer changed"))

let worker = Action<int>(fun id -> Arena.Scratch(id, checkBuffer))

let checkBuffers () =
    for id in 1 .. 2 do
        Fiber.Spawn(id, worker) |> ignore
    Fiber.Run()
```

Call `CheckBuffers()` or `checkBuffers ()` with `System` imported. The
program prints `1` and `2` on separate lines. If the buffers overlapped,
the first fiber would print `buffer changed` when it resumed.

- The scratch memory is created the first time a fiber uses it, and freed when the fiber ends.
- `Arena.ScratchOnStack` takes the memory from the fiber's stack, and another form of
  `Arena.Scratch` takes it from a buffer that you pass in. The fiber then needs no separate block
  of memory at all, which helps on small machines. See [Set how much scratch memory a call
  gets](../../memory/arenas/use-scratch-memory.html#set-the-size-of-scratch-memory).
- If you send `new` to an arena inside a fiber, with an [object
  scope](../../reference/glossary.html#object-scope), this applies only to that fiber. A new fiber
  always starts without an arena, even if its creator uses one.

## See also

- [Pass values between fibers](use-channels.html#pass-values-through-channels) with a channel, so
  that one fiber can work with the results of another.
- [Use network sockets](../network/use-the-network.html) gives each connection a fiber.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `sdk/test/run.sh temporary_docs temporary_channels` checks the C# and F#
  examples in `sdk/test/fixtures/temporarydocs/Breakfast.*` and
  `sdk/test/fixtures/temporarychannels/Program.*`. The watchdog stops the program
  on purpose. Pass `watchdog` to the Breakfast program to run that check after
  the other examples. The busy fiber then has id 6.
- Fibers are in `lib/Fibers.cs`. `samples/Fibers.cs` tests them in C# and `samples/Fibers.fs` in
  F#. `SmallFibers` tests them on machines that are too small for those samples.
- `ZERO_FIBER_WATCHDOG=1 ./test.sh` runs every sample with `Fiber.WatchdogMilliseconds` at 200 ms.

- The sizes are in `lib/Fibers.cs`. The figure of about 7 KB for the Commodore 64 comes from
  `samples/SmallFibers.cs`. `samples/SmallScratch.cs` tests scratch memory in fibers on small
  machines.
