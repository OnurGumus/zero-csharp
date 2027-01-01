---
title: What works as in .NET
index: 5
---

# What works as in .NET

Most of the C# language and a good part of .NET's common types work in [zero
mode](../get-started/zero-mode.html) as they do in .NET, with the same names and results. This page first lists
them all. Then it shows the ones where you should know a detail, such as what they cost or where
they differ.

For the opposite question, [Limits](limits.html) lists what doesn't work. [What to use
instead](what-to-use-instead.html) says what replaces a .NET library.

One difference matters in every section below. Nothing collects garbage, so an object keeps its
memory until the program ends, unless you free it with a tool such as a [temporary
scope](../reference/glossary.html#temporary-scope). When this page says that something **allocates**, it means
that it takes such memory. **Boxing** is one way to allocate without writing `new`: it happens
when a number or a struct is stored in a variable of type `object`.

## The list

| Area | What works |
|---|---|
| Language | classes, structs, generics, [records](#records), [unions](#unions), [extension members](#extension-members), delegates and lambdas, `async` and `await`, [indices and ranges](#indices-and-ranges), [casts](#casts-and-variance), [enum names and events](#same-types) |
| Methods called through a type | virtual methods, interfaces, default interface methods, [static abstract members](#interfaces-and-static-abstract-members) |
| Static fields | every type of field, and static constructors, which run once even when several threads reach them together |
| Text | `string`, `StringBuilder`, format strings and parsing, `char`'s Unicode methods, `Encoding`, about 80 cultures with their sorting and upper and lower case ([Strings without a GC](../guides/text/strings.html)) |
| Numbers | `Math`, `MathF`, `decimal`, `Half`, `BitOperations`, `BitArray` ([Bits and binary formats](../guides/formats/bits-and-bytes.html)), [`BigInteger` and generic math](#same-types) |
| Many numbers at once | `System.Numerics` and `TensorPrimitives` ([Vectors, matrices and tensor math](../guides/speed/vectors-and-tensors.html)), `Vector128<T>` ([Use SIMD](../guides/speed/use-simd.html#use-simd)), `Tensor<T>` ([Work with tensors and matrices](../guides/speed/use-tensors.html)) |
| Bytes | `BinaryPrimitives`, hexadecimal and Base64 text ([Bits and binary formats](../guides/formats/bits-and-bytes.html#binary-formats-hex-and-base64)) |
| Comparing and hashing | `IEquatable<T>`, `IComparable<T>`, `HashCode`, [`EqualityComparer<T>.Default` and `Comparer<T>.Default`](#comparers) |
| Collections | `List<T>`, `Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>`, `Stack<T>` ([Choose a collection](../memory/collections/choose-a-collection.html)), and [sorted, linked, immutable, frozen and concurrent collections](#same-types) |
| Dates and times | `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`, `TimeZoneInfo.Local`, `Stopwatch`, and also `Guid` ([Work with dates and times](../guides/system/work-with-dates-and-times.html)) |
| Web addresses | [`Uri` and `UriBuilder`](#same-types) |
| The system | files, paths, directories, streams, `Process`, sockets, `SslStream`, `Environment`, [`OperatingSystem` and `CLong`](#operatingsystem-and-clong) |
| Threads and tasks | `Parallel.For`, `lock`, `Interlocked`, `Volatile`, `[ThreadStatic]`, `Task`, `ValueTask`, `CancellationToken`, `TimeProvider`, the timers |
| JSON and XML | `Utf8JsonReader`, `Utf8JsonWriter`, `JsonSerializer` with a source-generated context, `XmlReader`, `XmlWriter`, `XmlDocument`, `XDocument`, `XmlSerializer` |
| Calling C | `[DllImport]`, `[LibraryImport]`, function pointers, `[UnmanagedCallersOnly]`, `NativeMemory` ([Call C libraries](../guides/libraries/call-c-libraries.html#call-c-libraries), [Free memory yourself](../memory/collections/free-memory-yourself.html)) |
| Finding mistakes | [caller information and `Debug.Assert`](#caller-information-and-debug.assert) |

Files, sockets and threads aren't on every machine you can build for:
[Targets](../platforms/targets.html#what-works-where) says where they are.

The examples below come from the project's sample programs. Two small helpers appear in many of
them. `Check` prints whether a condition is true. `Opaque(5)` returns 5 in a way that the
compiler can't see through, so it can't calculate the example's result while it builds.

<a id="same-types"></a>

## Types that .NET's documentation describes

These types have .NET's names and give .NET's results, so this site doesn't explain them again. The
links go to .NET's documentation. The second column says what is different here, and names the missing
members that programs use most. A few rare ones are missing too. Using a missing member is a compile
error.

**All of them need a newer build than SDK 0.27.0.**

| Type | What is different here |
|---|---|
| [Immutable](https://learn.microsoft.com/en-us/dotnet/api/system.collections.immutable) and [frozen](https://learn.microsoft.com/en-us/dotnet/api/system.collections.frozen) collections | Old versions stay in memory until you free them ([Keep a collection that nobody can change](../memory/collections/choose-a-collection.html#keep-a-collection-that-nobody-can-change)). `ImmutableArray<T>` has no `AsMemory`, `As`, `CastArray` or `CastUp` |
| [`ConcurrentDictionary`, `ConcurrentQueue`, `ConcurrentStack`, `ConcurrentBag`](https://learn.microsoft.com/en-us/dotnet/api/system.collections.concurrent) | Each has one lock, so its threads take turns. A `foreach` first copies all the items, and so do `Keys` and `Values`. The copy isn't freed by itself |
| [`SortedDictionary`](https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.sorteddictionary-2), [`SortedSet<T>`](https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.sortedset-1) | They keep their items in an array. Adding or removing one moves all the items after it, which is slow in a very large collection. A range from `GetViewBetween` shares the set and reflects edits in either direction. |
| [`PriorityQueue`](https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.priorityqueue-2), [`LinkedList<T>`](https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.linkedlist-1) | `Remove` scans the heap. `UnorderedItems` is a live view in heap order. |
| [`Uri`](https://learn.microsoft.com/en-us/dotnet/api/system.uri), [`UriBuilder`](https://learn.microsoft.com/en-us/dotnet/api/system.uribuilder) | `IdnHost` converts Unicode labels to Punycode. It lacks full IDNA normalization and validation. [HttpClient](../guides/network/use-httpclient.html) accepts a base address and relative requests. |
| [`BigInteger`](https://learn.microsoft.com/en-us/dotnet/api/system.numerics.biginteger), which is `bigint` in F# | Each calculation makes a new array, which isn't freed by itself ([Calculate with large numbers](../memory/temporary/temporary-scopes-newer.html#count-the-digits-of-a-large-number)). The last digits of `Log` and `Log10` can vary with the platform math library. |
| [Generic math](https://learn.microsoft.com/en-us/dotnet/standard/generics/math), such as `INumber<T>` | The last digits of functions such as `Sin` and `Log` can differ. `Int128`, `UInt128`, `long.BigMul` and `ulong.BigMul` use 64-bit operations. Conversions between 128-bit integers and floating point can allocate temporary arrays. |
| [`Enum`](https://learn.microsoft.com/en-us/dotnet/api/system.enum) | Only the generic methods are there: `Enum.Parse<Color>(text)`, not `Enum.Parse(typeof(Color), text)`. Some targets don't know the names ([Limits](limits.html#the-language)) |
| [Events](https://learn.microsoft.com/en-us/dotnet/csharp/programming-guide/events/) and delegates with several handlers | Some targets allow only one handler ([Limits](limits.html#the-language)). F# can handle events, but has no `Event<'T>` to declare one |

These collections aren't there at all: `SortedList`, `OrderedDictionary`, `ReadOnlyCollection`,
`ReadOnlyDictionary`, `ObservableCollection` and `BlockingCollection`.

## Records

A record is a type that the compiler gives an `Equals`, a `ToString` and support for `with`. Both
kinds work as in .NET, `record` classes and `record struct`s, and one record can derive from
another:

<!-- sample: samples/Records.cs records -->
```csharp
public record struct Point(int X, int Y);

public record Person(string Name, int Age);

public record Employee(string Name, int Age, string Team) : Person(Name, Age);
```

`with` makes a copy with some values changed, and `ToString` prints the values:

<!-- sample: samples/Records.cs record-use -->
```csharp
var a = new Point(1, 2);
var b = new Point(Opaque(1), 2);
Point moved = a with { Y = 5 };
Console.WriteLine(a.ToString());     // Point { X = 1, Y = 2 }
Console.WriteLine(moved.ToString()); // Point { X = 1, Y = 5 }
```

In native zero mode each `ToString()` here leaves about 290 bytes on the heap.
If you only need the printed line, write the fields directly.
`Console.WriteLine($"Point {{ X = {a.X}, Y = {a.Y} }}")` prints the same text for `a`
without building a string.

Inside `Console.WriteLine($"...")`, write `{a.ToString()}` and not `{a}`. Without `ToString()`, a
record gives the compile error `CS0315`.

## Extension members

An extension member adds a method or a property to a type from outside it. C# has two ways to
write them, and both work: `this` on the first parameter, and the `extension` blocks of C# 14.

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

You call them as if they were members of `Vec`:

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

The compiler turns them into ordinary static methods, so they cost nothing extra when the program
runs.

## Unions

A union is a type of C# 15 that holds a value of one of the types it lists. A `switch` on it must
handle every one of them, or the compiler warns you. That makes a union a good way to return
either a result or an error, including in builds with [native exception handlers](limits.html#native-exception-handlers) disabled.

This `ParseResult` holds either the number that was read, or the position of the character that
isn't a digit:

<!-- sample: samples/Core.cs union-declaration -->
```csharp
public struct Parsed { public int Value; }
public struct BadChar { public int Position; }

// A ParseResult holds either a Parsed or a BadChar, and a switch on it must
// handle both.
public union ParseResult(Parsed, BadChar);
```

The function returns one or the other, and the caller's `switch` takes them apart:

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

**The cost.** A union keeps its value in a field of type `object`, so a struct in it is boxed.
Each `Parsed` or `BadChar` that this function returns allocates about 24 bytes, which aren't
freed. That is fine for an error that happens once, but not for a function that a loop calls all
the time.

For such a function, write the union yourself: a struct marked `[Union]`, with a field, a
constructor and a `TryGetValue` method for each case. The compiler treats it as a union, so
`return new BadChar { ... }` and `switch` still work, and nothing is allocated. [Write a
game for the Commodore 64](../platforms/c64/write-a-c64-game.html#a-union-that-doesnt-allocate)
shows the code of one, called `Outcome`, which the game makes 50 times a second.

## Casts and variance

Casts to classes and interfaces work as in .NET, and so do `is` and `as`:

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

When a cast such as `(Circle)x` fails, it throws `InvalidCastException`, which
you can [catch](../errors/recover-from-errors.html). An array of strings can
be used as an array of objects, as in .NET, and storing into it checks the type of the element.

**Passing a `List<string>` as an `IEnumerable<object>`** works too. C# allows this because every
string is an object; it is called generic variance. The method that gets the list can call
`Count()` on it or go through it with `foreach`. When the program calls such an interface, it
first looks for exactly that interface on the object, and then for one that fits by variance.

Two things about it differ from .NET:

- **A test or a cast at run time can stop the program.** If `x` is a `List<string>`, then
  `x is IEnumerable<object>` ends it with `Casts that need generic variance aren't supported`.
  Test for the exact type instead.
- **It is off by default on the Commodore 64, the Commander X16 and the Arduino Uno R4**, because
  the extra lookup takes space.

You can change the default in the project file. On those three targets, `true` adds the lookup:

```xml
<ZeroVariantDispatch>true</ZeroVariantDispatch>
```

On the other native targets, `false` leaves it out, which makes the program smaller. Do that only
when every call uses the exact interface type.

## Comparers

A `Dictionary` or a sort needs to compare values of type `T`. It uses
`EqualityComparer<T>.Default` or `Comparer<T>.Default`, which work as in .NET. The compiler
chooses the comparer for each `T` when it builds the program.

Give a struct that you use as a key an `IEquatable<T>`, as here. The comparer then calls your
method directly:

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

The sample's `AllocatedBytes()` reads `GC.GetTotalAllocatedBytes()` in zero mode.
On .NET it reads `GC.GetAllocatedBytesForCurrentThread()` so work on other
threads can't affect the measurement.

<!-- sample: samples/Core.cs default-comparers -->
```csharp
// The comparer for Point calls Point.Equals(Point): no boxing.
var points = EqualityComparer<Point>.Default;
long before = AllocatedBytes();
bool same = points.Equals(new Point(1, 2), new Point(1, 2));
bool different = points.Equals(new Point(1, 2), new Point(2, 1));
Check("IEquatable<T> struct, compared without allocating",
    same && !different && AllocatedBytes() == before);
```

If a struct overrides only `Equals(object)`, every comparison boxes a value first, and that
memory isn't freed.

Every number type and `string` implements `IComparable<T>`. Strings are compared by character
code, so `"Banana"` comes before `"apple"`, until you [choose a culture](../guides/text/compare-text.html#set-the-culture).
Enums are compared by their number, and `null` comes before every value. [Choose a
collection](../memory/collections/use-arena-collections.html#sort) shows how to sort.

## Caller information and Debug.Assert

A method can ask the compiler who called it, with attributes such as `[CallerMemberName]` on its
optional parameters. These work as in .NET. The compiler writes the answers into the call as
constants, so they cost nothing when the program runs:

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

`Debug.Assert` uses them to say what failed and where. If the condition is false, the program
ends:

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
  in DebugAssert at Guards.cs:1037
```

As in .NET, this happens only in Debug builds. In a Release build the compiler removes each call,
and the calculation of its arguments with it. The library's own checks don't use `Debug.Assert`,
so they stay in a Release build. [Catch arena
mistakes](../memory/checks/catch-arena-mistakes.html) lists the extra ones that a Debug build
turns on.

## Indices and ranges

`^1` is the last element, and `a..b` is the range from `a` up to but not including `b`, as in
.NET.

What a range costs depends on what you take it from. From a span, `span[1..3]` is a new view of
the same elements, and nothing is copied. From a string or an array, `text[1..3]` allocates a
copy. So write `text.AsSpan()[1..3]` when you only need to read the part:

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

The two slices `numbers[1..3]` and `text[6..]` leave 64 bytes together in this example.
Use a span to read a range. If you need a copy you can change without changing the
original, make it inside a [temporary scope](../memory/temporary/temporary-scopes.html).

Pass the array and text from the example above. After you change the first element
of the copy, the original still holds 20. Only the Boolean result leaves the scope.
This needs a build newer than SDK 0.27.0.

<!-- sample: sdk/test/fixtures/temporaryarrays/Program.cs copy -->
```csharp
static bool CheckCopy(int[] numbers, string text)
{
    using var scope = Temporary.Open();
    int[] copy = numbers[1..3];
    copy[0] = 0;
    return numbers[1] == 20 && copy[1] == 30 && text[6..] == "world";
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryarrays/Program.fs copy -->
```fsharp no-check reason="the temporary_arrays SDK test builds and runs it"
let checkCopy (numbers: int[]) (text: string) =
    use scope = Temporary.Open()
    let part = Range(Index.FromStart(1), Index.FromStart(3))
    let copy = RuntimeHelpers.GetSubArray(numbers, part)
    copy[0] <- 0
    numbers[1] = 20 && copy[1] = 30 && text.Substring(6) = "world"
```

In F#, import `System.Runtime.CompilerServices` for `RuntimeHelpers`. The Zero F# library
doesn't provide the usual slice syntax. `GetSubArray` uses the same exclusive end index
as a C# range. The temporary check supports this operation on arrays of `int`.

`ArenaList<T>`, the library's own list, has no indexer, so `list[^1]` doesn't compile. Write
`list.AsSpan()[^1]`.

## OperatingSystem and CLong

Code that calls C often has to know two things about the machine: which system it is, and how
large C's type `long` is. That is 32 bits on Windows, and 64 on Linux and macOS.

**The system.** `OperatingSystem.IsWindows()`, `IsLinux()`, `IsMacOS()`, `IsAndroid()`,
`IsWasi()` and `IsOSPlatform("...")` answer as in .NET. The iOS simulator answers as macOS. On
UEFI, DOS, the microcontrollers, the C64 and the X16, which .NET doesn't run on, every one of
them returns `false`. There are no `*VersionAtLeast` methods.

**The processor.** `RuntimeInformation.ProcessArchitecture` answers as in .NET. On the C64 and
the X16 it is `Architecture.Mos6502`, a value that .NET doesn't have.

**C's long.** Use `CLong` for a C `long` and `CULong` for an `unsigned long`. They have the right
size for the target you build for:

<!-- sample: samples/Platform.cs clong -->
```csharp
// C: long labs(long value);
// safe: it takes and returns a number, nothing to point at.
[DllImport("libc")]
static safe extern CLong labs(CLong value);
```

The size is fixed when the program is built. It is 32 bits for Windows and UEFI.

The system methods are real calls when the program runs. The processor is a constant on x64 and
arm64, so there the compiler can remove code that is for another processor.

<a id="choosing-how-to-dispatch"></a>

## Interfaces and static abstract members

Interfaces and virtual methods work as in .NET, but a call through them has a cost. The program
has to find out, while it runs, which class's method to call. An interface call that the compiler
can't settle when it builds is a little slower than a virtual call. It is slower again at a place
in the code that meets more than four classes. For most code this doesn't matter.

For a small method in a loop that runs millions of times, you can let the compiler choose the
method when it builds. Declare the methods as **static abstract** in the interface, and implement
it with structs:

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

Then write the code that uses them as a generic method. The compiler makes one copy of
`PrintArea` for `Rect`, which calls `Rect.Area` directly, and another copy for each other struct
you use it with. Nothing is allocated, and nothing is looked up when the program runs:

<!-- sample: samples/VirtualTest.cs generic-call -->
```csharp
static void PrintArea<T>(in T shape) where T : struct, IArea<T>
{
    Console.Write(T.Name);
    Console.WriteLine($" area: {T.Area(in shape)}");
}
```
