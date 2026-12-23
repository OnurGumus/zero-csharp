---
title: Download a large file
index: 10
---

# Download a large file

`GetString` and `GetByteArray`, and their `Async` versions, keep the whole answer in memory, and they refuse an answer of more than
16 MiB. For a large file, read the answer in small pieces and write each piece to the disk. The program then needs only one small
buffer, for a file of any size.

This page uses `HttpClient`. [Send HTTP requests](use-httpclient.html#add-the-package) shows how to add the package.

## Save an answer to a file

Put the address of a file in `url`:

```csharp no-sample
using System;
using System.IO;
using System.Net.Http;

const string url = "http://127.0.0.1:5080/big";
using var client = new HttpClient();
using var stream = client.GetStream(url);
using var file = File.Create("big.bin");
var buffer = new byte[16384];
long total = 0;
int count;
while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
{
    file.Write(buffer, 0, count);
    total += count;
}
Console.WriteLine($"saved {total} bytes");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.IO
open System.Net.Http

let url = "http://127.0.0.1:5080/big"

let download () =
    use client = new HttpClient()
    use stream = client.GetStream(url)
    use file = File.Create("big.bin")
    let buffer: byte[] = Array.zeroCreate 16384
    let mutable total = 0L
    let mutable count = stream.Read(buffer, 0, buffer.Length)
    while count > 0 do
        file.Write(buffer, 0, count)
        total <- total + int64 count
        count <- stream.Read(buffer, 0, buffer.Length)
    printfn "saved %d bytes" total

download ()
```

For a file of three million bytes it prints:

```text
saved 3000000 bytes
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Each download leaves about 22 KB, however large the file is. [Download many files](#download-many-files) shows a function that frees it.

</div>

`GetStream` returns as soon as the server has started to answer. The content is still on its way. Each `Read` waits for the next
piece, puts it in `buffer`, and returns how many bytes it got. 0 means the end.

Use only the first `count` bytes of the buffer. The rest is left over from an earlier piece.

If the status is an error, such as 404, `GetStream` throws an `HttpRequestException`. [Handle a server that can't be
reached](use-httpclient.html#handle-a-server-that-cant-be-reached) shows how to handle it.

`GetStream` doesn't exist in .NET. If you also [build the program for .NET](../platforms/build-for-dotnet.html), use
`GetStreamAsync` as in the next section.

## Download many files

A native Zero program has no garbage collector. For a program that downloads files all day, make the client once, and do
each download inside an [object scope](../../concepts/glossary.html#object-scope). The buffer, the file and the stream then
go into an [arena](../../concepts/glossary.html#arena), a block of memory that is freed when the scope closes:

```csharp no-sample
static long Download(
    Arena work, Arena pieces, HttpClient client, string name)
{
    Arena.ObjectScope scope;
    // SAFETY: only a number leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        return Save(pieces, client, name);
}

static long Save(Arena pieces, HttpClient client, string name)
{
    TimeSpan limit = TimeSpan.FromSeconds(30);
    using var stop = new CancellationTokenSource();
    string unfinished = name + ".part";
    Stream stream = null;
    long total = 0;
    Exception error = Catch.Run(() =>
    {
        stream = client.GetStream("http://127.0.0.1:5080/" + name);
        using (var file = File.Create(unfinished))
        {
            var buffer = new byte[16384];
            while (true)
            {
                stop.CancelAfter(limit);   // start again for each piece
                int count = ReadPiece(pieces, stream, buffer, stop.Token);
                if (count == 0) break;
                file.Write(buffer, 0, count);
                total += count;
            }
        }
        File.Move(unfinished, name, overwrite: true);
    });
    stream?.Dispose();   // after an error too
    if (error != null)
    {
        Console.WriteLine(error.Message);
        File.Remove(unfinished);   // unlike Delete, this never throws
    }
    // SAFETY: nobody uses the exception after this.
    unsafe { pieces.Reset(); }
    return error == null ? total : -1;
}

static int ReadPiece(Arena pieces, Stream stream, byte[] buffer,
                     CancellationToken stop)
{
    Arena.ObjectScope scope;
    // SAFETY: only a number leaves the block.
    unsafe { scope = pieces.OpenObjectScope(); }
    using (scope)
        return stream.ReadAsync(buffer, stop).Result;
}   // the small objects of this read are freed here
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "only a number leaves the scope">]
let readPiece (pieces: Arena) (stream: Stream) (buffer: byte[])
              (stop: CancellationToken) =
    arena pieces {
        return stream.ReadAsync(buffer.AsMemory(), stop).Result
    }   // the small objects of this read are freed here

