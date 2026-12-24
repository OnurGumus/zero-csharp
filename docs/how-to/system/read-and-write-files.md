---
title: Read and write files
index: 1
---

# Read and write files

You want to save some text in a file, add to it later, and read it back. This page shows how to do that
with the same `File` class as in .NET. It also shows what to do when a file isn't there, and which .NET
methods you have to replace with something else.

<a id="a-whole-file-at-once"></a>

## Write two lines and read them back

In a [new Zero project](../../get-started/install-with-dotnet.html), replace the contents of `Program.cs` or
`Program.fs` with this program. **It replaces the file `messages.txt`** in the folder where you run it, so
make sure that you don't have a file with that name there.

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

Start it with `dotnet run`:

```text
naïve café
snow ☃ and a clef 𝄞
```

The program makes three calls:

- `WriteAllText` creates the file. If the file is already there, its old contents are lost.
- `AppendAllText` adds text at the end and keeps what was there. It also creates the file if there is none.
- `ReadAllLines` reads the whole file and gives you an array with one string for each line.

**Each `\n` ends a line, and you have to write it yourself.** `AppendAllText` adds exactly the characters
that you give it. Without the first `\n`, both messages would be on one line, and `ReadAllLines` would return
one string that starts with `naïve cafésnow`.

A name without a folder, such as `messages.txt`, means a file in the current directory. That is the folder
where you started the program.

## Choose the right call

These methods read or write a whole file at once:

| What you want | Call |
|---|---|
| Replace a file with text | `File.WriteAllText(path, text)` |
| Add text at the end | `File.AppendAllText(path, text)` |
| Read all the text as one string | `File.ReadAllText(path)` |
| Read the lines into an array | `File.ReadAllLines(path)` |
| Replace a file with bytes | `File.WriteAllBytes(path, bytes)` |
| Read all the bytes | `File.ReadAllBytes(path)` |
| Find out whether a file is there | `File.Exists(path)` |
| Delete a file | `File.Delete(path)` |

There is no `File.WriteAllLines`. Join the lines yourself, and add the last line ending:

```csharp no-sample
string[] fruit = { "apple", "pear" };
File.WriteAllText("fruit.txt", string.Join("\n", fruit) + "\n");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let fruit = [| "apple"; "pear" |]
File.WriteAllText("fruit.txt", String.Join("\n", fruit) + "\n")
```

