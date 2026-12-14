---
title: Run green threads
index: 2
---

# Run green threads

A .NET program that waits on many things at once (connections, timers, a producer and its consumer)
gets threads from the pool, and the operating system switches between them. Zero mode has no thread
pool. Instead, `Fiber` from `lib/Fibers.cs` runs many functions on one system thread, each on a stack
of its own. They take turns: a fiber runs until it yields, sleeps, waits on a channel or a socket, or
ends, and then the next one in line runs. Switching is cooperative, so fibers need no locks among
themselves, and waiting costs a stack instead of a thread.

`FiberChannel<T>` passes values between fibers, and `Pipe` streams bytes. `Task`, `async`/`await` and
the timers run on fibers too ([Use async and await](use-async-and-await.html)); for work on other
processors, see [Choose threads, fibers or tasks](run-in-parallel.html). `samples/Fibers.cs` runs
every example below, and `SmallFibers`, `SmallChannels` and `SmallScratch` test the same on machines
too small for it.

Fibers work on Linux (x64 and arm64), macOS, Windows, Android, the iOS simulator, UEFI, DOS, the
microcontrollers (the Raspberry Pi Pico 2, the Arduino Uno R4 and RISC-V), the Commodore 64 and the
Commander X16. They need a way to switch stacks, so there are none on WebAssembly. On .NET
(`ZeroTarget=dotnet`) each fiber is a thread, and they take turns (see
[Build for .NET](../platforms/build-for-dotnet.html)); from SDK 0.22.0 on, that also works
in a program published with NativeAOT
([Publish with NativeAOT](../platforms/build-for-dotnet.html#publish-with-nativeaot)).

## Take turns

Spawn a fiber with the state it needs and a `static` lambda, as with `Parallel.For`. `Fiber.Run`
runs the fibers until every one has ended:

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

Spawn copies the state onto the fiber's stack, so it allocates nothing beyond the stack itself. A
fiber can spawn more fibers. They join the end of the line.

## Pass values through channels

For a pipeline made entirely of fibers, `FiberChannel<T>` keeps the task machinery
out of the program. To mix fibers with async methods, use
[`System.Threading.Channels`](use-async-and-await.html#await-a-channel).

`Send` waits while a channel is full and `Receive` while it's empty. A channel made with a capacity
holds that many values before `Send` waits. One made without (`new FiberChannel<int>()`) hands each value
straight from a sender to a receiver. `Close` ends the stream: `Receive` drains what's left and then
returns false.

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

If every fiber left is waiting on a channel, none of them can run again, and `Run` stops the program
with a message saying so. `Send` and `Receive` wait only inside a fiber. Outside one, a call that would
wait stops the program.

## Stream bytes through a pipe

A `Pipe` carries bytes rather than values, through a buffer of fixed size that it takes from an arena
once. `Write` copies in what fits and waits for the reader to make room for the rest. `Read` returns
whatever is there, at least one byte, and waits while the pipe is empty. However far the writer
runs ahead, the pipe never holds more than its capacity:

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

`Close` works from either end. After it, `Read` returns what's left and then 0, and `Write` returns
false instead of waiting, so a reader that has seen enough can close the pipe to stop the writer.
`Write` also takes text, which goes in as UTF-8. The arena has to outlive every fiber that uses the
pipe, so don't take it from a fiber's `Arena.Scratch`, which is freed when that fiber ends. Several
fibers can write to one pipe, but a write bigger than the room left goes in as room appears, so
another fiber's bytes can land in the middle of it.

`AsStream` makes the pipe a `System.IO.Stream`, for code that takes one (see
[Use streams](../system/use-streams.html)). Disposing the writer's stream closes the pipe, which ends the
reader's `CopyTo`:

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

## Sleep

`Fiber.Sleep` lets the other fibers run for at least that many milliseconds. When nothing else is
ready, the thread sleeps until the earliest deadline:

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

For work that comes back every so many milliseconds, `System.Timers.Timer`, `System.Threading.Timer`
and `PeriodicTimer` run on fibers too ([Fire on a timer](use-async-and-await.html#fire-on-a-timer)).

## Use scratch memory and arenas

Each fiber has its own `Arena.Scratch` arena, made on its first `Scratch` call and destroyed when the
fiber ends. A fiber can wait inside `Scratch` without another fiber's scope freeing its memory:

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

A fiber can also wait inside a `Scratch` call in a buffer of its own, or inside `ScratchOnStack`, whose
memory is on the fiber's stack (see [Scratch memory](../../concepts/memory.html)): that memory stands in for
the fiber's scratch arena until the call returns, so a fiber needs no scratch arena from malloc at all.

The `ObjectAllocator` setting is per fiber too, and starts with calloc. An `AllocateObjectsHere` scope
opened in one fiber doesn't send another fiber's objects to its arena.

## Choose a stack size

A fiber's stack is `Fiber.DefaultStackSize` unless `Spawn` is told otherwise
(`stackSize: 16 * 1024`), and never less than `Fiber.MinStackSize`. Both depend on the machine:

| Machine | `DefaultStackSize` | `MinStackSize` | Reserved below each stack |
|---|---|---|---|
| Linux, macOS, Windows, UEFI | 256 KB | 16 KB | a page, 4 KB or more |
| DOS | 32 KB | 4 KB | 2 KB |
| Pico 2, Uno R4, RISC-V | 4 KB | 1 KB | 1 KB |
| Commodore 64, Commander X16 | 2 KB | 512 bytes | 256 bytes |

On Linux, macOS and Windows the page below the stack is a guard page, so a fiber that overflows its
stack stops the program with a segmentation fault instead of overwriting memory.

UEFI, DOS, the microcontrollers, the C64 and the X16 can't protect a page, so there the memory below the stack is
only reserved. Each time a fiber switches back, `Run` also checks a
pattern at the bottom of its stack, and stops the program with `Fiber 1 overflowed its stack` if the
pattern has changed. That catches the overflow, but only at the next switch. A fiber that goes past
the reserved memory before switching may already have overwritten other memory, so give fibers there
room to spare. The Pico 2's processor (a Cortex-M33) does better: it has a register for the
lowest address the stack may reach, the switch sets it for each fiber, and a fiber that goes past it
stops the program with a fault at once.

## Fibers on a microcontroller

The Pico 2 has 520 KB of RAM and the Uno R4 32 KB, so count what fibers cost. Each takes its stack,
the memory reserved below it, and about a hundred bytes for its record and state, all freed when it
ends. Six fibers at the default size come to about 30 KB, more than an Uno R4 has to spare. Give
them small stacks there (`stackSize: 1024`), or run fewer at once.

The bottom quarter of a microcontroller fiber's stack holds its shadow stack: there, C# code keeps
the local variables that refer to objects in a stack of their own, and each fiber needs one. (On DOS
and the C64 the shadow stack also starts at the bottom of the fiber's stack, without a fixed share.)
An interrupt that arrives while a fiber runs uses the fiber's stack for its handler, so leave room
for that too.

## Fibers on a Commodore 64

A program and its heap share 50 KB, and fibers' code takes several of them: `SmallFibers` leaves
about 7 KB of heap, room for seven fibers on the smallest stacks (900 bytes each, with what's
reserved below the stack and the fiber's record). Spawn them with `stackSize: Fiber.MinStackSize`,
and make the objects they're given before spawning: an object made between two spawns stays between
the memory the fibers free, and can split it into pieces too small for the next ones.

The 6502 keeps return addresses and saved registers on its own stack, which is always the same 256
bytes of memory. So a switch copies the part of it in use onto the fiber's stack, and the next
fiber's part back: the deeper the calls when a fiber waits, the slower the switch, and the more of
its stack the copy takes.

## Find a fiber that keeps the others waiting

Fibers take turns on one thread, so a fiber that doesn't yield stops all of them: a long loop, or a
call that blocks (a C function that sleeps, reading a file or standard input). Nothing reports it. Timers fire
late, sockets go unanswered, and the program just seems slow. While testing, set
`Fiber.WatchdogMilliseconds`, and a fiber that keeps its thread longer than that between yields stops
the program, saying which one and for how long:

<!-- sample: samples/Fibers.cs fiber-hog -->
```csharp
Fiber.WatchdogMilliseconds = 50;
Fiber.Spawn(200, static ms => Busy(ms));   // never yields for 200 ms
Fiber.Spawn(10, static ms => Fiber.Sleep(ms));
Fiber.Run();
```

```text
Fiber 1 ran for 200 ms without yielding (Fiber.WatchdogMilliseconds is 50)
Fiber.WatchdogMilliseconds: a fiber kept its thread too long. A blocking C call, a synchronous read or a long computation in a fiber makes every other fiber, timer and socket on the thread wait.
```

An async method is checked from one `await` to the next (the message then says "An async method").
The fix is the one above: `Fiber.Yield` in a long loop, or the slow call moved to another thread
with [`Task.RunOnThread`](run-in-parallel.html#run-a-blocking-call-on-another-thread). It is 0, off, by default, and checks a turn when it ends: a fiber that never
yields at all keeps the thread, the check included. The Commodore 64 doesn't have it (it stays 0
there): its 8 bytes would come out of every fiber program's heap. In the repository, `ZERO_FIBER_WATCHDOG=1
./test.sh` runs every sample with it at 200 ms.

## What to watch out for

- A fiber that never yields keeps the others waiting. Long loops should call `Fiber.Yield`;
  `Fiber.WatchdogMilliseconds` finds them.
- Fibers spawned on a system thread run on that thread, inside its `Fiber.Run`. To use several
  processors, give each `Parallel.For` part its own fibers and its own `Run`
  ([Choose threads, fibers or tasks](run-in-parallel.html)).
- Reading a file or standard input blocks the whole thread, every fiber on it included. That holds
  for a fiber that feeds a `Pipe` from a file too. `Pipe`'s own `Read` and `Write`, sockets
  (see [Use the network](../network/use-the-network.html)), the `Async` file calls
  ([Read and write files](../system/read-and-write-files.html#without-blocking)) and waiting for a program
  ([Start programs](../system/start-programs.html)) let the other fibers run while one waits.
- A `throw` ends the program, as it does everywhere in zero mode, unless a
  [`Catch.Run`](../errors/recover-from-errors.html) on the same fiber is waiting for it.
