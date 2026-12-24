# ZeroCSharp.HttpServer

Serve a small HTTP API from a native zero03 program. Reference
`ZeroCSharp.HttpServer` at the same version as `ZeroCSharp.Sdk`. The server
uses the SDK's TCP sockets and fibers. It does not require a separate HTTP
client package.

    using Microsoft.AspNetCore.Builder;
    using Microsoft.AspNetCore.Http;

    using var app = WebApplication.Create();
    app.MapGet("/", () => "Hello!");
    app.MapGet("/hello/{name}", ctx =>
        Results.Text("Hello " + ctx.Request.RouteValues["name"]));
    app.MapPost("/echo", ctx => Results.Text(ctx.Request.ReadAsString()));
    app.Run(5080);

Try `curl http://127.0.0.1:5080/hello/Ada` or
`curl -d hello http://127.0.0.1:5080/echo`. Listening defaults to IPv4 loopback.
Use `RunAsync(0)` for a system-assigned port, read `app.Port`, then call
`app.Stop()` and await the task returned by `RunAsync`.

Use `MapGet`, `MapPost`, `MapPut`, `MapPatch`, `MapDelete` or `Map` with a
method name. GET and POST also take handlers returning `Task<IResult>`.
Read headers, query parameters and route values on `ctx.Request`. One that
the client didn't send reads as null, for example `ctx.Request.Query["q"]`. Use
`Results.Text`, `Results.Bytes` or `Results.Json` to send a response.
`ReadFromJson` and `Results.Json` take source-generated `JsonTypeInfo<T>`.

Keep the supplied handler delegates and their captured state alive for the
lifetime of the application. Each request has its own object scope. Finish all work using request data
before returning. To save a value, copy it into storage that outlives the
request. Never keep a request object or its strings in a field or background task.

This is a subset of ASP.NET Core Minimal APIs for native TCP targets. It
serves plain HTTP/1.0 and HTTP/1.1. The server buffers bodies by default.
Supply `Content-Length` or, on HTTP/1.1, `Transfer-Encoding: chunked`.
The server joins the values of a repeated header with commas, in order, and
those of `Cookie` with semicolons. It rejects a repeated `Host`,
`Content-Length` or `Transfer-Encoding`, conflicting framing, other transfer
codings and `Expect`. The request line and up to 100 fields
must fit in 16 KiB. Defaults are up to four active requests, a 1 MiB body limit
and a 15 second deadline for the whole request (headers and body together).
Each response write has its own timeout. Configure `MaxConcurrentRequests`,
`MaxIdleConnections`, `MaxRequestBodySize` and `IoTimeoutMilliseconds`
before starting. TLS and
browser WebAssembly hosting are unsupported. Reference the optional
`ZeroCSharp.Authentication` package for cookie sessions, bearer validation
callbacks and route authorization.

## Cookies and middleware

Register `app.Use(async (ctx, next) => { await next(ctx); })` before
starting the app. Middleware runs in registration order after routing.
Set a status and return to short-circuit. `MapGet` and the other mapping
methods return a route builder. Attach application-lifetime objects with
`WithMetadata` and inspect them in middleware through
`ctx.GetEndpoint()?.Metadata.GetMetadata<T>()`.

Read `ctx.Request.Cookies["theme"]` (null when missing). Values are UTF-8
percent-decoded and a plus sign stays literal. Append or delete cookies
before starting a response. Each append emits a separate Set-Cookie field.

    var options = new CookieOptions
    {
        Secure = true, HttpOnly = true, SameSite = SameSiteMode.None,
        Partitioned = true, Path = "/"
    };
    ctx.Response.Cookies.Append("__Host-theme", "dark", options);

Use the same options with `Delete` to expire the cookie. Options also
include Domain, Expires, MaxAge, Priority and Extensions. Partitioned
(CHIPS) and SameSite=None both require Secure. Use HTTPS at a trusted
reverse proxy. A __Host- name requires Secure, path / and no Domain.
__Http- and __Host-Http- names require Secure and HttpOnly.

## Keep-alive

HTTP/1.1 connections stay open by default. Send `Connection: close` for a
single exchange. HTTP/1.0 always closes. One worker handles each connection,
including the wait for the next request. A connection-level pipe retains any
bytes read ahead. Each request runs in a fresh scope and replies go out in
order. An idle connection releases its active request slot. The server keeps
up to `MaxIdleConnections` (default 16, range 0 to 4096), closing the oldest
idle connection first. Set it to zero to disable reuse. The idle wait has
its own `IoTimeoutMilliseconds` timeout. The header and body deadline starts
when the request gets an active slot.

## Cancellation

