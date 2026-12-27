---
title: Zero mode
index: 2
---

# Zero mode

An ordinary .NET program doesn't run by itself. It needs the **.NET runtime**, a large program
that starts yours, translates its code for the processor, and frees the memory it no longer
needs. Either the user has .NET installed, or you ship the runtime with your program, which adds
megabytes. On a machine with a few kilobytes, or with no operating system, neither is possible.

**Zero mode** is C# and F# without that runtime. The compiler turns your program into code for
the processor while you build, and puts it in one file. That file needs only what the system
itself brings. This program is a 12 KB file on Linux, and it runs on a machine without .NET:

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

The code looks like any .NET program, and you use `dotnet build` and `dotnet run` as always.
[Your first program](install-with-dotnet.html) shows how to make a project.

The runtime also did two jobs for you, and in zero mode nobody does them. It freed memory, and it
answered questions about types while the program ran. A third job, running your `catch` blocks, is
done by code that the SDK adds while it builds. This page shows what that means for your code, and
then what still works as before.

<a id="why-give-up-the-runtime"></a>

## What you give up, what you get

| | .NET | Zero mode |
|---|---|---|
| Memory | The garbage collector frees objects nobody uses | An object from `new` stays until the program ends, unless you create it in a [temporary scope](../memory/index.html#a-temporary-scope) or another place that frees it |
| Errors | `catch` gets the exception | The same, for [almost every form](../errors/recover-from-errors.html#what-the-build-refuses). SDK 0.27.0 and earlier need [`Catch.Run`](../errors/without-catch-blocks.html) |
| Reflection (asking about types while the program runs) | `GetType().Name`, `Activator`, attributes | Only for types you select, with [opt-in reflection](../guides/generated-code/use-reflection.html), or code made while building |
| Library | All of .NET's library | The common `System` types, and a library of its own for the rest |
| Size | A program that brings its own runtime is megabytes | The program above is 12 KB on Linux x64. The smallest one is about 6 KB |
| Start | Code is translated for the processor as it runs | It is already translated |
| Where it runs | Where .NET runs | Linux, macOS, Windows, Android, the iOS simulator, WebAssembly, DOS, PCs without an operating system (UEFI), the Commodore 64 and the Commander X16, microcontrollers, and .NET itself, from the same source ([Targets](../platforms/targets.html)) |

The next three sections explain the first three rows.

## Nothing is freed for you

`new` works as in .NET. It takes a piece of memory for the object. So do `List<T>`, joining
strings with `+`, and storing a number in an `object`. But with no garbage collector, nothing
gives that memory back. Each pass of this loop makes a string that stays until the end:

```csharp no-sample
for (int i = 0; i < 1_000_000; i++)
{
    string line = "n=" + i;   // a new string each time, never freed
    Console.WriteLine(line);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
for i in 0 .. 999_999 do
    let line = "n=" + string i   // a new string each time, never freed
    Console.WriteLine(line)
```

```text
 memory as the loop runs

 | "n=0" | "n=1" | "n=2" | "n=3" | ... grows until the program ends
```

If your program does its work and ends, that is fine. The system takes the memory back when the
program exits. If your program runs for a long time, you have to do something about such a loop,
and there are easy ways. Here `Console.WriteLine($"n={i}")` in C# prints the line without making
a string. In F#, `Console.Write "n="` and then `Console.WriteLine i` does. When a loop really needs
new objects, one line, `using var scope = Temporary.Open();`, frees them at the end of each round.

[Memory without a GC](../memory/index.html) shows the ways and helps you choose.

<a id="catch-blocks-dont-run"></a>

## Errors work as in .NET

An error such as a missing file throws an exception, and you catch it with `try` and `catch`. On the way to
the handler, `finally` blocks run and `using` closes what it holds:

<!-- sample: sdk/test/fixtures/cserrors/Program.cs copy -->
```csharp
string[] names = ["a.txt", "b.txt", "c.txt"];
foreach (string name in names)
{
    try
    {
        Copy(name, name + ".bak");
        Console.WriteLine($"copied {name}");
    }
    catch (IOException e)
    {
        Console.WriteLine($"skipped {name}: {e.Message}");
    }
}

static void Copy(string from, string to)
{
    using var source = new FileStream(from, FileMode.Open, FileAccess.Read);
    using var target = new FileStream(to, FileMode.Create);
    source.CopyTo(target);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fserrors/Program.fs copy -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
let copy (from: string) (``to``: string) =
    use source = new FileStream(from, FileMode.Open, FileAccess.Read)
    use target = new FileStream(``to``, FileMode.Create)
    source.CopyTo(target)

for name in [ "a.txt"; "b.txt"; "c.txt" ] do
    try
        copy name (name + ".bak")
        printfn "copied %s" name
    with :? IOException as e ->
        printfn "skipped %s: %s" name e.Message
```

A program can also catch its own mistakes, such as an index outside an array. An exception that nobody catches
prints its message and ends the program.

.NET's runtime does this work with tables that describe every method. A zero program has none, so the SDK rewrites
each `try` while it builds. Three things follow from that:

- **You need an SDK newer than 0.27.0.** In 0.27.0 and earlier, `catch` blocks compile, but never run.
- **A few forms are refused**, such as a `when` condition on a C# `catch`. The build says so with
  [ZERO039](../errors/recover-from-errors.html#what-the-build-refuses).
- **In a native library, and in a program with GPU kernels, handlers don't run.** Use
  [`Catch.Run`](../errors/without-catch-blocks.html) there.

A copy leaves about 8,500 bytes in memory, mostly the buffers of the two
files. If you copy files in a loop, [open a temporary scope for each copy](../errors/recover-from-errors.html#free-the-memory-of-each-try).
Check the exception inside the scope and return a status.

[Recover from errors](../errors/recover-from-errors.html) has the rest.

<a id="no-reflection"></a>

## Reflection is opt-in

**Reflection** means asking about types while the program runs: what a type is called, which
properties it has. .NET stores a description of every type for this. A zero program doesn't,
because the descriptions would make it bigger. So you can compare two `Type` values, but
`Type.Name` and `System.Reflection` aren't there.

You may not miss it. [JSON serialization](../guides/formats/serialize-json.html), which often uses
reflection in .NET, works here with code that is made while you build. If you do need to
find a property or a method by name, the SDK can
[add descriptions for the types you select](../guides/generated-code/use-reflection.html). This feature,
`Zero.Reflection`, is experimental.

<a id="two-libraries-zerocore-and-lib"></a>

## What still works

Most of what you write every day:

- **The language.** Classes, structs, generics, interfaces, records, pattern matching, lambdas,
  spans, `async` and `await`. In F#, also unions, `async { }` and `task { }`.
- **The common `System` types.** `string`, numbers and their formats, dates, cultures, `List<T>`,
  `Dictionary`, `HashSet<T>`, `Math`, `Span<T>` and `System.Numerics`.
- **Input and output.** `Console`, files, other programs, network connections, JSON and XML.

There are also things that .NET doesn't have, for example [arenas](../reference/glossary.html#arena), which
free many objects at once, [fibers](../reference/glossary.html#fiber), which are very light threads, and
access to the hardware of small machines. The [reference](../reference/library/index.html) lists all
types.

[What works as in .NET](../from-dotnet/what-works.html) goes through the details, [Limits](../from-dotnet/limits.html) lists
what doesn't work and what to do instead, and
[What to use instead](../from-dotnet/what-to-use-instead.html) goes from .NET's libraries to
the ones here.

One difference is easy to miss. Newer processors have extra instructions that work on several
numbers at once (SIMD). .NET code checks for them with, for example, `Avx2.IsSupported`, while the
program runs. In zero mode the answer is fixed when you build, and it is `false` unless you name
the instructions in the project's `ZeroInstructionSet` property. The program still works, but it
takes the slower path. [Use SIMD](../guides/speed/use-simd.html#know-what-issupported-means-here)
explains the setting.

## May I ship what I build?

Yes. The library has the MIT license. The compiler, bflat, has the AGPL license, but none of its
code goes into your program.

Some parts of the library come from other projects with the MIT license: .NET, F#'s core library
and BearSSL. A program that contains those parts must come with their notices, for example in a
text file next to it. The SDK package has them in `THIRD-PARTY-NOTICES.txt`.

## How it works

You don't need this part to use zero mode.

A C# program always needs some code that it didn't bring itself: something must define `object`
and `string`, find memory for `new`, and check a cast. In .NET the runtime does this. In zero
mode it is an ordinary library, written in C#, and only the parts you use go into your program.

There are two libraries, and both come with the SDK:

```text
 your program
     |  uses
     v
 lib        arenas, collections, Console, files, sockets, fibers ...
     |  uses
     v
 zerocore   object, string, int, Span<T>, List<T> ...
            and what the compiler needs: finding memory, casts,
            interface calls, static fields, starting the program
     |  uses
     v
 the system's C library (calloc, write ...)
```

[zerocore](../reference/glossary.html#zerocore-and-lib) holds what every C# program needs. lib holds what you
may want to use as well.

The system's C library is the lowest layer. Every operating system has one, and C programs use
it too. Zero mode calls its function `calloc` for each `new`. `calloc` finds memory and fills it
with zeros. A C program would later call `free` to give the memory back, but zero mode doesn't do
that for an object, because it can't know when you are done with it.

The compiler is [bflat](../reference/glossary.html#bflat). The SDK downloads it and runs it for you.
[How a project builds](../reference/how-a-project-builds.html) follows a build step by step.

## Where to go next

- [Memory without a GC](../memory/index.html) explains the biggest difference from .NET.
- [Limits](../from-dotnet/limits.html) lists what doesn't work, and [What works as in .NET](../from-dotnet/what-works.html)
  what does.
- [Your first program](install-with-dotnet.html) builds and runs one.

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
[updated memory safety rules](../memory/safety-rules.html).

**bflat and the fork.** [bflat](https://flattened.net/) has a zero mode of its own,
`--stdlib:zero`, with a small core library called zerolib. This repository needs a fork,
[OnurGumus/bflat](https://github.com/OnurGumus/bflat), which matters here mostly as a compiler:

- **It compiles C# 15.** Its Roslyn is the one shipped with the .NET 11 SDK, and a
  `--compiler-feature` option turns on the [updated memory safety rules](../memory/safety-rules.html)
  that every sample is written under.
- **Instruction sets come only from `-m`.** Zero mode has no run-time CPU detection, so a
  check such as `Dp.IsSupported` (Arm's dot-product instructions) is `false` unless the build
  names that instruction set with `-m`. The SDK's `ZeroInstructionSet` property is passed as
  `-m`.
- **It ships the .NET 10 GA JIT**, which fixes static-field stores that the RC1 JIT in upstream
  bflat miscompiles on x64.

The fork also fixes and extends zerolib (strings, arrays, static fields, casts, SIMD). Those
changes only matter if you build with `--stdlib:zero`. The repository's `build.sh` doesn't: it
uses its own core library instead. [Build from the repository](../platforms/build-from-the-repository.html) shows how to get and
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
