---
title: Limits
index: 6
---

# Limits

Will my .NET code port? Most of the C# language does: classes, structs, generics, interfaces,
records, pattern matching, lambdas, spans, `async` and `await`. What's gone is the .NET runtime
under it, and most of the base class library. [Zero mode](zero-mode.html) explains why, and is
worth reading first.

This page starts with the four limits every program meets. Then it lists every limit, grouped by
what you were trying to do, each with what to do instead, and ends with the limits of each
target. [What works as in .NET](what-works.html) shows the parts that work, with details worth
knowing, and [What to use instead](../from-dotnet/what-to-use-instead.html) maps .NET's
libraries to this one's.

## The four limits every program meets

**Nothing is freed for you.** There is no garbage collector, so what `new`, boxing and string
`+` make stays until the program ends. That is fine for a short program; for a long one,
[Memory without a GC](memory.html) shows how arenas free memory in groups.

**catch blocks don't run.** A `throw` ends the program, unless
[`Catch.Run`](glossary.html#catch.run) is waiting for it. `try` and `catch` compile, and
[Recover from errors](../how-to/errors/recover-from-errors.html) shows how to use `Catch.Run`
instead.

**Reflection is limited to types chosen at build time.** The SDK's experimental
[`Zero.Reflection`](../how-to/libraries/use-reflection.html) API is off by default.
[JSON serialization](../how-to/text/serialize-json.html) uses a source generator.

**Not all of the base class library is here.** The common `System` types are, with .NET's
names and results ([what works](#what-works)). For the rest, the library has its own types,
which [What to use instead](../from-dotnet/what-to-use-instead.html) lists.

<a id="what-doesnt-work"></a>

## Every limit, by what you were doing

Each row is one thing you would write in .NET, what happens here, and what to do instead.

### The language

| In .NET | Here | Instead |
|---|---|---|
| `System.Reflection`, `Type.Name`, `Activator` | A `Type` supports identity checks only | [Use reflection in zero mode](../how-to/libraries/use-reflection.html) for type names, properties, methods, constructors and F# union cases |
| Printing a class that has no `ToString` of its own | It prints `object` | Give the class its own `ToString` |
| An implicit conversion that needs generic variance, such as `IEnumerable<string>` to `IEnumerable<object>` | Interface calls through it work by default, except on the C64, the Commander X16 and the Uno R4 | On those three, [enable variant dispatch](what-works.html#casts-and-variance), use the exact type, or call `list.Cast<object>()` |
| A run-time cast that needs generic variance | Stops the program: not supported | Use the exact type, or `list.Cast<object>()` |
| Boxing a `Nullable<T>` (`object o = (int?)5`) | Stops the program | Keep it unboxed; test `HasValue` |
| A struct that overrides `Equals(object)` but doesn't implement `IEquatable<T>` | Each comparison makes a real box, which nothing frees outside an [object scope](glossary.html#object-scope) | Implement `IEquatable<T>` |

A struct's default `Equals` compares field by field, as in .NET. `EqualityComparer<T>`, and so
the keys of `Dict` and `ArenaHashSet`, uses a struct's own `Equals` and `GetHashCode` without
boxing.

### Memory

| In .NET | Here | Instead |
|---|---|---|
| The garbage collector frees what `new`, boxing and `+` make | Nothing is freed: the program leaks | Fine for a short program. [Arenas](memory.html) when it matters, or [`NativeMemory`](#nativememory) for a block you free yourself |

### Errors

| In .NET | Here | Instead |
|---|---|---|
| `try`/`catch` | A `throw` is caught only by [`Catch.Run`](../how-to/errors/recover-from-errors.html); `catch` blocks never run | `Catch.Run`, or errors returned as values ([unions](what-works.html#unions)) |
| `finally` blocks and `using` disposals between the `throw` and the handler | They don't run either | [Recover from errors](../how-to/errors/recover-from-errors.html) says what is skipped |
| A null dereference throws `NullReferenceException` | Throws, as in .NET, on Linux, macOS, Android and Windows, once a `Catch.Run` has run. WebAssembly checks in generated code. UEFI has no fault handler | On UEFI, check for null yourself ([Recover from errors](../how-to/errors/recover-from-errors.html#null-references-and-division-by-zero)) |
| An integer division by zero throws `DivideByZeroException` | The same as a null dereference, but on those four systems only on x64 | The same page |
| Misusing a library type, such as restoring an arena's mark out of order | The library stops the program | Fix the code: it is a bug ([Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html)) |
| A failure of the outside world, such as a missing file | The library throws, as .NET does | `Catch.Run` |

### Text, numbers and dates

| In .NET | Here | Instead |
|---|---|---|
| `"n=" + 5`, `ToString()` and `string.Format` | Each allocates a string that's never freed. Fine once; not in a loop | `Console.WriteLine($"n={5}")` writes without a string, and `Str.Format(arena, $"...")` makes one in an arena ([Format text](../how-to/text/format-text.html)) |
| `Console.ForegroundColor`, cursor positions | Not there | Escape sequences, or the screen APIs of DOS, UEFI and the C64 |
| Time zones other than the system's | No time zone database | UTC and the local zone ([Work with dates and times](../how-to/system/work-with-dates-and-times.html)) |
| `Avx2.IsSupported` checked at run time | A constant, decided when building: instruction sets beyond the baseline (AVX2, FMA, dotprod) report `false` | Name them in `ZeroInstructionSet` (`-m x86-64-v3` or `-m dotprod`): [Use SIMD](../how-to/speed/use-simd.html) |

### Files and the network

| In .NET | Here | Instead |
|---|---|---|
| `HttpClient` | Buffered requests and responses, up to four idle native connections per handler | [ZeroCSharp.Http](../how-to/libraries/optional-libraries.html#http-and-https) or [`SslStream`](../how-to/network/use-https.html) |

Files and sockets don't exist on every target: see [Targets](targets.html#what-works-where).

### Threads and async

| In .NET | Here | Instead |
|---|---|---|
| `new Thread(...)` | No `Thread` class | [`Parallel.For`](../how-to/concurrency/run-in-parallel.html) or `Task.RunOnThread` |
| `Thread.Sleep` | No `Thread` class | `Fiber.Sleep` or `await Task.Delay` on [fibers](../how-to/concurrency/use-fibers.html) |
| The thread pool | `Task.Run` starts a [fiber](glossary.html#fiber) on the same thread | [Use async and await](../how-to/concurrency/use-async-and-await.html) |

### Collections and libraries

| In .NET | Here | Instead |
|---|---|---|
| `PriorityQueue`, `LinkedList`, `SortedDictionary` | Not there. `List<T>`, `Dictionary`, `HashSet<T>`, `Queue<T>` and `Stack<T>` are | `ArenaPriorityQueue`, `ArenaLinkedList` ([Choose a collection](../how-to/memory/choose-a-collection.html)) |
| NuGet packages for .NET | Refused: they need .NET's libraries | Zero libraries ([Create a library](../how-to/libraries/create-a-library.html)), or C libraries ([Call C libraries](../how-to/platforms/call-c-libraries.html)) |

<a id="known-issues-and-workarounds"></a>

## Limits of each target

| Target | Limit | What to do |
|---|---|---|
| WebAssembly | One thread, no fibers | [Build for WebAssembly](../how-to/web/build-for-webassembly.html) has the full list |
| DOS | One thread | |
| DOS | Needs the repository: the SDK doesn't build for it | [Build for DOS](../how-to/retro/build-for-dos.html) |
| UEFI | One thread; fibers work | |
| UEFI | No fault handler: a null dereference isn't caught | Check for null yourself |
| Commodore 64 | 50 KB for program, heap and stack together | [Fit in 50 KB](../how-to/retro/fit-in-50-kb.html) |
| C64, Commander X16, Uno R4 | Variant interface calls are off by default | [Enable variant dispatch](what-works.html#casts-and-variance) |
| macOS | Apple Silicon only; Intel Macs can't build programs | Build for `osx-arm64` on any machine |
| iOS | The simulator only, as console programs (no app bundle, no device) | [Build for Android and the iOS simulator](../how-to/platforms/build-for-android-and-ios.html) |
| Android | arm64 command-line programs only (no app) | The same page |
| Windows arm64 | Can't host a build; it runs programs built elsewhere | Build on Linux, Windows x64 or a Mac |
| RISC-V | Needs the repository | [Build for microcontrollers](../how-to/platforms/build-for-microcontrollers.html#risc-v) |

[Targets](targets.html) has what works on each target, and how each is tested.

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
  which works on every target. Use `Vector128<T>` or the library's `Kernels` for SIMD loops
  ([Use SIMD](../how-to/speed/use-simd.html)).
- **`Complex.Tan`, `Tanh` and `Atan` are more accurate.** .NET's formulas cancel near `Tan`'s poles
  (where its results are off in the fourth digit) and for `Atan` of small values; the library's
  don't, and agree with a 40-digit reference. Elsewhere the results agree with .NET's to within a
  few units in the last place. At infinity `Atan` gives the limit, (±π/2, 0), where .NET 10 gives
  NaN.
- **`ToString` uses the invariant culture**, as everything in zero mode does: `<1, 2.5>`, never `<1; 2,5>`.

`Math` also gained `Asin`, `Acos`, `Atan`, the hyperbolic functions and their inverses, `Cbrt`,
`Log(a, newBase)`, `IEEERemainder`, `Sign` and `CopySign`. They are built on the C math functions
every target already has (`atan2`, `exp`, `log`, `sqrt`, `pow`), to within 3 units in the last place
of .NET's.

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
`Sigmoid`, `Tanh` and `SoftMax`) work on 4 or 8 values at once:

| Target | How |
|---|---|
| arm64 | NEON, always there |
| x64 | SSE2, which every x64 processor has, or AVX in a program built for it |
| WebAssembly | SIMD code written in C that does what the SSE2 code does, so the results have the same bits as an x64 build without `-m` |
| DOS, the microcontrollers | a scalar loop |

Run on 1M floats, the four functions take 1.0–1.5× the time of .NET's on arm64, and 1.2–1.7× with
SSE2 (an x64 build under Rosetta, against .NET's own SSE code).

**On x64, AVX doubles the width.** Zero mode doesn't check the processor at run time, so it uses AVX
only in a program built for it, with `-m x86-64-v3`. With the SDK:

```xml
<ZeroInstructionSet Condition="'$(ZeroTarget)' == 'linux-x64' or '$(ZeroTarget)' == 'win-x64'">x86-64-v3</ZeroInstructionSet>
```

Such a program needs AVX2 and FMA (Haswell, 2013, or newer); see [Use SIMD](../how-to/speed/use-simd.html).
Without it, the SSE2 code runs. arm64 needs nothing: NEON is always there.

How the results compare with .NET's:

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

The rest of .NET's float functions are there too, one element at a time with float's own formulas:
`SinPi`, `CosPi`, `TanPi`, `AcosPi` and the other `Pi` forms, `Exp2`, `Exp10`, `ExpM1`, `LogP1` and
their variants, `DegreesToRadians`, `Ieee754Remainder`, `ILogB`, `RootN`, `Average`, and
`MaxNumber`, `MinNumber` and their magnitude forms, which skip NaNs. `ExpM1`, `Exp2M1` and
`Exp10M1` work in double, so they keep their digits near 0, where `Exp(x) - 1` cancels.

`Tensor<T>`, `TensorSpan<T>` and the `Tensor` class build on these for tensors of any rank: see
[Work with tensors and matrices](../how-to/speed/use-tensors.html).

### NativeMemory

`NativeMemory` works as in .NET, on every target; what differs is in
[Free memory yourself](../how-to/memory/free-memory-yourself.html#what-differs-from.net).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- **Building:** the repository's `build.sh` runs on Linux and macOS; `build.ps1`, for Windows, is
  untested and uses bflat's zerolib. Use the SDK on Windows. DOS and RISC-V build with
  `./build.sh --dos` and `./build.sh --riscv`.
- **Checks against .NET:** `scripts/numerics-fuzz` compares `System.Numerics` and the new `Math`
  functions with .NET on random values. `scripts/tensor-fuzz` compares `TensorPrimitives` with
  .NET's package, on spans of every length up to 70.
- **Where the SIMD code is:** the library's `Kernels` is `lib/Kernels.cs`, and the WebAssembly
  simd128 kernels `TensorPrimitives` uses are in `wasm/simd.c`. With bflat, AVX is `-m x86-64-v3`.

### Errors from the compiler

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
