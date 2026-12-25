---
title: Use cryptography
index: 17
---

# Use cryptography

This page shows how to compute a hash, create random keys, encrypt data, and check a signature. The
classes come from .NET's `System.Security.Cryptography`, with the same names and methods, but not
all of .NET's classes are here.

| You want to | Go to |
|---|---|
| detect that a file or text has changed | [Compute a hash](#compute-a-hash) |
| prove that a message comes from someone who knows a secret | [Protect a message with a secret key](#protect-a-message-with-a-secret-key) |
| create a key, a token or a password | [Create random keys](#random-bytes) |
| hide data from others | [Encrypt data](#encrypt-and-authenticate) |
| check who signed a file | [Check a signature](#check-a-signature) |
| encrypt a network connection | [Connect with TLS](use-https.html). Use this unless you control both programs |
| store users' passwords | not possible with this library alone: see [What isn't here](#what-isnt-here) |

Please don't invent your own encryption. Code that is almost right gives no error, and you find out
only when somebody has read the data.

<a id="hash-and-authenticate"></a>

## Compute a hash

A hash is a short value computed from data of any size. The same data always gives the same hash,
and any change gives a completely different one. Nobody can work out the data from the hash.

```csharp no-sample
using System;
using System.Security.Cryptography;

byte[] digest = SHA256.HashData("abc"u8);
Console.WriteLine(Convert.ToHexString(digest));
```

```text
BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD
```

A SHA-256 hash has 32 bytes. `SHA384` and `SHA512` give longer ones and work in the same way.

For a large file, read it in pieces and add each piece to an `IncrementalHash`. The program then
never holds the whole file in memory:

```csharp no-sample
using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
using var file = File.OpenRead("download.zip");
byte[] buffer = new byte[4096];
int n;
while ((n = file.Read(buffer)) > 0)
    hash.AppendData(buffer, 0, n);
Console.WriteLine(Convert.ToHexString(hash.GetHashAndReset()));
```

`GetCurrentHash` gives the hash of everything so far, and lets you add more afterwards. For an HMAC
(see the next section) in pieces, use `IncrementalHash.CreateHMAC`.

If you compute many hashes, use `SHA256.HashData(source, destination)`. It writes into a buffer of
yours and creates no array.

## Protect a message with a secret key

A hash alone doesn't stop an attacker: somebody who changes the message can compute a new hash too.
An HMAC is a hash that also needs a secret key. Only somebody with the key can compute the right
value:

```csharp no-sample
byte[] key = RandomNumberGenerator.GetBytes(32);

byte[] sent = HMACSHA256.HashData(key, "pay 10 to Ada"u8);
byte[] expected = HMACSHA256.HashData(key, "pay 90 to Ada"u8);
Console.WriteLine(CryptographicOperations.FixedTimeEquals(sent, expected));
```

```text
False
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Each `HashData` here makes an array. [Check messages without leaving anything](#check-messages-without-leaving-anything) shows the version that makes none.

</div>

The sender computes the HMAC and sends it with the message. The receiver, who has the same key,
computes it again from the message that arrived and compares the two.

**Compare them with `FixedTimeEquals`**, not with a loop or `SequenceEqual`. An ordinary comparison
stops at the first difference. An attacker who measures the time can learn from that how much of a
guess was right.

### Check messages without leaving anything

A native Zero program has no garbage collector, so in a program that checks messages all day, the arrays add up. This function
needs no scope and no arena, because it makes no objects. `stackalloc` takes the 32 bytes from the stack, and they are free
again when the function returns:

```csharp no-sample
static bool IsGenuine(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message,
                      ReadOnlySpan<byte> sent)
{
    Span<byte> expected = stackalloc byte[32];
    HMACSHA256.HashData(key, message, expected);
    return CryptographicOperations.FixedTimeEquals(sent, expected);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let isGenuine (key: byte[]) (message: byte[]) (sent: byte[]) =
    let room = NativePtr.stackalloc<byte> 32   // from FSharp.NativeInterop
    let expected = Span<byte>(NativePtr.toVoidPtr room, 32)
    HMACSHA256.HashData(ReadOnlySpan<byte>(key),
                        ReadOnlySpan<byte>(message), expected) |> ignore
    CryptographicOperations.FixedTimeEquals(
        ReadOnlySpan<byte>(sent), Span.op_Implicit expected)
```

### Make several keys from one secret

If you need several keys, make them from one secret with `HKDF`. The last argument is a label. Each
label gives a different, independent key:

```csharp no-sample
byte[] encryptKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 32,
    info: "encrypt"u8.ToArray());
byte[] signKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 32,
    info: "sign"u8.ToArray());
```

The secret must already be random. Don't use `HKDF` with a password that a person chose.

<a id="random-bytes"></a>

## Create random keys

`RandomNumberGenerator` gets its bytes from the operating system, and nobody can predict them. Use
it for keys, tokens and passwords. Don't use [`Random`](../system/use-random-numbers.html) for
these: from a few of its numbers, the rest can be worked out.

```csharp no-sample
byte[] key = RandomNumberGenerator.GetBytes(32);
string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
int code = RandomNumberGenerator.GetInt32(100_000, 1_000_000);
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** `GetBytes` makes an array, and `ToHexString` a string. For bytes, use `Fill` as below. `GetInt32` creates nothing.

</div>

`GetInt32(from, to)` gives a number from `from` up to, but not including, `to`. Each one is equally
likely.

To fill a buffer that you already have, use `Fill`:

<!-- sample: samples/CryptoRandom.cs random-bytes -->
```csharp
Span<byte> key = stackalloc byte[32];
RandomNumberGenerator.Fill(key);
```

Where the random bytes come from:

| Target | Source |
|---|---|
| Linux, Android, macOS, iOS | the system function `getentropy` |
| Windows | `BCryptGenRandom` |
| WebAssembly | `random_get` of the runtime. In a web page, `crypto.getRandomValues` |
| UEFI | the firmware, if it has a random number service (`EFI_RNG_PROTOCOL`) |
| DOS, microcontrollers, C64 | none: these calls throw a `CryptographicException` |

On the last group of machines the library has no source that is safe for a key. An error is better
than bytes that only look random. Hashes, `ChaCha20Poly1305` and `X25519` still work there, with keys
that you bring yourself.

## Unique identifiers

A `Guid` is a number of 128 bits that is unique in practice, without asking a server for it:

<!-- sample: samples/CryptoRandom.cs guids -->
```csharp
Guid first = Guid.NewGuid();       // 122 random bits
Guid sorted = Guid.CreateVersion7(); // the time, then 74 random bits
```

A version 7 Guid begins with the current time. If you sort such Guids, you get the order in which
they were created, down to the millisecond. That is good for keys in a database, because new rows go
to the end of the index and not to random places.

`Guid.NewGuid` uses the same random source as `RandomNumberGenerator`, so on DOS, microcontrollers
and the C64 it throws. Reading, printing and comparing Guids works everywhere, as in .NET.

<a id="encrypt-and-authenticate"></a>

## Encrypt data

`ChaCha20Poly1305` encrypts data with a secret key. It also adds a *tag*, 16 bytes that show whether
anything was changed. You need the same key to decrypt:

```csharp no-sample
using System;
using System.Security.Cryptography;
using System.Text;

byte[] key = RandomNumberGenerator.GetBytes(32);     // keep it secret
byte[] nonce = RandomNumberGenerator.GetBytes(12);   // new for each message

byte[] plaintext = Encoding.UTF8.GetBytes("meet at noon");
byte[] ciphertext = new byte[plaintext.Length];
byte[] tag = new byte[16];

using var cipher = new ChaCha20Poly1305(key);
cipher.Encrypt(nonce, plaintext, ciphertext, tag);

byte[] back = new byte[ciphertext.Length];
cipher.Decrypt(nonce, ciphertext, tag, back);
Console.WriteLine(Encoding.UTF8.GetString(back));
```

```text
meet at noon
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Each message makes five arrays and a string. [Encrypt many messages](#encrypt-many-messages) uses one buffer again and again.

</div>

Send or store three things: the nonce, the ciphertext and the tag. None of them is secret. Only the
key is.

**Never use the same nonce twice with the same key.** The nonce is a number that makes each message
different. If two messages have the same one, an attacker can find out how the two texts differ, and
can forge messages of their own. Take 12 new random bytes for each message, as here, or count
upwards.

If anything was changed, `Decrypt` throws an `AuthenticationTagMismatchException` and fills the
result with zeros. [Catch it](../errors/recover-from-errors.html) and refuse the message:

```csharp no-sample
ciphertext[40] ^= 1;   // somebody changed a byte
try
{
    aead.Decrypt(nonce, ciphertext, tag, back, aad);
}
catch (AuthenticationTagMismatchException e)
{
    Console.WriteLine(e.Message);
}
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../errors/without-catch-blocks.html).

```text
The computed authentication tag did not match the input authentication tag.
```

The last argument of `Decrypt` here, `aad`, is optional. These are bytes that you send without encryption but
still want to protect against changes, for example a message number. Pass the same bytes to
`Encrypt` and `Decrypt`.

You can use the same buffer for input and output, and the two may also overlap in part. Dispose the cipher when you have finished, as
`using` does. That erases the key from memory. Later calls throw an `ObjectDisposedException`.

### Encrypt many messages

Make the cipher and one buffer for the result, and use them for every message. This function puts the three parts next to each
other in `packet`, ready to send: 12 bytes for the nonce, 16 for the tag, then the ciphertext. It creates no objects:

```csharp no-sample
static int Encrypt(ChaCha20Poly1305 cipher, ReadOnlySpan<byte> text,
                   Span<byte> packet)
{
    Span<byte> nonce = packet[..12];
    Span<byte> tag = packet.Slice(12, 16);
    RandomNumberGenerator.Fill(nonce);       // new for each message
    cipher.Encrypt(nonce, text, packet.Slice(28, text.Length), tag);
    return 28 + text.Length;                 // how many bytes to send
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let encrypt (cipher: ChaCha20Poly1305) (text: byte[]) (packet: byte[]) =
    let nonce = Span<byte>(packet, 0, 12)
    let tag = Span<byte>(packet, 12, 16)
    RandomNumberGenerator.Fill(nonce)        // new for each message
    cipher.Encrypt(Span.op_Implicit nonce, ReadOnlySpan<byte>(text),
                   Span<byte>(packet, 28, text.Length), tag)
    28 + text.Length                         // how many bytes to send
```

```csharp no-sample
using var cipher = new ChaCha20Poly1305(key);
byte[] packet = new byte[1024];              // made once
int size = Encrypt(cipher, "meet at noon"u8, packet);
Console.WriteLine(size);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
use cipher = new ChaCha20Poly1305(key)
let packet: byte[] = Array.zeroCreate 1024   // made once
let size = encrypt cipher "meet at noon"B packet
printfn "%d" size
```

```text
40
```

### AES

`AesGcm` works in the same way, with a key of 16, 24 or 32 bytes. Its constructor also takes the
size of the tag, 12 to 16 bytes, as in .NET. Use it if the other program needs AES. If you can
choose, take `ChaCha20Poly1305`. It is faster here (about 106 MB/s against 85 MB/s on one core of an
Apple M2 Max), because the library doesn't use the processor's special AES instructions.

## Check a signature

A signature proves that a file comes from the owner of a private key. You need the owner's public
key, which isn't secret. This program checks a file that was signed with RSA:

```csharp no-sample
using System.IO;
using System.Security.Cryptography;

byte[] data = File.ReadAllBytes("data.txt");
byte[] signature = File.ReadAllBytes("data.sig");
byte[] publicKey = File.ReadAllBytes("public.der");

using RSA rsa = RSA.Create();
rsa.ImportSubjectPublicKeyInfo(publicKey, out _);
bool good = rsa.VerifyData(data, signature,
    HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The whole file and the key stay in memory. To check many files, do each check in a function with an [object scope](../memory/run-dotnet-code-in-an-arena.html) that returns only `good`.

</div>

`good` is `true` for the original file, and `false` if a single byte of it was changed. To try it,
create the files with OpenSSL:

```bash
openssl genrsa -out private.pem 2048
openssl rsa -in private.pem -pubout -outform DER -out public.der
openssl dgst -sha256 -sign private.pem -out data.sig data.txt
```

`ECDsa` does the same for signatures with the curves P-256 and P-384. These signatures exist in two
formats. .NET's default puts two numbers side by side. Certificates, TLS and OpenSSL use the other
one: pass `DSASignatureFormat.Rfc3279DerSequence`.

If the public key is in a certificate, get it with `certificate.GetRSAPublicKey()` or
`GetECDsaPublicKey()`. To find out whether to trust a certificate, see [Check a
certificate](check-a-certificate.html).

These classes only *check* signatures. They can't create them.

<a id="agree-on-a-key-then-encrypt-a-connection"></a>

## Encrypt a connection between two programs of yours

For a connection to a public server, use [TLS](use-https.html). If you wrote both programs, and TLS
isn't possible because neither side can be a TLS server, `X25519` and `EncryptedStream` are an
alternative. .NET doesn't have these two classes.

First the two programs need a common key. With `X25519`, each one creates a private key and sends
the public key that belongs to it. Both can then compute the same 32 secret bytes. Somebody who sees
only the public keys can't:

<!-- sample: samples/Network.cs encrypted-handshake -->
```csharp
// Both ends send a fresh X25519 public key and agree on a secret; the
// stream then makes keys from it and random bytes each end adds.
// Nothing here proves who is at the other end: that's what TLS's
// certificates add.
static EncryptedStream Encrypt(NetworkStream stream, bool isInitiator)
{
    Span<byte> mine = stackalloc byte[32], myPublic = stackalloc byte[32];
    Span<byte> theirPublic = stackalloc byte[32], shared = stackalloc byte[32];
    X25519.GeneratePrivateKey(mine);
    X25519.GetPublicKey(mine, myPublic);
    stream.Write(myPublic);
    stream.ReadExactly(theirPublic);
    if (!X25519.TryGetSharedSecret(mine, theirPublic, shared))
        throw new IOException("the other end sent a bad key");
    EncryptedStream secure =
        EncryptedStream.FromSharedSecret(stream, shared, isInitiator);
    CryptographicOperations.ZeroMemory(mine);
    CryptographicOperations.ZeroMemory(shared);
    return secure;
}
```

**This doesn't tell you who is on the other side.** Somebody between the two programs could do the
exchange with each of them and read everything. TLS prevents that with certificates. Use this code
only where nobody can get in between, or put a secret that both programs already know into
`FromSharedSecret` instead.

`isInitiator` is `true` in one of the programs and `false` in the other. `FromSharedSecret` lets
each side send 32 random bytes and mixes them into the keys. So each connection has new keys, even
if the secret stays the same for years. (There is also a constructor that takes the keys directly.
It doesn't do this, so give it new keys for every connection.)

After that, use the `EncryptedStream` like any [stream](../system/use-streams.html). It cuts the
data into blocks of up to 16 KB and encrypts each one with its own nonce. If a block was changed,
lost, repeated or arrived in the wrong order, `Read` throws an `IOException`:

<!-- sample: samples/CryptoErrors.cs record-refused -->
```csharp
// A changed byte anywhere in a record: Read throws IOException.
byte[] changed = wireBytes.AsSpan().ToArray();
changed[30] ^= 0x80;
Exception? error = ReadAll(changed, keyB, ivB, keyA, ivA);
```

Dispose the stream at the end, or call `Shutdown`. This sends a last block that says "finished", and
the other side's `Read` then returns 0. If the connection ends without it, `Read` throws, because
somebody may have cut off the end of the data.

<a id="what-isnt-here"></a>

## What isn't here

| In .NET | Here |
|---|---|
| `Rfc2898DeriveBytes` (PBKDF2), for storing passwords | not available. `HKDF` isn't a replacement: it is only for secrets that are already random |
| `SHA1`, `MD5` | not available. For new hashes use `SHA256`. To compare with a published SHA-1 or MD5 value, there is nothing yet |
| `Aes` with CBC or ECB, `TripleDES` | not available. `AesGcm` and `ChaCha20Poly1305` also notice changes, which CBC alone doesn't |
| `ECDiffieHellman` | `X25519`. Key agreement with P-256 exists only inside TLS |
| `RSA.SignData`, `ECDsa.SignData`, `RSA.Encrypt` | not available: `RSA` and `ECDsa` only check signatures |
| `SHA3_256`, `Kmac`, `MLKem` | not available |

If you build your program for .NET (`ZeroTarget=dotnet`, see [Build for
.NET](../platforms/build-for-dotnet.html)), it uses .NET's own cryptography. Only `X25519` and
`EncryptedStream` still come from this library.

## How it works

Everything here is ordinary C#, and the same code runs on every target.

Its speed never depends on the secret data. This matters because other programs on the same machine
can sometimes measure how long an operation takes, or which memory it used. AES is usually written
with tables, and reading them leaves such traces. The code here has no tables. It computes four
blocks at once with simple bit operations instead, which costs some speed. It doesn't use the
processor's AES instructions, because a Zero program doesn't check at run time which instructions
the processor has.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `samples/Crypto.cs` checks the code against the standards' own test vectors: FIPS 180-4, RFC 4231,
  5869, 7748 and 8439, the GCM specification, and the TLS 1.3 handshake recorded in RFC 8448.
- `samples/CryptoErrors.cs` checks that changed data is refused.
- `scripts/crypto-fuzz` compares the results with .NET's on random input.
- QEMU's UEFI firmware has a random source with a `virtio-rng` device, or a CPU with RDRAND.
