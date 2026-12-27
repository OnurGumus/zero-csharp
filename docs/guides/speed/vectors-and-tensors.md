---
title: Vectors, matrices and tensor math
index: 1
---

# Vectors, matrices and tensor math

.NET has two groups of types for calculating with many numbers. `System.Numerics` has complex
numbers, vectors, matrices and rotations, which games and 3D graphics use. `TensorPrimitives`
does one operation on a whole array of `float`s, which neural networks and signal processing use.

Both work in [zero mode](../../get-started/zero-mode.html), with .NET's names. This page shows a small example of
each and says where the results or the speed differ from .NET's. To multiply matrices or work
with data of several dimensions, see [Work with tensors and
matrices](use-tensors.html).

## Vectors, matrices and complex numbers

`Vector2`, `Vector3`, `Vector4`, `Matrix3x2`, `Matrix4x4`, `Quaternion`, `Plane` and `Complex`
have .NET's members. The conventions are .NET's too:

- You transform a point `v` by a matrix `M` with `v * M`, so `A * B` applies `A` first.
- Projections are right-handed, with depth from 0 to 1.

This example puts a camera 5 units away from the origin, looking at it. `Check` is a helper of
the sample: it prints whether the condition is true. `F` returns its argument, and `Near`
compares two numbers with room for rounding.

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

`Complex` has the arithmetic, `Abs`, `Sqrt`, `Exp`, `Log`, `Pow`, and the trigonometric and
hyperbolic functions. Here `D` returns its argument, as `F` does above:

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

### What differs from .NET

