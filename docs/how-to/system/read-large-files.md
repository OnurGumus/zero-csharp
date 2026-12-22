---
title: Read a large file in pieces
index: 3
---

# Read a large file in pieces

`File.ReadAllBytes` puts the whole file in memory. For a file of several gigabytes that isn't possible, and
often you don't need all of it at once. This page shows how to go through a file with one small buffer, so that the
program needs the same little memory for a file of any size. It uses a **file handle**, which creates no objects.

`FileStream`, which you may know from .NET, can read in pieces too, and other methods accept it because it is a
`Stream`. [Use streams](use-streams.html) shows it. Choose a file handle when you open many files, or when the
program runs on a small machine. Each `FileStream` is an object with a buffer of 4096 bytes, and a native
Zero program has no garbage collector to free it.

## Write a file and read it six bytes at a time

`Path` in C#, and `Name` in F#, is the name of a test file. **The example replaces that file.** Add
`const string Path = "files.tmp";` or `let Name = "files.tmp"` before it.

<!-- sample: samples/Files.cs open -->
```csharp
File file = File.Create(Path.AsSpan());
if (!file.IsOpen)
    return;
file.Write("0123456789");
file.Write("abcdef"u8);
Console.WriteLine($"Wrote {file.Length} bytes");

file.Seek(4);
file.Write("--");
unsafe { file.Close(); } // SAFETY: file isn't used after this.

File input = File.OpenRead(Path.AsSpan());
Span<byte> chunk = stackalloc byte[6];
int count;
while ((count = input.Read(chunk)) > 0)
    Console.WriteLine($"{count} bytes at {input.Position - count}");
unsafe { input.Close(); } // SAFETY: input isn't used after this.
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs open -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A file is a handle to close: [<Safety>] says why nothing uses it after.
[<Safety "file isn't used after Close">]
let writeDigits () =
    let file = File.Create(Name.AsSpan())
    if file.IsOpen then
        file.Write("0123456789") |> ignore
        file.Write(ReadOnlySpan<byte>("abcdef"B)) |> ignore
        printfn "Wrote %d bytes" file.Length
        file.Seek(4L) |> ignore
        file.Write("--") |> ignore
        file.Close()

[<Safety "input isn't used after Close">]
let readInChunks () =
    let input = File.OpenRead(Name.AsSpan())
    let chunk: byte[] = Array.zeroCreate 6
    let mutable count = input.Read(Span<byte>(chunk))
    while count > 0 do
        printfn "%d bytes at %d" count (input.Position - int64 count)
        count <- input.Read(Span<byte>(chunk))
    input.Close()

writeDigits ()
readInChunks ()
```

```text
Wrote 16 bytes
6 bytes at 0
6 bytes at 6
4 bytes at 12
```

### Open the file

`File.Create` empties the file or makes a new one. `File.OpenRead` opens an existing file for reading, and
`File.OpenAppend` opens a file for writing at its end.

**`AsSpan()` decides what you get.** With a plain string, these three calls return a `FileStream`, as in .NET. With
a span, they return a `File`, which is the handle. (A span is a view of text or bytes that are already in memory.)

A handle call doesn't throw if it can't open the file. Look at `IsOpen` instead, as the example does after `Create`.

### Read into one buffer

The buffer, `chunk`, has room for six bytes. `Read` fills it and returns how many bytes it got. The loop ends when
`Read` returns 0, which means that nothing is left. The file has 16 bytes, so the reads give 6, 6 and 4:

```text
 the file        0123--6789abcdef
 first read      0123--                 chunk holds these 6 bytes
 second read           6789ab           they replace the first 6
 third read                  cdef       only 4 are left, so Read returns 4
```

After the last read, only the first four bytes of `chunk` are new. The other two are left from the read before. So
always use the number that `Read` returned, and never the length of the buffer.

Six bytes make the example easy to follow. In a real program use a few thousand, because every `Read` has a cost.

