---
title: Optional libraries
index: 6
---

# Optional libraries

A program that creates a ZIP, keeps a value between requests, fetches a web page or queries
a database needs code that most programs don't. That code doesn't come with the SDK: each of
these features is a separate NuGet package, a [zero03](../../concepts/glossary.html#zero03)
library you add to the project when you need it.

This page lists the packages and teaches three of them: compression, caching and HTTP. The
others have pages of their own, linked from the table.

## Add a package

Add a `PackageReference` to your C# or F# project. Use the same NuGet source and version as
the SDK; `$(ZeroSdkVersion)` is the SDK's version. Compression, caching and HTTP need SDK
0.23.0 or later.

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.Compression" Version="$(ZeroSdkVersion)" />
  <PackageReference Include="ZeroCSharp.MemoryCache" Version="$(ZeroSdkVersion)" />
  <PackageReference Include="ZeroCSharp.Http" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

The packages use .NET's namespaces and class names, so the code is the code you would write
for .NET. The condition on the `ItemGroup` matters only if the project is also
[built as a .NET program](../platforms/build-for-dotnet.html). On .NET, use the platform's
compression and HTTP types and reference `Microsoft.Extensions.Caching.Memory` for the cache.

## The packages

| Package | What it is for | Version note | Taught in |
|---|---|---|---|
| `ZeroCSharp.Compression` | DEFLATE, gzip, zlib and classic ZIP (`System.IO.Compression`) | SDK 0.23.0 or later | [below](#compression-and-zip-files) |
| `ZeroCSharp.MemoryCache` | an in-process cache with expiration and size limits (`Microsoft.Extensions.Caching.Memory`) | SDK 0.23.0 or later | [below](#cache-values) |
| `ZeroCSharp.Http` | `HttpClient`, a server-sent events reader, `ClientWebSocket` | SDK 0.23.0 or later, with the cookie jar, events reader and WebSocket client from 0.26.0 | [below](#http-and-https) |
| `ZeroCSharp.HttpServer` | an HTTP server in the style of ASP.NET Core Minimal APIs | SDK 0.24.0 or later, with cookies and middleware from 0.26.0 | [Serve an HTTP API](../network/serve-http.html) |
| `ZeroCSharp.Authentication` | cookie sessions, bearer token validation callbacks and route policies | SDK 0.26.0 or later | [Protect a route](../network/serve-http.html#protect-a-route) |
| `ZeroCSharp.Pipelines` | a subset of `System.IO.Pipelines`; both HTTP packages bring it in | the server package brings it in from SDK 0.25.0 | [Stream an upload and response](../network/serve-http.html#stream-an-upload-and-response) |
| `ZeroCSharp.Data.Sqlite` | SQLite through ADO.NET (`Microsoft.Data.Sqlite`) | SDK 0.25.0 or later | [SQLite and PostgreSQL](databases.html) |
| `ZeroCSharp.Data.PostgreSql` | PostgreSQL through ADO.NET (`Npgsql`) | SDK 0.25.0 or later | [SQLite and PostgreSQL](databases.html) |
| `ZeroCSharp.Data` | the common `System.Data` types; each database package brings it in | SDK 0.25.0 or later | [SQLite and PostgreSQL](databases.html) |
| `ZeroCSharp.Configuration` | settings from JSON, environment variables and arguments (`Microsoft.Extensions.Configuration`) | SDK 0.26.0 or later | [Layer application settings](configuration.html) |
| `ZeroCSharp.Logging` | structured logs as JSON Lines | SDK 0.26.0 or later | [Write structured logs](structured-logging.html) |
| `ZeroCSharp.Script` | ZeroScript, rules that run with a fuel budget and explicit permissions | same version as the SDK | [Run rules with ZeroScript](run-zeroscript.html) |
| `ZeroCSharp.SDL3` | SDL 3: a window, 2D drawing, keyboard and mouse | | [Make a game window](../platforms/make-a-game-window.html) |
| `ZeroCSharp.Stories260K` | a small language model and its tokenizer, compiled into the program | | [Run a language model](../speed/run-a-language-model.html) |

Some things need no package at all:

- **[Zero.Reflection](use-reflection.html)** comes with SDK 0.27.0 or later.
  Enable it with the experimental `ZeroReflection` property.
- **JSON and XML serializers** and type shapes: their source generators come with the SDK.
  See [Serialize JSON](../text/serialize-json.html),
  [Serialize XML](../text/serialize-xml.html) and
  [Walk a type without reflection](walk-a-type-without-reflection.html).
- **Project templates** are a `dotnet new` package, `ZeroCSharp.Templates`
  ([Your first program](../../get-started/install-with-dotnet.html)).
- **The compatibility checker** is a .NET tool, `ZeroCSharp.Check`
  ([Check compatibility](../../from-dotnet/check-compatibility.html)).

## Compression and ZIP files

The types live in `System.IO.Compression`.

### One stream

To compress one stream, wrap a writable stream in `GZipStream`, `ZLibStream` or
`DeflateStream` and copy the input into it. Dispose the wrapper to write the final block. Pass
`leaveOpen: true` when you still need the underlying stream. To decompress, wrap a readable
stream with `CompressionMode.Decompress` and read through the end to check the trailer.

```csharp no-sample
var packed = new MemoryStream();
using (var gzip = new GZipStream(packed, CompressionMode.Compress, true))
    gzip.Write(data);
packed.Position = 0;
var decoded = new MemoryStream();
using (var gzip = new GZipStream(packed, CompressionMode.Decompress))
    gzip.CopyTo(decoded);
```

### Named files in a ZIP

This example takes an existing `item.txt`, creates a new archive, then extracts the entry to
a new file. Closing the archive writes the directory. The destination path comes from the
program, so a name inside the archive cannot redirect the write.

<!-- sample: sdk/test/fixtures/optional/Program.cs archive -->
```csharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
using (var file = ZipFile.Open("test.zip", ZipArchiveMode.Create))
    file.CreateEntryFromFile("item.txt", "item");
using (var file = ZipFile.OpenRead("test.zip"))
    file.GetEntry("item").ExtractToFile("copy.txt");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optionalfs/Program.fs archive -->
```fsharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
do
    use file = ZipFile.Open("test.zip", ZipArchiveMode.Create)
    file.CreateEntryFromFile("item.txt", "item") |> ignore
do
    use file = ZipFile.OpenRead("test.zip")
    file.GetEntry("item").ExtractToFile("copy.txt")
```

`copy.txt` ends up with the contents of `item.txt`.

Use `ZipArchive` for streams. Open each entry with `Open()` and finish writing it before
creating the next.

- Creating works on a forward-only stream. Reading needs a seekable stream such as a
  `MemoryStream` or `FileStream`.
- Limit how many decompressed bytes you accept from an untrusted input.
- Classic single-disk ZIP, UTF-8 names, stored and deflated entries work.
- Updating, encryption and ZIP64 are unsupported.

## Cache values

A server that computes the same answer for many requests can keep it for a while instead.
Import `Microsoft.Extensions.Caching.Memory`. This entry expires two minutes after its last
hit or ten minutes after insertion, whichever comes first.

<!-- sample: sdk/test/fixtures/optional/Program.cs cache -->
```csharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
using var cache = new MemoryCache(new MemoryCacheOptions());
var options = new MemoryCacheEntryOptions()
    .SetAbsoluteExpiration(TimeSpan.FromMinutes(10))
    .SetSlidingExpiration(TimeSpan.FromMinutes(2));
cache.Set("answer", 42, options);
int answer = cache.Get<int>("answer");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optionalfs/Program.fs cache -->
```fsharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
use cache = new MemoryCache(MemoryCacheOptions())
let options =
    MemoryCacheEntryOptions()
        .SetAbsoluteExpiration(TimeSpan.FromMinutes(10.0))
        .SetSlidingExpiration(TimeSpan.FromMinutes(2.0))
cache.Set("answer", 42, options) |> ignore
let answer = cache.Get<int>("answer")
```

`answer` is 42.

| To | Use |
|---|---|
| tell a cached null from a miss | `TryGetValue` |
| compute the value on a miss | `GetOrCreate`, or `GetOrCreateAsync` for a task-returning factory |
| cap the cache's size | `SizeLimit` in `MemoryCacheOptions`, and a size for every entry in the same units |
| evict entries now | `Compact`, which evicts by priority and then by least recent use |

- Concurrent misses can run more than one factory.
- The cache checks expiration on access.
- An entry that would exceed the size limit is rejected.
- There are no eviction callbacks or change tokens.

Keep keys and values alive while the cache holds them. Removing an entry drops a reference.
The [arena](../../concepts/glossary.html#arena) holding the object still owns its storage.

## HTTP and HTTPS

For incoming requests, see [Serve an HTTP API](../network/serve-http.html).

Import `System.Net.Http`. Supply an escaped absolute HTTP or HTTPS URL in `url`. `TrySend`,
which exists only here, reports a transport error as a value instead of throwing. A
successful send can still produce an HTTP error status, such as 404:

<!-- sample: sdk/test/fixtures/http/Program.cs http -->
```csharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
using var client = new HttpClient();
using var request = new HttpRequestMessage(HttpMethod.Get, url);
if (client.TrySend(request, out var reply, out string error))
{
    if (reply.IsSuccessStatusCode)
        Console.WriteLine(reply.Content.ReadAsString());
    else
        Console.WriteLine((int)reply.StatusCode);
}
else
    Console.WriteLine(error);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/optionalfs/Program.fs http -->
```fsharp no-check reason="Built by the optional_libraries SDK test with the NuGet packages"
use client = new HttpClient()
use request = new HttpRequestMessage(HttpMethod.Get, url)
match client.TrySend(request) with
| true, reply, _ when reply.IsSuccessStatusCode ->
    Console.WriteLine(reply.Content.ReadAsString())
| true, reply, _ -> Console.WriteLine(int reply.StatusCode)
| false, _, error -> Console.WriteLine(error)
```

The program prints the body, the status code, or the reason the request failed.

.NET's methods work too:

- `GetAsync`, `PostAsync`, `PutAsync`, `DeleteAsync` and `SendAsync` return a response even
  for a 404.
- `GetStringAsync` and `GetByteArrayAsync` require a successful status.
- For a POST, use `StringContent` or `ByteArrayContent`.

On Linux, macOS, Windows and Android the client uses TCP with
[TLS 1.3](../network/use-https.html) for HTTPS. On a web page it uses the browser's Fetch
([WebAssembly pages](#webassembly-pages)).

- On native targets, `HttpClient.Timeout` gives the whole request one deadline (100 seconds
  by default). This includes waiting for DNS, connecting, negotiating TLS and buffering
  the response. Pass a cancellation token to `Send` or the async methods to stop sooner.
  Cancellation and timeout close the active connection. Await the task before releasing
  its request scope.
- On a web page, an already canceled token skips Fetch. Once Fetch starts, the module
  stays suspended until the browser finishes the request or the timeout expires.
- The client accepts HTTP/1.1 responses framed by length, chunks or connection close.
- The HTTP package brings in `ZeroCSharp.Pipelines` and `ZeroCSharp.Compression`.
  The client and server share a chunk decoder that checks the framing and discards trailers.

### Decode compressed responses

A server can send a much smaller response over the network by compressing it. Native clients
leave the bytes untouched by default. To read the original data, import `System.Net` and
configure the handler before the first request.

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

The handler adds missing codings to `Accept-Encoding` and preserves any quality values you
supplied. It decodes only the last coding in `Content-Encoding`. For example, with
`br, gzip` it removes gzip and leaves `br` for the caller. With `gzip, br` it leaves the
body and both codings intact. Zero supports gzip and both zlib-wrapped and raw deflate.
`DecompressionMethods.All` enables the two supported methods.

Zero checks both bytes of the zlib header before choosing a decoder. This lets it read raw
deflate blocks whose padding resembles the first byte of a zlib header. The .NET 11 HTTP
client can reject these blocks. When both formats match the header, Zero prefers zlib.

After decoding, the client removes the compressed `Content-Length`. The buffer limit counts
decoded bytes. For large responses, read the stream in blocks and set your own limit on
the output. Read to the end to verify the checksum when present.

On a WebAssembly page, Fetch handles negotiation and decoding. Leave the setting at its
default there.

### Follow redirects

A moved endpoint can return a relative or absolute `Location`. Native clients follow up
to 50 hops under one timeout. Set `SocketsHttpHandler.MaxAutomaticRedirections` before
the first send to change the limit. Set `AllowAutoRedirect` to `false` to inspect each
response yourself. At the limit, or on an HTTPS-to-HTTP downgrade, you get the current
response with its original status and body.

A POST becomes a GET on 300, 301 or 302. A 303 switches every method except GET and
HEAD to GET. A 307 or 308 replays the original method and body. Native clients remove
`Authorization` and `Proxy-Authorization` on every redirect and drop manual cookies
when the origin changes. Disable redirects if a custom header or upload must stay
with the original server.

On web pages, [Fetch](https://fetch.spec.whatwg.org/#http-redirect-fetch) handles
301, 302, 303, 307 and 308, with a fixed limit of 20 hops. It controls which headers
travel to the next server. With redirects disabled, the browser can hide the response
and `TrySend` returns `false`.

### Keep cookies across requests

Enable cookies with `new SocketsHttpHandler { UseCookies = true }` and pass
the handler to `HttpClient`. A handler shares its cookie jar across clients.
Use a separate jar per user. The jar is disabled by default. To share it
with a WebSocket, set `socket.Options.Cookies = handler.CookieContainer`
before connecting. Browser Fetch uses the browser's cookie policy.

For a cross-site embed, set `HttpRequestMessage.TopLevelSite` or
`ClientWebSocketOptions.TopLevelSite` to the embedding site's absolute
HTTP(S) URL. Use the same site when storing and sending a
[partitioned cookie](../network/serve-http.html#cookies-and-middleware).
Omitting the site means a first-party request. The native client compares
scheme and exact host, ignoring path and port. It has no public suffix
database. Subdomains stay separate and parent-domain cookies are ignored.
It treats requests as subrequests, so only secure `SameSite=None` cookies
are eligible across sites.

### Stream a native response

For a large download, use `await client.GetStreamAsync(url)` and read into a reusable buffer.
The call checks for a successful status and returns as soon as the headers arrive. To inspect
the status or send a POST, pass `HttpCompletionOption.ResponseHeadersRead` to `GetAsync` or
`SendAsync`, then call `await response.Content.ReadAsStreamAsync()`.

Read one block at a time. Pass a cancellation token to `ReadAsync` to bound the wait for data.
Dispose the stream or response when finished.

- For streaming, the send token and client timeout stop applying after the headers.
- Reading through the end lets the client reuse a healthy connection. Canceling a pending read
  or disposing a partially read body closes the connection.
- By default, `GetAsync` and `SendAsync` buffer the entire body, including all chunks.
  `MaxResponseContentBufferSize` sets the limit, initially 16 MiB. Reading a streamed body as
  a string or byte array also uses that limit.
- Choose one way to consume the body before opening the stream.
- WebAssembly pages always buffer Fetch responses.
- Text is decoded as UTF-8.

### Reuse native connections

Keep a client alive across requests to avoid repeating TCP and TLS handshakes. Each idle
connection owns its pipe buffers and TLS state in a separate arena. The response belongs to
the caller's [object scope](../../concepts/glossary.html#object-scope). Dispose the client before releasing
the scope that owns it.

The pool matches the scheme, host and port.

- It keeps up to four idle connections across all origins, evicting the least recently used
  one.
- Concurrent requests use separate connections.
- The client discards a connection on a framing error, a close directive, an unexpected byte
  or a failed exchange. It does not automatically replay requests.

To share a pool, construct clients with the same `SocketsHttpHandler` and
`disposeHandler: false`. Keep the handler alive until all clients have finished. Disposing
the handler closes idle connections. Active requests can finish and then close their
connections.

Set `PooledConnectionIdleTimeout` and `PooledConnectionLifetime` on the handler before the
first send.

| Setting | Default | Zero |
|---|---|---|
| `PooledConnectionIdleTimeout` | one minute | disables reuse |
| `PooledConnectionLifetime` | infinite | disables reuse |

The handler checks expiry when taking and returning connections. Without further requests,
idle sockets can stay open until disposal.

## Read server-sent events

A server can push updates over one long HTTP response, a feed of server-sent events. To
consume it as each update arrives, import `System.Net.ServerSentEvents` and open a native
response stream. The `ZeroCSharp.Http` package contains the parser. On .NET 11 use the same
code with the platform types. Set `url` to the
[server's event endpoint](../network/serve-http.html).

The events reader needs SDK 0.26.0 or later.

<!-- sample: sdk/test/fixtures/sse/Program.cs sseclient -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
using var client = new HttpClient();
using var stream = await client.GetStreamAsync(url);
var parser = SseParser.Create(stream);
await foreach (var item in parser.EnumerateAsync())
    Console.WriteLine(item.EventType + " " + item.Data);
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/httpserverfs/Program.fs sseclient -->
```fsharp no-check reason="Built by the http_server SDK test with the NuGet packages"
use client = new HttpClient()
use stream = client.GetStreamAsync(url).Result
let parser = SseParser.Create(stream)
for item in parser.Enumerate() do
    Console.WriteLine(item.EventType + " " + item.Data)
```

Each blank line completes an event if it has at least one `data` field.

- The parser joins data lines with LF, ignores comments and skips an unfinished event at EOF.
- The default event type is `message`.
- A line or the joined data of one event can occupy up to 16 MiB of UTF-8.
- To decode the data directly, pass an `SseItemParser<T>` to `SseParser.Create`. Its byte
  span is valid only during the callback.

Enumerate once. For a long feed, keep the parser and enumerator in the connection scope. Open
a fresh [object scope](../../concepts/glossary.html#object-scope) around each `MoveNext` and
the work that uses `Current` so the event's strings can be released. For async reads, keep
the scope alive until `MoveNextAsync` finishes and pass a token to `EnumerateAsync` to cancel
an idle wait. Dispose the stream on exit.

Your program decides when to reconnect. Read `parser.ReconnectionInterval` for the last valid
retry delay and send a nonempty `parser.LastEventId` in the next request's `Last-Event-ID`
header. The server decides which events to replay.

## Connect to a WebSocket

A WebSocket keeps one connection open so that both sides can send messages at any time. For a
native program, use `ClientWebSocket` from `System.Net.WebSockets`. The WebSocket client
needs SDK 0.26.0 or later.

Pass an absolute escaped URL such as `ws://127.0.0.1:5080/ws` as `url` in C# or `endpoint` in
F#. This example talks to the
[echo route](../network/serve-http.html#exchange-websocket-messages). It collects at most 128
bytes before decoding the text so a UTF-8 character can span reads. Import `System.Text` for
`Encoding` in C#.

<!-- sample: sdk/test/fixtures/websocket/Program.cs wsclient -->
```csharp no-check reason="Built by the http_server SDK test with the NuGet packages"
using var socket = new ClientWebSocket();
socket.Options.AddSubProtocol("echo.v2");
socket.Options.AddSubProtocol("echo.v1");
await socket.ConnectAsync(url);
if (socket.SubProtocol == null)
    throw new Exception("No echo protocol selected.");
byte[] message = Encoding.UTF8.GetBytes("hello");
await socket.SendAsync(message, WebSocketMessageType.Text, true);
var buffer = new byte[128];
int used = 0;
while (true)
{
    var part = await socket.ReceiveAsync(buffer.AsMemory(used));
    if (part.MessageType != WebSocketMessageType.Text)
        throw new Exception("Expected a text reply.");
    used += part.Count;
    if (part.EndOfMessage) break;
    if (used == buffer.Length) throw new Exception("Reply too long.");
}
string reply = Encoding.UTF8.GetString(buffer.AsSpan(0, used));
await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye");
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/httpserverfs/Program.fs wsclient -->
```fsharp no-check reason="Built by the http_server SDK test with the NuGet packages"
use socket = new ClientWebSocket()
socket.Options.AddSubProtocol("echo.v2")
socket.Options.AddSubProtocol("echo.v1")
socket.ConnectAsync(endpoint).Wait()
if socket.SubProtocol = null then failwith "No echo protocol selected."
let message = Text.Encoding.UTF8.GetBytes("hello")
socket.SendAsync(ReadOnlyMemory<byte>(message),
                 WebSocketMessageType.Text, true).GetAwaiter().GetResult()
let buffer = Array.zeroCreate<byte> 128
let mutable used = 0
let mutable reading = true
while reading do
    let part = socket.ReceiveAsync(Memory<byte>(buffer).Slice(used)).Result
    if part.MessageType <> WebSocketMessageType.Text then
        failwith "Expected a text reply."
    used <- used + part.Count
    reading <- not part.EndOfMessage
    if reading && used = buffer.Length then failwith "Reply too long."
let reply = Text.Encoding.UTF8.GetString(buffer, 0, used)
socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye").Wait()
```

Use `wss://` for [TLS 1.3](../network/use-https.html). The client checks the certificate
chain and host name. For a .NET build use the platform client and pass a `Uri` and a
cancellation token to `ConnectAsync`.

- It supports HTTP/1.1 upgrades, text and binary messages, fragmentation and ping/pong.
- It does not follow redirects or negotiate compression.
- The client opens a dedicated connection for each WebSocket. It does not borrow an idle
  connection from `HttpClient`.

### Subprotocols

Call `Options.AddSubProtocol` in preference order before connecting. The example offers two
versions. The linked echo server selects `echo.v1`. Check `socket.SubProtocol` before sending
protocol-specific messages.

- Each name must be a single HTTP token.
- The client compares names without regard to ASCII case, including when checking for
  duplicates.
- If the server chooses nothing, the connection opens with `SubProtocol` set to `null`.
- An empty, repeated or unoffered selection fails the handshake.

### Sending, receiving and closing

- A receive may wait while a send is in progress.
- Keep each buffer alive and untouched until its operation finishes.
- Supply a cancellation token to bound the wait. Canceling an active exchange aborts the
  socket.
- If a receive reports `WebSocketMessageType.Close`, inspect `CloseStatus` and reply with
  `CloseOutputAsync`.
- Dispose the client before its allocation scope ends.
- Create a new client to reconnect.

## WebAssembly pages

`HttpClient` also works in a program that runs on a web page, a
[page module](../../concepts/glossary.html#page-module). There it sends requests with the
browser's Fetch. Set `ZeroTarget` to `wasm` and `ZeroWasmModule` to `page` in the project.
The package supplies `zero-http.js` beside the module. In a module script, load the app with
the Fetch import enabled.

```javascript
import { load } from './zero-dom.js';
import { http } from './zero-http.js';
await load('./app.wasm', { http });
```

A page also accepts a root-relative URL such as `/api/items`. Browser rules for origins,
credentials and headers apply. The timeout covers the whole Fetch.

- Use a browser with WebAssembly JavaScript Promise Integration
  ([JSPI](../../concepts/glossary.html#jspi)). Fetch pauses this module while the page remains
  responsive.
- Calls into the module run one at a time and its HTTP tasks have completed when execution
  resumes.
- A [WASI](../../concepts/glossary.html#wasi) command has no Fetch import. Compression and
  caching work in WASI, with file access limited to directories the host grants.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

- `sdk/pack.sh` puts the SDK and the libraries in `sdk/feed/`. Use that folder as a NuGet
  source to try a local build.
- The repository [proves the size checks](../errors/prove-with-contracts.html#prove-the-optional-libraries-size-checks)
  used for ZIP writes, cache entries and HTTP chunks with DotNetProve.
