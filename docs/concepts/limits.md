---
title: Limits
index: 6
---

# Limits

This page lists what your .NET code can't do in [zero mode](zero-mode.html), which is C# or F#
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

For a program that keeps running, open a [temporary scope](glossary.html#temporary-scope) around
the work you repeat. It is a block, and the objects made inside it are freed together when the
block ends. [Memory without a GC](memory.html) explains this and the other ways.

### Native exception handlers

Native SDK executables and their Zero libraries [run ordinary handlers](../how-to/errors/recover-from-errors.html#use-ordinary-handlers)
by default. Unsupported handlers produce a build error. With
`ZeroExceptionHandling=false` or a direct bflat build, a throw skips
`catch`, `finally` and ordinary `using` cleanup.

To go on after an error, put the code that can fail in a lambda and give it to `Catch.Run`. It
runs the lambda and returns the exception, or `null` when nothing was thrown:

```csharp no-sample
Exception? error = Catch.Run(() => LoadSettings("app.json"));
if (error != null)
    Console.WriteLine("using the defaults: " + error.Message);
```

[Recover from errors](../how-to/errors/recover-from-errors.html) shows this in both languages.

### A type can't describe itself

Reflection is looking up a type's name, properties or methods while the program runs. The program
doesn't keep that information, so `typeof(Person).Name` is a compile error (`CS1061`). You can
still compare two types, as in `typeof(T) == typeof(int)`.

Most programs need reflection only for JSON, and
[`JsonSerializer`](../how-to/text/serialize-json.html) works without it, because the build writes
the code that reads and writes your types. If you do need to look up members by name,
[`Zero.Reflection`](../how-to/libraries/use-reflection.html) does it for types you choose when
you build. It is experimental and off by default.

### Only a part of .NET's library is there

The common types of `System` are there, with .NET's names and results. For some others, this
library has a type of its own, such as `Fiber` instead of `Thread`. NuGet
packages made for .NET can't be used, because they need .NET's libraries. [What to use
instead](../from-dotnet/what-to-use-instead.html) goes through .NET's libraries one by one.

<a id="what-doesnt-work"></a>
<a id="every-limit-by-what-you-were-doing"></a>

## Every limit, by topic

In these tables, "compile error" means that `dotnet build` stops and names the line. "Stops the
program" means that it builds, and then ends with a message when it reaches that line.

The rows about enums, events and `Uri` describe a newer build than SDK 0.27.0. In 0.27.0, an enum prints
its number on every target, and an event compiles only with an `add` and a `remove` of its own.

### The language

| In .NET you write | What happens here | Write instead |
|---|---|---|
| `Type.Name`, `System.Reflection`, `Activator` | Compile error | [Reflection for chosen types](../how-to/libraries/use-reflection.html) |
| `ToString()` on a class that has none of its own | You get the text `object`, not the class's name | A `ToString` in the class |
| `Color.Green.ToString()`, for an enum | You get `Green`, as in .NET. On the C64, the Commander X16 and microcontrollers, and in a [native library](../how-to/libraries/build-a-native-library.html), you get its number, `1`. So you do elsewhere if the enum is `private` (the build warns with `ZERO038`), or if only library code sees its type | A `switch` that returns the names |
| `Enum.Parse<Color>`, `TryParse`, `GetNames`, `GetValues`, `GetName` or `IsDefined`, on a target or for an enum where you get the number | Throws `NotSupportedException`, because the names aren't in the program | A `switch` |
| `button.Click += handler`, for a second handler of an event | Works, except on the C64, the Commander X16 and microcontrollers, and in a native library, where it throws | There, a list of handlers that you call yourself |
| `Console.WriteLine($"{point}")`, for a struct or record of your own, or a `Uri` | Compile error `CS0315` or `CS0311`, which names `ISpanFormattable` | `$"{point.ToString()}"`, or the fields one by one |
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
| Code that relies on the garbage collector | Objects stay until the program ends | A [temporary scope](memory.html) around repeated work, or [`NativeMemory`](../how-to/memory/free-memory-yourself.html) for a block you free yourself |

### Errors

| In .NET you write | What happens here | Write instead |
|---|---|---|
| `try`/`catch` | The SDK runs supported handlers by default | [`Catch.Run`](../how-to/errors/recover-from-errors.html), or return the error as a value ([unions](what-works.html#unions)) |
| `finally` and `using`, when an exception passes through them | They run on a throw in SDK builds with native handlers enabled | [Recover from errors](../how-to/errors/recover-from-errors.html) says how to clean up |
| Code that catches a `NullReferenceException` | On Linux, macOS, Windows and Android, the first native protected region or `Catch.Run` installs the fault handler. On UEFI it isn't caught. The other targets always throw it | On UEFI, test for `null` yourself ([what differs by target](../how-to/errors/catch-null-references.html#what-differs-by-target)) |
| Code that catches a `DivideByZeroException` | The same as the row above on x64. On arm64 it is always thrown, and `Catch.Run` gets it | The same page |
| Code that catches an exception for a misused library type, such as an arena restored in the wrong order | The library stops the program, and `Catch.Run` can't get past it | Correct the code: this is a bug in it ([Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html)) |

An error that isn't your program's fault, such as a missing file, is an ordinary exception as in
.NET, so `Catch.Run` returns it.

### Text, numbers and dates

| In .NET you write | What happens here | Write instead |
|---|---|---|
| `"n=" + 5`, `ToString()`, `string.Format` | Each one makes a string that isn't freed | `Console.WriteLine($"n={5}")`, which writes without making a string. To use a string for a short time, see [Use a string for one iteration](strings.html#use-a-string-for-one-iteration) |
| `Console.ForegroundColor`, `SetCursorPosition` | Compile error | Terminal escape sequences, or the screen API of DOS, UEFI or the C64 |
| `TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo")` | Throws `TimeZoneNotFoundException`, unless the machine itself is in that zone. There is no list of the world's zones | UTC and the local zone ([Work with dates and times](../how-to/system/work-with-dates-and-times.html)) |
| `if (Avx2.IsSupported)`, to choose fast code for the processor | The answer is decided when you build, not when the program runs. It is `false` for instructions that not every processor has | Name the instructions in `ZeroInstructionSet` ([Use SIMD](../how-to/speed/use-simd.html)) |

### Files and the network

| In .NET you write | What happens here | Write instead |
|---|---|---|
| `HttpClient` | Compile error until you add a package | The [ZeroCSharp.Http](../how-to/network/use-httpclient.html) package. It reads a whole answer into memory unless you [read it in pieces](../how-to/network/download-large-files.html), and keeps up to four idle connections per handler |

Some targets have no files or no network at all. [Targets](targets.html#what-works-where) says
which.

### Threads and async

| In .NET you write | What happens here | Write instead |
|---|---|---|
| `new Thread(...)` | Compile error: there is no `Thread` class | [`Parallel.For`](../how-to/concurrency/run-in-parallel.html) or `Task.RunOnThread` |
| `Thread.Sleep(10)` | Compile error | `await Task.Delay(10)` or [`Fiber.Sleep`](../how-to/concurrency/use-fibers.html#sleep) |
| `Task.Run(...)`, to use another processor core | The work runs on the same thread, taking turns with the rest of the program. These turns are called [fibers](glossary.html#fiber) | `Task.RunOnThread` or `Parallel.For` for long calculations. For waiting, `Task.Run` is fine ([Use async and await](../how-to/concurrency/use-async-and-await.html)) |

### Collections and packages

| In .NET you write | What happens here | Write instead |
|---|---|---|
| `SortedList`, `OrderedDictionary`, `ReadOnlyCollection`, `ObservableCollection`, `BlockingCollection` | Compile error | In a newer build than SDK 0.27.0: `SortedDictionary`, an [immutable collection](../how-to/memory/choose-a-collection.html#keep-a-collection-that-nobody-can-change), or a [`ConcurrentQueue`](../how-to/concurrency/protect-shared-data.html#use-a-concurrent-collection) in place of `BlockingCollection` |
| A NuGet package made for .NET | The restore refuses it | A [library made for zero mode](../how-to/libraries/create-a-library.html), or a [C library](../how-to/platforms/call-c-libraries.html) |

`List<T>`, `Dictionary`, `HashSet<T>`, `Queue<T>` and `Stack<T>` work as in .NET. In a newer build than
SDK 0.27.0, so do the [immutable, frozen and concurrent collections](what-works.html#same-types).

<a id="known-issues-and-workarounds"></a>

## Limits of each target

A target is the kind of machine you build for. The limits above hold on all of them, and these
are added:

| Target | Limit | What to do |
|---|---|---|
| WebAssembly | One thread, and no fibers | [Build for WebAssembly](../how-to/web/build-for-webassembly.html) has the full list |
| DOS | One thread. The SDK can't build for it, only the source repository can | [Build for DOS](../how-to/retro/build-for-dos.html) |
| UEFI (a PC with no operating system) | One thread; fibers work. A null reference ends in a fault that isn't caught | Test for `null` yourself |
| Commodore 64 | 50 KB for the program, its objects and its local variables together | [Fit in 50 KB](../how-to/retro/fit-in-50-kb.html) |
| C64, Commander X16, Uno R4 | A `List<string>` can't be used as an `IEnumerable<object>` by default | [Turn it on](what-works.html#casts-and-variance) |
| macOS | Apple Silicon only. An Intel Mac can't build programs | Build for `osx-arm64` on any supported machine |
| iOS | The simulator only, and only programs without a window | [Build for Android and the iOS simulator](../how-to/platforms/build-for-android-and-ios.html) |
| Android | arm64 command-line programs only, no apps | The same page |
| Windows on arm64 | It runs programs but can't build them | Build on Linux, Windows x64 or a Mac |
| RISC-V | The SDK can't build for it, only the source repository can | [Build for microcontrollers](../how-to/platforms/build-for-microcontrollers.html#risc-v) |

[Targets](targets.html) says what works on each target and how each is tested.

<a id="library-details"></a>
<a id="system.numerics"></a>
<a id="tensorprimitives"></a>

`System.Numerics` and `TensorPrimitives` work, with small differences in their results: [Vectors,
matrices and tensor math](vectors-and-tensors.html) lists them.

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
