---
title: Use WebSockets
index: 5
---

# Use WebSockets

A WebSocket is a connection on which both sides can send messages at any time. Use one for a chat or
a game. This page shows how to accept WebSockets in the [HTTP server](serve-http.html). To connect
to one from a Zero program, see [Connect to a
WebSocket](connect-to-a-websocket.html). If only the server sends
messages, [server-sent events](send-server-sent-events.html) are simpler.

You need the [HTTP server package](serve-http.html), `ZeroCSharp.HttpServer`, 0.26.0 or later.

## Send every message back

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

## Read a whole message

A message can be longer than your buffer. It then arrives in parts, and each `ReceiveAsync` returns
the next one:

- `part.Count` is the number of bytes in this part. The rest of the buffer holds old data.
- `part.EndOfMessage` is `true` in the last part.

The example above sends each part on at once, so it doesn't need the whole message. If you do,
collect the parts until `EndOfMessage`, and only then turn the bytes into text. A letter such as `é`
has two bytes in UTF-8, and they can arrive in different parts.

Set a limit when you collect parts, and close the connection when it is reached. Otherwise one
client can fill your memory. The server's `MaxRequestBodySize` setting doesn't apply to WebSockets.

## Make objects for each message

This handler reads each message as JSON and answers with a greeting. The document and the strings are freed after each message,
so a connection can stay open for days:

```csharp no-sample
app.MapGet("/ws", async ctx =>
{
    if (!ctx.WebSockets.IsWebSocketRequest) return Results.BadRequest();
    using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
    Arena arena = Arena.Create(16 * 1024);
    // SAFETY: Reply lets nothing out of the arena, not even an exception.
    var cleanup = Catch.Defer(() => { unsafe { arena.Destroy(); } });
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
    cleanup.Cancel();   // from here on, we destroy the arena ourselves
    // SAFETY: as above.
    unsafe { arena.Destroy(); }
    return Results.Ok();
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
    int count = 0;
    Exception error = Catch.Run(() =>   // the message may not be valid
    {
        using var order = JsonDocument.Parse(input);
        string name = order.RootElement.GetProperty("name").GetString();
        count = Encoding.UTF8.GetBytes($"Hello, {name}!", output);
    });
    return error == null ? count : Encoding.UTF8.GetBytes("Not valid.", output);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let greet (input: ReadOnlyMemory<byte>) (output: byte[]) =
    let work () =
        use order = JsonDocument.Parse(input)
        let name = order.RootElement.GetProperty("name").GetString()
        let text = "Hello, " + name + "!"
        Encoding.UTF8.GetBytes(text.AsSpan(), Span<byte>(output))
    match Catch.result work with   // the message may not be valid
    | Ok count -> count
    | Error _ ->
        Encoding.UTF8.GetBytes("Not valid.".AsSpan(), Span<byte>(output))

[<Safety "only bytes in output and a number leave the scope">]
let reply (workspace: Arena) (input: ReadOnlyMemory<byte>) (output: byte[]) =
    arena workspace {
        return greet input output
    }   // the document and the strings are freed here

[<Safety "reply lets nothing out of the arena, not even an exception">]
let talk (socket: WebSocket) =
    let workspace = Arena.Create(16un * 1024un)
    let cleanup = Catch.Defer(fun () -> workspace.Destroy())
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
    cleanup.Cancel() |> ignore   // from here on, we destroy it ourselves
    workspace.Destroy()

app.MapGet("/ws", fun (ctx: HttpContext) ->
    if not ctx.WebSockets.IsWebSocketRequest then Results.BadRequest()
    else
        use socket = ctx.WebSockets.AcceptWebSocketAsync().Result
        talk socket
        Results.Ok())
|> ignore
```

You also need `System.Text` and `System.Text.Json`. In our test, 6,000 messages on one connection, half of them not valid JSON, left
less than 100 bytes, and 2,000 connections left nothing.

- **Each connection has its own arena.** Two connections run at the same time, and can't share one.
- **The scope is in a function without `await`**, because a scope can't stay open across one. `Reply` puts the answer in `output`,
  which is outside the arena.
- **`Catch.Run` is inside the scope.** `Parse` and `GetProperty` throw if the message is wrong. The exception is then freed with
  everything else, and never leaves the arena.
- **The arena is destroyed on both ways out.** The server doesn't free an arena that you create.
  [`Catch.Defer`](../errors/clean-up-after-an-error.html#register-cleanup-with-catch.defer) destroys it if something throws,
  for example because the client is gone. It does nothing when the handler ends normally, so the last lines do it then.
- **`length` counts the bytes of a message** until its last part is there. Even a message that fits in the buffer can arrive in parts.

## Send while you wait for a message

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

## Close the connection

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

## Notice a client that has disappeared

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
[`IoTimeoutMilliseconds`](configure-the-http-server.html#settings), which is 15 seconds unless you
change it.

<a id="choose-a-subprotocol"></a>

## Agree on a message format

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

## Limits

- Each open WebSocket counts as an active request. By default the server handles only four at once.
  Set [`MaxConcurrentRequests`](configure-the-http-server.html#settings) higher than the number
  of clients you expect. If the WebSockets use up the whole limit, every other request has to wait too.
- The client must use WebSocket version 13, over HTTP/1.1. All current browsers do.
- Messages aren't compressed.
