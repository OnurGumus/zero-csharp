---
title: Serve an HTTP API
index: 4
---

# Serve an HTTP API

Type `/hello/Ada` after the server address and get back `Hello Ada`.
Change the last word to `Sam` and the same code should greet Sam.
You only need one rule for all the names.

```text
Browser asks for     GET /hello/Ada
Server matches       GET /hello/{name}
Your code receives   name = Ada
Browser displays     Hello Ada
```

The rule is a **route**. The function that builds the reply is its
**handler**. We'll register both in a small native program with
`ZeroCSharp.HttpServer` and test it from a second terminal.

The server is built on the library's [TCP sockets](use-the-network.html) and serves requests
on a small pool of [fibers](../../concepts/glossary.html#fiber). You can host it on Linux,
macOS and Windows. A browser WebAssembly program can
[send requests](../libraries/optional-libraries.html#http-and-https) but cannot listen for TCP
connections.

## Add the package

Use matching SDK and server versions starting with 0.24.0. In a zero03 project, add the
following reference:

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.HttpServer" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

`$(ZeroSdkVersion)` keeps the package at the SDK's version. The condition leaves the package out when the project builds for .NET (`ZeroTarget=dotnet`).

<a id="map-a-route"></a>

## A first server

Import `Microsoft.AspNetCore.Builder` and `Microsoft.AspNetCore.Http`. Create the app, and map
each path to a handler:

<!-- sample: sdk/test/fixtures/httpserver/Program.cs server -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
using var app = WebApplication.Create();
app.MapGet("/", () => "Hello!");
app.MapGet("/hello/{name}", ctx =>
    Results.Text("Hello " + ctx.Request.RouteValues["name"]));
app.MapPost("/echo", ctx => Results.Text(ctx.Request.ReadAsString()));
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/httpserverfs/Program.fs server -->
```fsharp no-check reason="Built by the http_server SDK test with the NuGet packages"
use app = WebApplication.Create()
app.MapGet("/", fun () -> "Hello!") |> ignore
app.MapGet("/hello/{name}", fun (ctx: HttpContext) ->
    Results.Text("Hello " + ctx.Request.RouteValues.["name"]))
|> ignore
```

Then call `app.Run(5080)` after mapping the routes. It listens on port 5080 of the IPv4
loopback address, 127.0.0.1, until the server stops. From another terminal:

```bash
curl http://127.0.0.1:5080/hello/Ada
```

The response is `Hello Ada`. `curl http://127.0.0.1:5080/` gets `Hello!`, and
`curl -d hello http://127.0.0.1:5080/echo` posts `hello` to the C# version's `/echo`, which
sends it back.

Try `/hello/Ada/Lovelace` next. The `{name}` part stands for one piece
of the path. The extra slash starts a second piece, so the greeting route
no longer matches.

The server needs its routes and handlers for as long as it accepts requests.

- Register handlers before starting the server.
- Create the handler delegates and any state they capture in storage that lives as long as the
  app. The app owns its route data, adapters and listening socket.

## Routes

`MapGet`, `MapPost`, `MapPut`, `MapPatch` and `MapDelete` register a handler for one method.
`Map` takes the method by name, as in `app.Map("HEAD", "/", handler)`. Register HEAD
separately.

How a path is matched:

- A parameter such as `{name}` matches a single nonempty segment. Read it from
  `ctx.Request.RouteValues["name"]`.
- A literal such as `/hello/me` wins over `/hello/{name}`, regardless of registration order.
- Matching ignores case and a trailing slash.
- The server decodes percent escapes, but leaves `%2F` inside a path segment.
- In a query, `+` means a space, and the last value wins for repeated keys.

What a client gets when no route fits:

| Request | Response |
|---|---|
| a path no route has | 404 |
| a known path with the wrong method | 405, with an `Allow` header naming the methods it has |

Handlers receive an `HttpContext`. Read values from `Request.Headers` and `Request.Query`, and
set custom headers on `Response.Headers`. The server writes the content type, length and
connection headers itself.

## Cookies and middleware

For cookies and middleware, use `ZeroCSharp.HttpServer` 0.26.0 or later.

An embedded widget can keep a different theme for each site that embeds it.
Set a partitioned cookie (CHIPS) when the user chooses a theme. The browser
keeps the partitions separate. Serve this example over HTTPS through a
trusted TLS terminator. The native server itself speaks plain HTTP.

<!-- sample: sdk/test/fixtures/httpserver/Cookies.cs cookie -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.Use((ctx, next) =>
{
    ctx.Response.Headers["X-Example"] = "theme";
    return next(ctx);
});
app.MapPost("/theme", ctx =>
{
    var options = new CookieOptions
    {
        Secure = true, HttpOnly = true,
        SameSite = SameSiteMode.None, Partitioned = true
    };
    ctx.Response.Cookies.Append("__Host-theme", "dark", options);
    return Results.NoContent();
});
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/httpserverfs/Program.fs cookie -->
```fsharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.Use(fun (ctx: HttpContext) (next: RequestDelegate) ->
    ctx.Response.Headers.["X-Example"] <- "theme"
    next.Invoke(ctx))
|> ignore
app.MapPost("/theme", fun (ctx: HttpContext) ->
    let options = CookieOptions(Secure = true, HttpOnly = true,
                                SameSite = SameSiteMode.None,
                                Partitioned = true)
    ctx.Response.Cookies.Append("__Host-theme", "dark", options)
    Results.NoContent())
|> ignore
```

Read the value with `ctx.Request.Cookies["__Host-theme"]`. A missing value
returns null. To remove it call `ctx.Response.Cookies.Delete` with the same
name and options. Each cookie gets its own `Set-Cookie` field. Set cookies
before the response starts, including before a WebSocket upgrade or the
first event in a stream.

Use `SameSiteMode.Lax` or `Strict` for same-site features. Cross-site
embeds need `None` and `Secure`. The server requires `Secure` for both
`SameSite=None` and `Partitioned`. The `__Host-` prefix also requires
`Path=/` and no domain. The `__Http-` and `__Host-Http-` prefixes require
`HttpOnly` and `Secure`. A cookie value comes from the client. Verify it
before using it to make an authorization decision.

Register middleware with `app.Use` before starting the server. The first
callback surrounds the second. Call `await next(ctx)` once to continue,
or set `ctx.Response.StatusCode`, optionally call `Response.WriteAsync`,
and return to stop. The route and its
parameters are selected before middleware runs. Attach application-owned
metadata with `.WithMetadata(marker)` and read it with
`ctx.GetEndpoint()?.Metadata.GetMetadata<MyMarker>()`. Unmatched requests
still go through middleware and have no selected endpoint. After `next`
returns, the handler may have already sent the response.

## Protect a route

With SDK 0.26.0 or later, reference `ZeroCSharp.Authentication` from NuGet
at the same version as the SDK. It includes the server dependency. Import
`Microsoft.AspNetCore.Authentication` and `System.Security.Claims`.

The reports route below requires both the Admin role and a tenant claim.
The profile route accepts any signed-in user. Register authentication
before authorization so the policy sees the current user.

<!-- sample: sdk/test/fixtures/authentication/Program.cs protect -->
```csharp no-check reason="Built by the authentication SDK test"
app.UseAuthentication(sessions, validate);
app.UseAuthorization();
app.MapGet("/me", ctx => ctx.User.Identity.Name).RequireAuthorization();
app.MapGet("/reports", () => "reports").RequireRole("Admin")
    .RequireAuthorization(user => user.HasClaim("tenant", "one"));
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/authenticationfs/Program.fs protect -->
```fsharp no-check reason="Built by the authentication SDK test"
app.UseAuthentication(sessions, validate) |> ignore
app.UseAuthorization() |> ignore
app.MapGet("/me", fun (ctx: HttpContext) -> ctx.User.Identity.Name)
    .RequireAuthorization() |> ignore
app.MapGet("/reports", fun () -> "reports").RequireRole("Admin")
    .RequireAuthorization(fun (user: ClaimsPrincipal) ->
        user.HasClaim("tenant", "one")) |> ignore
```

Create `sessions` with `new CookieSessions("https://app.example", resolve)`.
The application supplies two callbacks. `resolve` looks up a user by a
stable subject ID on every request. `validate` verifies a bearer token.
Each returns a `ClaimsPrincipal` with a `ClaimsIdentity` whose authentication
type is nonempty, or null on failure. Use `ClaimTypes.Name` and
`ClaimTypes.Role` for names and roles. An explicit Authorization header
takes precedence over cookies even when the token fails validation.
You can omit either scheme.

For cookie sessions, keep the HTTP listener behind a trusted HTTPS proxy
that forwards the original Origin header. Use the exact public HTTPS origin
without a path. Cookie requests other than GET, HEAD and OPTIONS require
that origin, as do WebSocket upgrades. Keep safe methods read-only.

After verifying credentials in a same-origin POST, call
`await ctx.SignInAsync(subject)` before writing the response. Use a stable
ID of 1 to 128 UTF-16 units. If all 64 slots are busy and the caller has
no session to rotate, the call returns false. Handle that case with 503.
The browser receives an opaque Secure, HttpOnly, SameSite=Strict cookie.
Sessions expire after 30 minutes by default or on restart. You can set
`capacity` and `lifetimeSeconds` in the constructor. In a same-origin
logout POST call `await ctx.SignOutAsync()` to revoke the session.

Routes are public until protected. `AllowAnonymous()` explicitly skips
authorization. Missing credentials give 401 and a failed policy gives 403.
For streams and WebSockets the check happens once, at request entry.
Recheck permissions in the handler if access can change during a stream.

## Read and return JSON

For C#, declare a class `Item` with an integer `Count` property and a partial `AppJson` class
derived from `JsonSerializerContext`. Mark `AppJson` with `[JsonSerializable(typeof(Item))]`
from `System.Text.Json.Serialization`. Pass the generated metadata to both operations:

<!-- sample: sdk/test/fixtures/httpserver/Program.cs json -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.MapPost("/items", ctx =>
{
    Item item = ctx.Request.ReadFromJson(AppJson.Default.Item);
    item.Count++;
    return Results.Json(item, AppJson.Default.Item, statusCode: 201);
});
```

Posting `{"Count":1}` to `/items` returns `{"Count":2}` with status 201. Invalid JSON gets 400.

The other replies a handler can return:

| Result | Reply |
|---|---|
| `Results.Text(text)` | text |
| `Results.Bytes(bytes)` | bytes |
| `Results.Json(value, typeInfo)` | JSON, as above |
| `Results.NoContent()` | no body |
| `Results.StatusCode(code)` | no body, with that status |

## Stream an upload and response

By default the server reads the whole request body before it calls the handler. To start
processing an upload before it has all arrived, enable `StreamRequestBodies` before starting
the server. It applies to every route.

From SDK 0.25.0, the server package brings in `ZeroCSharp.Pipelines`. Import `System.Buffers`
for the writer's `Write` extension. This route sends each block back as it arrives:

<!-- sample: sdk/test/fixtures/httpserver/Program.cs stream -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.StreamRequestBodies = true;
app.MapPost("/copy", async ctx =>
{
    var input = ctx.Request.BodyReader;
    var output = ctx.Response.BodyWriter;
    ctx.Response.ContentType = "application/octet-stream";
    while (true)
    {
        var read = await input.ReadAsync();
        foreach (var memory in read.Buffer) output.Write(memory.Span);
        input.AdvanceTo(read.Buffer.End);
        if (read.IsCompleted) break;
        await output.FlushAsync();
    }
    return Results.Ok();
});
```

`AdvanceTo` lets the reader reuse the storage. Discard the previous buffer and its slices at
that point.

### Reading a streamed upload

- The server checks the headers and any declared length before dispatch. For chunked uploads
  it checks each size against the remaining body limit as the handler reads.
- So a short upload, an oversized chunk or a timeout can surface while the handler is reading.
  Finish reading before committing changes that depend on the complete upload.
- For a streaming request, use either `BodyReader` or `Body`. The string and JSON helpers
  buffer the bytes left in `Body` on first use. After using `BodyReader`, finish reading
  through that reader.
- For a chunked upload, read until the stream ends or the reader reports `IsCompleted`. A block
  can contain part of a chunk.
- The server consumes the final zero chunk and trailers before reusing the connection. It
  discards trailers and extensions. Each framing line is limited to 8 KiB, and the combined
  extensions and trailers to 64 KiB.
- `Request.ContentLength` is nullable and reports only the declared length.

### Writing a streamed response

- Set response headers, `StatusCode` and `ContentType` before the first nonempty flush.
- The server sends pending bytes when the handler returns.
- Once `HasStarted` is true, the returned result cannot replace the response.
- A streamed response on a persistent connection uses chunked encoding. The server sends the
  final zero chunk only after the handler succeeds. A later error closes the connection.
- On a nonpersistent connection the end of the stream marks the end of the body.

## Stream server-sent events

Use server-sent events (SSE) to push progress or notifications to a browser over one HTTP
response. For two-way messages, see [WebSockets](#exchange-websocket-messages).

Use `ZeroCSharp.HttpServer` 0.26.0 or later. Import
`System.Threading.Channels` and `System.Net.ServerSentEvents`. This example sends one named
event and finishes. The channel belongs to this request:

<!-- sample: sdk/test/fixtures/sse/Program.cs sse -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.MapGet("/events", () =>
{
    var updates = Channel.CreateBounded<SseItem<string>>(1);
    updates.Writer.TryWrite(new SseItem<string>("ready", "progress")
    {
        EventId = "1",
        ReconnectionInterval = TimeSpan.FromSeconds(1)
    });
    updates.Writer.Complete();
    return Results.ServerSentEvents(updates.Reader.ReadAllAsync());
});
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/httpserverfs/Program.fs sse -->
```fsharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.MapGet("/events", fun () ->
    let updates = Channel.CreateBounded<SseItem<string>>(1)
    let item = SseItem<string>("ready", "progress",
                               EventId = "1",
                               ReconnectionInterval =
                                   Nullable(TimeSpan.FromSeconds(1.0)))
    updates.Writer.TryWrite(item) |> ignore
    updates.Writer.Complete()
    Results.ServerSentEvents(updates.Reader.ReadAllAsync()))
|> ignore
```

From a page on the same origin, listen for the named event. Close the subscription after the
expected message so the browser won't reconnect:

```javascript
const events = new EventSource("/events");
events.addEventListener("progress", event => {
    console.log(event.lastEventId, event.data);
    events.close();
});
```

To watch the stream by hand, use `curl -N http://127.0.0.1:5080/events`. A native client can
[read the feed](../libraries/optional-libraries.html#read-server-sent-events) with
`GetStreamAsync` and `SseParser` from `ZeroCSharp.Http`.

### A live feed

For a live feed, return the result while another fiber supplies the channel. Complete the
writer when the feed ends.

- Use a separate bounded channel for each subscriber when broadcasting. Readers sharing one
  channel take turns consuming items.
- Keep each item alive until the server has written it.

### What the server sends

`Results.ServerSentEvents` accepts an `IAsyncEnumerable<string>` with an optional event type,
or an `IAsyncEnumerable<SseItem<string>>` for per-event metadata.

- The server sends `text/event-stream` headers immediately and flushes each event as UTF-8.
- Data can span lines. Event types and IDs cannot contain CR or LF.
- A retry interval sets the browser's reconnect delay in milliseconds.
- For replay, read `Last-Event-ID` from `ctx.Request.Headers` and choose which items to send.
  The server keeps no event history.

### When the client goes away

Each open stream occupies one worker. A disconnect or `app.Stop()` signals the cancellation
token passed to the async enumerator. A custom source must honor that token while waiting.
Channel readers do this automatically.

## Exchange WebSocket messages

For two-way communication over a single connection, use
`ZeroCSharp.HttpServer` 0.26.0 or later. Import
`System.Net.WebSockets` and register a GET route before starting the app. This endpoint echoes
text and binary messages using one receive buffer, even when a message spans several frames:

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

Connect to `ws://127.0.0.1:5080/ws` with a
[native WebSocket client](../libraries/optional-libraries.html#connect-to-a-websocket) or a
browser that supports WebSocket version 13.

- The upgrade requires an HTTP/1.1 GET without a body.
- Check any application requirements, including allowed browser origins, before calling
  `AcceptWebSocketAsync`.
- Accepting sends the 101 response. From then on use the socket exclusively.
- The server does not negotiate compression.

### Choose a subprotocol

The example accepts `echo.v1` when offered. The names `echo.v1` and `echo.v2` are examples of
application protocols.

- `WebSocketRequestedProtocols` lists the client's offers in preference order.
- Pass one exact name to `AcceptWebSocketAsync` to select it, or pass `null` to omit the
  selection. An unoffered name fails the handshake with HTTP 400.
- If the application requires a particular protocol, return `Results.BadRequest()` when it is
  absent.
- After the upgrade, `socket.SubProtocol` holds the agreed name or `null`.
- You can combine selection and heartbeat checks with
  `AcceptWebSocketAsync("echo.v1", keepAliveMilliseconds: 5000)`.

### Receive in parts

A receive can return part of a frame. Only the first `Count` bytes belong to this read. Use
`EndOfMessage` to find the message boundary. A UTF-8 character can span reads. If you assemble
whole messages, enforce your own size limit: `MaxRequestBodySize` applies only to HTTP.

### Send while waiting for a message

Start `ReceiveAsync`, keep the returned value, send a message with a separate buffer, then
await the receive. One send and one receive can be in flight together on the server's
cooperative scheduler.

- A second operation in the same direction throws.
- Keep each buffer alive and untouched until that operation finishes.
- Consume each returned `ValueTask` once.

Use `CloseOutputAsync` to initiate a close while a receive is pending. Keep receiving until the
peer replies. With no pending receive, `CloseAsync` handles both steps. A peer's close gets an
automatic reply. The server serializes control frames with application writes. Returning from
the handler ends the connection.

### Detect disconnects and shut down

Keep a receive pending to process pings, pongs and close frames. To check a quiet peer, pass a
positive interval to `AcceptWebSocketAsync`, for example `AcceptWebSocketAsync(5000)`:

- The server sends a numbered ping each interval.
- A missing matching pong by the next tick aborts the socket.
- The default interval is zero, which disables pings.
- Choose an interval shorter than `IoTimeoutMilliseconds`, which limits each incoming frame and
  each write.

Canceling:

- A token canceled before a send or receive starts leaves the socket usable.
- Canceling an in-flight operation aborts the connection, because part of the frame may already
  have crossed the wire.
- `Abort()` interrupts I/O immediately.

Each connection occupies one worker until its handler returns. `app.Stop()` stops accepting
connections, sends close code 1001 to open WebSockets and gives peers one second to reply
before aborting their sockets. Handlers waiting for unrelated application work still need to
finish that work.

## Reuse a connection

HTTP/1.1 keeps the connection open by default. Send `Connection: close` to finish after a
response. HTTP/1.0 always closes. A client reads each response using its `Content-Length` or
chunk framing before reading the next one.

- A single `PipeReader` retains bytes across requests, even when a read contains the end of an
  upload and the beginning of the next request.
- The server processes pipelined requests in order.
- If a streaming handler leaves upload bytes on the connection, the server closes it after
  replying.

An idle connection keeps its worker and releases its active request slot. This lets another
client run even when `MaxConcurrentRequests` is one. When the idle pool fills, the server
closes the oldest idle socket to make room. Set `MaxIdleConnections` to zero to disable reuse.

The idle wait times out silently after `IoTimeoutMilliseconds`. Once data arrives, the worker
waits for an active slot. The deadline for reading headers and the body starts when it gets
that slot. `Stop()` wakes idle workers and workers waiting for a slot.

<a id="control-lifetime-and-resource-use"></a>

## Many requests at once

The server handles requests on workers. Each worker is a [fiber](../../concepts/glossary.html#fiber),
and the workers run cooperatively on one thread: when one waits for its client, another runs.
[Use the network](use-the-network.html) shows how sockets wait inside fibers, and
[Run green threads](../concurrency/use-fibers.html) explains fibers.

```text
 one thread      time ->
 worker 1    read request  handler  send ... waits for the next request ...
 worker 2                 ... waits for its client ...  read  handler  send
 whenever one worker waits for its socket, another one runs
```

The server starts one worker and grows the pool on demand, up to
`MaxConcurrentRequests + MaxIdleConnections`. Each open event stream or WebSocket
uses one active request slot until its handler finishes.

### Handlers that wait

GET and POST handlers can return `Task<IResult>`. Pass `context.RequestAborted` to a wait
such as `Task.Delay(5000, context.RequestAborted)` so it can end early if the client
disconnects or the application calls `Stop()`. Cancellation is cooperative. Await all work
that uses the request or its token before returning.

Middleware and the handler share one token per request. Reading it starts a disconnect
watch that saves up to 16 KiB of pipelined input for the next request. If that buffer fills
or a streaming upload has unread data, the server may have to consume the data before it can
detect a disconnect. After a WebSocket upgrade, the socket reports aborts through the token.

### What a request may keep

Each request has its own [object scope](../../concepts/glossary.html#object-scope): the objects
made while handling it live until the response is sent. Each worker releases its request scope
after sending the response.

- Storing the context, its strings, or a deserialized object in a field or background task
  would leave a dangling reference.
- Copy any data you need to keep into longer-lived storage.

Workers reuse their [arenas](../../concepts/glossary.html#arena) until shutdown.

### Settings

Size the pool for the memory and file descriptors available on the host. Set these properties
before starting the listener:

| Property | Default | Meaning |
|---|---|---|
| `StreamRequestBodies` | false | Dispatch after headers and read the body on demand |
| `MaxConcurrentRequests` | 4 | Active requests, from 1 to 4096 |
| `MaxIdleConnections` | 16 | Idle keep-alive connections, from 0 to 4096 |
| `MaxRequestBodySize` | 1 MiB | Maximum decoded body size in bytes, from 0 to 16 MiB |
| `IoTimeoutMilliseconds` | 15000 | One deadline for headers and body together, then a timeout per response write |

## Start and stop the server

`app.Run(port)` serves until the server stops. To keep going yourself, use `RunAsync`:

1. `RunAsync(0)` binds an available port before returning. Read `app.Port`.
2. Call `app.Stop()` to stop accepting requests.
3. Await the task returned by `RunAsync` to finish active requests.

Create a new app to start again.

## Limits

| System | The server |
|---|---|
| Linux, macOS, Windows | yes |
| WebAssembly in a browser | no: it can [send requests](../libraries/optional-libraries.html#http-and-https) but cannot listen for TCP connections |

What the server accepts:

- Plain HTTP/1.0 and HTTP/1.1 requests with a path beginning with `/`.
- For uploads, either `Content-Length` or, on HTTP/1.1, `Transfer-Encoding: chunked`.
- On HTTP/1.1, a single `Host` field with an ASCII name or bracketed IPv6 address and an
  optional decimal port from 0 to 65535.
- Repeated `Sec-WebSocket-Protocol` offers, which it combines in wire order.
- A request line and up to 100 header fields that fit in 16 KiB.

What it refuses, and what goes wrong in a handler:

| Request | Response |
|---|---|
| other duplicate headers, conflicting framing, transfer codings other than chunked | 400 |
| an `Expect` header | 417 |
| invalid JSON for `ReadFromJson` | 400 |
| a body over `MaxRequestBodySize` | 413 |
| a request line and headers over 16 KiB | 431 |
| headers or body not arriving within `IoTimeoutMilliseconds` | 408 |
| a handler that throws before its response has started | 500, without the exception's message; the server goes on serving other requests |

The [contract proofs](../errors/prove-with-contracts.html#prove-the-optional-libraries-size-checks)
cover decimal bounds, body boundaries, chunk sizes and remaining read time.

The server package does not include TLS, automatic model binding or dependency injection.
For [authentication and route policies](#protect-a-route), add `ZeroCSharp.Authentication`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- To use the server packages from a checkout, run `sdk/pack.sh` and use `sdk/feed/` as the
  package source.
- Run `sdk/test/run.sh http_server authentication` to build and run the examples. The
  fixtures under `sdk/test/fixtures/` are `httpserver`, `httpserverfs`, `sse`, `websocket`,
  `authentication` and `authenticationfs`.
