---
title: Use the math kernels
index: 2
---

# Use the math kernels

Neural networks spend nearly all their time in a few calculations: dot products, a matrix times a vector, and functions such as softmax. The
library has fast versions of them in one class, `Kernels`. (A "kernel" is a small calculation at the heart of a larger one.) You call them
like any method, and they use the processor's [SIMD](use-simd.html) instructions where the target has them.

They are what the library's own [language model](run-a-language-model.html) runs on, but nothing in them is special to language models.

## Call one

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

## All kernels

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

"Scalar" means one number at a time. The [`Kernels` reference](../../reference/kernels.html) has the exact rules for each.

`Exp` is an approximation, with a relative error below 0.0000004. Its input is limited to the range from -87.33 to 88.72. For anything smaller the
result is about 1.2e-38, where the exact answer would be even nearer to 0, or 0.

## Get the fast version

| Target | What you get |
|---|---|
| arm64 | NEON |
| x64 | One number at a time, until you set `ZeroInstructionSet` to `x86-64-v3` in the project. Then AVX2 and FMA |
| WebAssembly | SIMD |
| Commodore 64 | `DotI8` in 6502 assembly, the others one number at a time |
| Others | One number at a time |

`DotI8` has a special instruction on arm64 as well. It is on for Macs. For other arm64 targets, set `ZeroInstructionSet` to `dotprod`.
[Turn on AVX2 or dotprod](use-simd.html#name-an-instruction-set-in-the-project) shows the lines for the project file, and says which processors
the program then needs.

On an Apple M2 Max, `Softmax` of 4,096 floats was 3 to 4 times faster than an ordinary loop with the C library's `expf`.
[`Kernels.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Kernels.cs) is the program that measures it. You can run it in a zero
project of your own, in a Release build.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

The kernels are in `lib/Kernels.cs`, and their WebAssembly versions in `wasm/simd.c`. `Exp` is the `expf` of the Cephes library.
`samples/Kernels.cs` checks every kernel against an ordinary loop or a calculation in `double`, and `Exp` against the C library over 2 million values.
Its arrays have an odd length, 1,003, so that the loop for the last few numbers is tested too. The exit code is the number of failed checks.

```bash
./build.sh Kernels
./run.sh Kernels
```
