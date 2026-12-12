---
title: Write C and assembly
index: 3
---

# Write C and assembly

Sometimes C# can't say what a loop needs. A processor has an instruction the compiler never emits
(a cycle counter, a coprocessor register), a 6502 loop is three times faster written by hand, or a
routine already exists in C. A project can add its own C (`.c`) or assembly (`.s`, `.S`) for the
targets that need it, and keep C# for every other target, in the same program.

## The problem: one program, many targets

Assembly is written for one processor. A program that calls a routine written for the 6502 still has
to build for Linux, Windows and WebAssembly, where that routine doesn't exist. An ordinary
`if (OperatingSystem.IsLinux())` doesn't help: on Linux, macOS and Windows that check runs when the
program does, so the call is still in the program, and the link fails on a name it can't find:

```text
  if (OnTheC64) NativeSum(...)      linked on every target
  else          C# loop                 |
                                        v
  Linux link:   undefined symbol: zn_sum_bytes
```

## How it works: a switch decided at build time

The call sits behind a feature switch, a property the compiler replaces with a constant. The build sets
the switch to true only for the targets that compile a native file, and on the others the compiler
leaves out the call and the import with it, even in a Debug build:

```text
                   HasNativeSum     the program has
  c64, cx16           true          NativeSum, from the .s file
  pico2, r4           true          NativeSum, from the .S file
  everything else     false         the C# loop, no import
```

The C# side declares the switch, the import, and the C# that runs everywhere else:

<!-- sample: samples/SmallNativeSource.cs switch -->
```csharp
static class Bytes
{
    // True only in the builds that compile a ZeroNativeSource
    // with Feature="Samples.Bytes.NativeSum".
    [FeatureSwitchDefinition("Samples.Bytes.NativeSum")]
    static bool HasNativeSum => false;

    [DllImport("libc", EntryPoint = "zn_sum_bytes")]
    static unsafe extern int NativeSum(byte* bytes, int count);

    public static int Sum(ReadOnlySpan<byte> bytes)
    {
        if (HasNativeSum)
        {
            unsafe
            {
                // SAFETY: the routine reads count bytes of the span.
                fixed (byte* p = bytes)
                    return NativeSum(p, bytes.Length);
            }
        }
        int sum = 0;
        foreach (byte b in bytes)
            sum += b;
        return sum;
    }
}
```

The project names the files, the targets each one is for, and the switch they turn on:

```xml
<ItemGroup>
  <ZeroNativeSource Include="sum-6502.s" ZeroTarget="c64;cx16"
                    Feature="Samples.Bytes.NativeSum" />
  <ZeroNativeSource Include="sum-arm.S" ZeroTarget="pico2;r4"
                    Feature="Samples.Bytes.NativeSum" />
</ItemGroup>
```

`ZeroTarget` takes one or more targets, separated by semicolons, in any case; a name that isn't a
target stops the build (`ZERO021`). Without `ZeroTarget`, a file is for every target.
Several files can turn on the same switch, one per processor.

A `Feature` must be the name of a `[FeatureSwitchDefinition]` in the program, the libraries it uses
or the SDK's own (`Zero.DebugChecks`), or the build stops (`ZERO029`); a switch named only in an
`ILLink.Substitutions.xml` doesn't count. With a typo in either name, the switch would turn nothing on: the
call and the routine would be left out, and the program would run the C# without a word. A routine
the program never calls is no error: the link leaves it out, as it does any unused code.

