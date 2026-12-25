---
title: Check a certificate
index: 18
---

# Check a certificate

A certificate is a small file that says "this public key belongs to www.example.com". This page
shows how to read one, and how to find out whether you can trust it.

You rarely need this for ordinary connections. [`SslStream`](use-https.html) and
[`HttpClient`](use-httpclient.html) check the server's certificate
for you. Use the classes here if you get a certificate in another way, for example with a signed
file. They are .NET's, from `System.Security.Cryptography.X509Certificates`.

## Read a certificate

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

If the data isn't a valid certificate, loading it throws a `CryptographicException`. In a native
Zero program an exception ends the program unless a
[`Catch.Run`](../errors/recover-from-errors.html) handles it. `Catch.Run` returns the exception, or
`null`:

<!-- sample: samples/CryptoErrors.cs bad-certificate -->
```csharp
// Bytes that aren't a certificate throw CryptographicException.
byte[] garbage = { 0x30, 0x82, 0x01, 0x00, 0x02, 0x01 };
Exception? error = Catch.Run(() => new X509Certificate2(garbage));
```

If you load many certificates, put each attempt in a
[temporary scope](../memory/temporary-scopes.html). Open the scope before
calling `Catch.Run` so it also reclaims the exception on failure. These
examples need a native SDK build newer than 0.27.0. Import `System`,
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

## Why there is more than one certificate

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

## Check the chain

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
bool trusted = chain.Build(leaf);
```

`Build` returns `true` only if all of this is right:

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

### Check many certificates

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

## Find out what was wrong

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

## Where the trusted roots come from

Unless you choose your own, `X509Chain` and `SslStream` use the roots of the system. The library
reads them once, when they are first needed. It takes the first of these places that has any:

| Where | Roots |
|---|---|
| any target | the PEM file that the environment variable `SSL_CERT_FILE` names |
| Windows | the system's ROOT store. It can miss some roots: see [Choose which certificates to trust](use-https.html#choosing-what-to-trust) |
| Linux, macOS | the PEM file of the system, such as `/etc/ssl/certs/ca-certificates.crt` or `/etc/ssl/cert.pem` |
| Android | the files in `/system/etc/security/cacerts` |
| WebAssembly, DOS, UEFI, microcontrollers | none. Give the roots yourself, with `CustomRootTrust` as above |

## What's supported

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
