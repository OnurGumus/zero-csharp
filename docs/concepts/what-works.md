---
title: What works as in .NET
index: 7
---

# What works as in .NET

Most of the C# language and a good part of .NET's core types work in zero mode as they do in .NET,
with .NET's names and results. This page shows the ones whose details matter: what they cost here,
and where they differ. [Limits](limits.html) lists what doesn't work, and
[What to use instead](../from-dotnet/what-to-use-instead.html) maps .NET's libraries to what replaces
them.

## Records

Records work as in .NET, including the generated `ToString`:

<!-- sample: samples/Records.cs records -->
```csharp
public record struct Point(int X, int Y);

public record Person(string Name, int Age);

public record Employee(string Name, int Age, string Team) : Person(Name, Age);
```

<!-- sample: samples/Records.cs record-use -->
```csharp
var a = new Point(1, 2);
var b = new Point(Opaque(1), 2);
Point moved = a with { Y = 5 };
Console.WriteLine(a.ToString());     // Point { X = 1, Y = 2 }
Console.WriteLine(moved.ToString()); // Point { X = 1, Y = 5 }
```

## Extension members

Extension members compile to ordinary static methods, so they cost nothing at run time:

<!-- sample: samples/Core.cs extension-members -->
```csharp
public struct Vec
{
    public int X, Y;
}

public static class VecExtensions
{
    // Classic extension method: `this` on the first parameter.
    public static int Dot(this Vec a, Vec b) => a.X * b.X + a.Y * b.Y;

    // C# 14 extension block: properties and methods on a Vec value.
    extension(Vec v)
    {
        public int LengthSquared => v.Dot(v);
        public bool IsZero => v.X == 0 && v.Y == 0;
        public Vec Scale(int k) => new Vec { X = v.X * k, Y = v.Y * k };
    }

    // Static members, called as Vec.Zero and Vec.Of(1, 2).
    extension(Vec)
    {
        public static Vec Zero => default;
        public static Vec Of(int x, int y) => new Vec { X = x, Y = y };
    }

    // By reference: changes the caller's variable.
    extension(ref Vec v)
    {
        public void Translate(int dx, int dy)
        {
            v.X += dx;
            v.Y += dy;
        }
    }
}
```

<!-- sample: samples/Core.cs extension-calls -->
```csharp
Vec v = Vec.Of(Opaque(3), Opaque(4));
Check("extension method", v.Dot(Vec.Of(1, 1)) == 7);
Check("extension property", v.LengthSquared == 25);
Check("extension method in a block", v.Scale(2).LengthSquared == 100);
Check("static extension members", Vec.Zero.IsZero && !v.IsZero);
v.Translate(-3, -4);
Check("by-reference extension", v.IsZero);
```

## Unions

C# 15 **unions** work too. A union holds a value of one of the types it lists, and a `switch` on it
must handle each of them, which makes it the natural way to return an error:

<!-- sample: samples/Core.cs union-declaration -->
```csharp
public struct Parsed { public int Value; }
public struct BadChar { public int Position; }

// A ParseResult holds either a Parsed or a BadChar, and a switch on it must
// handle both.
public union ParseResult(Parsed, BadChar);
```

<!-- sample: samples/Core.cs union-function -->
```csharp
static ParseResult ParseNumber(string text)
{
    int value = 0;
    for (int i = 0; i < text.Length; i++)
    {
        char c = text[i];
        if (c < '0' || c > '9')
            return new BadChar { Position = i };
        value = value * 10 + (c - '0');
    }
    return new Parsed { Value = value };
}

static int ValueOrMinusOne(string text) => ParseNumber(text) switch
{
    Parsed p => p.Value,
    BadChar => -1,
};
```

