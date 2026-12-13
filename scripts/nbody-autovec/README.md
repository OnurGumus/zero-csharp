# Can LLVM vectorize the C# and F# N-body loops?

This Apple Silicon experiment compiles `AdvanceScalar` from
[`samples/NBody.cs`](../../samples/NBody.cs) or `Kernel.advance` from
[`Kernel.fs`](Kernel.fs) into a native ARM64 function.
It leaves the usual bflat build and the sample unchanged.

Use the project's macOS and WebAssembly build prerequisites, including
`./setup.sh --wasm`, plus Python 3. The tested compiler was Apple clang 21.
From the repository root, run

```sh
scripts/nbody-autovec/run.sh
```

To repeat the measurements after building, run

```sh
python3 scripts/nbody-autovec/measure.py --rounds 5 --steps 50000000
```

Add `--fsharp` to include F# in both commands. This requires .NET SDK 10
or newer for the F# compiler. The test used SDK 11.0.100. Set
`ZERO_FSHARP_SDK` to a specific SDK directory to override the default.

```sh
scripts/nbody-autovec/run.sh --fsharp
python3 scripts/nbody-autovec/measure.py --fsharp --rounds 5
```

Both commands accept an optional `--rust /path/to/rust` for the separate
NBodyLab comparison. The runner calls that binary with `fixed STEPS` and
expects a timer, both energies and the 30 position and velocity bit patterns
in hexadecimal. It measures the same process wall time for every variant,
including startup, the two payload copies in the LLVM variants and output.

## What to compare

| Mode | Loop | Compiler |
|---|---|---|
| scalar | Ordinary array loops | bflat native |
| unroll | Same loops, specialized and unrolled, vectorizers disabled | LLVM |
| auto | Same unrolled input, vectorizers enabled | LLVM |
| manual | Explicit pairs using Vector128 | bflat native |
| fs-scalar | F# array loops | bflat native |
| fs-unroll | Same F# loops, specialized and unrolled, vectorizers disabled | LLVM |
| fs-auto | Same unrolled F# input, vectorizers enabled | LLVM |

Compare **auto** with **unroll** to isolate vectorization. Comparing with
**scalar** includes switching backends and specializing the array length.
The driver checks the two-body fallback and rejects fallback for the timed
system. The runner checks both energies and all 35 double bit patterns against
scalar at 0, 1, 10, 10,000 and 1,000,000 steps and in every timed run.
It rotates the order between rounds and reports the median.

## F# comparison

`Kernel.fs` defines a struct with seven `float` fields (64-bit doubles).
The ordinary nested `for` loops use `&bodies[i]` and `&bodies[j]` to update
the elements in place. The function takes any array length. There are no
SIMD intrinsics or fixed loop bounds in the F# source.

The F# executable uses the C# driver for initial conditions, energy,
dispatch and output. The build removes the nested C# `Body` definition
from a temporary copy of the sample so the driver uses the F# struct.
The simulation and the two-body fallback both call F# code. The script
compiles the loop with the project's zero-mode FSharp.Core and applies the
same LLVM passes as for C#. Compare `fs-auto` with `fs-unroll` and inspect
the F# assembly in `bin/nbody-autovec/fs/`.

## How it works

1. The WebAssembly build provides NativeAOT-LLVM bitcode. `compile.py` reads
   the allocation length from `SolarSystem` and extracts the chosen scalar loop.
   The script marks its array length load with `!invariant.load` so field
   stores cannot hide the constant from LLVM. The loop keeps its null checks.
2. `bridge.ll` checks the actual count and element size, then copies the
   payload once into an aligned buffer with a 32-bit array header. It copies
   back only on success. A mismatch or null check failure sends the original
   array to the bflat scalar loop. This bridge is specific to the observed
   method signature, runtime calls and seven-double layout. Review it if the
   method or the bitcode generator changes.
3. Clang inlines and unrolls with vectorization disabled. A second pass lets
   LLVM group independent scalar operations into SIMD instructions (SLP).
   This gives it all ten interactions to choose from. Neither pass enables
   fast math or floating-point contraction.
4. The script checks the ARM64 assembly before linking the two functions
   into a bflat executable. Inspect `bin/nbody-autovec/input.ll`,
   `unrolled.ll`, `unroll.s` and `auto.s`. On the tested compiler the
   ten scalar square roots and divisions became four paired instructions
   and two scalar instructions apiece.

This is an opt-in experiment tied to the current LLVM output. A production
implementation would need compiler support for passing array lengths across
method calls and generating specialized code for the target's own ABI.
