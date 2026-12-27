---
title: Serve an HTTP API
index: 1
---

# Serve an HTTP API

This page shows how to write a small web server: a program that answers requests from browsers and
other programs. You will build a server that answers `/hello/Ada` with `Hello Ada`, then read
query values and JSON.

The server comes in a NuGet package, `ZeroCSharp.HttpServer`. If you know ASP.NET Core's Minimal
APIs, the code will look familiar, but it is a smaller, separate library. It runs on Linux, macOS
and Windows.

## Add the package

Start from a [Zero project](../../get-started/install-with-dotnet.html) and add this to the
`.csproj` or `.fsproj` file:

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.HttpServer" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

You need SDK 0.24.0 or later. `$(ZeroSdkVersion)` gives the package the same version as your SDK,
and the two must match. The `Condition` matters only if you also [build the project as an ordinary
.NET program](../../platforms/build-for-dotnet.html): it leaves the package out there.

<a id="map-a-route"></a>

## A first server

<div class="lang-text" data-lang="csharp">

This is the whole of `Program.cs`:

```csharp no-sample
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

using var app = WebApplication.Create();
app.MapGet("/", () => "Hello!");
app.MapGet("/hello/{name}", ctx =>
    Results.Text("Hello " + ctx.Request.RouteValues["name"]));
app.MapPost("/echo", ctx => Results.Text(ctx.Request.ReadAsString()));
app.Run(5080);
```

</div>

<div class="lang-text" data-lang="fsharp">

Open `Microsoft.AspNetCore.Builder` and `Microsoft.AspNetCore.Http`, and put this in your main
function. After it, call `app.Run(5080)`:

<!-- sample: sdk/test/fixtures/httpserverfs/Program.fs server -->
```fsharp no-check reason="Built by the http_server SDK test with the NuGet packages"
use app = WebApplication.Create()
app.MapGet("/", fun () -> "Hello!") |> ignore
app.MapGet("/hello/{name}", fun (ctx: HttpContext) ->
    Results.Text("Hello " + ctx.Request.RouteValues.["name"]))
|> ignore
```

</div>

Start it with `dotnet run`. It prints nothing and keeps running. Send it requests from a second
terminal:

```bash
curl http://127.0.0.1:5080/
curl http://127.0.0.1:5080/hello/Ada
```

```text
Hello!
Hello Ada
```

You can also open the second address in a browser. Press Ctrl-C in the first terminal to stop the
server.

What the code does:

- `WebApplication.Create()` makes the server. It doesn't accept requests yet.
- `MapGet` connects a path to a function. The path pattern is called a **route**, and the function
  that makes the answer is its **handler**. `GET` is the kind of request that a browser sends when
  you open an address.
- In `/hello/{name}`, `{name}` stands for any one part of the path. The handler reads the value from
  `RouteValues`. One route is enough for all names.
- `ctx` is an `HttpContext`. It holds the request, and also the response you are preparing.
- `app.Run(5080)` starts accepting requests on port 5080, and returns only when the server stops.
  Map all your routes before this line.

**The handlers of this page don't leak.** A native Zero program has no garbage collector, but the server frees everything
that a handler created when its answer has been sent. You need no `Temporary` and no arena in a handler. The other side of
this: you can't keep these objects for later without a copy. [Keep data between requests](#keep-data-between-requests) shows
how.

The C# version also has a `POST` route, which sends back what it gets. A `POST` request carries
data, called the **body**. `ReadAsString` returns it as text:

```bash
curl -d hello http://127.0.0.1:5080/echo
```

```text
hello
```

**Only your own computer can connect to this server.** `Run(5080)` uses the address 127.0.0.1, which
no other machine can reach. To accept requests from other machines, pass an address as well:
`app.Run(IPAddress.Any, 5080)`, with `IPAddress` from `System.Net`. The server speaks plain HTTP
without encryption. For a public site, put it behind a program that handles HTTPS (a *reverse
proxy*, such as nginx or Caddy) and forwards the requests to it.

<a id="routes"></a>

## Match paths and methods

There is a method for each kind of request: `MapGet`, `MapPost`, `MapPut`, `MapPatch` and
`MapDelete`. For any other kind, give the name yourself: `app.Map("HEAD", "/", handler)`.

