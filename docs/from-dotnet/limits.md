---
title: Limits
index: 8
---

# Limits

This page lists what your .NET code can't do in [zero mode](../get-started/zero-mode.html), which is C# or F#
compiled to a native program without the .NET runtime. Each entry says what happens when you try,
and what to write instead.

Most of the language works: classes, structs, generics, interfaces, records, pattern matching,
lambdas, `async` and `await`. [What works as in .NET](what-works.html) lists the parts that work.
The limits come from two causes. The .NET runtime isn't there, so nothing collects garbage or
describes types while the program runs. And only a part of .NET's library is there.

## The four limits every program meets

### Memory isn't freed for you

There is no garbage collector. An object you make with `new`, a string you make with `+`, and a
number stored in an `object` all keep their memory until the program ends. A program that runs
for a second doesn't notice. A server that makes strings for every request grows until it runs
out of memory.

For a program that keeps running, open a [temporary scope](../reference/glossary.html#temporary-scope) around
the work you repeat. It is a block, and the objects made inside it are freed together when the
block ends. [Memory without a GC](../memory/index.html) explains this and the other ways.

<a id="native-exception-handlers"></a>

### Some exception handlers are refused

`try`, `catch`, `finally` and `using` work as in .NET. The build refuses a few forms with
[ZERO039](../errors/recover-from-errors.html#what-the-build-refuses): a C# `catch` with a `when` condition, a
`try` in an iterator, and `stackalloc` inside a `try`.

In a native library, in a program with GPU kernels, and with SDK 0.27.0 or earlier, `catch` and `finally` don't run at all.
[When catch blocks don't run](../errors/without-catch-blocks.html) shows what to write there.

### A type can't describe itself

Reflection is looking up a type's name, properties or methods while the program runs. The program
doesn't keep that information, so `typeof(Person).Name` is a compile error (`CS1061`). You can
still compare two types, as in `typeof(T) == typeof(int)`. Don't keep the type of a pointer or a
function pointer in a static field to compare it later: `s_type == typeof(int*)` can be `false`,
as it can in a .NET NativeAOT program.

Most programs need reflection only for JSON, and
[`JsonSerializer`](../guides/formats/serialize-json.html) works without it, because the build writes
the code that reads and writes your types. If you do need to look up members by name,
[`Zero.Reflection`](../guides/generated-code/use-reflection.html) does it for types you choose when
you build. It is experimental and off by default.

### Only a part of .NET's library is there

The common types of `System` are there, with .NET's names and results. For some others, this
library has a type of its own, such as `Fiber` instead of `Thread`. NuGet
packages made for .NET can't be used, because they need .NET's libraries. [What to use
instead](what-to-use-instead.html) goes through .NET's libraries one by one.

<a id="what-doesnt-work"></a>
<a id="every-limit-by-what-you-were-doing"></a>

## Every limit, by topic

In these tables, "compile error" means that `dotnet build` stops and names the line. "Stops the
program" means that it builds, and then ends with a message when it reaches that line.

The rows about enums and events describe a newer build than SDK 0.27.0. In 0.27.0, an enum prints
its number on every target, and an event compiles only with an `add` and a `remove` of its own.

### The language

| In .NET you write | What happens here | Write instead |
|---|---|---|
| `Type.Name`, `System.Reflection`, `Activator` | Compile error | [Reflection for chosen types](../guides/generated-code/use-reflection.html) |
| `ToString()` on a class that has none of its own | You get the text `object`, not the class's name | A `ToString` in the class |
| `Color.Green.ToString()`, for an enum | You get `Green`, as in .NET. On the C64, the Commander X16 and microcontrollers, and in a [native library](../guides/libraries/build-a-native-library.html), you get its number, `1`. So you do elsewhere if the enum is `private` (the build warns with `ZERO038`), or if only library code sees its type | A `switch` that returns the names |
| `Enum.Parse<Color>`, `TryParse`, `GetNames`, `GetValues`, `GetName` or `IsDefined`, on a target or for an enum where you get the number | Throws `NotSupportedException`, because the names aren't in the program | A `switch` |
| `button.Click += handler`, for a second handler of an event | Works, except on the C64, the Commander X16 and microcontrollers, and in a native library, where it throws | There, a list of handlers that you call yourself |
| `Console.WriteLine($"{point}")`, for a struct or record of your own | Compile error `CS0315` or `CS0311`, which names `ISpanFormattable` | `$"{point.ToString()}"`, or the fields one by one |
| `object o = (int?)5`, a nullable number stored in an `object` | Stops the program: `Boxing a nullable struct isn't supported` | Keep it as `int?`, and test `HasValue` |
| Passing a `List<string>` where an `IEnumerable<object>` is expected | Works, except on the C64, the Commander X16 and the Uno R4, where it is off to save space | On those three, [turn it on](what-works.html#casts-and-variance), or pass `list.Cast<object>()` |
| `x is IEnumerable<object>`, or a cast to it, when `x` is a `List<string>` | Stops the program: `Casts that need generic variance aren't supported` | Test for the exact type, or use `list.Cast<object>()` |
| A struct that overrides `Equals(object)` only | Works, but each comparison makes an object that isn't freed | Implement `IEquatable<T>` too |

The two rows about `IEnumerable<object>` have a name in C#: **generic variance**. A
`List<string>` isn't exactly an `IEnumerable<object>`, but C# lets you use it as one, because
every string is an object.

A struct without an `Equals` of its own is compared field by field, as in .NET. This makes no
objects, and neither does a struct that implements `IEquatable<T>`.

### Memory

| In .NET you write | What happens here | Write instead |
|---|---|---|
| Code that relies on the garbage collector | Objects stay until the program ends | A [temporary scope](../memory/index.html) around repeated work, or [`NativeMemory`](../memory/collections/free-memory-yourself.html) for a block you free yourself |

### Errors

| In .NET you write | What happens here | Write instead |
|---|---|---|
| `try`/`catch` | The same ([Recover from errors](../errors/recover-from-errors.html)) | |
| `catch (...) when (...)` in C#, or a `try` in an iterator | The build refuses it with ZERO039 | [What to write instead](../errors/recover-from-errors.html#what-the-build-refuses) |
| `finally` and `using`, when an exception passes through them | The same | [Clean up after an error](../errors/clean-up-after-an-error.html) says what is released for you |
| Code that catches a `NullReferenceException` | On Linux, macOS, Windows and Android, it works once the program has entered a `try` or called `Catch.Run`. On UEFI it isn't caught. The other targets always throw it | On UEFI, test for `null` yourself ([what differs by target](../errors/catch-null-references.html#what-differs-by-target)) |
| Code that catches a `DivideByZeroException` | The same as the row above on x64. On arm64 it is always thrown | The same page |
| Code that catches an exception for a misused library type, such as an arena restored in the wrong order | The library stops the program, and no handler can prevent it | Correct the code: this is a bug in it ([Catch arena mistakes](../memory/checks/catch-arena-mistakes.html)) |

An error that isn't your program's fault, such as a missing file, is an ordinary exception as in
.NET, and you can catch it.

### Text, numbers and dates

| In .NET you write | What happens here | Write instead |
|---|---|---|
| `"n=" + 5`, `ToString()`, `string.Format` | Each one makes a string that isn't freed | `Console.WriteLine($"n={5}")`, which writes without making a string. To use a string for a short time, see [Use a string for one iteration](../guides/text/strings.html#use-a-string-for-one-iteration) |
| `Console.ForegroundColor`, `SetCursorPosition` | Compile error | Terminal escape sequences, or the screen API of DOS, UEFI or the C64 |
| `TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo")` | Throws `TimeZoneNotFoundException`, unless the machine itself is in that zone. There is no list of the world's zones | UTC and the local zone ([Work with dates and times](../guides/system/work-with-dates-and-times.html)) |
| `if (Avx2.IsSupported)`, to choose fast code for the processor | The answer is decided when you build, not when the program runs. It is `false` for instructions that not every processor has | Name the instructions in `ZeroInstructionSet` ([Use SIMD](../guides/speed/use-simd.html#use-simd)) |

### Files and the network

| In .NET you write | What happens here | Write instead |
|---|---|---|
| `HttpClient` | Compile error until you add a package | The [ZeroCSharp.Http](../guides/network/use-httpclient.html) package. It reads a whole answer into memory unless you [read it in pieces](../guides/network/download-large-files.html), and keeps up to four idle connections per handler |

Some targets have no files or no network at all. [Targets](../platforms/targets.html#what-works-where) says
which.

### Threads and async

| In .NET you write | What happens here | Write instead |
|---|---|---|
| `new Thread(...)` | Compile error: there is no `Thread` class | [`Parallel.For`](../guides/concurrency/use-threads.html#run-a-loop-on-every-processor) or `Task.RunOnThread` |
| `Thread.Sleep(10)` | Compile error | `await Task.Delay(10)` or [`Fiber.Sleep`](../guides/concurrency/use-fibers.html#sleep) |
| `Task.Run(...)`, to use another processor core | The work runs on the same thread, taking turns with the rest of the program. These turns are called [fibers](../reference/glossary.html#fiber) | `Task.RunOnThread` or `Parallel.For` for long calculations. For waiting, `Task.Run` is fine ([Use async and await](../guides/concurrency/use-async-and-await.html)) |

### Collections and packages

| In .NET you write | What happens here | Write instead |
|---|---|---|
| `SortedList`, `OrderedDictionary`, `ReadOnlyCollection`, `ObservableCollection`, `BlockingCollection` | Compile error | In a newer build than SDK 0.27.0: `SortedDictionary`, an [immutable collection](../memory/collections/choose-a-collection.html#keep-a-collection-that-nobody-can-change), or a [`ConcurrentQueue`](../guides/concurrency/protect-shared-data.html#use-a-concurrent-collection) in place of `BlockingCollection` |
| A NuGet package made for .NET | The restore refuses it | A [library made for zero mode](../guides/libraries/create-a-library.html), or a [C library](../guides/libraries/call-c-libraries.html#call-c-libraries) |

`List<T>`, `Dictionary`, `HashSet<T>`, `Queue<T>` and `Stack<T>` work as in .NET. In a newer build than
SDK 0.27.0, so do the [immutable, frozen and concurrent collections](what-works.html#same-types).

<a id="known-issues-and-workarounds"></a>

## Limits of each target

A target is the kind of machine you build for. The limits above hold on all of them, and these
are added:

| Target | Limit | What to do |
|---|---|---|
| WebAssembly | One thread, and no fibers | [Build for WebAssembly](../platforms/web/build-for-webassembly.html) has the full list |
| DOS | One thread. The SDK can't build for it, only the source repository can | [Build for DOS](../platforms/build-for-dos.html) |
| UEFI (a PC with no operating system) | One thread; fibers work. A null reference ends in a fault that isn't caught | Test for `null` yourself |
| Commodore 64 | 50 KB for the program, its objects and its local variables together | [Fit in 50 KB](../platforms/c64/fit-in-50-kb.html) |
| C64, Commander X16, Uno R4 | A `List<string>` can't be used as an `IEnumerable<object>` by default | [Turn it on](what-works.html#casts-and-variance) |
| macOS | Apple Silicon only. An Intel Mac can't build programs | Build for `osx-arm64` on any supported machine |
| iOS | The simulator only, and only programs without a window | [Build for Android and the iOS simulator](../platforms/build-for-android-and-ios.html) |
| Android | arm64 command-line programs only, no apps | The same page |
| Windows on arm64 | It runs programs but can't build them | Build on Linux, Windows x64 or a Mac |
| RISC-V | The SDK can't build for it, only the source repository can | [Build for microcontrollers](../platforms/microcontrollers/build-for-microcontrollers.html#risc-v) |

[Targets](../platforms/targets.html) says what works on each target and how each is tested.

<a id="library-details"></a>
<a id="system.numerics"></a>
<a id="tensorprimitives"></a>

`System.Numerics` and `TensorPrimitives` work, with small differences in their results: [Vectors,
matrices and tensor math](../guides/speed/vectors-and-tensors.html) lists them.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- **Building:** the repository's `build.sh` runs on Linux and macOS. `build.ps1`, for Windows, is
  untested and uses bflat's own core library, zerolib. On Windows, use the SDK. DOS and RISC-V
  build with `./build.sh --dos` and `./build.sh --riscv`.

### Errors from the compiler

The compiler looks up many of zerocore's types, methods and fields by name
(`System.Runtime.TypeCast.CheckCastClass`, `String._stringLength`, ...). When one it needs is
missing, the build fails with "Expected type ... not found" or "Failed to load type ...", not
with a C# error. So those names can't be changed.

The SDK and `build.sh` pass bflat what zerocore needs. If you call bflat by hand, pass two
things:

| Pass | Without it | Why |
|---|---|---|
| `--no-reflection` | "Failed to load type 'Internal.Metadata.NativeFormat.TypeDefinition'" | bflat takes a library named `System.Private.CoreLib` for .NET's, and looks for its reflection support |
| `-i <library>` for each library a `[DllImport]` names | "Expected type 'Internal.Runtime.CompilerHelpers.InteropHelpers' not found" | bflat would look the function up when it is first called, which needs runtime support that zerocore doesn't have |
