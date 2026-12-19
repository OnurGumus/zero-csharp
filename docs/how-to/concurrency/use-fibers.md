---
title: Run green threads
index: 2
---

# Run green threads

Three customers connect to a server. The first types one letter and
walks away. If the server waits for the rest of that line before looking
at another connection, the other two customers wait too.

Give each conversation a **fiber**. A fiber keeps its own place in the
code and its own local variables. When the first conversation waits for
more input on a fiber-aware socket, another can run. All three can share
one system thread.

The important part is where the code gives up its turn. A long calculation
with no waits can still keep everyone else waiting. We'll use a small log
to see exactly when each turn ends.

For code already written with `await`, start with
[Use async and await](use-async-and-await.html). For work that needs more
than one processor, see [Choose threads, fibers or tasks](run-in-parallel.html).

## What a fiber is

A fiber is a thread that the program switches itself, at points where the code waits. That one
difference decides how you write code for it:

| | System thread | Fiber | Async method |
|---|---|---|---|
| Who switches | The operating system, at any moment | The program, only where the fiber waits, yields or ends | The program, at an `await` that has to wait, and at a blocking call such as `Fiber.Sleep` or a channel's `Read` |
| Runs | On any processor, at the same time as other threads | On the thread that spawned it, one fiber at a time | On the thread that called it, on fibers |
| Code between two waits | Can be interrupted anywhere | Runs to the next wait without interruption | Runs to the next `await` or blocking call without interruption |
| Shared data needs | `lock` or `Interlocked` | Nothing, unless it waits in the middle of an update | Nothing, unless it awaits or makes a blocking call in the middle of an update |
| Waiting looks like | A blocking call | A blocking call: `Send`, `Receive`, `Sleep` | `await` |
| A wait costs | A system thread | The fiber's stack (256 KB unless told otherwise, on a desktop) | About a hundred bytes ([What waiting costs](use-async-and-await.html#what-waiting-costs)) |

Async methods let code written for .NET stay as it is. Fibers suit code that reads best as a
loop of blocking calls, like the pipeline below. A
program that uses only fibers and `FiberChannel` carries none of the code for tasks, which
matters on a small machine.

<a id="take-turns"></a>

## Your first fibers

`Fiber.Spawn` creates a fiber from the state it needs and a `static` lambda, as with
`Parallel.For`. The fiber doesn't run yet. `Fiber.Run` runs the fibers until every one has
ended. Here three fibers each add their number to a log three times, and yield after each:

<!-- sample: samples/Fibers.cs yield -->
```csharp
// Three fibers take turns: each logs its number and yields, so the
// log interleaves them, in the order they were spawned.
var log = new Log();
for (int id = 1; id <= 3; id++)
    Fiber.Spawn((log, id), static s =>
    {
        for (int round = 0; round < 3; round++)
        {
            s.log.Add(s.id);
            Fiber.Yield();
        }
    });
Fiber.Run();
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs yield -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Three fibers take turns: each logs its number and yields, so the log
// interleaves them, in the order they were spawned.
let log = ref ([]: int list)
for id in 1 .. 3 do
    Fiber.Spawn(id, fun id ->
        for _ in 1 .. 3 do
            log.Value <- id :: log.Value
            Fiber.Yield()) |> ignore
Fiber.Run()
```

The numbers are added in the order `1 2 3 1 2 3 1 2 3`. The C# sample appends
to an array with a count. The F# sample adds to the front of a list, so the
newest entry comes first in storage. Here is the order of execution.

```text
 Fiber.Run, on one system thread; time goes down

 fiber 1           fiber 2           fiber 3            log
 adds 1, yields                                         1
                   adds 2, yields                       1 2
                                     adds 3, yields     1 2 3
 adds 1, yields                                         1 2 3 1
                   adds 2, yields                       1 2 3 1 2
 ...
 after its third round each fiber ends; when all have, Run returns
```

<details class="lesson">
<summary>What would the log show if you removed Yield?</summary>

Each fiber could finish its three additions before the next one started.
The order of additions would be `1 1 1 2 2 2 3 3 3`. Creating three fibers
gave each a place to pause. Calling `Yield` is what gave the others a turn
inside the loop.

</details>

`Fiber.Yield` puts the fiber at the end of the line and runs the next one. No fiber runs while
another is in the middle of a turn, so the three can share `log` without a lock.

- `Spawn` copies the state onto the fiber's stack, so it allocates nothing beyond the stack
  itself.
