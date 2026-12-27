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
[`Task.RunOnThread` or `ThreadCompletionSource`](use-threads.html#run-a-blocking-call-on-another-thread).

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
[object scope](../../reference/glossary.html#object-scope). While it is open, all new objects go into
an [arena](../../reference/glossary.html#arena), a block of memory that the caller made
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

The SDK rejects this async `Channel<T>` example inside a
[temporary scope](../../memory/temporary/temporary-scopes.html) with `ZERO036`. If you can run both ends
on fibers, a newer build can [check the lifetime of an integer channel](#pass-values-through-channels).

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
write after `Complete`. A read or write that was already waiting fails in the same way. You can
[catch the exception](use-async-and-await.html#errors-in-tasks). If nothing does, it ends the
program:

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

The three fibers share one object with the two channels and a running total. Each fiber
gets that object as its argument `p`.

<!-- sample: sdk/test/fixtures/temporarychannels/Program.cs stages -->
```csharp
sealed class Stages
{
    public readonly FiberChannel<int> Numbers = new(4);
    public readonly FiberChannel<int> Squares = new();
    public int Total;
}

static void Produce(Stages p)
{
    for (int i = 1; i <= 100; i++) p.Numbers.Send(i);
    p.Numbers.Close();
}

static void Square(Stages p)
{
    while (p.Numbers.Receive(out int n)) p.Squares.Send(n * n);
    p.Squares.Close();
}

static void Add(Stages p)
{
    while (p.Squares.Receive(out int n)) p.Total += n;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarychannels/Program.fs stages -->
```fsharp no-check reason="the temporary_channels SDK test builds and runs it"
type Stages() =
    member val Numbers = FiberChannel<int>(4)
    member val Squares = FiberChannel<int>()
    member val Total = 0 with get, set

let produce (p: Stages) =
    for i in 1 .. 100 do p.Numbers.Send(i)
    p.Numbers.Close()

let square (p: Stages) =
    let mutable n = 0
    while p.Numbers.Receive(&n) do p.Squares.Send(n * n)
    p.Squares.Close()

let add (p: Stages) =
    let mutable n = 0
    while p.Squares.Receive(&n) do p.Total <- p.Total + n
```

- `Send` waits while the channel is full. The first channel can hold four numbers.
  The second has no buffer, so the sender waits for someone to take each square.
- `Receive` waits while the channel is empty. Once a channel is closed and empty,
  `Receive` returns `false`, which ends the loop.
- Each writer calls `Close` when it has sent its last value. That lets the next fiber finish.

<a id="free-the-pipeline"></a>

### Free the pipeline after all three fibers finish

To run this pipeline repeatedly, make both channels and the three actions inside one
[temporary scope](../../memory/temporary/temporary-scopes.html). This example and the pipe examples below
need a **newer build than SDK 0.27.0**. Import `System` and `System.IO`.

<!-- sample: sdk/test/fixtures/temporarychannels/Program.cs pipeline -->
```csharp
static int Pipeline()
{
    using var scope = Temporary.Open();
    var p = new Stages();
    var produce = new Action<Stages>(Produce);
    var square = new Action<Stages>(Square);
    var add = new Action<Stages>(Add);
    Fiber.Spawn(p, produce);
    Fiber.Spawn(p, square);
    Fiber.Spawn(p, add);
    Fiber.Run();
    return p.Total;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarychannels/Program.fs pipeline -->
```fsharp no-check reason="the temporary_channels SDK test builds and runs it"
let pipeline () =
    use scope = Temporary.Open()
    let p = Stages()
    let send = Action<Stages>(produce)
    let transform = Action<Stages>(square)
    let sum = Action<Stages>(add)
    Fiber.Spawn(p, send) |> ignore
    Fiber.Spawn(p, transform) |> ignore
    Fiber.Spawn(p, sum) |> ignore
    Fiber.Run()
    p.Total
```

Call `Pipeline()` in C# or `pipeline ()` in F#. The result is 338350, the sum of the squares
from 1 to 100. Only the number leaves the scope. The channels, their buffers, the actions
and the shared object are freed together.

`Fiber.Spawn` puts a fiber on the thread's queue. **`Fiber.Run()` waits for every fiber on
that thread to finish.** Call the function from outside a fiber. The SDK checks this pattern
so that no fiber can still be using the shared object when the scope closes.

- Make the shared object and the actions before the first `Spawn`. Use named static methods
  in C# or module functions in F# and pass the shared object as the argument.
- Keep the `Spawn` calls together and follow them immediately with `Fiber.Run()`. A conditional
  return or another operation between them can leave work on the queue.
- A worker may update the total. It can't save the shared object in a static field or put
  a reference from its own temporary scope into that object.

The SDK checks `Send`, `Receive(out value)` and `Close` on `FiberChannel<int>` here.
For other programs, `TryReceive(out value)` returns immediately if no value is ready, and
`Receive` also has a form with a [cancellation token](cancel-work-and-set-timeouts.html#cancel-a-fibers-wait).
Keep those calls outside the checked scope.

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

Here the writer sends three lines of 14 bytes each. The reader has room for 100 bytes,
but the pipe holds only 16. Each fiber gets the same `Transfer` object.

<!-- sample: sdk/test/fixtures/temporarychannels/Program.cs transfer -->
```csharp
sealed class Transfer(Pipe pipe)
{
    public readonly Pipe Pipe = pipe;
    public int Total;
}

static void Write(Transfer job)
{
    job.Pipe.Write("line number 1\n");
    job.Pipe.Write("line number 2\n");
    job.Pipe.Write("line number 3\n");
    job.Pipe.Close();
}

static void Read(Transfer job)
{
    using var scope = Temporary.Open();
    var buffer = new byte[100];
    int n;
    while ((n = job.Pipe.Read(new Span<byte>(buffer))) > 0)
        job.Total += n;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarychannels/Program.fs transfer -->
```fsharp no-check reason="the temporary_channels SDK test builds and runs it"
type Transfer(pipe: Pipe) =
    member val Pipe = pipe
    member val Total = 0 with get, set

let write (job: Transfer) =
    job.Pipe.Write("line number 1\n") |> ignore
    job.Pipe.Write("line number 2\n") |> ignore
    job.Pipe.Write("line number 3\n") |> ignore
    job.Pipe.Close()

let read (job: Transfer) =
    use scope = Temporary.Open()
    let buffer = Array.zeroCreate<byte> 100
    let mutable n = job.Pipe.Read(Span<byte>(buffer))
    while n > 0 do
        job.Total <- job.Total + n
        n <- job.Pipe.Read(Span<byte>(buffer))
```

The reader runs with its own allocator. It opens a scope for its 100-byte array, adds
the number of bytes read to the shared total and frees the array when it finishes.

The pipe takes its buffer from an [arena](../../reference/glossary.html#arena). Create the
arena once, before the loop, with `Arena.Create(16384)` in C# or `Arena.Create(16384un)`
in F#. Pass it to each call and use the same arena for `Temporary.Open(work)` and
`new Pipe(work, 16)`. This lets the scope reclaim both the pipe and its buffer.

<!-- sample: sdk/test/fixtures/temporarychannels/Program.cs pipe -->
```csharp
static int SendLines(Arena work)
{
    using var scope = Temporary.Open(work);
    var job = new Transfer(new Pipe(work, 16));
    var write = new Action<Transfer>(Write);
    var read = new Action<Transfer>(Read);
    Fiber.Spawn(job, write);
    Fiber.Spawn(job, read);
    Fiber.Run();
    return job.Total;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarychannels/Program.fs pipe -->
```fsharp no-check reason="the temporary_channels SDK test builds and runs it"
let sendLines (work: Arena) =
    use scope = Temporary.Open(work)
    let job = Transfer(Pipe(work, 16))
    let send = Action<Transfer>(write)
    let receive = Action<Transfer>(read)
    Fiber.Spawn(job, send) |> ignore
    Fiber.Spawn(job, receive) |> ignore
    Fiber.Run()
    job.Total
```

`SendLines(work)` returns 42. The writer fills the pipe and waits for the reader to make
space. The reader takes 16 bytes, then 16 more, then the last 10. After the writer closes
the pipe and the reader empties it, `Read` returns zero.

- Text goes in as UTF-8. `Write` also takes bytes.
- Either side can call `Close`. After it, `Read` returns the bytes that are left and then 0, and
  `Write` returns `false`. So a reader that has seen enough can close the pipe to stop the writer.
- Keep the arena alive until every fiber that uses the pipe has ended. Don't take it from a
  fiber's own `Arena.Scratch`, because that memory is freed when the fiber ends.
- Several fibers may write to one pipe. But if a write is larger than the free room, it goes in as
  several pieces, and bytes from another fiber can land between them.

### Use a pipe as a stream

If a method takes a `System.IO.Stream`, use `AsStream()`. Reuse the `Transfer` type and
the arena from the previous example. Each worker opens its own scope for the stream it
creates. The reader also makes a `MemoryStream` there.

<!-- sample: sdk/test/fixtures/temporarychannels/Program.cs streams -->
```csharp
static void WriteStream(Transfer job)
{
    using var scope = Temporary.Open();
    using var output = job.Pipe.AsStream();
    for (int i = 0; i < 10; i++) output.Write("0123456789"u8);
}

static void ReadStream(Transfer job)
{
    using var scope = Temporary.Open();
    using var input = job.Pipe.AsStream();
    using var copy = new MemoryStream();
    input.CopyTo(copy);
    job.Total = (int)copy.Length;
}

static int CopyBytes(Arena work)
{
    using var scope = Temporary.Open(work);
    var job = new Transfer(new Pipe(work, 16));
    var write = new Action<Transfer>(WriteStream);
    var read = new Action<Transfer>(ReadStream);
    Fiber.Spawn(job, write);
    Fiber.Spawn(job, read);
    Fiber.Run();
    return job.Total;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarychannels/Program.fs streams -->
```fsharp no-check reason="the temporary_channels SDK test builds and runs it"
let writeStream (job: Transfer) =
    use scope = Temporary.Open()
    use output = job.Pipe.AsStream()
    for _ in 1 .. 10 do output.Write(ReadOnlySpan<byte>("0123456789"B))

let readStream (job: Transfer) =
    use scope = Temporary.Open()
    use input = job.Pipe.AsStream()
    use copy = new MemoryStream()
    input.CopyTo(copy)
    job.Total <- int copy.Length

let copyBytes (work: Arena) =
    use scope = Temporary.Open(work)
    let job = Transfer(Pipe(work, 16))
    let send = Action<Transfer>(writeStream)
    let receive = Action<Transfer>(readStream)
    Fiber.Spawn(job, send) |> ignore
    Fiber.Spawn(job, receive) |> ignore
    Fiber.Run()
    job.Total
```

`CopyBytes(work)` returns 100. The writer sends ten bytes ten times. Its `using` in C# or
`use` in F# closes the pipe when the writer finishes. That tells `CopyTo` when to stop.
The reader records the length before its scope frees the copy. After both workers finish,
the caller's scope frees the shared pipe and restores the arena for the next call.

The workers can use the pipe while the caller waits. Keep the arena itself with the
caller. Opening another scope on that arena from a worker could free the other worker's
data. See [how fibers keep their own temporary memory](use-fibers.html#free-what-a-fiber-makes).

## Where channels work

Channels work on every target that has [fibers](use-fibers.html#where-fibers-run), so not on
WebAssembly, where nothing can wait.

If you [build your program for .NET](../../platforms/build-for-dotnet.html) with
[`ZeroDotnetTypes=Net`](../../reference/glossary.html#zerodotnettypes), `Channel<T>` is .NET's own
class. The blocking `Write` and `Read` for fibers are then not there.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `Channel<T>` is in `lib/ChannelAsync.cs`. `FiberChannel<T>` and `Pipe` are in `lib/Fibers.cs`.
- `samples/Tasks.cs` and `samples/Fibers.cs` test them in C#, and `samples/Fibers.fs` in F#.
  `SmallChannels` tests them on machines that are too small for those samples.
- Run `sdk/test/run.sh temporary_channels` to test the checked pipelines and pipes in both languages.