A union keeps its value in a field of type `object`, so a struct value is boxed: each `Parsed` or
`BadChar` returned above is a heap allocation, about 24 bytes, that is never freed. That is fine for
an error that happens once, but not for a function called in a loop. There, write the union out by
hand: a struct marked `[Union]` that keeps its cases in its own fields, with a constructor and a
`TryGetValue` for each case. The compiler treats it as a union (`return new BadChar { ... }`
converts to it, and a `switch` takes it apart) without allocating anything.
[Build for the Commodore 64](../how-to/retro/build-for-c64.html#a-game) has one: a game's `Outcome`, made 50
times a second.

## Casts and variance

Casts to classes and interfaces work as in .NET, and a failed `(T)x` throws
`InvalidCastException`, which a [`Catch.Run`](../how-to/errors/recover-from-errors.html) gets back. Arrays are covariant, as in .NET:
a `string[]` is an `object[]`, and storing into it checks the element type.

You can pass a `List<string>` to a method taking `IEnumerable<object>` and call `Count()` or
iterate over it. The runtime looks for an exact implementation first, then checks the
interface's `out` and `in` parameters. This applies to implicit conversions between reference
types. Runtime casts and type tests that need generic variance can still stop the program.

On the Commodore 64, Commander X16 and Arduino Uno R4 this extra lookup is off by default
to save space. Set `<ZeroVariantDispatch>true</ZeroVariantDispatch>` in the SDK project
to include it, or use the exact interface type. On other native targets, set
`<ZeroVariantDispatch>false</ZeroVariantDispatch>` to omit it when all calls use exact types.

<!-- sample: samples/Casts.cs interface-checks -->
```csharp
object circle = Opaque(new Circle { Radius = 2 });
object rect = Opaque(new Rect { W = 3, H = 4 });
object square = Opaque(new Square { W = 5, H = 5 });
object plain = Opaque(new Plain());
object? nothing = Opaque(null);

Check("class implementing it directly", circle is IShape);
Check("second interface of a class", rect is IScalable);
Check("not implemented", !(circle is IScalable));
Check("unrelated class", !(plain is IShape));
Check("unrelated interface", !(rect is IUnrelated));
Check("null is never an instance", !(nothing is IShape));
Check("through the base class", square is IShape && square is IScalable);
Check("through another interface", circle is INamed && square is INamed);
```

## Half, BitOperations and BitArray

`Half`, `BitOperations` and `BitArray` work as in .NET. A `Half` rounds to the nearest value it can
hold, does its arithmetic in `float`, and prints the shortest text that reads back as the same value:

<!-- sample: samples/Bits.cs half -->
```csharp
Half pi = (Half)Opaque(3.14159f);
Check("float to Half rounds to nearest", (float)pi == 3.140625f);
Check("shortest text that reads back", pi.ToString() == "3.14");
Half product = (Half)Opaque(1.5f) * (Half)2.5f;
Check("arithmetic, rounded to Half", (float)product == 3.75f);
```

`BitOperations` uses the processor's own instructions where the target has them: clz, rbit and cnt
on arm64, bsr and bsf on x64, and lzcnt, tzcnt and popcnt with `-m x86-64-v3`. A `BitArray` packs 32
bits into each `int`; `foreach` over one boxes each `bool`, so index it in a hot loop:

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

## Binary formats, hex and Base64

`BinaryPrimitives` reads and writes numbers in a byte span in a given byte order, as file formats
and protocols store them. The span needn't be aligned. Every target is little-endian, so the
`LittleEndian` methods are a plain load or store; the `BigEndian` ones add a byte swap, one
instruction where the processor has it:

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

`Convert` has .NET's hex and Base64 methods. The ones that return a string or an array allocate it;
the `Try` ones write into a span you provide and allocate nothing. Text that isn't valid ends the
program where .NET would throw, or makes a `Try` method return false:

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

`System.Buffers.Text.Base64` encodes to and decodes from UTF-8 bytes, a piece at a time if the data
comes in pieces (`isFinalBlock: false`), and says how far it got with an `OperationStatus`.

## Comparers

`EqualityComparer<T>.Default` and `Comparer<T>.Default` work as in .NET, and the compiler picks
each `T`'s comparer when it builds the program, so they need no reflection. A struct that implements
`IEquatable<T>` or `IComparable<T>` is compared by a direct call to its own method, without being
boxed (which in zero mode would allocate memory that is never freed):

<!-- sample: samples/Core.cs equatable-struct -->
```csharp
public readonly struct Point : IEquatable<Point>
{
    public readonly int X, Y;
    public Point(int x, int y) { X = x; Y = y; }
    public bool Equals(Point other) => X == other.X && Y == other.Y;
    public override int GetHashCode() => HashCode.Combine(X, Y);
}
```

<!-- sample: samples/Core.cs default-comparers -->
```csharp
// The comparer for Point calls Point.Equals(Point): no boxing.
var points = EqualityComparer<Point>.Default;
long before = GC.GetTotalAllocatedBytes();
bool same = points.Equals(new Point(1, 2), new Point(1, 2));
bool different = points.Equals(new Point(1, 2), new Point(2, 1));
Check("IEquatable<T> struct, compared without allocating",
    same && !different && GC.GetTotalAllocatedBytes() == before);
```

Every primitive and `string` implements `IComparable<T>`; strings compare by character code (see
[What to use instead](../from-dotnet/what-to-use-instead.html#things-that-compile-but-behave-differently)).
Enums compare by their value, and `Nullable<T>` puts null first. Spans, `ArenaList<T>` and `RefList<T>`
sort with these comparers ([Choose a collection](../how-to/memory/choose-a-collection.html#sort-and-iterate)).

## Caller information and Debug.Assert

The caller-info attributes work as in .NET. The compiler passes constants from the call site, so
they cost nothing at run time:

<!-- sample: samples/Core.cs caller-info -->
```csharp
// The compiler fills in caller-info parameters with constants.
string? member = CallerMember();
int first = CallerLine();
int second = CallerLine();
Check("CallerMemberName", member == "Main");
Check("CallerLineNumber", first > 0 && second == first + 1);
Check("CallerFilePath", CallerFile()?.EndsWith("Core.cs") == true);
Check("CallerArgumentExpression", ArgumentText(first + 1) == "first + 1");
```

`Debug.Assert` and `Debug.Fail` are built on them. Where `DEBUG` is defined (the SDK defines it in
Debug builds), a failed assert ends the program with its condition and where it is:

<!-- sample: samples/Guards.cs debug-assert -->
```csharp
static int DebugAssert(int count)
{
    System.Diagnostics.Debug.Assert(count > 0, "the queue is empty");
    return count - 1;
}
```

```text
Debug.Assert failed: count > 0: the queue is empty
  in DebugAssert at Guards.cs:465
```

Where `DEBUG` isn't defined, as in Release builds, the compiler removes each call along with its
arguments. That is decided where the call is compiled, so the asserts are only in your own code:
`lib/` and zerocore come compiled without `DEBUG`, and their own checks are always on (see
[Memory without a GC](memory.html) for `Arena.DebugChecks`).

## Indices and ranges

`^1` counts from the end and `a..b` is a range, as in .NET. On a `Span<T>` or `ReadOnlySpan<T>` a
range is a `Slice`, with nothing copied. On a string or an array it allocates a copy, which in
zero mode is never freed (see [Memory without a GC](memory.html)), so slice `text.AsSpan()` instead
where you can:

<!-- sample: samples/Core.cs index-range -->
```csharp
int[] numbers = { 10, 20, 30, 40, 50 };
Span<int> span = numbers;
Check("^1 is the last element", span[^1] == 50 && span[^5] == 10);
Check("a span's range is a Slice", span[1..^1].Length == 3);
Check("open ends", span[..2][1] == 20 && span[3..][0] == 40);
int[] copy = numbers[1..3];       // a new array
copy[0] = 0;
Check("an array's range copies", copy.Length == 2 && numbers[1] == 20);
string text = Opaque("hello world");
Check("a string's range copies", text[6..] == "world");
Check("a span of a string doesn't",
    text.AsSpan()[..5].SequenceEqual("hello"));
Index last = ^1;
Range middle = 1..^1;
Check("Index and Range print as written",
    last.ToString() == "^1" && middle.ToString() == "1..^1");
Check("GetOffsetAndLength", middle.GetOffsetAndLength(5) == (1, 3));
```

`lib/`'s `ArenaList<T>` has no indexer, so `list[^1]` doesn't compile; `list.AsSpan()[^1]` does.

## OperatingSystem and CLong

Code that calls C picks what to do by system and processor, and passes C's `long`, whose size
changes with the system: 32 bits on Windows, 64 on Linux and macOS. zerocore answers as .NET
does. `OperatingSystem.IsWindows()`, `IsLinux()`, `IsMacOS()`, `IsAndroid()`, `IsWasi()` and
`IsOSPlatform("...")` ask the program's runtime, so they cost a call, not a constant.
`RuntimeInformation.ProcessArchitecture` is a constant on x64 and arm64.

`CLong` and `CULong` hold a C `long` and `unsigned long`. Their size is part of a struct's
layout and of a call's, so it is fixed when the program is built: the SDK compiles Windows and
UEFI programs against zerocore built with `-d LLP64`, where they are 32 bits.

<!-- sample: samples/Platform.cs clong -->
```csharp
// C: long labs(long value);
// safe: it takes and returns a number, nothing to point at.
[DllImport("libc")]
static safe extern CLong labs(CLong value);
```

On UEFI, DOS, the microcontrollers, the C64 and the X16, which aren't .NET's systems, every `Is`
method returns false, and the 6502's processor is `Architecture.Mos6502`, a name zero-csharp adds. The
iOS simulator answers as macOS. There are no `*VersionAtLeast` methods.

## Choosing how to dispatch

Interfaces and virtual methods both work, but they don't cost the same. An interface call the compiler
can't resolve at build time goes through a small cache per call site: a little slower than a virtual
call, and slower again at a site that sees more than four classes.

Generics with static abstract members avoid the question. They are resolved at compile time, one
specialized copy per struct type, with no allocation and no indirect call. That suits hot loops such as
per-format compute kernels:

<!-- sample: samples/VirtualTest.cs static-abstract -->
```csharp
public interface IArea<TSelf> where TSelf : struct, IArea<TSelf>
{
    static abstract string Name { get; }
    static abstract int Area(in TSelf shape);
}

public struct Rect : IArea<Rect>
{
    public int W, H;
    public static string Name => "Rect";
    public static int Area(in Rect r) => r.W * r.H;
}
```

<!-- sample: samples/VirtualTest.cs generic-call -->
```csharp
static void PrintArea<T>(in T shape) where T : struct, IArea<T>
{
    Console.Write(T.Name);
    Console.WriteLine($" area: {T.Area(in shape)}");
}
```
