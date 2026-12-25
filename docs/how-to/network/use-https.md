---
title: Connect with TLS (HTTPS)
index: 16
---

# Connect with TLS (HTTPS)

On an ordinary network connection, anyone on the way can read the data, change it, or pretend to be
the server. TLS prevents this. It encrypts the data, and the server has to prove who it is with a
certificate. HTTPS is HTTP sent over TLS.

**If you only want to fetch a web page or call a web API, use `HttpClient`** from the
[`ZeroCSharp.Http`](use-httpclient.html) package. It does everything
on this page for you. Read on if you need TLS for another protocol, or full control over the bytes.

## Open an encrypted connection

`SslStream` puts TLS on top of a [network connection](use-the-network.html). You write ordinary
bytes into it, and it sends them encrypted:

```text
  your program ── SslStream ── NetworkStream ── TCP ── the server
                  encrypts, and checks
                  who the server is
```

This program connects to a web server and prints the first line of its answer:

```csharp no-sample
using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

string host = "example.com";
using var tcp = new TcpClient(host, 443);
using var tls = new SslStream(tcp.GetStream());

var options = new SslClientAuthenticationOptions { TargetHost = host };
if (!tls.TryAuthenticateAsClient(options, out string? error))
{
    Console.WriteLine(error);
    return 1;
}

tls.Write(Encoding.ASCII.GetBytes(
    $"GET / HTTP/1.1\r\nHost: {host}\r\nConnection: close\r\n\r\n"));
using var reader = new StreamReader(tls);
string? line = reader.ReadLine();   // null: the server sent nothing
Console.WriteLine(line ?? "The server closed the connection.");
return 0;
```

```text
HTTP/1.1 200 OK
```

