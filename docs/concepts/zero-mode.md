---
title: Zero mode
index: 1
---

# Zero mode

Zero mode is C# without .NET's runtime. The compiler turns the program into native code ahead of time
and links it into one self-contained executable that needs only the C library. That program carries
no garbage collector, no reflection and little of the base class library, and its `catch` blocks
don't run. What is left is C#'s syntax, type safety and generics, with binaries the size of a C
program's. The repository's README puts it as "C with proper generics".

## Why give up the runtime

A normal .NET program brings `System.Private.CoreLib` and a native runtime with it: megabytes of code
before your own. Zero mode drops both. The smallest sample, `samples/Tiny.cs`, is about 6 KB on Linux
x64, and a hello world through `puts` about 11 KB, without debug information, a symbol table or
section headers (`Tiny` also leaves out the crash trace and the unwind tables it reads).

<!-- sample: samples/Tiny.cs file -->
```csharp
// Example: Smallest possible bflat binary (~6 KB on Linux x64).
// Build: ./build.sh Tiny   (build.sh adds -Os)

using System.Runtime.InteropServices;

namespace TinySample;

public static class Program
{
    [DllImport("libc")]
    static unsafe extern int puts(byte* s);

    public static int Main()
    {
        byte* msg = stackalloc byte[] { (byte)'H', (byte)'i', 0 };
        unsafe { puts(msg); } // SAFETY: msg is NUL-terminated.
        return 0;
    }
}
```

The price is what the runtime used to do. Nothing collects garbage, so what `new` makes is never
freed: fine for a short program, and arenas fix it when it matters (see
[Memory without a GC](memory.html)). Nothing unwinds, so `catch` blocks don't run: a `throw`, a
failed cast or an index out of range prints a message and ends the program, unless a
[`Catch.Run`](../how-to/errors/recover-from-errors.html) is waiting for it, which gets the exception
back. And many library types you know from .NET are not there; `lib/` supplies the ones these
programs need. The same program also builds for macOS, Windows, Android, WebAssembly, DOS, UEFI, the
Commodore 64 and the Commander X16, microcontrollers, and as an ordinary .NET program (see
[Targets](targets.html)).

## bflat and the fork

[bflat](https://flattened.net/) is a C# compiler that produces native programs directly. It has a zero mode of its own, `--stdlib:zero`, with a small core library
called zerolib.

This repository needs a fork of it, [OnurGumus/bflat](https://github.com/OnurGumus/bflat). The fork
matters here mostly as a compiler:

- **It compiles C# 15.** Its Roslyn is the one shipped with the .NET 11 SDK, and a
  `--compiler-feature` option turns on the [updated memory safety rules](safety-rules.html) that every
  sample is written under.
- **Instruction sets come only from `-m`.** Zero mode has no run-time CPU detection, so a check such
  as `Dp.IsSupported` is `false` unless the build names that instruction set with `-m`.
- **It ships the .NET 10 GA JIT**, which fixes static-field stores that the RC1 JIT in upstream bflat
  miscompiles on x64.

The fork also fixes and extends zerolib (strings, arrays, static fields, casts, SIMD). Those changes
only matter if you build with `--stdlib:zero`. The repository's `build.sh` doesn't: it uses its own core
library instead. [Install](../get-started/install.html) shows how to get and build the fork.

## Two libraries: zerocore and lib

Every C# program needs a core library: the assembly that defines `object`, `int` and `string`, and that
holds the code the compiler calls to allocate objects, check casts and set up static fields. In zero
mode that code is all the "runtime" there is.

**`zerocore/` is the core library.** It replaces zerolib, under the MIT license. The code the
compiler calls (allocation, casts, interface dispatch, static fields, startup) is about 4,800 lines of
C# in `zerocore/Runtime/` and a small assembly file per architecture; the rest is .NET's types,
written again for zero mode: `string`, numbers and their formats, dates, cultures, .NET's main
collections, `Math`, `Span<T>`, the vectors and `System.Numerics`. `build.sh` compiles it from source
and passes it to bflat with `--stdlib:none`, so nothing AGPL-licensed ends up in the binaries. Every
`new`, boxing and string concatenation calls `calloc`, which zeroes memory as C# requires, and nothing
is ever freed. Much of it is a contract with the compiler, which looks types, methods and fields up by
name; those names can't be changed.

**`lib/` is the library programs use.** It is ordinary C# built on top of zerocore, and it is where
zero mode gets what .NET's base class library would otherwise provide: arenas and the collections
that live in them, `Console` and text, files, processes, sockets, TLS, JSON and XML, fibers and
tasks, and each machine's own API (`Dos`, `Uefi`, `C64`, the Pico 2's `Board`). The
[reference](../reference/index.html) lists its types.

The split follows one rule: zerocore holds what the compiler requires, and `lib/` holds what programs
choose to use. Each is compiled once into an IL assembly, and each program references both. Because
the assembly holds IL, not native code, every program's build compiles only the parts it uses,
instantiates generics for its own types, and generates code for its own `-m` flags.

Some of zerocore, of `lib/` and of the F# libraries is ported from MIT-licensed code (.NET, F#'s core
library, BearSSL); a program that contains those parts must pass on their notices when it is
distributed. `zerocore/`, `lib/` and `fsharp/` each have a `THIRD-PARTY-NOTICES.txt` saying which
parts, and the SDK's package carries all three in one `THIRD-PARTY-NOTICES.txt`.

## Where to go next

- [Memory without a GC](memory.html) explains the biggest change from .NET.
- [Limits](limits.html) lists what doesn't port from .NET, and [What works as in .NET](what-works.html)
  what does.
- [Your first program](../get-started/first-program.html) builds and runs one.
