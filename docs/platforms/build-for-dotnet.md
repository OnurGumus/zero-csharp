---
title: Build for .NET
index: 3
---

# Build for .NET

The same project that gives you a small native program can also be built as an ordinary .NET program. You don't need a
second copy of the code. This is useful for three things:

- **Find a bug.** You get .NET's debugger and profilers.
- **Compare.** If the native program and the .NET program give different results, you know where to look.
- **Share code.** A library can serve [zero programs](../get-started/zero-mode.html) and ordinary .NET projects.

You need the .NET SDK 11, on Linux or macOS. **On Windows** you also need a Zero SDK newer than 0.27.0. With 0.27.0 the build
stops there with error ZERO016.

## Build and run

This program counts the words in a file:

```csharp no-sample
using System;
using System.IO;

string text = File.ReadAllText(args[0]);
int words = text.Split(' ').Length;
Console.WriteLine($"{words} words");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System.IO

[<EntryPoint>]
let main args =
    let text = File.ReadAllText args[0]
    let words = text.Split(' ').Length
    printfn "%d words" words
    0
```

The file `notes.txt` has five words on two lines:

```text
one two three
four five
```

The project is called `MyApp`, and its project file has nothing special in it. Build the native program and run it:

```bash
dotnet build
bin/Debug/zero03/MyApp notes.txt
```

```text
4 words
```

Four is wrong. Is that a mistake in the program, or does the native build behave differently from .NET? Add
`-p:ZeroTarget=dotnet` to build the same code for .NET:

```bash
dotnet build -p:ZeroTarget=dotnet
dotnet bin/Debug/net11.0/MyApp.dll notes.txt
```

```text
4 words
```

Both give 4, so the mistake is in the program: it splits the text only at spaces, and not at the end of a line. If only the
native program had been wrong, you would have a small example of a difference between the two builds.

