---
title: Use CPU-specific instructions
index: 4
---

# Use CPU-specific instructions

`Vector128<T>` covers most fast loops, and works for every processor ([Use SIMD](use-simd.html)). Sometimes you need an
instruction it doesn't have. A common one multiplies and adds in a single step, which is what a dot product or a matrix
calculation does all the time.

.NET has a class for each family of such instructions: `AdvSimd` for Arm, `Avx2` and `Fma` for x64. You can use them
here under the same names. The price is that you write the loop once per kind of processor. This page shows how to
choose between the versions, and how to prepare the data.

## Choose the version for the processor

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
"ISA" stands for the set of instructions. In a [zero program](../../concepts/glossary.html#zero-mode) the
question is answered while you build, and `Fma` is off until you turn it on: set `ZeroInstructionSet` to `x86-64-v3` in the project
([how](use-simd.html#name-an-instruction-set-in-the-project)). Then it prints the second line.

Never call one of these instructions outside such a test. A processor that doesn't have it can't run it.

## Prepare the data

These classes read and write through pointers, for example `AdvSimd.LoadVector128(a + i)` or `Avx.LoadVector256(a + i)`. So the data is
usually in an [arena](../../concepts/glossary.html#arena), a block of memory that your program takes pieces from and frees in one step.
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

## How much faster it is

On an Apple M2 Max, the dot product of 4,096 floats is 11 to 12 times faster with NEON than with the ordinary loop. That is more than the
factor 4 you would expect from four floats per instruction. The ordinary loop has to wait for each addition before it can start the next. The
NEON loop keeps four separate sums and adds them at the end, so it doesn't wait.

This also means that the additions happen in another order. With `float`, that can change the last digits of a sum.

## Which classes are there

| Processor | Classes |
|---|---|
| arm64 | `AdvSimd`, `Dp` (dot products of bytes), `ArmBase` (counting leading zeros, reversing bits) |
| x64 | `Sse`, `Sse2`, `Avx`, `Avx2`, `Fma`, `X86Base`, `Lzcnt`, `Popcnt`, `Bmi1` |
| WebAssembly | `PackedSimd`, only for its `IsSupported` |

Each class has the operations that the library itself uses, not all of .NET's. If one is missing, the compiler says that the method doesn't
exist.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

To add an instruction, declare it in `zerocore/Intrinsics/` with the name and parameters it has in .NET. The compiler does the rest.

`samples/Simd.cs` compares its SIMD result with the ordinary one. `test.sh` checks only its exit code, because the times vary.

```bash
./build.sh Simd
./run.sh Simd
```
