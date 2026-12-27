---
title: Change how HttpClient works
index: 6
---

# Change how HttpClient works

A web page has moved to another address, a site must remember that you signed in, or you want answers in a smaller,
compressed form. `HttpClient` has settings for these things. They are in an object called `SocketsHttpHandler`, as in
.NET. This page shows how to set them. If you haven't sent a request yet, start with
[Send HTTP requests](use-httpclient.html).

## Use a handler

The handler does the real work of the client. If you don't give one, the client makes one with the default settings. To
change a setting, make the handler yourself and pass it to the client. This program turns on cookies, and then asks the
same page twice:

```csharp no-sample
using System;
using System.Net.Http;

var handler = new SocketsHttpHandler { UseCookies = true };
using var client = new HttpClient(handler);
for (int visit = 1; visit <= 2; visit++)
    Console.WriteLine(
        await client.GetStringAsync("http://127.0.0.1:5080/visit"));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.Net.Http

let handler = new SocketsHttpHandler(UseCookies = true)
let client = new HttpClient(handler)
for _ in 1 .. 2 do
    let text = client.GetStringAsync("http://127.0.0.1:5080/visit").Result
    printfn "%s" text
client.Dispose()
```

The server in this test sets a cookie, and answers differently when it gets the cookie back:

```text
first visit
welcome back
```

**Change settings before the first request.** After that, the handler throws an `InvalidOperationException`:
`The handler has already been used.`

The settings for connections need SDK 0.25.0 or later, and cookies need 0.26.0. Redirects and compressed answers need a build
newer than 0.27.0.

### Keep the cookie and free each reply