Your editor can now debug the program like any other .NET program. [Use .NET's
debugger](../errors/debug-a-program.html#use.nets-debugger-instead) shows how.

**A good result on .NET doesn't prove that the native program is right.** .NET has a garbage collector, so it hides mistakes with
memory. [What is different on .NET](#what-is-different-on.net) lists what you can't test there.

### Choose .NET for every build

If you don't want to write `-p:ZeroTarget=dotnet` each time, put a file named `Directory.Build.props` next to the project:

```xml
<Project>
  <PropertyGroup>
    <ZeroTarget>dotnet</ZeroTarget>
  </PropertyGroup>
</Project>
```

The project file itself is the wrong place for it, because the SDK has to know the target before it reads your project.

To build the native program and the .NET program with one command, use `ZeroTargets` instead. [Build for several
targets](build-for-another-target.html#build-for-several-targets) shows how.

<a id="two-modes-whose-task"></a>

## Choose whose types you use

Zero has its own `Task`, `Stream`, `Socket`, timers and `Console`. They have the same names as the types of .NET, which is why
ordinary code compiles in zero mode. In a build for .NET, both kinds exist. The property
[`ZeroDotnetTypes`](../reference/glossary.html#zerodotnettypes) says which ones your code gets:

| | `Zero` (the default) | `Net` |
|---|---|---|
| `Task`, streams, sockets, `Console` | Zero's | .NET's |
| `Task.Run` | starts a [fiber](../reference/glossary.html#fiber), and one fiber runs at a time | uses the thread pool, so work runs in parallel |
| Good for | debugging, because the program behaves like the native one | libraries that other .NET code calls |
| Works together with other .NET libraries | not if they take or return a `Task` or a stream | yes |

Arenas, fibers, channels and [`Catch.Run`](../reference/glossary.html#catch.run) are there in both.

So keep the default when you look for a bug in a program, and choose `Net` when you write a library for everyone:

```bash
dotnet build -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net
```

You can also set `ZeroDotnetTypes` in the project file.

<a id="libraries"></a>

## Make a library

Whether a project can be a library depends on the language and on the types you chose:

| | C# | F# |
|---|---|---|
| `Zero` | no libraries, only programs | libraries for F# programs that are also built with `Zero` |
| `Net` | libraries for every .NET project | libraries for every .NET project |

With `Net`, the result is an ordinary .NET library. A C# console program that has never heard of Zero can use it. `dotnet pack`
makes the package:

```bash
dotnet pack -p:ZeroTarget=dotnet -p:ZeroDotnetTypes=Net
```

The package names the Zero library it needs as a dependency, so a project that installs yours gets both.

**Use the same `ZeroDotnetTypes` in a program and in all its Zero libraries.** Otherwise the program would contain Zero's library
twice, each with its own `Arena` type. The SDK stops such a build with error ZERO016.

One package can serve zero programs and .NET programs together. [Make a library for zero programs and .NET
programs](build-for-another-target.html#make-a-library-for-zero-programs-and.net-programs) shows the project file.

### In F#

- With `Zero`, you have Zero's `task`, `async`, `MailboxProcessor`, `temporary { }` and `arena frame { }`.
- With `Net`, `task` and `async` are the ones of FSharp.Core. `temporary { }` and `arena frame { }` don't exist. Write
  `use scope = Temporary.Open()` in code that is built for both.
- `[<Safety "why">]` and `[<RequiresUnsafe>]` work in both, and so does the check of unsafe calls (ZERO007).

<a id="publish-with-nativeaot"></a>

## Publish without the .NET runtime

The program above needs an installed .NET to run. .NET can also make a single native program itself. This is called
NativeAOT:

```bash
dotnet publish -c Release -p:ZeroTarget=dotnet -p:PublishAot=true
bin/Release/net11.0/osx-arm64/publish/MyApp notes.txt
```

`osx-arm64` is a Mac with Apple Silicon. On other machines the folder is called `linux-x64`, `win-x64` and so on.

This is still a .NET program, with .NET's garbage collector inside. It works with both kinds of types, and Zero's library
causes no trim or AOT warnings.

If the program uses fibers, channels or `await` on Zero's tasks, it needs SDK 0.22.0 or newer. With 0.21.0 it stops at the first
fiber with a `PlatformNotSupportedException`.

## Files next to the program

- **`libzerocompat.dylib`** (macOS) or **`libzerocompat.dll`** (Windows, with an SDK newer than 0.27.0) is a small native library.
  Zero's files, sockets and console call functions of the C library of Linux, and this file provides them on the other systems.
  Keep it with the program. `dotnet publish` copies it for you.
- With an SDK newer than 0.27.0, a build without a runtime identifier also has a `runtimes` folder with the Windows files. The
  same output then runs on Windows, even if you built it on Linux or macOS.

<a id="whats-different-on.net"></a>

## What is different on .NET

A zero program that is built for .NET gives the same results, but some things
work differently inside. This part says what you can't test on .NET, what can surprise you, and how to find code that is only safe in
[zero mode](../get-started/zero-mode.html).

The most important rule: **check memory and error handling on the native program.** Those are the two parts where .NET is more
forgiving.

<a id="whats-different-on-net"></a>

### Memory

.NET has a garbage collector, which removes objects that nobody uses. Zero mode has none.

- **A program that slowly runs out of memory looks healthy on .NET.** In zero mode, objects outside a scope or an arena stay
  until the program ends.
- **Temporary scopes do nothing.** `Temporary.Open()` compiles, but the garbage collector owns the objects. Only the native build
  checks that nothing leaves a [temporary scope](../memory/temporary/temporary-scopes.html).
- **An [arena](../reference/glossary.html#arena) holds no objects.** The memory that you take from it directly, such as spans
  and buffers, works as in zero mode, and is freed with the arena. But an object made with `new` goes to the garbage collector,
  even after `AllocateObjectsHere`.
- **The size limit of an arena doesn't count objects.** `maxCapacity` limits only the memory that you take from the arena
  itself. A request that builds a huge list therefore never [runs out of its budget](../errors/catch-null-references.html#survive-running-out-of-memory).
  .NET can only limit the whole program, with `GCHeapHardLimit`.
- **Fewer mistakes with arenas are found.** A Debug build for .NET still stops when you use an `ArenaList` or another arena
  collection after its memory was freed. But it doesn't notice a span or a pointer to freed memory. A native Debug build for
  Linux, macOS, Windows or the iOS simulator does, with [page protection](../memory/checks/catch-arena-mistakes.html#sdk-defaults). On .NET,
  `Arena.PageProtection` is always `None`, and setting it does nothing.

### Errors

`try`, `catch`, `finally` and `using` [work as on .NET](../errors/recover-from-errors.html) in a native program that the SDK
builds. These things still differ:

| | Native | .NET |
|---|---|---|
| An exception leaves the body of a `Parallel.For` | It ends the program, even with a `try` around the loop | A `catch` around the loop gets it |
| An exception leaves a static constructor | It ends the program | You can catch a `TypeInitializationException` |
| `Wait()` or `Result` on a task that failed | It throws the exception itself | With `ZeroDotnetTypes=Net`, it throws an `AggregateException` that contains it |
| `catch ... when (...)` in C# | [The build refuses it](../errors/recover-from-errors.html#what-the-build-refuses) with `ZERO039` | It works |

So put the `try` inside the body of a parallel loop, and wait with `GetAwaiter().GetResult()` where you catch a certain type
of exception. Then both builds do the same. In F#, `when` works in both. Don't let the condition
depend on something that a `finally` inside the `try` changes, and don't let it throw: .NET may test it before that `finally`,
and ignores an exception in it. The native build tests it after the `finally`, and such an exception replaces the first one.

Some native programs [don't run `catch` and `finally` blocks](../errors/without-catch-blocks.html) at all, for example a native
library. On .NET the same code runs them.

A null reference gives you a `NullReferenceException` in both builds. [UEFI is
different](../errors/catch-null-references.html#what-differs-by-target): there, nothing notices the null reference, and the
program goes on with wrong data or crashes. A test on .NET doesn't show you this, so check for null yourself in such a program.

### Fibers and threads

A [fiber](../reference/glossary.html#fiber) is a function that takes turns with others on one thread. Zero's `Task`, `await` and
channels use them. On .NET, each fiber is a system thread of its own, but still only one of them runs at a time. The order of the
work stays the same. Two things are different:

- Changing from one fiber to another costs about a microsecond.
- A call that waits inside .NET or the system, such as `Thread.Sleep`, stops all the other fibers too.

This is true for the default types, `ZeroDotnetTypes=Zero`. With `Net`, `Task` is .NET's own, and `Task.Run` runs work [in
parallel](#two-modes-whose-task).

<a id="threadstatic-fields"></a>

#### Fields with `[ThreadStatic]`

A `[ThreadStatic]` field has a separate value for each thread. In zero mode, the fibers of one thread share it. On .NET each fiber is a
thread, so without help each fiber would see a value of its own.

**In a C# program** with the default types, the build adds code that copies the value from one fiber to the next when they take
turns. You notice this only when the build can't add that code. Then it gives the warning **ZERO024**, and each fiber keeps a
value of its own. The usual fix is to make the class `partial`:

```csharp no-sample
static partial class Counter
{
    [ThreadStatic] static int s_requests;
}
```

A `partial` class always works for simple fields. If the class isn't `partial`, the build reaches the field from outside, and that
isn't possible for a field whose type is private to its class, or for a field of a struct.

These fields are never copied:

- a field whose type is a struct, except numbers, pointers and enums;
- a field of a generic class.

**In F#, and with `ZeroDotnetTypes=Net`,** only the fields of Zero's own library are copied. The fields of your program aren't, and
there is no warning. Don't use such a field there to share a value between fibers.

### Text, dates and cultures

A culture is a set of rules for a language and a country, for example how to write a date. Like the native program, a program
on .NET starts without any culture: it runs in *invariant* mode, where strings are compared by the codes of their characters.

If your program names a culture, such as `de-DE`, set this in the project file. The build for .NET then uses .NET's own
cultures:

```xml
<PropertyGroup>
  <InvariantGlobalization>false</InvariantGlobalization>
</PropertyGroup>
```

On Linux, this needs the ICU library to be installed. The native program doesn't need the setting. It has about 80 cultures
built in, and carries them when the program names one.

### Encryption and TLS

Hashes, ciphers, certificates and `SslStream` are .NET's own in this build, and Zero's in the native program. `SslStream` uses
Zero's sockets in both.

### Native libraries

.NET lets a program set one function that finds the libraries of its `DllImport` methods. Zero's library already uses that place,
so `NativeLibrary.SetDllImportResolver` throws for your program. With an SDK newer than 0.27.0, give your function to
`NativeResolver.Other` instead. It is asked for every name that Zero doesn't know. Put this in `#if ZERO_DOTNET`, because the
native targets link their libraries during the build.

<a id="objects-move"></a>

### Code that keeps an address

In zero mode an object stays at the same place in memory. .NET's garbage collector moves objects around. Ordinary code doesn't notice.
Code that works with pointers does: an old address then points at something else, and the program fails rarely, and far from the cause.

So in code that you also build for .NET, don't:

- use a pointer from `Unsafe.AsPointer` to a field or an array element after the statement that made it;
- use a pointer from `fixed` after the end of the `fixed` block;
- store a reference as a number, with `Unsafe.As<T, nint>`, and turn it back later.

To search for such mistakes, start the program with `ZERO_GC_STRESS=1`. The garbage collector then moves every object every few
milliseconds, and a kept address goes wrong quickly:

```bash
ZERO_GC_STRESS=1 dotnet bin/Debug/net11.0/MyApp.dll
```

See also: [Debug a program](../errors/debug-a-program.html), and [What behaves
differently](../from-dotnet/what-behaves-differently.html), for code that comes from .NET.

## See also

- [Create a library](../guides/libraries/create-a-library.html): make a library and share it as a package.
- [Write F#](../fsharp/write-fsharp.html): what F# has in zero mode.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- In C#, a project's own types take the place of .NET types with the same name, but the types of a referenced library don't. So with
  `Zero`, a C# program compiles the library's source into itself. F# prefers the referenced types, so F# projects use one
  assembly, `ZeroCSharp.Dotnet`. With `Net` no name is taken twice, and both languages use `ZeroCSharp.Dotnet.Net`.
- `dotnet/README.md` lists every sample check that comes out differently on .NET, and why.
