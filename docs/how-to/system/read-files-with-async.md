---
title: Read and write files with async and await
index: 4
---

# Read and write files with async and await

While a program reads a large file with `File.ReadAllBytes`, it does nothing else. In a server, all other clients
wait. The async methods let the program go on with other tasks until the disk is done. They have the same names as
in .NET.

If `await` is new to you, read [Use async and await](../concurrency/use-async-and-await.html) first.

## Do something else while a file is written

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

## The async methods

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

## When async is worth it

For a small file on a local disk, the ordinary calls are faster. Handing the work to another thread and getting the
answer back takes some microseconds, which is more than reading a few kilobytes that the system still has in memory.

Use the async calls for large files, slow disks and network drives, in a program that has other work to do
meanwhile.

## Read a large file in pieces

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
and so fewer of these objects. If the memory must not grow at all, [read the file without
`await`](read-large-files.html).

**One operation at a time.** Await each call on a `FileStream` before you make the next one. A second call while one
is running ends the program, and so does `Dispose`. Two different streams can work at the same time.

## If the file can't be opened

The exception comes out where you await the task. It has the same type and message as from the ordinary call.

<div class="lang-text" data-lang="csharp">

In a native Zero program a `catch` block never runs, so use `Catch.RunAsync`. It runs your async code and returns the
exception, or `null` if there was none:

```csharp no-sample
Exception error = await Catch.RunAsync(async () =>
{
    string text = await File.ReadAllTextAsync("none.txt");
    Console.WriteLine(text);
});
if (error != null)
    Console.WriteLine(error.Message);
```

</div>

<div class="lang-text" data-lang="fsharp">

Inside `task { }` you can use `try ... with` for this, as in .NET:

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let show (path: string) = task {
    try
        let! (text: string) = File.ReadAllTextAsync(path)
        printfn "%s" text
    with e -> printfn "%s" e.Message
}
(show "none.txt").Wait()
```

</div>

```text
Could not find file '/home/ann/shop/none.txt'.
```

An exception that nobody handles ends the program. See
[Catch errors in async code](../errors/catch-errors-in-async-code.html).

## Cancel a file operation

The async methods accept a `CancellationToken`. It is checked only when an operation starts. A read that is already
running goes on until the disk has answered. In a loop over a large file, the next `ReadAsync` then stops, so
reading in pieces lets you cancel sooner.

## The memory that is used

The array from `ReadAllBytesAsync` and the string from `ReadAllTextAsync` are new objects. A native Zero program has no
garbage collector, so they normally stay in memory until the program ends. If you read files again and again:

- Read in pieces into one buffer, as in `CountBytesAsync`. This leaves only the small objects of each read behind.
- Or let a [temporary async handler](../memory/temporary-async.html#save-an-order-and-print-the-ticket) free
  everything that one round created. File calls in such a handler need a build newer than SDK 0.27.0.

An ordinary temporary scope, opened with `Temporary.Open()`, has to close before an `await`.

## Where it works

On Linux, macOS, Windows and Android, another thread does the reading and writing.

DOS, UEFI, microcontrollers and WebAssembly have no threads. The async calls work there, but they block, like the
ordinary ones. The task is already done when you get it. The Commander X16 doesn't have these methods.

## How it works

A program can ask the system to tell it when data arrives from the network. For files that isn't possible: the system
always calls a file ready, and then blocks in the read. So the library starts a second thread, the I/O thread, the
first time you use one of these methods. It does the file operations in the order in which they were started. When one
is done, it wakes the thread that waits for it, and the code after your `await` goes on there.

Every thread that uses these methods gets one I/O thread of its own. A small read or write that the buffer of a
`FileStream` can handle needs no I/O thread at all.

See also: [Use streams](use-streams.html#async-methods) and [Read and write files](read-and-write-files.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The code is in `lib/FileAsync.cs`. `samples/Tasks.cs`
and `samples/Fibers.fs` test it.