### Go to another place

The file has a **position**, the place where the next read or write begins. It moves forward by itself.

- `Seek(4)` sets it to the fifth byte, because positions start at 0. The example then writes `--` over the digits
  `4` and `5`. The rest of the file stays as it was.
- `Position` tells you where you are. After reading `count` bytes, `Position - count` is where they began.
- `Length` is the size of the file in bytes.

### Write text or bytes

`Write` accepts both. It stores text as UTF-8. `"abcdef"u8` in C#, or `"abcdef"B` in F#, is text that is already
written as bytes.

### Close the file

Always call `Close`. It writes out what is still waiting in memory. A program can also have only a limited number of
files open at the same time.

`Close` needs `unsafe` in C#. A handle is only a small value that refers to the open file, so if you copy it, both
copies mean the same file. After `Close`, neither may be used, and the compiler can't check that. The `SAFETY`
comment says why it is true here. In F#, write the reason in a `[<Safety "...">]` attribute on the function.
Without it, the build gives the warning ZERO007.

<a id="when-something-goes-wrong"></a>

## Find out why a file didn't open

`IsOpen` only says *that* the file didn't open. To learn why, add an `out FileError` argument:

<!-- sample: samples/Directories.cs errors -->
```csharp
// OpenRead, Create and OpenAppend can say why they failed.
File file = File.OpenRead("dirs.tmp/none", out FileError error);
// file.IsOpen is false, and error is FileError.NotFound
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs errors -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// OpenRead, Create and OpenAppend can say why they failed.
let mutable error = FileError.None
let missing = File.OpenRead("dirs.tmp/none", &error)
// missing.IsOpen is false, and error is FileError.NotFound
```

You don't need `AsSpan()` here, because only the handle calls have this argument. The other reasons are listed in
[Find out why a call failed](copy-move-and-delete-files.html#when-something-goes-wrong).

If you use a handle that isn't open, nothing breaks: `Read` returns 0, and `Position` and `Length` are -1. That also
means that **you won't notice the mistake** unless you check. A missing file looks like an empty one.

## Create a file only if it isn't there

`File.CreateNew` fails if anything has the name already. You can use that to make sure that your program runs only
once at a time. The first copy creates a file, and the second copy finds it there:

```csharp no-sample
File mine = File.CreateNew("app.lock", out FileError error);
if (error == FileError.AlreadyExists)
{
    Console.WriteLine("another copy is running");
}
else if (error == FileError.None)
{
    Console.WriteLine("started");
    unsafe { mine.Close(); } // SAFETY: mine isn't used after this.
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "the file isn't used after Close">]
let claim () =
    let mutable error = FileError.None
    let mine = File.CreateNew("app.lock", &error)
    if error = FileError.AlreadyExists then
        Console.WriteLine("another copy is running")
    elif error = FileError.None then
        Console.WriteLine("started")
        mine.Close()

claim ()
```

The first run prints `started`, and every later run prints `another copy is running`. So the program has to delete
`app.lock` when it ends. If it crashes first, someone has to delete the file by hand.

`File.Exists` followed by `File.Create` isn't safe for this. Two programs could both see that the file is missing, and
then both create it. `CreateNew` does both steps as one.

## Limits

- Handles work wherever files work. The table in
  [Where files work](read-and-write-files.html#on-each-target) lists the systems.
- On DOS, UEFI and microcontrollers, the calls with a `FileError` can't say why they failed. The reason there is
  usually `Other`. Each `Read` or `Write` is also one call to the system, so use large pieces.
- A read from a slow disk stops everything else on the same thread. If other tasks must go on, see
  [Read and write files with async and await](read-files-with-async.html).

See also: the [`File` reference](../../reference/file.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The handle is the `File` struct in `lib/File.cs`.
`samples/Files.cs`, `samples/Directories.cs` and `samples/Files.fs` test it.
