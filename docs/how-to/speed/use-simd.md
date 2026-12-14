---
title: Use SIMD
index: 1
---

# Use SIMD

zerocore has two kinds of SIMD, under the names .NET gives them:

- **`Vector64<T>`, `Vector128<T>` and `Vector256<T>`**, with .NET's cross-platform operations
  (`+`, `Sqrt`, `Min`, `GreaterThan`, `Sum`, `LoadUnsafe`, ...). One source for every target.
- **The hardware intrinsics**, a subset: `AdvSimd`, `Dp` (SDOT) and `ArmBase` (`clz`, `rbit`) on
  arm64, and `Sse`, `Sse2`, `Avx`, `Avx2`, `Fma`, `X86Base`, `Lzcnt`, `Popcnt` and `Bmi1` on x64.
  One path per instruction set.

The compiler replaces each call with its instruction. What differs from .NET:

| .NET | Here |
|---|---|
| `IsSupported` is decided when the program starts, from the CPU it finds | It is decided at build time, from the `-m` flags: zero mode has no run-time CPU detection |
| `Vector<T>`, whose width is the machine's | Not there: write `Vector128<T>`, or `Vector256<T>` for 8 floats at a time |
| `Vector512<T>`, AVX-512 | Not there |
| Every hardware intrinsic | The ones listed above; others can be added ([below](#watch-out-for)) |

## Write it once with `Vector128<T>`

A loop written with `AdvSimd` runs on arm64 only, one with `Avx` on x64 only, and every other
target needs a scalar copy. `Vector128<T>` says what to do, not which instruction to use:

<!-- sample: samples/Vectors.cs portable -->
```csharp
// y = a * x + y, four floats at a time; the last few one by one.
static void ScaleAdd(float a, ReadOnlySpan<float> x, Span<float> y)
{
    int i = 0;
    for (; i + Vector128<float>.Count <= x.Length; i += 4)
    {
        Vector128<float> xs = Vector128.Create(x[i..]);
        Vector128<float> ys = Vector128.Create((ReadOnlySpan<float>)y[i..]);
        (a * xs + ys).CopyTo(y[i..]);
    }
    for (; i < x.Length; i++)
        y[i] = a * x[i] + y[i];
}
```

The same method compiles to each target's own code:

| Target | `Vector128<T>` | `Vector256<T>` |
|---|---|---|
| arm64 | NEON instructions | two NEON halves |
| x64 | SSE2 instructions | two SSE2 halves; AVX with `-m x86-64-v3` |
| WebAssembly, DOS, C64, microcontrollers | the operation's C# body, element by element: same answers, no speed-up | the same |

`Vector128.IsHardwareAccelerated` says which applies (a constant, like `IsSupported`). Each
operation answers as .NET 11's does on every target, including float details: `Min` and `Max`
order -0 below +0 and return NaN when either side is NaN, and conversions from float saturate.
`samples/Vectors.cs` runs every operation for each element type and checks the output against .NET's.

What's there: arithmetic and bitwise operators, comparisons (and their `All`/`Any` forms), `Abs`,
`Sqrt`, `Min`, `Max`, `Floor`, `Ceiling`, `Round`, `Truncate`, shifts, `ConditionalSelect`, `Sum`,
`Dot`, `ExtractMostSignificantBits`, the conversions between int and float types, `Create` in all its
forms, elements and halves, `As*`, and loads and stores (`LoadUnsafe`, `StoreUnsafe`, `CopyTo`).
What's not yet: `Shuffle`, `Narrow`, `Widen`, the math functions (`Exp`, `Log`, `Sin`, ...),
`FusedMultiplyAdd`, the `*Native` and saturating forms, the `IsNaN` family, `IndexOf`, and
`Vector512<T>`.

## Compute two N-body interactions at a time

Five bodies attract each other in ten distinct pairs. The scalar loop in
[`samples/NBody.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/NBody.cs)
takes a square root and divides for each pair. A fixed upper bound of five
still left ten scalar square roots per step in the macOS arm64 build.

Put two independent interactions in a `Vector128<double>`, called `Pair` in
the sample. For the first batch, the two lanes of `x` hold the Sun's
x-coordinate minus Jupiter's and the Sun's minus Saturn's. Do the same
for `y` and `z`. One vector square root and one vector division now give
both scale factors.

<!-- sample: samples/NBody.cs scale -->
```csharp
// Pair is Vector128<double>. Each lane holds a different interaction.
static Pair Scale(Pair x, Pair y, Pair z)
{
    Pair d2 = x * x + y * y + z * z;
    return Vector128.Create(Dt) / (d2 * Vector128.Sqrt(d2));
}
```

The sample packs positions and velocities once, outside the time loop.
Each step takes five batches. Number the Sun 0 and the planets 1 through 4
in order of distance from the Sun.

```text
              Batch 1   Batch 2   Batch 3   Batch 4   Batch 5
Low lane        0-1       0-3       1-2       1-3       2-3
High lane       0-2       0-4       3-4       1-4       2-4
```

The scalar loop updates each velocity in a particular order. Changing
that order can change the last bit of a sum. So the sample computes 3-4
in batch 3 and saves its contribution until after batch 5. On arm64,
`AdvSimd.Arm64.ZipLow`, `ZipHigh` and `DuplicateSelectedScalarToVector128`
rearrange the lanes. The same code uses `Vector128` operations on x64.

Choose the loop once before stepping. The scalar version works for any
body count and runs on targets without hardware vectors.

<!-- sample: samples/NBody.cs dispatch -->
```csharp
static void Advance(Body[] bodies, int steps)
{
    if (bodies.Length == 5 && Vector128.IsHardwareAccelerated)
        AdvanceFive(bodies, steps);
    else
        AdvanceScalar(bodies, steps);
}
```

With no arguments, the sample runs ten steps. On a machine with SIMD it
compares the two implementations bit for bit, checking every position and
velocity. On an Apple Silicon Mac the default runs the ordinary array
loop. Use `manual` for the hand-written `Vector128` pairs.

```bash
./build.sh --mac NBody
time bin/mac/NBody 50000000
time bin/mac/NBody 50000000 manual
```

Both runs print the initial energy `-0.169075164` and the final energy
`-0.169059907`. For Linux use `./build.sh NBody` and `bin/NBody`.

### Automatic vectorization on Linux, Windows, Apple Silicon and WebAssembly

In an ordinary C# or F# array loop, the length is often known at allocation
but unknown inside the method doing the work. The compiler finds a constant
allocation and emits a check at method entry. For five bodies LLVM can
unroll the inner loops and pair independent square roots and divisions.
The original method handles other lengths. The passes keep the order of
the floating-point operations and disable contraction.

On Linux and Windows, speed-optimized SDK executables for x64 and
arm64 use Clang when available. The sample builds do the same with
`./build.sh NBody`, `./build.sh --win NBody` or
`./build.sh --win-arm64 NBody`. The build adds a length check to
a private copy of the managed assembly. A matching call passes the
address of the first element to the vectorized function. Other lengths
and nonpositive step counts run the original method. The compiler keeps
the ordinary build if Clang cannot prove all array accesses are in bounds
or cannot produce packed operations. Executables with named
`UnmanagedCallersOnly` or `RuntimeExport` exports keep the ordinary build
so native code can still call those exports. F# supports both top-level
code and an explicit `[<EntryPoint>]`. Set `ZeroClang` to select a Clang
executable.

To inspect the first loop the Linux build vectorized, run the command
for your target after building the sample.

```bash
grep -E 'sqrtpd|divpd' bin/linux-x64/loops/NBody/optimized/loop.s
grep -E 'fsqrt|fdiv' bin/linux-arm64/loops/NBody/optimized/loop.s
```

Look for `sqrtpd` on x64 or `fsqrt` with a `.2d` operand on arm64. The
SDK keeps the assembly in `obj/Release/zero03/<target>/loops/loop.s`.
For Windows, replace `linux-x64` or `linux-arm64` in the sample paths with
`win-x64` or `win-arm64`. The build prints the target and `vectorized` when
it selects the optimized path.

On macOS arm64, `./build.sh --mac` and the SDK's speed-optimized native
builds on a Mac use Apple Clang at link time. The build reads managed IL,
translates eligible arithmetic and array operations to C, and redirects
direct calls to the first loop that produces packed instructions. The
wrapper updates the array in place. The build keeps the original method
if Clang cannot prove every array access safe for the chosen length.
No WebAssembly tools are needed. Debug, size-optimized and
cross-host SDK builds keep the regular bflat code.

To inspect the result of the sample build, run

```bash
grep -E 'fsqrt|fdiv' bin/mac/obj/NBody.link.o.loops.s
```

The `.2d` suffix means the instruction works on two doubles at once.
The sample argument `scalar` selects the scalar **source**, which can still
be vectorized. To see the original code, use the experiment below.

On WebAssembly, `./build.sh --wasm` and the SDK's `ZeroTarget=wasm`
build use NativeAOT-LLVM bitcode and emit `f64x2` instructions.

This applies to a narrow set of C# and F# methods like the sample's
`AdvanceScalar`. They take an array of structs containing only doubles
and an iteration count, update the array in place and use division and
`Math.Sqrt`. The compiler looks for one constant length from 3 through 8
and limits specialization to 512 bytes of array data. Other loops keep
the usual compilation path. On WebAssembly, look for `*.simd.ll` beside
the bitcode to see which methods were specialized.

For a controlled comparison, try the
[C# and F# N-body experiment](https://github.com/OnurGumus/zero-csharp/tree/master/scripts/nbody-autovec)
on Apple Silicon. It measures the same scalar loops with vectorization
enabled and disabled, then checks the result against the scalar sample.
The experiment uses a separate build step.

## Know what `IsSupported` means here

When bflat compiles for a target, it replaces `IsSupported` with `true` or `false` according to the
instruction sets that target's baseline and the `-m` flags include:

| Target | Without `-m` | With `-m` |
|---|---|---|
| arm64 | `AdvSimd` (NEON) and `ArmBase` are true; `Dp` is false | `-m dotprod`: `Dp` is true (ARMv8.2+, such as Apple M1 or Cortex-A76) |
| x64 | `Sse`, `Sse2`, `X86Base` are true; `Avx`, `Avx2`, `Fma`, `Lzcnt`, `Popcnt`, `Bmi1` are false | `-m x86-64-v3`: all are true (Haswell, 2013, or newer) |
| WebAssembly, DOS, C64, microcontrollers | all false (see below for WebAssembly) | not applicable |

Each check is a constant in the compiled program, not a test at run time. The other side of that: a
binary built with `-m x86-64-v3` assumes AVX2 and FMA. Zero mode doesn't detect
the CPU, so run it only on machines that have them.

## Pass the `-m` flag

With the .NET SDK, the project's `ZeroInstructionSet` property is passed as `-m`. The instruction set
depends on the target's architecture, so set it per target:

```xml
<PropertyGroup>
  <ZeroInstructionSet Condition="'$(ZeroTarget)' == 'linux-x64' or '$(ZeroTarget)' == 'win-x64'">x86-64-v3</ZeroInstructionSet>
  <ZeroInstructionSet Condition="'$(ZeroTarget)' == 'linux-arm64' or '$(ZeroTarget)' == 'osx-arm64'">dotprod</ZeroInstructionSet>
</PropertyGroup>
```

In the repository, `build.sh` passes the flag only to a few samples (Simd, Kernels, Llama and the
`*Avx` ones), in its `bflat_flags` function: `-m x86-64-v3` on x64 and `-m dotprod` on arm64. To
give your own sample SIMD, add its name to that line:

```bash
Simd | Kernels | Llama | TensorsAvx | QueriesAvx | Avx2Ops)
    if [ "$BFLAT_ARCH" = x64 ]; then echo -m x86-64-v3; else echo -m dotprod; fi ;;
```

`TensorPrimitives` (`System.Numerics.Tensors`) follows the same flags: its arithmetic, sums, `Exp`,
`Sigmoid`, `Tanh` and `SoftMax` use NEON on arm64, and on x64 SSE2, or AVX with `-m x86-64-v3`
(see [What works](../../concepts/limits.html#tensorprimitives)). `build.sh` builds its sample twice on
x64, as `Tensors` (SSE2) and `TensorsAvx`, so both paths are tested. `Seq`'s `Sum`, `Min` and `Max`
use the vectors too ([Query data](../memory/query-data.html#write-a-query)), tested with AVX2 as `QueriesAvx`.

`lib/` itself is built once as IL. Each program's build compiles the parts it uses for its own `-m`
flags, so one `BflatLib.dll` gives NEON code on arm64 and AVX2 code on x64.

## Write the paths

Test the instruction set you need, from the most specific to none, and keep a scalar path at the end.
`samples/Simd.cs` reports which path it compiled:

<!-- sample: samples/Simd.cs path -->
```csharp
Console.WriteLine(AdvSimd.Arm64.IsSupported
    ? "NEON (AdvSimd), 4 floats per instruction"
    : Fma.IsSupported ? "AVX + FMA, 8 floats per instruction"
    : "scalar (no SIMD ISA enabled)");
```

The vector loops themselves load through pointers (`AdvSimd.LoadVector128(a + i)`,
`Avx.LoadVector256(a + i)`), so data usually lives in an arena. Allocate it aligned:

<!-- sample: samples/Simd.cs aligned -->
```csharp
// 64-byte alignment: a full cache line, and aligned for any vector width.
float* a = arena.AllocArray<float>(N, align: 64);
float* b = arena.AllocArray<float>(N, align: 64);
if (a == null || b == null)
    return 1;
```

Alignment is per allocation in an arena, any power of two. 64 bytes is a full cache line, and aligned
for any vector width.

`Simd.cs` does its loads inside `unsafe` blocks, marks the functions that take raw pointers `unsafe`,
and states in a `<safety>` comment how many floats each pointer must cover.

## Use the ready-made kernels

`lib/Kernels.cs` has SIMD math for LLM inference, each with NEON, AVX2+FMA, WebAssembly simd128 and
scalar paths (and `DotI8` in 6502 assembly on the C64). Every
kernel handles any length: vector loops cover the bulk and a scalar loop the tail.

| Kernel | Does |
|---|---|
| `Dot(a, b, n)` | sum of `a[i] * b[i]` |
| `MatVec(y, W, x, rows, cols)` | `y[r] = dot(W[r, :], x)` for a row-major matrix |
| `DotI8(a, b, n)` | exact int8 dot product; values must be in [-127, 127] |
| `Exp(x, y, n)` | `y[i] = exp(x[i])`; `x` and `y` may be the same buffer |
| `Softmax(x, n)` | in place: `exp(x - max) / sum` |
| `Silu(x, n)` | in place: `x / (1 + exp(-x))` |
| `RmsNorm(y, x, weight, n, eps)` | `x / sqrt(mean(x^2) + eps) * weight` |
| `Kernels.Path` | `"NEON"`, `"AVX2+FMA"`, `"wasm simd128"` or `"scalar"` |

They take raw pointers and are `unsafe`: the caller guarantees each pointer covers `n` elements. The
Kernels sample uses an odd length on purpose, to exercise the scalar tails:

<!-- sample: samples/Kernels.cs buffers -->
```csharp
const int N = 1003; // odd on purpose: exercises the scalar tails
float* x = arena.AllocArray<float>(N, align: 64);
float* y = arena.AllocArray<float>(N, align: 64);
float* w = arena.AllocArray<float>(N, align: 64);
float* refv = arena.AllocArray<float>(N, align: 64);
```

<!-- sample: samples/Kernels.cs softmax -->
```csharp
// ---- Softmax ----
for (int i = 0; i < N; i++) { x[i] = Random(-20f, 20f); refv[i] = x[i]; }
Kernels.Softmax(x, N);
```

`DotI8` uses SDOT on arm64, which needs `-m dotprod`, and AVX2 on x64. `Exp` is Cephes' `expf`, and
clamps its input to [-87.33, 88.72], so results below 2^-126 come out as about 1.2e-38 instead of a
subnormal or 0. The Kernels sample checks it against libm over 2 million values and requires a
relative error below 4e-7.

## Build and run

Put [`samples/Simd.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Simd.cs) in a zero project's `Program.cs`, with the property above,
then `dotnet build -c Release` and run `bin/Release/zero03/<project>`: a Debug build isn't optimized,
which leaves its timings meaningless. In the repository:

```bash
./build.sh Simd Kernels
./run.sh Simd
./run.sh Kernels
```

Simd checks its SIMD dot product against the scalar one and times both; the README reports it 12x
faster on Apple Silicon. Kernels checks every kernel against a scalar or double-precision reference,
exits with the number of failed checks, and times softmax against scalar libm (7x faster on Apple
Silicon, per the README). `test.sh` checks only their exit codes, since timings vary.

## Watch out for

- **Only some hardware intrinsics exist.** zerocore declares the `AdvSimd`, `Avx` and other
  instruction-set operations that zerocore and `lib/` use. To add one, declare it in
  `zerocore/Intrinsics/` with the name and signature it has in .NET; the compiler does the rest.
  `Vector64`, `Vector128` and `Vector256` are written by `scripts/gen-vectors.py`: add their
  operations there.
- **zerocore doesn't mark methods `unsafe` for callers.** .NET 11 does, under the updated memory
  safety rules: `Vector128.LoadUnsafe` and `StoreUnsafe` need an `unsafe` block there and not here.
  Write the block, so the code builds on both.
- **WebAssembly also uses C kernels.** `Vector128<T>` runs its C# bodies there.
  Outside the small array loops above, null checks can prevent LLVM from
  vectorizing a loop by giving it an early exit. So `wasm/simd.c` holds simd128
  kernels for `TensorPrimitives` and `Kernels.cs`, and they call them when
  `System.Runtime.Intrinsics.Wasm.PackedSimd.IsSupported` (true only in the WebAssembly build).
  To vectorize your own code there, add a kernel to that file and call it with
  `[DllImport("*")]` behind the same check. Simd's own NEON and AVX paths have no WebAssembly path.
- **No SIMD on DOS.** DOS doesn't build Simd or Kernels: a 386 has no SIMD instructions.
- **UEFI works like the native targets.** The table above applies to `uefi-x64` and `uefi-arm64`.
  The firmware leaves AVX off, so `efi/start.c` turns it on before `Main`; without that, a
  `-m x86-64-v3` program would stop at its first AVX instruction. In QEMU, `run.sh --uefi` passes
  `-cpu max` or `-cpu host` so the emulated processor has AVX2 and FMA.
- **Time it with `Clock.Monotonic`.** It counts nanoseconds on a clock that only moves forward, on
  every target (see [Measure how long something takes](../system/work-with-dates-and-times.html#measure-how-long-something-takes)).

See also: the [`Kernels` reference](../../reference/kernels.html),
[What zero mode is](../../concepts/zero-mode.html), and [Limits](../../concepts/limits.html).
