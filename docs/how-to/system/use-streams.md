---
title: Use streams
index: 3
---

# Use streams

A file contains `0123456789`. You need to replace the digits 4 and 5 with
dashes, leaving the rest in place. Reading and rewriting the whole file
would work for ten bytes. What if the file is ten gigabytes?

A **stream** lets you read or write a piece at a time. A file stream also
keeps a position, the place where the next read or write begins. Here we
can jump straight to the two bytes we want to change.

```text
Position     0 1 2 3 4 5 6 7 8 9
Before       0 1 2 3 4 5 6 7 8 9
Write at 4           - -
After        0 1 2 3 - - 6 7 8 9
```

Use `System.IO` for `FileStream` and `MemoryStream`. For small files you
want in full, [one call can be enough](read-and-write-files.html).

## A stream over a file

Set `const string Name = "streams.tmp";` in C# or `let Name = "streams.tmp"`
in F#. `FileMode.Create` replaces that file if it exists. The same stream
writes ten digits, overwrites two of them and reads the first six bytes back.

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

The two-byte write leaves the position at 6. A read from there would start
with `6` and have just four bytes left. `Seek(0, SeekOrigin.Begin)` moves
back to the beginning so `ReadExactly` can get all six bytes, `0123--`.
The file still holds `0123--6789`.

A `FileStream` opens a file with
a `FileMode` and a `FileAccess`, as in .NET. With a string path, `File.OpenRead(path)` and
`File.Create(path)` return one too.

## What to do differently from .NET

Most stream code runs as it does on .NET. These are the places where it doesn't:

