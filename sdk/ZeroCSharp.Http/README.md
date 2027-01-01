# ZeroCSharp.Http

Make HTTP and HTTPS requests from a zero03 program. Reference the package
matching ZeroCSharp.Sdk and import `System.Net.Http`. On .NET use the built-in
HttpClient.

    using var client = new HttpClient();
    using var response = await client.GetAsync("https://example.org/");
    if (response.IsSuccessStatusCode)
        Console.WriteLine(await response.Content.ReadAsStringAsync());

Set `BaseAddress` to an absolute URI before the first send. A trailing slash
keeps the last directory when resolving a relative request. HTTP requests,
cookies and WebSocket connections also accept `Uri` values. After sending,
`HttpRequestMessage.RequestUri` contains the resolved URI. Pages can still
send a rooted path to Fetch without a base.

A relative request inherits the numeric IPv6 scope of its base, including
when it changes only the query or fragment. Use `DnsSafeHost` to see the
scope. The public `AbsoluteUri` omits it.

Use `PostAsync` with `StringContent` or `ByteArrayContent`, or build an
`HttpRequestMessage` and call `SendAsync`. A 404 is a response. Use
`EnsureSuccessStatusCode` or `GetStringAsync` to fail on non-2xx status.
Use `TrySend(request, out var response, out string error)` to handle a
transport failure directly, especially on WebAssembly.

Native programs use HTTP/1.1 on TCP with SslStream for HTTPS. The package
brings in `ZeroCSharp.Pipelines` to write requests and parse replies,
including chunked responses. For buffered responses the limit applies to
the combined payload of all chunks. The client discards trailers.

## Automatic decompression

Native clients return the original bytes by default. To request and decode
compressed responses, import `System.Net` and configure the handler before
its first request.

    using var client = new HttpClient(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    });

The handler adds missing codings to `Accept-Encoding` and respects existing
quality values. It decodes the outermost coding when enabled, removes that
coding and clears `Content-Length`. `DecompressionMethods.All` enables gzip
and deflate (zlib or raw) through the included `ZeroCSharp.Compression`
package. Other codings remain untouched.

`MaxResponseContentBufferSize` counts decoded bytes. Streams decode as you
read. Limit the output yourself and read to the end to check the checksum.
On WebAssembly pages Fetch controls decoding. Leave the setting at `None` there.

## Redirects

The native client follows up to 50 redirects by default. Set
`SocketsHttpHandler.MaxAutomaticRedirections` to a positive limit or
`AllowAutoRedirect` to `false` before the first send. A missing, invalid
or repeated `Location`, an HTTPS-to-HTTP downgrade, or reaching the
limit returns the current response. Relative locations resolve against
the previous hop. As in .NET, a `%` without two hexadecimal digits after it
is sent as `%25`. An escaped slash such as `%2F` stays escaped. The original
request stays unchanged.

For 300, 301 and 302 a POST becomes a GET. For 303 every method except
GET and HEAD becomes a GET. A 307 or 308 preserves the method and body.
Only the final response uses the buffer limit or supplies a stream.
A hop with an unread body closes its connection.

The client drops `Authorization` and `Proxy-Authorization` on a redirect
and stops forwarding a manual `Cookie` when the origin changes. The jar
processes cookies per hop using the initiating site. Other custom headers
and replayable bodies may travel to another origin. Disable redirects
when you need to inspect the destination before sending them.

