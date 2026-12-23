---
title: Use streams
index: 5
---

# Use streams

A stream lets you read or write data a piece at a time. Use one when a file is too large to hold in
memory, or when you want to change a few bytes in the middle of a file and leave the rest alone.
For a small file that you want as a whole, `File.ReadAllText` and `File.WriteAllText` are simpler;
see [Read and write files](read-and-write-files.html).

The classes are .NET's, from `System.IO`: `FileStream`, `MemoryStream`, `StreamReader` and
`StreamWriter`. This page shows how to use them, and what is different in a Zero program.

## Change two bytes in a file

A file contains `0123456789`, and we want to replace `4` and `5` with dashes. A file stream has a
**position**: the place where the next read or write starts. We move it to 4 and write two bytes:

```text
 position     0 1 2 3 4 5 6 7 8 9
 before       0 1 2 3 4 5 6 7 8 9
 write "--"           - -
 after        0 1 2 3 - - 6 7 8 9
```

This example creates the file, changes it, and reads the first six bytes back. `Name` is the file
name, `"streams.tmp"`. `FileMode.Create` replaces the file if it already exists:

<!-- sample: samples/Streams.cs file-stream -->
```csharp
// A FileStream writes through its buffer, and seeks, reads and
// writes in the same file.
using (var file = new FileStream(Name, FileMode.Create))
{
    file.Write("0123456789"u8);
    file.Position = 4;
    file.Write("--"u8);
    file.Seek(0, SeekOrigin.Begin);
    Span<byte> start = stackalloc byte[6];
    file.ReadExactly(start); // "0123--"
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Streams.fs file-stream -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A FileStream writes through its buffer, and seeks, reads and writes in the
// same file.
let start: byte[] = Array.zeroCreate 6
do
    use file = new FileStream(Name, FileMode.Create)
    file.Write(ReadOnlySpan<byte>("0123456789"B))
    file.Position <- 4L
    file.Write(ReadOnlySpan<byte>("--"B))
    file.Seek(0L, SeekOrigin.Begin) |> ignore
    file.ReadExactly(Span<byte>(start)) // "0123--"
```

After the two dashes the position is 6, because each read or write moves it forward. That is why
the example calls `Seek(0, SeekOrigin.Begin)` before it reads: it goes back to the start.
`ReadExactly` then fills the whole buffer with the six bytes `0123--`. The file holds
`0123--6789`.

