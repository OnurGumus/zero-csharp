---
title: Set limits for the HTTP server
index: 7
---

# Set limits for the HTTP server

The [HTTP server](serve-http.html) starts with small limits: it works on four requests at once and
accepts at most 1 MiB in a request. This page shows how to change them, what they cost, and which
requests the server refuses by itself.

## Settings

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

## How many requests at once?

All handlers run on one thread. When one waits, for example for its client or a database, another
one runs:

```text
 one thread        time ->
 request 1    read   handler   send   ... waits for the client ...
 request 2                            read   handler   send
```

This works because the server gives each connection a *worker*. A worker is a
[fiber](../../concepts/glossary.html#fiber), a small thread that the program switches itself.

`MaxConcurrentRequests` limits how many requests are between "read" and "sent" at the same time.
More clients than that have to wait. Raise it if your handlers wait a lot, or if clients keep long
connections open: **every open [event stream](send-server-sent-events.html) and
[WebSocket](use-websockets.html) counts as a request until it ends.** If such connections use up the whole
limit, no other request gets through. So set it higher than the number of long connections you expect.

A higher number doesn't make calculations faster, because there is still only one thread.

Each worker has its own memory and uses a file descriptor, the number the system gives to an open
connection. The server starts with one worker and adds more only when it needs them. It keeps them
until it stops. So choose a number for which the machine has enough memory, and check the system's
limit on open files (`ulimit -n` on Linux and macOS).

## Connections that stay open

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

## Requests the server refuses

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

## End work when a client disconnects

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

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects. The [contract
proofs](../errors/library-proofs.html#prove-the-optional-libraries-size-checks) cover the
server's decimal bounds, body boundaries, chunk sizes and remaining read time.
