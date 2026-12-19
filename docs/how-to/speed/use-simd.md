---
title: Use SIMD
index: 1
---

# Use SIMD

Imagine mixing two audio tracks. Keep track `y` at full volume and add
half of track `x`. Each output sample depends only on the two input samples
at the same position.

```text
position         0   1   2   3   4
track x          2   4   6   8  10
track y          1   1   1   1   1
0.5 * x + y      2   3   4   5   6
                 |-----------|   |
                  four at once   one left over
```

**SIMD** means a single instruction works on multiple data values. A
128-bit vector holds four 32-bit floats. The example below handles a group
of four, then uses an ordinary loop for the last sample. Try tracing it for
three samples. The first loop does nothing, but you still get the right mix.

You can express the operation with `Vector128<T>` or `Vector256<T>`, or
choose instructions for a specific processor with `Avx2` or `AdvSimd`.

The first way works here unchanged, on every target. The second needs one thing a .NET developer
doesn't expect. A program built with this SDK, in what these pages call
[zero mode](../../concepts/glossary.html#zero-mode), can't ask the processor what it supports
while it runs. So `Avx2.IsSupported` is decided when you build, and it is `false` unless the
project names that instruction set. [Below](#know-what-issupported-means-here) is how.

## Write it once with `Vector128<T>`

A loop written with `AdvSimd` runs on arm64 only, one with `Avx` on x64 only, and every other
target needs a scalar copy. `Vector128<T>` says what to do, not which instruction to use. This
method computes `y = a * x + y`, four floats at a time:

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

Called on ten floats, so the vector loop does eight and the scalar loop the last two:

<!-- sample: samples/Vectors.cs portable-call -->
```csharp
float[] x = new float[10], y = new float[10];
for (int i = 0; i < x.Length; i++)
{
    x[i] = i;
    y[i] = 100 - i;
}
ScaleAdd(2, x, y);
```

Printing `y` gives the same on every target:

```text
  100 101 102 103 104 105 106 107 108 109
```

The same method compiles to each [target](../../concepts/glossary.html#target)'s own code:

| Target | `Vector128<T>` | `Vector256<T>` |
|---|---|---|
| arm64 | NEON instructions (Arm's SIMD) | two NEON halves |
| x64 | SSE2 instructions | two SSE2 halves; AVX when the project [names `x86-64-v3`](#name-an-instruction-set-in-the-project) |
| WebAssembly, DOS, C64, microcontrollers | the operation's C# body, element by element: same answers, no speed-up | the same |

`Vector128.IsHardwareAccelerated` tells your code which row applies. Like `IsSupported`, it is a
constant fixed when you build.

Each operation answers as .NET 11's does on every target, including the float details: `Min` and
`Max` order -0 below +0 and return NaN when either side is NaN, and conversions from float
saturate.

What's there:

- arithmetic and bitwise operators, comparisons and their `All`/`Any` forms
- `Abs`, `Sqrt`, `Min`, `Max`, `Floor`, `Ceiling`, `Round`, `Truncate`, shifts,
  `ConditionalSelect`, `Sum`, `Dot`, `ExtractMostSignificantBits`
- the conversions between int and float types
- `Create` in all its forms, elements and halves, `As*`
- loads and stores: `LoadUnsafe`, `StoreUnsafe`, `CopyTo`

`Vector64<T>` and `Vector256<T>` work the same way.

What's not there yet, compared with .NET:

| .NET | Here |
|---|---|
| `Vector<T>`, whose width is the machine's | Not there: write `Vector128<T>`, or `Vector256<T>` for 8 floats at a time |
| `Vector512<T>`, AVX-512 | Not there |
| `Shuffle`, `Narrow`, `Widen` | Not yet |
| `Exp`, `Log`, `Sin` and the other math functions | Not yet; [`TensorPrimitives`](#libraries-that-follow-the-same-setting) and the [kernels](#use-the-ready-made-kernels) have `Exp` |
| `FusedMultiplyAdd`, the `*Native` and saturating forms, the `IsNaN` family, `IndexOf` | Not yet |

## Know what `IsSupported` means here

In .NET, `Avx2.IsSupported` is answered when the program starts, from the processor it finds. Here
the compiler replaces it with `true` or `false` when you build, from two things: what every
processor of the target's architecture has (its baseline), and what the project adds with
`ZeroInstructionSet`. The compiled program contains only the branch that was chosen.

| Target | On by default | What you can turn on |
|---|---|---|
| arm64 (including `uefi-arm64`) | `AdvSimd` (NEON) and `ArmBase` | `dotprod`: `Dp` (the dot-product instructions of ARMv8.2 and later, such as Apple M1 or Cortex-A76) |
| x64 (including `uefi-x64`) | `Sse`, `Sse2`, `X86Base` | `x86-64-v3`: `Avx`, `Avx2`, `Fma`, `Lzcnt`, `Popcnt`, `Bmi1` (Haswell, 2013, or newer) |
| WebAssembly | `PackedSimd` (simd128), used by the library's own C kernels ([Watch out for](#watch-out-for)) | nothing |
| DOS, C64, microcontrollers | nothing | nothing |

The other side of that: a program built with `x86-64-v3` assumes AVX2 and FMA everywhere it runs.
Zero mode doesn't check the processor, so run it only on machines that have them.

<a id="pass-the--m-flag"></a>

## Name an instruction set in the project

Set the `ZeroInstructionSet` property. The instruction set depends on the target's architecture,
so set it per target:

```xml
<PropertyGroup>
  <ZeroInstructionSet Condition="'$(ZeroTarget)' == 'linux-x64' or '$(ZeroTarget)' == 'win-x64'">x86-64-v3</ZeroInstructionSet>
  <ZeroInstructionSet Condition="'$(ZeroTarget)' == 'linux-arm64' or '$(ZeroTarget)' == 'osx-arm64'">dotprod</ZeroInstructionSet>
</PropertyGroup>
```

What changes when you build:

- On x64 with `x86-64-v3`, `Avx2.IsSupported`, `Fma.IsSupported` and the rest of that row become
  `true`, and `Vector256<T>` uses AVX instead of two SSE2 halves.
- On arm64 with `dotprod`, `Dp.IsSupported` becomes `true`.
- The library is compiled with your program, for the same instruction set, so its own vector code
  takes the faster paths too (next section).

The SDK passes the value to the compiler, [bflat](../../concepts/glossary.html#bflat), as its `-m`
option. It leaves it out on WebAssembly, the C64, the Commander X16 and the microcontrollers,
which have nothing to turn on.

<a id="libraries-that-follow-the-same-setting"></a>

### Libraries that follow the same setting

- **`TensorPrimitives`** (`System.Numerics.Tensors`): its arithmetic, sums, `Exp`, `Sigmoid`,
  `Tanh` and `SoftMax` use NEON on arm64, and on x64 SSE2, or AVX with `x86-64-v3`
  (see [What works](../../concepts/limits.html#tensorprimitives)).
- **`Seq`**'s `Sum`, `Min` and `Max` use the vectors too
  ([Query data](../memory/query-data.html#write-a-query)).
- **The kernels** [below](#use-the-ready-made-kernels).

The library ships once as IL. Each program's build compiles the parts it uses for its own
instruction set, so the same package gives NEON code on arm64 and AVX2 code on x64.

## Write the paths

`Vector128<T>` covers most loops. For an instruction it has no operation for, use the classes of
one processor family, under the names .NET gives them. A subset is there:

| Architecture | Classes |
|---|---|
| arm64 | `AdvSimd`, `Dp` (SDOT), `ArmBase` (`clz`, `rbit`) |
| x64 | `Sse`, `Sse2`, `Avx`, `Avx2`, `Fma`, `X86Base`, `Lzcnt`, `Popcnt`, `Bmi1` |
| WebAssembly | `PackedSimd`, for its `IsSupported` check |

The compiler replaces each call with its instruction. Test the instruction set you need, from
the most specific to none, and keep a scalar path at the end. The Simd sample reports which path
it compiled:

<!-- sample: samples/Simd.cs path -->
```csharp
Console.WriteLine(AdvSimd.Arm64.IsSupported
    ? "NEON (AdvSimd), 4 floats per instruction"
    : Fma.IsSupported ? "AVX + FMA, 8 floats per instruction"
    : "scalar (no SIMD ISA enabled)");
```

On x64 without `x86-64-v3` it prints the scalar line, because `Fma.IsSupported` is `false`.

These classes load through pointers (`AdvSimd.LoadVector128(a + i)`, `Avx.LoadVector256(a + i)`),
so the data usually lives in an [arena](../../concepts/glossary.html#arena), memory your program
allocates and frees itself. Allocate it aligned:

<!-- sample: samples/Simd.cs aligned -->
```csharp
// 64-byte alignment: a full cache line, and aligned for any vector width.
float* a = arena.AllocArray<float>(N, align: 64);
float* b = arena.AllocArray<float>(N, align: 64);
if (a == null || b == null)
    return 1;
```

Alignment is per allocation in an arena, any power of two. The sample does its loads inside
`unsafe` blocks, marks the functions that take raw pointers `unsafe`, and states in a `<safety>`
comment how many floats each pointer must cover
([unsafe and SAFETY comments](../../concepts/glossary.html#unsafe-and-safety-comments)).

## Use the ready-made kernels

The library's `Kernels` class has the SIMD math of LLM inference, each with NEON, AVX2+FMA,
WebAssembly simd128 and scalar paths (and `DotI8` in 6502 assembly on the C64). Every kernel
handles any length: vector loops cover the bulk and a scalar loop the tail.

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

They take raw pointers and are `unsafe`: the caller guarantees each pointer covers `n` elements.
The Kernels sample uses an odd length on purpose, to exercise the scalar tails:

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

Details:

- `DotI8` uses SDOT on arm64, which needs `dotprod`, and AVX2 on x64, which needs `x86-64-v3`.
- `Exp` is Cephes' `expf`. It clamps its input to [-87.33, 88.72], so results below 2^-126 come
  out as about 1.2e-38 instead of a subnormal or 0. The Kernels sample checks it against libm over
  2 million values and requires a relative error below 4e-7.

## Compute two N-body interactions at a time

This section shows `Vector128<double>` on a real loop. Five bodies (the Sun and four planets)
attract each other in ten distinct pairs. The scalar loop in
[`NBody.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/NBody.cs) takes a
square root and divides for each pair. A fixed upper bound of five still left ten scalar square
roots per step in the macOS arm64 build.

Put two independent interactions in a `Vector128<double>`, called `Pair` in the sample. For the
first batch, the two lanes of `x` hold the Sun's x-coordinate minus Jupiter's and the Sun's minus
Saturn's. Do the same for `y` and `z`. One vector square root and one vector division now give
both scale factors:

<!-- sample: samples/NBody.cs scale -->
```csharp
// Pair is Vector128<double>. Each lane holds a different interaction.
static Pair Scale(Pair x, Pair y, Pair z)
{
    Pair d2 = x * x + y * y + z * z;
    return Vector128.Create(Dt) / (d2 * Vector128.Sqrt(d2));
}
```

The sample packs positions and velocities once, outside the time loop. Each step takes five
batches. Number the Sun 0 and the planets 1 through 4 in order of distance from the Sun:

```text
              Batch 1   Batch 2   Batch 3   Batch 4   Batch 5
Low lane        0-1       0-3       1-2       1-3       2-3
High lane       0-2       0-4       3-4       1-4       2-4
```

The scalar loop updates each velocity in a particular order. Changing that order can change the
last bit of a sum. So the sample computes 3-4 in batch 3 and saves its contribution until after
batch 5. On arm64, `AdvSimd.Arm64.ZipLow`, `ZipHigh` and `DuplicateSelectedScalarToVector128`
rearrange the lanes. The same code uses `Vector128` operations on x64.

Choose the loop once, before stepping. The scalar version works for any body count and runs on
targets without hardware vectors:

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

The sample takes the number of steps as its first argument (ten without one). On a machine with
SIMD it compares the two implementations bit for bit, checking every position and velocity. On an
Apple Silicon Mac it runs the ordinary array loop by default; the argument `manual` selects the
hand-written `Vector128` pairs. With 50,000,000 steps both print the initial energy
`-0.169075164` and the final energy `-0.169059907`.

<a id="automatic-vectorization-on-linux-windows-apple-silicon-and-webassembly"></a>

## Let the compiler vectorize small array loops

For a narrow kind of method you don't need to write vectors at all: the build does it. The method
must:

- take an array of structs that contain only doubles, and an iteration count;
- update the array in place, using division and `Math.Sqrt`;
- be called with an array of one constant length from 3 through 8, at most 512 bytes of data.

The sample's `AdvanceScalar` is one. Inside such a method the array's length is unknown, but the
compiler finds the constant length where the array was allocated. It builds a copy of the method
for that length, in which LLVM can unroll the inner loops and pair independent square roots and
divisions. A check at method entry sends other lengths, and step counts of zero or less, to the
original method. The passes keep the order of the floating-point operations and don't fuse
multiplies and adds.

The build keeps the original method if Clang can't prove that every array access is in bounds, or
can't produce packed instructions. When it does select the optimized path, it prints the target
and `vectorized`. This works in C# and F#, with top-level code or an explicit `[<EntryPoint>]`.

| Target | When | How |
|---|---|---|
| Linux, Windows (x64, arm64) | speed-optimized executables, when a Clang is found | a length check is added to a private copy of the assembly; a matching call passes the address of the first element to the vectorized function |
| macOS arm64 | speed-optimized native builds on a Mac | Apple Clang at link time: the build translates the method's arithmetic and array operations to C and redirects direct calls to the first loop that produces packed instructions |
| WebAssembly | `ZeroTarget=wasm` | the [bitcode](../../concepts/glossary.html#nativeaot-llvm-and-the-bitcode-targets) build emits `f64x2` instructions |

Details:

- Set `ZeroClang` to choose the Clang executable.
- A program with named `UnmanagedCallersOnly` or `RuntimeExport` exports keeps the ordinary build,
  so native code can still call those exports.
- On a Mac, Debug, size-optimized and cross-host builds keep the ordinary code.
- To check the result, look in `obj/Release/zero03/<target>/loops/loop.s` for `sqrtpd` on x64, or
  `fsqrt` with a `.2d` operand on arm64. The `.2d` suffix means the instruction works on two
  doubles at once.
- On WebAssembly, `*.simd.ll` files beside the bitcode show which methods were specialized.

## How much faster

| What | Measured on | Speed-up |
|---|---|---|
| Simd sample: a float dot product of 4,096 elements, 200,000 times, NEON against the scalar loop | Apple Silicon, Release | 12x |
| Kernels sample: `Softmax` of 4,096 floats, 20,000 times, against a scalar loop over the C library's `expf` | Apple Silicon, Release | 7x |

Both samples print their own times and the ratio, so you can measure on your machine. Build with
`dotnet build -c Release`: a Debug build isn't optimized, which leaves its timings meaningless. To
try one, put [`Simd.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Simd.cs)
in a zero project's `Program.cs`, add the `ZeroInstructionSet` property
[above](#name-an-instruction-set-in-the-project), build, and run `bin/Release/zero03/<project>`. It checks its SIMD dot
product against the scalar one, then times both.

Time your own loops with `Clock.Monotonic`. It counts nanoseconds on a clock that only moves
forward, on every target (see
[Measure how long something takes](../system/work-with-dates-and-times.html#measure-how-long-something-takes)).

## Watch out for

- **Only some hardware intrinsics exist**: the classes in [Write the paths](#write-the-paths),
  and in them the operations the library itself uses. Others can be added
  ([In the zero-csharp repository](#in-the-zero-csharp-repository)).
- **The library doesn't mark methods `unsafe` for callers.** .NET 11 does, under the updated memory
  safety rules: `Vector128.LoadUnsafe` and `StoreUnsafe` need an `unsafe` block there and not here.
  Write the block, so the code builds on both.
- **WebAssembly needs C for real speed.** `Vector128<T>` runs its C# bodies there. Outside the
  small array loops above, null checks can stop LLVM from vectorizing a loop by giving it an early
  exit. So `TensorPrimitives` and `Kernels` call simd128 kernels written in C when
  `System.Runtime.Intrinsics.Wasm.PackedSimd.IsSupported`, which is true only in the WebAssembly
  build. To vectorize your own code there, write a C function
  ([Write C and assembly](../libraries/write-c-and-assembly.html)) and call it with
  `[DllImport("*")]` behind the same check. The Simd sample's NEON and AVX paths have no
  WebAssembly path.
- **No SIMD on DOS.** A 386 has no SIMD instructions, so the Simd and Kernels samples don't build
  for DOS.
- **UEFI works like the native targets.** The table above applies to `uefi-x64` and `uefi-arm64`.
  The firmware leaves AVX off, so the program's startup turns it on before `Main`; without that, an
  `x86-64-v3` program would stop at its first AVX instruction. In an emulator, give it a processor
  that has AVX2 and FMA.

See also: the [`Kernels` reference](../../reference/kernels.html),
[What zero mode is](../../concepts/zero-mode.html), and [Limits](../../concepts/limits.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of
[the repository](../../concepts/glossary.html#the-repository).

**Where the code is.** The vectors and intrinsics are in `zerocore/Intrinsics/`; the kernels in
`lib/Kernels.cs`. To add a hardware intrinsic, declare it in `zerocore/Intrinsics/` with the name
and signature it has in .NET; the compiler does the rest. `Vector64`, `Vector128` and `Vector256`
are written by `scripts/gen-vectors.py`: add their operations there. The WebAssembly simd128
kernels are in `wasm/simd.c`; add yours there and call it with `[DllImport("*")]` behind
`PackedSimd.IsSupported`. `efi/start.c` turns AVX on for UEFI, and `run.sh --uefi` passes QEMU
`-cpu max` or `-cpu host` so the emulated processor has AVX2 and FMA.

**Instruction sets in `build.sh`.** It passes `-m` only to a few samples, in its `bflat_flags`
function: `-m x86-64-v3` on x64 and `-m dotprod` on arm64. To give your own sample SIMD, add its
name to that line:

```bash
Simd | Kernels | Llama | TensorsAvx | QueriesAvx | Avx2Ops)
    if [ "$BFLAT_ARCH" = x64 ]; then echo -m x86-64-v3; else echo -m dotprod; fi ;;
```

`build.sh` builds the `TensorPrimitives` sample twice on x64, as `Tensors` (SSE2) and
`TensorsAvx`, so both paths are tested. `Seq`'s vector paths are tested with AVX2 as `QueriesAvx`.

**Tests.** `samples/Vectors.cs` runs every vector operation for each element type and checks the
output against .NET's. Simd checks its SIMD dot product against the scalar one; Kernels checks
every kernel against a scalar or double-precision reference and exits with the number of failed
checks. `test.sh` checks only Simd's and Kernels' exit codes, since timings vary. The speed-ups in
[How much faster](#how-much-faster) are the README's.

```bash
./build.sh Simd Kernels
./run.sh Simd
./run.sh Kernels
```

**N-body.** Build and time the two loops on a Mac:

```bash
./build.sh --mac NBody
time bin/mac/NBody 50000000
time bin/mac/NBody 50000000 manual
```

For Linux use `./build.sh NBody` and `bin/NBody`. The sample builds use the same automatic
vectorization as the SDK: `./build.sh NBody`, `./build.sh --win NBody`,
`./build.sh --win-arm64 NBody`, `./build.sh --mac` and `./build.sh --wasm`. To see the first loop
the build vectorized:

```bash
grep -E 'sqrtpd|divpd' bin/linux-x64/loops/NBody/optimized/loop.s
grep -E 'fsqrt|fdiv' bin/linux-arm64/loops/NBody/optimized/loop.s
grep -E 'fsqrt|fdiv' bin/mac/obj/NBody.link.o.loops.s
```

For Windows, replace `linux-x64` or `linux-arm64` with `win-x64` or `win-arm64`. The macOS build
needs no WebAssembly tools. The sample argument `scalar` selects the scalar source, which can
still be vectorized. To see the original code, use the
[C# and F# N-body experiment](https://github.com/OnurGumus/zero-csharp/tree/master/scripts/nbody-autovec)
on Apple Silicon. It measures the same scalar loops with vectorization on and off, then checks
the result against the scalar sample. It uses a separate build step.