For a file you write often, you can avoid building one large string with
`Join` and `+`. Write the lines one at a time and put the stream and writer
in a [temporary scope](use-streams.html#read-and-write-text). The scoped
examples on this page need a native SDK build newer than 0.27.0.

<!-- sample: sdk/test/fixtures/temporarystreams/Program.cs write-lines -->
```csharp
static void WriteLines(string path, string[] lines)
{
    using var scope = Temporary.Open();
    using var writer = new StreamWriter(File.Create(path));
    foreach (string line in lines)
    {
        writer.Write(line);
        writer.Write("\n");
    }
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarystreams/Program.fs write-lines -->
```fsharp no-check reason="the temporary_streams SDK test builds and runs it"
let writeLines (path: string) (lines: string[]) =
    use scope = Temporary.Open()
    use writer = new StreamWriter(File.Create(path))
    for line in lines do
        writer.Write(line)
        writer.Write("\n")
```

Pass `"fruit.txt"` and the `fruit` array above. Writing `"\n"` explicitly
keeps the same line endings on every platform, including after the last
item. The writer closes the file before the scope frees both buffers.

If you read bytes, you often need the numbers in them. `BinaryPrimitives` gets them out, for example with
`BinaryPrimitives.ReadUInt32LittleEndian(bytes)`. See
[Read and write numbers in a binary format](../../concepts/bits-and-bytes.html#binary-formats-hex-and-base64).

<a id="an-open-file"></a>

## Write or read one line at a time

A program that writes a log, or reads a long file, works with one line after another. `StreamWriter` and
`StreamReader` do that. They have one difference from .NET: **the constructors don't take a file name.** If you
write `new StreamReader("log.txt")`, the C# build stops with this error:

```text
error CS1503: Argument 1: cannot convert from 'string' to 'System.IO.Stream'
```

Open the file first, and pass what you get:

| In .NET | Here |
|---|---|
| `new StreamReader("log.txt")` or `File.OpenText("log.txt")` | `new StreamReader(File.OpenRead("log.txt"))` |
| `new StreamWriter("log.txt")` or `File.CreateText("log.txt")` | `new StreamWriter(File.Create("log.txt"))` |
| `new StreamWriter("log.txt", append: true)` or `File.AppendText("log.txt")` | `new StreamWriter(File.OpenAppend("log.txt"))` |

To write a log, append a line and then print the result, call these functions
in order with `"log.txt"` as the path. Each one opens its own temporary scope.
Import `System` and `System.IO`.

First create the file and write two lines. This replaces any existing log.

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

Next open the file at the end. The first two lines stay in place.

<!-- sample: sdk/test/fixtures/temporarystreams/Program.cs add-line -->
```csharp
static void AddLine(string path)
{
    using var scope = Temporary.Open();
    using var writer = new StreamWriter(File.OpenAppend(path));
    writer.WriteLine("three");
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarystreams/Program.fs add-line -->
```fsharp no-check reason="the temporary_streams SDK test builds and runs it"
let addLine (path: string) =
    use scope = Temporary.Open()
    use writer = new StreamWriter(File.OpenAppend(path))
    writer.WriteLine("three")
```

Finally open the file for reading. Each call to `ReadLine` returns the next
line without its line ending.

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
three
```

The scopes free the writers, reader, streams and text after each call.
If you are appending many lines in one call, keep the writer open for the
whole loop or [add lines without a writer](#write-again-and-again).
For SDK 0.27.0, use [an object scope](#where-the-strings-and-arrays-live).

`using` in C# and `use` in F# are important here. The writer collects text in memory and writes it out in larger
pieces. At the end of the `using` block it writes the rest and closes the file. Without that, the last lines can
be missing. Closing the writer or the reader also closes the file under it.

`ReadLine` returns `null` when there are no more lines. It creates a new string for each line. For a very large
file, [read into one buffer](read-large-files.html) instead, because a native Zero program normally keeps every
string until it ends. [Where the strings and arrays live](#where-the-strings-and-arrays-live) explains this.

<a id="if-the-file-isnt-there"></a>
<a id="when-something-goes-wrong"></a>

## If the file isn't there

A call that fails throws the same exception as in .NET:

| Exception | When |
|---|---|
| `FileNotFoundException` | the file isn't there |
| `DirectoryNotFoundException` | a directory on the way isn't there |
| `UnauthorizedAccessException` | the program may not use the file, or the name belongs to a directory |
| `IOException` | anything else |

The message contains the full path, for example `Could not find file '/home/ann/shop/settings.txt'.`

**A `catch` block doesn't help here.** In a native Zero program a `catch` block never runs, and an exception ends
the program. `Catch.Run` takes its place: it runs your code and gives you the exception as a value, or `null` if
there was none. In F#, `Catch.result` returns `Ok` or `Error`. This example reads its settings, and uses a default
if there is no file yet:

```csharp no-sample
using System;
using System.IO;

Exception error = Catch.Run(
    () => File.ReadAllText("settings.txt"), out string settings);
if (error is FileNotFoundException)
    settings = "volume=5";      // no file yet: use the default
else if (error != null)
    throw error;                // another problem: don't hide it
Console.WriteLine(settings);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.IO

let settings =
    match Catch.result (fun () -> File.ReadAllText("settings.txt")) with
    | Ok text -> text
    | Error (:? FileNotFoundException) -> "volume=5" // no file yet
    | Error e -> raise e // another problem: don't hide it
Console.WriteLine(settings)
```

Without a file, this prints `volume=5`. [Recover from errors](../errors/recover-from-errors.html) says more about
`Catch.Run`.

`File.Exists` before the read is shorter, but another program can delete the file between the two calls. Handle
the exception if that can happen.

### Get true or false instead of an exception

If you only want to know whether a write worked, use `TryWriteAllText`, `TryAppendAllText` or
`TryWriteAllBytes`. They return `false` on failure and never throw. They also create no objects, so you can call them as often as you
like:

```csharp no-sample
if (!File.TryWriteAllText("settings.txt", "volume=7"))
    Console.WriteLine("not saved");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
if not (File.TryWriteAllText("settings.txt", "volume=7")) then
    Console.WriteLine("not saved")
```

There is a `TryReadAllText` too, but it needs one more argument: an [arena](../../concepts/glossary.html#arena).
An arena is a block of memory that you create, fill, and free with one call. The text of the file goes into it.

This function returns the length of a file's text, or -1 if it can't read the file. An empty file has the length
0, so -1 can't be mistaken for one. Add it to the end of the first program on this page:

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

After the two messages, the program now prints two numbers:

```text
32
-1
```

`Arena.Create(4096)` makes an arena of 4096 bytes, which grows if the file needs more. `arena.Destroy()` frees the
text, so the function reads the length before that line. `Destroy` needs `unsafe` in C#, and `[<Safety "...">]` on
the function in F#, because the compiler can't check that nobody uses the text afterwards. The comment says why
that is true here ([more about both](../../concepts/glossary.html#unsafe-and-safety-comments)).

The length is 32 because it counts UTF-16 units, as `Length` always does in .NET. Each line ending is one unit, and
the clef `𝄞` is two.

`TryReadAllText` also returns `false` if the arena can't hold the text. `TryReadAllBytes` does the same for
bytes. It gives you a view of the bytes in the arena, so calling it needs `unsafe` too.

To learn *why* something failed without an exception, use the calls that return a `FileError`. See
[Find out why a call failed](copy-move-and-delete-files.html#when-something-goes-wrong).

<a id="where-the-strings-and-arrays-live"></a>
<a id="list-a-directory"></a>

## Read the same file again and again

A native Zero program has no garbage collector. The strings and arrays that `ReadAllText`, `ReadAllLines` and
`ReadAllBytes` create stay in memory until the program ends. If you read a file once at the start, this doesn't
matter. If you read it every second, the program grows with every read. Reading a file with three short lines uses
about 620 bytes each time (measured with `ReadAllLines` and SDK 0.27.0 on a Mac).

For a **UTF-8 file**, you can [count the lines with a `StreamReader`](use-streams.html#free-each-stream)
inside `Temporary.Open()` with a newer build than SDK 0.27.0. The strings stay in
memory until the function returns. Then the scope frees them along with the reader
and the stream.

For UTF-16 or UTF-32 files with a byte order mark, use `ReadAllLines` in the
object scope below. This `StreamReader` reads only UTF-8 and can miscount lines
in those files.

### When you need the whole array

For `ReadAllLines`, or on SDK 0.27.0, read inside an **object scope**. While the
scope is open, new objects go into an arena. When it closes, they are all freed,
and the next round uses the same memory.

```csharp no-sample
using System;
using System.IO;

File.WriteAllText("words.txt", "one\ntwo\nthree\n");
Arena fileArena = Arena.Create(4096);
for (int round = 1; round <= 3; round++)
    Console.WriteLine(CountLines(fileArena, "words.txt"));
Console.WriteLine($"Arena bytes in use: {fileArena.Used}");

static int CountLines(Arena arena, string path)
{
    Arena.ObjectScope scope;
    // SAFETY: only the count leaves the block.
    unsafe { scope = arena.OpenObjectScope(); }
    using (scope)
    {
        string[] lines = File.ReadAllLines(path);
        return lines.Length;
    }   // the array and its strings are freed here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.IO

[<Safety "only the count leaves the scope">]
let countLines (workspace: Arena) (path: string) =
    arena workspace {
        let lines = File.ReadAllLines(path)
        return lines.Length
    }   // the array and its strings are freed here

File.WriteAllText("words.txt", "one\ntwo\nthree\n")
let fileArena = Arena.Create(4096un)
for round in 1 .. 3 do
    Console.WriteLine(countLines fileArena "words.txt")
printfn "Arena bytes in use: %d" fileArena.Used
```

```text
3
3
3
Arena bytes in use: 0
```

Do everything that needs the lines inside the scope, and let only the result out. Here that is a number. To take a
string out, you have to copy it first. [Run ordinary .NET code in an
arena](../memory/run-dotnet-code-in-an-arena.html) shows how.

The caller makes the arena once and passes it in. Calls that use the same arena must run one after another. Give each
thread, and each task or fiber that can wait in the middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

An exception must not leave the scope, or the objects stay in the arena. If the file may be missing, use
`TryReadAllText`, as `MessageLength` [above](#get-true-or-false-instead-of-an-exception) does. It never throws, and it frees
everything too.

The SDK still [refuses a temporary scope](../memory/temporary-scopes.html#when-the-sdk-refuses-a-scope)
around `ReadAllText`, `ReadAllLines`, `ReadAllBytes`, `Directory.GetFiles` or
`Directory.GetDirectories` with `ZERO036`. If you read the file once, you can
open a temporary scope afterwards for each pass over the text.

### Write again and again

Writing leaves something behind too. `WriteAllText` and `AppendAllText` make strings with the full path of the file, for
their error messages. That was about 500 bytes per call for a path of 75 characters (SDK 0.27.0, on a Mac).

`TryWriteAllText`, `TryAppendAllText` and `TryWriteAllBytes` create nothing. So a program that runs for long can write its
log like this:

```csharp no-sample
static void Log(string message)
{
    if (!File.TryAppendAllText("log.txt", message)
        || !File.TryAppendAllText("log.txt", "\n"))
        Console.WriteLine("Can't write the log.");
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let log (message: string) =
    if not (File.TryAppendAllText("log.txt", message)
            && File.TryAppendAllText("log.txt", "\n")) then
        Console.WriteLine("Can't write the log.")
```

100 calls of `Log("three")` left 0 bytes behind. The two calls write the message and the line ending separately, because
`message + "\n"` would make a new string each time. A message that you build with `+` or `$"..."` is a new string too.
Build it inside an object scope, and call `Log` there.

## How text is stored in the file

- **Writing** always uses UTF-8, without a byte order mark. That is a few extra bytes at the start of a file which
  some programs use to say how the text is stored.
- **Reading** expects UTF-8. If the file starts with a byte order mark for UTF-16 or UTF-32, `ReadAllText` and
  `ReadAllLines` use that instead, as in .NET. The mark doesn't appear in the text.
- **Bytes that aren't valid UTF-8** become `U+FFFD`, the replacement character `�`.
- **A line ends** at `\n`, `\r` or `\r\n`, so `ReadAllLines` can read files from Windows too.

You can't choose another encoding in `ReadAllText` or `WriteAllText`. To write one, pass it to a `StreamWriter`; see
[Use streams](use-streams.html#read-and-write-text).

## What's different from .NET

If one of these stops your build, use the replacement:

| Not available | Write instead |
|---|---|
| `new StreamReader(path)`, `new StreamWriter(path)` | open the file first, [as above](#write-or-read-one-line-at-a-time) |
| `File.ReadLines` | a `StreamReader` and `ReadLine`, or `File.ReadAllLines` for a small file |
| `File.WriteAllLines`, `File.AppendAllLines` | `string.Join` and `WriteAllText` or `AppendAllText`, [as above](#choose-the-right-call) |
| `File.ReadAllLinesAsync` | `File.ReadAllTextAsync`, and then `Split` |
| `File.Open(path, mode)` | `new FileStream(path, mode)` |
| `File.OpenWrite(path)` | `new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write)` |
| `File.GetLastWriteTimeUtc(path)` | `new FileInfo(path).LastWriteTimeUtc` |
| `File.SetLastWriteTime`, `File.GetAttributes`, `File.Replace` | nothing similar yet |

<a id="on-each-target"></a>

## Where files work

You can build one program for several systems, called [targets](../../concepts/glossary.html#target). Not all of
them have files:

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
| Commander X16 | yes | yes | On its SD card: four files open at once, no asynchronous functions; see [Use files on the X16](../retro/use-files-on-the-x16.html) |
| C64 | no | no | A program that uses `File` or `Directory` fails to link, so you find out at build time |

A program [built for .NET](../platforms/build-for-dotnet.html) uses files as any .NET program does.

Some targets in the table have files but no directories: DOS, UEFI and the microcontrollers. On these:

- Copying, moving, `FileInfo` and `File.GetInfo` don't work yet. Your program still builds, but each of these calls
  fails. A listing of a directory is empty.
- `File.Exists` tells you whether the file can be opened for reading.
- The system doesn't say why a call failed. If the file isn't there you get `FileNotFoundException`, and
  `IOException` for everything else. A `FileError` is usually `Other`.
- Each `Read` or `Write` of a [file handle](read-large-files.html) is one call to DOS, the firmware or the debugger. Read and
  write in large pieces there.

<a id="copy-move-and-look-at-a-file"></a>
<a id="without-blocking"></a>

## Where to go next

- [Copy, move and delete files](copy-move-and-delete-files.html), and find out a file's size and date.
- [Read a large file in pieces](read-large-files.html) with one small buffer.
- [Read and write files with async and await](read-files-with-async.html), so that other tasks can run meanwhile.
- [Use streams](use-streams.html): change a few bytes in the middle of a file, or write a method that accepts any
  source of bytes.
- [Work with paths and directories](work-with-paths-and-directories.html): list the files in a directory.
- [Read input](../text/read-input.html): read what a user types or another program sends.

See also the [`File` reference](../../reference/file.html).

## How it works

`File` calls the functions for files of the system's C library, such as `fopen`, `fread` and `fwrite`. On Linux,
macOS, Windows, Android and WebAssembly, that library belongs to the system. DOS, UEFI and the Commander X16 have
none, so Zero brings its own versions. On microcontrollers, the functions of a small C library called picolibc
pass each call to the computer that is connected.

Copying, moving, `FileInfo` and directories need more functions, such as `rename`, `stat` and `opendir`. Linux has all
of them. For macOS, Windows, Android and WebAssembly, the library translates where the system's version is
different. On the Commander X16 it uses the KERNAL, the machine's built-in system.

## In the zero-csharp repository

This section is for people working on zero-csharp itself.

- The code is in `lib/File.cs`, and in `lib/TextStreams.cs` for the readers and writers. Run
  `sdk/test/run.sh temporary_docs` for the first example and `MessageLength`.
- The C functions come from `dos/runtime.c`, `efi/machine.c` and `cx16/runtime.c` on DOS, UEFI
  and the Commander X16. On the microcontrollers picolibc's go through `arm/semihost.c` to the
  host. A program built for a real Pico 2 (`arm/rp2350.c`) has no files.
- `mac/runtime.c`, `win/runtime.c`, `android/runtime.c` and `wasm/runtime.c` translate the
  directory functions where their C library differs; `win/runtime.c` also converts paths to
  UTF-16.
- `./run.sh --wasm` runs wasmtime with `--dir=.`, as `dotnet run` does.