- `Spawn` returns the fiber's id, counted from 1. Messages about a fiber name it by this id.
- A fiber can spawn more fibers. They join the end of the line.
- A fiber inherits the caller's async-local values, including the current cultures.
- `Fiber.Count` is the number of fibers on this thread that haven't ended yet.
- Outside a fiber, `Fiber.Yield` returns at once and `Fiber.Sleep` sleeps the thread.

## Pass values through channels

A `FiberChannel<T>` is a queue between fibers. `Send` waits while the channel is full, and
`Receive` waits while it's empty. `Close` ends the stream: `Receive` drains what's left and
then returns false. This pipeline has three fibers and two channels:

```text
 fiber 1                      fiber 2                     fiber 3
 sends 1..100 --> Numbers --> sends n * n --> Squares --> adds to Total
                  holds 4                     holds 0
```

<!-- sample: samples/Fibers.cs pipeline -->
```csharp
// A pipeline: one fiber produces numbers, one squares them, and one
// adds them up. Receive returns false once its channel is closed and
// drained, which ends each loop.
var stages = new Stages();
Fiber.Spawn(stages, static p =>
{
    for (int i = 1; i <= 100; i++)
        p.Numbers.Send(i);
    p.Numbers.Close();
});
Fiber.Spawn(stages, static p =>
{
    while (p.Numbers.Receive(out int n))
        p.Squares.Send(n * n);
    p.Squares.Close();
});
Fiber.Spawn(stages, static p =>
{
    while (p.Squares.Receive(out int square))
        p.Total += square;
});
Fiber.Run();
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs pipeline -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A pipeline: one fiber produces numbers, one squares them, and one adds
// them up. Receive returns false once its channel is closed and drained,
// which ends each loop.
let numbers = FiberChannel<int>()
let squares = FiberChannel<int>()
let total = ref 0
Fiber.Spawn((), fun () ->
    for i in 1 .. 100 do
        numbers.Send(i)
    numbers.Close()) |> ignore
Fiber.Spawn((), fun () ->
    let mutable n = 0
    while numbers.Receive(&n) do
        squares.Send(n * n)
    squares.Close()) |> ignore
Fiber.Spawn((), fun () ->
    let mutable square = 0
    while squares.Receive(&square) do
        total.Value <- total.Value + square) |> ignore
Fiber.Run()
```

`Stages` is the sample's class that holds the two channels and the total: `Numbers` is a
`new FiberChannel<int>(4)` and `Squares` a `new FiberChannel<int>()`. When `Run` returns,
`Total` is 338350, the sum of the squares of 1 to 100.

The capacity decides how far a sender can get ahead:

| Channel | `Send` waits |
|---|---|
| `new FiberChannel<int>(4)` | when it holds 4 values that no one has received yet |
| `new FiberChannel<int>()` | until a receiver takes the value: each value goes straight from a sender to a receiver |

- `TryReceive` takes a value if one is ready and returns false if not, without waiting.
- `Receive(out value, token)` returns false if the token is canceled.
- `Send` on a closed channel stops the program with `FiberChannel.Send: the channel is closed`.
- `Send` and `Receive` wait only inside a fiber. Outside one, a call that would wait stops the
  program, for example with `FiberChannel.Receive: the channel is empty, and only a fiber can wait`.
- If every fiber left is waiting on a channel, none of them can run again. `Run` then stops the
  program with `Fiber.Run: every fiber is waiting on a channel or a task, so none can run again`.
