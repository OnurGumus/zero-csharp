---
title: Connect to a WebSocket
index: 12
---

# Connect to a WebSocket

With an ordinary request, your program asks and the server answers. A **WebSocket** is a connection that stays open, and on
which both sides can send messages at any time. Chats, games and live prices often use one. This page shows how to
connect to a WebSocket server from your program, send a message and read the reply. The class is `ClientWebSocket`, as in .NET.

If only the server sends messages, [server-sent events](read-server-sent-events.html) are simpler.

You need the package `ZeroCSharp.Http` 0.26.0 or later. [Send HTTP requests](use-httpclient.html#add-the-package) shows how to
add it. It works in native programs, and not on a web page.

## Send a message and read the reply

You need a server to talk to. The [first example of Use WebSockets](use-websockets.html#send-every-message-back) sends
every message back. Start it, and then run this program in a second terminal:

```csharp no-sample
using System;
using System.Net.WebSockets;
using System.Text;

using var socket = new ClientWebSocket();
await socket.ConnectAsync("ws://127.0.0.1:5080/ws");

byte[] message = Encoding.UTF8.GetBytes("hello");
await socket.SendAsync(message, WebSocketMessageType.Text, true);

var buffer = new byte[128];
var part = await socket.ReceiveAsync(buffer.AsMemory());
Console.WriteLine(Encoding.UTF8.GetString(buffer, 0, part.Count));

await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.Net.WebSockets
open System.Text

let main = task {
    use socket = new ClientWebSocket()
    do! socket.ConnectAsync("ws://127.0.0.1:5080/ws")

    let message = Encoding.UTF8.GetBytes("hello")
    do! socket.SendAsync(
            ReadOnlyMemory<byte>(message), WebSocketMessageType.Text, true)

    let buffer: byte[] = Array.zeroCreate 128
    let! part = socket.ReceiveAsync(buffer.AsMemory())
    Console.WriteLine(Encoding.UTF8.GetString(buffer, 0, part.Count))

    do! socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye")
}
main.Wait()
```

```text
hello
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** One such conversation leaves about 25 KB. [Connect again and again](#connect-again-and-again) shows how to free it.

</div>

1. `ConnectAsync` opens the connection. The address starts with `ws://`, or with `wss://` for an encrypted connection. It is a
   string, while .NET wants a `Uri` and a cancellation token.
2. `SendAsync` sends bytes, so the text is turned into UTF-8 first. `Text` tells the other side that these bytes are text. Use
   `Binary` for other data. `true` means that the message is complete.
3. `ReceiveAsync` waits for data and puts it into `buffer`. `part.Count` says how many bytes it got.
4. `CloseAsync` tells the server that you are done, and waits for its answer.

## Read a message of any length

The example above assumes that the reply comes in one piece. That isn't certain. A message can be longer than your buffer, or
the server can send it in parts. Then each `ReceiveAsync` gives you the next part, and `EndOfMessage` is `true` for the last one.

This version collects the parts, and turns them into text only when it has all of them. That order is important, because a letter
such as `é` has two bytes, and they can arrive in different parts. The program also offers two *subprotocols*, names for
message formats, which are [explained below](#agree-on-a-subprotocol).

**The server from the first example doesn't choose a subprotocol**, so this program would stop with
`No echo protocol selected.` Replace the server's `/ws` route with the one in [Agree on a message
format](use-websockets.html#choose-a-subprotocol), which chooses `echo.v1`. `url` in C# and `endpoint` in F# is the address:

<!-- sample: sdk/test/fixtures/websocket/Program.cs wsclient -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
using var socket = new ClientWebSocket();
socket.Options.AddSubProtocol("echo.v2");
socket.Options.AddSubProtocol("echo.v1");
await socket.ConnectAsync(url);
if (socket.SubProtocol == null)
    throw new Exception("No echo protocol selected.");
byte[] message = Encoding.UTF8.GetBytes("hello");
await socket.SendAsync(message, WebSocketMessageType.Text, true);
var buffer = new byte[128];
int used = 0;
while (true)
{
    var part = await socket.ReceiveAsync(buffer.AsMemory(used));
    if (part.MessageType != WebSocketMessageType.Text)
        throw new Exception("Expected a text reply.");
    used += part.Count;
    if (part.EndOfMessage) break;
    if (used == buffer.Length) throw new Exception("Reply too long.");
}
string reply = Encoding.UTF8.GetString(buffer.AsSpan(0, used));
await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/httpserverfs/Program.fs wsclient -->
```fsharp no-check reason="Built by the http_server SDK test with the NuGet packages"
use socket = new ClientWebSocket()
socket.Options.AddSubProtocol("echo.v2")
socket.Options.AddSubProtocol("echo.v1")
socket.ConnectAsync(endpoint).Wait()
if socket.SubProtocol = null then failwith "No echo protocol selected."
let message = Text.Encoding.UTF8.GetBytes("hello")
socket.SendAsync(ReadOnlyMemory<byte>(message),
                 WebSocketMessageType.Text, true).GetAwaiter().GetResult()
let buffer = Array.zeroCreate<byte> 128
let mutable used = 0
let mutable reading = true
while reading do
    let part = socket.ReceiveAsync(Memory<byte>(buffer).Slice(used)).Result
    if part.MessageType <> WebSocketMessageType.Text then
        failwith "Expected a text reply."
    used <- used + part.Count
    reading <- not part.EndOfMessage
    if reading && used = buffer.Length then failwith "Reply too long."
let reply = Text.Encoding.UTF8.GetString(buffer, 0, used)
socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye").Wait()
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Put the whole conversation in a function with an object scope, as in [Connect again and again](#connect-again-and-again). In one long conversation, keep the socket, and open an object scope for each message. Make its text, send it and receive the reply there, without `await`, as `Talk` does. That left 32 bytes for each message on a Mac with SDK 0.27.0. With `await` outside the scope, each message left 72 bytes with `ws://` and 504 with `wss://`, and its text too.

</div>

A reply of more than 128 bytes stops this program. Always have such a limit. Otherwise the server decides how much memory your
program uses.

If the server closes the connection, `ReceiveAsync` returns a part with the type `WebSocketMessageType.Close`. `CloseStatus` says why.
Answer with `CloseOutputAsync`, and stop reading.

## Connect again and again

A native Zero program has no garbage collector, so the objects of each conversation stay in memory until the program ends. If
you connect every minute, free them. Open an [object scope](../../concepts/glossary.html#object-scope), and everything made
in it goes into an [arena](../../concepts/glossary.html#arena), a block of memory that is freed when the scope closes. A scope
can't stay open across an `await`, so this function waits with `Wait()` and `Result`:

```csharp no-sample
static void Ask(Arena work, string url, string text)
{
    Arena.ObjectScope scope;
    // SAFETY: the reply is printed here, and nobody keeps it.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        Talk(url, text);
}   // the socket, its tasks and the texts are freed here

static void Talk(string url, string text)
{
    // Both are outside Catch.Run, so they are closed after an error too.
    using var limit = new CancellationTokenSource(5000);   // milliseconds
    using var socket = new ClientWebSocket();
    Exception error = Catch.Run(() =>
    {
        socket.ConnectAsync(url, limit.Token).Wait();
        socket.SendAsync(Encoding.UTF8.GetBytes(text),
            WebSocketMessageType.Text, true, limit.Token)
            .GetAwaiter().GetResult();
        var buffer = new byte[129];   // one more than the longest reply
        int count = 0;
        bool more = true;
        while (more)   // a reply can arrive in parts
        {
            var part = socket.ReceiveAsync(
                buffer.AsMemory(count), limit.Token).Result;
            if (part.MessageType == WebSocketMessageType.Close)
            {
                socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,
                    null, limit.Token).Wait();
                throw new Exception("The server closed the connection.");
            }
            if (part.MessageType != WebSocketMessageType.Text)
                throw new Exception("Expected a text reply.");
            count += part.Count;
            if (count == buffer.Length) throw new Exception("Reply too long.");
            more = !part.EndOfMessage;
        }
        Console.WriteLine(Encoding.UTF8.GetString(buffer, 0, count));
        socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye",
            limit.Token).Wait();
    });
    if (error is OperationCanceledException)
        Console.WriteLine("No answer in time.");
    else if (error != null)
        Console.WriteLine(error.Message);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let talk (url: string) (text: string) =
    // Both are outside Catch.result, so they are closed after an error too.
    use limit = new CancellationTokenSource(5000)   // milliseconds
    use socket = new ClientWebSocket()
    let work () =
        socket.ConnectAsync(url, limit.Token).Wait()
        let message = Encoding.UTF8.GetBytes(text)
        socket.SendAsync(ReadOnlyMemory<byte>(message),
                         WebSocketMessageType.Text, true, limit.Token)
            .GetAwaiter().GetResult()
        // One byte more than the longest reply.
        let buffer: byte[] = Array.zeroCreate 129
        let mutable count = 0
        let mutable more = true
        while more do   // a reply can arrive in parts
            let part =
                socket.ReceiveAsync(buffer.AsMemory(count), limit.Token).Result
            if part.MessageType = WebSocketMessageType.Close then
                socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,
                                        null, limit.Token).Wait()
                failwith "The server closed the connection."
            if part.MessageType <> WebSocketMessageType.Text then
                failwith "Expected a text reply."
            count <- count + part.Count
            if count = buffer.Length then failwith "Reply too long."
            more <- not part.EndOfMessage
        Console.WriteLine(Encoding.UTF8.GetString(buffer, 0, count))
        socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye",
                          limit.Token).Wait()
    match Catch.result work with
    | Ok () -> ()
    | Error (:? OperationCanceledException) ->
        Console.WriteLine("No answer in time.")
    | Error e -> Console.WriteLine(e.Message)

[<Safety "the reply is printed here, and nobody keeps it">]
let ask (work: Arena) (url: string) (text: string) =
    arena work {
        talk url text
    }   // the socket, its tasks and the texts are freed here
```

Make the arena once, before the loop:

```csharp no-sample
Arena work = Arena.Create(64 * 1024);
foreach (string text in new[] { "hello", "again" })
    Ask(work, "ws://127.0.0.1:5080/ws", text);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let work = Arena.Create(64un * 1024un)
for text in [ "hello"; "again" ] do
    ask work "ws://127.0.0.1:5080/ws" text
```

```text
hello
again
```

A call now leaves nothing in memory. While it waits, other tasks and fibers run, and none of them may use the same arena, or
the program crashes. Give each one that talks to a server [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

`limit` stops the conversation after 5 seconds. Without it, a server that accepts the connection and then sends nothing would
let your program wait for ever. [`Catch.Run`](../errors/recover-from-errors.html) returns the exception if the time is over,
the connection fails or the reply is too long, so your program can go on. A throw skips `using`, and `Catch.Run` doesn't close a WebSocket. So `socket` is made
outside `Catch.Run`, and is closed at the end of `Talk` in every case. `Catch.Run` is in a function of its own, called in the
scope, so that everything it makes is freed too.

<a id="subprotocols"></a>

## Agree on a subprotocol

A WebSocket carries any kind of message, so both sides must know what the messages mean. A **subprotocol** is a name for such an
agreement, for example `echo.v1`. Many servers don't use one, and then you don't need this section.

Call `socket.Options.AddSubProtocol` for each name that your program understands, before you connect. Put the one that you like best
first. The server chooses one of them. After connecting, look at `socket.SubProtocol`:

- It has the name that the server chose.
- It is `null` if the server chose none. The connection is open all the same, so check this before you send messages.
- If the server answers with a name that you didn't offer, `ConnectAsync` fails.

A name can't contain spaces, and you can add each name only once. Upper and lower case count as the same.

## Send while you wait for a message

One `ReceiveAsync` and one `SendAsync` can run at the same time. So one task can wait for messages while another one sends.

- Use a separate buffer for each of them. Don't change a buffer until its call has finished.
- Don't start a second receive while one is running, or a second send.

To stop waiting, pass a `CancellationToken` as the last argument. This also ends the connection, so you can't go on with the same
socket. If you want to connect again, create a new `ClientWebSocket`.

## When the connection fails

In a native Zero program a `catch` block never runs. Use
[`Catch.RunAsync`](../errors/catch-errors-in-async-code.html) in C#, or `try ... with` inside `task { }` in F#. These are the most
common messages:

| Message | What it means |
|---|---|
| `SocketException: connection refused` | no program listens at this address |
| `Invalid WebSocket upgrade response.` | there is a server, but this address isn't a WebSocket. Check the path. |

## Limits

- The client doesn't follow redirects, and it doesn't compress messages.
- `wss://` uses [TLS 1.3](use-https.html) and checks the certificate and the name of the server.
- Each WebSocket has a connection of its own. It doesn't use one of `HttpClient`.
- To send the cookies of an `HttpClient`, see [Keep cookies](configure-httpclient.html#keep-cookies-across-requests).
- In a program [built for .NET](../platforms/build-for-dotnet.html), .NET's own class is used. There, `ConnectAsync` needs
  `new Uri(url)` and a token such as `CancellationToken.None`.

See also: [Use WebSockets](use-websockets.html), for the server.

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The code is in `sdk/ZeroCSharp.Http/ClientWebSocket.cs`, and
`sdk/test/run.sh http_server` tests it.