In native Zero, each reply and its text stay in memory after you print
them. For repeated visits, keep the client and its handler outside the
loop. Call this function for each visit with the same client and URL.
It uses a synchronous request and needs a native SDK build newer than
0.27.0.

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.cs page -->
```csharp
static void ShowPage(HttpClient client, string url)
{
    using var scope = Temporary.Open();
    string page = client.GetString(url);
    Console.WriteLine(page);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.fs page -->
```fsharp no-check reason="the temporary_http_docs SDK test builds and runs it"
let showPage (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    let page = client.GetString(url)
    Console.WriteLine(page)
```

The [temporary scope](../../memory/temporary/temporary-scopes.html) frees the reply
when the function returns. The handler keeps its own copy of the cookie,
so the next call still prints `welcome back`. To keep working while you
wait, use a [temporary async handler](use-httpclient.html#with-await).

<a id="keep-cookies-across-requests"></a>

## Keep cookies

A cookie is a small text that a server gives you and that you send back with each later request. Many sites use one to
remember that you signed in. The client ignores cookies unless you set `UseCookies = true`, as above. (In .NET, cookies are on
by default.)

The cookies are kept in the handler's `CookieContainer`, in memory only. They are gone when the program ends.

- **Use a separate handler for each user.** Clients that share a handler also share its cookies. If one program works for
  several people, one of them could otherwise be signed in as another.
- It holds up to 64 cookies. When it is full, the oldest make room for new ones. For more, assign
  `new CookieContainer(200)` from `System.Net` to `handler.CookieContainer`. The largest number is 1024.
- If you add a `Cookie` header to a request yourself, that header is sent, and not the stored cookies.
- To send the same cookies with a [WebSocket](use-websockets.html#connect-to-a-websocket), set
  `socket.Options.Cookies = handler.CookieContainer` before you connect.

The client is stricter than a browser. A cookie that is set for a parent domain, such as `example.com`, from
`shop.example.com`, is ignored. Each host has its own cookies.

### Cookies for a page inside another site

This is a rare case. A browser can show a page of one site inside a page of another, for example a chat window in a shop.
The site in the address bar is then called the top-level site. If your program plays the part of such an inner page, set
`request.TopLevelSite = "https://store.example"` on each `HttpRequestMessage`. On a WebSocket, set
`socket.Options.TopLevelSite`.

- If you don't set it, the request counts as one from the site itself.
- Across sites, only cookies with `SameSite=None` and `Secure` are sent.
- For a [partitioned cookie](protect-routes.html#use-cookies-and-middleware), use the same top-level site when you receive it
  and when you send it.
- Two sites are the same if the scheme (`http` or `https`) and the exact host are equal. The port and the path don't
  matter.

## Follow redirects

A server can answer "this page is now at another address", with a status such as 301 or 302 and the new address in the
`Location` header. This is called a redirect.

**In SDK 0.27.0 and earlier, the client doesn't follow redirects.** You get the answer with the status 302, and
`GetStringAsync` throws, because 302 isn't a success. Read the new address and send the next request yourself:

```csharp no-sample
using var reply = await client.GetAsync("http://127.0.0.1:5080/moved");
Console.WriteLine((int)reply.StatusCode);
if (reply.Headers.TryGetValues("Location", out var values))
    foreach (string value in values)
        Console.WriteLine(value);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let ask (client: HttpClient) = task {
    use! (reply: HttpResponseMessage) =
        client.GetAsync("http://127.0.0.1:5080/moved")
    printfn "%d" (int reply.StatusCode)
    match reply.Headers.TryGetValues("Location") with
    | true, values -> for value in values do printfn "%s" value
    | false, _ -> ()
}
```

```text
302
/hello/Ada
```

The new address can be relative. In this example `/hello/Ada` belongs to
the same server as `/moved`.

**Builds newer than SDK 0.27.0 follow redirects by themselves**, as .NET does. There you can choose:

| Setting of the handler | Meaning | Default |
|---|---|---|
| `AllowAutoRedirect` | `false` gives you the 302 answer, as in 0.27.0 | `true` |
| `MaxAutomaticRedirections` | how many redirects in a row are followed | 50 |

When the client follows a redirect, these rules apply:

- If the limit is reached, or if an `https://` address sends you to an `http://` address, the client stops. You get the
  redirect answer itself.
- A POST becomes a GET after the status 300, 301 or 302. After a 303, every method except GET and HEAD becomes a GET.
  After a 307 or 308, the same method and the same content are sent again.
- The `Authorization` header is removed. A `Cookie` header that you wrote yourself is removed when the new address is on
  another server.
- **All your other headers are sent to the new address too**, and so is the content after a 307 or 308. If a header holds
  a secret, such as an API key, set `AllowAutoRedirect = false` and look at the new address first.

<a id="read-the-location-header"></a>

### Read the Location header on each request

To inspect many redirects in native Zero, make one client with
`AllowAutoRedirect = false`. Otherwise the client normally follows
the redirect before you can read the 302 reply. A build newer than
SDK 0.27.0 can free the reply and its headers after each call.

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.cs location -->
```csharp
static void ShowLocation(HttpClient client, string url)
{
    using var scope = Temporary.Open();
    using var reply = client.Get(url);
    Console.WriteLine((int)reply.StatusCode);
    if (reply.Headers.TryGetValues("Location", out var values))
        foreach (string value in values)
            Console.WriteLine(value);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryhttpdocs/Program.fs location -->
```fsharp no-check reason="the temporary_http_docs SDK test builds and runs it"
let showLocation (client: HttpClient) (url: string) =
    use scope = Temporary.Open()
    use reply = client.Get(url)
    Console.WriteLine(int reply.StatusCode)
    match reply.Headers.TryGetValues("Location") with
    | true, values -> for value in values do Console.WriteLine(value)
    | false, _ -> ()
```

Pass the client and the address of `/moved` to this function. It prints
`302` and `/hello/Ada`. For a reply without a `Location` header it prints
only the status code. The synchronous `Get` reads the whole body. Keep
the loop inside the scope so the list of values and each string are
still available when you print them.

## Ask for compressed answers

Text such as HTML or JSON becomes much smaller when a server compresses it, so it arrives faster. **This needs a build
newer than SDK 0.27.0.** Turn it on with `AutomaticDecompression`, and import `System.Net`:

<!-- sample: sdk/test/fixtures/http/Decompression.cs decompression -->
```csharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
using var client = new HttpClient(new SocketsHttpHandler
{
    AutomaticDecompression =
        DecompressionMethods.GZip | DecompressionMethods.Deflate
});
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optionalfs/Program.fs decompression -->
```fsharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
let handler = new SocketsHttpHandler()
handler.AutomaticDecompression <-
    DecompressionMethods.GZip ||| DecompressionMethods.Deflate
use http = new HttpClient(handler)
```

The client then tells the server that it understands `gzip` and `deflate`. If the answer is compressed, the client unpacks
it. The rest of your code stays the same. `DecompressionMethods.All` means these two. Brotli isn't supported.

- By default nothing is unpacked. If you ask for gzip with a header of your own, you get the compressed bytes.
- `MaxResponseContentBufferSize` counts the bytes after unpacking. A small answer can become very large, so also set a limit of
  your own when you [read an answer in pieces](download-large-files.html).
- The `Content-Length` header is removed from an answer that was unpacked, because it was the compressed length.
- If a server used several methods one after the other, only the last one is undone, and only if you turned it on. The
  `Content-Encoding` header then names what is left.
- If your request already has an `Accept-Encoding` header, the client keeps your values and adds only what is missing.

In SDK 0.27.0 you can do it by hand. Add the header `Accept-Encoding: gzip` to the request, look at the `Content-Encoding`
of the answer, and unpack the bytes [with a `GZipStream`](../packages/compress-data.html#compress-data-in-memory).

<a id="reuse-native-connections"></a>

## Control the connections

Connecting to a server takes time, above all with `https://`. So the client keeps a connection open after a request and uses it
again for the next request to the same server. This works by itself, as long as you keep the client.

It keeps at most four unused connections, for all servers together. A connection that waits for more than a minute isn't used
again. You can change the times:

| Setting of the handler | Meaning | Default |
|---|---|---|
| `PooledConnectionIdleTimeout` | how long an unused connection may wait for the next request | one minute |
| `PooledConnectionLifetime` | how old a connection may get, even if it is used often | no limit |

Zero for either of them means that each request gets a new connection.

The client looks at these times only when it needs or returns a connection. If you send no more requests, an unused connection
can stay open until you dispose the client.

### Share connections between clients

Two clients can use the same handler, for example if each has its own `DefaultRequestHeaders`. Pass
`disposeHandler: false`, so that disposing one client doesn't close the connections of the other:

```csharp no-sample
var shared = new SocketsHttpHandler
{
    PooledConnectionIdleTimeout = TimeSpan.FromSeconds(10),
    PooledConnectionLifetime = TimeSpan.FromMinutes(5)
};
using (var first = new HttpClient(shared, disposeHandler: false))
using (var second = new HttpClient(shared, disposeHandler: false))
{
    Console.WriteLine(
        await first.GetStringAsync("http://127.0.0.1:5080/hello/Ada"));
    Console.WriteLine(
        await second.GetStringAsync("http://127.0.0.1:5080/hello/Bo"));
}
shared.Dispose();
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let shared =
    new SocketsHttpHandler(
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(10.0),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5.0))
let first = new HttpClient(shared, disposeHandler = false)
let second = new HttpClient(shared, disposeHandler = false)
printfn "%s"
    (first.GetStringAsync("http://127.0.0.1:5080/hello/Ada").Result)
printfn "%s"
    (second.GetStringAsync("http://127.0.0.1:5080/hello/Bo").Result)
first.Dispose()
second.Dispose()
shared.Dispose()
```

Dispose the handler last, when no client needs it any more. Requests that are still running then finish first.

Requests that run at the same time each use a connection of their own. A connection isn't used again after a failed request or a
damaged answer, and the client never repeats a failed request by itself.

## Where these settings work

On Linux, macOS, Windows and Android. On a web page the browser decides about cookies, compression and connections. See
[Use HttpClient on a web page](../../platforms/web/use-httpclient-on-a-web-page.html).

In a program [built for .NET](../../platforms/build-for-dotnet.html), .NET's own handler is used. It has the same settings except
`TopLevelSite`, and its defaults differ: cookies are on.

## How it works

Each open connection has a block of memory of its own, an [arena](../../reference/glossary.html#arena), for its buffers and the
keys of its encryption. When the connection closes, the whole block is freed. The answers belong to your program and not to the
connection, so [you can free them](use-httpclient.html#requests-that-you-repeat) after each request while the connection stays
open.

## In the zero-csharp repository

This section is for people working on zero-csharp itself. The code is in `sdk/ZeroCSharp.Http/SocketsHttpHandler.cs`,
`Redirects.cs`, `Decompression.cs` and `CookieContainer.cs`. `sdk/test/run.sh optional_libraries` tests it.
`sdk/test/run.sh temporary_http_docs` checks repeated visits and redirects in C# and F#. The client accepts
raw deflate data whose first byte looks like the header of zlib, which .NET 11's client can reject.