[<Safety "nobody uses the exception after the Reset">]
let save (pieces: Arena) (client: HttpClient) (name: string) =
    let limit = TimeSpan.FromSeconds(30.0)
    use stop = new CancellationTokenSource()
    let unfinished = name + ".part"
    let stream: Stream ref = ref null
    let copy () =
        stream.Value <- client.GetStream("http://127.0.0.1:5080/" + name)
        use file = File.Create(unfinished)
        let buffer: byte[] = Array.zeroCreate 16384
        let read () =
            stop.CancelAfter(limit)   // start again for each piece
            readPiece pieces stream.Value buffer stop.Token
        let mutable total = 0L
        let mutable count = read ()
        while count > 0 do
            file.Write(buffer, 0, count)
            total <- total + int64 count
            count <- read ()
        total
    let work () =
        let total = copy ()
        File.Move(unfinished, name, true)
        total
    let saved = Catch.result work
    if not (isNull stream.Value) then
        stream.Value.Dispose()   // after an error too
    let total =
        match saved with
        | Ok total -> total
        | Error e ->
            Console.WriteLine(e.Message)
            // Unlike Delete, this never throws.
            File.Remove(unfinished) |> ignore
            -1L
    pieces.Reset()
    total

[<Safety "only a number leaves the scope">]
let download (work: Arena) (pieces: Arena) (client: HttpClient)
             (name: string) =
    arena work {
        return save pieces client name
    }
```

Create the client and the two arenas once, before the loop. `names` is an array or a list with the names of the files:

```csharp no-sample
var client = new HttpClient();
Arena work = Arena.Create(64 * 1024);
Arena pieces = Arena.Create(16 * 1024);
foreach (string name in names)
    Console.WriteLine(Download(work, pieces, client, name));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let client = new HttpClient()
let work = Arena.Create(64un * 1024un)
let pieces = Arena.Create(16un * 1024un)
for name in names do
    Console.WriteLine(download work pieces client name)
```

A download now leaves nothing in memory. Two downloads at the same time need their own arenas: give each thread or task
[an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

`GetStream` throws if there is no answer or the status is an error, and `File.Create` throws if it can't create the file.
[`Catch.Run`](../errors/recover-from-errors.html) returns that exception, so your program can go on with the next file. A
throw skips `using`, so it wouldn't close `stream`. That is why `stream` is declared outside, and closed after `Catch.Run`
in every case. `Catch.Run` closes the file by itself. Keep the `Catch.Run` in a function of its own, called in the scope, so
that everything it makes is freed too.

The content goes to a file that ends in `.part`, which gets its real name only when it's complete. If a download fails in the
middle, the last good copy is still there.

The names here contain only letters, digits, `.`, `-` and `_`. In the address, write any other character escaped, for example `%20`
for a space and `%23` for `#`. In a build newer than SDK 0.27.0, `Uri.EscapeDataString(name)` does that.

`stop`, a `CancellationTokenSource` from `System.Threading`, ends the download if no new piece arrives for 30 seconds.
Without it, a server that stops in the middle of a file would let the program wait for ever. It's declared outside `Catch.Run`
for the same reason as `stream`: its timer must be stopped before the scope frees its memory, after an error too.

`ReadAsync` makes small objects for each piece, so a large file would fill the memory before the download ends. `ReadPiece`
frees them after each piece, in a second arena. In our test, the first arena held 24 KB after 40 MB, and the second one nothing.

## Let other tasks run during the download

The program above does nothing else until the file is there. If other tasks must go on, change two lines, in an `async` method:

