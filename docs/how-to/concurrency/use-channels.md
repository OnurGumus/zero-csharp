---
title: Pass values between tasks or fibers
index: 6
---

# Pass values between tasks or fibers

One part of your program produces values, such as lines from a connection. Another part uses them,
and the two don't work at the same speed. A **channel** goes between them. It is a queue that also
makes each side wait for the other: the reader waits when the channel is empty, and the writer
waits when it is full.

There are three kinds. Pick by the code that uses it:

| Type | For |
|---|---|
| [`Channel<T>`](#await-a-channel) | `async` methods, or `async` methods together with fibers. It is .NET's own API. |
| [`FiberChannel<T>`](#pass-values-through-channels) | Fibers only. It leaves the task code out of the program, so the program is smaller. |
| [`Pipe`](#stream-bytes-through-a-pipe) | Bytes between fibers, instead of separate values. |

A **fiber** is a function that can pause in the middle while others run on the same thread ([Use
fibers](use-fibers.html)). If you use `async` and `await`, you only need the first section.

All three work on **one thread**. To bring a result back from another thread, use
[`Task.RunOnThread` or `ThreadCompletionSource`](run-a-blocking-call.html).

<a id="await-a-channel"></a>

## Use a channel in async methods

Import `System.Threading.Channels`. In this example one method writes the numbers 1 to 10 and then
says that no more will come. The other method adds them up:

<!-- sample: samples/Tasks.cs channel-async -->
```csharp
// Sends 1..10 and closes; the reader's await foreach ends there.
static async Task Produce(Channel<int> channel)
{
    for (int i = 1; i <= 10; i++)
        await channel.Writer.WriteAsync(i);
    channel.Writer.Complete();
}

static async Task<int> Consume(Channel<int> channel)
{
    int sum = 0;
    await foreach (int value in channel.Reader.ReadAllAsync())
        sum += value;
    return sum;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs channel-async -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Sends 1..10 and closes; the reader's loop ends there.
let produce (channel: Channel<int>) =
    task {
        for i in 1 .. 10 do
            do! channel.Writer.WriteAsync(i)
        channel.Writer.Complete()
    }

let consume (channel: Channel<int>) =
    task {
        let mutable sum = 0
        let mutable more = true
        while more do
            let! waiting = channel.Reader.WaitToReadAsync()
            let mutable value = 0
            if waiting && channel.Reader.TryRead(&value) then sum <- sum + value
            else more <- waiting
        return sum
    }
```

Start the writer, wait for the reader, and then wait for the writer too, so that an error in it
isn't lost:

```csharp no-sample
Channel<int> channel = Channel.CreateBounded<int>(2);
Task writing = Produce(channel);
int sum = await Consume(channel);
await writing;
Console.WriteLine($"sum {sum}");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let channel = Channel.CreateBounded<int>(2)
let writing = produce channel
let! sum = consume channel
do! writing
printfn "sum %d" sum
```

It prints `sum 55`.

- `CreateBounded<int>(2)` makes a channel with room for two values.
- `WriteAsync` puts a value in, and waits while there is no room.
- `Writer.Complete()` says that no more values will come. Without it, the reader would wait for
  ever.
- The reader's loop ends when the channel is completed and all its values have been read.

<div class="lang-text" data-lang="fsharp">

F# has no `await foreach` in `task { }`, so the loop is written out. `WaitToReadAsync` waits until
there may be a value and gives `false` when the channel is completed and empty. `TryRead` then
takes the value.

</div>

<a id="free-the-channel"></a>

### Free the channel and its tasks

A channel that lives as long as the program, with one reader and one writer that loop, uses no new
memory for each value. But if you make a new channel for each piece of work, as in this example, the
channel and the two tasks stay in memory each time: about 1,100 bytes in C# and 5,900 in F#. Zero has
no garbage collector to free them.

Then do the work in an ordinary function that opens an
[object scope](../../concepts/glossary.html#object-scope). While it is open, all new objects go into
an [arena](../../concepts/glossary.html#arena), a block of memory that the caller made
before. When it closes, they are freed:

```csharp no-sample
static int SumNumbers(Arena work)
{
    Arena.ObjectScope scope;
    // SAFETY: both tasks end in the block; only a number leaves it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        Channel<int> channel = Channel.CreateBounded<int>(2);
        Task writing = Produce(channel);
        Task<int> reading = Consume(channel);
        Task.WhenAll(writing, reading).Wait();
        return reading.Result;
    }   // the channel and both tasks are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
[<Safety "both tasks end in the scope; only a number leaves it">]
let sumNumbers (work: Arena) =
    arena work {
        let channel = Channel.CreateBounded<int>(2)
        let writing = produce channel
        let reading = consume channel
        Task.WhenAll(writing, reading :> Task).Wait()
        return reading.Result
    }   // the channel and both tasks are freed here
```

```csharp no-sample
Arena work = Arena.Create(16 * 1024);     // once, before any loop
Console.WriteLine($"sum {SumNumbers(work)}");     // sum 55
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
let work = Arena.Create(16un * 1024un)     // once, before any loop
System.Console.Write("sum ")
System.Console.WriteLine(sumNumbers work)     // sum 55
```

A hundred calls leave nothing on the heap.

- Both tasks must end inside the scope. `WhenAll(...).Wait()` makes sure of that. A scope can't stay
  open across an `await`.
- Calls that use the same arena must run one after another, or the program crashes. Give each task,
  fiber or thread that calls the function
  [an arena of its own](async-memory.html#wait-inside-an-object-scope).
- If the values are objects, such as strings, they are freed with the scope too.

SDK 0.27.0 doesn't accept channels in a [temporary scope](../memory/temporary-scopes.html)
(`ZERO036`), so this example uses an arena.

### Choose how far the writer can get ahead

| How you make the channel | What happens when the reader is slower |
|---|---|
| `Channel.CreateBounded<int>(10)` | Ten values fit. The next `WriteAsync` waits for room. |
| `Channel.CreateBounded<int>(0)` | Every write waits until a reader takes the value, as in .NET 11. |
| `Channel.CreateUnbounded<int>()` | The writer never waits. The channel grows, and so does the memory it uses. |

A bounded channel is the safer choice for a program that runs for a long time, because its memory
can't grow without limit.

### Other calls on a channel

| Call | What it does |
|---|---|
| `Writer.TryWrite`, `Reader.TryRead` | Return at once. They return `false` if there is no room, or no value, right now. |
| `Reader.ReadAsync` | Waits for one value. |
| `WaitToWriteAsync`, `WaitToReadAsync` | Wait until it makes sense to try. Another caller may still be faster, so check what `TryWrite` or `TryRead` returns. |
| `Writer.TryComplete()` | Like `Complete()`, but returns `false` instead of failing if the channel is already completed. |
| `Writer.Complete(error)` | Completes the channel with an error. The reader gets the error after the values that are left. |
| `Reader.Completion` | A task that is done after the last value has been read. |

After the last value, a single `ReadAsync` fails with a `ChannelClosedException`, and so does a
write after `Complete`. A read or write that was already waiting fails in the same way. In zero
mode an [exception ends the program](use-async-and-await.html#errors-in-tasks) unless a
`Catch.RunAsync` receives it:

```text
Unhandled exception: The channel has been closed.
```

To avoid this, read with `await foreach` or with `WaitToReadAsync`. They end normally.

A fiber can use the same channel with `Writer.Write(value)` and `Reader.Read(out value)`. These
two block the fiber instead of being awaited, and .NET doesn't have them. If fibers and async
methods wait on the same channel, the fibers are served first.

.NET's channel options, such as dropping the oldest value when the channel is full, are not
implemented.

<a id="pass-values-through-channels"></a>

## Use a FiberChannel between fibers

The next example is a pipeline: each fiber does one step and hands its result to the next. The
first fiber sends the numbers 1 to 100. The second squares each one. The third adds them up:

```text
 fiber 1                      fiber 2                     fiber 3
 sends 1..100 --> numbers --> sends n * n --> squares --> adds to the total
```

<div class="lang-text" data-lang="csharp">

The three fibers share an object that holds the two channels and the total:

<!-- sample: samples/Fibers.cs stages -->
```csharp
public sealed class Stages
{
    public FiberChannel<int> Numbers = new FiberChannel<int>(4);
    public FiberChannel<int> Squares = new FiberChannel<int>();
    public long Total;
}
```

Each fiber gets that object as its parameter `p`:

</div>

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

When `Fiber.Run()` returns, the total is 338350, the sum of the squares of 1 to 100.

<div class="leak-note">

⚠️ **This leaks if it runs again and again**, about 240 bytes per run in C# and 440 in F#. Do it, with its
`Fiber.Run()`, in a function with an [object scope](#free-the-channel). In C#, keep the three functions
in `static readonly` fields then, because the compiler
[keeps such a lambda](../memory/fix-objects-that-outlive-a-scope.html#a-lambda-that-captures-nothing-first-run-in-the-scope)
for the whole program, and it must not be made inside the scope.

</div>

- `Fiber.Spawn` creates a fiber, and `Fiber.Run` runs all of them until they have ended.
- `Send` puts a value into the channel. It waits while the channel is full.
- `Receive` takes a value out. It waits while the channel is empty. It returns `false` when the
  channel is closed and nothing is left, and this ends each loop.
- `Close` says that no more values will come. Each fiber closes the channel it writes to, so the
  end passes from one fiber to the next.

The number you give to `new FiberChannel<int>(4)` is how many values may wait in the channel
before `Send` has to wait. Without a number it is 0, so every `Send` waits until a receiver takes
the value.

`TryReceive(out value)` never waits: it returns `false` if there is no value now. `Receive` also
has a form with a [cancellation token](cancel-work-and-set-timeouts.html#cancel-a-fibers-wait).

### When a FiberChannel stops the program

| Message | Why, and what to do |
|---|---|
| `FiberChannel.Send: the channel is closed` | A fiber sent a value after `Close`. Close the channel only after the last `Send`. |
| `FiberChannel.Receive: the channel is empty, and only a fiber can wait` | The main program called `Receive` directly. Only a fiber can wait, so do it inside `Fiber.Spawn`. |
| `Fiber.Run: every fiber is waiting on a channel or a task, so none can run again` | Every fiber waits for another one. Often a fiber forgot to call `Close`, so its reader waits for ever. |

<a id="stream-bytes-through-a-pipe"></a>

## Stream bytes through a pipe

Use a `Pipe` when you pass text or binary data and it doesn't matter where one write ends and the
next begins. A pipe has a buffer of a fixed size. However much data goes through it, it never
holds more than that.

The buffer comes from an [arena](../../concepts/glossary.html#arena). An arena is a block of
memory that you create, and that is freed all at once. This program sends three lines, 42 bytes in
all, through a pipe of 16 bytes:

```csharp no-sample
using System;

Arena arena = Arena.Create(4096);
var pipe = new Pipe(arena, 16);
Fiber.Spawn(pipe, static p =>
{
    for (int i = 1; i <= 3; i++)
        p.Write($"line number {i}\n");
    p.Close();
});
Fiber.Spawn(pipe, static p =>
{
    Span<byte> buffer = stackalloc byte[100];
    int total = 0, n;
    while ((n = p.Read(buffer)) > 0)
    {
        Console.WriteLine($"{n} bytes");
        total += n;
    }
    Console.WriteLine($"{total} in all");
});
Fiber.Run();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run by hand with SDK 0.27.0"
open System

let arena = Arena.Create(4096un)
let pipe = Pipe(arena, 16)
Fiber.Spawn((), fun () ->
    for i in 1 .. 3 do
        pipe.Write("line number " + string i + "\n") |> ignore
    pipe.Close()) |> ignore
Fiber.Spawn((), fun () ->
    let buffer: byte[] = Array.zeroCreate 100
    let mutable total = 0
    let mutable n = pipe.Read(Span<byte>(buffer))
    while n > 0 do
        printfn "%d bytes" n
        total <- total + n
        n <- pipe.Read(Span<byte>(buffer))
    printfn "%d in all" total) |> ignore
Fiber.Run()
```

It prints:

```text
16 bytes
16 bytes
10 bytes
42 in all
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again**, because each run makes a new arena. Make the arena once and
pass it to a function that opens an [object scope](#free-the-channel) on it, makes the pipe from the
same arena and calls `Fiber.Run()`. The scope then frees the pipe and its buffer. In C#, keep the two
functions in `static readonly` fields, as above. A fiber doesn't use its creator's scope, so what the
fibers themselves make, such as the strings in F#, [needs an arena of its own](use-fibers.html#free-what-a-fiber-makes).

</div>

`Write` puts in as much as fits, and then waits until the reader has made room for the rest.
`Read` takes whatever is there, at least one byte, and waits while the pipe is empty. That is why
the reader gets 16 bytes at a time, and not one line at a time.

- Text goes in as UTF-8. `Write` also takes bytes.
- Either side can call `Close`. After it, `Read` returns the bytes that are left and then 0, and
  `Write` returns `false`. So a reader that has seen enough can close the pipe to stop the writer.
- Keep the arena alive until every fiber that uses the pipe has ended. Don't take it from a
  fiber's own `Arena.Scratch`, because that memory is freed when the fiber ends.
- Several fibers may write to one pipe. But if a write is larger than the free room, it goes in as
  several pieces, and bytes from another fiber can land between them.

### Use a pipe as a stream

Some code takes a `System.IO.Stream` and not a pipe. `AsStream` gives you one. Here one fiber
writes ten bytes ten times, and another copies everything into a `MemoryStream`:

```csharp no-sample
using System;
using System.IO;

var pipe = new Pipe(Arena.Create(4096), 16);
var copy = new MemoryStream();
Fiber.Spawn(pipe, static p =>
{
    using Stream output = p.AsStream();
    for (int i = 0; i < 10; i++)
        output.Write("0123456789"u8);
});
Fiber.Spawn((pipe, copy), static s =>
    s.pipe.AsStream().CopyTo(s.copy));
Fiber.Run();
Console.WriteLine($"{copy.Length} bytes");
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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The arena, the pipe, the `MemoryStream` and the two streams
stay in memory. Use one arena and an [object scope](#free-the-channel), as for the pipe above. The
stream that each fiber gets from `AsStream` is made in the fiber, so it needs
[an arena of its own](use-fibers.html#free-what-a-fiber-makes).

</div>

The copy has all 100 bytes. The writer's `using` (`use` in F#) disposes its stream, which closes
the pipe, and that is how `CopyTo` knows that it has reached the end. [Use
streams](../system/use-streams.html) shows what else you can do with a stream.

## Where channels work

Channels work on every target that has [fibers](use-fibers.html#where-fibers-run), so not on
WebAssembly, where nothing can wait.

If you [build your program for .NET](../platforms/build-for-dotnet.html) with
[`ZeroDotnetTypes=Net`](../../concepts/glossary.html#zerodotnettypes), `Channel<T>` is .NET's own
class. The blocking `Write` and `Read` for fibers are then not there.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `Channel<T>` is in `lib/ChannelAsync.cs`. `FiberChannel<T>` and `Pipe` are in `lib/Fibers.cs`.
- `samples/Tasks.cs` and `samples/Fibers.cs` test them in C#, and `samples/Fibers.fs` in F#.
  `SmallChannels` tests them on machines that are too small for those samples.