**The speed.** .NET puts a `Vector4` in one of the processor's wide registers and adds its four
numbers with one instruction. That is called SIMD. Here these types are ordinary structs, and
each number is calculated on its own. That works on every target, but a loop over many vectors is
slower than in .NET. For such a loop, use `Vector128<T>` or the library's `Kernels` ([Use
SIMD](use-simd.html#use-simd)).

**Three complex functions are more accurate.** .NET's formulas for `Complex.Tan`, `Tanh` and
`Atan` lose digits for some arguments. Close to a point where `Tan` goes to infinity, .NET's
result is wrong in the fourth digit. The library's formulas don't lose them, and agree with a
calculation done with 40 digits. At infinity `Atan` gives its limit, (±π/2, 0), where .NET 10
gives NaN. For other arguments, the results agree with .NET's except for the last few bits.

**The text of a vector in some cultures.** `ToString` writes the numbers in the current culture,
as .NET's does. Between the numbers of a vector it always writes a comma. .NET writes the
culture's thousands separator there. With German set as the culture, a `Vector3` of 1.5, 2 and 3
prints `<1,5, 2, 3>` here and `<1,5. 2. 3>` in .NET. Until a program sets a culture, it uses the
invariant one, where the two are the same.

### More functions in Math

`Math` has `Asin`, `Acos`, `Atan`, the hyperbolic functions and their inverses, `Cbrt`,
`Log(a, newBase)`, `IEEERemainder`, `Sign` and `CopySign`. They are calculated from the few C
math functions that every target has (`atan2`, `exp`, `log`, `sqrt`, `pow`). The results are
within 3 units in the last place of .NET's. A unit in the last place is the distance from one
`double` to the next, the smallest step a result can be off by.

<a id="tensorprimitives"></a>

## Math on whole arrays: TensorPrimitives

`TensorPrimitives`, in the namespace `System.Numerics.Tensors`, takes arrays or spans of `float`
and does the loop for you. A [span](../../reference/glossary.html#span) is a view of a part of an array. This
example compares two lists of numbers, called embeddings, that a language model made for two
words. `CosineSimilarity` says how alike they are:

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

Creating all three arrays on every comparison keeps adding to the native heap.
If the vectors stay the same, create them once. If you build the two candidates
for just one comparison, use a [temporary scope](../../memory/temporary/temporary-scopes.html)
and return the comparison result. This needs a build newer than SDK 0.27.0.

<!-- sample: sdk/test/fixtures/temporaryarrays/Program.cs similarity -->
```csharp
static bool CloserToKitten(float[] cat)
{
    using var scope = Temporary.Open();
    float[] kitten = { 0.8f, 0.2f, 0.5f };
    float[] car = { -0.1f, 0.9f, -0.3f };
    float close = TensorPrimitives.CosineSimilarity(cat, kitten);
    float far = TensorPrimitives.CosineSimilarity(cat, car);
    return close > far;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryarrays/Program.fs similarity -->
```fsharp no-check reason="the temporary_arrays SDK test builds and runs it"
let closerToKitten (cat: float32[]) =
    use scope = Temporary.Open()
    let kitten = [| 0.8f; 0.2f; 0.5f |]
    let car = [| -0.1f; 0.9f; -0.3f |]
    let input = ReadOnlySpan<float32>(cat)
    let close = TensorPrimitives.CosineSimilarity(
                    input, ReadOnlySpan<float32>(kitten))
    let far = TensorPrimitives.CosineSimilarity(
                  input, ReadOnlySpan<float32>(car))
    close > far
```

Pass the array for `cat` above and the result is true. The caller keeps
`cat`. The scope reclaims `kitten` and `car` after the comparison.

All of .NET's functions for `float` are there. These are some of them:

| Group | Functions |
|---|---|
| Arithmetic, element by element | `Add`, `Multiply`, `MultiplyAdd` |
| Math functions, element by element | `Exp`, `Sqrt`, `Tanh`, `Sigmoid`, `SinPi`, `Exp2`, `LogP1`, `DegreesToRadians`, `RootN` |
| One number from a whole array | `Sum`, `Dot`, `Norm`, `Max`, `IndexOfMax`, `Average`, `CosineSimilarity` |
| The largest or smallest, skipping NaN | `MaxNumber`, `MinNumber` and their magnitude forms |
| Scores to probabilities | `SoftMax` |
| Conversion to and from `Half` | `ConvertToHalf`, `ConvertToSingle` |

The names, overloads and argument checks are those of .NET's `System.Numerics.Tensors` package,
but **only for `float`**. .NET's generic overloads, for `double` and the integer types, aren't
there.

The result can go into one of the inputs, so you don't need a second array:

<!-- sample: samples/Tensors.cs inplace -->
```csharp
// The destination may be an input: this scales x in place.
float[] v = { 1, 2, 3, 4, 5 };
TensorPrimitives.Multiply(v, 10, v);
Check("in place", v[0] == 10 && v[4] == 50);
```

The result and an input must be either the same span or two that don't overlap. If they overlap
only partly, the call throws an `ArgumentException`.

### Tensor math without new arrays

A calculation often needs an array only for its own result. In a function that runs again and again,
take that space with `stackalloc`. It belongs to the method, and is free again when the method returns:

```csharp no-sample
// The probability of the best score. Takes up to 16 scores.
static float Highest(ReadOnlySpan<float> scores)
{
    Span<float> room = stackalloc float[16];
    Span<float> p = room.Slice(0, scores.Length);
    TensorPrimitives.SoftMax(scores, p);
    return TensorPrimitives.Max(p);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
// The probability of the best score. Takes up to 16 scores.
let highest (scores: float32[]) =
    let room = Span.stackalloc<float32> 16
    let p = room.Slice(0, scores.Length)
    TensorPrimitives.SoftMax(ReadOnlySpan<float32>(scores), p)
    TensorPrimitives.Max(Span.asReadOnly p)
```

`SoftMax` turns the scores into probabilities (more about it [below](#how-exact-the-results-are)). For
the scores 1000, 1001 and 1002, the function returns about 0.665. A call leaves nothing behind. If you
write `new float[3]` instead, every call leaves another array.

### Handle a different number of scores each time

For a large batch, keep the result array off the stack. If you only need the highest
probability, allocate the array inside a temporary scope and return that one number.
This version takes a nonempty array and needs a build newer than SDK 0.27.0.

<!-- sample: sdk/test/fixtures/temporaryarrays/Program.cs highest -->
```csharp
static float Highest(float[] scores)
{
    using var scope = Temporary.Open();
    var p = new float[scores.Length];
    TensorPrimitives.SoftMax(scores, p);
    return TensorPrimitives.Max(p);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryarrays/Program.fs highest -->
```fsharp no-check reason="the temporary_arrays SDK test builds and runs it"
let highest (scores: float32[]) =
    use scope = Temporary.Open()
    let p = Array.zeroCreate<float32> scores.Length
    TensorPrimitives.SoftMax(ReadOnlySpan<float32>(scores), Span<float32>(p))
    TensorPrimitives.Max(ReadOnlySpan<float32>(p))
```

Here the length comes from the input. With 1,024 equal scores the result is
1/1,024. The scope frees the probabilities and the caller can use the scores again.
For other ways to get a buffer for one calculation, see
[scratch memory](../../memory/arenas/use-scratch-memory.html).

### Which functions are fast

Arithmetic, the sums, `Exp`, `Sigmoid`, `Tanh` and `SoftMax` calculate 4 or 8 elements at once
with SIMD instructions. The other functions calculate one element at a time.

| Target | Instructions used |
|---|---|
| arm64 | NEON, which every arm64 processor has |
| x64 | SSE2, which every x64 processor has, or AVX when you build for it |
| WebAssembly | SIMD code written in C. It does what the SSE2 code does, so the results have the same bits as those of an x64 build with SSE2 |
| DOS, the microcontrollers | None: a plain loop |

On an array of 1 million floats, `Exp`, `Sigmoid`, `Tanh` and `SoftMax` take 1.0 to 1.5 times as
long as .NET's on arm64, and 1.2 to 1.7 times as long with SSE2. (The x64 numbers were measured
on a Mac, under Rosetta.) Functions such as `Log`, `Sin` and `Sinh`, which calculate one element
at a time, take about 3 times as long as .NET's.

**On x64, AVX calculates 8 elements at once instead of 4.** The program doesn't ask the processor
whether it has AVX, so you decide that when you build. Put this in a `PropertyGroup` of the
project file:

```xml
<ZeroInstructionSet Condition="'$(ZeroTarget)' == 'linux-x64' or '$(ZeroTarget)' == 'win-x64'">x86-64-v3</ZeroInstructionSet>
```

The program then runs only on a processor that has AVX2 and FMA, such as Intel's Haswell (2013)
or newer. [Use SIMD](use-simd.html#use-simd) says more.

### How exact the results are

**Arithmetic gives the same bits as .NET**, and as a loop you write yourself. Sums can differ in
the last digits, because they add the numbers in another order. .NET's also differ from one
processor to another.

**`Exp`, `Sigmoid`, `Tanh` and `SoftMax`** are a few units in the last place from the exact
result, as .NET's are. Close to 0 they are exact, where .NET's `Tanh` is wrong by 6e-8: its
`Tanh(-1e-30)` gives +5.96e-8. When some elements are NaN, or give a result too large or too
small for a normal `float`, the elements calculated together with them go through the slower,
one-at-a-time function, which gets those cases right.

**The other functions** give what `MathF` gives. That is as exact as the target's C math library:
within one unit in the last place with glibc, musl or Apple's. .NET's faster ones are up to 4
units off, and its `Sinh(-0)` gives -5.96e-8. `ExpM1`, `Exp2M1` and `Exp10M1` calculate in
`double`, so they keep their digits close to 0, where `Exp(x) - 1` loses them.

**`SoftMax` works for large scores.** It subtracts the largest score from all of them first, so
that `e^x` can't become too large. .NET's doesn't, and gives NaN for scores above 88. The library
also corrects the rounding of that subtraction, so small probabilities keep their digits:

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

The two arrays in this example take 72 bytes each time you run it. In a loop, reuse
the scores and choose a result buffer that fits the job. The two versions of
`Highest` use [stack space for up to 16 scores](#tensor-math-without-new-arrays)
or [a temporary array for a variable size](#handle-a-different-number-of-scores-each-time).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- **Checks against .NET:** `scripts/numerics-fuzz` compares `System.Numerics` and the `Math`
  functions with .NET on random values. `scripts/tensor-fuzz` compares `TensorPrimitives` with
  .NET's package, on spans of every length up to 70.
- **Where the SIMD code is:** `Kernels` is in `lib/Kernels.cs`, and the WebAssembly functions
  `TensorPrimitives` uses are in `wasm/simd.c`. With bflat, AVX is `-m x86-64-v3`.