These rules decide which route answers:

- `{name}` matches one part of the path, and that part can't be empty. `/hello/Ada/Lovelace` has two
  parts after `hello`, so it doesn't match `/hello/{name}`.
- A route with the exact text wins. `/hello/me` is chosen before `/hello/{name}`, whichever one you
  mapped first.
- Upper and lower case are the same, and a `/` at the end is ignored. `/HELLO/Sam/` matches.
- Escaped characters in the address are decoded for you, so `F%23` arrives as `F#`. Only `%2F`, an
  escaped `/`, stays as it is.

If no route fits, the server answers by itself:

| Request | Answer |
|---|---|
| a path that no route has | 404 |
| a path that exists, with the wrong method | 405, with an `Allow` header that lists the right ones |

## Read the query and the headers

The part of an address after `?` is the query, for example `/search?q=blue+car`. Use `TryGetValue`,
because the client may leave a value out:

```csharp no-sample
app.MapGet("/search", ctx =>
{
    if (!ctx.Request.Query.TryGetValue("q", out string text))
        return Results.BadRequest();
    return Results.Text("Searching for " + text);
});
```

```bash
curl "http://127.0.0.1:5080/search?q=blue+car"
```

```text
Searching for blue car
```

`Query["q"]` works too, and gives `null` when there is no `q`. In SDK 0.27.0 and older it throws
instead, and the client gets status 500. If a name occurs more than once, you get the last value.

**Check for `null` before you send a value back.** In SDK 0.27.0 and older, `Results.Text(null)`
ends the whole server program. Newer versions send an empty answer. `Results.Text(text ?? "")` is
safe in every version.

Read the request's headers in the same way, from `ctx.Request.Headers`. To send a header of your
own, set it on the response: `ctx.Response.Headers["X-Example"] = "yes"`. The server writes
`Content-Type`, `Content-Length` and `Connection` itself.

## Read and return JSON

<div class="lang-text" data-lang="csharp">

To read and write JSON, the server needs code that knows your class. In a Zero program this code is
written during the build. You ask for it with a class of your own, derived from
`JsonSerializerContext`:

```csharp no-sample
using System.Text.Json.Serialization;

public class Item { public int Count { get; set; } }

[JsonSerializable(typeof(Item))]
partial class AppJson : JsonSerializerContext { }
```

`AppJson.Default.Item` then describes `Item`. Pass it when you read and when you write:

</div>

<div class="lang-text" data-lang="fsharp">

This example is in C#. `Item` is a class with one property, `Count`, and `AppJson.Default.Item` is
a description of it that the build creates. For the ways to read and write JSON in F#, see
[Serialize JSON](../formats/serialize-json.html).

</div>