On a WebAssembly page, [Fetch](https://fetch.spec.whatwg.org/#http-redirect-fetch)
handles 301, 302, 303, 307 and 308 with its own header rules and a fixed
limit of 20 hops. Disabling redirects uses manual mode. A browser can
hide the redirect response, in which case `TrySend` returns `false`.

## Deadlines and cancellation

Pass a cancellation token to `Send`, `SendAsync` or the async convenience methods.
On native targets, `Timeout` (100 seconds by default) covers the entire redirect chain,
including the DNS wait, TCP connection, TLS handshake and buffered response.
Cancellation or timeout ends that exchange and closes its socket. With
`ResponseHeadersRead` or `GetStreamAsync` the send ends at the headers.
Pass a token to each `ReadAsync` to cancel subsequent body reads.
If you pass the response content to another request, the new request's
token and deadline also cover buffering that content. Canceling a pending
read closes the source connection.

On a WebAssembly page, an already canceled token skips Fetch. While Fetch
has suspended the module, only the browser timeout can interrupt the request.

Checked temporary scopes support buffered `Get`, `GetString` and
`GetByteArray`. Keep the client outside the scope. Read the status or
body length inside it. In a `Temporary.AsyncHandler`, use a static
read-only client and directly await the corresponding async call
(`let!` in F#). The checker rejects detached requests and streaming
overloads. The client owns pooled connections across rounds.

Reuse a client for requests to the same server. Its handler retains up to
four idle connections across all origins. Each connection owns its buffers
and TLS state, so individual request scopes can end between sends. Dispose
the client when finished to release idle connections.

To share a pool, pass the same `SocketsHttpHandler` to each client with
`disposeHandler: false` and dispose the handler after the clients. Set
`PooledConnectionIdleTimeout` (default one minute) and
`PooledConnectionLifetime` (default infinite) before the first send.
Zero disables reuse. Expiry is checked on pool access. A failed exchange
is never replayed automatically.

For a WebAssembly page, set ZeroTarget to wasm and ZeroWasmModule to page.
The package copies zero-http.js beside the module. In the page script use

    import { load } from './zero-dom.js';
    import { http } from './zero-http.js';
    await load('./app.wasm', { http });

The browser needs WebAssembly JavaScript Promise Integration (JSPI).
Fetch suspends the module while the page stays responsive. Requests run
one at a time. Browser origin, CORS, credential and header rules apply.
The timeout covers Fetch, including reading the response. A plain WASI
command has no Fetch host.

Supply an escaped absolute HTTP(S) URL or, on a page, a root-relative path.
The limit for a buffered body defaults to 16 MiB and is configurable
through `MaxResponseContentBufferSize`. Text is decoded as UTF-8.
Browser Fetch always buffers the response.

## Native cookies

    var jar = new System.Net.CookieContainer();
    using var client = new HttpClient(new SocketsHttpHandler { CookieContainer = jar });
    using var request = new HttpRequestMessage(HttpMethod.Get, "https://widget.example/");
    request.TopLevelSite = "https://store.example";
    using var reply = await client.SendAsync(request);

Assigning a jar or setting `UseCookies = true` enables cookies. They are
off by default. A manually supplied Cookie field overrides automatic
sending. Keep a separate container per user and keep it alive for the
lifetime of the handler. WebSockets can share the jar through
`ClientWebSocketOptions.Cookies` and `TopLevelSite`. Browser Fetch manages
its own cookies.

The jar reuses up to 64 slots by default (configurable from 1 to 1024).
Each slot fits 4096 characters including host, path, partition key and
name=value. Older entries yield to newer ones when full. It supports
Max-Age and RFC 1123 Expires. Pass one Set-Cookie field at a time to
`SetCookies(url, field, topLevelSite)` or inspect the outgoing field with
`GetCookieHeader(url, topLevelSite)`.

The site defaults to the request site. Set it explicitly on every embedded
request. Native sites use scheme and exact host, ignoring port and path.
There is no public suffix database or parent-domain sharing. Treating all
requests as subrequests keeps Lax, Strict and unspecified cookies on the
same site. Cross-site cookies need SameSite=None and Secure. Partitioned
cookies additionally require a matching top-level site, including for
deletion. The jar never persists to disk.

## Native streaming and server-sent events

Use `GetStreamAsync` for a large download or live feed. To inspect the
status and headers, pass `HttpCompletionOption.ResponseHeadersRead` to
`GetAsync` or `SendAsync` and open `response.Content.ReadAsStreamAsync()`.
These calls return after the headers. Keep the request's allocation scope
open until you dispose the response or stream. For repeated downloads or
reconnections, open a fresh scope per request. Pass a cancellation token to
`ReadAsync` to bound the body wait. Read through EOF for connection reuse.
Disposing an unfinished response or canceling a pending read closes it.

For server-sent events, import `System.Net.ServerSentEvents`.

    using var client = new HttpClient();
    using var stream = await client.GetStreamAsync(url);
    var parser = SseParser.Create(stream);
    await foreach (var item in parser.EnumerateAsync(token))
        Console.WriteLine(item.EventType + " " + item.Data);

Enumerate once, synchronously or asynchronously. Keep the stream alive
through enumeration. Scope each item separately for long feeds. A line
and the joined data of each event are each limited to 16 MiB of UTF-8.
To reconnect, use `parser.ReconnectionInterval` and send a nonempty
`parser.LastEventId` in the next request's `Last-Event-ID` header.

For a long feed in native Zero, pass a successful response from
`client.Get(url, HttpCompletionOption.ResponseHeadersRead)` to
`new SseReader(reply)`. Keep the reply open. Call `reader.Read()` inside
a fresh `Temporary.Open()` scope per event and finish using the item there.
Null `Data` marks the end of the feed. Empty data is a valid event.
For cancellation use `reader.ReadAsync(token)` outside a temporary scope.
Use `SseParser` for async enumeration or custom decoding.

## WebSocket client

Use `System.Net.WebSockets.ClientWebSocket` to open a dedicated connection
to an HTTP/1.1 WebSocket endpoint from a native program. Pass an escaped
absolute URL. The `wss://` scheme uses the SDK's TLS 1.3 certificate and
host name checks. The `ws://` scheme uses plain TCP.

    using var socket = new ClientWebSocket();
    await socket.ConnectAsync("ws://127.0.0.1:5080/ws", token);
    byte[] text = Encoding.UTF8.GetBytes("hello");
    await socket.SendAsync(text, WebSocketMessageType.Text, true, token);
    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", token);

For a single text request and reply, use
`ClientWebSocket.ExchangeText(url, message, maxReplyBytes, millisecondsTimeout)`.
It waits synchronously, joins the socket tasks and closes the connection.
Pass a nonnegative byte limit below `int.MaxValue` and a positive timeout.
In a `Temporary.Open()` scope, consume the reply before the scope ends.
Use `Catch.Run` inside that scope to recover from errors.

For a service with subprotocols, call `socket.Options.AddSubProtocol` once
per name in preference order before connecting. Names must be unique HTTP
tokens. Check `socket.SubProtocol` after connecting. It is `null` when
the server declines all offers. The client rejects an empty selection,
more than one selection or a name it did not offer.

One send and one receive can be pending together. Keep their buffers
separate and keep each message scope open until its send completes.
`ReceiveAsync` returns up to the supplied buffer length. Process
`Count` bytes at a time until `EndOfMessage`. A receive also answers pings.
On a peer close inspect `CloseStatus` and reply with `CloseOutputAsync`.

Use a cancellation token to bound waits. Cancellation during an operation
ends the connection. Dispose the client before releasing its scope and
create a new one to reconnect. Redirects, extensions and browser
WebSockets are unsupported.
