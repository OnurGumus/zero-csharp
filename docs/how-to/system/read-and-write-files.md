---
title: Read and write files
index: 1
---

# Read and write files

You need to save two messages and read them back as two separate lines.
Two easy mistakes can spoil the result. A second write can replace
the entire file. An append can join the messages into one line if the
first one has no line ending.

## A whole file at once

In a [new Zero project](../../get-started/install-with-dotnet.html),
replace `Program.cs` or `Program.fs` with this program. Run `dotnet run`
in a directory where you can create `messages.txt`. **Each run replaces
that file.** See [which targets support files](#on-each-target).

<!-- sample: sdk/test/fixtures/temporarydocs/Messages.cs write -->
```csharp
using System;

const string Path = "messages.txt";
File.WriteAllText(Path, "naïve café\n");
File.AppendAllText(Path, "snow ☃ and a clef 𝄞\n");
foreach (string line in File.ReadAllLines(Path))
    Console.WriteLine(line);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Messages.fs write -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System

let Name = "messages.txt"
File.WriteAllText(Name, "naïve café\n")
File.AppendAllText(Name, "snow ☃ and a clef 𝄞\n")
for line in File.ReadAllLines(Name) do
    Console.WriteLine(line)
```

Open `messages.txt` and compare it with the terminal. Both show two lines.

```text
naïve café
snow ☃ and a clef 𝄞
```

`WriteAllText` starts the file over. `AppendAllText` adds the second
message. Each `\n` marks a line ending. `ReadAllLines` reads the entire
file into an array before the loop starts, then the loop prints each line.

<details class="lesson">
<summary>What happens if you remove the first <code>\n</code>?</summary>

The file still contains both messages. The reader now sees just one line,
starting with `naïve cafésnow`. Appending text adds exactly the characters
you supply. It doesn't insert a separator for you.

</details>

For a single string including the line endings, use `ReadAllText`. For the
original bytes, use `ReadAllBytes`. `WriteAllText` and `AppendAllText` take
a string or a `ReadOnlySpan<char>`. `WriteAllBytes` takes a `byte[]` or a
`ReadOnlySpan<byte>`. `File.Exists` tests for a file and `File.Delete`
removes it.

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

For a settings file you read once at startup, keep the ordinary
`ReadAllText` call. In native Zero the string stays on the default heap
until exit. Reading the file again every second would leave a new
string there on every read.

**Can I put the read inside `Temporary.Open()`?** The native SDK currently
reports [`ZERO036`](../memory/temporary-scopes.html#when-the-sdk-refuses-a-scope)
for `File.ReadAllText`, `ReadAllLines` and `ReadAllBytes`, even if you
return only the length. The checker can't verify those calls. An
ordinary block around the read doesn't reclaim the result either.

| What you need | How to read it |
|---|---|
| One file at startup | Use the whole-file calls above. |
| Just a count or a search result from a large file | [Read in chunks](#an-open-file) and reuse one buffer. |
| A fresh copy of all the lines on each reload | Open an [object scope](../memory/run-dotnet-code-in-an-arena.html) for the read and all uses of the lines. Close it before the next reload. |
| Text or bytes in storage you already manage | Pass that arena to `TryReadAllText` or `TryReadAllBytes`. Release the storage after the last use. |

For a separate calculation on text you've already read, use a
[temporary scope](../../concepts/strings.html#use-a-string-for-one-iteration)
when the SDK can check the work. It reclaims new strings made during the
calculation. The input file's contents still belong to the caller.

## If the file isn't there

When a whole-file call fails, it throws what .NET throws, with .NET's messages:

| Exception | When |
|---|---|
| `FileNotFoundException` | the file isn't there |
| `DirectoryNotFoundException` | a directory on the way isn't there |
| `UnauthorizedAccessException` | the program may not use the file, or it is a directory |
| `IOException` | anything else |

In native Zero a throw ends the program unless [`Catch.Run`](../errors/recover-from-errors.html)
is waiting for it. If a simple yes or no is enough, the `Try` methods
return `false` on failure. `TryReadAllText` also returns `false` if the
arena can't hold the result.

A file preview shows how much text a file contains. The file could
disappear between listing the directory and opening the file.
Return `-1` for a failed read so you can tell it apart from an empty
file, which has length `0`.

Add this code to the end of the first program and run it again. Choose
a name for the second file that doesn't exist in your directory.

<!-- sample: sdk/test/fixtures/temporarydocs/Messages.cs read -->
```csharp
static int MessageLength(string path)
{
    Arena arena = Arena.Create(4096);
    int length = File.TryReadAllText(arena, path, out var text)
        ? text.Length
        : -1;
    // SAFETY: only the length leaves this function.
    unsafe { arena.Destroy(); }
    return length;
}

Console.WriteLine(MessageLength(Path));
Console.WriteLine(MessageLength("missing.txt"));
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Messages.fs read -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
[<Safety "Only the length leaves this function">]
let messageLength (path: string) =
    let arena = Arena.Create(4096un)
    let length =
        match File.TryReadAllText(arena, path) with
        | true, text -> text.Length
        | false, _ -> -1
    arena.Destroy()
    length

Console.WriteLine(messageLength Name)
Console.WriteLine(messageLength "missing.txt")
```

After the two messages you should see two more lines.

```text
32
-1
```

Why 32? `Length` counts UTF-16 code units, including both newlines.
The musical clef takes two units. The first line takes 11 units including
its newline and the second takes 21. Remove the first newline from
the write and the first number drops to 31.

**Why an arena for a number?** `TryReadAllText` takes an `Arena`
argument for the string it creates. `Temporary.Open()` returns a scope
and doesn't expose an arena. Read the length before calling `Destroy`.
The caller can still print that integer after the string is gone.

For many files you can create the arena once and
[reset it](../../concepts/glossary.html#reset-and-destroy) between reads.
`TryReadAllBytes` returns a span over the arena's bytes. It requires
`unsafe` because the span can outlive the storage. See
[When something goes wrong](#when-something-goes-wrong) if you need
to know why a call failed.

## List a directory

For a file picker that needs to keep all the paths, `Directory.GetFiles`
and `GetDirectories` return arrays. A listing of `logs` can include
`logs/today.txt`. The native SDK also reports `ZERO036` for these two
calls inside `Temporary.Open()`.

If you only need a count, [walk the directory once](work-with-paths-and-directories.html#list-a-directory)
with `Directory.Enumerate`. It reuses a buffer for each entry's name.
Read the name before advancing. Copy only the names you want to keep.

## Copy, move and look at a file

The next examples use a separate directory. Start with a file named
`dirs.tmp/notes.txt` containing `notes\n` and an empty folder named
`dirs.tmp/logs`. After the two calls, the original and `logs/moved.txt`
should both contain the same six bytes. `copy.txt` should be gone.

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

Use a disposable test file here. This example overwrites `messages.txt`
using the `Path` or `Name` from the first program.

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

Try a round trip in an async method in C# or a `task { ... }` in F#.
In C#, set `string name = "tasks.tmp";` and `byte[] data = "0123456789"u8.ToArray();`.
Both examples replace `tasks.tmp`. After the read, `back` should hold
the ten bytes you wrote.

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

Keep the input buffer alive until the write finishes. A synchronous
`Temporary.Open()` must close before an `await`. The bytes in `back` are
a new array. For repeated reads into the same space, use `FileStream.ReadAsync`
with a buffer you keep until each read completes.

If you process a whole file on each pass, a
[temporary async handler](../memory/temporary-async.html#save-an-order-and-print-the-ticket)
can reclaim the file contents and the strings you create from them
after each pass. This needs a native SDK build with checked async file
calls. Await each operation directly inside the handler.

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

- The code is in `lib/File.cs`. Run `sdk/test/run.sh temporary_docs` for the two
  message examples. See `samples/Files.cs` for file handles and `samples/Directories.cs`
  for copy, move, info and errors.
- The C functions come from `dos/runtime.c`, `efi/machine.c` and `cx16/runtime.c` on DOS, UEFI
  and the Commander X16. On the microcontrollers picolibc's go through `arm/semihost.c` to the
  host. A program built for a real Pico 2 (`arm/rp2350.c`) has no files.
- `mac/runtime.c`, `win/runtime.c`, `android/runtime.c` and `wasm/runtime.c` translate the
  directory functions where their C library differs; `win/runtime.c` also converts paths to
  UTF-16.
- `./run.sh --wasm` runs wasmtime with `--dir=.`, as `dotnet run` does.
