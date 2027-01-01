---
title: Connect with TLS (HTTPS)
index: 11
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
bytes, and write the bytes after the empty line. [Read and write JSON piece by piece](../formats/read-and-write-json.html) shows how to create and read JSON.

<a id="what-authenticating-checks"></a>

## What the handshake checks

The handshake succeeds only if all three of these are true:

- **The certificate is trusted.** It was signed by an authority that your system trusts, directly or
  through other certificates. All of them must be valid today and meant for this use. [Check a
  certificate](#check-a-certificate) explains this in detail.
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
instead of returning `false`. [Catch it](../../errors/recover-from-errors.html) if your program should
go on. `TryAuthenticateAsClient` is simpler when you don't control the server, and makes no
exception.

<a id="choosing-what-to-trust"></a>

## Choose which certificates to trust

Your system has a list of authorities that it trusts, called *root certificates*. `SslStream` uses
it. ([Where each system keeps them](#the-systems-roots).) You can use your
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
Open a [temporary scope](../../memory/temporary/temporary-scopes.html) before creating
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
.NET](../../platforms/build-for-dotnet.html)), `SslStream` is .NET's own. It also supports TLS 1.2, and
an answer to a server's request for new keys may be sent with the next write instead of during
`Read`.

## Check a certificate

A certificate is a small file that says "this public key belongs to www.example.com". This part
shows how to read one, and how to find out whether you can trust it.

You rarely need this for ordinary connections. [`SslStream`](#connect-with-tls-https) and
[`HttpClient`](use-httpclient.html) check the server's certificate
for you. Use the classes here if you get a certificate in another way, for example with a signed
file. They are .NET's, from `System.Security.Cryptography.X509Certificates`.

### Read a certificate

Certificates usually come as PEM, a text that starts with `-----BEGIN CERTIFICATE-----`. Here
`LeafPem` is a string with such a text:

<!-- sample: samples/Certificates.cs read -->
```csharp
X509Certificate2 leaf = X509Certificate2.CreateFromPem(LeafPem);
string subject = leaf.Subject;   // "CN=www.example.test, O=..."
string issuer = leaf.Issuer;
DateTime notAfter = leaf.NotAfter;   // local time; ToUniversalTime() for UTC
```

`Subject` is the owner and `Issuer` is who signed the certificate. For a certificate in binary form
(DER), pass the bytes to `new X509Certificate2(bytes)`.

`leaf.MatchesHostname("www.example.com")` tells you whether the certificate is for that host. It
compares the name with those in the certificate, including IP addresses and wildcards.
`*.example.com` stands for one part only: it covers `www.example.com`, but not `a.b.example.com`.

If the data isn't a valid certificate, loading it throws a `CryptographicException`. Catch it if your
program should go on:

```csharp no-sample
// Bytes that aren't a certificate throw CryptographicException.
byte[] garbage = { 0x30, 0x82, 0x01, 0x00, 0x02, 0x01 };
try
{
    using var broken = new X509Certificate2(garbage);
    Console.WriteLine(broken.Subject);
}
catch (CryptographicException e)
{
    Console.WriteLine(e.Message);
}
```

The handler needs an SDK newer than 0.27.0.

If you load many certificates, put each attempt in a
[temporary scope](../../memory/temporary/temporary-scopes.html). Open the scope before
calling `Catch.Run` so it also reclaims the exception on failure. Import `System`,
`System.Security.Cryptography` and `System.Security.Cryptography.X509Certificates`.

<!-- sample: sdk/test/fixtures/temporarycertificates/Program.cs read -->
```csharp
static bool CanRead(byte[] data)
{
    using var scope = Temporary.Open();
    return TryRead(data) == null;
}

static Exception? TryRead(byte[] data) => Catch.Run(() =>
{
    using var certificate = new X509Certificate2(data);
});
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarycertificates/Program.fs read -->
```fsharp no-check reason="the temporary_certificates SDK test builds and runs it"
let canRead (data: byte[]) =
    use scope = Temporary.Open()
    let error = Catch.Run(Action(fun () ->
        use certificate = new X509Certificate2(data)
        ()))
    match error with
    | null -> true
    | _ -> false
```

The malformed bytes above give `false`. A result of `true` means the
bytes could be read. You still need to [check the chain and host name](#check-many-certificates).

### Why there is more than one certificate

Anyone can create a certificate with any name in it. It is worth something only because an authority
has signed it. That authority has a certificate too, which is signed by another one, and so on. The
last one is a **root certificate**. Your system has a list of the roots it trusts:

```text
  www.example.com  ── signed by ──▶  intermediate CA  ── signed by ──▶  root CA
  sent by the server                 sent by the server                 in your list
  has the name and the key           may it sign others?                trusted
```

This is called a *chain*. A certificate is trusted if you can follow the signatures from it to a
root in your list, and if every certificate on the way is valid. (CA stands for *certificate
authority*.)

<a id="check-a-certificate"></a>

### Check the chain

`X509Chain` follows the chain for you. In this example, `leaf` is the certificate to check, `inter`
is the one between it and the root, and `RootPem` is the text of a root that we trust:

<!-- sample: samples/Certificates.cs chain -->
```csharp
using X509Chain chain = new X509Chain();
chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
chain.ChainPolicy.CustomTrustStore.Add(X509Certificate2.CreateFromPem(RootPem));
chain.ChainPolicy.ExtraStore.Add(inter);   // what the server sent
// Only for TLS servers:
chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
```

Call `chain.Build(leaf)` to check the certificate. It returns `true` only if all of this is right:

- each signature is correct
- each certificate is valid today
- each certificate that signed another one is allowed to do that
- each certificate may be used for the purpose you asked for. The number `1.3.6.1.5.5.7.3.1` stands
  for TLS servers

It doesn't check the host name. Call `MatchesHostname` for that.

To trust the roots of your system, leave out the two lines with `TrustMode` and `CustomTrustStore`.

**Set `RevocationMode` to `NoCheck`.** *Revocation* means that an authority has declared a
certificate invalid before its date. This library can't ask about that. If you leave .NET's default,
`Online`, `Build` always returns `false`, because the question stays open.

#### Check many certificates

Open one temporary scope per check. Pass the server certificate as
`pem`, the certificate that signed it as `issuerPem` and the expected
server name as `host`. The issuer goes in the new chain's `ExtraStore`.
The system's trusted roots still decide which chains to accept.

<!-- sample: sdk/test/fixtures/temporarycertificates/Program.cs check -->
```csharp
static bool IsTrusted(string pem, string issuerPem, string host)
{
    using var scope = Temporary.Open();
    return Check(pem, issuerPem, host);
}

static bool Check(string pem, string issuerPem, string host)
{
    bool trusted = false;
    Exception? error = Catch.Run(() =>
    {
        using var leaf = X509Certificate2.CreateFromPem(pem);
        using var issuer = X509Certificate2.CreateFromPem(issuerPem);
        using var chain = new X509Chain();
        chain.ChainPolicy.ExtraStore.Add(issuer);
        // Check the server authentication purpose.
        chain.ChainPolicy.ApplicationPolicy.Add(
            new Oid("1.3.6.1.5.5.7.3.1"));
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        trusted = chain.Build(leaf) && leaf.MatchesHostname(host);
    });
    return error == null && trusted;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarycertificates/Program.fs check -->
```fsharp no-check reason="the temporary_certificates SDK test builds and runs it"
let isTrusted (pem: string) (issuerPem: string) (host: string) =
    use scope = Temporary.Open()
    let trusted = [| false |]
    let error =
        Catch.Run(Action(fun () ->
            use leaf = X509Certificate2.CreateFromPem(pem)
            use issuer = X509Certificate2.CreateFromPem(issuerPem)
            use chain = new X509Chain()
            chain.ChainPolicy.ExtraStore.Add(issuer) |> ignore
            // Check the server authentication purpose.
            chain.ChainPolicy.ApplicationPolicy.Add(
                Oid("1.3.6.1.5.5.7.3.1")) |> ignore
            chain.ChainPolicy.RevocationMode <- X509RevocationMode.NoCheck
            trusted.[0] <- chain.Build(leaf) && leaf.MatchesHostname(host)))
    match error with
    | null -> trusted.[0]
    | _ -> false
```

An unreadable certificate, a failed chain check or a name mismatch
gives `false`. As above, this library cannot check revocation. If a server
sends several intermediate certificates, add each to the same `ExtraStore`.

<span class="lang-text" data-lang="csharp">C# creates the object for a
lambda's captured variables when its method starts. Calling `Check` after
opening the scope puts that object inside the scope too.</span>
<span class="lang-text" data-lang="fsharp">The callback writes the result
in a one-element array created inside the scope.</span>
Only the Boolean leaves the scope. The SDK rejects returning a certificate,
its chain's store or the exception from `Catch.Run`.

### Find out what was wrong

If `Build` returns `false`, look at `ChainStatus`:

```csharp no-sample
foreach (X509ChainStatus problem in chain.ChainStatus)
    Console.WriteLine(problem.StatusInformation);
```

If the certificate in the middle is missing, this prints:

```text
The chain doesn't reach a root certificate: an issuer is missing, or the certificate by its name didn't sign this one (or signed it with an algorithm this doesn't support).
```

`problem.Status` is one of .NET's flags, so that your code can test for it:

| Flag | Meaning | What to do |
|---|---|---|
| `PartialChain` | a certificate between this one and the root is missing | add it to `ExtraStore` |
| `UntrustedRoot` | the chain ends at a root that isn't in your list | add the root, if you trust it |
| `NotTimeValid` | a certificate has expired or isn't valid yet | get a new one, or check the clock of the computer |
| `RevocationStatusUnknown` | `RevocationMode` isn't `NoCheck` | set it |

`VerificationFlags` can ignore some of these problems, for example `IgnoreNotTimeValid` on a test
machine with a wrong clock.

`Build` never throws because of what is in the certificates, so data from a stranger can't end your
program here.

<a id="the-systems-roots"></a>

### Where the trusted roots come from

Unless you choose your own, `X509Chain` and `SslStream` use the roots of the system. The library
reads them once, when they are first needed. It takes the first of these places that has any:

| Where | Roots |
|---|---|
| any target | the PEM file that the environment variable `SSL_CERT_FILE` names |
| Windows | the system's ROOT store. It can miss some roots: see [Choose which certificates to trust](#choosing-what-to-trust) |
| Linux, macOS | the PEM file of the system, such as `/etc/ssl/certs/ca-certificates.crt` or `/etc/ssl/cert.pem` |
| Android | the files in `/system/etc/security/cacerts` |
| WebAssembly, DOS, UEFI, microcontrollers | none. Give the roots yourself, with `CustomRootTrust` as above |

<a id="check-a-certificate-whats-supported"></a>

### What's supported

| What | Supported |
|---|---|
| Signatures | RSA PKCS #1 v1.5 (2048 to 8192 bits in practice), and ECDSA with P-256 or P-384. Both with SHA-256, SHA-384 or SHA-512 |
| Not accepted | SHA-1 (browsers refuse it too), RSA-PSS inside certificates, P-521, Ed25519 |
| Revocation | not checked |
| Name constraints | checked, as .NET does on Linux |

*Name constraints* are limits in an authority's certificate, for example "only names under
example.com". They are checked for DNS names, e-mail addresses, URIs, IP addresses and directory
names, on every certificate below that authority, and also when the trusted root has them. A
constraint of another kind, or one with a minimum or maximum, gives `HasNotSupportedNameConstraint`.

See also: [Use cryptography](use-cryptography.html#check-a-signature), for checking a signature with
the key in a certificate.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `sdk/test/run.sh temporary_tls` checks repeated connections and wrong host names in C# and F#.
- `samples/Https.cs` fetches a page: `./run.sh Https github.com /`.
- `SslStream` was checked against the handshake recorded in RFC 8448 byte for byte, against
  OpenSSL's server with each cipher suite and key type (`scripts/tls-interop.sh`), and against real
  sites.