| On .NET | Here |
|---|---|
| A `catch` block handles a file that won't open | A throw ends the program unless a [`Catch.Run`](../errors/recover-from-errors.html) is waiting for it. Open with [`TryOpen`](#files) where failing is expected |
| An `Append` stream can overwrite what it appended | Its writes always go to the end of the file, wherever `Seek` went ([Files](#files)) |
| `StreamReader` reads any encoding | It reads UTF-8 only ([Text](#text)) |
| `BufferedStream` adds a buffer | There is none: `FileStream` has a buffer of its own |

And always dispose a `FileStream`, with `using` as in the example above. Its reads and writes go
through a buffer, and disposing is what writes out the rest of that buffer and closes the file:

```text
 log.Write("one\n")          buffer: one\n          file on disk: (empty)
 log.Write("two\n")          buffer: one\ntwo\n     file on disk: (empty)
 end of using (Dispose)      buffer written out    file on disk: one\ntwo\n
```

What's still in the buffer is written out when the stream is disposed, and not otherwise:

- A stream that's never disposed loses whatever is still in its buffer.
- When a `Catch.Run` closes the files opened inside it after a throw, it doesn't write out what
  their streams still held.
- `Flush` writes the buffer out without closing, as in .NET.

## Any stream

`Stream` is an abstract class, as in .NET, so a function that takes one works with all of them:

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

- `Read` fills a span and returns how many bytes came, or 0 at the end.
- `ReadExactly` and `ReadAtLeast` keep reading until they have enough.
- `Write`, `ReadByte`, `WriteByte`, `Seek`, `Position`, `Length`, `CopyTo` and `Flush` work as in
  .NET.
- `Stream.Null` reads nothing and throws writes away.
- Check `CanRead`, `CanWrite` and `CanSeek` before a call that the stream may not support: what
  .NET would throw for ends the program here, unless a `Catch.Run` is waiting for it.

To write a stream of your own, override the `byte[]` `Read` and `Write` and the rest of the
abstract members. The span forms go through those unless you override them too.

## In memory

A `MemoryStream` grows as it's written:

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

`ToArray` copies the bytes out. `AsSpan`, which .NET doesn't have, looks at them without copying.
`SetLength`, `Capacity`, `WriteTo` and `GetBuffer` are there too.

Made over a `byte[]` you give it, a `MemoryStream` never grows, so its memory can't run away.
Writing past the end of that array throws `NotSupportedException`, as in .NET. With no
`Catch.Run` waiting for it, that ends the program:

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

## Files

Every `FileMode` works: `Open`, `Create`, `CreateNew`, `OpenOrCreate`, `Truncate` and `Append`.
Opening a file that isn't there, or a `CreateNew` file that is, throws an `IOException`, as in
.NET, and that ends the program. Where failing is expected, `TryOpen` returns the reason as a
`FileError` instead:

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

After it, the log file holds `one` and `two`, one per line.

An `Append` stream starts at the end of the file and can seek from there, though not back over
what the file already held. Its writes always go to the end, wherever `Seek` went; .NET's would
overwrite what the stream itself had appended.

The buffer:

- Reads and writes go through a buffer of 4096 bytes, or whatever size you pass as `bufferSize`
  (0 or 1 for none).
- A read or write bigger than the buffer skips it and goes straight to the file.
- The buffer is the stream's own byte array; the C library's own buffering is turned off.

Limits:

- On DOS, UEFI and microcontrollers the `FileError` reason is always `Other`.
- `FileShare` is accepted, but no system here enforces it.
- `FileStream.SetLength` isn't there yet.

## Memory from an arena

A stream has two lifetimes. Disposing it flushes buffered writes and
closes the file. In native Zero, the stream object and its byte array
still occupy memory. If you're writing many records to the same file,
open one stream and reuse it.

For a batch of short-lived streams, the example below measures how
much of a 16 KB arena a stream with an 8 KB buffer uses. The native
temporary checker can't verify the `FileStream` constructor. Here
`AllocateObjectsHere()` lets the sample inspect the arena after the
stream closes. The storage stays allocated until the arena is reset
or destroyed.

<!-- sample: samples/Streams.cs arena -->
```csharp
// Inside an arena's AllocateObjectsHere scope a stream, and its
// buffer, come from the arena. Dispose the stream before the arena
// goes: what's still buffered is written then.
Arena arena = Arena.Create(16 * 1024);
nuint before = arena.Used;
unsafe
{
    // SAFETY: the stream is disposed before the arena is destroyed.
    using (arena.AllocateObjectsHere())
    using (var file = new FileStream(Name, FileMode.Create,
        FileAccess.Write, FileShare.None, bufferSize: 8192))
    {
        file.Write("from the arena"u8);
    }
}
nuint used = arena.Used - before; // over 8192: the buffer
unsafe { arena.Destroy(); } // SAFETY: nothing from it is used after this
```

<div class="fs-alt"></div>

<!-- sample: samples/Streams.fs arena -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Inside an arena's object scope a stream, and its buffer, come from the
// arena. Dispose the stream before the arena goes: what's still buffered is
// written then.
let streams = Arena.Create(16un * 1024un)

[<Safety "the stream is disposed before the scope closes">]
let writeFromArena () =
    use _ = streams.AllocateObjectsHere()
    use file =
        new FileStream(
            Name, FileMode.Create, FileAccess.Write, FileShare.None, 8192)
    file.Write(ReadOnlySpan<byte>("from the arena"B))

let before = streams.Used
writeFromArena ()
let used = streams.Used - before // over 8192: the buffer
```

Dispose the stream before the arena is reset or destroyed. After that the stream's memory is gone,
as any object's in the arena would be. Because the buffer is the stream's own and no C code holds
on to it, an undisposed stream only loses its unwritten bytes; it can't corrupt anything.

## Text

`StreamReader` and `StreamWriter` read and write text over any `Stream`, as in .NET: `ReadLine`,
`ReadToEnd`, `WriteLine`, `AutoFlush`. Dispose (or flush) the writer before reading what it wrote:

```csharp no-sample
var stream = new MemoryStream();
using (var writer = new StreamWriter(stream, leaveOpen: true))
    writer.WriteLine("hello");
stream.Position = 0;
using var reader = new StreamReader(stream);
string? line = reader.ReadLine();   // "hello"
```

- A reader reads UTF-8 only, and skips a UTF-8 byte order mark at the start.
- A writer writes UTF-8 without a mark by default, as .NET's does. Given an encoding, it writes in
  that encoding, starting with that encoding's mark, as on .NET: `Encoding.UTF8` writes the
  bytes `EF BB BF` first, and `Encoding.Unicode` writes UTF-16.

A program's standard streams are these too (see [Start programs](start-programs.html)).

## Async methods

`Stream` has .NET's `ReadAsync`, `WriteAsync`, `FlushAsync`, `CopyToAsync`, `ReadExactlyAsync`,
`ReadAtLeastAsync` and `DisposeAsync`, so `await using` and code written for .NET work. How they
wait depends on the stream:

| Stream | How an async call waits |
|---|---|
| `FileStream` | The read or write runs on another thread, and the other [fibers](../../concepts/glossary.html#fiber) and tasks run meanwhile (see [Read and write files](read-and-write-files.html#without-blocking)) |
| `MemoryStream` | There's nothing to wait for, so they finish at once |
| A pipe's stream | In a fiber, the wait lets the other fibers run |
| `NetworkStream` | The wait blocks nothing at all (see [Use the network](../network/use-the-network.html#async-methods)) |

A subclass can override `ReadAsync(Memory<byte>, CancellationToken)` and
`WriteAsync(ReadOnlyMemory<byte>, CancellationToken)` with ones that truly wait.

## Between fibers

`Pipe.AsStream` (see [Run green threads](../concurrency/use-fibers.html)) turns a pipe between
fibers into a `Stream`. There, `Read` waits for bytes and lets the other fibers run in the
meantime.

## What isn't here

- **`catch` blocks:** a throw ends the program unless a
  [`Catch.Run`](../errors/recover-from-errors.html) is waiting for it, and that closes the files
  opened inside it without writing out what their streams still held. Check `CanRead`, `CanWrite`
  and `CanSeek`, and open files with `TryOpen`, where failing is expected.
- **`BufferedStream`:** `FileStream` has a buffer of its own.
- **`FileStream.SetLength`:** not there yet.

See also: [Read and write files](read-and-write-files.html), and the
[`Stream`](../../reference/stream.html) reference.

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The streams are in `lib/Streams.cs`, the
readers and writers in `lib/TextStreams.cs`, and `samples/Streams.cs` runs every example on this
page but the text one.
