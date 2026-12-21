---
title: Bits and binary formats
index: 12
---

# Bits and binary formats

.NET's types for working with single bits and with the bytes of a file or a network message work
in [zero mode](zero-mode.html) too, with the same results. This page shows a short example of
each, and says which calls allocate. That matters here, because nothing collects garbage: an
object keeps its memory until the program ends, unless you free it with a tool such as a
[temporary scope](glossary.html#temporary-scope).

The examples come from a sample program with two small helpers. `Check` prints whether a
condition is true. `Opaque(x)` returns `x` in a way that the compiler can't see through, so it
can't calculate the result while it builds.

<a id="half-bitoperations-and-bitarray"></a>

## Store a fraction in 16 bits: Half

`Half` is a 16-bit floating-point number. It rounds to the nearest value it can hold, calculates
in `float`, and prints the shortest text that reads back as the same value:

<!-- sample: samples/Bits.cs half -->
```csharp
Half pi = (Half)Opaque(3.14159f);
Check("float to Half rounds to nearest", (float)pi == 3.140625f);
Check("shortest text that reads back", pi.ToString() == "3.14");
Half product = (Half)Opaque(1.5f) * (Half)2.5f;
Check("arithmetic, rounded to Half", (float)product == 3.75f);
```

## Count and find bits: BitOperations

`BitOperations` counts and finds bits, for example with `PopCount` and `LeadingZeroCount`. It
uses the processor's own instructions where the target has them. On arm64 those are `clz`, `rbit`
and `cnt`. On x64 they are `bsr` and `bsf`, and with `ZeroInstructionSet` set to `x86-64-v3` also
`lzcnt`, `tzcnt` and `popcnt`.

## Store many yes-or-no values: BitArray

`BitArray` holds many `true` or `false` values, 32 of them in each `int`. This example uses one
to find the prime numbers below 100:

<!-- sample: samples/Bits.cs bitarray -->
```csharp
// A sieve of Eratosthenes: bit i says whether i is prime.
var primes = new BitArray(100, true);
primes[0] = primes[1] = false;
for (int i = 2; i * i < 100; i++)
    if (primes[i])
        for (int j = i * i; j < 100; j += i)
            primes[j] = false;
int count = 0;
foreach (object? bit in primes)
    if (bit is true)
        count++;
Check("25 primes below 100", count == 25 && primes[97] && !primes[91]);

var odd = new BitArray(100);
for (int i = 1; i < 100; i += 2)
    odd[i] = true;
var oddPrimes = new BitArray(primes).And(odd);
Check("And", !oddPrimes[2] && oddPrimes[3] && !oddPrimes[9]);
```

`foreach` over a `BitArray` gives each value as an `object`, so it allocates once per value. In
code that runs often, use a `for` loop and `primes[i]`, which allocates nothing.

<a id="binary-formats-hex-and-base64"></a>

## Read and write numbers in a binary format

File formats and network protocols store numbers as bytes in a fixed order. **Little-endian**
puts the lowest byte first, and **big-endian** the highest. `BinaryPrimitives` reads and writes
both, in a [span](glossary.html#span), which is a view of a part of an array:

<!-- sample: samples/Bits.cs binary-primitives -->
```csharp
// A BMP file starts with "BM" and its size, little-endian.
ReadOnlySpan<byte> header = [0x42, 0x4D, 0x36, 0x00, 0x0C, 0x00];
Check("little-endian",
    BinaryPrimitives.ReadUInt16LittleEndian(header) == 0x4D42
    && BinaryPrimitives.ReadUInt32LittleEndian(header[2..]) == 0x000C0036);
Span<byte> packet = stackalloc byte[8];
BinaryPrimitives.WriteInt64BigEndian(packet, 0x0102030405060708);
Check("big-endian", packet[0] == 1 && packet[7] == 8);
Check("too short: TryRead says so",
    !BinaryPrimitives.TryReadInt32LittleEndian(header[..3], out _));
```

The number can start at any position in the span. Every target stores numbers little-endian
itself, so the `LittleEndian` methods only copy the bytes, and the `BigEndian` ones also reverse
them.

## Turn bytes into hexadecimal or Base64 text

`Convert` has .NET's methods for both:

<!-- sample: samples/Bits.cs hex-base64 -->
```csharp
byte[] data = { 0xDE, 0xAD, 0xBE, 0xEF };
Check("hex", Convert.ToHexString(data) == "DEADBEEF"
    && Convert.ToHexStringLower(data) == "deadbeef");
Check("from hex",
    Convert.FromHexString("deadBEEF") is [0xDE, 0xAD, 0xBE, 0xEF]);
Check("Base64", Convert.ToBase64String(data) == "3q2+7w==");
// Into a span: nothing allocated; whitespace is skipped.
Span<byte> decoded = stackalloc byte[16];
Check("Base64 into a span",
    Convert.TryFromBase64String("3q2+\n7w==", decoded, out int written)
    && written == 4 && decoded[3] == 0xEF);
```

The methods that return a string or an array allocate it. The `Try` methods write into a span
that you give them and allocate nothing. For text that isn't valid, a `Try` method returns
`false`, and the others throw as in .NET.

If Base64 data arrives in pieces, use `System.Buffers.Text.Base64`. It works on UTF-8 bytes,
takes `isFinalBlock: false` for every piece but the last, and returns an `OperationStatus` that
says how far it got.
