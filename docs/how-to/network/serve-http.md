---
title: Serve an HTTP API
index: 4
---

# Serve an HTTP API

To give a native C# or F# program a local HTTP endpoint, add
`ZeroCSharp.HttpServer`. It uses the routing style of ASP.NET Core Minimal
APIs with [TCP sockets](use-the-network.html) and a small pool of fibers.
You can host it on Linux, macOS and Windows. A browser WebAssembly program
can [send requests](../libraries/optional-libraries.html#http-and-https)
but cannot listen for TCP connections.

Use matching SDK and server versions starting with 0.24.0. For a checkout, run
`sdk/pack.sh` and use `sdk/feed/` as the package source. In a zero03 project,
add the following reference.

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.HttpServer" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

## Map a route

Import `Microsoft.AspNetCore.Builder` and `Microsoft.AspNetCore.Http`.
Register handlers before starting the server. Create the handler delegates
and any state they capture in storage that lives as long as the app.
The app owns its route data, adapters and listening socket.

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

Call `app.Run(5080)` after mapping the routes. The default address is IPv4
loopback. From another terminal, try the following request.

```bash
curl http://127.0.0.1:5080/hello/Ada
```

The response is `Hello Ada`. The parameter `{name}` matches a single nonempty
segment. A literal such as `/hello/me` wins over `/hello/{name}`, regardless
of registration order. Matching ignores case and a trailing slash. The server
decodes percent escapes but leaves `%2F` inside a path segment. In a query,
`+` means a space and the last value wins for repeated keys.

Use `MapGet`, `MapPost`, `MapPut`, `MapPatch` and `MapDelete`, or register a
method explicitly with `Map`. Register HEAD separately. An unmatched path
gets 404. A known path with the wrong method gets 405 and an `Allow` header.
Handlers receive an `HttpContext`. Use `Request.Headers` and `Request.Query`
to read values and `Response.Headers` to set custom headers. The server
writes the content type, length and connection headers.

## Read and return JSON

For C#, declare a class `Item` with an integer `Count` property and a partial
`AppJson` class derived from `JsonSerializerContext`. Mark `AppJson` with
`[JsonSerializable(typeof(Item))]` from `System.Text.Json.Serialization`.
Pass the generated metadata to both operations.

<!-- sample: sdk/test/fixtures/httpserver/Program.cs json -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
app.MapPost("/items", ctx =>
{
    Item item = ctx.Request.ReadFromJson(AppJson.Default.Item);
    item.Count++;
    return Results.Json(item, AppJson.Default.Item, statusCode: 201);
});
```

Posting `{"Count":1}` to `/items` returns `{"Count":2}` with status 201.
Invalid JSON gets 400. To return other data, use `Results.Text` or
`Results.Bytes`. For a response without a body use `Results.NoContent()`
or `Results.StatusCode(code)`.

## Control lifetime and resource use

`RunAsync(0)` binds an available port before returning. Read `app.Port`,
call `app.Stop()` to stop accepting requests, then await the task returned
by `RunAsync` to finish active requests. Create a new app to start again.

GET and POST handlers can return `Task<IResult>`. The workers run cooperatively
on one thread. Await all work that uses the request before returning.
Each worker releases its request scope after sending the response. Storing the
context, its strings, or a deserialized object in a field or background task
would leave a dangling reference. Copy any data you need to keep into
longer-lived storage.

Set these properties before starting the listener.

| Property | Default | Meaning |
|---|---|---|
| `MaxConcurrentRequests` | 4 | Number of workers, from 1 to 64 |
| `MaxRequestBodySize` | 1 MiB | Maximum buffered body size in bytes, from 0 to 16 MiB |
| `IoTimeoutMilliseconds` | 15000 | One deadline for headers and body together, then a timeout per response write |

The server accepts plain HTTP/1.0 and HTTP/1.1 requests with a path beginning
with `/`. It closes the connection after one response. Send a `Content-Length`
for uploads. HTTP/1.1 requires a single `Host` field with an ASCII name or
bracketed IPv6 address and an optional decimal port from 0 to 65535.
The server rejects duplicate headers, `Transfer-Encoding` and
`Expect`. The request line and up to 100 header fields must fit in 16 KiB.
An oversized body gets 413 and oversized headers get 431. The
[contract proofs](../errors/prove-with-contracts.html#prove-the-optional-libraries-size-checks)
cover decimal bounds, the first body copy and the remaining read time.

The package does not include TLS, authentication, middleware, automatic
model binding or dependency injection.