For repeated requests, [open a temporary scope for each connection](#free-each-connections-memory).
That lets a native Zero program reclaim the streams, the certificate and the reply text together.

The important steps:

1. `TcpClient` opens a normal connection. 443 is the port for HTTPS.
2. `TryAuthenticateAsClient` agrees with the server on secret keys and checks its certificate. This
   is called the *handshake*. `TargetHost` is the name you expect to find in the certificate.
3. **If it returns `false`, don't use the connection.** `error` says what was wrong.
4. After that, `Write` and `Read` work as on any [stream](../system/use-streams.html).

<a id="write-the-request"></a>

## Read a complete HTTP answer

The first program read only one line, and the answer has more. An HTTP request is text:
one line that says what you want, then headers, then an empty line. `Connection: close` asks the
server to close the connection after its answer. So you can read until `Read` returns 0, and you
have everything:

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

The answer starts with a status line such as `HTTP/1.1 200 OK`. Headers follow, then an empty line,
then the content. To send data with a request, add a `Content-Length` header with the number of
bytes, and write the bytes after the empty line. [Read and write JSON piece by piece](../text/read-and-write-json.html) shows how to create and read JSON.

<a id="what-authenticating-checks"></a>

## What the handshake checks

The handshake succeeds only if all three of these are true:

- **The certificate is trusted.** It was signed by an authority that your system trusts, directly or
  through other certificates. All of them must be valid today and meant for this use. [Check a
  certificate](check-a-certificate.html) explains this in detail.
- **The certificate is for this host.** `TargetHost` is one of the names in it.
- **The server owns the certificate.** It proves this by signing a part of the handshake with the
  secret key that belongs to the certificate.

If not, you get a message such as:

```text
SslStream: the server's certificate isn't trusted. The certificate isn't for 127.0.0.1.
```

Each connection uses new keys. If somebody records your traffic today and steals the server's key
later, they still can't read the recording.

There is also `AuthenticateAsClient(host)`, as in .NET. It throws an `AuthenticationException`
instead of returning `false`. In a native Zero program an exception ends the program unless a
[`Catch.Run`](../errors/recover-from-errors.html) handles it, so `TryAuthenticateAsClient` is the
better choice when you don't control the server.

<a id="choosing-what-to-trust"></a>

## Choose which certificates to trust

Your system has a list of authorities that it trusts, called *root certificates*. `SslStream` uses
it. ([Where each system keeps them](check-a-certificate.html#the-systems-roots).) You can use your
own instead, for example for a server inside your company:

- **For the whole program, without changing the code:** set the environment variable `SSL_CERT_FILE`
  to a file with root certificates in PEM format, the text form that starts with `-----BEGIN
  CERTIFICATE-----`.
- **In code:** set a policy before the handshake. `myRootPem` is the text of the root certificate:

```csharp no-sample
var policy = new X509ChainPolicy();
policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
policy.CustomTrustStore.Add(X509Certificate2.CreateFromPem(myRootPem));
options.CertificateChainPolicy = policy;
```

**On Windows a good certificate can be refused** with `UntrustedRoot` or `PartialChain`. Windows
adds a root certificate to its list only when its own TLS code needs it for the first time. A new or
rarely used machine may not have it yet. Then use one of the two ways above.

To make the decision yourself, set `RemoteCertificateValidationCallback` in the options. Your
function gets the certificate and the errors that were found, and returns whether to continue. If it
always returns `true`, the connection is no longer protected. Do that only in tests.

## When the connection breaks

The handshake never throws because of what the server sends, and also not when the server hangs up
in the middle. `TryAuthenticateAsClient` returns `false`.

After the handshake:

- `Write` throws an `IOException` if the data can't be sent. The message begins with `Unable to
  write data to the transport connection:`. The rest depends on the system. For the exact reason,
  look at `SocketErrorCode` in the inner `SocketException`. You can't use the stream after that.
- `Read` returns 0 when the server closes the connection.
- `Read` can throw the same error as `Write`. Sometimes the server asks for new keys, and then
  `Read` has to send an answer.
- `ShutdownAsync` tells the server that you have finished. If that can't be sent, its task fails.
  Calling it a second time after it succeeded throws an `InvalidOperationException`.

<a id="a-stream-of-your-own-under-sslstream"></a>

### A stream of your own under `SslStream`

You can give `SslStream` a stream class of your own that wraps the `NetworkStream`, for example to
count bytes. A `NetworkStream` here doesn't throw when a write fails; it only sets its `Error`.
`SslStream` knows this, but it can't see through your class. So your class must do one of two things
when a write fails: throw, or implement `ISocketWriteStatus` and pass on `LastWriteError` after each
`Write` and `Flush`. If it does neither, lost data isn't noticed.

If your stream throws during the handshake, the exception isn't turned into `false`.

<a id="free-each-connections-memory"></a>

## Free the memory of each connection

In a native Zero program, closing the connection releases the socket.
The streams, their buffers and the reply text still take up memory.
Open a [temporary scope](../memory/temporary-scopes.html) before creating
the client so each call frees those objects on return. This example needs
a native SDK build newer than 0.27.0.

Resolve the host once with `Dns.GetHostAddresses(host)`. If it returns
an empty array, there is no address to connect to. Pass one address,
port 443, the original host name and the request bytes from the first
example. You can reuse those bytes for every call. Import `System`,
`System.IO`, `System.Net`, `System.Net.Security` and `System.Net.Sockets`.

<!-- sample: sdk/test/fixtures/temporarytls/Program.cs fetch -->
```csharp
static bool Fetch(IPAddress address, int port, string host, byte[] request)
{
    using var scope = Temporary.Open();
    using var tcp = new TcpClient();
    var server = new IPEndPoint(address, port);
    if (!tcp.Client!.TryConnect(server, out _)) return false;

    using var tls = new SslStream(tcp.GetStream());
    var options = new SslClientAuthenticationOptions { TargetHost = host };
    if (!tls.TryAuthenticateAsClient(options, out string? error))
    {
        Console.WriteLine(error);
        return false;
    }

    tls.Write(request, 0, request.Length);
    using var reader = new StreamReader(tls);
    string? line = reader.ReadLine();
    if (line == null) return false;
    Console.WriteLine(line);
    return true;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarytls/Program.fs fetch -->
```fsharp no-check reason="the temporary_tls SDK test builds and runs it"
let fetch (address: IPAddress) (port: int) (host: string) (request: byte[]) =
    use scope = Temporary.Open()
    use tcp = new TcpClient()
    let server = IPEndPoint(address, port)
    match tcp.Client.TryConnect(server) with
    | false, _ -> false
    | true, _ ->
        use tls = new SslStream(tcp.GetStream())
        let options = SslClientAuthenticationOptions(TargetHost = host)
        let mutable error: string = null
        if not (tls.TryAuthenticateAsClient(options, &error)) then
            Console.WriteLine(error)
            false
        else
            tls.Write(request, 0, request.Length)
            use reader = new StreamReader(tls)
            match reader.ReadLine() with
            | null -> false
            | line ->
                Console.WriteLine(line)
                true
```

The client connects to the address and checks the certificate against
`host`. A failed connection, a failed handshake or an empty reply returns
`false`. Reading a line returns `true`, even if the status is `404`.
The method prints the line or the handshake error while it is still valid.
Only the Boolean leaves the scope.

The SDK checks this synchronous path with a new client and new options.
It rejects a stream supplied by the caller or a custom validation callback.
The library keeps its list of trusted roots outside the scope.

<a id="whats-supported"></a>

## What's supported

| | |
|---|---|
| Versions | TLS 1.3 only. A server that knows only TLS 1.2 is refused, with a message that says so |
| Role | client only. A Zero program can't be a TLS server |
| Encryption | AES-128-GCM, AES-256-GCM, ChaCha20-Poly1305 |
| Key exchange | X25519, or P-256 if the server asks for it. Not P-384 or P-521 |
| Server certificates | RSA (2048 bits and more, signing with PSS), ECDSA P-256 and P-384 |
| ALPN (choosing the protocol, such as HTTP/1.1) | `ApplicationProtocols` in the options. It is an array here, and a `List` in .NET |
| Client certificates | no. A server that asks for one gets an empty answer, and may then refuse |
| Resuming an earlier connection, 0-RTT | no. Each connection makes a full handshake |

If you build your program for .NET (`ZeroTarget=dotnet`, see [Build for
.NET](../platforms/build-for-dotnet.html)), `SslStream` is .NET's own. It also supports TLS 1.2, and
an answer to a server's request for new keys may be sent with the next write instead of during
`Read`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `sdk/test/run.sh temporary_tls` checks repeated connections and wrong host names in C# and F#.
- `samples/Https.cs` fetches a page: `./run.sh Https github.com /`.
- `SslStream` was checked against the handshake recorded in RFC 8448 byte for byte, against
  OpenSSL's server with each cipher suite and key type (`scripts/tls-interop.sh`), and against real
  sites.
