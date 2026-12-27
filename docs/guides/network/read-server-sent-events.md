---
title: Read server-sent events
index: 8
---

# Read server-sent events

Some servers send news as it happens: a new price, the progress of a job, or the words of an AI model one after another. They
often use **server-sent events** for this. Your program sends one request, and the server doesn't finish its answer. It
adds a small piece of text, an event, each time something is new. This page shows how to read these events as they arrive.

You need the package `ZeroCSharp.Http` 0.26.0 or later. [Send HTTP requests](use-httpclient.html#add-the-package) shows how
to add it. This is for native programs. On a web page, you would get all events together when the server ends its answer.

## Print each event

You need a server that sends events. The [countdown example](stream-http-bodies.html#send-server-sent-events) is one: it sends 3, 2 and 1.
Start it, and then run this program in a second terminal. `url` is the address of the events, for example
`"http://127.0.0.1:5080/countdown"`. Import `System.Net.Http` and `System.Net.ServerSentEvents`:

<!-- sample: sdk/test/fixtures/sse/Program.cs sseclient -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
using var client = new HttpClient();
using var stream = await client.GetStreamAsync(url);
var parser = SseParser.Create(stream);
await foreach (var item in parser.EnumerateAsync())
    Console.WriteLine(item.EventType + " " + item.Data);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/httpserverfs/Program.fs sseclient -->
```fsharp no-check reason="Built by the http_server SDK test with the NuGet packages"
use client = new HttpClient()
use stream = client.GetStreamAsync(url).Result
let parser = SseParser.Create(stream)
for item in parser.Enumerate() do
    Console.WriteLine(item.EventType + " " + item.Data)
```

The lines appear one after another, a second apart:

```text
tick 3
tick 2
tick 1
```

In native Zero, the loop keeps allocating strings as events arrive. For a
long feed, [free each event after printing it](#free-the-memory-of-each-event).

- `GetStreamAsync` returns when the server starts to answer. It doesn't wait for the end, which may never come.
- `SseParser.Create` makes a parser, an object that turns the bytes of the stream into events.
- The loop waits for the next event. It ends when the server ends the answer.
- `EventType` is the name that the server gave the event. If it gave none, the name is `message`. `Data` is the text. If the
  server sent several lines of data for one event, there is a line break between them.

You can go through the events of a parser only once. For a new connection, make a new parser.

## Free the memory of each event

Keep the connection open and give each event a short lifetime. In native
Zero builds newer than SDK 0.27.0, use the matching `ZeroCSharp.Http`
package and import `System`, `System.Net.Http` and
`System.Net.ServerSentEvents`.

Open a [temporary scope](../../memory/temporary/temporary-scopes.html) **before** you
read the event. Opening one inside a `foreach` body would be too late.
The loop would already have created the strings.

<!-- sample: sdk/test/fixtures/temporarysse/Program.cs event -->
```csharp
static bool PrintNext(SseReader reader)
{
    using var scope = Temporary.Open();
    var item = reader.Read();
    if (item.Data == null) return false;
    Console.WriteLine(item.EventType + " " + item.Data);
    return true;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysse/Program.fs event -->
```fsharp no-check reason="the temporary_sse SDK test builds and runs it"
let printNext (reader: SseReader) =
    use scope = Temporary.Open()
    let item = reader.Read()
    if isNull item.Data then false
    else
        Console.WriteLine(item.EventType + " " + item.Data)
        true
```

`SseReader.Read()` waits for a complete event. It returns an item with
null `Data` at the end of the feed. An empty string is a real event.
The reader keeps its byte buffers for the next read and releases its
reference to the item. Print the text here or return a number calculated
from it. The strings are freed when the function returns.

### Give each connection its own scope

Create the client once. Call this function with that client and the
countdown URL. It prints the same three lines as above and returns 3.
An unsuccessful HTTP status returns `-1`.

<!-- sample: sdk/test/fixtures/temporarysse/Program.cs feed -->
```csharp
static int Listen(HttpClient client, string url)
{
    using var scope = Temporary.Open();
    using var reply = client.Get(url, HttpCompletionOption.ResponseHeadersRead);
    if (!reply.IsSuccessStatusCode) return -1;
    var reader = new SseReader(reply);
    int count = 0;
    while (PrintNext(reader)) count++;
    return count;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarysse/Program.fs feed -->
```fsharp no-check reason="the temporary_sse SDK test builds and runs it"
let listen (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use reply = client.Get(url, HttpCompletionOption.ResponseHeadersRead)
    if not reply.IsSuccessStatusCode then -1
    else
        let reader = new SseReader(reply)
        let mutable count = 0
        while printNext reader do count <- count + 1
        count
```

`ResponseHeadersRead` lets the first event arrive while the server is
still sending. The response owns the stream. Keep it open for the whole
loop. Each call to `PrintNext` frees one event, and returning from
`Listen` closes the response and frees the reader and its buffers.

You can call `Listen` again when a feed ends normally. Each call starts
a new request. It waits as long as the server stays silent. For a timeout,
a broken connection or a feed that resumes from an ID, use the
[recovery example](#reconnect-without-leaking).

## Connect again after the connection is lost

A browser connects again by itself. Here your program has to do it. The server can help with two values:

- An event can have an **ID**. Send the last one that you saw in the header `Last-Event-ID`, and the server can continue after it.
  The server decides whether it does.
- The server can say how long you should wait before you connect again.

You find the ID in `item.EventId`, and the time in `parser.ReconnectionInterval`. This program connects three times:

```csharp no-sample
using System;
using System.Net.Http;
using System.Net.ServerSentEvents;
using System.Threading.Tasks;

using var client = new HttpClient();
string lastId = "";
TimeSpan pause = TimeSpan.FromSeconds(1);
for (int attempt = 0; attempt < 3; attempt++)
{
    try
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get, "http://127.0.0.1:5080/countdown");
        if (lastId != "")
            request.Headers.Add("Last-Event-ID", lastId);
        using var reply = await client.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead);
        reply.EnsureSuccessStatusCode();
        using var stream = await reply.Content.ReadAsStreamAsync();
        var parser = SseParser.Create(stream);
        await foreach (var item in parser.EnumerateAsync())
        {
            Console.WriteLine(item.Data);
            if (item.EventId != null)
                lastId = item.EventId;
            if (parser.ReconnectionInterval >= TimeSpan.Zero)
                pause = parser.ReconnectionInterval;
        }
        Console.WriteLine("ended");
    }
    catch (Exception e)   // whatever went wrong, connect again
    {
        Console.WriteLine(e.Message);
    }
    if (pause > TimeSpan.FromMinutes(1))
        pause = TimeSpan.FromMinutes(1);   // the longest wait we accept
    await Task.Delay(pause);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.Net.Http
open System.Net.ServerSentEvents
open System.Threading.Tasks

let follow (client: HttpClient) =
    let mutable lastId = ""
    let mutable pause = TimeSpan.FromSeconds(1.0)
    for attempt in 1 .. 3 do
        try
            use request =
                new HttpRequestMessage(
                    HttpMethod.Get, "http://127.0.0.1:5080/countdown")
            if lastId <> "" then
                request.Headers.Add("Last-Event-ID", lastId)
            use reply =
                client.Send(request, HttpCompletionOption.ResponseHeadersRead)
            reply.EnsureSuccessStatusCode() |> ignore
            use stream = reply.Content.ReadAsStream()
            let parser = SseParser.Create(stream)
            for item in parser.Enumerate() do
                Console.WriteLine(item.Data)
                if not (isNull item.EventId) then
                    lastId <- item.EventId
                if parser.ReconnectionInterval >= TimeSpan.Zero then
                    pause <- parser.ReconnectionInterval
            printfn "ended"
        with e -> printfn "%s" e.Message   // connect again all the same
        if pause > TimeSpan.FromMinutes(1.0) then
            pause <- TimeSpan.FromMinutes(1.0)   // the longest wait we accept
        Task.Delay(pause).Wait()

follow (new HttpClient())
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../../errors/without-catch-blocks.html).

This short example keeps the event strings and request objects in native
Zero. For repeated connections, [use one temporary scope per connection
and one per event](#give-each-connection-its-own-scope) when you can
start over. To resume from an ID after a failure, [copy the ID before
freeing the event](#reconnect-without-leaking).

- `item.EventId` is `null` if the event has no ID. The program then keeps the ID from before. An empty ID is something else: with
  it, the server says that you should forget the old one.
- `parser.ReconnectionInterval` is negative as long as the server hasn't sent a time. Zero is a real answer, and means that you
  may connect again at once.

The program looks at both values only when an event arrives. A server can also send an ID or a time alone, without data. That
isn't an event, so the program sees the new values together with the next event. If the connection ends before that, it
connects again with the old ID and the old time, and may get some events twice.

### Reconnect without leaking

Use this version when you need to resume from the last delivered event,
limit the wait for each read and recover from errors. It uses the same
`SseReader` as above, with two explicit arenas. One holds the connection,
the other holds the current event. Finish each read before its arena closes.
Add `System.Text` and `System.Threading` to the imports above.

```csharp no-sample
static void Listen(Arena work, Arena eventArena, HttpClient client,
                   StringBuilder lastId, ref TimeSpan pause)
{
    Arena.ObjectScope scope;
    // SAFETY: only a time and the characters in lastId leave the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        ReadEvents(eventArena, client, lastId, ref pause);
}   // the request, the reply and the reader are freed here

static void ReadEvents(Arena eventArena, HttpClient client,
                       StringBuilder lastId, ref TimeSpan pause)
{
    TimeSpan limit = TimeSpan.FromMinutes(5);
    using var stop = new CancellationTokenSource();
    HttpResponseMessage reply = null;
    SseReader reader = null;
    Exception error = Catch.Run(() =>
    {
        var request = new HttpRequestMessage(
            HttpMethod.Get, "http://127.0.0.1:5080/countdown");
        if (lastId.Length > 0)
            request.Headers.Add("Last-Event-ID", lastId.ToString());
        reply = client.Send(
            request, HttpCompletionOption.ResponseHeadersRead);
        reader = new SseReader(reply);
        do stop.CancelAfter(limit);   // start again for each event
        while (HandleNext(eventArena, reader, stop.Token, lastId));
    });
    Console.WriteLine(error == null ? "ended" : error.Message);
    reply?.Dispose();   // after an error too
    // SAFETY: nobody uses an event, or the exception, after this.
    unsafe { eventArena.Reset(); }
    if (reader != null && reader.ReconnectionInterval >= TimeSpan.Zero)
        pause = reader.ReconnectionInterval;
    if (pause < TimeSpan.FromSeconds(1))
        pause = TimeSpan.FromSeconds(1);   // the shortest wait we accept
    if (pause > TimeSpan.FromMinutes(1))
        pause = TimeSpan.FromMinutes(1);   // the longest
}

static bool HandleNext(
    Arena arena, SseReader reader, CancellationToken stop,
    StringBuilder lastId)
{
    Arena.ObjectScope scope;
    // SAFETY: lastId gets the characters, not the string, and never grows.
    unsafe { scope = arena.OpenObjectScope(); }
    using (scope)
    {
        var item = reader.ReadAsync(stop).Result;
        if (item.Data == null) return false;
        Console.WriteLine(item.Data);
        if (item.EventId != null && CanSend(item.EventId, lastId.Capacity))
            lastId.Clear().Append(item.EventId);
        return true;
    }   // the strings of this event are freed here
}

// Does the ID fit in lastId, and can an HTTP header carry it unchanged?
// Servers drop spaces at both ends of a header.
static bool CanSend(string id, int longest)
{
    foreach (char c in id)
        if (c < ' ' || c > '~') return false;
    return id.Length <= longest && id == id.Trim();
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
// Does the ID fit in lastId, and can an HTTP header carry it unchanged?
// Servers drop spaces at both ends of a header.
let canSend (id: string) (longest: int) =
    let mutable good = id.Length <= longest && id = id.Trim()
    for c in id do
        if c < ' ' || c > '~' then good <- false
    good

[<Safety "lastId gets the characters, not the string, and never grows">]
let handleNext (workspace: Arena) (reader: SseReader)
               (stop: CancellationToken) (lastId: StringBuilder) =
    arena workspace {
        let item = reader.ReadAsync(stop).Result
        if not (isNull item.Data) then
            Console.WriteLine(item.Data)
            if not (isNull item.EventId)
               && canSend item.EventId lastId.Capacity then
                lastId.Clear().Append(item.EventId) |> ignore
            return true
        else
            return false
    }   // the strings of this event are freed here

[<Safety "nobody uses an event, or the exception, after the Reset">]
let readEvents (eventArena: Arena) (client: HttpClient)
               (lastId: StringBuilder) (pause: TimeSpan ref) =
    let limit = TimeSpan.FromMinutes(5.0)
    use stop = new CancellationTokenSource()
    let reply: HttpResponseMessage ref = ref null
    let reader: SseReader ref = ref null
    let work () =
        let request =
            new HttpRequestMessage(
                HttpMethod.Get, "http://127.0.0.1:5080/countdown")
        if lastId.Length > 0 then
            request.Headers.Add("Last-Event-ID", lastId.ToString())
        reply.Value <-
            client.Send(request, HttpCompletionOption.ResponseHeadersRead)
        reader.Value <- new SseReader(reply.Value)
        stop.CancelAfter(limit)
        while handleNext eventArena reader.Value stop.Token lastId do
            stop.CancelAfter(limit)   // start again for each event
    match Catch.result work with
    | Ok () -> Console.WriteLine("ended")
    | Error e -> Console.WriteLine(e.Message)
    if not (isNull reply.Value) then
        reply.Value.Dispose()   // after an error too
    eventArena.Reset()
    if not (isNull reader.Value)
       && reader.Value.ReconnectionInterval >= TimeSpan.Zero then
        pause.Value <- reader.Value.ReconnectionInterval
    if pause.Value < TimeSpan.FromSeconds(1.0) then
        pause.Value <- TimeSpan.FromSeconds(1.0)   // the shortest wait
    if pause.Value > TimeSpan.FromMinutes(1.0) then
        pause.Value <- TimeSpan.FromMinutes(1.0)   // the longest

[<Safety "only a time and the characters in lastId leave the scope">]
let listen (work: Arena) (eventArena: Arena) (client: HttpClient)
           (lastId: StringBuilder) (pause: TimeSpan ref) =
    arena work {
        readEvents eventArena client lastId pause
    }   // the request, the reply and the reader are freed here
```

`Follow` makes everything that must outlive a connection once, before its loop. It runs in a
[fiber](../../reference/glossary.html#fiber), so other work in your program goes on while it waits:

```csharp no-sample
var client = new HttpClient();
Fiber.Spawn(client, Follow);
Fiber.Run();   // runs all fibers until they have ended

static void Follow(HttpClient client)
{
    Arena work = Arena.Create(64 * 1024);
    Arena eventArena = Arena.Create(16 * 1024);
    var lastId = new StringBuilder(1000);   // the longest ID we accept
    TimeSpan pause = TimeSpan.FromSeconds(1);
    while (true)
    {
        Listen(work, eventArena, client, lastId, ref pause);
        Fiber.Sleep((long)pause.TotalMilliseconds);
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let follow (client: HttpClient) =
    let work = Arena.Create(64un * 1024un)
    let eventArena = Arena.Create(16un * 1024un)
    let lastId = StringBuilder(1000)   // the longest ID we accept
    let pause = ref (TimeSpan.FromSeconds(1.0))
    while true do
        listen work eventArena client lastId pause
        Fiber.Sleep(int64 pause.Value.TotalMilliseconds)

let client = new HttpClient()
Fiber.Spawn((), fun () -> follow client) |> ignore
Fiber.Run()   // runs all fibers until they have ended
```

- **The last ID is in a `StringBuilder`**, because the string itself is freed with its event. `Append` copies the characters into
  memory that already exists. A `StringBuilder` that has to grow inside a scope would get its new memory from that scope, and
  lose it when the scope closes. `CanSend` prevents that. It also refuses an ID with characters that a header can't contain. The
  program then keeps the ID from before, and may get some events twice.
- **Copy the ID from the delivered item.** `SseParser.LastEventId` already changes when the line with the ID arrives. If the connection breaks before
  the rest of the event, you would tell the server that you have an event that you never saw.
- **`stop` ends the connection after 5 minutes without an event.** Without it, a connection that died silently, for example because
  the router restarted, would keep the program waiting for ever. Choose a time that is longer than the pauses of your server.
- **`pause` is between a second and a minute.** The server chooses the time. If it chose zero and then stopped, the loop would
  try to connect as fast as it can.
- **`Fiber.Sleep` waits without making an object.** `Task.Delay` makes a small one each time, here outside every scope. Call it in a
  fiber, as here. Anywhere else it stops the whole thread, with everything that runs on it.
- **Each feed needs its own two arenas**, because the others go on while one waits. To follow a second feed, spawn a second
  fiber. Each `Follow` makes its own.
- **`Reset` empties the event arena.** If a connection breaks, `ReadAsync` throws, and `HandleNext` can't close its scope. What
  it made is then still in the arena.

## Stop waiting for the next event

The time limit of the client, `Timeout`, ends when the server starts to answer. After that, the loop waits as long as the
server is silent. To stop it yourself, pass a `CancellationToken`, the usual signal of .NET for this, to `EnumerateAsync`:

```csharp no-sample
using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(5));
await foreach (var item in parser.EnumerateAsync(stop.Token))
    Console.WriteLine(item.Data);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let listen (parser: SseParser<string>) = task {
    use stop = new CancellationTokenSource(TimeSpan.FromMinutes(5.0))
    let events = parser.EnumerateAsync(stop.Token).GetAsyncEnumerator()
    let mutable reading = true
    while reading do
        let! (more: bool) = events.MoveNextAsync()
        if more then Console.WriteLine(events.Current.Data)
        reading <- more
}
```

After five minutes, the loop throws an `OperationCanceledException`.

## Limits

- One line, and the data of one event, can be at most 16 MiB. Above that, the parser throws an `IOException`.
- An event that isn't complete when the connection ends is left out.
- To read the data as something else than a string, pass a function as the second argument of `SseParser.Create`. It gets the
  event type and the bytes. The bytes may be used only inside this function.
- In a program [built for .NET](../../platforms/build-for-dotnet.html), use .NET's own `SseParser`.
  `SseReader` and the native memory management examples are specific to Zero.

See also: [Send server-sent events](stream-http-bodies.html#send-server-sent-events).

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The code is in `sdk/ZeroCSharp.Http/SseParser.cs`, and
`sdk/test/run.sh http_server temporary_sse` tests it.