<!-- sample: sdk/test/fixtures/httpserver/Program.cs json -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.MapPost("/items", ctx =>
{
    Item item = ctx.Request.ReadFromJson(AppJson.Default.Item);
    item.Count++;
    return Results.Json(item, AppJson.Default.Item, statusCode: 201);
});
```

```bash
curl -d '{"Count":1}' http://127.0.0.1:5080/items
```

```text
{"Count":2}
```

The status is 201, which means that something was created. If the JSON isn't valid, `ReadFromJson`
stops the handler and the client gets status 400.
[Serialize JSON](../formats/serialize-json.html) explains the generated code.

## Choose the answer

A `MapGet` handler can return a `string`, which is sent as text. For anything else, and in all
other kinds of handler, return one of these:

| Result | What the client gets |
|---|---|
| `Results.Text(text)` | text |
| `Results.Bytes(bytes)` | bytes, as `application/octet-stream` unless you pass another type |
| `Results.Json(value, typeInfo)` | JSON, as above |
| `Results.Ok()` | status 200, without a body |
| `Results.NoContent()` | status 204, without a body |
| `Results.BadRequest()`, `Results.NotFound()` | status 400 or 404, without a body |
| `Results.StatusCode(code)` | that status, without a body |

If a handler throws, the client gets status 500 without the exception's message. The server keeps
running and answers other requests.

<a id="handlers-that-wait"></a>

## Wait inside a handler

A handler that waits for something, such as another server, can be `async`. `MapGet` and `MapPost`
accept handlers that return `Task<IResult>`:

```csharp no-sample
app.MapGet("/slow", async ctx =>
{
    await Task.Delay(200);
    return Results.Text("done");
});
```

While one handler waits at `await`, the server works on other requests. All handlers run on one
thread and take turns. So if a handler calculates for two seconds without waiting, everybody else
waits for two seconds.

In a build newer than SDK 0.27.0, you can end the wait early when the client has gone away or the
server is stopping. Pass `ctx.RequestAborted` to the call that waits, for example
`Task.Delay(5000, ctx.RequestAborted)`.

Finish all work that uses the request before you return. The next section says why.

<a id="what-a-request-may-keep"></a>

## Keep data between requests

A native Zero program has no garbage collector. The server therefore frees everything a request
created as soon as the answer is sent. This keeps its memory small, but it means that **you can't
store a request's strings or objects for later**. A static field, a list, or a background task that
still uses them would point to memory that is gone.

A counter keeps its value because numbers are copied. For text, copy the characters into a
buffer that lives as long as the server. Opening a `Temporary` scope inside a handler can't make
a request string live longer.

Suppose you want to show the first 100 names people post. Import `System.Text` and call
`MapNames(app)` in C# or `mapNames app` in F# once before starting the server.

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.cs names -->
```csharp
static void MapNames(WebApplication app)
{
    const int limit = 100, width = 64;
    var names = new StringBuilder(limit * (width + 2));
    int count = 0;

    app.MapPost("/names", ctx =>
    {
        string name = ctx.Request.ReadAsString();
        if (name.Length == 0 || name.Length > width)
            return Results.BadRequest();
        if (count >= limit) return Results.StatusCode(409);

        if (count > 0) names.Append(", ");
        names.Append(name);
        count++;
        return Results.NoContent();
    });
    app.MapGet("/names", () => count + ": " + names.ToString());
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.fs names -->
```fsharp no-check reason="the temporary_http_docs SDK test builds and runs it"
let mapNames (app: WebApplication) =
    let limit, width = 100, 64
    let names = StringBuilder(limit * (width + 2))
    let mutable count = 0

    app.MapPost("/names", fun (ctx: HttpContext) ->
        let name = ctx.Request.ReadAsString()
        if name.Length = 0 || name.Length > width then Results.BadRequest()
        elif count >= limit then Results.StatusCode(409)
        else
            if count > 0 then names.Append(", ") |> ignore
            names.Append(name) |> ignore
            count <- count + 1
            Results.NoContent())
    |> ignore
    app.MapGet("/names", fun () -> string count + ": " + names.ToString())
    |> ignore
```

Post `Ann`, `Bo` and `Cem` to `/names` and a `GET` returns `3: Ann, Bo, Cem`.
`Append` copies the characters. Each `GET` makes a new string for that response.

Here we chose a limit of 64 UTF-16 code units per name. The buffer has room for 100 names
and the separators. Empty or longer names get HTTP 400. Once the buffer holds 100 names,
another valid name gets HTTP 409. Both checks happen before the handler changes the buffer.
The server's [request body limit](#configure-the-http-server-settings) separately controls
how many bytes it accepts before the handler reads the text.

If you use a `List<string>` and call `names.Add(name)`, the list keeps a reference to the
request string. Reading it after the request ends can stop a Debug build with this message.

```text
Arena.PageProtection: memory was used after Arena.Restore, or the end of a scope, freed it
```

If you see this message in a server, look for something from a request that you stored without
copying it.

The arena in the example only grows. For data that also gets deleted, use a
[database](../packages/databases.html) or the
[memory cache](../packages/cache-values.html#use-a-cache-in-an-http-server). For string keys
and values, set `CopyStrings = true` to let the cache copy them and free its copies on eviction.

The handlers themselves, and the variables they use, must live as long as the server. This is
automatic if you create them in your main program, as in the examples.

<a id="start-and-stop-the-server"></a>

## Start and stop the server from code

`app.Run` doesn't return while the server runs. To do other work in the same program, for example in
a test, use `RunAsync`:

```csharp no-sample
Task serving = app.RunAsync(0);
Console.WriteLine($"Listening on port {app.Port}");

await Task.Delay(60_000);   // your other work

app.Stop();
await serving;              // wait for requests that aren't finished
```

Port 0 asks the system for any free port, and `app.Port` tells you which one it chose. The server is
ready as soon as `RunAsync` returns. A server that was stopped can't start again: create a new one.

Your other work must wait with `await`, as here. A call that blocks the thread also blocks the
server, because they share it.

## Limits

- The server runs on Linux, macOS and Windows. A program in a browser can send requests but can't
  be a server.
- It speaks HTTP/1.0 and HTTP/1.1, without encryption.
- Not included: automatic binding of parameters to values (you read them from `ctx.Request`).
  For dependency injection, [open a scope in each handler](../packages/dependency-injection.html#use-one-scope-for-each-request).

## Set limits for the HTTP server

The server starts with small limits: it works on four requests at once and
accepts at most 1 MiB in a request. This part shows how to change them, what they cost, and which
requests the server refuses by itself.

<a id="configure-the-http-server-settings"></a>

### Settings

Set these properties before `app.Run`. After the server has started, changing them throws:

```csharp no-sample
using var app = WebApplication.Create();
app.MaxConcurrentRequests = 100;
app.MaxRequestBodySize = 4 * 1024 * 1024;   // 4 MiB
```

| Property | Default | Meaning |
|---|---|---|
| `MaxConcurrentRequests` | 4 | how many requests the server works on at once, from 1 to 4096 |
| `MaxIdleConnections` (newer than SDK 0.27.0) | 16 | how many connections may stay open between requests, from 0 to 4096 |
| `MaxRequestBodySize` | 1 MiB | the largest request body in bytes, from 0 to 16 MiB |
| `IoTimeoutMilliseconds` | 15000 | how long a client may take to send its headers and body, both together. Each write of the answer has the same time |
| `StreamRequestBodies` | false | whether to call handlers [before the body has arrived](stream-http-bodies.html#read-an-upload-in-pieces) |

### How many requests at once?

All handlers run on one thread. When one waits, for example for its client or a database, another
one runs:

```text
 one thread        time ->
 request 1    read   handler   send   ... waits for the client ...
 request 2                            read   handler   send
```

This works because the server gives each connection a *worker*. A worker is a
[fiber](../../reference/glossary.html#fiber), a small thread that the program switches itself.

`MaxConcurrentRequests` limits how many requests are between "read" and "sent" at the same time.
More clients than that have to wait. Raise it if your handlers wait a lot, or if clients keep long
connections open: **every open [event stream](stream-http-bodies.html#send-server-sent-events) and
[WebSocket](use-websockets.html#use-websockets) counts as a request until it ends.** If such connections use up the whole
limit, no other request gets through. So set it higher than the number of long connections you expect.

A higher number doesn't make calculations faster, because there is still only one thread.

Each worker has its own memory and uses a file descriptor, the number the system gives to an open
connection. The server starts with one worker and adds more only when it needs them. It keeps them
until it stops. So choose a number for which the machine has enough memory, and check the system's
limit on open files (`ulimit -n` on Linux and macOS).

### Connections that stay open

With HTTP/1.1 a client normally keeps its connection open after an answer and uses it again for the
next request, which saves time. A client that doesn't want that sends `Connection: close`. HTTP/1.0
always closes.

In builds newer than SDK 0.27.0, such a waiting connection doesn't count as an active request. The
server keeps up to `MaxIdleConnections` of them. When there are more, it closes the one that has
waited longest. Set it to 0 to close every connection after its answer. The largest number of
workers is `MaxConcurrentRequests + MaxIdleConnections`.

In SDK 0.27.0 and earlier, a waiting connection does count. Four browsers that keep their connection
open then block a fifth one until a connection closes or its time runs out. If you use one of those
versions, set `MaxConcurrentRequests` higher.

The server closes a waiting connection without a message after `IoTimeoutMilliseconds`. The time
limit for the next request starts only when the server begins to work on it. A client may send
several requests without waiting for the answers. The server answers them in order.

### Requests the server refuses

| What happened | Status |
|---|---|
| the request isn't valid HTTP, for example with two `Host` or `Content-Length` headers, or a transfer coding other than `chunked` | 400 |
| the body for `ReadFromJson` isn't valid JSON | 400 |
| no route has this path | 404 |
| the path exists, but not for this method | 405 |
| the headers and body took longer than `IoTimeoutMilliseconds` | 408 |
| the body is larger than `MaxRequestBodySize` | 413 |
| the request has an `Expect` header, which `curl` adds to large uploads ([how to avoid it](stream-http-bodies.html#allow-large-uploads)) | 417 |
| the request line and headers together are larger than 16 KiB | 431 |
| your handler threw an exception before it sent anything | 500, without the message |

A valid request:

- uses HTTP/1.0 or HTTP/1.1, and its path begins with `/`
- has at most 100 headers
- has exactly one `Host` header if it uses HTTP/1.1. The host is an ASCII name or an IPv6 address in
  brackets, and can have a port from 0 to 65535
- says how long its body is, with `Content-Length` or, in HTTP/1.1, `Transfer-Encoding: chunked`

Other headers may occur more than once, which happens when a proxy adds its own. As in ASP.NET Core,
you get one value with commas between the parts, such as `1.1.1.1,2.2.2.2` for `X-Forwarded-For`,
and `ctx.Request.Cookies` has the cookies of all `Cookie` headers. Only `Host`, `Content-Length` and
`Transfer-Encoding` must not be repeated, because another server could understand such a request
differently.

**Don't trust the first address in `X-Forwarded-For`.** The client can send that header itself, and your
proxy adds the real address after it. Only the parts that your own proxies added, at the end, are
reliable.

SDK 0.27.0 and earlier refuse every repeated header except `Sec-WebSocket-Protocol` with 400.

<a id="when-a-client-disconnects"></a>

### End work when a client disconnects

This needs a build newer than SDK 0.27.0. `ctx.RequestAborted` is a `CancellationToken` that is
canceled when the client disconnects or you call `app.Stop()`. Pass it to the calls in your handler
that wait:

```csharp no-sample
app.MapGet("/slow", async ctx =>
{
    await Task.Delay(5000, ctx.RequestAborted);
    return Results.Text("done");
});
```

Nothing is stopped by force. A handler that doesn't use the token runs to its end. Middleware and
the handler get the same token, and all work that uses it must be finished before the handler
returns.

To notice that a client has gone, the server has to read from the connection. It saves up to 16 KiB
that it reads this way, for the next request. If more arrives, or if part of an upload is still
unread, the server may notice the disconnect only after that data has been read. After a request has
become a WebSocket, the token is canceled when the WebSocket is cut.

<a id="cookies-and-middleware"></a>
<a id="protect-a-route"></a>
<a id="stream-an-upload-and-response"></a>
<a id="stream-server-sent-events"></a>
<a id="exchange-websocket-messages"></a>
<a id="many-requests-at-once"></a>

## See also

To send requests from a Zero program, use
[`HttpClient`](use-httpclient.html).

- [Use cookies and middleware](protect-routes.html#use-cookies-and-middleware): remember something in the browser,
  and run code around every request.
- [Protect routes](protect-routes.html#sign-users-in-and-protect-routes): sign users in and check what they may do.
- [Send server-sent events](stream-http-bodies.html#send-server-sent-events): push updates to a browser.
- [Use WebSockets](use-websockets.html#use-websockets): exchange messages in both directions.
- [Stream uploads and responses](stream-http-bodies.html#stream-uploads-and-responses): handle data that is too large to hold in
  memory.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- To use the server packages from a checkout, run `sdk/pack.sh` and use `sdk/feed/` as the
  package source.
- Run `sdk/test/run.sh http_server authentication` to build and run the examples. The
  fixtures under `sdk/test/fixtures/` are `httpserver`, `httpserverfs`, `sse`, `websocket`,
  `authentication` and `authenticationfs`.

The [contract
proofs](../../errors/prove/library-proofs.html#prove-the-optional-libraries-size-checks) cover the
server's decimal bounds, body boundaries, chunk sizes and remaining read time.
