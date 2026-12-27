---
title: Make loops faster with SIMD
index: 3
---

# Make loops faster with SIMD

A processor can add or multiply several numbers with one instruction. This is called **SIMD**. A loop over a large
array of numbers can become several times faster with it. There are four ways to use it. Try them in this order:

1. [Call a ready method](#use-the-math-kernels), if one of the library's math kernels does what you need.
   `TensorPrimitives` has [many more](vectors-and-tensors.html).
2. [Write the loop with `Vector128<T>`](#use-simd). The same code builds for every target.
3. [Let the build do it](#vectorize-a-loop-over-a-few-objects) for a loop over a few objects.
4. [Use the instructions of one processor](#use-cpu-specific-instructions), when nothing else is fast enough.

## Use the math kernels

Neural networks spend nearly all their time in a few calculations: dot products, a matrix times a vector, and functions such as softmax. The
library has fast versions of them in one class, `Kernels`. (A "kernel" is a small calculation at the heart of a larger one.) You call them
like any method, and they use the processor's [SIMD](#use-simd) instructions where the target has them.

They are what the library's own [language model](run-a-language-model.html) runs on, but nothing in them is special to language models.

### Call one

Softmax takes a list of scores and turns them into probabilities: every result is between 0 and 1, and together they are 1. The highest score
gets the highest probability:

```csharp no-sample
using System;

float[] scores = [1, 2, 3];
unsafe
{
    // SAFETY: the pointer covers scores.Length floats.
    fixed (float* p = scores)
        Kernels.Softmax(p, scores.Length);
}
foreach (float s in scores)
    Console.WriteLine($"{s:F4}");
Console.WriteLine(Kernels.Path);
```

On an arm64 machine it prints:

```text
0.0900
0.2447
0.6652
NEON
```

`Softmax` writes the results over the scores. `Kernels.Path` says which instructions the program uses, and is useful when a program is slower
than you expected.

The kernels take pointers, and a pointer doesn't know how many numbers it covers. That is why the call is in an `unsafe` block: you promise that
there are as many numbers as you say. `fixed` gives you the pointer to an array.

**The kernels create nothing**, so you can call them in a loop for as long as you like. Look at the code around them instead. A native
Zero program has no garbage collector, so make an array such as `scores` once and use it for every round.
`Console.WriteLine($"{s:F4}")` prints a number directly. `s.ToString("F4")` would leave a string in memory each time.

The length can be anything. Each kernel does the bulk with vectors and the last few numbers one by one.

If you would rather use spans, [`TensorPrimitives`](use-tensors.html#math-on-plain-spans-tensorprimitives) has `SoftMax`, `Dot` and `Exp` without
pointers.

### All kernels

| Kernel | What it calculates |
|---|---|
| `Dot(a, b, n)` | The sum of `a[i] * b[i]` |
| `MatVec(y, W, x, rows, cols)` | Matrix times vector: `y[r]` is the dot product of row `r` of `W` and `x`. The rows of `W` are stored one after the other |
| `DotI8(a, b, n)` | The dot product of `sbyte` values, exact. The values must be from -127 to 127 |
| `Exp(x, y, n)` | `y[i] = exp(x[i])`. `x` and `y` may be the same |
| `Softmax(x, n)` | Scores to probabilities, in place |
| `Silu(x, n)` | `x / (1 + exp(-x))`, in place |
| `RmsNorm(y, x, weight, n, eps)` | `x / sqrt(mean(x * x) + eps) * weight` |
| `Kernels.Path` | `"NEON"`, `"AVX2+FMA"`, `"wasm simd128"` or `"scalar"` |

"Scalar" means one number at a time. The [`Kernels` reference](../../reference/library/kernels.html) has the exact rules for each.

`Exp` is an approximation, with a relative error below 0.0000004. Its input is limited to the range from -87.33 to 88.72. For anything smaller the
result is about 1.2e-38, where the exact answer would be even nearer to 0, or 0.

### Get the fast version

| Target | What you get |
|---|---|
| arm64 | NEON |
| x64 | One number at a time, until you set `ZeroInstructionSet` to `x86-64-v3` in the project. Then AVX2 and FMA |
| WebAssembly | SIMD |
| Commodore 64 | `DotI8` in 6502 assembly, the others one number at a time |
| Others | One number at a time |

`DotI8` has a special instruction on arm64 as well. It is on for Macs. For other arm64 targets, set `ZeroInstructionSet` to `dotprod`.
[Turn on AVX2 or dotprod](#name-an-instruction-set-in-the-project) shows the lines for the project file, and says which processors
the program then needs.

On an Apple M2 Max, `Softmax` of 4,096 floats was 3 to 4 times faster than an ordinary loop with the C library's `expf`.
[`Kernels.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Kernels.cs) is the program that measures it. You can run it in a zero
project of your own, in a Release build.

## Use SIMD

You have a loop that does the same small calculation on thousands of numbers, and you want it to finish sooner.
Most processors have instructions that calculate four or eight numbers at once. This is called **SIMD**, for
"single instruction, multiple data". Here you write one loop that uses them, see what it takes to make
it faster than an ordinary loop, and learn how to turn on the wider instructions of newer PCs.

You write it with the types .NET has for this, such as `Vector128<T>`. The same code builds for every
[target](../../reference/glossary.html#target).

### What SIMD does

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

### Write the loop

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
  [span](../../reference/glossary.html#span) from `i` to the end.
- `a * xs + ys` is the calculation, four at a time.
- `CopyTo(y[i..])` writes the four results back.
- The second loop does the numbers that are left, here places 8 and 9. For an array of three numbers it does
  all the work, and the result is still right.

### Make it fast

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
[`SAFETY` comment](../../reference/glossary.html#unsafe-and-safety-comments) is for: it says why the loop stays
inside both arrays. Start with the first version, test it, and change to this one when you have measured that the
loop matters.

Always measure in a Release build (`dotnet run -c Release`). A Debug build isn't optimized, so its times say
nothing. `Stopwatch` works as in .NET.

#### You may not need to write it

For common calculations the library already has SIMD loops. Look here first:

- [`TensorPrimitives`](use-tensors.html#math-on-plain-spans-tensorprimitives) does arithmetic, sums and `Exp` on whole
  spans.
- [`Seq`](../../memory/collections/query-data.html#write-a-query)'s `Sum`, `Min` and `Max` use vectors.
- [The math kernels](#use-the-math-kernels) are the calculations of language models: dot products, matrix times vector,
  softmax.
- For loops over a few objects with `double` fields, [the build can do it by itself](#vectorize-a-loop-over-a-few-objects).

### What you can do with a vector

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

### What each target makes of it

| Target | `Vector128<T>` | `Vector256<T>` |
|---|---|---|
| arm64 | One NEON instruction. NEON is Arm's name for its SIMD instructions | Two, one for each half |
| x64 | One SSE2 instruction. SSE2 is in every x64 processor | Two, or one AVX instruction if you [turn it on](#name-an-instruction-set-in-the-project) |
| WebAssembly, DOS, C64, microcontrollers | Ordinary code, one number after the other. The answers are the same, but it isn't faster | The same |

To choose a different loop on the last group, test `Vector128.IsHardwareAccelerated`. It is `true` where the vectors are real
instructions.

<a id="know-what-issupported-means-here"></a>

### The build decides which instructions are used

In .NET, a program looks at the processor when it starts. If the processor has AVX2, `Avx2.IsSupported` is true and the
program uses it.

A [zero program](../../reference/glossary.html#zero-mode) doesn't look. The question is answered while you build. The compiler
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

### Turn on AVX2 or dotprod in the project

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

### Good to know for single targets

- **WebAssembly.** `Vector128<T>` gives the right answers but no speed. The library's `TensorPrimitives` and `Kernels` are fast there,
  because they call SIMD code written in C. You can do the same with a loop of your own
  ([Add C or assembly to a project](../libraries/write-c-and-assembly.html)). Call it with `[DllImport("*")]`, inside
  `if (PackedSimd.IsSupported)`. That is true only in a WebAssembly build. The class is in `System.Runtime.Intrinsics.Wasm`.
- **DOS.** The 386 has no SIMD instructions.
- **UEFI.** The computer starts with AVX turned off. The program turns it on before `Main`, so you have nothing to do. An emulator has
  to be given a processor with AVX2 and FMA.

## Vectorize a loop over a few objects

A simulation often has a handful of objects and one loop that compares every pair of them, millions of times. The
square roots and divisions in that loop take most of the time. A processor can calculate two of them at once with
[SIMD](#use-simd) instructions, but only if two of them are ready at the same moment.

For loops of this kind you can write ordinary C# or F#, and let the build find the pairs. This part shows which loops
qualify and how to check that it worked. After that it shows the same thing written by hand, for loops that the build
can't do.

<a id="vectorize-loops-automatic-vectorization-on-linux-windows-apple-silicon-and-webassembly"></a>

### Let the build do it

The example is the sun and four planets, which attract each other. Each step of the simulation looks at all ten pairs, and then
moves the bodies:

<!-- sample: samples/NBody.cs scalar -->
```csharp
static void AdvanceScalar(Body[] bodies, int steps)
{
    for (int step = 0; step < steps; step++)
    {
        for (int i = 0; i < bodies.Length; i++)
        {
            ref Body a = ref bodies[i];
            for (int j = i + 1; j < bodies.Length; j++)
            {
                ref Body b = ref bodies[j];
                double x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
                double d2 = x*x + y*y + z*z;
                double scale = Dt / (d2 * Math.Sqrt(d2));
                double fromB = b.Mass * scale, fromA = a.Mass * scale;
                a.Vx -= x * fromB;
                a.Vy -= y * fromB;
                a.Vz -= z * fromB;
                b.Vx += x * fromA;
                b.Vy += y * fromA;
                b.Vz += z * fromA;
            }
        }

        for (int i = 0; i < bodies.Length; i++)
        {
            ref Body a = ref bodies[i];
            a.X += a.Vx * Dt;
            a.Y += a.Vy * Dt;
            a.Z += a.Vz * Dt;
        }
    }
}
```

Nothing in this method mentions vectors. Build it in Release:

```bash
dotnet build -c Release
```

For each loop that the build could **vectorize**, which means rewrite with vector instructions, it prints a line like this one:

```text
[mac]   vectorized zero_native_osx_arm64_NBodySample_Program__AdvanceScalar for 5 elements
```

If you don't see the line, the method runs as you wrote it, and gives the same results. On an Apple M2 Max, 50 million steps take
about 1.28 seconds. The same loop in Rust takes 1.27.

#### Which methods qualify

- The method takes an array of structs, and a number of rounds.
- The structs contain only `double`s.
- The method changes the array in place, and uses division and `Math.Sqrt`.
- The program calls it with an array whose length is a constant from 3 to 8, and which is at most 512 bytes. Here the array has five
  bodies.

It works in C# and in F#, with top-level code or an `[<EntryPoint>]`.

Why must the length be constant? Knowing that there are exactly five bodies, the compiler can write out all ten pairs one after the other,
and see which of them don't depend on each other. It makes a special copy of the method for that length. The method first checks the
length and the number of rounds, and uses the original code for any other length, or if the number of rounds isn't positive.

The results don't change by a single bit. The build keeps the order of the calculations, and doesn't merge a multiplication and an addition into
one step with a different rounding. If it can't prove that every access stays inside the array, it keeps your original method.

#### Where it works

| Target | When |
|---|---|
| macOS (arm64) | Builds made on a Mac, optimized for speed |
| Linux and Windows (x64, arm64) | Programs optimized for speed, if the build finds Clang, a C compiler. Set the property `ZeroClang` to choose which one |
| WebAssembly | Every build with `ZeroTarget=wasm` |

Debug builds and builds optimized for size keep the ordinary code. So does a program on Linux and Windows that exports functions of its own with
`[UnmanagedCallersOnly]` or `[RuntimeExport]`, because native code has to be able to call them.

#### Check the instructions

If you want to see the result, open `obj/Release/zero03/<target>/loops/loop.s`, the assembly code the build made. Look for `sqrtpd` on x64. On arm64,
look for `fsqrt` with a register that ends in `.2d`, which means two `double`s. On WebAssembly, a file whose name ends in `.simd.ll` next to the
compiled code shows which methods were changed.

<a id="vectorize-loops-compute-two-n-body-interactions-at-a-time"></a>

### Do it by hand

When your loop doesn't fit the list above, you can pair the calculations yourself. `Vector128<double>` holds two `double`s. The idea is to
put two different pairs of bodies into one vector:

```text
              first number        second number
 x            sun - Jupiter       sun - Saturn
 y            sun - Jupiter       sun - Saturn
 z            sun - Jupiter       sun - Saturn
              \_________________________________/
                one square root and one division
                calculate both distances
```

In the sample, `Pair` is a short name for `Vector128<double>`. The calculation reads as it would for single numbers:

<!-- sample: samples/NBody.cs scale -->
```csharp
// Pair is Vector128<double>. Each lane holds a different interaction.
static Pair Scale(Pair x, Pair y, Pair z)
{
    Pair d2 = x * x + y * y + z * z;
    return Vector128.Create(Dt) / (d2 * Vector128.Sqrt(d2));
}
```

Five bodies have ten pairs, so five such vectors are enough. Number the sun 0 and the planets 1 to 4:

```text
                 step 1    step 2    step 3    step 4    step 5
 first number     0-1       0-3       1-2       1-3       2-3
 second number    0-2       0-4       3-4       1-4       2-4
```

One difficulty is the order. Each result is added to the speeds of two bodies, and with floating-point numbers another order of additions can
change the last digit. The ordinary loop handles the pair 3-4 last. So the sample calculates it in step 3 and adds it only after step 5.

Finally, choose the version. The vector version works only for five bodies, and is only faster where vectors are real instructions. For
everything else the ordinary loop stays:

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

The complete program is [`NBody.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/NBody.cs). It takes the number of steps as its first
argument. With `manual` as the second argument it uses the vector version, and with `scalar` the ordinary loop. Without arguments it runs ten steps, and checks
that both versions agree in every bit.

On an Apple M2 Max both take about the same time, because the build does for the ordinary loop what the vector version does by hand. So try the
ordinary loop first.

## Use CPU-specific instructions

`Vector128<T>` covers most fast loops, and works for every processor ([Use SIMD](#use-simd)). Sometimes you need an
instruction it doesn't have. A common one multiplies and adds in a single step, which is what a dot product or a matrix
calculation does all the time.

.NET has a class for each family of such instructions: `AdvSimd` for Arm, `Avx2` and `Fma` for x64. You can use them
here under the same names. The price is that you write the loop once per kind of processor. This part shows how to
choose between the versions, and how to prepare the data.

### Choose the version for the processor

Each class has a property `IsSupported`. Test the special versions first, and end with an ordinary loop that works
everywhere. This line only prints which version was chosen, but the loops are chosen the same way:

<!-- sample: samples/Simd.cs path -->
```csharp
Console.WriteLine(AdvSimd.Arm64.IsSupported
    ? "NEON (AdvSimd), 4 floats per instruction"
    : Fma.IsSupported ? "AVX + FMA, 8 floats per instruction"
    : "scalar (no SIMD ISA enabled)");
```

On an arm64 machine it prints:

```text
NEON (AdvSimd), 4 floats per instruction
```

On an x64 PC it prints `scalar (no SIMD ISA enabled)`, which may surprise you. "Scalar" means one number at a time, and
"ISA" stands for the set of instructions. In a [zero program](../../reference/glossary.html#zero-mode) the
question is answered while you build, and `Fma` is off until you turn it on: set `ZeroInstructionSet` to `x86-64-v3` in the project
([how](#name-an-instruction-set-in-the-project)). Then it prints the second line.

Never call one of these instructions outside such a test. A processor that doesn't have it can't run it.

### Prepare the data

These classes read and write through pointers, for example `AdvSimd.LoadVector128(a + i)` or `Avx.LoadVector256(a + i)`. So the data is
usually in an [arena](../../reference/glossary.html#arena), a block of memory that your program takes pieces from and frees in one step.
`AllocArray` gives you a pointer to room for `N` floats:

<!-- sample: samples/Simd.cs aligned -->
```csharp
// 64-byte alignment: a full cache line, and aligned for any vector width.
float* a = arena.AllocArray<float>(N, align: 64);
float* b = arena.AllocArray<float>(N, align: 64);
if (a == null || b == null)
    return 1;
```

`align: 64` asks for an address that is a multiple of 64. The processor reads memory in pieces of 64 bytes. A vector that lies
across two pieces takes longer to read, and with this alignment none does.

A pointer doesn't know how many numbers it covers. So mark a function that takes one `unsafe`, and write in a `<safety>` comment
how many it needs. This is the head of the sample's function:

```csharp no-sample
/// <safety>a and b must each point to n readable floats;
/// n must be a multiple of 32.</safety>
static unsafe float DotSimd(float* a, float* b, int n)
```

The complete program is [`Simd.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Simd.cs). It calculates a dot product,
the sum of `a[i] * b[i]`, with a NEON loop, an AVX loop and an ordinary loop, and compares the times. Put it in the `Program.cs` of a zero
project, build it with `-c Release` and run it.

### How much faster it is

On an Apple M2 Max, the dot product of 4,096 floats is 11 to 12 times faster with NEON than with the ordinary loop. That is more than the
factor 4 you would expect from four floats per instruction. The ordinary loop has to wait for each addition before it can start the next. The
NEON loop keeps four separate sums and adds them at the end, so it doesn't wait.

This also means that the additions happen in another order. With `float`, that can change the last digits of a sum.

### Which classes are there

| Processor | Classes |
|---|---|
| arm64 | `AdvSimd`, `Dp` (dot products of bytes), `ArmBase` (counting leading zeros, reversing bits) |
| x64 | `Sse`, `Sse2`, `Avx`, `Avx2`, `Fma`, `X86Base`, `Lzcnt`, `Popcnt`, `Bmi1` |
| WebAssembly | `PackedSimd`, only for its `IsSupported` |

Each class has the operations that the library itself uses, not all of .NET's. If one is missing, the compiler says that the method doesn't
exist.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

This section is for people working on zero-csharp itself, with a clone of the repository.

The kernels are in `lib/Kernels.cs`, and their WebAssembly versions in `wasm/simd.c`. `Exp` is the `expf` of the Cephes library.
`samples/Kernels.cs` checks every kernel against an ordinary loop or a calculation in `double`, and `Exp` against the C library over 2 million values.
Its arrays have an odd length, 1,003, so that the loop for the last few numbers is tested too. The exit code is the number of failed checks.

```bash
./build.sh Kernels
./run.sh Kernels
```

This section is for people working on zero-csharp itself, with a clone of
[the repository](../../reference/glossary.html#the-repository).

- The vector types are in `zerocore/Intrinsics/`. `Vector64`, `Vector128` and `Vector256` are written by
  `scripts/gen-vectors.py`, so add operations there.
- `samples/Vectors.cs` runs every operation for each element type. Its expected output is .NET's.
- The SDK passes `ZeroInstructionSet` to [bflat](../../reference/glossary.html#bflat) as `-m`. `build.sh` does that only for some
  samples, in its `bflat_flags` function. To give your own sample SIMD, add its name to this line:

  ```bash
  Simd | Kernels | Llama | TensorsAvx | QueriesAvx | Avx2Ops)
      if [ "$BFLAT_ARCH" = x64 ]; then echo -m x86-64-v3; else echo -m dotprod; fi ;;
  ```

- `build.sh` builds the `TensorPrimitives` sample twice on x64, as `Tensors` (SSE2) and `TensorsAvx`. `Seq`'s vector paths are tested
  with AVX2 as `QueriesAvx`.
- The WebAssembly SIMD code is in `wasm/simd.c`. Add yours there, and call it behind `PackedSimd.IsSupported`.
- `efi/start.c` turns AVX on for UEFI. `run.sh --uefi` passes QEMU `-cpu max` or `-cpu host`, so that the emulated processor has it.

This section is for people working on zero-csharp itself, with a clone of the repository.

Build and time the two loops on a Mac:

```bash
./build.sh --mac NBody
time bin/mac/NBody 50000000
time bin/mac/NBody 50000000 manual
```

For Linux use `./build.sh NBody` and `bin/NBody`. `--win`, `--win-arm64` and `--wasm` vectorize as well. To see the instructions of the first loop:

```bash
grep -E 'sqrtpd|divpd' bin/linux-x64/loops/NBody/optimized/loop.s
grep -E 'fsqrt|fdiv' bin/linux-arm64/loops/NBody/optimized/loop.s
grep -E 'fsqrt|fdiv' bin/mac/obj/NBody.link.o.loops.s
```

For Windows, replace `linux` with `win`.

How each target does it:

- **Linux and Windows.** The length check is added to a private copy of the assembly. A call with the right length passes the address of the first
  element to the vectorized function.
- **macOS.** The build translates the method's arithmetic to C, compiles it with Apple's Clang when it links, and redirects direct calls to the first loop that
  got vector instructions. It needs no WebAssembly tools.
- **WebAssembly.** The [bitcode](../../reference/glossary.html#nativeaot-llvm-and-the-bitcode-targets) build emits `f64x2` instructions.

The [N-body experiment](https://github.com/OnurGumus/zero-csharp/tree/master/scripts/nbody-autovec) measures the C# and F# loops with vectorization on and
off, and against Rust. On arm64, the vector version uses `AdvSimd.Arm64.ZipLow`, `ZipHigh` and `DuplicateSelectedScalarToVector128` to move numbers between
vectors.

This section is for people working on zero-csharp itself, with a clone of the repository.

To add an instruction, declare it in `zerocore/Intrinsics/` with the name and parameters it has in .NET. The compiler does the rest.

`samples/Simd.cs` compares its SIMD result with the ordinary one. `test.sh` checks only its exit code, because the times vary.

```bash
./build.sh Simd
./run.sh Simd
```