Pass `context.RequestAborted` to work that can stop when the client disconnects
or the application calls `Stop()`. Finish that work before returning. Reading
the token starts a shared disconnect watch. It preserves up to 16 KiB of
input that the handler hasn't read. As in Kestrel, a client that leaves with
more than that unread is noticed only at the next read or write, and one that
closes just its sending side counts as gone. After a WebSocket upgrade, socket operations report aborts instead.

## Streaming

The server uses `ZeroCSharp.Pipelines` through `ZeroCSharp.Http`. Set
`app.StreamRequestBodies = true` before starting to dispatch as soon as
the headers are valid. Use either `Request.BodyReader` or `Request.Body`.
The string and JSON helpers buffer the bytes left in `Body` on first use.
Finish reading before committing changes that require a complete upload.
The whole-request deadline includes the last chunk and
trailers. The body limit applies to the sum of decoded chunks. Read through
EOF to complete the upload. `Request.ContentLength` is null when the header
is absent. The server consumes and discards trailers.
If the handler leaves upload bytes on the connection, the server closes it
after the response.

Set `Response.StatusCode` and `ContentType` before flushing
`Response.BodyWriter`. The first nonempty flush sends headers. Return
`Results.Ok()` after writing. On a persistent connection the server uses
chunked encoding and sends the final zero chunk on success. Otherwise
closing the connection ends the body. Once streaming starts, the returned
result cannot change the response and a later error closes the connection.

## Server-sent events

Push text updates to a browser's `EventSource` with
`Results.ServerSentEvents`. Use `System.Threading.Channels` to supply a
stream of strings and an optional event type.

    app.MapGet("/events", () =>
    {
        var updates = Channel.CreateBounded<string>(1);
        updates.Writer.TryWrite("ready");
        updates.Writer.Complete();
        return Results.ServerSentEvents(updates.Reader.ReadAllAsync(), "progress");
    });

For a long-lived feed, supply events from another fiber. Use one channel
per subscriber for broadcasts. The server sends headers immediately and
flushes each UTF-8 event. A disconnect or shutdown cancels the enumerator's
token. Each subscription occupies one worker until its source finishes.
The source can read the upload while it streams, to report progress. If
the upload is still incomplete when the feed ends, the server closes the
connection. An upload that nobody reads doesn't end the feed, but past
16 KiB the server notices a disconnect only when it writes the next event.
If the client pipelines more than 16 KiB while the feed is open, the
server ends the feed and processes the buffered requests in order.

Use `System.Net.ServerSentEvents.SseItem<string>` for per-event names,
`EventId` and `ReconnectionInterval`. To resume a feed, read the browser's
`Last-Event-ID` request header and supply the appropriate events.

## WebSockets

For outgoing connections use `ClientWebSocket` from the `ZeroCSharp.Http`
dependency. A client-only program can reference that package directly.

For a bodyless HTTP/1.1 GET, check `ctx.WebSockets.IsWebSocketRequest` and
call `await ctx.WebSockets.AcceptWebSocketAsync()` before using the response
writer. Check allowed origins and other application requirements first.
Use `System.Net.WebSockets` for the message types. The server supports
version 13 text and binary messages, fragmentation, ping/pong and close.
It does not negotiate extensions.

To select a subprotocol, check `ctx.WebSockets.WebSocketRequestedProtocols`
and pass one exact offered name to `AcceptWebSocketAsync`. For example,
`AcceptWebSocketAsync("echo.v1")` selects `echo.v1` if offered and rejects
the upgrade otherwise. Calling without a name accepts without selecting
a protocol. Inspect `socket.SubProtocol` for the selected name or `null`.

Use a nonempty buffer with `ReceiveAsync`. Process `Count` bytes at a time
until `EndOfMessage`. During receives the server answers pings and echoes
the peer's close. One send and one receive may run concurrently on the
same scheduler. Use separate buffers and await each operation once.
Keep the message scope open until the send completes. Canceling a send,
receive or queued close aborts the socket.

For heartbeat checks, keep receiving and pass an interval in milliseconds
to `AcceptWebSocketAsync`. Use zero (the default) to disable checks, or a
positive interval shorter than `IoTimeoutMilliseconds`. The peer has one
full interval to return a matching pong after the server sends the ping.
Time spent waiting behind another write does not count. The I/O timeout
applies per incoming frame and per write. Applications buffering whole
messages must set their own size limit.

Call `CloseAsync` to initiate a close, or `CloseOutputAsync` when another
operation is already receiving the reply. `Stop()` sends code 1001 and
aborts sockets still waiting for a reply one second later.

One worker stays with each socket until its handler returns. The pool grows
on demand up to `MaxConcurrentRequests` (1 to 4096) plus `MaxIdleConnections`
and retains workers for reuse. Allow enough memory and file descriptors
for that many connections.
