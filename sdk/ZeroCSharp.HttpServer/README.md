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
Read headers, query parameters and route values on `ctx.Request`. Use
`Results.Text`, `Results.Bytes` or `Results.Json` to send a response.
`ReadFromJson` and `Results.Json` take source-generated `JsonTypeInfo<T>`.

Keep the supplied handler delegates and their captured state alive for the
lifetime of the application. Each request has its own object scope. Finish all work using request data
before returning. To save a value, copy it into storage that outlives the
request. Never keep a request object or its strings in a field or background task.

This is a subset of ASP.NET Core Minimal APIs for native TCP targets. It
serves plain HTTP/1.0 and HTTP/1.1 with one request per connection. It
buffers bodies, requires Content-Length for uploads and rejects duplicate
headers, transfer encodings and Expect. The request line and up to 100 fields
must fit in 16 KiB. Defaults are four cooperative workers, a 1 MiB body limit
and a 15 second deadline for the whole request (headers and body together).
Each response write has its own timeout. Configure `MaxConcurrentRequests`,
`MaxRequestBodySize` and `IoTimeoutMilliseconds` before starting. TLS,
authentication, middleware and browser WebAssembly hosting are unsupported.
