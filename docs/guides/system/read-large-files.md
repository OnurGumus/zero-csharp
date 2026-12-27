---
title: Read large files, and use files with async
index: 2
---

# Read large files, and use files with async

`File.ReadAllText` puts the whole file in memory. For a large file that is a lot of memory, and while the disk works
your program does nothing else. This page solves the two problems separately:

- [Read a large file in pieces](#read-a-large-file-in-pieces) uses one small buffer for a file of any size.
- [Use files with async and await](#read-and-write-files-with-async-and-await) lets other tasks run while the
  program waits for the disk.

## Read a large file in pieces

`File.ReadAllBytes` puts the whole file in memory. For a file of several gigabytes that isn't possible, and
often you don't need all of it at once. This part shows how to go through a file with one small buffer, so that the
program needs the same little memory for a file of any size. It uses a **file handle**, which creates no objects.

If another method needs a `Stream`, a [`FileStream`](use-streams.html) can also read in pieces.
Its default buffer takes 4096 bytes. With a newer build than SDK 0.27.0,
[open the stream inside `Temporary.Open()`](use-streams.html#free-each-stream) to free the stream
and its buffer after each file. On a small machine, a file handle saves you that extra buffer.

### Write a file and read it six bytes at a time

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

#### Open the file

`File.Create` empties the file or makes a new one. `File.OpenRead` opens an existing file for reading, and
`File.OpenAppend` opens a file for writing at its end.

**`AsSpan()` decides what you get.** With a plain string, these three calls return a `FileStream`, as in .NET. With
a span, they return a `File`, which is the handle. (A span is a view of text or bytes that are already in memory.)

A handle call doesn't throw if it can't open the file. Look at `IsOpen` instead, as the example does after `Create`.

#### Read into one buffer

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

#### Go to another place

The file has a **position**, the place where the next read or write begins. It moves forward by itself.

- `Seek(4)` sets it to the fifth byte, because positions start at 0. The example then writes `--` over the digits
  `4` and `5`. The rest of the file stays as it was.
- `Position` tells you where you are. After reading `count` bytes, `Position - count` is where they began.
- `Length` is the size of the file in bytes.

#### Write text or bytes

`Write` accepts both. It stores text as UTF-8. `"abcdef"u8` in C#, or `"abcdef"B` in F#, is text that is already
written as bytes.

#### Close the file

Always call `Close`. It writes out what is still waiting in memory. A program can also have only a limited number of
files open at the same time.

`Close` needs `unsafe` in C#. A handle is only a small value that refers to the open file, so if you copy it, both
copies mean the same file. After `Close`, neither may be used, and the compiler can't check that. The `SAFETY`
comment says why it is true here. In F#, write the reason in a `[<Safety "...">]` attribute on the function.
Without it, the build gives the warning ZERO007.

<a id="when-something-goes-wrong"></a>

### Find out why a file didn't open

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
[Find out why a call failed](read-and-write-files.html#copy-move-and-delete-files-when-something-goes-wrong).

If you use a handle that isn't open, nothing breaks: `Read` returns 0, and `Position` and `Length` are -1. That also
means that **you won't notice the mistake** unless you check. A missing file looks like an empty one.

### Create a file only if it isn't there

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

### Limits

- Handles work wherever files work. The table in
  [Where files work](read-and-write-files.html#on-each-target) lists the systems.
- On DOS, UEFI and microcontrollers, the calls with a `FileError` can't say why they failed. The reason there is
  usually `Other`. Each `Read` or `Write` is also one call to the system, so use large pieces.
- A read from a slow disk stops everything else on the same thread. If other tasks must go on, see
  [Read and write files with async and await](#read-and-write-files-with-async-and-await).

See also: the [`File` reference](../../reference/library/file.html).

## Read and write files with async and await

While a program reads a large file with `File.ReadAllBytes`, it does nothing else. In a server, all other clients
wait. The async methods let the program go on with other tasks until the disk is done. They have the same names as
in .NET.

If `await` is new to you, read [Use async and await](../concurrency/use-async-and-await.html) first.

### Do something else while a file is written

This program starts two tasks. One writes 200 MB to a file and reads it back. The other prints three lines, 10
milliseconds apart:

```csharp no-sample
using System;
using System.IO;
using System.Threading.Tasks;

Task saving = SaveAsync();
Task ticking = TickAsync();
await saving;
await ticking;

static async Task SaveAsync()
{
    byte[] data = new byte[200_000_000];
    await File.WriteAllBytesAsync("big.tmp", data);
    byte[] back = await File.ReadAllBytesAsync("big.tmp");
    Console.WriteLine($"read {back.Length} bytes");
    File.Delete("big.tmp");
}

static async Task TickAsync()
{
    for (int i = 1; i <= 3; i++)
    {
        Console.WriteLine($"tick {i}");
        await Task.Delay(10);
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.IO
open System.Threading.Tasks

let save () = task {
    let data: byte[] = Array.zeroCreate 200_000_000
    do! File.WriteAllBytesAsync("big.tmp", data)
    let! (back: byte[]) = File.ReadAllBytesAsync("big.tmp")
    printfn "read %d bytes" back.Length
    File.Delete("big.tmp")
}

let tick () = task {
    for i in 1 .. 3 do
        printfn "tick %d" i
        do! Task.Delay(10)
}

let saving = save ()
let ticking = tick ()
saving.Wait()
ticking.Wait()
```

```text
tick 1
tick 2
tick 3
read 200000000 bytes
```

The ticks appear while the file is being written, although `SaveAsync` started first. On a very fast disk the last
line can come earlier.

Now replace the two file calls with `File.WriteAllBytes` and `File.ReadAllBytes`, without `await`. The order changes,
because the second task can't start before the file is finished:

```text
read 200000000 bytes
tick 1
tick 2
tick 3
```

<a id="reuse-the-writer"></a>

#### Reuse the writer

In a native Zero program the two arrays above stay in memory after the
tasks finish. Running the example a second time costs another 400 MB.
If you need the whole file, create both arrays inside a
[`Temporary.AsyncHandler`](../../memory/temporary/temporary-async.html#read-and-write-files)
and return just the byte count. This needs a build newer than SDK 0.27.0.

<!-- sample: sdk/test/fixtures/temporaryfiles/Program.cs save -->
```csharp
static async Task<int> Save(int size)
{
    byte[] data = new byte[size];
    await File.WriteAllBytesAsync("big.tmp", data);
    byte[] back = await File.ReadAllBytesAsync("big.tmp");
    return back.Length;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryfiles/Program.fs save -->
```fsharp no-check reason="the temporary_files SDK test builds and runs it"
let save (size: int) = task {
    let data: byte[] = Array.zeroCreate size
    do! File.WriteAllBytesAsync("big.tmp", data)
    let! (back: byte[]) = File.ReadAllBytesAsync("big.tmp")
    return back.Length
}
```

Create the handler once. Start the write, then start the timer as before.
Wait for the count before you use the same handler again.

```csharp no-sample
var writer = new Temporary.AsyncHandler(Save);
var saving = writer.RunAsync(200_000_000);
Task ticking = TickAsync();
int count = await saving;
await ticking;
File.Delete("big.tmp");
Console.WriteLine(count);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="uses save and tick above"
let writer = Temporary.AsyncHandler(fun size -> save size)
let saving = writer.RunAsync(200_000_000)
let ticking = tick ()
let count = saving.Result
ticking.Wait()
File.Delete("big.tmp")
Console.WriteLine(count)
```

Await the write directly. The disk worker uses the first array until the
write finishes. By the time you get the count, the handler has reclaimed
both arrays. Only the file work runs in the handler. If you also
repeat the timer, [use a separate handler for the delay](../../memory/temporary/temporary-async.html#temporary-async-waits-wait-for-a-timer).

This still needs room for both arrays at once. To use less memory while
the file is open, [read it in pieces](#read-files-with-async-read-a-large-file-in-pieces).

### The async methods

| Instead of | Use |
|---|---|
| `File.ReadAllText` | `File.ReadAllTextAsync` |
| `File.ReadAllBytes` | `File.ReadAllBytesAsync` |
| `File.WriteAllText` | `File.WriteAllTextAsync` |
| `File.WriteAllBytes` | `File.WriteAllBytesAsync` |
| `File.AppendAllText` | `File.AppendAllTextAsync` |
| `Read`, `Write`, `Flush` and `Dispose` of a `FileStream` | `ReadAsync`, `WriteAsync`, `FlushAsync` and `DisposeAsync` |

Don't change an array while it is being written. `WriteAllBytesAsync` uses your array directly, not a copy, until the
task is done.

### When async is worth it

For a small file on a local disk, the ordinary calls are faster. Handing the work to another thread and getting the
answer back takes some microseconds, which is more than reading a few kilobytes that the system still has in memory.

Use the async calls for large files, slow disks and network drives, in a program that has other work to do
meanwhile.

<a id="read-files-with-async-read-a-large-file-in-pieces"></a>

### Read a large file in pieces

`ReadAllBytesAsync` puts the whole file in memory. To use only a small buffer, open a `FileStream` and read in a loop.
This function counts the bytes of a file:

```csharp no-sample
static async Task<long> CountBytesAsync(string path)
{
    using var file =
        new FileStream(path, FileMode.Open, FileAccess.Read);
    var buffer = new byte[65536];
    long total = 0;
    int count;
    while ((count = await file.ReadAsync(buffer)) > 0)
        total += count;
    return total;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let countBytes (path: string) = task {
    use file = new FileStream(path, FileMode.Open, FileAccess.Read)
    let buffer: byte[] = Array.zeroCreate 65536
    let mutable total = 0L
    let mutable reading = true
    while reading do
        let! (count: int) = file.ReadAsync(buffer.AsMemory())
        total <- total + int64 count
        reading <- count > 0
    return total
}
```

`ReadAsync` returns the number of bytes it put in the buffer, and 0 at the end of the file. The same buffer is used
for each read, so handle its contents before the next `ReadAsync`.

Each `ReadAsync` also creates a few small objects, about 300 bytes together, which stay in memory until the program ends.
For a file of 400 MB, this function left 1.9 MB behind (measured with SDK 0.27.0 on a Mac). A larger buffer means fewer reads,
and so fewer of these objects. The next section frees them all.

**One operation at a time.** Await each call on a `FileStream` before you make the next one. A second call while one
is running ends the program, and so does `Dispose`. Two different streams can work at the same time.

#### Free what each call creates

A call of <span class="lang-text" data-lang="csharp">`CountBytesAsync`</span><span class="lang-text" data-lang="fsharp">`countBytes`</span>
also leaves its buffer, the stream and its task. For a file of 20 MB that was
<span class="lang-text" data-lang="csharp">158 KB</span><span class="lang-text" data-lang="fsharp">223 KB</span> per call. To free
all of it, start the task and wait for it inside an **object scope**.
The SDK cannot yet verify this `FileStream.ReadAsync` loop in a temporary
scope. Replacing the object scope with `Temporary.Open()` gives `ZERO036`.

While the scope is open, new objects go into an
[arena](../../reference/glossary.html#arena), a block of memory that you made before. They are freed when it closes:

```csharp no-sample
static long CountBytes(Arena work, string path)
{
    Arena.ObjectScope scope;
    // SAFETY: only the number leaves, and the task has ended.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        return CountBytesAsync(path).Result;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "only the number leaves, and the task has ended">]
let countBytesIn (work: Arena) (path: string) =
    arena work {
        return (countBytes path).Result
    }
```

The caller makes the arena once, before its loop:

```csharp no-sample
Arena work = Arena.Create(128 * 1024);
for (int i = 0; i < 100; i++)
    Console.WriteLine(CountBytes(work, "big.tmp"));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let work = Arena.Create(128un * 1024un)
for _ in 1 .. 100 do
    Console.WriteLine(countBytesIn work "big.tmp")
```

100 calls left 0 bytes on the heap. **`.Result` waits for the task, and your other tasks go on meanwhile**, as with `await`. The
difference is that the function itself doesn't `await`. That matters, because an object scope must close in the function
that opened it, and must not stay open across an `await`.

**Each task needs an arena of its own.** While one call waits, another task may start a second one. If both use the same
arena, the first to finish frees memory that the other still needs, and the program crashes. So make one arena in each
[thread](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena) and in each task or fiber that calls this function.

If the file may be missing, handle the exception [inside the async function](#if-the-file-cant-be-opened). If an
exception leaves the scope, some memory stays after each error.

### If the file can't be opened

The exception comes out where you await the task. It has the same type and message as from the ordinary call.

Catch it with `try` and `catch`, or `try ... with` in F#, as in .NET:

```csharp no-sample
static async Task Show(string path)
{
    try
    {
        string text = await File.ReadAllTextAsync(path);
        Console.WriteLine(text);
    }
    catch (FileNotFoundException error)
    {
        Console.WriteLine(error.Message);
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let show (path: string) = task {
    try
        let! (text: string) = File.ReadAllTextAsync(path)
        printfn "%s" text
    with :? FileNotFoundException as error ->
        printfn "%s" error.Message
}
```

<div class="lang-text" data-lang="csharp">

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../../errors/without-catch-blocks.html).

</div>

<div class="lang-text" data-lang="fsharp">

A handler directly inside `task { }` or `async { }`, as here, works in SDK 0.27.0 too. Any other handler needs a newer
SDK. In 0.27.0, [`with` and `finally` never run](../../errors/without-catch-blocks.html) there.

</div>

`await Show("none.txt")` in C#, or `do! show "none.txt"` in F#, prints:

```text
Could not find file '/home/ann/shop/none.txt'.
```

#### Retry a missing file

If you keep checking for a file, each failed read leaves a task and an
exception in memory. When you only need to know whether to retry, return
a status. Pass 0 for `note.txt` or 1 for `other.txt`. Retry only
on `Missing`. Other errors give `Failed`.

<!-- sample: sdk/test/fixtures/temporaryfiles/Program.cs show -->
```csharp
enum ReadStatus { Shown, Missing, Failed }

static async Task<int> Show(int id)
{
    string path = id == 0 ? "note.txt" : "other.txt";
    string text = await File.ReadAllTextAsync(path);
    Console.WriteLine(text);
    return text.Length;
}

static Exception? Attempt(int id) => Catch.Run(() =>
{
    var reader = new Temporary.AsyncHandler(
        new Func<int, Task<int>>(Show));
    _ = reader.RunAsync(id).Result;
});

static ReadStatus TryShow(int id)
{
    using var scope = Temporary.Open();
    var error = Attempt(id);
    if (error == null) return ReadStatus.Shown;
    if (error is FileNotFoundException) return ReadStatus.Missing;
    return ReadStatus.Failed;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryfiles/Program.fs show -->
```fsharp no-check reason="the temporary_files SDK test builds and runs it"
type ReadStatus = Shown = 0 | Missing = 1 | Failed = 2

let show (id: int) = task {
    let path = if id = 0 then "note.txt" else "other.txt"
    let! (text: string) = File.ReadAllTextAsync(path)
    Console.WriteLine(text)
    return text.Length
}

let tryShow (id: int) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        let reader = Temporary.AsyncHandler(fun n -> show n)
        reader.RunAsync(id).Result |> ignore))
    match error with
    | null -> ReadStatus.Shown
    | :? FileNotFoundException -> ReadStatus.Missing
    | _ -> ReadStatus.Failed
```

The handler prints the text before it frees the read buffer. On failure
it passes the exception to its caller. Creating the handler inside
`Temporary.Open()` lets that scope reclaim the exception too.
`.Result` waits inside the scope, so the scope never crosses an `await`.
Only the status comes out. This needs a build newer than SDK 0.27.0.

<span class="lang-text" data-lang="csharp">The explicit `new Func`
creates the delegate inside this call. It keeps the compiler from
[caching a delegate](../../memory/arenas/fix-objects-that-outlive-a-scope.html#a-lambda-that-captures-nothing-first-run-in-the-scope)
that would outlive the scope.</span>

An exception that nobody handles ends the program. See
[Catch errors in async code](../../errors/catch-errors-in-async-code.html).

### Cancel a file operation

The async methods accept a `CancellationToken`. It is checked only when an operation starts. A read that is already
running goes on until the disk has answered. In a loop over a large file, the next `ReadAsync` then stops, so
reading in pieces lets you cancel sooner.

### The memory that is used

The array from `ReadAllBytesAsync` and the string from `ReadAllTextAsync` are new objects. A native Zero program has no
garbage collector, so they normally stay in memory until the program ends. If you read files again and again:

- For whole files, await each read or write directly in a
  [`Temporary.AsyncHandler`](#reuse-the-writer).
  The handler frees the data when it returns. File calls need a build newer than SDK 0.27.0.
- For a large file, reuse one buffer as in `CountBytesAsync`. To free the buffer and the
  stream, wait for the task inside an object scope, as [`CountBytes` does](#free-what-each-call-creates).

An ordinary temporary scope, opened with `Temporary.Open()`, has to close before an `await`.

### Where it works

On Linux, macOS, Windows and Android, another thread does the reading and writing.

DOS, UEFI, microcontrollers and WebAssembly have no threads. The async calls work there, but they block, like the
ordinary ones. The task is already done when you get it. The Commander X16 doesn't have these methods.

### How it works

A program can ask the system to tell it when data arrives from the network. For files that isn't possible: the system
always calls a file ready, and then blocks in the read. So the library starts a second thread, the I/O thread, the
first time you use one of these methods. It does the file operations in the order in which they were started. When one
is done, it wakes the thread that waits for it, and the code after your `await` goes on there.

Every thread that uses these methods gets one I/O thread of its own. A small read or write that the buffer of a
`FileStream` can handle needs no I/O thread at all.

See also: [Use streams](use-streams.html#async-methods) and [Read and write files](read-and-write-files.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

This section is for people working on zero-csharp itself. The handle is the `File` struct in `lib/File.cs`.
`samples/Files.cs`, `samples/Directories.cs` and `samples/Files.fs` test it.

This section is for people working on zero-csharp itself. The code is in `lib/FileAsync.cs`. `samples/Tasks.cs`
and `samples/Fibers.fs` test it.
