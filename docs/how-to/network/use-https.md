---
title: Connect with TLS (HTTPS)
index: 2
---

# Connect with TLS (HTTPS)

A plain TCP connection hides nothing: anyone on the way can read it, change it, or pretend to be
the server. HTTPS and most other protocols on the internet put TLS between the program and the
connection. TLS encrypts what goes through, and the server proves who it is with a certificate.

For HTTP requests, [ZeroCSharp.Http](../libraries/optional-libraries.html#http-and-https)
provides `HttpClient`. To speak another protocol over TLS or control the bytes on the wire,
wrap the connection in `SslStream`, authenticate, then read and write as usual. This example
[writes the HTTP request directly](#write-the-request).

```
  your program ── SslStream ── NetworkStream ── TCP ── the server
                  encrypts, checks the
                  server's certificate
```

<!-- sample: samples/Https.cs https -->
```csharp
using TcpClient tcp = new TcpClient();
tcp.Connect(host, port);
using SslStream tls = new SslStream(tcp.GetStream());
var options = new SslClientAuthenticationOptions
{
    TargetHost = host,
    ApplicationProtocols = new[] { SslApplicationProtocol.Http11 },
};
if (!tls.TryAuthenticateAsClient(options, out string? error))
{
    Console.WriteLine(error);
    return 1;
}
```

After that, `tls.Write` sends encrypted and `tls.Read` returns what the server sent, until it
closes. `samples/Https.cs` fetches a page this way: `./run.sh Https github.com /`.

## Write the request

HTTP/1.1 is text: a request line, headers, an empty line. For a `GET`, that is a few lines to write
and a loop to read the answer:

<!-- sample: samples/Https.cs https-request -->
```csharp
// Write the HTTP/1.1 request directly to the TLS stream, then read
// the response until the server closes the connection.
string request = $"GET {path} HTTP/1.1\r\nHost: {host}\r\n"
    + "User-Agent: zero-csharp\r\nConnection: close\r\n\r\n";
tls.Write(System.Text.Encoding.ASCII.GetBytes(request));
byte[] buffer = new byte[16384];
long total = 0;
string? firstLine = null;
int n;
while ((n = tls.Read(buffer, 0, buffer.Length)) > 0)
{
    if (firstLine == null)
    {
        int end = 0;
        while (end < n && buffer[end] != (byte)'\r')
            end++;
        firstLine = System.Text.Encoding.ASCII.GetString(buffer, 0, end);
    }
    total += n;
}
```

`Connection: close` asks the server to close the connection after the response, so the end of the
stream is the end of the response, and the loop needs no `Content-Length` or chunked decoding. The
response starts with the status line (`HTTP/1.1 200 OK`), then headers, an empty line and the body.
For a request with a body, add `Content-Length` and write the body after the empty line. For JSON
in and out, see [Read and write JSON](../text/read-and-write-json.html).

## What authenticating checks

The handshake (TLS 1.3, RFC 8446) agrees on fresh keys with X25519 (or P-256, when the server asks
for it), so recording the connection
and later learning the server's key doesn't open it. Then it checks the server in three ways, and
fails if any check fails:

- **The certificate chain** reaches a root the system trusts, with `X509Chain`, as
  [Use cryptography](use-cryptography.html#check-a-certificate) describes. Each certificate must be
  within its dates and meant for TLS servers.
- **The certificate is for this host**: `TargetHost` must be among its names (`MatchesHostname`).
- **The server holds the certificate's key**: it signs the handshake with it, and the signature
  must verify.

`AuthenticateAsClient(host)` does the same and throws `AuthenticationException` when it fails. A
throw ends the program unless a [`Catch.Run`](../errors/recover-from-errors.html) is waiting for it.
`TryAuthenticateAsClient` is the one to use when the other end might not be trustworthy: it returns
false with the reason, for example:

```
SslStream: the server's certificate isn't trusted. The certificate isn't for 127.0.0.1.
```

That holds whatever the server sends, and also when it hangs up halfway, because lib's
`NetworkStream` doesn't throw either: a broken connection reads as 0 and drops what is written. Over
a stream of your own that throws, the throw still ends the program.

After the handshake, a failed send leaves the stream unusable. `Write` throws
`IOException` and `ShutdownAsync` returns a faulted task if sending the close
alert fails. After a successful shutdown, calling it again throws
`InvalidOperationException` immediately. In zero mode `Read` also sends the
reply when the server requests a key update, so the send error can surface
there. The .NET OpenSSL backend can defer the reply until the next write.

For a dropped socket write the message starts with
`Unable to write data to the transport connection:`. The wording after that
depends on the platform. Check the inner `SocketException.SocketErrorCode`.
A stream wrapping a zero-mode `NetworkStream` must either throw on failure
or implement `ISocketWriteStatus` and forward `LastWriteError` after each
synchronous `Write` and `Flush`. TLS cannot detect a wrapper that silently
drops bytes.

## Choosing what to trust

The roots come from the system, as `X509Chain` reads them (where each system keeps them is in
[Use cryptography](use-cryptography.html#the-systems-roots)). One trap is Windows': it fills its
store as it goes, adding a root the first time its own TLS code (a browser, say) needs one. So a
little-used Windows machine may lack a root a site needs, and the connection is refused with
`UntrustedRoot` or `PartialChain`. There, or to choose the roots yourself, set `SSL_CERT_FILE` to a
PEM file of roots, or give them in code:

```csharp no-sample
var policy = new X509ChainPolicy();
policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
policy.CustomTrustStore.Add(X509Certificate2.CreateFromPem(myRootPem));
options.CertificateChainPolicy = policy;
```

To decide yourself, give a `RemoteCertificateValidationCallback`. It gets the certificate, the
built chain and the `SslPolicyErrors` the checks found, and returns whether to go on. Returning
`true` whatever the errors turns off the protection, so do that only for tests.

## Free each connection's memory

Zero mode has no garbage collector. A connection allocates its handshake messages, the server's
certificates, their keys and the chain's checks: about 40 KB that stays taken after the connection
closes. A program that connects once doesn't care, but one that keeps connecting would slowly run
out. The temporary checker can't verify the network calls in `Fetch`.
The sample creates `Arena connection = Arena.Create(64 * 1024, "connection");`
before calling it. Only an integer status leaves this [object scope](../../concepts/memory.html#ordinary-objects-in-an-arena).
Finish reading the reply and close the connection inside `Fetch`.

<!-- sample: samples/Https.cs https-scope -->
```csharp
Arena.ObjectScope objects;
// SAFETY: nothing made inside is kept after the block
unsafe { objects = connection.OpenObjectScope(); }
using (objects)
    result = Fetch(host, port, path);
```

Nothing from inside may be kept after the block: not the stream, not `RemoteCertificate`, not a
string read from the connection. Copy out what you need first. What lib/ keeps for the whole run
(the system's roots, read once, and the curves' tables) is made outside every scope, so a first
connection inside one is fine.

## What's supported

| | |
|---|---|
| Versions | TLS 1.3 only. A server that speaks only TLS 1.2 is refused, with a message saying so |
| Cipher suites | AES-128-GCM, AES-256-GCM, ChaCha20-Poly1305 |
| Key exchange | X25519, or P-256 when the server asks for it (in constant time, like X25519). Not P-384 or P-521 |
| Server certificates | RSA (2048 bits and up, signing with PSS) and ECDSA P-256, P-384 |
| ALPN | `ApplicationProtocols`, an array here (a `List` in .NET) |
| Client certificates | none: a server that asks gets an empty list, and may still refuse |
| Resumption, 0-RTT | no: every connection does a whole handshake |

Only the client side is here: a program can connect to a TLS server but can't be one.

On .NET (`ZeroTarget=dotnet`, see [Build for .NET](../platforms/build-for-dotnet.html)), `SslStream` is .NET's
own TLS, running over lib/'s sockets: it speaks TLS 1.2 as well as 1.3.

`SslStream` was checked against RFC 8448's recorded handshake byte for byte, against OpenSSL's
server with each cipher suite and key type (`scripts/tls-interop.sh`), and against real sites.
