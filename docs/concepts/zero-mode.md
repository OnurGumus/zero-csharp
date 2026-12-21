---
title: Zero mode
index: 1
---

# Zero mode

An ordinary .NET program needs the .NET runtime to run: either .NET is installed on the
machine, or the program carries the runtime and its libraries with it, megabytes of code
before your own. Neither works on a machine with a few kilobytes to spare, or with no
operating system at all.

Zero mode is C# (and F#) without that runtime. The compiler turns your program into machine
code ahead of time and links it into one file that needs nothing but the system's C library.
This program, built in zero mode, is a 12 KB executable on Linux and runs on a machine
without .NET:

<!-- sample: samples/Hello.cs program -->
```csharp
using System;

namespace HelloSample;

public static class Program
{
    public static void Main()
    {
        Console.WriteLine("Hello from zero-mode!");
    }
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Hello.fs program -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
printfn "Hello from zero-mode!"
```

```text
Hello from zero-mode!
```

It looks like any .NET program, and you build it with `dotnet build` and `dotnet run`.
[Your first program](../get-started/install-with-dotnet.html) walks you through making and running
it.

What changes is underneath. The runtime did three jobs for you, and in zero mode nobody does
them: it collected garbage, it ran your `catch` blocks, and it answered questions about types
at run time. This page shows what each loss means in code, then what you keep.

<a id="why-give-up-the-runtime"></a>

## What you give up, what you get

| | .NET | Zero mode |
|---|---|---|
| Memory | The garbage collector frees objects nothing points to | Default heap allocations last until exit. Use a [temporary scope](../how-to/memory/temporary-scopes.html) for work you repeat. |
| Errors | `catch` gets the exception | `catch` blocks don't run: a `throw` ends the program, unless [`Catch.Run`](../how-to/errors/recover-from-errors.html) is waiting for it |
| Reflection | `GetType().Name`, `Activator`, attributes read at run time | Source generators or [opt-in reflection](../how-to/libraries/use-reflection.html) for selected types |
| Library | The whole base class library | The common `System` types, and a library for the rest |
| Size | A self-contained program carries the runtime | Hello is 12 KB on Linux x64; the smallest program about 6 KB |
| Start | The JIT compiler turns code into machine code as it runs | No JIT: the program is machine code before it starts |
| Where it runs | Where .NET is installed or published for | Linux, macOS, Windows, Android, the iOS simulator, WebAssembly, DOS, UEFI with no operating system, the Commodore 64 and the Commander X16, microcontrollers, and .NET itself, from the same source ([Targets](targets.html)) |

The project's README sums it up as "C with proper generics": C#'s syntax, type safety and
generics, with programs the size of a C program's.

The next three sections go through the first three rows.

## Nothing is freed for you

`new` works as in .NET. So do boxing, `List<T>` and `a + b` on strings. They all take memory,
and with no garbage collector, nothing gives it back. Each pass of this loop makes a string
that stays for the rest of the run:

```csharp no-sample
for (int i = 0; i < 1_000_000; i++)
{
    string line = "n=" + i;   // a new string each time, never freed
    Console.WriteLine(line);
}
```

```text
 memory as the loop runs

 | "n=0" | "n=1" | "n=2" | "n=3" | ... grows until the program ends
```

For a program that runs and ends, such as a tool or a test, that is fine: the memory goes back
when the program exits. In a loop that runs for long, it is a leak. Here
`Console.WriteLine($"n={i}")` writes the line without making a string at all. When the program
needs temporary objects, open a [temporary scope](../how-to/memory/temporary-scopes.html)
inside the loop. The native SDK checks that the code finishes using them
before the scope closes. [Memory without a GC](memory.html) explains what can survive.

## catch blocks don't run

In .NET a `throw` unwinds the stack: each `finally` and `using` on the way runs, and the
nearest matching `catch` gets the exception. Zero mode has no runtime to unwind the stack. A
`throw`, a failed cast or an index out of range prints the exception's message and ends the
program. `try`, `catch` and `finally` still compile, but a `catch` block never runs.

