---
title: Read and write files
index: 1
---

# Read and write files

Most programs touch a file sooner or later: settings to read, a log to add to, a result to save.
.NET's `File` class does that in one call each, and the same calls work here: `File.ReadAllText`,
`WriteAllText`, `ReadAllLines` and the rest, with .NET's names, answers and exceptions. For a file too
big to read at once, an open file is read and written piece by piece. `lib/File.cs` has both, on
every target but the C64. Text is UTF-8 on disk and UTF-16 in a string, as with `Console` and `In`.
`samples/Files.cs` runs every example below.

Coming from .NET, the whole-file calls are the same. Three things are not:

| In .NET | Here |
|---|---|
| `File.OpenRead`, `Create` and `OpenAppend` return a `FileStream` | They return a `File`: a small handle with `Read`, `Write`, `Seek` and `Close` that doesn't throw ([An open file](#an-open-file)). For a `FileStream`, write `new FileStream(...)` ([Use streams](use-streams.html)) |
| `new FileInfo(path)`, a class with many members | `File.GetInfo(path, out FileInfo info)`, a struct of three fields: `Length`, `IsDirectory`, `LastWriteUnixMilliseconds` |
| `File.Copy` and `File.Move` throw; `File.Delete` returns nothing | `Copy` and `Move` return a `FileError`, and `Delete` returns false when it couldn't ([Copy, move and look at a file](#copy-move-and-look-at-a-file)) |

## A whole file at once

`File` has .NET's calls for a whole file, with .NET's names and answers: `WriteAllText` replaces a
file, `AppendAllText` adds to its end, and `ReadAllText`, `ReadAllLines` and `ReadAllBytes` read it
back:

<!-- sample: samples/Files.cs whole -->
```csharp
File.WriteAllText(Path, "naïve café\n");
File.AppendAllText(Path, "snow ☃ and a clef 𝄞\n");
foreach (string line in File.ReadAllLines(Path))
    Console.WriteLine(line);
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs whole -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
File.WriteAllText(Name, "naïve café\n")
File.AppendAllText(Name, "snow ☃ and a clef 𝄞\n")
for line in File.ReadAllLines(Name) do
    Console.WriteLine(line)
```

