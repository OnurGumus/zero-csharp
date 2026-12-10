---
title: Limits
index: 6
---

# Limits

Will my .NET code port? Most of the C# language does: classes, structs, generics, interfaces,
records, pattern matching, lambdas, spans, `async` and `await`. What's gone is the runtime under it
and most of the base class library. This page lists what doesn't work and what to use instead, then
the known issues. [What works as in .NET](what-works.html) shows the parts that work with details
worth knowing, and [What to use instead](../from-dotnet/what-to-use-instead.html) maps .NET's
libraries to `lib/`'s.

## What doesn't work

| In .NET | Here | Instead |
|---|---|---|
| The garbage collector | Nothing allocated with `new`, boxing or `+` is freed: the program leaks | Fine for a short program; [arenas](memory.html) when it matters, or [`NativeMemory`](#nativememory) for a block you free yourself |
| `try`/`catch` | A `throw` is caught only by [`Catch.Run`](../how-to/errors/recover-from-errors.html); `catch` blocks never run, nor the `finally` blocks and `using` disposals between the `throw` and `Catch.Run` | `Catch.Run`, or errors returned as values ([unions](what-works.html#unions)) |
| Reflection, `Type.Name`, `Activator` | A `Type` only compares; a class without its own `ToString` prints `object` | Source generators: `JsonSerializer`'s and `XmlSerializer`'s work that way ([Turn objects into JSON and back](../how-to/text/serialize-json.html)) |
| `Thread`, `Thread.Sleep` | No `Thread` class | [`Parallel.For`](../how-to/concurrency/run-in-parallel.html), `Task.RunOnThread`, and `Fiber.Sleep` or `await Task.Delay` on [fibers](../how-to/concurrency/use-fibers.html) |
| The thread pool | `Task.Run` starts a fiber on the same thread | [Use async and await](../how-to/concurrency/use-fibers.html#use-async-and-await) |
| Generic variance (`IEnumerable<string>` as `IEnumerable<object>`) | The cast or call stops the program with a message saying so; array covariance works | Convert explicitly, or use the exact type |
| Boxing a `Nullable<T>` (`object o = (int?)5`) | Stops the program | Keep it unboxed; test `HasValue` |
| `Random`, `Random.Shared` | `Random` is a struct with .NET's method names; `new Random()` gives the same numbers on every run, and there is no `Shared` | Pass it by `ref`; `Random.FromClock()` for numbers that change ([Use the clock and random numbers](../how-to/system/use-the-clock-and-random-numbers.html)) |
| `HttpClient` | Not there | [`SslStream`](../how-to/network/use-https.html) over a `TcpClient` |
| `PriorityQueue`, `LinkedList`, `SortedDictionary` | Not there; `List<T>`, `Dictionary`, `HashSet<T>`, `Queue<T>` and `Stack<T>` are | `ArenaPriorityQueue`, `ArenaLinkedList` ([Choose a collection](../how-to/memory/choose-a-collection.html)) |
| LINQ | Not there | [`lib/Seq.cs`](../how-to/memory/query-data.html), which allocates nothing |
| `Avx2.IsSupported` checked at run time | A constant, decided when building | `ZeroInstructionSet` (`-m`): [Use SIMD](../how-to/speed/use-simd.html) |
| Time zones other than the system's | No time zone database | UTC and the local zone ([Work with dates and times](../how-to/system/work-with-dates-and-times.html)) |
| `Console.ForegroundColor`, cursor positions | Not there | Escape sequences, or the screen APIs of DOS, UEFI and the C64 |
| NuGet packages for .NET | Refused: they need .NET's libraries | Zero libraries ([Create a library](../how-to/libraries/create-a-library.html)), or C libraries ([Call C libraries](../how-to/platforms/call-c-libraries.html)) |

Some things compile and run, but differently:

- **A struct of your own that overrides only `Equals(object)` allocates when compared.** A struct's
  default `Equals` compares field by field, as in .NET, and `EqualityComparer<T>` (so `Dict` and
  `ArenaHashSet` keys) uses a struct's own `Equals` and `GetHashCode`, without boxing. But a struct
  that overrides `Equals(object)` without implementing `IEquatable<T>` is handed a real box each
  time, which nothing frees outside an object scope. Implement `IEquatable<T>`.
- **`"n=" + 5`, `ToString()` and `string.Format` allocate a string that's never freed.** Fine once;
  in a loop, `Console.WriteLine($"n={5}")` writes without a string, and `Str.Format(arena, $"...")`
  makes one in an arena ([Format text](../how-to/text/format-text.html)).
- **A null dereference or an integer division by zero** throws, as in .NET, on Linux, macOS, Android
  and Windows once a `Catch.Run` has run (a division by zero only on x64); before that, and on UEFI
  and WebAssembly, it ends the program ([Recover from errors](../how-to/errors/recover-from-errors.html#null-references-and-division-by-zero)).
- **`lib/` stops the program for a mistake in its use**, such as a mark restored out of order, and
  throws for a failure of the outside world, such as a missing file
  ([Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html)).

Each target adds limits of its own: one thread and no fibers on WebAssembly, one thread on DOS and
UEFI, 50 KB for everything on the C64. [Targets](targets.html) says which.

## What works

These work as in .NET, with .NET's names and results:

- **The language:** classes, structs, generics, virtual and interface calls, default interface
  methods, static abstract members ([choosing how to dispatch](what-works.html#choosing-how-to-dispatch)),
  [records](what-works.html#records), [unions](what-works.html#unions),
  [extension members](what-works.html#extension-members), delegates and lambdas, `async` and
  `await`, [indices and ranges](what-works.html#indices-and-ranges), and
  [casts](what-works.html#casts-and-variance) and boxing.
- **Statics:** static fields of every type, and static constructors, which run once even when
  several threads reach a type at once.
- **Strings and text:** `string`, `StringBuilder`, .NET's format strings and parsing, `char`'s
  Unicode methods, `Encoding`, about 80 cultures with their casing and collation
  ([Strings without a GC](strings.html)).
- **Numbers:** `Math`, `MathF`, `decimal`, `Half`, `BitOperations`, `BitArray`
  ([Half and bits](what-works.html#half-bitoperations-and-bitarray)), `BinaryPrimitives`, hex and
  Base64 ([Binary formats](what-works.html#binary-formats-hex-and-base64)), `System.Numerics` and
  `TensorPrimitives` ([below](#system.numerics)), `Vector128<T>` ([Use SIMD](../how-to/speed/use-simd.html)),
  and `Tensor<T>` ([Work with tensors and matrices](../how-to/speed/use-tensors.html)).
- **Comparing and hashing:** `IEquatable<T>`, `IComparable<T>`, `EqualityComparer<T>.Default`,
  `Comparer<T>.Default` and `HashCode`, without boxing ([Comparers](what-works.html#comparers)).
- **Collections:** `List<T>`, `Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>` and `Stack<T>`
  ([Choose a collection](../how-to/memory/choose-a-collection.html)).
- **Dates and times:** `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`,
  `TimeZoneInfo.Local`, `Stopwatch`, and `Guid`
  ([Work with dates and times](../how-to/system/work-with-dates-and-times.html)).
- **The system:** files, paths, directories, streams, `Process`, sockets, `SslStream`, `Environment`,
  `OperatingSystem` and `CLong` ([OperatingSystem and CLong](what-works.html#operatingsystem-and-clong)).
- **Threads and tasks:** `Parallel.For`, `lock`, `Interlocked`, `Volatile`, `[ThreadStatic]`,
  `Task`, `ValueTask`, `CancellationToken`, `TimeProvider` and the timers, on fibers.
- **JSON and XML:** `Utf8JsonReader`, `Utf8JsonWriter`, `JsonSerializer` with a source-generated
  context, `XmlReader`, `XmlWriter`, `XmlDocument`, `XDocument` and `XmlSerializer`.
- **Interop:** `[DllImport]`, `[LibraryImport]`, function pointers, `[UnmanagedCallersOnly]` and
  [`NativeMemory`](#nativememory).
- **Diagnostics:** caller information and `Debug.Assert`
  ([Caller information](what-works.html#caller-information-and-debug.assert)).

## Known issues and workarounds

| Issue | Workaround |
|---|---|
| Non-baseline instruction sets (AVX2, FMA, dotprod) report `IsSupported == false` | Build with `ZeroInstructionSet` (`-m x86-64-v3` or `-m dotprod`) |
| Casts and interface calls that need generic variance stop the program | Not supported |
| macOS: Apple Silicon only; Intel Macs can't build programs | Build for `osx-arm64` on any machine |
| iOS: the simulator only, as console programs (no app bundle, no device) | [Build for Android and the iOS simulator](../how-to/platforms/build-for-android-and-ios.html) |
| Android: arm64 command-line programs only (no app) | The same page |
| Windows arm64 can't host a build; it runs programs built elsewhere | Build on Linux, Windows x64 or a Mac |
| The repository's `build.sh` runs on Linux and macOS; `build.ps1`, for Windows, is untested and uses bflat's zerolib | Use the SDK on Windows |
| DOS and RISC-V need the repository | `./build.sh --dos`, `./build.sh --riscv` |

## Errors from the compiler

Most of zerocore is a contract with the compiler, which looks types, methods and fields up by name
(`System.Runtime.TypeCast.CheckCastClass`, `String._stringLength`, ...). When one it needs is missing,
the build fails with "Expected type ... not found" or "Failed to load type ...", not with a C# error.
Those names can't be changed.

The SDK and `build.sh` pass bflat what zerocore needs. Calling bflat by hand, pass `--no-reflection`
(without it: "Failed to load type 'Internal.Metadata.NativeFormat.TypeDefinition'", because bflat
takes a library named `System.Private.CoreLib` for .NET's and looks for its reflection support) and
`-i <library>` for each library a `[DllImport]` names (without it: "Expected type
'Internal.Runtime.CompilerHelpers.InteropHelpers' not found", because bflat would bind the function
when it's first called, which needs runtime support zerocore doesn't have).

## Library details

### System.Numerics

`Complex`, `Vector2`, `Vector3`, `Vector4`, `Matrix3x2`, `Matrix4x4`, `Quaternion` and `Plane` have
.NET's members and conventions: row vectors (a point is transformed as `v * M`, so `A * B` applies
`A` first), right-handed projections with depth from 0 to 1, and .NET's `ToString` formats.

<!-- sample: samples/Numerics.cs camera -->
```csharp
// A camera at z = 5 looking at the origin sees it 5 units ahead,
// which is -Z in a right-handed view space.
var eye = new Vector3(0, 0, F(5));
var view = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY);
Check("CreateLookAt",
    Near(Vector3.Transform(Vector3.Zero, view), 0, 0, -5));

// A 90° field of view, square, drawing from 1 to 100 units away:
// the far plane lands at depth 1.
var projection = Matrix4x4.CreatePerspectiveFieldOfView(
    F(MathF.PI / 2), 1, 1, 100);
var clip = Vector4.Transform(new Vector3(0, 0, -100), projection);
Check("CreatePerspectiveFieldOfView",
    Near(clip.Z / clip.W, 1, 1e-6) && projection.M34 == -1);
```

`Complex` has the arithmetic, `Abs`, `Sqrt`, `Exp`, `Log`, `Pow` and the trigonometric and
hyperbolic functions, with .NET's branch cuts:

<!-- sample: samples/Numerics.cs complex -->
```csharp
var a = new Complex(D(1), D(2));
var b = new Complex(D(3), D(-4));
Check("+ - * /", a + b == new Complex(4, -2)
    && a * b == new Complex(11, 2) && Near(a / b, -0.2, 0.4));
Check("Sqrt of a negative", Complex.Sqrt(-4) == new Complex(0, 2));
// e^(iπ) = -1, up to the rounding of π.
Check("Euler", Near(Complex.Exp(Complex.ImaginaryOne * Math.PI), -1, 0));
Check("ToString", a.ToString() == "<1; 2>");
```

They differ from .NET in three ways:

- **They are plain structs.** .NET hands the vectors to the processor's SIMD registers; zero mode's
  compiler does that only for types marked `[Intrinsic]`, so here each operation is scalar code,
  which works on every target. Use `Vector128<T>` or `lib/Kernels.cs` for SIMD loops
  ([Use SIMD](../how-to/speed/use-simd.html)).
- **`Complex.Tan`, `Tanh` and `Atan` are more accurate.** .NET's formulas cancel near `Tan`'s poles
  (where its results are off in the fourth digit) and for `Atan` of small values; zerocore's don't,
  and agree with a 40-digit reference. Elsewhere the results agree with .NET's to within a few units
  in the last place. At infinity `Atan` gives the limit, (±π/2, 0), where .NET 10 gives NaN.
- **`ToString` uses the invariant culture**, as everything in zero mode does: `<1, 2.5>`, never `<1; 2,5>`.

`Math` also gained `Asin`, `Acos`, `Atan`, the hyperbolic functions and their inverses, `Cbrt`,
`Log(a, newBase)`, `IEEERemainder`, `Sign` and `CopySign`. They are built on the C math functions
every target already has (`atan2`, `exp`, `log`, `sqrt`, `pow`), to within 3 units in the last place
of .NET's. `scripts/numerics-fuzz` compares all of it with .NET on random values.

### TensorPrimitives

`System.Numerics.Tensors.TensorPrimitives` works on whole spans of `float`: element-wise arithmetic
(`Add`, `Multiply`, `MultiplyAdd`, ...), the math functions (`Exp`, `Sqrt`, `Tanh`, `Sigmoid`, ...),
reductions (`Sum`, `Dot`, `Norm`, `Max`, `IndexOfMax`, ...), `SoftMax`, `CosineSimilarity` and
conversions to and from `Half`. The names, overloads and argument checks are those of .NET's
System.Numerics.Tensors package, for `float`; .NET's generic overloads (`double`, the integers) are
not there.

<!-- sample: samples/Tensors.cs similarity -->
```csharp
// How alike two embeddings are: 1 for the same direction, 0 for
// unrelated, -1 for opposite.
float[] cat = { 0.9f, 0.1f, 0.4f }, kitten = { 0.8f, 0.2f, 0.5f };
float[] car = { -0.1f, 0.9f, -0.3f };
float close = TensorPrimitives.CosineSimilarity(cat, kitten);
float far = TensorPrimitives.CosineSimilarity(cat, car);
Check("CosineSimilarity", close > 0.98f && far < 0);
```

The destination can be an input, which does the operation in place, but it can't overlap one partly:

<!-- sample: samples/Tensors.cs inplace -->
```csharp
// The destination may be an input: this scales x in place.
float[] v = { 1, 2, 3, 4, 5 };
TensorPrimitives.Multiply(v, 10, v);
Check("in place", v[0] == 10 && v[4] == 50);
```

Element-wise arithmetic, the sums and the functions neural networks spend their time in (`Exp`,
`Sigmoid`, `Tanh` and `SoftMax`) work on 4 or 8 values at once: with NEON on arm64, and on x64 with
SSE2, which every x64 processor has, or AVX in a program built for it. On WebAssembly they run
simd128 code from `wasm/simd.c` that does what the SSE2 code does, so the results have the same bits
as an x64 build without `-m`. DOS and the microcontrollers run a scalar loop. Run on 1M floats, the four functions take 1.0–1.5× the time of
.NET's on arm64, and 1.2–1.7× with SSE2 (an x64 build under Rosetta, against .NET's own SSE code).

**On x64, AVX doubles the width.** Zero mode doesn't check the processor at run time, so it uses AVX
only in a program built for it: `-m x86-64-v3` with bflat, or with the SDK

```xml
<ZeroInstructionSet Condition="'$(ZeroTarget)' == 'linux-x64' or '$(ZeroTarget)' == 'win-x64'">x86-64-v3</ZeroInstructionSet>
```

Such a program needs AVX2 and FMA (Haswell, 2013, or newer); see [Use SIMD](../how-to/speed/use-simd.html).
Without it, the SSE2 code runs. arm64 needs nothing: NEON is always there.

- **Arithmetic gives the same bits** as .NET's and the plain loop's: each element is still one IEEE
  operation. Sums can differ in the last digits, since they add in another order, as .NET's do from
  one processor to another.
- **`Exp`, `Sigmoid`, `Tanh` and `SoftMax` are a few ulps from exact**, like .NET's, but exact near
  0, where .NET's `Tanh` is off by 6e-8 (`Tanh(-1e-30)` gives +5.96e-8). A block holding a NaN or a
  value whose result overflows or is subnormal goes to the scalar function, so those come out
  exactly.
- **The other functions** (`Log`, `Sin`, `Sinh`, ...) are `MathF`'s, one element at a time: as
  accurate as the target's C math library, within an ulp of exact with glibc, musl or Apple's, but
  about 3× slower than .NET's vectorized ones, which are up to 4 ulps off (and its `Sinh(-0)` gives
  -5.96e-8).
- **`SoftMax` subtracts the largest value first**, so large scores don't overflow (.NET's gives NaN
  above 88), and corrects for the rounding of that subtraction, so small probabilities keep their
  digits:

<!-- sample: samples/Tensors.cs softmax -->
```csharp
// Scores to probabilities. Large scores are fine: the largest is
// subtracted first, so e^x doesn't overflow.
float[] scores = { 1000, 1001, 1002 };
var p = new float[3];
TensorPrimitives.SoftMax(scores, p);
Check("SoftMax", Near(p[0], 0.09003057f) && Near(p[2], 0.66524096f)
    && Near(TensorPrimitives.Sum(p), 1));
```

`scripts/tensor-fuzz` compares all of it with .NET's package, on spans of every length up to 70.

The rest of .NET's float functions are there too, one element at a time with float's own formulas:
`SinPi`, `CosPi`, `TanPi`, `AcosPi` and the other `Pi` forms, `Exp2`, `Exp10`, `ExpM1`, `LogP1` and
their variants, `DegreesToRadians`, `Ieee754Remainder`, `ILogB`, `RootN`, `Average`, and
`MaxNumber`, `MinNumber` and their magnitude forms, which skip NaNs. `ExpM1`, `Exp2M1` and
`Exp10M1` work in double, so they keep their digits near 0, where `Exp(x) - 1` cancels.

`Tensor<T>`, `TensorSpan<T>` and the `Tensor` class build on these for tensors of any rank: see
[Work with tensors and matrices](../how-to/speed/use-tensors.html).

### NativeMemory

`NativeMemory.Alloc`, `AllocZeroed` and `Free` work as in .NET, on the target's `calloc` and `free`,
so they work on every target, the C64 included (where one block can't be larger than 65,520 bytes).
It is the one way to free memory by hand, for code shared with .NET that already does: a buffer
handed to C, or one whose size is known only when the program runs. In new code, prefer an
[arena](memory.html), which frees many blocks at once and catches mistakes with `Arena.DebugChecks`.

<!-- sample: samples/Core.cs native-memory -->
```csharp
// The attributes are for .NET's analyzers; zero mode ignores them.
[SupportedOSPlatform("linux"), SupportedOSPlatform("windows")]
[UnsupportedOSPlatform("browser")]
static bool AllocatesAndFrees(int count)
{
    unsafe
    {
        // SAFETY: items is freed once, after its last use.
        int* items =
            (int*)NativeMemory.Alloc((nuint)count, sizeof(int));
        for (int i = 0; i < count; i++)
            items[i] = i * 3;
        bool kept = true;
        for (int i = 0; i < count; i++)
            kept &= items[i] == i * 3;
        NativeMemory.Free(items);
        return kept;
    }
}
```

`calloc` zeroes what it returns, so `Alloc` hands out zeroed memory too, unlike .NET's. `Alloc(0)`
returns a valid pointer that `Free` takes, and `Free(null)` does nothing. A size the system can't
give throws `OutOfMemoryException`, as in .NET, which a waiting `Catch.Run` gets back; without one,
the program ends. A count times size that overflows ends the program, where .NET throws:

```text
NativeMemory: the size overflows
```

`Realloc` keeps a block's bytes, up to the new size, and may move it. What it adds isn't zeroed, as
in .NET: `realloc` doesn't say how large the block was.

`AlignedAlloc(size, alignment)` returns a block whose address is a multiple of `alignment`, which
must be a power of two, for a cache line or a page. Resize it with `AlignedRealloc` and free it
with `AlignedFree`, not `Realloc` or `Free`. `AlignedAlloc` is built on `calloc` too, so it works
on every target and zeroes its memory. An alignment that isn't a power of two ends the program, where .NET throws `ArgumentException`:

```text
NativeMemory: the alignment isn't a power of two
```

Nothing checks a block after it is freed: using it then, or freeing it twice, is the same mistake
it is in C. [Free memory yourself](../how-to/memory/free-memory-yourself.html) wraps a block in a struct
that frees it with `using`.

`[SupportedOSPlatform]`, `[UnsupportedOSPlatform]` and `[ConstantExpected]` are there for code
shared with .NET builds, whose analyzers read them. In zero mode they compile and do nothing.
