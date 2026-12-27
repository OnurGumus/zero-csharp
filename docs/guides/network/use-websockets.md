---
title: Use WebSockets on a server and in a client
index: 4
---

# Use WebSockets on a server and in a client

With HTTP, the client asks and the server answers. A WebSocket is a connection that stays open, so that both sides can
send whenever they like, for example in a chat. This page has both sides:
[the server](#use-websockets), and a [client](#connect-to-a-websocket) that connects to it or to somebody
else's.

## Use WebSockets

This part shows how to accept WebSockets in the [HTTP server](serve-http.html).  If only the server sends
messages, [server-sent events](stream-http-bodies.html#send-server-sent-events) are simpler.

You need the [HTTP server package](serve-http.html), `ZeroCSharp.HttpServer`, 0.26.0 or later.

### Send every message back

A WebSocket starts as an ordinary `GET` request that asks to become a WebSocket. This route accepts
it and then returns each message to the sender:

```csharp no-sample
using System;
using System.Net.WebSockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

using var app = WebApplication.Create();
app.MapGet("/ws", async ctx =>
{
    if (!ctx.WebSockets.IsWebSocketRequest) return Results.BadRequest();
    using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
    var buffer = new byte[1023];
    while (true)
    {
        var part = await socket.ReceiveAsync(buffer);
        if (part.MessageType == WebSocketMessageType.Close) break;
        await socket.SendAsync(buffer.AsMemory(0, part.Count),
            part.MessageType, part.EndOfMessage);
    }
    return Results.Ok();
});
app.Run(5080);
```

Try it from the console of a browser, or in Node.js:

```javascript
const socket = new WebSocket("ws://127.0.0.1:5080/ws");
socket.onopen = () => socket.send("hello");
socket.onmessage = event => {
    console.log(event.data);
    socket.close();
};
```

```text
hello
```

**This handler doesn't leak**, even if a connection stays open for days. It makes one buffer and uses it for every message. In
our test, 60,000 messages on one connection didn't make the server grow. When the handler returns, the server frees the
buffer and everything else that it created. If you make new objects for each message, such as strings, they stay until the
connection ends. [Make objects for each message](#make-objects-for-each-message) shows how to free them.

What the handler does:

1. `IsWebSocketRequest` is `false` for an ordinary request, for example when somebody opens the
   address in a browser tab. It gets status 400.
2. `AcceptWebSocketAsync` turns the connection into a WebSocket. After this line, use only `socket`.
   You can't send an HTTP answer any more.
3. `ReceiveAsync` waits for data and puts it in `buffer`. The loop ends when the client closes the
   connection.
4. The connection ends when the handler returns. If you leave the loop while the client is still
   connected, call `CloseAsync` first. Without it, a browser reports the end as an error (code
   1006).

The browser tells you which site the page came from, in the `Origin` header. If only your own site
may connect, check that header before you call `AcceptWebSocketAsync`.

### Read a whole message

A message can be longer than your buffer. It then arrives in parts, and each `ReceiveAsync` returns
the next one:

- `part.Count` is the number of bytes in this part. The rest of the buffer holds old data.
- `part.EndOfMessage` is `true` in the last part.

The example above sends each part on at once, so it doesn't need the whole message. If you do,
collect the parts until `EndOfMessage`, and only then turn the bytes into text. A letter such as `é`
has two bytes in UTF-8, and they can arrive in different parts.

Set a limit when you collect parts, and close the connection when it is reached. Otherwise one
client can fill your memory. The server's `MaxRequestBodySize` setting doesn't apply to WebSockets.

### Make objects for each message

This handler reads each message as JSON and answers with a greeting. The document and the strings are freed after each message,
so a connection can stay open for days:

```csharp no-sample
app.MapGet("/ws", async ctx =>
{
    if (!ctx.WebSockets.IsWebSocketRequest) return Results.BadRequest();
    using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
    Arena arena = Arena.Create(16 * 1024);
    try
    {
        var input = new byte[1024];   // one more than the longest message
        var output = new byte[1024];
        int length = 0;   // the bytes of this message so far
        while (true)
        {
            var part = await socket.ReceiveAsync(input.AsMemory(length));
            if (part.MessageType == WebSocketMessageType.Close) break;
            length += part.Count;
            if (length == input.Length)
            {
                await socket.CloseAsync(
                    WebSocketCloseStatus.MessageTooBig, "Too long.");
                break;
            }
            if (!part.EndOfMessage) continue;
            int count = Reply(arena, input.AsMemory(0, length), output);
            length = 0;
            await socket.SendAsync(output.AsMemory(0, count),
                WebSocketMessageType.Text, true);
        }
        return Results.Ok();
    }
    finally
    {
        // SAFETY: Reply lets nothing out of the arena, not even an exception.
        unsafe { arena.Destroy(); }
    }
});

static int Reply(Arena arena, ReadOnlyMemory<byte> input, byte[] output)
{
    Arena.ObjectScope scope;
    // SAFETY: only bytes in output and a number leave the block.
    unsafe { scope = arena.OpenObjectScope(); }
    using (scope)
        return Greet(input, output);
}   // the document and the strings are freed here

static int Greet(ReadOnlyMemory<byte> input, byte[] output)
{
    try
    {
        using var order = JsonDocument.Parse(input);
        string name = order.RootElement.GetProperty("name").GetString();
        return Encoding.UTF8.GetBytes($"Hello, {name}!", output);
    }
    catch (Exception)   // the message isn't the JSON we expect
    {
        return Encoding.UTF8.GetBytes("Not valid.", output);
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let greet (input: ReadOnlyMemory<byte>) (output: byte[]) =
    try
        use order = JsonDocument.Parse(input)
        let name = order.RootElement.GetProperty("name").GetString()
        let text = "Hello, " + name + "!"
        Encoding.UTF8.GetBytes(text.AsSpan(), Span<byte>(output))
    with _ ->   // the message isn't the JSON we expect
        Encoding.UTF8.GetBytes("Not valid.".AsSpan(), Span<byte>(output))

[<Safety "only bytes in output and a number leave the scope">]
let reply (workspace: Arena) (input: ReadOnlyMemory<byte>) (output: byte[]) =
    arena workspace {
        return greet input output
    }   // the document and the strings are freed here

[<Safety "reply lets nothing out of the arena, not even an exception">]
let talk (socket: WebSocket) =
    let workspace = Arena.Create(16un * 1024un)
    try
        // One byte more than the longest message.
        let input: byte[] = Array.zeroCreate 1024
        let output: byte[] = Array.zeroCreate 1024
        let mutable length = 0   // the bytes of this message so far
        let mutable reading = true
        while reading do
            let part = socket.ReceiveAsync(input.AsMemory(length)).Result
            length <- length + part.Count
            if part.MessageType = WebSocketMessageType.Close then
                reading <- false
            elif length = input.Length then
                socket.CloseAsync(WebSocketCloseStatus.MessageTooBig,
                                  "Too long.").Wait()
                reading <- false
            elif part.EndOfMessage then
                let message = ReadOnlyMemory<byte>(input, 0, length)
                let count = reply workspace message output
                length <- 0
                socket.SendAsync(ReadOnlyMemory<byte>(output, 0, count),
                                 WebSocketMessageType.Text, true)
                    .GetAwaiter().GetResult()
    finally
        workspace.Destroy()

app.MapGet("/ws", fun (ctx: HttpContext) ->
    if not ctx.WebSockets.IsWebSocketRequest then Results.BadRequest()
    else
        use socket = ctx.WebSockets.AcceptWebSocketAsync().Result
        talk socket
        Results.Ok())
|> ignore
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../../errors/without-catch-blocks.html).

You also need `System.Text` and `System.Text.Json`. In our test, 6,000 messages on one connection, half of them not valid JSON, left
less than 100 bytes. So did 1,600 connections, half of them cut off by the client.

- **Each connection has its own arena.** Two connections run at the same time, and can't share one.
- **The scope is in a function without `await`**, because a scope can't stay open across one. `Reply` puts the answer in `output`,
  which is outside the arena.
- **The `try` in `Greet` is inside the scope.** `Parse` and `GetProperty` throw if the message is wrong. The exception is then freed with
  everything else, and never leaves the arena.
- **The arena is destroyed on both ways out.** The server doesn't free an arena that you create.
  The [`finally` block](../../errors/recover-from-errors.html) destroys it when the handler ends, and also if something throws,
  for example because the client is gone.
- **`length` counts the bytes of a message** until its last part is there. Even a message that fits in the buffer can arrive in parts.

### Send while you wait for a message

A chat server must send a message to a client that is itself silent. One `ReceiveAsync` and one
`SendAsync` can run at the same time. Start the receive, keep what it returns, send, and then
await the receive:

```csharp no-sample
var receiving = socket.ReceiveAsync(input);
await socket.SendAsync(output, WebSocketMessageType.Text, true);
var part = await receiving;
```

- Use a separate buffer for each, and don't change a buffer until its call has finished.
- Await each call exactly once.
- A second receive while one is running throws, and so does a second send.

### Close the connection

If the client closes first, the server answers by itself and `ReceiveAsync` returns a part of type
`Close`, as in the example.

To close it yourself, call `CloseAsync`. It tells the client and waits for its answer. If a
`ReceiveAsync` is still waiting, use `CloseOutputAsync` instead, and go on receiving until the
client's `Close` arrives.

`Abort()` cuts the connection immediately, without telling the client.

`app.Stop()` closes all open WebSockets with code 1001, which means that the server is going away.
Clients have one second to answer. A handler that is waiting for something else at that moment still
has to finish.

A `CancellationToken` that is already canceled when you call `ReceiveAsync` or `SendAsync` does no
harm: you can still use the socket. If you cancel during the call, the connection is cut, because a
part of the message may already have been sent.

### Notice a client that has disappeared

If a computer loses its network, no close message arrives. To notice this, let the server ask the
client regularly whether it is still there:

```csharp no-sample
using var socket = await ctx.WebSockets.AcceptWebSocketAsync(5000);
```

The number is in milliseconds. Every five seconds the server sends a *ping*, and the client's
browser answers it by itself. If there is no answer before the next ping, the server cuts the
connection. Without the argument there are no pings.

Keep a `ReceiveAsync` waiting all the time, because the answers are read there. The interval must be
shorter than the server's
[`IoTimeoutMilliseconds`](serve-http.html#configure-the-http-server-settings), which is 15 seconds unless you
change it.

<a id="choose-a-subprotocol"></a>

### Agree on a message format

A client can offer names of the message formats it knows, called *subprotocols*. The names are yours
to choose. This version of the echo route picks `echo.v1` if the client offers it:

<!-- sample: sdk/test/fixtures/websocket/Program.cs websocket -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.MapGet("/ws", async ctx =>
{
    if (!ctx.WebSockets.IsWebSocketRequest) return Results.BadRequest();
    var offers = ctx.WebSockets.WebSocketRequestedProtocols;
    string selected = offers.Contains("echo.v1") ? "echo.v1" : null;
    using var socket = await ctx.WebSockets.AcceptWebSocketAsync(selected);
    var buffer = new byte[1023];
    while (true)
    {
        var part = await socket.ReceiveAsync(buffer);
        if (part.MessageType == WebSocketMessageType.Close) break;
        await socket.SendAsync(buffer.AsMemory(0, part.Count),
            part.MessageType, part.EndOfMessage);
    }
    return Results.Ok();
});
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/httpserverfs/Program.fs websocket -->
```fsharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.MapGet("/ws", fun (ctx: HttpContext) ->
    if not ctx.WebSockets.IsWebSocketRequest then Results.BadRequest()
    else
        let offers = ctx.WebSockets.WebSocketRequestedProtocols
        let selected = if offers.Contains("echo.v1") then "echo.v1" else null
        use socket = ctx.WebSockets.AcceptWebSocketAsync(selected).Result
        let buffer = Array.zeroCreate<byte> 1023
        let mutable reading = true
        while reading do
            let part = socket.ReceiveAsync(Memory<byte>(buffer)).Result
            if part.MessageType = WebSocketMessageType.Close then
                reading <- false
            else
                let data = ReadOnlyMemory<byte>(buffer, 0, part.Count)
                socket.SendAsync(data, part.MessageType, part.EndOfMessage)
                    .GetAwaiter().GetResult()
        Results.Ok())
|> ignore
```

`WebSocketRequestedProtocols` lists what the client offered, with its favorite first. Pass exactly
one of these names to accept it, or `null` to accept none. If you pass a name the client didn't
offer, the request fails with status 400. If your server can't work without a certain format, return
`Results.BadRequest()` when it isn't in the list.

Afterwards `socket.SubProtocol` is the agreed name, or `null`. To set the ping interval too, use
`AcceptWebSocketAsync("echo.v1", keepAliveMilliseconds: 5000)`.

### Limits

- Each open WebSocket counts as an active request. By default the server handles only four at once.
  Set [`MaxConcurrentRequests`](serve-http.html#configure-the-http-server-settings) higher than the number
  of clients you expect. If the WebSockets use up the whole limit, every other request has to wait too.
- The client must use WebSocket version 13, over HTTP/1.1. All current browsers do.
- Messages aren't compressed.

## Connect to a WebSocket

With an ordinary request, your program asks and the server answers. A **WebSocket** is a connection that stays open, and on
which both sides can send messages at any time. Chats, games and live prices often use one. This part shows how to
connect to a WebSocket server from your program, send a message and read the reply. The class is `ClientWebSocket`, as in .NET.

If only the server sends messages, [server-sent events](read-server-sent-events.html) are simpler.

You need the package `ZeroCSharp.Http` 0.26.0 or later. [Send HTTP requests](use-httpclient.html#add-the-package) shows how to
add it. It works in native programs, and not on a web page.

### Send a message and read the reply

You need a server to talk to. The [first example of Use WebSockets](#send-every-message-back) sends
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

In native Zero, disposing the socket closes the connection. The messages,
buffers and tasks still take up memory, about 25 KB for this example.
For repeated requests, [give each conversation its own temporary scope](#connect-again-and-again).

1. `ConnectAsync` opens the connection. The address starts with `ws://`, or with `wss://` for an encrypted connection. It is a
   string, while .NET wants a `Uri` and a cancellation token.
2. `SendAsync` sends bytes, so the text is turned into UTF-8 first. `Text` tells the other side that these bytes are text. Use
   `Binary` for other data. `true` means that the message is complete.
3. `ReceiveAsync` waits for data and puts it into `buffer`. `part.Count` says how many bytes it got.
4. `CloseAsync` tells the server that you are done, and waits for its answer.

### Read a message of any length

The example above assumes that the reply comes in one piece. That isn't certain. A message can be longer than your buffer, or
the server can send it in parts. Then each `ReceiveAsync` gives you the next part, and `EndOfMessage` is `true` for the last one.

This version collects the parts, and turns them into text only when it has all of them. That order is important, because a letter
such as `é` has two bytes, and they can arrive in different parts. The program also offers two *subprotocols*, names for
message formats, which are [explained below](#agree-on-a-subprotocol).

**The server from the first example doesn't choose a subprotocol**, so this program would stop with
`No echo protocol selected.` Replace the server's `/ws` route with the one in [Agree on a message
format](#choose-a-subprotocol), which chooses `echo.v1`. `url` in C# and `endpoint` in F# is the address:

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

A reply of more than 128 bytes stops this program. Always have such a limit. Otherwise the server decides how much memory your
program uses.

If the server closes the connection, `ReceiveAsync` returns a part with the type `WebSocketMessageType.Close`. `CloseStatus` says why.
Answer with `CloseOutputAsync`, and stop reading.

### Connect again and again

If you open a connection for each question, give each call to `Ask` a
[temporary scope](../../memory/temporary/temporary-scopes.html). Print the answer there.
When the call ends, Zero frees the reply, the socket and its buffers. The
SDK checks that the reply stays inside the scope.

For native builds newer than SDK 0.27.0, use the matching `ZeroCSharp.Http`
package and import `System` and `System.Net.WebSockets`. The Zero helper
`ClientWebSocket.ExchangeText` connects, sends one text message, collects
the whole reply and closes the connection. It waits synchronously, so the
scope never crosses an `await`. Other fibers can run while it waits.

<!-- sample: sdk/test/fixtures/temporarywebsocket/Program.cs ask -->
```csharp
static Exception? Talk(string url, string text, int timeout) => Catch.Run(() =>
{
    string reply = ClientWebSocket.ExchangeText(url, text, 128, timeout);
    Console.WriteLine(reply);
});

static void Ask(string url, string text, int timeout)
{
    using var scope = Temporary.Open();
    var error = Talk(url, text, timeout);
    if (error is OperationCanceledException)
        Console.WriteLine("No answer in time.");
    else if (error != null)
        Console.WriteLine("WebSocket exchange failed.");
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarywebsocket/Program.fs ask -->
```fsharp no-check reason="the temporary_websocket SDK test builds and runs it"
let ask (url: string) (text: string) timeout =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        let reply = ClientWebSocket.ExchangeText(url, text, 128, timeout)
        Console.WriteLine(reply)))
    match error with
    | null -> ()
    | :? OperationCanceledException -> Console.WriteLine("No answer in time.")
    | _ -> Console.WriteLine("WebSocket exchange failed.")
```

Call `Ask("ws://127.0.0.1:5080/ws", "hello", 5000)` in C# or
`ask "ws://127.0.0.1:5080/ws" "hello" 5000` in F#. The timeout is in
milliseconds and covers the whole exchange. The reply can contain up to
128 **bytes** of UTF-8, even if a character arrives in two parts.

A timeout, a connection failure, a binary reply or a reply over the limit
raises an exception. The helper closes the socket and waits for its tasks
before reporting the error. [`Catch.Run`](../../errors/recover-from-errors.html)
handles it inside the scope so the program can ask again. In C#, keeping
`Talk` separate puts the callback and its captured arguments inside the scope too.

For a subprotocol or many messages on one connection, use the socket API
above. Keep the socket alive between messages. To reclaim each message's
text and buffers, use an [object scope](../../reference/glossary.html#object-scope)
and finish every send and receive that uses them before closing it. The SDK
can't yet check that pattern with `Temporary.Open()`.

<a id="subprotocols"></a>

### Agree on a subprotocol

A WebSocket carries any kind of message, so both sides must know what the messages mean. A **subprotocol** is a name for such an
agreement, for example `echo.v1`. Many servers don't use one, and then you don't need this section.

Call `socket.Options.AddSubProtocol` for each name that your program understands, before you connect. Put the one that you like best
first. The server chooses one of them. After connecting, look at `socket.SubProtocol`:

- It has the name that the server chose.
- It is `null` if the server chose none. The connection is open all the same, so check this before you send messages.
- If the server answers with a name that you didn't offer, `ConnectAsync` fails.

A name can't contain spaces, and you can add each name only once. Upper and lower case count as the same.

<a id="connect-to-a-websocket-send-while-you-wait-for-a-message"></a>

### Send while you wait for a message

One `ReceiveAsync` and one `SendAsync` can run at the same time. So one task can wait for messages while another one sends.

- Use a separate buffer for each of them. Don't change a buffer until its call has finished.
- Don't start a second receive while one is running, or a second send.

To stop waiting, pass a `CancellationToken` as the last argument. This also ends the connection, so you can't go on with the same
socket. If you want to connect again, create a new `ClientWebSocket`.

### When the connection fails

An `await` throws if the connection fails. Put it in a `try` block, with `catch` in C# or `with` in F#, as
[Catch errors in async code](../../errors/catch-errors-in-async-code.html) shows. These are the most
common messages:

| Message | What it means |
|---|---|
| `SocketException: connection refused` | no program listens at this address |
| `Invalid WebSocket upgrade response.` | there is a server, but this address isn't a WebSocket. Check the path. |

<a id="connect-to-a-websocket-limits"></a>

### Limits

- The client doesn't follow redirects, and it doesn't compress messages.
- `wss://` uses [TLS 1.3](use-https.html) and checks the certificate and the name of the server.
- Each WebSocket has a connection of its own. It doesn't use one of `HttpClient`.
- To send the cookies of an `HttpClient`, see [Keep cookies](configure-httpclient.html#keep-cookies-across-requests).
- In a program [built for .NET](../../platforms/build-for-dotnet.html), .NET's own class is used. There, `ConnectAsync` needs
  `new Uri(url)` and a token such as `CancellationToken.None`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

This section is for people working on zero-csharp itself. The code is in `sdk/ZeroCSharp.Http/ClientWebSocket.cs`, and
`sdk/test/run.sh http_server temporary_websocket` tests it.
