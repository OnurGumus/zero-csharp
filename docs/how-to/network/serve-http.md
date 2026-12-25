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
.NET program](../platforms/build-for-dotnet.html): it leaves the package out there.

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
[Serialize JSON](../text/serialize-json.html).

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
[Serialize JSON](../text/serialize-json.html) explains the generated code.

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
The server's [request body limit](configure-the-http-server.html#settings) separately controls
how many bytes it accepts before the handler reads the text.

If you use a `List<string>` and call `names.Add(name)`, the list keeps a reference to the
request string. Reading it after the request ends can stop a Debug build with this message.

```text
Arena.PageProtection: memory was used after Arena.Restore, or the end of a scope, freed it
```

If you see this message in a server, look for something from a request that you stored without
copying it.

The arena in the example only grows. For data that also gets deleted, use a
[database](../libraries/databases.html) or the
[memory cache](../libraries/cache-values.html#use-a-cache-in-an-http-server). For string keys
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

<a id="cookies-and-middleware"></a>
<a id="protect-a-route"></a>
<a id="stream-an-upload-and-response"></a>
<a id="stream-server-sent-events"></a>
<a id="exchange-websocket-messages"></a>
<a id="many-requests-at-once"></a>
<a id="settings"></a>

## Where to go next

- [Use cookies and middleware](use-cookies-and-middleware.html): remember something in the browser,
  and run code around every request.
- [Protect routes](protect-routes.html): sign users in and check what they may do.
- [Send server-sent events](send-server-sent-events.html): push updates to a browser.
- [Use WebSockets](use-websockets.html): exchange messages in both directions.
- [Stream uploads and responses](stream-http-bodies.html): handle data that is too large to hold in
  memory.
- [Set limits for the HTTP server](configure-the-http-server.html): how many clients it serves,
  how large a request can be, and what it refuses.

To send requests from a Zero program, use
[`HttpClient`](use-httpclient.html).

## Limits

- The server runs on Linux, macOS and Windows. A program in a browser can send requests but can't
  be a server.
- It speaks HTTP/1.0 and HTTP/1.1, without encryption.
- Not included: automatic binding of parameters to values (you read them from `ctx.Request`).
  For dependency injection, [open a scope in each handler](../libraries/dependency-injection.html#use-one-scope-for-each-request).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- To use the server packages from a checkout, run `sdk/pack.sh` and use `sdk/feed/` as the
  package source.
- Run `sdk/test/run.sh http_server authentication` to build and run the examples. The
  fixtures under `sdk/test/fixtures/` are `httpserver`, `httpserverfs`, `sse`, `websocket`,
  `authentication` and `authenticationfs`.