In F#, put `[<NoCompilerInlining>]` on the switch getter. Otherwise the F# compiler can
replace the call with the fallback before the native compiler sees the switch (warning ZERO031).
See [Write F#](../fsharp/write-fsharp.html#call-a-native-source).

`#include` and `.include` find files next to the source, by relative paths anywhere in the project, and
in the folders of `ZeroNativeIncludePath` (separated by semicolons). Every file a source included when
it was last compiled is an input of the build: changing one builds the program again.

## The function's name

`[DllImport("libc")]` with `EntryPoint = "zn_sum_bytes"` calls:

| Target | Function in your file |
|---|---|
| Linux, Windows, Android, UEFI, `pico2`, `r4` | `zn_sum_bytes` |
| `osx-arm64`, `iossimulator-arm64` | `zn_sum_bytes` in C, `_zn_sum_bytes` in assembly (Apple's prefix for C names) |
| `c64`, `cx16` | `cs_zn_sum_bytes` (the 6502 runtime's prefix for C# imports) |

On the C64 and X16, declare pointer arguments and results with a pointer type such as
`byte*` in C# or F#. The SDK rejects `nint`, `nuint`, `IntPtr`, `UIntPtr`, and F#'s
`nativeint` and `unativeint` passed by value in imports (ZERO032). The compiler lowers
them to 32-bit integers, which use different registers from 16-bit pointers.
The check covers import declarations in your project and zero libraries, even unused ones.

A prefix of your own, such as `zn_`, keeps the name away from the C library's. On the 6502, C's `int` is
16 bits: C#'s `int` is C's `long`. llvm-mos passes a pointer in `__rc2` and `__rc3`, a `long` in A, X,
`__rc4` and `__rc5` (low byte first), and returns a `long` in A, X, `__rc2` and `__rc3`. A Cortex-M
routine follows the Arm calling convention (arguments in `r0`-`r3`, result in `r0`) and is Thumb code:

```asm
// int zn_answer(void) for a Cortex-M
    .syntax unified
    .thumb
    .text
    .globl zn_answer
    .type zn_answer, %function
    .thumb_func
zn_answer:
    movs r0, #90
    bx lr
```

```asm
; int zn_answer(void) for the C64 and the X16
    .text
    .globl cs_zn_answer
cs_zn_answer:
    lda #90
    ldx #0
    stx __rc2
    stx __rc3
    rts
```

Raw machine code goes in the same files, as `.byte` lines.

The sample's `Bytes.Sum` has both:
[sum-6502.s](https://github.com/OnurGumus/zero-csharp/blob/master/samples/native/SmallNativeSource/sum-6502.s)
and [sum-arm.S](https://github.com/OnurGumus/zero-csharp/blob/master/samples/native/SmallNativeSource/sum-arm.S).
The repository's tests run them on the C64, the Pico 2 and the Uno R4 (and on the X16 where its emulator
is installed; CI has none), and the C# everywhere else, and expect the same output from both.

## Where it works

Every target. The C64, the Commander X16, the Pico 2 and the Uno R4 compile a project's files with the
compiler they already use (llvm-mos, Arm Toolchain for Embedded), with the rest of the program. Linux,
Windows, macOS, the iOS simulator, Android and UEFI compile them with a clang already on the machine,
and link the objects with the program. Functions nothing calls are left out, as for C#.

That clang is the first one found: `clang` or `clang-22` ... `clang-15` on the `PATH`, Xcode's,
Homebrew's `llvm`, and on Windows the one LLVM's installer puts in `Program Files`. It needs the target's
backend (x86-64 or AArch64; Apple's and LLVM's builds have both). Set `ZeroClang` to choose one. Without
any, a build that has files for its target stops and says how to install one:

```text
  Linux     apt install clang
  macOS     xcode-select --install
  Windows   winget install LLVM.LLVM
```

Assembly, and C that includes only its own headers and clang's (`stdint.h`, `stddef.h`), builds from any
machine for any target. C that includes the C library's headers (`stdio.h`) needs them for the target,
which a clang has for the system it runs on: build that for the machine you're on, or give the item a
`ZeroTarget`.

## Watch out for

- **The switch's name must match.** A `Feature` that no `[FeatureSwitchDefinition]` declares stops
  the build (`ZERO029`); a switch that is true without the file fails the link with the missing name.
- **The C# is the reference.** Every target without a file runs it, so it has to stay correct; a test
  that runs on both kinds of target compares them.
- **A file is compiled for each target in its `ZeroTarget`.** One file for the C64 and the X16 must
  suit both machines. A `.S` file for several systems can pick with the preprocessor: `__x86_64__`,
  `__aarch64__`, `__APPLE__` (the `_` before names), `_WIN32`.
- **x64 has two calling conventions.** Windows and UEFI pass the first arguments in `rcx`, `rdx`, `r8`
  and `r9`; Linux, macOS and Android in `rdi`, `rsi`, `rdx`, `rcx`, `r8` and `r9`. The result is in
  `rax` on both. Arm64 is the same everywhere: `x0`-`x7`, result in `x0`.

See also: [Build for the Commodore 64](../retro/build-for-c64.html#c-and-assembly-of-your-own) and
[Build for microcontrollers](../platforms/build-for-microcontrollers.html).