To get past a failure, such as a missing file, you wrap the code in `Catch.Run`. It runs a
lambda and returns the exception the lambda threw, or `null` if it returned:

<!-- sample: samples/Catches.cs copy -->
```csharp
// Copies a file. A failure is one to report and go on from.
static Exception? Copy(string from, string to) => Catch.Run(() =>
{
    using var source = new FileStream(from, FileMode.Open, FileAccess.Read);
    using var target = new FileStream(to, FileMode.Create);
    source.CopyTo(target);
});
```

<div class="fs-alt"></div>

<!-- sample: samples/Catches.fs copy -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Copies a file. A failure is one to report and go on from.
let copy (from: string) (``to``: string) =
    Catch.result (fun () ->
        use source = new FileStream(from, FileMode.Open, FileAccess.Read)
        use target = new FileStream(``to``, FileMode.Create)
        source.CopyTo(target))
```

The caller tests the result with `is IOException` where .NET would have a `catch (IOException)`
clause. [Recover from errors](../how-to/errors/recover-from-errors.html) has the whole story,
including what happens to the `using`s that are skipped.

<a id="no-reflection"></a>

## Reflection is opt-in

By default the program keeps no member descriptions. You can compare two `Type` values,
but `Type.Name` and `System.Reflection` are unavailable. If you need to choose a property
or method at run time, the SDK can [generate reflection code](../how-to/libraries/use-reflection.html)
for selected types. This experimental feature is called `Zero.Reflection`.

[JSON serialization](../how-to/text/serialize-json.html) uses a source generator and
works with reflection turned off.

<a id="two-libraries-zerocore-and-lib"></a>

## What is still there

Most of what you write every day:

- **The language:** classes, structs, generics, interfaces, records, pattern matching, lambdas,
  spans, `async` and `await`. In F#, unions, pattern matching, `async` and `task`.
- **The common `System` types:** `string` and number formatting, dates, cultures, `List<T>`,
  `Dictionary`, `HashSet<T>`, `Math`, `Span<T>`, the vectors and `System.Numerics`.
- **A library for the rest:** [arenas](glossary.html#arena) and the collections that live in
  them, `Console` and text, files, processes, sockets, TLS, JSON and XML,
  [fibers](glossary.html#fiber) and tasks, and each machine's own API (`Dos`, `Uefi`, `C64`, the
  Pico 2's `Board`). The [reference](../reference/index.html) lists its types.

[What works as in .NET](what-works.html) goes through the parts with details worth knowing.
[Limits](limits.html) lists what doesn't port and what to use instead, and
[What to use instead](../from-dotnet/what-to-use-instead.html) maps .NET's libraries to this
one's.

One difference catches people who use SIMD. Zero mode can't ask the processor what it supports
while the program runs, so a check such as `Avx2.IsSupported` is decided when you build. It is
`false` unless the project names that instruction set in its `ZeroInstructionSet` property
([Use SIMD](../how-to/speed/use-simd.html#know-what-issupported-means-here)).

## Shipping a program

You may ship what you build. The library is MIT licensed, and nothing under bflat's AGPL licence
goes into your program. Some of the library is ported from other MIT-licensed code (.NET, F#'s
core library and BearSSL). A program that contains those parts must pass on their notices when
you distribute it, for example in a file next to it. The SDK package carries them in its
`THIRD-PARTY-NOTICES.txt`.

## How it works

Every C# program needs a core library: the code that defines `object`, `int` and `string`, and
that the compiler calls to allocate an object, check a cast or set up a static field. In .NET
that is part of the runtime. In zero mode that code is all the runtime there is, and it is
ordinary C#.

A zero program is built from two libraries:

```text
 your program
     |  uses
     v
 lib        arenas, collections, Console, files, sockets, fibers ...
     |  built on
     v
 zerocore   object, string, int, Span<T>, List<T> ...
            and the code the compiler calls: allocation, casts,
            interface calls, static fields, startup
     |  calls
     v
 the system's C library (calloc, write ...)
