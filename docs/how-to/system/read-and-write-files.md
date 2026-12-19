---
title: Read and write files
index: 1
---

# Read and write files

You need to save two messages and read them back as two separate lines.
Two easy mistakes can spoil the result. A second write can replace
the entire file. An append can join the messages into one line if the
first one has no line ending.

We'll use a fresh sample file so replacing its contents is safe. Look
for the difference between `WriteAllText` and `AppendAllText`, and for
the `\n` at the end of each string. It represents a newline character,
which tells the reader where one message ends and the next begins.

The [target table](#on-each-target) lists where files and directories
are available.

## A whole file at once

This writes a file, adds a line to its end, and reads it back line by line:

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

It prints:

```text
naïve café
snow ☃ and a clef 𝄞
```

<details class="lesson">
<summary>What happens if you remove the first <code>\n</code>?</summary>

The file still contains both messages. The reader now sees just one line,
starting with `naïve cafésnow`. Appending text adds exactly the characters
you supply. It doesn't insert a separator for you.

</details>

`WriteAllText` replaces a file, `AppendAllText` adds to its end, and `ReadAllText`, `ReadAllLines`
and `ReadAllBytes` read it back. `WriteAllText` and `AppendAllText` take a string or a
`ReadOnlySpan<char>`, and `WriteAllBytes` takes a `byte[]` or a `ReadOnlySpan<byte>`. `Exists` and
`Delete` complete the set. `Exists` is true for a file, readable or not, and false for a directory.

Text is read and written as .NET's `File` does it:

- Text is UTF-8 on disk and UTF-16 in a string, as with `Console` and
  [`In`](../../concepts/glossary.html#out-and-in).
- A read takes UTF-8, unless the file starts with a byte order mark for UTF-16 or UTF-32, as
  .NET's `StreamReader` does. The mark isn't part of the text.
- Bytes that aren't UTF-8 read as U+FFFD, the replacement character, as they do with `In`.
- `ReadAllLines` ends a line at `\n`, `\r` or `\r\n`.
- Text is written as UTF-8 without a mark.

To make sense of a binary file's bytes, `BinaryPrimitives` reads numbers out of them in either byte
order: `BinaryPrimitives.ReadUInt32LittleEndian(header[4..])` (see
[Binary formats](../../concepts/what-works.html#binary-formats-hex-and-base64)).

## Where the strings and arrays live

A program built with this SDK has no garbage collector
([Memory without a GC](../../concepts/memory.html)). The string, lines and bytes that `ReadAllText`,
`ReadAllLines` and `ReadAllBytes` return are made with `new`, like any other object:

| Where the call runs | Where the result goes | When it is freed |
|---|---|---|
| ordinary code | the heap | never: it stays until the program ends |
| inside [`OpenObjectScope()`](../../concepts/memory.html#ordinary-objects-in-an-arena) | the arena | when the scope closes |
| inside [`AllocateObjectsHere()`](../memory/run-dotnet-code-in-an-arena.html#or-reset-the-arena-yourself) | the arena | when you reclaim the memory, for example with `Reset()` |

Reading a settings file once at start-up needs nothing more. For repeated reads, use
`OpenObjectScope()` for each round and finish using the result before the scope closes.
Closing `AllocateObjectsHere()` only restores the previous allocator, so the results can
pile up if you never reset the arena. You can also read directly into an
[arena](../../concepts/glossary.html#arena) with `TryReadAllText`.

## If the file isn't there

When a whole-file call fails, it throws what .NET throws, with .NET's messages:

| Exception | When |
|---|---|
| `FileNotFoundException` | the file isn't there |
| `DirectoryNotFoundException` | a directory on the way isn't there |
| `UnauthorizedAccessException` | the program may not use the file, or it is a directory |
| `IOException` | anything else |

A throw ends the program unless a [`Catch.Run`](../errors/recover-from-errors.html) is waiting for
it; in zero mode a `catch` block never runs. Where a failure is expected, the `Try` forms return false instead:
`TryWriteAllText`, `TryAppendAllText`, `TryWriteAllBytes`, and `TryReadAllText` and
`TryReadAllBytes`, which read into an arena you pass:

<!-- sample: samples/Files.cs try -->
```csharp
// In an arena, and without throwing: false if it couldn't.
if (File.TryReadAllText(arena, Path, out string? text))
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

With the file from the first example, it prints:

```text
32 chars in the arena
no directory nodir.tmp to write in
```

The string `TryReadAllText` gives lives in the arena you pass, like any string from `Str.Format`,
so it goes away when the arena is [reset](../../concepts/glossary.html#reset-and-destroy).
`TryReadAllBytes` does the same for bytes. It is `unsafe`, as `Arena.AllocSpan` is, because the
span it gives you points into the arena.

To learn why a call failed, see [When something goes wrong](#when-something-goes-wrong).

## List a directory

`Directory.GetFiles` and `GetDirectories` return arrays of paths, as in .NET. Each path includes
the directory you passed in, so listing `logs` can give `logs/today.txt`:

```csharp no-sample
foreach (string path in Directory.GetFiles("logs"))
    Console.WriteLine(path);
```

[Work with paths and directories](work-with-paths-and-directories.html#list-a-directory) has
`EnumerateFiles`, `Directory.Enumerate` (a listing that allocates nothing per entry), and how to
create and delete directories.

## Copy, move and look at a file

`File.Copy` copies a file's bytes, and `File.Move` moves or renames it. Neither replaces a file
that's already there unless you pass `overwrite: true`:

<!-- sample: samples/Directories.cs copy-move -->
```csharp
// Copy and Move refuse to replace a file unless told to overwrite.
File.Copy("dirs.tmp/notes.txt", "dirs.tmp/copy.txt");
File.Move("dirs.tmp/copy.txt", "dirs.tmp/logs/moved.txt");
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs copy-move -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Copy and Move refuse to replace a file unless told to overwrite.
File.Copy("dirs.tmp/notes.txt", "dirs.tmp/copy.txt")
File.Move("dirs.tmp/copy.txt", "dirs.tmp/logs/moved.txt")
```

`Move` renames when it can. Between file systems, where a rename can't go, it copies the file and
then deletes the original. The span overloads return a `FileError`
([below](#when-something-goes-wrong)).

Construct a `FileInfo` to check a file's size or last write time:

<!-- sample: samples/Directories.cs info -->
```csharp
var info = new FileInfo("dirs.tmp/notes.txt");
long bytes = info.Length;
DateTime written = info.LastWriteTimeUtc;
```

<div class="fs-alt"></div>

<!-- sample: samples/Files.fs info -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let info = FileInfo("dirs.tmp/notes.txt")
let bytes = info.Length
let written = info.LastWriteTimeUtc
```

- `Exists` is false for a missing file, and reading its `Length` throws `FileNotFoundException`.
- A `FileInfo` keeps what it read the first time. Call `Refresh()` to pick up changes after
  that.
- For a snapshot without allocating an object, `File.GetInfo(path, out FileStatus status)` returns
  a `FileError` and fills in `Length`, `IsDirectory` and `LastWriteUnixMilliseconds`.
- Metadata, `Copy` and `Move` work where directories do ([On each target](#on-each-target)).

## An open file

A file too big to read at once is read and written piece by piece. With a string path,
`File.Create` returns a read/write `FileStream` and `File.OpenRead` a read-only one.
`File.OpenAppend` opens a write-only stream at the end. Use `using` in C# or `use` in F# to close
the stream and write out its buffer; [Use streams](use-streams.html) shows how.

For a lightweight handle, pass a span instead of a string. A `File` handle shares its open file
with every copy. `Read` fills a span you provide, so a large file can be read in pieces without
allocating:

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

That prints:

```text
Wrote 16 bytes
6 bytes at 0
6 bytes at 6
4 bytes at 12
```

The file now holds `0123--6789abcdef`: the `Seek` and the second `Write` overwrote two digits in
place.

- `Seek` moves to a byte position from the start, `Position` says where the next read or write
  happens, and `Length` is the file's size.
- `Write` takes bytes, or text, which it encodes as UTF-8.
- F# writes `"abcdef"B` for C#'s `"abcdef"u8`, and passes `&error` where C# writes `out error`.

Close each file you open: closing writes out what is buffered, and a program can only have so many
files open. `Close` is `unsafe` for the same reason `Arena.Reset` is: every copy of the handle
still points at the closed file. The `SAFETY` comment says why it can't be used afterwards
([unsafe and SAFETY comments](../../concepts/glossary.html#unsafe-and-safety-comments)). In F#,
the `[<Safety "...">]` attribute on the function says it, or the build warns (ZERO007).

## Without blocking

A read from a slow disk or a network drive blocks its thread, and with it every
[fiber](../../concepts/glossary.html#fiber) on the thread. (A fiber is one of many functions
taking turns on one thread; the library's `async` methods run on them.) The async methods don't
block:

- `File.ReadAllBytesAsync`, `ReadAllTextAsync`, `WriteAllBytesAsync`, `WriteAllTextAsync` and
  `AppendAllTextAsync`
- `FileStream`'s `ReadAsync`, `WriteAsync`, `FlushAsync` and `DisposeAsync`

The reads and writes run on an I/O thread, as in .NET on Linux, and the fiber or async method that
asked lets the others run until it's done:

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

Handing a job to the I/O thread and back costs some microseconds, more than reading a few cached
KB. So the async calls pay off for big reads and writes, slow disks and network drives, and the
blocking calls stay faster for small files on a local disk. A `FileStream`'s buffer still gathers
small reads and writes, and those need no thread.

Some things differ from .NET:

- **No threads.** Where there are no threads (DOS, UEFI, microcontrollers, WebAssembly), the calls
  block, as `Read` and `Write` do, and their tasks are done when they return.
- **One at a time.** A `FileStream` runs one operation at a time. Another call, or `Dispose`,
  while one runs ends the program.
- **Tokens.** A token is checked when an operation starts. A read already running can't be
  stopped.
- **Failures.** A file that can't be opened throws an `IOException`, which faults the task and
  ends the program unless a `Catch.Run` catches it (see
  [Recover from errors](../errors/recover-from-errors.html#async-code)). Open with
  `FileStream.TryOpen`, or check `File.Exists`, where that can happen.

## When something goes wrong

Each kind of call reports a failure in its own way:

| Call | On failure |
|---|---|
| a string overload (`ReadAllText`, `Copy`, ...) | throws, as [above](#if-the-file-isnt-there) |
| a `Try` whole-file call | returns false |
| `File.Delete` with a string | succeeds if the file is already gone and the parent directory exists |
| `File.Delete` with a span | returns false when it can't delete the file |
| a `File` handle that couldn't open its file | `IsOpen` is false, `Read` returns 0, `Position` and `Length` return -1 |

To find out why, use the forms that return a `FileError`: `None`, `NotFound`, `AccessDenied`,
`AlreadyExists`, `NotEmpty`, `NotADirectory`, `IsADirectory`, `InvalidPath`, `NoSpace` or `Other`:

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

- `OpenRead`, `Create` and `OpenAppend` take an `out FileError`.
- `OpenRead` also refuses a directory, which the C library would otherwise open on Linux and
  macOS.
- `CreateNew` creates a file only if nothing has the name yet, so no other program can create it
  in between.
- `File.Remove` is `Delete` with a reason.

## On each target

| Target | Files | Directories | What differs |
|---|---|---|---|
| Linux, macOS, Android | yes | yes | |
| iOS simulator | yes, inside the simulator | yes | |
| Windows | yes | yes | Paths go to the system as UTF-16, converted from UTF-8, so any name works, as on Linux |
| WebAssembly | only folders the runtime grants | yes | `dotnet run -p:ZeroTarget=wasm` runs wasmtime with `--dir=.`, the current directory. A program starts in `/` |
| DOS | yes | no | Names are 8.3: `files.tmp`, not `settings.json`. Files stop at 2 GB |
| UEFI | on the volume it was loaded from | no | Paths start at the root of that volume; `/` and `\` both work |
| Pico 2, Uno R4, RISC-V | in QEMU, or with a debugger attached | no | Files are the host's, through [semihosting](../../concepts/glossary.html#semihosting) |
| Pico 2, the real board | no | no | Opening a file fails |
| Commander X16 | yes | yes | On its SD card: four files open at once, no asynchronous functions; see [Build for the Commander X16](../retro/build-for-cx16.html#files-on-the-disk) |
| C64 | no | no | A program that uses `File` or `Directory` fails to link, so you find out at build time |

A program built for .NET has files too ([What works where](../../concepts/targets.html#what-works-where)).

Where a target has files but no directories (DOS, UEFI and the microcontrollers):

- Directories, `File.GetInfo`, `Copy`, `Move` and the `FileError` forms aren't there yet. A
  program that uses them still builds, each call fails with a `FileError`, and a listing has no
  entries.
- `File.Exists` says whether the file can be opened for reading.
- The system gives no reason for a failure: a file that isn't there throws
  `FileNotFoundException`, anything else `IOException`.
- There is no buffering underneath: each `Read` or `Write` is one call to DOS, the firmware or the
  host, so read and write in large pieces.

See also: the [`File` reference](../../reference/file.html), and [Read input](../text/read-input.html)
for standard input.

## How it works

`File` calls the C library's `fopen`, `fread`, `fwrite`, `fseeko`, `ftello`, `fclose` and
`remove`. They are the system's own on Linux, macOS, Windows, Android and WebAssembly. The library
supplies them itself on DOS, UEFI and the Commander X16, and on the microcontrollers picolibc's
pass each call to the host.

Directories, `File.GetInfo`, `Copy`, `Move` and the `FileError` forms need more of the system:
`opendir` and `readdir64`, `mkdir`, `rmdir`, `rename`, `stat`, `getcwd` and `chdir`. Linux's are
used directly. On macOS, Windows, Android and WebAssembly the library translates where the C
library differs, and on the Commander X16 it does them with the KERNAL.

A file can't be waited on the way a socket can, because the system calls a file always ready, then
blocks in the read. Hence the I/O thread for the async calls. Each thread that uses them gets one
I/O thread, started by its first call. The I/O thread runs the jobs in order and, when they're
done, wakes `Fiber.Run` through a pipe that it polls along with the sockets.

## In the zero-csharp repository

This section is for people working on zero-csharp itself.

- The code is in `lib/File.cs`, and `samples/Files.cs` runs the examples on this page
  (`samples/Directories.cs` the copy, move, info and error ones).
- The C functions come from `dos/runtime.c`, `efi/machine.c` and `cx16/runtime.c` on DOS, UEFI
  and the Commander X16. On the microcontrollers picolibc's go through `arm/semihost.c` to the
  host. A program built for a real Pico 2 (`arm/rp2350.c`) has no files.
- `mac/runtime.c`, `win/runtime.c`, `android/runtime.c` and `wasm/runtime.c` translate the
  directory functions where their C library differs; `win/runtime.c` also converts paths to
  UTF-16.
- `./run.sh --wasm` runs wasmtime with `--dir=.`, as `dotnet run` does.
