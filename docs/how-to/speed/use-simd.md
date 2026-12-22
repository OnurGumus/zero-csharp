---
title: Use SIMD
index: 3
---

# Use SIMD

You have a loop that does the same small calculation on thousands of numbers, and you want it to finish sooner.
Most processors have instructions that calculate four or eight numbers at once. This is called **SIMD**, for
"single instruction, multiple data". On this page you write one loop that uses them, see what it takes to make
it faster than an ordinary loop, and learn how to turn on the wider instructions of newer PCs.

You write it with the types .NET has for this, such as `Vector128<T>`. The same code builds for every
[target](../../concepts/glossary.html#target).

## What SIMD does

Take two audio tracks, stored as arrays of numbers. You want to add track `x` to track `y`, with `x` made
louder or quieter by a factor `a`. Every number of the result needs only the two numbers at the same place:

```csharp no-sample
for (int i = 0; i < x.Length; i++)
    y[i] = a * x[i] + y[i];
```

An ordinary loop calculates one place per round. But place 1 doesn't need the result of place 0, so the
processor could do several places in one step. That is what a SIMD instruction does. It works on a **vector**,
which here means a small fixed group of numbers. A 128-bit vector holds four `float`s, because a `float` has 32
bits:

```text
 place        0   1   2   3 | 4   5   6   7 | 8   9
 x            0   1   2   3 | 4   5   6   7 | 8   9
 y          100  99  98  97 |96  95  94  93 |92  91
            \_____________/  \_____________/  \____/
              one vector       one vector     too few for a vector:
              = one step       = one step     one by one
```

Ten numbers don't divide into groups of four. That is normal, and it is why a SIMD loop is almost always
two loops: one for the groups, and one for the few that are left.

## Write the loop

`Vector128<float>` is the type for four floats. You use `*` and `+` on it as on a single number, and each
operation works on all four:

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

Call it with ten numbers in each array and a factor of 2:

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

Afterwards `y` holds:

```text
  100 101 102 103 104 105 106 107 108 109
```

What the lines do:

- `Vector128<float>.Count` is 4, so the first loop runs while at least four numbers are left.
- `Vector128.Create(x[i..])` reads four numbers, starting at place `i`. `x[i..]` is the part of the
  [span](../../concepts/glossary.html#span) from `i` to the end.
- `a * xs + ys` is the calculation, four at a time.
- `CopyTo(y[i..])` writes the four results back.
- The second loop does the numbers that are left, here places 8 and 9. For an array of three numbers it does
  all the work, and the result is still right.

## Make it fast

The loop above is easy to read and can't go wrong, because every `[i..]` checks that the part exists. But
those checks take time, and here they cost more than the vectors save. These are the
times for 200,000 calls with 4,096 numbers each, on an Apple M2 Max, in a Release build:

| Version | Time |
|---|---|
| The ordinary loop, one number at a time | 272 ms |
| `ScaleAdd` above, with a span for each group | 392 ms |
| The version below, with one check before the loop | 77 ms |

So check once, before the loop, and then read and write without further checks. `LoadUnsafe` reads a vector from
a start address plus a number of places, and `StoreUnsafe` writes one:

```csharp no-sample
using System;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

static void ScaleAddFast(float a, ReadOnlySpan<float> x, Span<float> y)
{
    y = y[..x.Length]; // stops here if y is shorter than x
    ref float px = ref MemoryMarshal.GetReference(x);
    ref float py = ref MemoryMarshal.GetReference(y);
    int i = 0;
    for (; i + Vector128<float>.Count <= x.Length; i += 4)
    {
        unsafe
        {
            // SAFETY: i + 4 <= x.Length, and y is as long as x.
            var xs = Vector128.LoadUnsafe(ref px, (nuint)i);
            var ys = Vector128.LoadUnsafe(ref py, (nuint)i);
            (a * xs + ys).StoreUnsafe(ref py, (nuint)i);
        }
    }
    for (; i < x.Length; i++)
        y[i] = a * x[i] + y[i];
}
```

`MemoryMarshal.GetReference(x)` gives the place of the first number. After that nothing checks the
bounds, so a wrong loop condition would read memory that belongs to something else. That is what the
[`SAFETY` comment](../../concepts/glossary.html#unsafe-and-safety-comments) is for: it says why the loop stays
inside both arrays. Start with the first version, test it, and change to this one when you have measured that the
loop matters.

Always measure in a Release build (`dotnet run -c Release`). A Debug build isn't optimized, so its times say
nothing. `Stopwatch` works as in .NET.

### You may not need to write it

For common calculations the library already has SIMD loops. Look here first:

- [`TensorPrimitives`](use-tensors.html#math-on-plain-spans-tensorprimitives) does arithmetic, sums and `Exp` on whole
  spans.
- [`Seq`](../memory/query-data.html#write-a-query)'s `Sum`, `Min` and `Max` use vectors.
- [The math kernels](use-math-kernels.html) are the calculations of language models: dot products, matrix times vector,
  softmax.
- For loops over a few objects with `double` fields, [the build can do it by itself](vectorize-loops.html).

## What you can do with a vector

`Vector64<T>`, `Vector128<T>` and `Vector256<T>` hold 8, 16 and 32 bytes. They have:

| Group | Operations |
|---|---|
| Arithmetic and bits | the operators, shifts |
| Comparisons | per place, and `All` and `Any` for the whole vector |
| Math | `Abs`, `Sqrt`, `Min`, `Max`, `Floor`, `Ceiling`, `Round`, `Truncate` |
| One number from a vector | `Sum`, `Dot`, `ExtractMostSignificantBits` |
| Choosing per place | `ConditionalSelect` |
| Converting | between int and float types, and `As...` to see the same bits as another type |
| Making and splitting | all forms of `Create`, single elements, halves |
| Memory | `CopyTo`, `LoadUnsafe`, `StoreUnsafe` |

Each operation gives the answer .NET 11 gives, on every target. That includes the details of `float`: `Min` and
`Max` put -0 below +0, and return NaN when one side is NaN. A conversion from `float` that doesn't fit gives the nearest value
of the integer type.

These parts of .NET are missing:

| .NET | Here |
|---|---|
| `Vector<T>`, whose size depends on the machine | Not there. Write `Vector128<T>`, or `Vector256<T>` for eight floats |
| `Vector512<T>` and AVX-512 | Not there |
| `Shuffle`, `Narrow`, `Widen` | Not yet |
| `Exp`, `Log`, `Sin` and other math functions | Not yet. `TensorPrimitives` and the kernels have `Exp` |
| `FusedMultiplyAdd`, the `*Native` and saturating forms, `IsNaN` and its family, `IndexOf` | Not yet |

One small difference: in .NET 11, `LoadUnsafe` and `StoreUnsafe` must be in an `unsafe` block. Here the compiler doesn't ask for
it. Write the block anyway, as above, and the code builds on both.

## What each target makes of it

| Target | `Vector128<T>` | `Vector256<T>` |
|---|---|---|
| arm64 | One NEON instruction. NEON is Arm's name for its SIMD instructions | Two, one for each half |
| x64 | One SSE2 instruction. SSE2 is in every x64 processor | Two, or one AVX instruction if you [turn it on](#name-an-instruction-set-in-the-project) |
| WebAssembly, DOS, C64, microcontrollers | Ordinary code, one number after the other. The answers are the same, but it isn't faster | The same |

To choose a different loop on the last group, test `Vector128.IsHardwareAccelerated`. It is `true` where the vectors are real
instructions.

<a id="know-what-issupported-means-here"></a>

## The build decides which instructions are used

In .NET, a program looks at the processor when it starts. If the processor has AVX2, `Avx2.IsSupported` is true and the
program uses it.

A [zero program](../../concepts/glossary.html#zero-mode) doesn't look. The question is answered while you build. The compiler
replaces `IsSupported` and `IsHardwareAccelerated` with `true` or `false`, and leaves out the code that can't run. It says
`true` only for instructions that every processor of the target has, plus those you turn on in the project.

| Target | On without any setting | What you can turn on |
|---|---|---|
| x64 (also `uefi-x64`) | `Sse`, `Sse2`, `X86Base` | `x86-64-v3`: `Avx`, `Avx2`, `Fma`, `Lzcnt`, `Popcnt`, `Bmi1`. Intel processors have these since Haswell, from 2013 |
| `osx-arm64` | `AdvSimd` (NEON), `ArmBase` and `Dp` | |
| Other arm64 (also `uefi-arm64`) | `AdvSimd` (NEON) and `ArmBase` | `dotprod`: `Dp`, the dot-product instructions of ARMv8.2, for example in the Cortex-A76 |
| WebAssembly | `PackedSimd`, which only the library's own C code uses | nothing |
| DOS, C64, microcontrollers | nothing | nothing |

<a id="pass-the--m-flag"></a>
<a id="name-an-instruction-set-in-the-project"></a>

## Turn on AVX2 or dotprod in the project

Set the property `ZeroInstructionSet`. The names belong to one kind of processor, so give each target its own:

```xml
<PropertyGroup>
  <ZeroInstructionSet Condition="'$(ZeroTarget)' == 'linux-x64' or '$(ZeroTarget)' == 'win-x64'">x86-64-v3</ZeroInstructionSet>
  <ZeroInstructionSet Condition="'$(ZeroTarget)' == 'linux-arm64' or '$(ZeroTarget)' == 'osx-arm64'">dotprod</ZeroInstructionSet>
</PropertyGroup>
```

With `x86-64-v3`, `Vector256<T>` becomes one AVX instruction for eight floats, and `Avx2.IsSupported` and `Fma.IsSupported` are
`true`. The library is compiled together with your program, so its own loops use the wider instructions too.

**The program then needs such a processor.** It doesn't check, so on an older PC it stops at the first instruction the processor doesn't
know. Turn this on only if you know where the program will run.

On WebAssembly, the C64, the Commander X16 and the microcontrollers the setting is ignored, because there is nothing to turn on.

<a id="libraries-that-follow-the-same-setting"></a>
<a id="write-the-paths"></a>
<a id="use-the-ready-made-kernels"></a>
<a id="compute-two-n-body-interactions-at-a-time"></a>
<a id="let-the-compiler-vectorize-small-array-loops"></a>
<a id="automatic-vectorization-on-linux-windows-apple-silicon-and-webassembly"></a>
<a id="how-much-faster"></a>
<a id="watch-out-for"></a>

## Good to know for single targets

- **WebAssembly.** `Vector128<T>` gives the right answers but no speed. The library's `TensorPrimitives` and `Kernels` are fast there,
  because they call SIMD code written in C. You can do the same with a loop of your own
  ([Add C or assembly to a project](../libraries/write-c-and-assembly.html)). Call it with `[DllImport("*")]`, inside
  `if (PackedSimd.IsSupported)`. That is true only in a WebAssembly build. The class is in `System.Runtime.Intrinsics.Wasm`.
- **DOS.** The 386 has no SIMD instructions.
- **UEFI.** The computer starts with AVX turned off. The program turns it on before `Main`, so you have nothing to do. An emulator has
  to be given a processor with AVX2 and FMA.

## Where to go next

| What you want to do | Page |
|---|---|
| Use one special instruction that `Vector128<T>` doesn't have | [Use CPU-specific instructions](use-cpu-instructions.html) |
| Calculate dot products, matrices or softmax without writing the loop | [Use the math kernels](use-math-kernels.html) |
| Speed up a simulation with a few bodies | [Vectorize a loop over a few objects](vectorize-loops.html) |

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of
[the repository](../../concepts/glossary.html#the-repository).

- The vector types are in `zerocore/Intrinsics/`. `Vector64`, `Vector128` and `Vector256` are written by
  `scripts/gen-vectors.py`, so add operations there.
- `samples/Vectors.cs` runs every operation for each element type. Its expected output is .NET's.
- The SDK passes `ZeroInstructionSet` to [bflat](../../concepts/glossary.html#bflat) as `-m`. `build.sh` does that only for some
  samples, in its `bflat_flags` function. To give your own sample SIMD, add its name to this line:

  ```bash
  Simd | Kernels | Llama | TensorsAvx | QueriesAvx | Avx2Ops)
      if [ "$BFLAT_ARCH" = x64 ]; then echo -m x86-64-v3; else echo -m dotprod; fi ;;
  ```

- `build.sh` builds the `TensorPrimitives` sample twice on x64, as `Tensors` (SSE2) and `TensorsAvx`. `Seq`'s vector paths are tested
  with AVX2 as `QueriesAvx`.
- The WebAssembly SIMD code is in `wasm/simd.c`. Add yours there, and call it behind `PackedSimd.IsSupported`.
- `efi/start.c` turns AVX on for UEFI. `run.sh --uefi` passes QEMU `-cpu max` or `-cpu host`, so that the emulated processor has it.