```

The split follows one rule: [zerocore](glossary.html#zerocore-and-lib) holds what the compiler
requires, and lib holds what programs choose to use. Both come with the SDK as IL, not machine
code. So each build compiles only the parts your program uses, makes generic code for your own
types, and generates code for the instruction set you named.

Every `new`, every box and every string concatenation calls the C library's `calloc`, which
zeroes the memory as C# requires. Nothing calls `free` for them.

The compiler is [bflat](glossary.html#bflat), a C# compiler that produces native programs. The
SDK downloads it and runs it; you don't call it yourself.

## Where to go next

- [Memory without a GC](memory.html) explains the biggest change from .NET.
- [Limits](limits.html) lists what doesn't port, and [What works as in .NET](what-works.html)
  what does.
- [Your first program](../get-started/install-with-dotnet.html) builds and runs one.

<a id="bflat-and-the-fork"></a>

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

**The smallest program.** `samples/Tiny.cs` is about 6 KB on Linux x64, and `samples/Minimal.cs`,
a hello world through `puts`, about 11 KB. Both are measured without debug information, a
symbol table or section headers, and `Tiny` also leaves out the crash trace and the unwind
tables it reads. `Tiny` calls the C library's `puts` directly through `[DllImport]`, with a
NUL-terminated string on the stack, so it needs neither `Console` nor `string`:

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

The `unsafe` block and the `// SAFETY:` comment follow the
[updated memory safety rules](safety-rules.html).

**bflat and the fork.** [bflat](https://flattened.net/) has a zero mode of its own,
`--stdlib:zero`, with a small core library called zerolib. This repository needs a fork,
[OnurGumus/bflat](https://github.com/OnurGumus/bflat), which matters here mostly as a compiler:

- **It compiles C# 15.** Its Roslyn is the one shipped with the .NET 11 SDK, and a
  `--compiler-feature` option turns on the [updated memory safety rules](safety-rules.html)
  that every sample is written under.
- **Instruction sets come only from `-m`.** Zero mode has no run-time CPU detection, so a
  check such as `Dp.IsSupported` (Arm's dot-product instructions) is `false` unless the build
  names that instruction set with `-m`. The SDK's `ZeroInstructionSet` property is passed as
  `-m`.
- **It ships the .NET 10 GA JIT**, which fixes static-field stores that the RC1 JIT in upstream
  bflat miscompiles on x64.

The fork also fixes and extends zerolib (strings, arrays, static fields, casts, SIMD). Those
changes only matter if you build with `--stdlib:zero`. The repository's `build.sh` doesn't: it
uses its own core library instead. [Build from the repository](../how-to/platforms/build-from-the-repository.html) shows how to get and
build the fork.

**zerocore.** `zerocore/` replaces zerolib, under the MIT license. The code the compiler calls
(allocation, casts, interface dispatch, static fields, startup) is the C# in
`zerocore/Runtime/` and a small assembly file per architecture in `zerocore/native/`; the rest
is .NET's types, written again for zero mode. `build.sh` compiles it from source and passes it
to bflat with `--stdlib:none`, so nothing AGPL-licensed ends up in the binaries. Much of it is
a contract with the compiler, which looks types, methods and fields up by name; those names
can't be changed.

**lib.** `lib/` is ordinary C# built on top of zerocore. Each of the two is compiled once into
an IL assembly, and each program references both.

**Notices.** `zerocore/`, `lib/` and `fsharp/` each have a `THIRD-PARTY-NOTICES.txt` saying
which of their parts are ported from MIT-licensed code (.NET, F#'s core library, BearSSL).
`build.sh` combines the three into one `THIRD-PARTY-NOTICES.txt` in the SDK's payload; the
package also carries zerocore's at its root and lib's as `lib-THIRD-PARTY-NOTICES.txt`.
