---
title: Compression, caching and HTTP
index: 6
---

# Compression, caching and HTTP

To create a ZIP, keep a value between requests or fetch a web page, add the
package you need to your C# or F# project with SDK 0.23.0 or later. Each is a separate zero03 library.
Use the same NuGet source and version as the SDK. For a local build,
`sdk/pack.sh` puts the SDK and the libraries in `sdk/feed/`.

```xml
<ItemGroup Condition="'$(ZeroTarget)' != 'dotnet'">
  <PackageReference Include="ZeroCSharp.Compression" Version="$(ZeroSdkVersion)" />
  <PackageReference Include="ZeroCSharp.MemoryCache" Version="$(ZeroSdkVersion)" />
  <PackageReference Include="ZeroCSharp.Http" Version="$(ZeroSdkVersion)" />
</ItemGroup>
```

On .NET, use the platform's compression and HTTP types and reference
`Microsoft.Extensions.Caching.Memory` for the cache. The zero packages cover
the operations below. The APIs specific to zero mode include `HttpClient.TrySend`.

The repository [proves the size checks](../errors/prove-with-contracts.html#prove-the-optional-libraries-size-checks)
used for ZIP writes, cache entries and HTTP chunks with DotNetProve.

## Compression and ZIP files

The types live in `System.IO.Compression`. For a single stream, wrap a writable
stream in `GZipStream`, `ZLibStream` or `DeflateStream` and copy the input into
it. Dispose the wrapper to write the final block. Pass `leaveOpen: true` when
you still need the underlying stream. To decompress, wrap a readable stream
with `CompressionMode.Decompress` and read through the end to check the trailer.

For named files, this example takes an existing `item.txt`, creates a new
archive, then extracts the entry to a new file. Closing the archive writes
the directory. The destination path comes from the program, so a name inside
the archive cannot redirect the write.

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

Use `ZipArchive` for streams. Open each entry with `Open()` and finish writing
it before creating the next. Creating works on a forward-only stream. Reading
needs a seekable stream such as a `MemoryStream` or `FileStream`. Limit how
many decompressed bytes you accept from an untrusted input. Classic single-disk
ZIP, UTF-8 names, stored and deflated entries work. Updating, encryption and ZIP64
are unsupported.

## Cache values

Import `Microsoft.Extensions.Caching.Memory`. This entry expires two minutes
after its last hit or ten minutes after insertion, whichever comes first.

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

Use `TryGetValue` to distinguish a cached null from a miss. `GetOrCreate`
runs the factory on a miss. Use `GetOrCreateAsync` for a task-returning factory.
Concurrent misses can run more than one factory.
The cache checks expiration on access. To cap its size, set `SizeLimit` in
`MemoryCacheOptions` and give every entry a size in the same units. An entry
that would exceed the limit is rejected. `Compact` evicts by priority and
then by least recent use. There are no eviction callbacks or change tokens.

Keep keys and values alive while the cache holds them. Removing an entry
drops a reference. The [arena](../../concepts/memory.html) holding the object
still owns its storage.

## HTTP and HTTPS

For incoming requests, see [Serve an HTTP API](../network/serve-http.html).

Import `System.Net.Http`. Supply an escaped absolute HTTP or HTTPS URL in
`url`. `GetAsync`, `PostAsync`, `PutAsync`, `DeleteAsync` and `SendAsync`
return a response even for a 404. `GetStringAsync` and `GetByteArrayAsync`
require a successful status. For a POST, use `StringContent` or `ByteArrayContent`.

Use `TrySend` to handle transport errors directly. A successful send can still
produce an HTTP error status.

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

On Linux, macOS, Windows and Android the client uses TCP with
[TLS 1.3](../network/use-https.html) for HTTPS. The timeout applies to
socket reads and writes. There is no native redirect handling or
automatic decompression. The client
accepts HTTP/1.1 responses framed by length, chunks or connection close.
The HTTP package brings in `ZeroCSharp.Pipelines`. The client and server
share a chunk decoder that checks the framing and discards trailers.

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

For a large download, use `await client.GetStreamAsync(url)` and read into
a reusable buffer. The call checks for a successful status and returns as
soon as the headers arrive. To inspect the status or send a POST, pass
`HttpCompletionOption.ResponseHeadersRead` to `GetAsync` or `SendAsync`,
then call `await response.Content.ReadAsStreamAsync()`.

Read one block at a time. Pass a cancellation token to `ReadAsync` to bound
the wait for data. The client timeout stops applying after the headers.
Dispose the stream or response when finished. Reading through the end lets
the client reuse a healthy connection. Canceling a pending read or disposing
a partially read body closes the connection.

By default, `GetAsync` and `SendAsync` buffer the entire body, including all
chunks. `MaxResponseContentBufferSize` sets the limit, initially 16 MiB.
Reading a streamed body as a string or byte array also uses that limit.
Choose one way to consume the body before opening the stream. WebAssembly
pages always buffer Fetch responses. Text is decoded as UTF-8.

### Reuse native connections

Keep a client alive across requests to avoid repeating TCP and TLS
handshakes. Each idle connection owns its pipe buffers and TLS state in
a separate arena. The response belongs to the caller's scope. Dispose
the client before releasing the scope that owns it.

The pool matches the scheme, host and port. It keeps up to four idle
connections across all origins, evicting the least recently used one.
Concurrent requests use separate connections. The client discards a
connection on a framing error, a close directive, an unexpected byte or a
failed exchange. It does not automatically replay requests.

To share a pool, construct clients with the same `SocketsHttpHandler` and
`disposeHandler: false`. Keep the handler alive until all clients have
finished. Disposing the handler closes idle connections. Active requests
can finish and then close their connections.

Set `PooledConnectionIdleTimeout` and `PooledConnectionLifetime` on the
handler before the first send. The defaults are one minute idle and an
infinite lifetime. Zero for either setting disables reuse. The handler
checks expiry when taking and returning connections. Without further
requests, idle sockets can stay open until disposal.

## Read server-sent events

To consume a live feed as each update arrives, import
`System.Net.ServerSentEvents` and open a native response stream. The
`ZeroCSharp.Http` package contains the parser. On .NET 11 use the same
code with the platform types. Set `url` to the
[server's event endpoint](../network/serve-http.html).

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
The parser joins data lines with LF, ignores comments and skips an unfinished
event at EOF. The default event type is `message`. A line or the joined data
of one event can occupy up to 16 MiB of UTF-8. To decode the data directly,
pass an `SseItemParser<T>` to `SseParser.Create`. Its byte span is valid
only during the callback.

Enumerate once. For a long feed, keep the parser and enumerator in the
connection scope. Open a fresh object scope around each `MoveNext` and the
work that uses `Current` so the event's strings can be released. For async
reads, keep the scope alive until `MoveNextAsync` finishes and pass a token
to `EnumerateAsync` to cancel an idle wait. Dispose the stream on exit.

Your program decides when to reconnect. Read `parser.ReconnectionInterval`
for the last valid retry delay and send a nonempty `parser.LastEventId` in
the next request's `Last-Event-ID` header. The server decides which events
to replay.

## Connect to a WebSocket

For a native program that sends and receives messages over one connection,
use `ClientWebSocket` from `System.Net.WebSockets`. Build `ZeroCSharp.Http`
from this checkout. The client opens a dedicated connection for each
WebSocket. It does not borrow an idle connection from `HttpClient`.

Pass an absolute escaped URL such as `ws://127.0.0.1:5080/ws` as `url`
in C# or `endpoint` in F#. This example talks to the
[echo route](../network/serve-http.html#exchange-websocket-messages).
It collects at most 128 bytes before decoding the text so a UTF-8 character
can span reads. Import `System.Text` for `Encoding` in C#.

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

Use `wss://` for [TLS 1.3](../network/use-https.html). The client checks the
certificate chain and host name. It supports HTTP/1.1 upgrades, text and
binary messages, fragmentation and ping/pong. It does not follow redirects
or negotiate compression. For a .NET build use the platform client and
pass a `Uri` and a cancellation token to `ConnectAsync`.

Call `Options.AddSubProtocol` in preference order before connecting. Each
name must be a single HTTP token. The client compares names without regard
to ASCII case, including when checking for duplicates. The example offers
two versions. The linked echo server selects `echo.v1`. Check
`socket.SubProtocol` before sending protocol-specific messages. If the
server chooses nothing, the connection opens with `SubProtocol` set to
`null`. An empty, repeated or unoffered selection fails the handshake.

A receive may wait while a send is in progress. Keep each buffer alive
and untouched until its operation finishes. Supply a cancellation token to
bound the wait. Canceling an active exchange aborts the socket. If a receive
reports `WebSocketMessageType.Close`, inspect `CloseStatus` and reply with
`CloseOutputAsync`. Dispose the client before its allocation scope ends.
Create a new client to reconnect.

## WebAssembly pages

Set `ZeroTarget` to `wasm` and `ZeroWasmModule` to `page` in the project.
The package supplies `zero-http.js` beside the module. In a module script,
load the app with the Fetch import enabled.

```javascript
import { load } from './zero-dom.js';
import { http } from './zero-http.js';
await load('./app.wasm', { http });
```

A page also accepts a root-relative URL such as `/api/items`. Browser rules for
origins, credentials and headers apply. The timeout covers the whole Fetch.
Use a browser with WebAssembly JavaScript Promise Integration (JSPI). Fetch
pauses this module while the page remains responsive. Calls into the module
run one at a time and its HTTP tasks have completed when execution resumes.
A WASI command has no Fetch import. Compression and caching work in WASI, with
file access limited to directories the host grants.
