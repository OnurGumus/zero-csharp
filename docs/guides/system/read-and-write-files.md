---
title: Read and write files
index: 1
---

# Read and write files

You want to save some text in a file, add to it later, and read it back. This page shows how to do that
with the same `File` class as in .NET. It also shows what to do when a file isn't there, which .NET methods you have to replace with something else, and how to [copy, move and delete files](#copy-move-and-delete-files).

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
[Read and write numbers in a binary format](../formats/bits-and-bytes.html#binary-formats-hex-and-base64).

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
file, [read into one buffer](read-large-files.html#read-a-large-file-in-pieces) instead, because a native Zero program normally keeps every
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

Catch the ones you expect. This example reads its settings, and uses a default if there is no file yet. Any other
problem isn't hidden: its exception passes the `catch` and ends the program.

```csharp no-sample
using System;
using System.IO;

string settings;
try
{
    settings = File.ReadAllText("settings.txt");
}
catch (FileNotFoundException)
{
    settings = "volume=5";      // no file yet: use the default
}
Console.WriteLine(settings);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.IO

let settings =
    try File.ReadAllText("settings.txt")
    with :? FileNotFoundException -> "volume=5" // no file yet
Console.WriteLine(settings)
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../../errors/without-catch-blocks.html).

Without a file, this prints `volume=5`. [Recover from errors](../../errors/recover-from-errors.html) says more about
exceptions.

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

There is a `TryReadAllText` too, but it needs one more argument: an [arena](../../reference/glossary.html#arena).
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
that is true here ([more about both](../../reference/glossary.html#unsafe-and-safety-comments)).

The length is 32 because it counts UTF-16 units, as `Length` always does in .NET. Each line ending is one unit, and
the clef `𝄞` is two.

`TryReadAllText` also returns `false` if the arena can't hold the text. `TryReadAllBytes` does the same for
bytes. It gives you a view of the bytes in the arena, so calling it needs `unsafe` too.

To learn *why* something failed without an exception, use the calls that return a `FileError`. See
[Find out why a call failed](#copy-move-and-delete-files-when-something-goes-wrong).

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
arena](../../memory/arenas/run-dotnet-code-in-an-arena.html) shows how.

The caller makes the arena once and passes it in. Calls that use the same arena must run one after another. Give each
thread, and each task or fiber that can wait in the middle, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

An exception should not leave the scope, because some memory then stays after each error. If the file may be missing, use
`TryReadAllText`, as `MessageLength` [above](#get-true-or-false-instead-of-an-exception) does. It never throws, and it frees
everything too.

The SDK still [refuses a temporary scope](../../memory/temporary/temporary-scopes.html#when-the-sdk-refuses-a-scope)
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

You can build one program for several systems, called [targets](../../reference/glossary.html#target). Not all of
them have files:

| Target | Files | Directories | What differs |
|---|---|---|---|
| Linux, macOS, Android | yes | yes | |
| iOS simulator | yes, inside the simulator | yes | |
| Windows | yes | yes | Paths go to the system as UTF-16, converted from UTF-8, so any name works, as on Linux |
| WebAssembly | only folders the runtime grants | yes | `dotnet run -p:ZeroTarget=wasm` runs wasmtime with `--dir=.`, the current directory. A program starts in `/` |
| DOS | yes | no | Names are 8.3: `files.tmp`, not `settings.json`. Files stop at 2 GB |
| UEFI | on the volume it was loaded from | no | Paths start at the root of that volume; `/` and `\` both work |
| Pico 2, Uno R4, RISC-V | in QEMU, or with a debugger attached | no | Files are the host's, through [semihosting](../../reference/glossary.html#semihosting) |
| Pico 2, the real board | no | no | Opening a file fails |
| Commander X16 | yes | yes | On its SD card: four files open at once, no asynchronous functions; see [Use files on the X16](../../platforms/x16/use-files-on-the-x16.html) |
| C64 | no | no | A program that uses `File` or `Directory` fails to link, so you find out at build time |

A program [built for .NET](../../platforms/build-for-dotnet.html) uses files as any .NET program does.

Some targets in the table have files but no directories: DOS, UEFI and the microcontrollers. On these:

- Copying, moving, `FileInfo` and `File.GetInfo` don't work yet. Your program still builds, but each of these calls
  fails. A listing of a directory is empty.
- `File.Exists` tells you whether the file can be opened for reading.
- The system doesn't say why a call failed. If the file isn't there you get `FileNotFoundException`, and
  `IOException` for everything else. A `FileError` is usually `Other`.
- Each `Read` or `Write` of a [file handle](read-large-files.html#read-a-large-file-in-pieces) is one call to DOS, the firmware or the debugger. Read and
  write in large pieces there.

## How it works

`File` calls the functions for files of the system's C library, such as `fopen`, `fread` and `fwrite`. On Linux,
macOS, Windows, Android and WebAssembly, that library belongs to the system. DOS, UEFI and the Commander X16 have
none, so Zero brings its own versions. On microcontrollers, the functions of a small C library called picolibc
pass each call to the computer that is connected.

Copying, moving, `FileInfo` and directories need more functions, such as `rename`, `stat` and `opendir`. Linux has all
of them. For macOS, Windows, Android and WebAssembly, the library translates where the system's version is
different. On the Commander X16 it uses the KERNAL, the machine's built-in system.

<a id="copy-move-and-look-at-a-file"></a>

## Copy, move and delete files

This part shows how to copy, rename and delete a file, and how to find out its size and the time of its last
change. The calls have the same names as in .NET. At the end you will also see how to learn why a call failed
without an exception.

### Copy a file, then rename the copy

This program makes a folder `work` with one file in it. It copies the file, and then renames the copy:

```csharp no-sample
using System;
using System.IO;

Directory.CreateDirectory("work");
File.WriteAllText("work/notes.txt", "notes\n");

File.Copy("work/notes.txt", "work/copy.txt", overwrite: true);
File.Move("work/copy.txt", "work/old.txt", overwrite: true);

Console.WriteLine(File.Exists("work/copy.txt"));
Console.WriteLine(File.Exists("work/old.txt"));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.IO

Directory.CreateDirectory("work") |> ignore
File.WriteAllText("work/notes.txt", "notes\n")

File.Copy("work/notes.txt", "work/copy.txt", overwrite = true)
File.Move("work/copy.txt", "work/old.txt", overwrite = true)

Console.WriteLine(File.Exists("work/copy.txt"))
Console.WriteLine(File.Exists("work/old.txt"))
```

```text
False
True
```

`Copy` leaves the first file where it is. `Move` gives a file a new name, a new folder, or both, so `copy.txt` is
gone afterwards.

**Without `overwrite`, neither call replaces a file.** If the target is already there, they throw an
`IOException`, for example `The file '/home/ann/work/copy.txt' already exists.` This protects you from losing a file
by accident. The program above passes `overwrite`, so that you can run it twice.

The new folder must exist already. `Copy` and `Move` don't create it. If you move a file to another disk, the
library copies it and then deletes the first one.

<a id="build-the-paths"></a>

#### Build the paths inside the loop

If you process many folders, building three paths for each folder leaves
three strings in memory. Make them in a
[temporary scope](../../memory/temporary/temporary-scopes-newer.html) so they go away
after each call. The files stay on disk.

This and the other temporary examples in this part need a newer build
than SDK 0.27.0. Use `System` and `System.IO`.

<!-- sample: sdk/test/fixtures/temporaryfileops/Program.cs archive -->
```csharp
static void CopyAndRename(string folder)
{
    using var scope = Temporary.Open();
    string copy = folder + "/copy.txt";
    File.Copy(folder + "/notes.txt", copy, overwrite: true);
    File.Move(copy, folder + "/old.txt", overwrite: true);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryfileops/Program.fs archive -->
```fsharp no-check reason="the temporary_file_operations SDK test builds and runs it"
let copyAndRename (folder: string) =
    use scope = Temporary.Open()
    let copy = folder + "/copy.txt"
    File.Copy(folder + "/notes.txt", copy, overwrite = true)
    File.Move(copy, folder + "/old.txt", overwrite = true)
```

Call `CopyAndRename("work")` in C# or `copyAndRename "work"` in F# after
creating the folder and writing `notes.txt`. Both calls replace existing
files. Leave out `overwrite` if you want an existing destination to stop
the operation. For a failure you expect, you can
[ask for a `FileError`](#copy-move-and-delete-files-when-something-goes-wrong) or
[catch the error inside the scope](../../errors/recover-from-errors.html#free-the-memory-of-each-try).

### Delete a file

```csharp no-sample
File.Delete("work/old.txt");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
File.Delete("work/old.txt")
```

If you already have the path, pass it directly. If you build it for each
folder, put the new string in the same kind of scope as before.

<!-- sample: sdk/test/fixtures/temporaryfileops/Program.cs delete -->
```csharp
static void RemoveOld(string folder)
{
    using var scope = Temporary.Open();
    File.Delete(folder + "/old.txt");
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryfileops/Program.fs delete -->
```fsharp no-check reason="the temporary_file_operations SDK test builds and runs it"
let removeOld (folder: string) =
    use scope = Temporary.Open()
    File.Delete(folder + "/old.txt")
```

If the file isn't there, nothing happens, so you don't have to check first. If the *folder* isn't there, you get a
`DirectoryNotFoundException`. `File.Delete` can't delete a directory. Use
[`Directory.Delete`](work-with-paths-and-directories.html#create-and-delete-directories) for that.

### Find out a file's size and date

Make a `FileInfo` with the name of the file, and read its properties:

```csharp no-sample
var info = new FileInfo("work/notes.txt");
Console.WriteLine($"{info.Name}: {info.Length} bytes");
Console.WriteLine(info.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm"));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let info = FileInfo("work/notes.txt")
printfn "%s: %d bytes" info.Name info.Length
printfn "%s" (info.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm"))
```

```text
notes.txt: 6 bytes
2026-12-22 06:42
```

**A `FileInfo` caches the file status.** Reading `Name` only uses the path.
The first read of `Exists`, `Length` or the last write time asks the system
for the status. If you read a length of 6 and then append five bytes,
`info.Length` still gives 6. Call `info.Refresh()` and it gives 11.

The same applies after a move. If `info.Exists` was true before the move,
it stays true until you refresh it. `File.Exists` checks the path anew
each time.

For a file that isn't there, `Exists` is `false` and `Length` throws a `FileNotFoundException`.
`LastWriteTimeUtc` doesn't throw. It returns the first day of 1601, as in .NET, so check `Exists` before you use the
date.

<a id="free-the-details"></a>

#### Print details for many files

Each `FileInfo` holds the file name and its full path. Formatting the
date creates another string. Print the strings inside the scope and
return the length, which is just a number.

<!-- sample: sdk/test/fixtures/temporaryfileops/Program.cs info -->
```csharp
static long ShowInfo(string path)
{
    using var scope = Temporary.Open();
    var info = new FileInfo(path);
    if (!info.Exists) return -1;
    Console.WriteLine($"{info.Name}: {info.Length} bytes");
    Console.WriteLine(info.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm"));
    return info.Length;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryfileops/Program.fs info -->
```fsharp no-check reason="the temporary_file_operations SDK test builds and runs it"
let showInfo (path: string) =
    use scope = Temporary.Open()
    let info = FileInfo(path)
    if not info.Exists then -1L
    else
        Console.Write(info.Name)
        Console.Write(": ")
        Console.Write(info.Length)
        Console.WriteLine(" bytes")
        Console.WriteLine(info.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm"))
        info.Length
```

For `work/notes.txt`, this prints the same two lines as above and returns
6. For a missing file it prints nothing and returns -1. The SDK checks
that the `FileInfo`, its `Name` and `FullName`, and the formatted date
stay inside the scope. Create the `FileInfo` there too.

<div class="lang-text" data-lang="fsharp">

Use `Console.Write` and `Console.WriteLine` here. The checker still
refuses the format object that `printfn` creates.

</div>

If you just need the size and the time as numbers,
[`File.GetInfo`](#back-up-a-file-again-and-again) needs no temporary scope.

<a id="copy-move-and-delete-files-when-something-goes-wrong"></a>

### Find out why a call failed

A call that fails throws an exception, and you can [catch it](../../errors/recover-from-errors.html). If you expect a
failure, you can also avoid the exception: a second version of these calls returns a `FileError`.

You choose this version by passing the first path as a **span**, which is a view of text that already exists. That is
what `AsSpan()` makes. In this example the folder `backup` doesn't exist:

```csharp no-sample
FileError error =
    File.Copy("work/notes.txt".AsSpan(), "backup/notes.txt");
if (error == FileError.None)
    Console.WriteLine("copied");
else if (error == FileError.NotFound)
    Console.WriteLine("no such file or folder");
else
    Console.WriteLine("not copied");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
match File.Copy("work/notes.txt".AsSpan(), "backup/notes.txt") with
| FileError.None -> Console.WriteLine("copied")
| FileError.NotFound -> Console.WriteLine("no such file or folder")
| _ -> Console.WriteLine("not copied")
```

```text
no such file or folder
```

These are the possible values:

| `FileError` | Meaning |
|---|---|
| `None` | it worked |
| `NotFound` | the file, or a folder on the way, isn't there |
| `AccessDenied` | the program may not do this, or the disk is read-only |
| `AlreadyExists` | something with the new name is there, and you didn't pass `overwrite` |
| `IsADirectory` | the name belongs to a directory, and the call needs a file |
| `NotADirectory` | a directory was expected, and the path, or a part of it, is a file |
| `NotEmpty` | the directory still has something in it (only when you delete one) |
| `InvalidPath` | the path is empty, too long, or not a valid name on this system |
| `NoSpace` | the disk is full |
| `OutOfMemory` | the program has no memory left to open the file, and nothing was changed |
| `Other` | any other reason |

Compare the value with these names, as in the example. If you print it, you get a number.

Each call that throws has a version that doesn't:

| Throws an exception | Returns the reason |
|---|---|
| `File.Copy(from, to)` | `File.Copy(from.AsSpan(), to)` |
| `File.Move(from, to)` | `File.Move(from.AsSpan(), to)` |
| `File.Delete(path)` | `File.Remove(path)` |
| `new FileInfo(path).Length` | `File.GetInfo(path, out FileStatus status)` |

`File.GetInfo` fills in `status.Length`, `status.IsDirectory` and `status.LastWriteUnixMilliseconds`, the time of
the last change in milliseconds since 1970. It creates no object.

`File.Remove` returns `NotFound` for a file that isn't there. `File.Delete` treats that as a success.
`File.Delete(path.AsSpan())` returns only `true` or `false`, and it is `false` for a missing file.

### Back up a file again and again

When the caller already has both paths, pass them straight to the file
operations. The span overloads return the reason for failure without
creating an exception.

This function copies a file and returns its size, or -1 if that didn't work:

```csharp no-sample
static long Backup(string path, string copy)
{
    if (File.GetInfo(path, out FileStatus status) != FileError.None)
        return -1;
    FileError error =
        File.Copy(path.AsSpan(), copy, overwrite: true);
    return error == FileError.None ? status.Length : -1;
}

Console.WriteLine(Backup("work/notes.txt", "work/notes.bak"));
Console.WriteLine(Backup("work/missing.txt", "work/missing.bak"));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let backup (path: string) (copy: string) =
    let mutable status = FileStatus()
    if File.GetInfo(path, &status) <> FileError.None then
        -1L
    else
        match File.Copy(path.AsSpan(), copy, overwrite = true) with
        | FileError.None -> status.Length
        | _ -> -1L

Console.WriteLine(backup "work/notes.txt" "work/notes.bak")
Console.WriteLine(backup "work/missing.txt" "work/missing.bak")
```

```text
6
-1
```

With paths supplied by the caller, 100 calls left 0 bytes behind.
On a Mac with a newer build than SDK 0.27.0, successful calls to
`File.Copy`, `File.Move` and `File.Delete` with existing short strings
also left the heap unchanged. Use a temporary scope when the loop
[builds new paths](#build-the-paths) or [prints file details](#free-the-details).
After warm-up, 100 rounds of those examples left the heap unchanged on
macOS and Linux ARM64.

### Where this works

Copying, moving, `FileInfo` and `FileError` work on Linux, macOS, Windows, Android, WebAssembly and the Commander X16.
On DOS, UEFI and microcontrollers a program that uses them builds, but the calls fail. The table in
[Where files work](#on-each-target) lists every system.

<a id="without-blocking"></a>

## See also

See also the [`File` reference](../../reference/library/file.html).

- [Read a large file in pieces](read-large-files.html#read-a-large-file-in-pieces) with one small buffer.
- [Read and write files with async and await](read-large-files.html#read-and-write-files-with-async-and-await), so that other tasks can run meanwhile.
- [Use streams](use-streams.html): change a few bytes in the middle of a file, or write a method that accepts any
  source of bytes.
- [Work with paths and directories](work-with-paths-and-directories.html): list the files in a directory.
- [Read input](../text/read-input.html): read what a user types or another program sends.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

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

This section is for people working on zero-csharp itself. The code is in `lib/File.cs` and
`lib/FileSystemInfo.cs`. `samples/Directories.cs` and `samples/Files.fs` test these calls.
`sdk/test/run.sh temporary_file_operations` runs the temporary examples
with optimization on and off, including overwrite failures and a check
that `Refresh()` notices a move.
