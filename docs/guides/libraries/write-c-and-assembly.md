---
title: Add C or assembly to a project
index: 4
---

# Add C or assembly to a project

Most programs never need this page. But sometimes a routine you want already exists in C, or a loop on
a slow processor is three times faster when you write it by hand, or a processor has an instruction
that the C# compiler never uses. Then you can put a C or assembly file in your project and call it.

The page starts with one C file for the machine you work on. After that it shows how to use such a file on
some machines only, with C# or F# doing the same work on the others.

## Call a function from your own C file

You need a C compiler, clang. If you have Xcode or its command line tools, you already have it.
Otherwise install it:

```text
  Linux     apt install clang
  macOS     xcode-select --install
  Windows   winget install LLVM.LLVM
```

Put this in a file `sum.c` in the project's folder. It adds up some bytes:

```c
#include <stdint.h>

int32_t zn_sum(const uint8_t *bytes, int32_t count)
{
    int32_t sum = 0;
    for (int32_t i = 0; i < count; i++)
        sum += bytes[i];
    return sum;
}
```

Start your function names with a prefix of your own, such as `zn_` here. A C program has only one set of
names, and a function called `sum` or `read` could meet another one in the C library.

Name the file in the project file, inside `<Project>`. The build then compiles it and puts the result
into your program:

```xml
<ItemGroup>
  <ZeroNativeSource Include="sum.c" />
</ItemGroup>
```

Now declare the function in C# or F# and call it:

```csharp no-sample
using System;
using System.Runtime.InteropServices;

static class Program
{
    [DllImport("libc", EntryPoint = "zn_sum")]
    static unsafe extern int NativeSum(byte* bytes, int count);

    static void Main()
    {
        ReadOnlySpan<byte> bytes = [10, 20, 12];
        unsafe
        {
            // SAFETY: the function reads bytes.Length bytes of the span.
            fixed (byte* p = bytes)
                Console.WriteLine(NativeSum(p, bytes.Length));
        }
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
#nowarn "9" // a native pointer: the call reads through it

open System.Runtime.InteropServices
open Microsoft.FSharp.NativeInterop

[<DllImport("libc", EntryPoint = "zn_sum")>]
extern int nativeSum(byte* bytes, int count)

let sum (bytes: byte[]) =
    use p = fixed bytes
    nativeSum (p, bytes.Length)

printfn "%d" (sum [| 10uy; 20uy; 12uy |])
```

`dotnet run` prints `42`.

- `EntryPoint` is the name of the function in the C file.
- `"libc"` is the name to use for your own files too. It means "a function that is part of this
  program or of the system's C library".
- `fixed` gives you the address of the first byte. C knows nothing about the length of an array, so the
  length is passed as a second argument.

<div class="lang-text" data-lang="csharp">

