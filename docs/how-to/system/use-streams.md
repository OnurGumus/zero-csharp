---
title: Use streams
index: 5
---

# Use streams

A stream lets you read or write data a piece at a time. Use one when a file is too large to hold in
memory, or when you want to change a few bytes in the middle of a file and leave the rest alone.
For a small file that you want as a whole, `File.ReadAllText` and `File.WriteAllText` are simpler;
see [Read and write files](read-and-write-files.html).

The stream classes are in `System.IO`. The examples use `FileStream`, `MemoryStream`,
`StreamReader` and `StreamWriter`.

## Change two bytes in a file

A file contains `0123456789`, and we want to replace `4` and `5` with dashes. A file stream has a
**position**: the place where the next read or write starts. We move it to 4 and write two bytes:

```text
 position     0 1 2 3 4 5 6 7 8 9
 before       0 1 2 3 4 5 6 7 8 9
 write "--"           - -
 after        0 1 2 3 - - 6 7 8 9
```

This function creates the file, changes it and reads the first six bytes back. `Name` is the
file name, `"round.tmp"`. `FileMode.Create` replaces the file if it already exists.

**The stream examples with `Temporary.Open()` need a newer build than SDK 0.27.0.**
For 0.27.0, see [how to use an object scope](#object-scope).

<!-- sample: sdk/test/fixtures/temporarystreams/Program.cs edit -->
```csharp
static void Edit()
{
    Span<byte> start = stackalloc byte[6];
    using var scope = Temporary.Open();
    using var file = new FileStream(Name, FileMode.Create);
    file.Write("0123456789"u8);
    file.Position = 4;
    file.Write("--"u8);
    file.Seek(0, SeekOrigin.Begin);
    file.ReadExactly(start);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarystreams/Program.fs edit -->
```fsharp no-check reason="the temporary_streams SDK test builds and runs it"
let edit () =
    use scope = Temporary.Open()
    use file = new FileStream(Name, FileMode.Create)
    file.Write(ReadOnlySpan<byte>("0123456789"B))
    file.Position <- 4L
    file.Write(ReadOnlySpan<byte>("--"B))
    file.Seek(0L, SeekOrigin.Begin) |> ignore
    let start = Array.zeroCreate<byte> 6
    file.ReadExactly(Span<byte>(start))
```

After the two dashes the position is 6, because each read or write moves it forward. That is why
the example calls `Seek(0, SeekOrigin.Begin)` before it reads: it goes back to the start.
`ReadExactly` then fills the whole buffer with the six bytes `0123--`. The file holds
`0123--6789`.

`"0123456789"u8` in C#, and `"0123456789"B` in F#, is text written directly as bytes.
`stackalloc byte[6]` in the C# version makes a small buffer that disappears when the method
returns.

Open the [temporary scope](../memory/temporary-scopes.html) before the stream.
The function disposes them in reverse order. It flushes any remaining bytes and closes
the file, then frees the stream and its buffer together. You can call the function
again without leaving another 4.2 KB in memory.

## Always dispose a file stream

A `FileStream` doesn't send every small write to the disk. It collects them in a buffer, a small
piece of memory, and writes the buffer out when it is full. Disposing the stream writes out what is
left and closes the file:

```text
 log.Write("one\n")       buffer: one\n         file on disk: (empty)
 log.Write("two\n")       buffer: one\ntwo\n    file on disk: (empty)
 end of using (Dispose)   buffer: (empty)       file on disk: one\ntwo\n
```

So use `using` in C# and `use` in F#, as in the example above. If the stream is never disposed, the
bytes in the buffer are lost. `Flush` writes the buffer out without closing the file.

There are two situations where `using` doesn't help, because the program never gets to the end of
the block:

- **The program ends early**, with `Environment.Exit` or because of an exception that nothing
  handles.
- **An exception goes to a `Catch.Run`.** In a native Zero program a `catch` block never runs.
  [`Catch.Run`](../errors/recover-from-errors.html) takes its place: it runs your code and returns
  the exception, or `null`. After an exception it closes the files that were opened inside it, but
  it doesn't write out their buffers.

<a id="files"></a>

## Open a file

The second argument of `FileStream` says what to do if the file exists, or doesn't:

| `FileMode` | The file exists | The file doesn't exist |
|---|---|---|
| `Open` | opens it | fails |
| `Create` | empties it | creates it |
| `CreateNew` | fails | creates it |
| `OpenOrCreate` | opens it | creates it |
| `Truncate` | empties it | fails |
| `Append` | opens it and writes at the end | creates it |

`File.OpenRead(path)` and `File.Create(path)` are short forms that also return a `FileStream`.

When opening fails, the constructor throws, for example with `Could not find file
'/home/ann/missing.txt'.` That ends a native Zero program unless a `Catch.Run` waits for it. If a
missing file is something you expect, use `TryOpen`. It returns `false` and gives the reason as a
`FileError`:

<!-- sample: samples/Streams.cs modes -->
```csharp
// Append writes at the end; CreateNew won't replace a file. TryOpen
// says why a file wouldn't open, rather than ending the program.
using (var log = new FileStream(Log, FileMode.Append))
    log.Write("one\n"u8);
using (var log = new FileStream(Log, FileMode.Append))
    log.Write("two\n"u8);
bool opened = FileStream.TryOpen(Log, FileMode.CreateNew,
    FileAccess.Write, out FileStream? stream, out FileError error);
// opened is false, and error is FileError.AlreadyExists
```

<div class="fs-alt"></div>

<!-- sample: samples/Streams.fs modes -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Append writes at the end; CreateNew won't replace a file. TryOpen says why
// a file wouldn't open, rather than ending the program.
do
    use log = new FileStream(Log, FileMode.Append)
    log.Write(ReadOnlySpan<byte>("one\n"B))
do
    use log = new FileStream(Log, FileMode.Append)
    log.Write(ReadOnlySpan<byte>("two\n"B))
let opened, _, error =
    FileStream.TryOpen(Log, FileMode.CreateNew, FileAccess.Write)
// opened is false, and error is FileError.AlreadyExists
```

Here the log file exists already, so `CreateNew` refuses to open it. The file still holds `one` and
`two`, one on each line.

If you write many records, keep the log open. Each new `FileStream` otherwise leaves
about 4.2 KB in memory after `Dispose`. If you need to close the file between records,
open a temporary scope for each append. Here `Name` is the path to the log.

<!-- sample: sdk/test/fixtures/temporarystreams/Program.cs append -->
```csharp
static void AddRecord(ReadOnlySpan<byte> record)
{
    using var scope = Temporary.Open();
    using var file = new FileStream(Name, FileMode.Append);
    file.Write(record);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarystreams/Program.fs append -->
```fsharp no-check reason="the temporary_streams SDK test builds and runs it"
let addRecord (record: byte[]) =
    use scope = Temporary.Open()
    use file = new FileStream(Name, FileMode.Append)
    file.Write(ReadOnlySpan<byte>(record))
```

The stream flushes the record and closes before the scope frees the buffer.
Keep `TryOpen` outside this scope. The SDK can't check its output arguments.
For a line of text, [`File.TryAppendAllText`](read-and-write-files.html#write-again-and-again)
reports failure without allocating a stream.

## Read and write text

To write two lines to `"log.txt"`, pass that path to the function below.
`File.Create` replaces the file if it already exists. Wrap the stream in a
`StreamWriter` to turn the text into UTF-8 bytes.

<!-- sample: sdk/test/fixtures/temporarystreams/Program.cs write-log -->
```csharp
static void WriteLog(string path)
{
    using var scope = Temporary.Open();
    using var writer = new StreamWriter(File.Create(path));
    writer.WriteLine("one");
    writer.WriteLine("two");
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarystreams/Program.fs write-log -->
```fsharp no-check reason="the temporary_streams SDK test builds and runs it"
let writeLog (path: string) =
    use scope = Temporary.Open()
    use writer = new StreamWriter(File.Create(path))
    writer.WriteLine("one")
    writer.WriteLine("two")
```

Open the scope first. At the end of the function, the writer flushes its buffer
and closes the file. Then the scope frees the writer, the stream and their buffers.
If you have many lines for the same file, keep the writer open for the whole loop
or [append text directly](read-and-write-files.html#write-again-and-again).

Now pass the same path to this function. A `StreamReader` turns the bytes back
into text, one line at a time.

<!-- sample: sdk/test/fixtures/temporarystreams/Program.cs print -->
```csharp
static void PrintLog(string path)
{
    using var scope = Temporary.Open();
    using var file = File.OpenRead(path);
    using var reader = new StreamReader(file);
    string? line;
    while ((line = reader.ReadLine()) != null)
        Console.WriteLine(line);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarystreams/Program.fs print -->
```fsharp no-check reason="the temporary_streams SDK test builds and runs it"
let printLog (path: string) =
    use scope = Temporary.Open()
    use file = File.OpenRead(path)
    use reader = new StreamReader(file)
    let mutable line = reader.ReadLine()
    while not (isNull line) do
        Console.WriteLine(line)
        line <- reader.ReadLine()
```

```text
one
two
```

### Read back what you wrote

Here the reader needs the same stream after the writer finishes. Pass
`leaveOpen: true` to the writer (the last argument in F#). End the writer's
block before rewinding the stream so that even a short line reaches the buffer
of the memory stream.

<!-- sample: sdk/test/fixtures/temporarystreams/Program.cs leave-open -->
```csharp
static bool ReadBack()
{
    using var scope = Temporary.Open();
    using var stream = new MemoryStream();
    using (var writer = new StreamWriter(stream, leaveOpen: true))
        writer.WriteLine("hello");
    stream.Position = 0;
    using var reader = new StreamReader(stream);
    return reader.ReadLine() == "hello";
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarystreams/Program.fs leave-open -->
```fsharp no-check reason="the temporary_streams SDK test builds and runs it"
let readBack () =
    use scope = Temporary.Open()
    use stream = new MemoryStream()
    do
        use writer = new StreamWriter(stream, null, -1, true)
        writer.WriteLine("hello")
    stream.Position <- 0L
    use reader = new StreamReader(stream)
    reader.ReadLine() = "hello"
```

The function returns `true`. The reader closes the stream and the scope frees
the text and buffers. If you already have UTF-8 bytes, you can also
[write them directly](#keep-data-in-memory).

`ReadLine` creates a string for each line. Even inside a temporary scope the strings
stay in memory until the scope closes. For a very large file, read bytes into one
buffer as in the next section.

About encodings:

- A `StreamReader` reads only UTF-8. It skips the three marker bytes (the byte order mark) that some
  programs put at the start of a UTF-8 file.
- A `StreamWriter` writes UTF-8 without that mark. If you pass an encoding, it uses that one and
  writes its mark first, as in .NET. `Encoding.UTF8` starts with the bytes `EF BB BF`, and
  `Encoding.Unicode` writes UTF-16.
- Inside a temporary scope, use the default encoding or `Encoding.UTF8`.
  The checker refuses an encoding supplied by the caller because it can run
  its own code when the writer hands it a buffer.

<a id="any-stream"></a>

## Write a method that accepts any stream

Files, memory, network connections and the input and output of
[other programs](start-programs.html) are all streams. A method that takes a `Stream` works with
every one of them. This one counts bytes, and needs only 64 bytes of memory however long the stream
is:

<!-- sample: samples/Streams.cs any-stream -->
```csharp
// Code that takes a Stream works with any of them.
static long CountBytes(Stream stream)
{
    Span<byte> chunk = stackalloc byte[64];
    long total = 0;
    int n;
    while ((n = stream.Read(chunk)) > 0)
        total += n;
    return total;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Streams.fs any-stream -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Code that takes a Stream works with any of them.
let chunk: byte[] = Array.zeroCreate 64

let countBytes (stream: Stream) =
    let mutable total = 0L
    let mutable n = stream.Read(Span<byte>(chunk))
    while n > 0 do
        total <- total + int64 n
        n <- stream.Read(Span<byte>(chunk))
    total
```

`Read` puts bytes in your buffer and returns how many it got. That can be fewer than you have room
for, even when more will come later. It returns 0 only at the end. If you need an exact number of
bytes, use `ReadExactly`. `ReadAtLeast` waits for a minimum.

### Copy from one stream to another

`CopyTo` reads from the current position to the end. For example, use
`"photo.jpg"` as the source and `"copy.jpg"` as the destination. Choose a
different file for the destination because `File.Create` replaces its contents.

<!-- sample: sdk/test/fixtures/temporarystreams/Program.cs copy -->
```csharp
static void Copy(string source, string destination)
{
    using var scope = Temporary.Open();
    using var input = File.OpenRead(source);
    using var output = File.Create(destination);
    input.CopyTo(output);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarystreams/Program.fs copy -->
```fsharp no-check reason="the temporary_streams SDK test builds and runs it"
let copy (source: string) (destination: string) =
    use scope = Temporary.Open()
    use input = File.OpenRead(source)
    use output = File.Create(destination)
    input.CopyTo(output)
```

Create both streams inside the same scope. The SDK can check `FileStream` and
`MemoryStream` here. It refuses a stream passed in by the caller because its
`Read` or `Write` method could keep a temporary buffer. The files close before
the scope frees both streams and their buffers.

If you only need to copy a file, [`File.Copy` with a span](copy-move-and-delete-files.html#back-up-a-file-again-and-again)
allocates nothing.

### Check what a stream supports

Some streams can't do everything: a network connection has no position, for example. If you don't
know what you were given, check `CanRead`, `CanWrite` and `CanSeek` first. Calling something the
stream can't do throws, as in .NET.

`Stream.Null` is a stream with nothing in it. It throws away everything you write to it.

To write a stream class of your own, override `Read` and `Write` with the `byte[]` parameter, and
the other abstract members. The versions that take a span call those, unless you override them too.

## Keep data in memory

A `MemoryStream` grows as you write to it. To read back the second word of
`hello, world`, pass this function a five-byte array. The space is at position 6,
so the word starts at 7.

<!-- sample: sdk/test/fixtures/temporarystreams/Program.cs memory -->
```csharp
static void ReadWord(byte[] word)
{
    using var scope = Temporary.Open();
    using var memory = new MemoryStream();
    memory.Write("hello, "u8);
    memory.Write("world"u8);
    memory.Position = 7;
    memory.ReadExactly(word, 0, 5);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarystreams/Program.fs memory -->
```fsharp no-check reason="the temporary_streams SDK test builds and runs it"
let readWord (word: byte[]) =
    use scope = Temporary.Open()
    use memory = new MemoryStream()
    memory.Write(ReadOnlySpan<byte>("hello, "B))
    memory.Write(ReadOnlySpan<byte>("world"B))
    memory.Position <- 7L
    memory.ReadExactly(word, 0, 5)
```

After the call, the caller's array holds `world`. The scope has freed the stream and
its internal array. You can reuse the same array on the next call.

To limit how much a stream can hold, give it an array of your own when you create it.
Pass a 16-byte array to this function and the text fills it exactly.

<!-- sample: sdk/test/fixtures/temporarystreams/Program.cs fixed -->
```csharp
static void Fill(byte[] room)
{
    using var scope = Temporary.Open();
    using var bounded = new MemoryStream(room);
    bounded.Write("sixteen bytes!!!"u8);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarystreams/Program.fs fixed -->
```fsharp no-check reason="the temporary_streams SDK test builds and runs it"
let fill (room: byte[]) =
    use scope = Temporary.Open()
    use bounded = new MemoryStream(room)
    bounded.Write(ReadOnlySpan<byte>("sixteen bytes!!!"B))
```

One more byte would throw `NotSupportedException`, as in .NET. Only the stream
is temporary here. The caller can still read all 16 bytes when the function returns.

If you keep a growing stream open between calls, `SetLength(0)` empties it and keeps its array
for the next write. For a fixed stream, set `Position` back to 0 to overwrite the
same bytes.

Outside a temporary scope, `ToArray` returns a copy of the bytes. `AsSpan`, which
.NET doesn't have, gives you a view without copying.

## Async methods

Every stream has .NET's async methods: `ReadAsync`, `WriteAsync`, `FlushAsync`, `CopyToAsync`,
`ReadExactlyAsync`, `ReadAtLeastAsync` and `DisposeAsync`. `await using` works too. While one task
waits for data, other tasks can run. How that happens depends on the stream:

| Stream | What happens in an async call |
|---|---|
| `FileStream` | another thread does the read or write, and your other tasks run meanwhile ([Read and write files](read-files-with-async.html)) |
| `NetworkStream` | the task waits until data arrives, and nothing is blocked ([Use sockets with async](../network/use-async-sockets.html)) |
| the input or output of another program | other tasks run while this one waits, if the call runs in a [fiber](../../concepts/glossary.html#fiber), a small thread that the program switches itself |
| `MemoryStream` | there is nothing to wait for, so the call finishes at once |

In a stream class of your own, override `ReadAsync(Memory<byte>, CancellationToken)` and
`WriteAsync(ReadOnlyMemory<byte>, CancellationToken)` if it can wait without blocking.

To pass bytes from one fiber to another, use a `Pipe`. Its `AsStream` method gives you a stream; see
[Use fibers](../concurrency/use-fibers.html).

## The memory a stream uses

A `FileStream` is an object with a buffer of 4096 bytes. Disposing it closes the file, but a native
Zero program has no garbage collector, so the object and its buffer normally stay in memory until
the program ends. For one file this doesn't matter. If you write many records to the same file,
open one stream and keep it, and don't open a new one for each record.

You can choose the size of the buffer with the `bufferSize` argument. 0 or 1 means no buffer. A read
or write that is larger than the buffer goes straight to the file.

### Free each stream

With a newer build than SDK 0.27.0, open a temporary scope for each file, as in
[the first example](#change-two-bytes-in-a-file). A `StreamReader` can also read a
`FileStream` or `MemoryStream` created in the same scope. This function counts the lines in
a UTF-8 file. For a file containing `one`, a blank line and `three`, it returns 3.

<!-- sample: sdk/test/fixtures/temporarystreams/Program.cs count-lines -->
```csharp
static int CountLines(string path)
{
    using var scope = Temporary.Open();
    using var file = File.OpenRead(path);
    using var reader = new StreamReader(file);
    int count = 0;
    while (reader.ReadLine() != null)
        count++;
    return count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarystreams/Program.fs count-lines -->
```fsharp no-check reason="the temporary_streams SDK test builds and runs it"
let countLines (path: string) =
    use scope = Temporary.Open()
    use file = File.OpenRead(path)
    use reader = new StreamReader(file)
    let mutable count = 0
    while not (isNull (reader.ReadLine())) do
        count <- count + 1
    count
```

Only the count leaves the scope. All the lines stay in memory until the function returns.
For a very large file, [reuse one buffer](#any-stream) instead.

Create the stream inside the scope. If you pass in a stream, its `Read` or `Write`
implementation could keep a temporary buffer. The build refuses that case with `ZERO036`.

<a id="object-scope"></a>

#### With SDK 0.27.0 or other stream types

If the SDK refuses a temporary scope, you can manage the lifetime yourself with an
**object scope**. Here is the append function for SDK 0.27.0. It puts the stream and
its buffer in an [arena](../../concepts/glossary.html#arena) that the caller supplies.
You must check that nothing in the arena is used after the scope closes.

<!-- sample: samples/Streams.cs arena -->
```csharp
// Opens the file, adds one record and closes it. The stream and its
// buffer are in the arena, and are freed when the block ends.
static void AddRecord(Arena work, ReadOnlySpan<byte> record)
{
    Arena.ObjectScope scope;
    // SAFETY: the stream is closed, and nothing leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
    {
        using var file = new FileStream(Name, FileMode.Append);
        file.Write(record);
    }
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Streams.fs arena -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Opens the file, adds one record and closes it. The stream and its buffer
// are in the arena, and are freed when the block ends.
[<Safety "the stream is closed, and nothing leaves the block">]
let addRecord (work: Arena) (record: byte[]) =
    arena work {
        use file = new FileStream(Name, FileMode.Append)
        file.Write(ReadOnlySpan<byte>(record))
    }
```

The caller makes the arena once and passes it in:

<!-- sample: samples/Streams.cs arena-use -->
```csharp
Arena work = Arena.Create(8 * 1024);   // made once
for (int i = 0; i < 3; i++)
    AddRecord(work, "saved\n"u8);
```

<div class="fs-alt"></div>

<!-- sample: samples/Streams.fs arena-use -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let work = Arena.Create(8un * 1024un) // made once
let record = "saved\n"B
for _ in 1 .. 3 do
    addRecord work record
```

The file then holds `saved` three times, and the calls left 0 bytes on the heap.

**Dispose the stream before the scope closes.** <span class="lang-text" data-lang="csharp">`using var file` does that here</span><span class="lang-text" data-lang="fsharp">`use file` does that here</span>,
because the inner block ends first. If you forget it, the file loses the bytes that were still in the buffer.

**Calls that use the same arena must run one after another.** Give each thread, and each task or fiber that can wait in the
middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

**An exception must not leave the scope**, or the objects stay in the arena. If the file may be missing, open it with
[`TryOpen`](#files).

To add only a line of text, you need no stream at all. [`File.TryAppendAllText`](read-and-write-files.html#write-again-and-again)
creates nothing.

## What's different from .NET

| .NET | Here |
|---|---|
| a `catch` block handles a file that won't open | use [`TryOpen`](#files), or [`Catch.Run`](../errors/recover-from-errors.html) |
| `new StreamReader("file.txt")` | open the file first: `new StreamReader(File.OpenRead("file.txt"))` |
| `StreamReader` reads any encoding | it reads UTF-8 only |
| an `Append` stream can `Seek` back and overwrite what it has just written | its writes always go to the end of the file |
| `FileShare` controls whether the file can be opened a second time | you can pass it, but no system here enforces it |
| `BufferedStream` | not available. `FileStream` has a buffer already |
| `FileStream.SetLength` | not available yet: it throws `NotSupportedException` |

On DOS, UEFI and microcontrollers, the reason that `TryOpen` gives is always `FileError.Other`.

See also: [Read and write files](read-and-write-files.html), and the
[`Stream`](../../reference/stream.html) reference.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects. The streams are in
`lib/Streams.cs` and the readers and writers in `lib/TextStreams.cs`. `samples/Streams.cs` and
`samples/Streams.fs` run most of the examples on this page. The SDK test `temporary_streams`
runs the scoped functions in `sdk/test/fixtures/temporarystreams/`.
