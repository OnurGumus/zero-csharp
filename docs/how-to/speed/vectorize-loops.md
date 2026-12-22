---
title: Vectorize a loop over a few objects
index: 5
---

# Vectorize a loop over a few objects

A simulation often has a handful of objects and one loop that compares every pair of them, millions of times. The
square roots and divisions in that loop take most of the time. A processor can calculate two of them at once with
[SIMD](use-simd.html) instructions, but only if two of them are ready at the same moment.

For loops of this kind you can write ordinary C# or F#, and let the build find the pairs. This page shows which loops
qualify and how to check that it worked. After that it shows the same thing written by hand, for loops that the build
can't do.

<a id="automatic-vectorization-on-linux-windows-apple-silicon-and-webassembly"></a>

## Let the build do it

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

### Which methods qualify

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

### Where it works

| Target | When |
|---|---|
| macOS (arm64) | Builds made on a Mac, optimized for speed |
| Linux and Windows (x64, arm64) | Programs optimized for speed, if the build finds Clang, a C compiler. Set the property `ZeroClang` to choose which one |
| WebAssembly | Every build with `ZeroTarget=wasm` |

Debug builds and builds optimized for size keep the ordinary code. So does a program on Linux and Windows that exports functions of its own with
`[UnmanagedCallersOnly]` or `[RuntimeExport]`, because native code has to be able to call them.

### Check the instructions

If you want to see the result, open `obj/Release/zero03/<target>/loops/loop.s`, the assembly code the build made. Look for `sqrtpd` on x64. On arm64,
look for `fsqrt` with a register that ends in `.2d`, which means two `double`s. On WebAssembly, a file whose name ends in `.simd.ll` next to the
compiled code shows which methods were changed.

<a id="compute-two-n-body-interactions-at-a-time"></a>

## Do it by hand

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

## In the zero-csharp repository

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
- **WebAssembly.** The [bitcode](../../concepts/glossary.html#nativeaot-llvm-and-the-bitcode-targets) build emits `f64x2` instructions.

The [N-body experiment](https://github.com/OnurGumus/zero-csharp/tree/master/scripts/nbody-autovec) measures the C# and F# loops with vectorization on and
off, and against Rust. On arm64, the vector version uses `AdvSimd.Arm64.ZipLow`, `ZipHigh` and `DuplicateSelectedScalarToVector128` to move numbers between
vectors.