- The call is in an `unsafe` block because the compiler can't check what the C code does with the
  address. [Call a C function](call-c-libraries.html#mark-the-call-as-unsafe) says more.

</div>

<a id="the-problem-one-program-many-targets"></a>
<a id="how-it-works-a-switch-decided-at-build-time"></a>

## Use the file on some targets only

A **target** is a kind of machine that you build for, such as `linux-x64` or `c64`. C code can be
compiled for all of them. Assembly can't: it is written for one processor. If your program calls a
routine written for the 6502, the processor of the Commodore 64, a build for Linux has no such routine.

You might try to skip the call with an `if`. That is not enough, because the `if` is decided when the
program runs. The call is still in the program, so the Linux build looks for the routine and stops:

```text
error : lld: error: undefined symbol: zn_sum_bytes
```

So the choice must be made while the program is built. A **feature switch** does that. It is a
property that returns `false` in your code. For the targets where you say so in the project file, the
build replaces it with `true`. After that, the build removes the branch that can't run, together
with the declaration of the missing function. It does this in a Debug build too.

```text
                   HasNativeSum     what is in the program
  c64, cx16           true          NativeSum, from the 6502 file
  pico2, r4           true          NativeSum, from the ARM file
  everything else     false         the C# or F# loop, and no import
```

Here is the C# or F# side. The switch, the import, and the loop for all other targets stand together:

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

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
#nowarn "9" // a native pointer: the native routine reads through it

open System.Diagnostics.CodeAnalysis
open System.Runtime.InteropServices
open Microsoft.FSharp.NativeInterop

[<DllImport("libc", EntryPoint = "zn_sum_bytes")>]
extern int nativeSum(byte* bytes, int count)

type Bytes =
    // True only in the builds that compile a ZeroNativeSource
    // with Feature="Samples.Bytes.NativeSum".
    [<FeatureSwitchDefinition("Samples.Bytes.NativeSum")>]
    static member HasNativeSum
        with [<NoCompilerInlining>] get () = false

    static member Sum(bytes: byte[]) =
        if Bytes.HasNativeSum then
            use p = fixed bytes
            nativeSum (p, bytes.Length)
        else
            let mutable sum = 0
            for b in bytes do
                sum <- sum + int b
            sum
```

And this is the project file. It names each file, the targets it is for, and the switch that becomes
`true` with it:

```xml
<ItemGroup>
  <ZeroNativeSource Include="sum-6502.s" ZeroTarget="c64;cx16"
                    Feature="Samples.Bytes.NativeSum" />
  <ZeroNativeSource Include="sum-arm.S" ZeroTarget="pico2;r4"
                    Feature="Samples.Bytes.NativeSum" />
</ItemGroup>
```

- **`ZeroTarget`** takes one or more targets with semicolons between them. Without it, the file is used
  for every target.
- **`Feature`** is the name that you gave in `FeatureSwitchDefinition`. Several files can turn on the
  same switch, as here, with one file for each processor.

The rest of the program calls `Bytes.Sum` and doesn't have to know which version it gets. The loop is
what most targets run, so it must be correct. A test that prints the result on both kinds of target
shows whether the two versions agree.

<div class="lang-text" data-lang="fsharp">

`[<NoCompilerInlining>]` on the switch matters. Without it, the F# compiler may put the value `false`
straight into the code that asks, before the build can replace it. The build warns about this with
`ZERO031`.

</div>

<a id="the-functions-name"></a>

## Name the function correctly in assembly

A C compiler changes function names a little on some systems. In a C file you mostly don't see this. In
assembly you write the final name yourself. `EntryPoint = "zn_sum_bytes"` calls:

| Target | Name in a C file | Name in an assembly file |
|---|---|---|
| Linux, Windows, Android, UEFI, `pico2`, `r4` | `zn_sum_bytes` | `zn_sum_bytes` |
| `osx-arm64`, `iossimulator-arm64` | `zn_sum_bytes` | `_zn_sum_bytes` |
| `c64`, `cx16` | `cs_zn_sum_bytes` | `cs_zn_sum_bytes` |

On the C64 and the X16, every function that C# or F# imports has the prefix `cs_`, in C files too.

## Write the assembly

An assembly routine has to know where its arguments are and where to leave its result. Each processor
has a rule for this, its **calling convention**.

**ARM microcontrollers** (`pico2`, `r4`): the arguments are in `r0` to `r3`, and the result goes in
`r0`. The code must be Thumb code. This function takes nothing and returns 90:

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

**The 6502** (`c64`, `cx16`): C#'s `int` is C's `long` here, because C's `int` has only 16 bits. A
`long` argument comes in A, X, `__rc4` and `__rc5`, with the lowest byte first. A `long` result goes in
A, X, `__rc2` and `__rc3`. A pointer comes in `__rc2` and `__rc3`. The `__rc` names are places in
memory that the compiler uses like registers. The same function is:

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

**x64** has two rules. Windows and UEFI pass the first arguments in `rcx`, `rdx`, `r8` and `r9`. Linux,
macOS and Android use `rdi`, `rsi`, `rdx`, `rcx`, `r8` and `r9`. The result goes in `rax` on all of them.

**Arm64** is the same everywhere: arguments in `x0` to `x7`, result in `x0`.

A file whose name ends in a capital `.S` can use `#if`, as C can, to hold versions for several systems.
Test for `__x86_64__`, `__aarch64__`, `__APPLE__` (where names start with `_`) and `_WIN32`. You can also
put raw machine code in an assembly file, as `.byte` lines.

The complete routines of the example are
[sum-6502.s](https://github.com/OnurGumus/zero-csharp/blob/master/samples/native/SmallNativeSource/sum-6502.s)
and [sum-arm.S](https://github.com/OnurGumus/zero-csharp/blob/master/samples/native/SmallNativeSource/sum-arm.S).

## When the build stops

| Message | Cause and fix |
|---|---|
| `undefined symbol: zn_sum` (macOS adds a `_` in front) | The program calls the function, but no file for this target has it. Check the name in the table above, and the `ZeroTarget` of the file. If the call is behind a switch, check that the switch isn't set to `true` in the code. |
| `ZERO029: '...' isn't the name of a [FeatureSwitchDefinition]` | The `Feature` in the project file and the name in the code are not the same. The build stops because otherwise the switch would stay `false`, and your native code would silently never be used. |
| `ZERO021: '...' isn't a target` | A name in `ZeroTarget` is wrong. The message lists all targets. |
| `ZERO032` | On the C64 or X16, an import takes an address as `nint`, `nuint`, `IntPtr`, `UIntPtr`, `nativeint` or `unativeint`. Use a pointer type such as `byte*`. See below. |
| No clang | The build says how to install one. |

`ZERO032` exists because an address has 16 bits on these two machines, but those integer types become
32-bit numbers in a call, and then the arguments are in the wrong registers. The build checks all
imports in your project and the zero libraries it uses, also those you never call.

A switch from a library you use, or the SDK's own `Zero.DebugChecks`, is a valid `Feature` too. A switch
that is only named in an `ILLink.Substitutions.xml` file is not. A routine that nothing calls is no
error. It is left out of the program.

## Header files

`#include` in C and `.include` in assembly look for a file beside the source file, by a relative path.
To add more folders, set `ZeroNativeIncludePath`, with semicolons between them. When you change an
included file, the next build compiles again.

Assembly, and C that uses only your own headers and clang's (`stdint.h`, `stddef.h`), can be
built on any machine for any target. C that uses headers of the C library, such as `stdio.h`, needs the
headers of the target. A clang has them only for the system it runs on. So build such a file on the
system it is for, or give it a `ZeroTarget`.

## Which compiler is used

For the C64, the Commander X16, the Pico 2 and the Uno R4, the SDK brings the compiler: llvm-mos for the
first two and Arm Toolchain for Embedded for the others.

For Linux, Windows, macOS, the iOS simulator, Android and UEFI, the build uses the first clang it finds:
`clang`, or `clang-22` down to `clang-15`, on the `PATH`; then Xcode's; then the one in Homebrew's
`llvm`; and on Windows the one that LLVM's installer puts in `Program Files`. It must be able to
make code for the target's processor, x64 or arm64. Apple's and LLVM's own builds can do both. To choose
one yourself, set the property `ZeroClang` to its path.

One file is compiled separately for each target in its `ZeroTarget`. A file for both the C64 and the X16
must therefore work on both machines.

## See also

- [Call a C function](call-c-libraries.html#call-a-c-function): pointers, zero-ended texts and `unsafe`, step by step.
- [Build for the Commodore 64](../../platforms/c64/build-for-c64.html) and
  [Build for microcontrollers](../../platforms/microcontrollers/build-for-microcontrollers.html).

## In the zero-csharp repository

The example is `samples/SmallNativeSource.cs`. The tests run the native routines on the C64, the Pico 2
and the Uno R4, and the C# loop on all other targets, and expect the same output from all. They also
run them on the X16 when its emulator is installed. CI has no X16 emulator.