`"0123456789"u8` in C#, and `"0123456789"B` in F#, is text written directly as bytes.
`stackalloc byte[6]` in the C# version makes a small buffer that disappears when the method
returns.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The stream and its buffer stay in memory, about 4.2 KB, also after `Dispose`. Do this in [a function with an object scope](#free-each-stream).

</div>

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Each `FileStream` that opens a file leaves about 4.2 KB, also after `Dispose`. Keep one log open for the whole run, or open it in [a function with an object scope](#free-each-stream).

</div>

## Read and write text

`StreamReader` and `StreamWriter` turn bytes into text and back. They work on top of a stream:

```csharp no-sample
using (var writer = new StreamWriter(File.Create("log.txt")))
{
    writer.WriteLine("one");
    writer.WriteLine("two");
}
using var reader = new StreamReader(File.OpenRead("log.txt"));
string? line;
while ((line = reader.ReadLine()) != null)
    Console.WriteLine(line);
```

```text
one
two
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The writer, the reader, their buffers and every line stay in memory, about 30 KB for this example. Do this in [a function with an object scope](#free-each-stream), or keep one writer open.

</div>

In .NET you can also give the constructor a file name. Here it takes only a stream, so open the
file first, as above. Disposing the writer or the reader also disposes the stream under it. If you
still need the stream afterwards, pass `leaveOpen: true`:

```csharp no-sample
var stream = new MemoryStream();
using (var writer = new StreamWriter(stream, leaveOpen: true))
    writer.WriteLine("hello");
stream.Position = 0;
using var reader = new StreamReader(stream);
string? line = reader.ReadLine();   // "hello"
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The three objects and their buffers take about 17 KB. Do this in [a function with an object scope](#free-each-stream).

</div>

`ReadLine` creates a new string for each line. In a native Zero program these strings normally stay
in memory until the program ends, so for a very large file read bytes into one buffer instead, as in
the next section.

About encodings:

- A `StreamReader` reads only UTF-8. It skips the three marker bytes (the byte order mark) that some
  programs put at the start of a UTF-8 file.
- A `StreamWriter` writes UTF-8 without that mark. If you pass an encoding, it uses that one and
  writes its mark first, as in .NET. `Encoding.UTF8` starts with the bytes `EF BB BF`, and
  `Encoding.Unicode` writes UTF-16.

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

To copy one stream to another, use `CopyTo`:

```csharp no-sample
using (var from = File.OpenRead("photo.jpg"))
using (var to = File.Create("copy.jpg"))
    from.CopyTo(to);
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The two streams with their buffers stay in memory, about 9 KB. To copy a file again and again, use [`File.Copy` with a span](copy-move-and-delete-files.html#back-up-a-file-again-and-again), which creates nothing.

</div>

Some streams can't do everything: a network connection has no position, for example. If you don't
know what you were given, check `CanRead`, `CanWrite` and `CanSeek` first. Calling something the
stream can't do throws, as in .NET.

`Stream.Null` is a stream with nothing in it. It throws away everything you write to it.

To write a stream class of your own, override `Read` and `Write` with the `byte[]` parameter, and
the other abstract members. The versions that take a span call those, unless you override them too.

## Keep data in memory

A `MemoryStream` is a stream over memory. It grows as you write to it:

<!-- sample: samples/Streams.cs memory -->
```csharp
// A MemoryStream grows as it's written; Position moves through it.
var memory = new MemoryStream();
memory.Write("hello, "u8);
memory.Write("world"u8);
memory.Position = 7;
Span<byte> word = stackalloc byte[5];
memory.ReadExactly(word); // "world"
```

<div class="fs-alt"></div>

<!-- sample: samples/Streams.fs memory -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A MemoryStream grows as it's written; Position moves through it.
let memory = new MemoryStream()
memory.Write(ReadOnlySpan<byte>("hello, "B))
memory.Write(ReadOnlySpan<byte>("world"B))
memory.Position <- 7L
let word: byte[] = Array.zeroCreate 5
memory.ReadExactly(Span<byte>(word)) // "world"
```

`ToArray` returns a copy of the bytes. `AsSpan`, which .NET doesn't have, lets you look at them
without a copy.

**Keep a `MemoryStream` and use it again.** A new one leaves about 350 bytes behind. `memory.SetLength(0)` empties the
stream but keeps its array, so the next use creates nothing, as long as the data fits.

You can also give a `MemoryStream` an array of your own. Then it uses that array and never grows,
which sets a limit on the memory it can use:

<!-- sample: samples/Streams.cs fixed -->
```csharp
// Over a byte[] you give it, a MemoryStream never grows: memory is
// bounded, and writing past the end throws NotSupportedException.
byte[] room = new byte[16];
var bounded = new MemoryStream(room);
bounded.Write("sixteen bytes!!!"u8); // exactly full
```

<div class="fs-alt"></div>

<!-- sample: samples/Streams.fs fixed -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Over a byte[] you give it, a MemoryStream never grows: memory is bounded,
// and writing past the end throws NotSupportedException.
let room: byte[] = Array.zeroCreate 16
let bounded = new MemoryStream(room)
bounded.Write(ReadOnlySpan<byte>("sixteen bytes!!!"B)) // exactly full
```

One more byte would throw `NotSupportedException`, as in .NET.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Each call makes a new array and a new stream. Make both once, and set `bounded.Position = 0` before you write again.

</div>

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

Sometimes you must open a file again and again, for example because another program reads it in between. Each stream then
leaves about 4.2 KB behind. To free it, open the stream inside an **object scope**. While the scope is open, new objects go
into an [arena](../../concepts/glossary.html#arena), a block of memory that you made before. When it closes, they are freed:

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

The simpler [temporary scope](../../concepts/glossary.html#temporary-scope) (`Temporary.Open()`)
can't be used here, because the SDK can't check the `FileStream` constructor.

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
`samples/Streams.fs` run most of the examples on this page.
