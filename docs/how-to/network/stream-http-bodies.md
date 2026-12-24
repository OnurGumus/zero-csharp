---
title: Stream uploads and responses
index: 6
---

# Stream uploads and responses

By default the [HTTP server](serve-http.html) reads a whole request into memory before it calls your
handler, and sends your answer when the handler returns. That is simple, and right for most
requests. For a large file, or for an answer that takes a while to produce, you can work through the
data a piece at a time. This is called *streaming*.

You need `ZeroCSharp.HttpServer` 0.25.0 or later.

## Send an answer in pieces

Write to the response before you return. This route sends three lines with a pause between them:

```csharp no-sample
app.MapGet("/lines", async ctx =>
{
    ctx.Response.ContentType = "text/plain; charset=utf-8";
    for (int i = 1; i <= 3; i++)
    {
        await ctx.Response.WriteAsync($"line {i}\n");
        await Task.Delay(300);
    }
    return Results.Ok();
});
```

```bash
curl -N http://127.0.0.1:5080/lines
```

```text
line 1
line 2
line 3
```

Each line arrives as soon as it is written. (`WriteAsync` needs version 0.26.0. For bytes, use
`ctx.Response.BodyWriter`, as in the last example on this page.)

The server frees what a handler created when the answer is complete, so this route doesn't leak. During the answer, the texts
of all lines stay in memory. For an answer with millions of lines, write bytes to `BodyWriter`, which uses the same buffer
again.

The first `WriteAsync` sends the status and the headers. So set `StatusCode`, `ContentType`, other
headers and cookies before it. After that they can't change, and the result you return has no
effect: `Results.Ok()` only ends the handler. `ctx.Response.HasStarted` tells you whether the
headers have been sent.

If the handler throws after the first write, it is too late to send status 500. The server closes
the connection instead, and the client sees an incomplete answer.

To push updates to a web page, [server-sent events](send-server-sent-events.html) are easier.

<a id="read-an-upload-in-pieces"></a>

## Read an upload in pieces

Turn on `StreamRequestBodies` before the server starts. The server then calls your handlers as soon
as it has the headers. This setting applies to every route. This one counts the bytes of an upload
without keeping them:

```csharp no-sample
app.StreamRequestBodies = true;
app.MapPost("/size", async ctx =>
{
    var input = ctx.Request.BodyReader;
    long total = 0;
    while (true)
    {
        var read = await input.ReadAsync();
        total += read.Buffer.Length;
        input.AdvanceTo(read.Buffer.End);
        if (read.IsCompleted) break;
    }
    return Results.Text($"{total} bytes");
});
```

```bash
curl --data-binary @photo.jpg http://127.0.0.1:5080/size
```

`ReadAsync` waits for the next piece and returns it in `read.Buffer`. `AdvanceTo` says that you are
finished with it, so that the server can use the same memory for the next piece. Don't use the old
buffer, or any part of it, after that call. `IsCompleted` is `true` when the whole upload has
arrived.

**An upload can fail in the middle.** The client may disconnect, send too much, or be too slow. The
error then appears at `ReadAsync`, while your handler runs. So don't make a change permanent until
you have read everything. Write a file under a temporary name, for example, and rename it at the
end.

`ReadAsString` and `ReadFromJson` still work with this setting. They read the whole body into
memory. Choose one way for each request: `BodyReader`, or `Body` (a normal
[stream](../system/use-streams.html)), or the helpers. After you have used `BodyReader`, the helpers
throw.

`ctx.Request.ContentLength` is the size that the client announced, or `null` if it announced none.

### Allow large uploads

Streaming doesn't raise the limit on the size of a request. It is 1 MiB, and you can set it as high
as 16 MiB with [`MaxRequestBodySize`](configure-the-http-server.html#settings). A larger upload gets
status 413. The time limit counts for the whole upload too: headers and body must arrive within
`IoTimeoutMilliseconds`, 15 seconds unless you change it.

If a large upload with `curl` gets status **417**, the reason is a header that `curl` adds to large
uploads, `Expect: 100-continue`. The server doesn't support it. Tell `curl` to leave it out:

```bash
curl -H "Expect:" --data-binary @photo.jpg http://127.0.0.1:5080/size
```

<a id="read-and-write-at-the-same-time"></a>

## Send an upload back while it arrives

This route reads and writes in one loop. It needs `using System.Buffers;` for the `Write` method:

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

`Write` puts the bytes into the response's buffer, and `FlushAsync` sends them. The server sends
what is left when the handler returns.

`BodyReader` and `BodyWriter` are the `PipeReader` and `PipeWriter` classes that you may know from
.NET's `System.IO.Pipelines`. The server package brings in `ZeroCSharp.Pipelines`, which has them.

## Details of the protocol

You need these only if you write a client yourself or look at the traffic.

**Uploads.** An upload has either a `Content-Length` or, in HTTP/1.1, `Transfer-Encoding: chunked`.
In the second form the client sends blocks, each with its size in front. One `ReadAsync` can return
part of a block. The server checks the size of each block against the limit as your handler reads.
It reads and ignores the fields that may follow the last block. One size line can have 8 KiB, and
the extensions and trailing fields together 64 KiB.

**Answers.** If the connection stays open after the answer, the server sends a streamed answer as
chunked blocks, and marks the end only after your handler has succeeded. Otherwise the end of the
connection is the end of the answer.

**Unread data.** If your handler returns before it has read the whole upload, the server closes the
connection after the answer.