```csharp no-sample
using var stream = await client.GetStreamAsync(url);
// ...
while ((count = await stream.ReadAsync(buffer)) > 0)
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let copy (client: HttpClient) (url: string) (file: Stream) = task {
    use! (stream: Stream) = client.GetStreamAsync(url)
    let buffer: byte[] = Array.zeroCreate 16384
    let mutable reading = true
    while reading do
        let! (count: int) = stream.ReadAsync(buffer.AsMemory())
        file.Write(buffer, 0, count)
        reading <- count > 0
}
```

**This version uses more memory for a larger file.** Each `ReadAsync` creates a few small objects, and a native Zero program has no
garbage collector that would remove them. With SDK 0.27.0 on a Mac, a download of 400 MB left 27 MB behind, in pieces of 4 KB.
The version without `await` used 22 KB for the same file. So use `await` for a download only when something else has to run at the
same time. [Keep an async loop from using more memory](../concurrency/async-memory.html) explains why this happens.

## Look at the status and headers first

`GetStream` and `GetStreamAsync` give you only the content. If you also need the status or a header, or want to send a POST, get the response
and open the stream from it. The argument `ResponseHeadersRead` is important. Without it, `GetAsync` reads the whole content into
memory before it returns.

```csharp no-sample
using var reply = await client.GetAsync(
    url, HttpCompletionOption.ResponseHeadersRead);
Console.WriteLine((int)reply.StatusCode);
using var stream = await reply.Content.ReadAsStreamAsync();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let look (client: HttpClient) (url: string) = task {
    use! (reply: HttpResponseMessage) =
        client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead)
    printfn "%d" (int reply.StatusCode)
    use! (stream: Stream) = reply.Content.ReadAsStreamAsync()
    return stream.ReadByte()   // read the content here
}
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** For many downloads, use the function in [Download many files](#download-many-files). Inside its scope, `client.Get` with the same `ResponseHeadersRead` returns the response without `await`, and `reply.Content.ReadAsStream()` opens the stream.

</div>

`SendAsync` accepts the same argument. Once you have opened the stream, don't also ask for the content as a string or an array.

## Stop when the server is silent

`client.Timeout` ends when the headers have arrived. After that, a server that stops sending would let your program wait for ever.
Use the version with `await`, and pass a `CancellationToken` to each read. It is a signal to stop, here after 30 seconds without a new piece:

```csharp no-sample
using var stop = new CancellationTokenSource();
stop.CancelAfter(TimeSpan.FromSeconds(30));
while ((count = await stream.ReadAsync(buffer, stop.Token)) > 0)
{
    file.Write(buffer, 0, count);
    stop.CancelAfter(TimeSpan.FromSeconds(30));   // start again
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let copy (stream: Stream) (file: Stream) = task {
    use stop = new CancellationTokenSource()
    let buffer: byte[] = Array.zeroCreate 16384
    let mutable reading = true
    while reading do
        stop.CancelAfter(TimeSpan.FromSeconds(30.0))   // start again
        let! (count: int) = stream.ReadAsync(buffer.AsMemory(), stop.Token)
        file.Write(buffer, 0, count)
        reading <- count > 0
}
```

`CancellationTokenSource` is in `System.Threading`. When the time is over, `ReadAsync` throws an `OperationCanceledException`, and
the connection is closed.

## Limits

- **Set a limit of your own** if you don't trust the server. Compare `total` with the largest size that you accept, and stop.
  `MaxResponseContentBufferSize` doesn't count here, because nothing is collected in memory. That is true above all when you
  [ask for compressed answers](configure-httpclient.html#ask-for-compressed-answers).
- **Read to the end if you can.** Then the client can use the connection again. If you stop early, dispose the stream, and the
  connection is closed.
- **On a web page** the browser always loads the whole answer first, so this doesn't save memory there.

See also: [Use streams](../system/use-streams.html), and [Stream uploads and
responses](stream-http-bodies.html) for the side of the server.

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The code is in `sdk/ZeroCSharp.Http/ResponseStream.cs`.