- To mix fibers with async methods, use
  [`System.Threading.Channels`](use-async-and-await.html#await-a-channel) instead. For a
  pipeline made entirely of fibers, `FiberChannel<T>` keeps the task code out of the program.

## Sleep

`Fiber.Sleep` lets the other fibers run for at least that many milliseconds. When no fiber is
ready to run, the thread sleeps until the earliest deadline:

<!-- sample: samples/Fibers.cs sleep -->
```csharp
// Each deadline starts at Sleep. The last fiber records when all
// three sleeps have been scheduled, including any pauses between them.
var woke = new Log();
foreach (int ms in (int[])[30, 10, 20])
    Fiber.Spawn((woke, ms), static s =>
    {
        Fiber.Sleep(s.ms);
        s.woke.Add(s.ms);
    });
var registered = new long[1];
Fiber.Spawn(registered, static stamp => stamp[0] = Clock.Monotonic);
long start = Clock.Monotonic;
Fiber.Run();
long took = (Clock.Monotonic - start) / 1_000_000;
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs sleep -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Each deadline starts at Sleep. The last fiber records when all
// three sleeps have been scheduled, including any pauses between them.
let woke = ref ([]: int list)
for ms in [ 30; 10; 20 ] do
    Fiber.Spawn(ms, fun ms ->
        Fiber.Sleep(int64 ms)
        woke.Value <- ms :: woke.Value) |> ignore
let registered = ref 0L
Fiber.Spawn((), fun () -> registered.Value <- Clock.Monotonic) |> ignore
let start = Clock.Monotonic
Fiber.Run()
let took = (Clock.Monotonic - start) / 1_000_000L
```

The fibers wake in the order of their deadlines, so the 10 ms sleeper comes before the 20 ms
one, and `took` is 30 or more. `Clock.Monotonic` counts nanoseconds.

- `Fiber.Sleep(ms, token)` ends early if the token is canceled, and then returns false.
- For work that comes back every so many milliseconds, `System.Timers.Timer`,
  `System.Threading.Timer` and `PeriodicTimer` run on fibers too
  ([Fire on a timer](use-async-and-await.html#fire-on-a-timer)).

## What lets the other fibers run

A fiber gives up the thread only in a call that waits through the fibers. A call that blocks
the thread itself holds up every fiber on it:

| Lets the other fibers run while it waits | Blocks the whole thread |
|---|---|
| `Fiber.Yield`, `Fiber.Sleep` | A long loop without `Fiber.Yield` |
| `FiberChannel` `Send` and `Receive` | Reading a file or standard input |
| `Pipe` `Read` and `Write` ([below](#stream-bytes-through-a-pipe)) | A C function that sleeps or waits |
| Sockets ([Use the network](../network/use-the-network.html)) | A fiber that feeds a `Pipe` from a file, while it reads the file |
| The `Async` file calls ([Read and write files](../system/read-and-write-files.html#without-blocking)) | |
| Waiting for a program ([Start programs](../system/start-programs.html)) | |
| `await`, `Wait()` and `.Result` on a task ([Mix with fibers](use-async-and-await.html#mix-with-fibers)) | |
| `lock` on a lock another fiber holds ([Lock shared data](run-in-parallel.html#lock-shared-data)) | |

A slow call from the right-hand column can move to another thread with
[`Task.RunOnThread`](run-in-parallel.html#run-a-blocking-call-on-another-thread), and a long
loop can call `Fiber.Yield` now and then. The
[watchdog](#find-a-fiber-that-keeps-the-others-waiting) finds the fiber that does this.

## Stream bytes through a pipe

A `Pipe` carries bytes rather than values, through a buffer of fixed size. It takes the buffer
from an [arena](../../concepts/glossary.html#arena), a block of memory that is freed all at
once, when it is made. `Write` copies in what fits and waits for the reader to make room for
the rest. `Read` returns whatever is there, at least one byte, and waits while the pipe is
empty. However far the writer runs ahead, the pipe never holds more than its capacity:

<!-- sample: samples/Fibers.cs pipe -->
```csharp
// A pipe streams bytes through a buffer of fixed size from an arena:
// here 64 bytes carry 10,000. The writer waits whenever the buffer is
// full, so it never runs more than 64 bytes ahead of the reader.
Arena arena = Arena.Create(4096);
var transfer = new Transfer { Pipe = new Pipe(arena, 64) };
Fiber.Spawn(transfer, static t =>
{
    Span<byte> chunk = stackalloc byte[100];
    while (t.Sent < 10_000)
    {
        int n = Math.Min(chunk.Length, 10_000 - t.Sent);
        for (int i = 0; i < n; i++)
            chunk[i] = (byte)(t.Sent + i);
        t.Pipe.Write((ReadOnlySpan<byte>)chunk.Slice(0, n));
        t.Sent += n;
    }
    t.Pipe.Close();
});
Fiber.Spawn(transfer, static t =>
{
    Span<byte> buffer = stackalloc byte[37];
    int n;
    while ((n = t.Pipe.Read(buffer)) > 0)
    {
        for (int i = 0; i < n; i++)
            if (buffer[i] != (byte)(t.Received + i))
                t.Wrong++;
        t.Received += n;
        t.MostBuffered = Math.Max(t.MostBuffered, t.Pipe.Count + n);
    }
});
Fiber.Run();
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs pipe -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A pipe streams bytes through a buffer of fixed size from an arena: here
// 64 bytes carry 10,000. The writer waits whenever the buffer is full, so it
// never runs more than 64 bytes ahead of the reader.
let arena = Arena.Create(4096un)
let pipe = Pipe(arena, 64)
let received = ref 0
Fiber.Spawn((), fun () ->
    let chunk: byte[] = Array.zeroCreate 100
    let mutable sent = 0
    while sent < 10_000 do
        let n = min chunk.Length (10_000 - sent)
        for i in 0 .. n - 1 do
            chunk[i] <- byte (sent + i)
        pipe.Write(ReadOnlySpan<byte>(chunk, 0, n)) |> ignore
        sent <- sent + n
    pipe.Close()) |> ignore
Fiber.Spawn((), fun () ->
    let buffer: byte[] = Array.zeroCreate 37
    let mutable n = pipe.Read(Span<byte>(buffer))
    while n > 0 do
        received.Value <- received.Value + n
        n <- pipe.Read(Span<byte>(buffer))) |> ignore
Fiber.Run()
```

The reader receives all 10,000 bytes, in order, and the pipe never holds more than 64.

- `Close` works from either end. After it, `Read` returns what's left and then 0, and `Write`
  returns false instead of waiting. So a reader that has seen enough can close the pipe to stop
  the writer.
- `Write` also takes text, which goes in as UTF-8.
- The arena has to outlive every fiber that uses the pipe. So don't take it from a fiber's
  `Arena.Scratch`, which is freed when that fiber ends.
- Several fibers can write to one pipe. But a write bigger than the room left goes in as room
  appears, so another fiber's bytes can land in the middle of it.

`AsStream` makes the pipe a `System.IO.Stream`, for code that takes one (see
[Use streams](../system/use-streams.html)). Disposing the writer's stream closes the pipe,
which ends the reader's `CopyTo`:

<!-- sample: samples/Fibers.cs pipe-stream -->
```csharp
// AsStream makes the pipe a System.IO.Stream, for code that takes one:
// CopyTo here reads until the writer disposes its end.
var streamed = new Transfer
{
    Pipe = new Pipe(arena, 16),
    Copy = new System.IO.MemoryStream(),
};
Fiber.Spawn(streamed, static t =>
{
    using System.IO.Stream output = t.Pipe.AsStream();
    for (int i = 0; i < 10; i++)
        output.Write("0123456789"u8);
});
Fiber.Spawn(streamed, static t => t.Pipe.AsStream().CopyTo(t.Copy!));
Fiber.Run();
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs pipe-stream -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// AsStream makes the pipe a System.IO.Stream, for code that takes one:
// CopyTo here reads until the writer disposes its end.
let streamed = Pipe(arena, 16)
let copy = new MemoryStream()
Fiber.Spawn((), fun () ->
    use output = streamed.AsStream()
    for _ in 1 .. 10 do
        output.Write(ReadOnlySpan<byte>("0123456789"B))) |> ignore
Fiber.Spawn((), fun () -> streamed.AsStream().CopyTo(copy)) |> ignore
Fiber.Run()
```

The copy ends up with all 100 bytes.

## Use scratch memory and arenas

[Scratch memory](../../concepts/glossary.html#scratch-memory) is memory for the length of one
call: `Arena.Scratch` gives a lambda a temporary arena and frees it when the lambda returns.
Each fiber has its own scratch arena, made on its first `Scratch` call and destroyed when the
fiber ends. So a fiber can wait inside `Scratch` without another fiber's scratch call freeing
its memory:

<!-- sample: samples/Fibers.cs scratch -->
```csharp
// Each fiber has its own Arena.Scratch arena, so a fiber can wait
// inside Scratch: both fill a buffer, yield, and find their values
// still there after the other has opened and closed a scope.
var intact = new Log();
for (int id = 1; id <= 2; id++)
    Fiber.Spawn((intact, id),
        static s => Arena.Scratch(s, FillYieldCheck));
Fiber.Run();
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs scratch -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Each fiber has its own Arena.Scratch arena, so a fiber can wait inside
// Scratch: both fill a buffer, yield, and find their values still there
// after the other has opened and closed a scope.
let intact = ref ([]: int list)
let clobber = ScratchAction(fun other -> other.AllocSpan<int>(256).Fill(-1))
let fillYieldCheck =
    ScratchActionIn<int>(fun scratch id ->
        let mine = scratch.AllocSpan<int>(256)
        mine.Fill(id)
        Fiber.Yield()
        Arena.Scratch(clobber)
        Fiber.Yield()
        let mutable ok = true
        for value in mine do
            ok <- ok && value = id
        if ok then intact.Value <- id :: intact.Value)
for id in 1 .. 2 do
    Fiber.Spawn(id, fun id -> Arena.Scratch(id, fillYieldCheck)) |> ignore
Fiber.Run()
```

<div class="lang-text" data-lang="csharp">

<!-- sample: samples/Fibers.cs scratch-body -->
```csharp
static void FillYieldCheck(
    scoped ScratchScope scratch, (Log log, int id) s)
{
    Span<int> mine = scratch.AllocSpan<int>(256);
    mine.Fill(s.id);
    Fiber.Yield();
    Arena.Scratch(static other => other.AllocSpan<int>(256).Fill(-1));
    Fiber.Yield();
    bool ok = true;
    foreach (int value in mine)
        ok &= value == s.id;
    if (ok)
        s.log.Add(s.id);
}
```

</div>

Both fibers find their 256 values still there, and both log their id.

- A fiber can also wait inside a `Scratch` call in a buffer of its own, or inside
  `ScratchOnStack`, whose memory is on the fiber's stack (see
  [Scratch memory](../../concepts/memory.html)). That memory stands in for the fiber's scratch
  arena until the call returns, so a fiber then needs no scratch arena from malloc at all.
- The `ObjectAllocator` setting, which says where `new` takes memory from, is per fiber too,
  and starts with calloc. An [object scope](../../concepts/glossary.html#object-scope)
  (`AllocateObjectsHere`) opened in one fiber doesn't send another fiber's objects to its
  arena.

## Find a fiber that keeps the others waiting

Fibers take turns on one thread, so a fiber that doesn't yield stops all of them: a long loop,
or a call that blocks, such as a C function that sleeps or reading a file or standard input.
Nothing reports it. Timers fire late, sockets go unanswered, and the program only seems slow.

While testing, set `Fiber.WatchdogMilliseconds`. A fiber that keeps its thread longer than that
between yields then stops the program, saying which one and for how long:

<!-- sample: samples/Fibers.cs fiber-hog -->
```csharp
Fiber.WatchdogMilliseconds = 50;
Fiber.Spawn(200, static ms => Busy(ms));   // never yields for 200 ms
Fiber.Spawn(10, static ms => Fiber.Sleep(ms));
Fiber.Run();
```

`Busy` is the sample's own method: it loops on the clock for that many milliseconds without
yielding. The program stops with:

```text
Fiber 1 ran for 200 ms without yielding (Fiber.WatchdogMilliseconds is 50)
Fiber.WatchdogMilliseconds: a fiber kept its thread too long. A blocking C call, a synchronous read or a long computation in a fiber makes every other fiber, timer and socket on the thread wait.
```

The fix is one of those in [What lets the other fibers run](#what-lets-the-other-fibers-run):
`Fiber.Yield` in a long loop, or the slow call moved to another thread with
[`Task.RunOnThread`](run-in-parallel.html#run-a-blocking-call-on-another-thread).

- It is 0, off, by default.
- An async method is checked from one `await` to the next. The message then says
  "An async method".
- It checks a turn when the turn ends. A fiber that never yields at all keeps the thread, and
  the check with it.
- The Commodore 64 doesn't have it (it stays 0 there): its 8 bytes would come out of every
  fiber program's heap.

## Choose a stack size

A fiber's stack is `Fiber.DefaultStackSize` unless `Spawn` is told otherwise
(`stackSize: 16 * 1024`), and never less than `Fiber.MinStackSize`. Both depend on the
machine:

| Machine | `DefaultStackSize` | `MinStackSize` | Reserved below each stack |
|---|---|---|---|
| Linux, macOS, Windows, UEFI | 256 KB | 16 KB | a page, 4 KB or more |
| DOS | 32 KB | 4 KB | 2 KB |
| Pico 2, Uno R4, RISC-V | 4 KB | 1 KB | 1 KB |
| Commodore 64, Commander X16 | 2 KB | 512 bytes | 256 bytes |

What happens when a fiber uses more than its stack:

| Machine | What stops it |
|---|---|
| Linux, macOS, Windows | The page below the stack is a guard page. The program stops at once with a segmentation fault instead of overwriting memory. |
| Pico 2 | Its processor (a Cortex-M33) has a register for the lowest address the stack may reach. The switch sets it for each fiber, and a fiber that goes past it stops the program with a fault at once. |
| UEFI, DOS, the other microcontrollers, the C64, the X16 | They can't protect a page, so the memory below the stack is only reserved. Each time a fiber switches back, `Run` checks a pattern at the bottom of its stack, and stops the program if it has changed. |

The message of that last check is:

```text
Fiber 1 overflowed its stack: give it a bigger one (Spawn's stackSize)
```

It catches the overflow, but only at the next switch. A fiber that goes past the reserved
memory before switching may already have overwritten other memory, so on those machines give
fibers room to spare.

## Fibers and other threads

Fibers spawned on a system thread run on that thread, inside its `Fiber.Run`. A fiber never
moves to another thread, and fibers use one processor between them.

- To use several processors, give each `Parallel.For` part its own fibers and its own `Run`
  ([Choose threads, fibers or tasks](run-in-parallel.html)).
- A `FiberChannel`, a task and a fiber belong to their thread. A result from another thread
  comes back through a
  [`ThreadCompletionSource`](run-in-parallel.html#complete-a-task-from-another-thread).
- A fiber that waits in the middle of an update to shared data needs a `lock`. Between fibers,
  one that finds the lock taken yields, so the others run
  ([Lock shared data](run-in-parallel.html#lock-shared-data)).
- A `throw` ends the program, as it does everywhere in
  [zero mode](../../concepts/glossary.html#zero-mode), unless a
  [`Catch.Run`](../errors/recover-from-errors.html) on the same fiber is waiting for it.

## Where fibers run

Fibers need a way to switch stacks. WebAssembly has none, so it has no fibers. An async
method still runs there while every `await` finds its task already complete; one that has to
wait throws a `PlatformNotSupportedException` (`WebAssembly cannot suspend an async method`).

| Target | Fibers |
|---|---|
| Linux (x64 and arm64), macOS, Windows, Android, the iOS simulator | yes |
| UEFI, DOS | yes |
| Raspberry Pi Pico 2, Arduino Uno R4, RISC-V | yes ([below](#fibers-on-a-microcontroller)) |
| Commodore 64, Commander X16 | yes ([below](#fibers-on-a-commodore-64)) |
| WebAssembly | no |
| .NET (`ZeroTarget=dotnet`) | each fiber is a thread, and they take turns (see [Build for .NET](../platforms/build-for-dotnet.html)); from SDK 0.22.0 on, that also works in a program published with NativeAOT ([Publish with NativeAOT](../platforms/build-for-dotnet.html#publish-with-nativeaot)) |

### Fibers on a microcontroller

The Pico 2 has 520 KB of RAM and the Uno R4 32 KB, so count what fibers cost. Each takes its
stack, the memory reserved below it, and about a hundred bytes for its record and state, all
freed when it ends. Six fibers at the default size come to about 30 KB, more than an Uno R4 has
to spare. Give them small stacks there (`stackSize: 1024`), or run fewer at once.

- The bottom quarter of a microcontroller fiber's stack holds its
  [shadow stack](../../concepts/glossary.html#shadow-stack): there, C# code keeps the local
  variables that refer to objects in a stack of their own, and each fiber needs one. (On DOS
  and the C64 the shadow stack also starts at the bottom of the fiber's stack, without a fixed
  share.)
- An interrupt that arrives while a fiber runs uses the fiber's stack for its handler, so leave
  room for that too.

### Fibers on a Commodore 64

A program and its heap share 50 KB, and fibers' code takes several of them. A small test
program of fibers leaves about 7 KB of heap, room for seven fibers on the smallest stacks
(900 bytes each, with what's reserved below the stack and the fiber's record).

- Spawn them with `stackSize: Fiber.MinStackSize`.
- Make the objects they're given before spawning. An object made between two spawns stays
  between the memory the fibers free, and can split it into pieces too small for the next ones.
- The 6502 keeps return addresses and saved registers on its own stack, which is always the
  same 256 bytes of memory. So a switch copies the part of it in use onto the fiber's stack,
  and the next fiber's part back. The deeper the calls when a fiber waits, the slower the
  switch, and the more of its stack the copy takes.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- Fibers, `FiberChannel` and `Pipe` are in `lib/Fibers.cs`.
- `samples/Fibers.cs` runs every C# example on this page, and `samples/Fibers.fs` the F# ones.
  `SmallFibers`, `SmallChannels` and `SmallScratch` test the same on machines too small for it.
  The C64 figure of about 7 KB of heap is `SmallFibers`'s.
- `ZERO_FIBER_WATCHDOG=1 ./test.sh` runs every sample with `Fiber.WatchdogMilliseconds` at
  200 ms.