What they read is made with `new`, like any other object: on the heap, or in the arena of an
[object scope](../../concepts/memory.html#ordinary-objects-in-an-arena) you have open. `WriteAllText` and `AppendAllText`
take a string or a `ReadOnlySpan<char>`, `WriteAllBytes` a `byte[]` or a `ReadOnlySpan<byte>`.

When they fail they throw what .NET throws: `FileNotFoundException` for a file that isn't there,
`DirectoryNotFoundException` when a directory on the way isn't, `UnauthorizedAccessException` for a
directory or a file the program may not use, `IOException` for the rest, with .NET's messages.
A throw ends the program unless a [`Catch.Run`](../errors/recover-from-errors.html) is waiting for it.
Where a failure is expected, the `Try` forms return false instead: `TryWriteAllText`,
`TryAppendAllText`, `TryWriteAllBytes`, and `TryReadAllText` and `TryReadAllBytes`, which read into
an arena you pass:

<!-- sample: samples/Files.cs try -->
```csharp
// In an arena, and without throwing: false if it couldn't.
if (File.TryReadAllText(arena, Path, out string text))
    Console.WriteLine($"{text.Length} chars in the arena");
if (!File.TryWriteAllText("nodir.tmp/x.tmp", "x"))
    Console.WriteLine("no directory nodir.tmp to write in");
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs try -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// In an arena, and without throwing: false if it couldn't.
match File.TryReadAllText(arena, Name) with
| true, text -> printfn "%d chars in the arena" text.Length
| false, _ -> ()
if not (File.TryWriteAllText("nodir.tmp/x.tmp", "x")) then
    printfn "no directory nodir.tmp to write in"
```

The string `TryReadAllText` gives lives in the arena you pass, like any string from `Str.Format`, so
it goes away when the arena is reset. `TryReadAllBytes` does the same for bytes; it is `unsafe`, as
`Arena.AllocSpan` is, because the span it gives you points into the arena. `Exists` and `Delete`
complete the set. `Exists` is true for a file, readable or not, and false for a directory. (On DOS,
UEFI and microcontrollers it says whether the file can be opened for reading, and there the system
gives no reason for a failure: a file that isn't there throws `FileNotFoundException`, anything else
`IOException`.)

Text is read as .NET's `StreamReader` reads it: UTF-8, unless the file starts with a byte order mark
for UTF-16 or UTF-32, and the mark isn't part of the text. `ReadAllLines` ends a line at `\n`, `\r`
or `\r\n`. Text is written as UTF-8 without a mark.

Bytes that aren't UTF-8 read as U+FFFD, the replacement character, as they do with `In`.

## An open file

`File.Create`, `File.OpenRead` and `File.OpenAppend` return a `File`, a handle like `Arena`: one
pointer, and copies share the file. `Read` fills a span you provide, so a large file can be read in
pieces without allocating:

<!-- sample: samples/Files.cs open -->
```csharp
File file = File.Create(Path);
if (!file.IsOpen)
    return;
file.Write("0123456789");
file.Write("abcdef"u8);
Console.WriteLine($"Wrote {file.Length} bytes");

file.Seek(4);
file.Write("--");
unsafe { file.Close(); } // SAFETY: file isn't used after this.

File input = File.OpenRead(Path);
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
    let file = File.Create(Name)
    if file.IsOpen then
        file.Write("0123456789") |> ignore
        file.Write(ReadOnlySpan<byte>("abcdef"B)) |> ignore
        printfn "Wrote %d bytes" file.Length
        file.Seek(4L) |> ignore
        file.Write("--") |> ignore
        file.Close()

[<Safety "input isn't used after Close">]
let readInChunks () =
    let input = File.OpenRead(Name)
    let chunk: byte[] = Array.zeroCreate 6
    let mutable count = input.Read(Span<byte>(chunk))
    while count > 0 do
        printfn "%d bytes at %d" count (input.Position - int64 count)
        count <- input.Read(Span<byte>(chunk))
    input.Close()

writeDigits ()
readInChunks ()
```

That prints:

```text
Wrote 16 bytes
6 bytes at 0
6 bytes at 6
4 bytes at 12
```

`Seek` moves to a byte position from the start, `Position` says where the next read or write
happens, and `Length` is the file's size. `Write` takes bytes, or text, which it encodes as UTF-8.

`Close` is `unsafe` for the same reason `Arena.Reset` is: every copy of the handle still points at the
closed file. The `SAFETY` comment says why it can't be used afterwards; in F#, the `[<Safety "...">]`
attribute on the function does, or the build warns (ZERO007). Close each file you open: it writes out
what is buffered, and a program can only have so many open. F# writes `"abcdef"B` for C#'s
`"abcdef"u8`, and passes `&error` where C# writes `out error`.

To make sense of a binary file's bytes, `BinaryPrimitives` reads numbers out of them in either byte
order: `BinaryPrimitives.ReadUInt32LittleEndian(header[4..])` (see
[Binary formats](../../concepts/what-works.html#binary-formats-hex-and-base64)).

## Without blocking

A read from a slow disk or a network drive blocks its thread, and with it every fiber on the thread.
The async methods don't. They are `File.ReadAllBytesAsync`, `ReadAllTextAsync`, `WriteAllBytesAsync`,
`WriteAllTextAsync` and `AppendAllTextAsync`, and `FileStream`'s `ReadAsync`, `WriteAsync`,
`FlushAsync` and `DisposeAsync`. The reads and writes run on an I/O thread, as in .NET on Linux,
and the fiber or async method that asked lets the others run until it's done:

<!-- sample: samples/Tasks.cs files -->
```csharp
// The write and the read run on another thread; this async
// method waits, and the others run meanwhile.
await File.WriteAllBytesAsync(name, data);
byte[] back = await File.ReadAllBytesAsync(name);
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs files -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// The write and the read run on another thread; this task waits, and
// the others run meanwhile.
do! File.WriteAllBytesAsync("tasks.tmp", "0123456789"B)
let! back = File.ReadAllBytesAsync("tasks.tmp")
```

A file can't be waited on the way a socket can, because the system calls a file always ready, then
blocks in the read. Hence the thread. Each thread that uses the async calls gets one I/O thread, started
by its first call. The I/O thread runs the jobs in order and, when they're done, wakes `Fiber.Run` through
a pipe that it polls along with the sockets. Handing a job over and back costs some microseconds, more
than reading a few cached KB. So the async calls pay off for big reads and writes, slow disks and
network drives, and the blocking calls stay faster for small files on a local disk. A `FileStream`'s
buffer still gathers small reads and writes, and those need no thread. Where there are no threads
(DOS, UEFI, microcontrollers, WebAssembly), the calls block, as `Read` and `Write` do, and their tasks are done
when they return.

Some things differ from .NET:

- **One at a time.** A `FileStream` runs one operation at a time. Another call, or `Dispose`, while
  one runs ends the program.
- **Tokens.** A token is checked when an operation starts. A read already running can't be stopped.
- **Failures.** A file that can't be opened throws an `IOException`, which faults the task and ends
  the program unless a `Catch.Run` catches it (see
  [Recover from errors](../errors/recover-from-errors.html#async-code)). Open with `FileStream.TryOpen`, or
  check `File.Exists`, where that can happen.

## When something goes wrong

Apart from .NET's whole-file calls above, nothing in `File` ends the program. A file that can't be
opened gives a handle whose `IsOpen` is false, and every method on it does nothing: `Read` returns 0,
`Position` and `Length` return -1. The `Try` whole-file functions return false.

To find out why, use the forms that return a `FileError`: `None`, `NotFound`, `AccessDenied`,
`AlreadyExists`, `NotEmpty`, `NotADirectory`, `IsADirectory`, `InvalidPath`, `NoSpace` or `Other`:

<!-- sample: samples/Directories.cs errors -->
```csharp
// OpenRead, Create and OpenAppend can say why they failed.
File file = File.OpenRead("dirs.tmp/none", out error);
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

`OpenRead`, `Create` and `OpenAppend` take an `out FileError`. `OpenRead` also refuses a directory,
which the C library would otherwise open on Linux and macOS. `CreateNew` creates a file only if
nothing has the name yet, so no other program can create it in between. `File.Remove` is `Delete` with
a reason.

## Copy, move and look at a file

`File.Copy` copies a file's bytes, and `File.Move` moves or renames it. Neither replaces a file that's
already there unless you pass `overwrite: true`:

<!-- sample: samples/Directories.cs copy-move -->
```csharp
// Copy and Move refuse to replace a file unless told to overwrite.
error = File.Copy("dirs.tmp/notes.txt", "dirs.tmp/copy.txt");
FileError again = File.Copy("dirs.tmp/notes.txt", "dirs.tmp/copy.txt");
// again is FileError.AlreadyExists
File.Move("dirs.tmp/copy.txt", "dirs.tmp/logs/moved.txt");
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs copy-move -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Copy and Move refuse to replace a file unless told to overwrite.
let copied = File.Copy("dirs.tmp/notes.txt", "dirs.tmp/copy.txt")
let again = File.Copy("dirs.tmp/notes.txt", "dirs.tmp/copy.txt")
// again is FileError.AlreadyExists
File.Move("dirs.tmp/copy.txt", "dirs.tmp/logs/moved.txt") |> ignore
```

`Move` renames when it can. Between file systems, where a rename can't go, it copies the file and then
deletes the original. `File.GetInfo` returns a file's length, whether it's a directory, and when it was
last written:

<!-- sample: samples/Directories.cs info -->
```csharp
// GetInfo: a file's length, whether it's a directory, and when it was
// last written (milliseconds since 1970, as Clock.UnixMilliseconds).
File.GetInfo("dirs.tmp/notes.txt", out FileInfo info);
long age = Clock.UnixMilliseconds - info.LastWriteUnixMilliseconds;
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs info -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// GetInfo: a file's length, whether it's a directory, and when it was last
// written (milliseconds since 1970, as Clock.UnixMilliseconds).
let mutable info = FileInfo()
File.GetInfo("dirs.tmp/notes.txt", &info) |> ignore
let age = Clock.UnixMilliseconds - info.LastWriteUnixMilliseconds
```

The error codes, `Copy`, `Move` and `GetInfo` work where directories do (see
[On each target](#on-each-target)).

## On each target

`File` calls the C library's `fopen`, `fread`, `fwrite`, `fseeko`, `ftello`, `fclose` and `remove`.
They are the system's own on Linux, macOS, Windows, Android and WebAssembly. `dos/runtime.c`,
`efi/machine.c` and `cx16/runtime.c` supply them on DOS, UEFI and the Commander X16, and on the
microcontrollers (Pico 2, Uno R4, RISC-V) picolibc's go through `arm/semihost.c` to the host.

Directories, `File.GetInfo`, `Copy`, `Move` and the `FileError` forms need more of the system:
`opendir` and `readdir64`, `mkdir`, `rmdir`, `rename`, `stat`, `getcwd` and `chdir`. Linux's are used
directly; `mac/runtime.c`, `win/runtime.c`, `android/runtime.c` and `wasm/runtime.c` translate where
their C library differs, and `cx16/runtime.c` does them with the KERNAL. DOS, UEFI and the
microcontrollers don't have them yet: a program that uses them there still builds, each call fails
with a `FileError`, and a listing has no entries.

| Target | Files | Directories | What differs |
|---|---|---|---|
| Linux, macOS, Android | yes | yes | |
| Windows | yes | yes | Paths go to the system as UTF-16, converted from UTF-8 by `win/runtime.c`, so any name works, as on Linux |
| WebAssembly | yes | yes | Only the directories the runtime grants: `./run.sh --wasm` runs wasmtime with `--dir=.`, the current directory. A program starts in `/` |
| DOS | yes | no | Names are 8.3: `files.tmp`, not `settings.json`. Files stop at 2 GB |
| UEFI | yes | no | Paths start at the root of the volume the program was loaded from; `/` and `\` both work |
| Pico 2, Uno R4, RISC-V | in QEMU, or with a debugger attached | no | Files are the host's, through semihosting. Built for a real Pico 2 (`arm/rp2350.c`), a program has no files: opening one fails |
| Commander X16 | yes | yes | On its SD card: four files open at once, no asynchronous functions; see [Build for the Commander X16](../retro/build-for-cx16.html#files-on-the-disk) |
| C64 | no | no | A program that uses `File` or `Directory` fails to link, so you find out at build time |

On DOS, UEFI and the microcontrollers there is no buffering underneath: each `Read` or `Write` is one
call to DOS, the firmware or the host, so read and write in large pieces.

See also: the [`File` reference](../../reference/file.html), and [Read input](../text/read-input.html) for
standard input.
