---
title: Look up a ZERO message
index: 1
---

# Look up a ZERO message

Messages from the zero SDK start with `ZERO` and a number, in the output of `dotnet build` or in your
editor. This page lists them all by number. For each one it says what is wrong and what to do about
it, and links to the page with the background.

An *error* stops the build. A *warning* doesn't, but it usually points to something that will go wrong
later. In these tables a message is an error unless it says otherwise. [Hide a warning, or make it an error](../errors/check-at-build-time.html#hide-a-warning-or-make-it-an-error)
shows how to change that.

## The program's memory and threads

| Code | What is wrong, and what to do | More |
|---|---|---|
| ZERO006 (error) | An F# function given to `Arena.Scratch` gets a `ref struct` by reference, so memory that is about to be freed could be stored in it. Pass the struct by value. | [Use scratch memory](../memory/arenas/use-scratch-memory.html#the-smallest-example) |
| ZERO007 (warning) | An F# function calls a member that is marked `unsafe`. Read the rules of that member, then put `[<Safety "why this is right">]` on the function. | [Say why an unsafe call is safe](../fsharp/fsharp-safety.html#say-why-an-unsafe-call-is-safe) |
| ZERO025 (warning) | A method stores something in a static field, and it may be freed while the field still refers to it. Make the value at startup, or inside `ObjectAllocator.Lasting()`. | [One warning from start to finish](../errors/check-at-build-time.html#a-static-filled-on-first-use-zero025) |
| ZERO027 (warning) | An interrupt handler, or a method marked `[NoAlloc]` or `[NoLock]`, makes an object or may wait for a lock. Do that work outside it. | [Check interrupt and signal handlers](../errors/check-at-build-time.html#check-interrupt-and-signal-handlers) |
| ZERO028 (warning) | Two threads may use the same arena or collection at once. Give each thread its own, or wait for the thread first. | [Check memory shared by threads](../errors/check-at-build-time.html#check-memory-shared-by-threads) |
| ZERO035 (error) | An object may be used after its temporary scope has ended. Use it before the end of the scope. | [Checked temporary scopes](../errors/check-at-build-time.html#checked-temporary-scopes) |
| ZERO036 (error) | The build can't tell whether code in a temporary scope is safe. Move that code out of the scope. | [Checked temporary scopes](../errors/check-at-build-time.html#checked-temporary-scopes) |
| ZERO037 (warning) | An F# loop that awaits requests may use more memory with each one. | [Checked temporary scopes](../errors/check-at-build-time.html#checked-temporary-scopes) |

## The project file and the target

| Code | What is wrong, and what to do | More |
|---|---|---|
| ZERO001 | The project sets `TargetFramework` or `TargetFrameworks` to something a zero project can't use. Remove it: the SDK sets the framework. | [Build errors](../from-dotnet/port-a-dotnet-program.html#build-errors) |
| ZERO002 | A library was built with a newer SDK than the project's. Update the version in the project's `Sdk` attribute. | [Share it as a package](../guides/libraries/create-a-library.html#share-it-as-a-package) |
| ZERO014 | The .NET SDK is older than 10.0.400. Install a newer one. | [Build errors](../from-dotnet/port-a-dotnet-program.html#build-errors) |
| ZERO016 | The project can't be built for .NET (`ZeroTarget=dotnet`) in this way. The message gives the reason. | [Build errors](../from-dotnet/port-a-dotnet-program.html#build-errors) |
| ZERO018 | The project builds for several targets, and `dotnet run` or `dotnet publish` needs one. With `dotnet` in the list, the CLI can ask for a framework or report NETSDK1129 first. In either case add `-p:ZeroTarget=<target>`. | [One target at a time](../platforms/build-for-another-target.html#one-target-at-a-time) |
| ZERO023 | `ZeroRun` has a value other than `board` or `qemu`, or it is `board` and the target isn't the Pico 2. As a warning: the check of `[Comptime]` types could read only a part of the program. | [Install and watch it run](../platforms/microcontrollers/run-on-a-real-pico-2.html#install-and-watch-it-run), [Build tables at compile time](../guides/generated-code/build-tables-at-compile-time.html) |
| ZERO030 | The build got `-r` or `RuntimeIdentifier`. Choose the target with `ZeroTarget` instead, for example `-p:ZeroTarget=linux-x64`. | [Build for another target](../platforms/build-for-another-target.html) |

## F# code

| Code | What is wrong, and what to do | More |
|---|---|---|
| ZERO003 | The program has no entry point. Put top-level code in the last file, or an `[<EntryPoint>]` function. | [Write F#](../fsharp/write-fsharp.html) |
| ZERO005 | A native library can't export this function. It must be public, and take and return only numbers, pointers and structs of them. | [Build a native library](../fsharp/fsharp-libraries.html#build-a-native-library) |
| ZERO015 | The F# compiler made code that can't be compiled further. Typical causes are a call of `ToString`, `Equals` or `GetHashCode` on a span, and `stackalloc` inside a `with` or `finally` part. | [What's missing](../fsharp/fsharp-features.html#whats-missing) |
| ZERO024 (warning) | A table of constants is built when the program starts, not by the compiler. Move it to a file of its own that holds only such tables. (On the .NET target the number is about `[ThreadStatic]` fields, see [below](#numbers-with-two-meanings).) | [In F#](../guides/generated-code/build-tables-at-compile-time.html#in-f) |
| ZERO026 (warning) | A package contains C# source generators, which the F# compiler doesn't run. Add `OutputItemType="Analyzer"` to its `PackageReference`. | [In an F# project](../guides/generated-code/generate-code-at-build-time.html#in-an-f-project) |
| ZERO031 (warning) | F# may copy the code of a feature switch into its callers too early. Put `[<NoCompilerInlining>]` on its getter. | [Call a native source](../fsharp/fsharp-libraries.html#call-a-native-source) |

## C libraries and native code

| Code | What is wrong, and what to do | More |
|---|---|---|
| ZERO008 (warning) | A function that a native library exports uses a type the .NET bindings can't show, such as a struct from another assembly. It is left out of the bindings. | [Call it from .NET](../guides/libraries/build-a-native-library.html#call-it-from.net) |
| ZERO010 | A C library named in `ZeroLinkLibrary` wasn't found. Install it, add its folder to `ZeroLibraryPath`, or give the path of the file. | [Where a library is found](../guides/libraries/call-c-libraries.html#where-the-build-looks-for-a-library) |
| ZERO011 (error or warning) | A `ZeroLinkLibrary` file is outside the project's folder, so it can't be packed with the project. Move it into the folder. | [Linking: ZeroLinkLibrary](../guides/libraries/call-c-libraries.html#linking-zerolinklibrary) |
| ZERO012 | The body of a `[LibraryImport]` method can't be written. The message gives the reason. | [DllImport and LibraryImport](../guides/libraries/call-c-libraries.html#dllimport-and-libraryimport) |
| ZERO013 | A `[LibraryImport]` method needs its values converted for C, which zero mode doesn't do. | [DllImport and LibraryImport](../guides/libraries/call-c-libraries.html#dllimport-and-libraryimport) |
| ZERO021 | A `ZeroNativeSource` names a target that doesn't exist, or a file that doesn't. | [Write C and assembly](../guides/libraries/write-c-and-assembly.html#how-it-works-a-switch-decided-at-build-time) |
| ZERO022 | The compiler for this target can't use the layout of a struct marked `[ExtendedLayout]`. (The number is also used by `ZeroNameTrace`, see [below](#numbers-with-two-meanings).) | [The imports](../guides/libraries/call-c-libraries.html#the-imports) |
| ZERO029 | The `Feature` of a `ZeroNativeSource` isn't the name of a feature switch, so nothing would call that source. | [Write C and assembly](../guides/libraries/write-c-and-assembly.html#how-it-works-a-switch-decided-at-build-time) |
| ZERO032 | A C function for the C64 or the X16 takes or returns `nint` or `nuint`, which is passed there as a 32-bit integer. Use a typed pointer such as `byte*`, or `int` or `uint`. | [The function's name](../guides/libraries/write-c-and-assembly.html#the-functions-name) |
| ZERO033 | `Marshal.SizeOf` or `Marshal.OffsetOf` is used on a type for which zero mode can't answer. | [The imports](../guides/libraries/call-c-libraries.html#the-imports) |

## Generated code, tables and reflection

| Code | What is wrong, and what to do | More |
|---|---|---|
| ZERO017 | A type marked `[Comptime]` should be computed by the compiler, but its static constructor still runs when the program starts. The message says where the compiler stopped. | [Build tables at compile time](../guides/generated-code/build-tables-at-compile-time.html#let-the-compiler-compute-it) |
| ZERO019 | The JSON generator can't handle a member of a type. (See also [below](#numbers-with-two-meanings).) | [Serialize JSON](../guides/formats/serialize-json.html#options) |
| ZERO020 (error or warning) | The XML generator can't handle a member or a type. As a warning: the type given to `XmlSerializer` isn't known when the program is built. | [Serialize XML](../guides/formats/serialize-xml.html#building-it) |
| ZERO027 (error) | The build can't write a [type shape](../guides/generated-code/walk-a-type-without-reflection.html), or in F# the shape is used in the same file that declares its type. | [In F#](../guides/generated-code/walk-a-type-without-reflection.html#in-f) |
| ZERO038 (warning) | A `private` or `file` enum or delegate can't be named by the generated code. The enum prints its number, and adding a second handler to the delegate throws. Make the type `internal`. (In a native library, on the C64, on the Commander X16 and on microcontrollers that doesn't help.) | [The language](../from-dotnet/limits.html#the-language) |
| ZERO034 | A setting of `ZeroReflection` isn't valid, or the program asks reflection for something the build can't provide. Also: `ZeroCSharp.DependencyInjection` is used in a project with GPU kernels or C# native exports. | [When it doesn't work](../guides/generated-code/use-reflection.html#when-it-doesnt-work) |
| ZERO039 | A `try`, `using` or `lock` has a form that the build can't make work without .NET's runtime, for example a C# `catch` with a `when` condition, or a `try` in an iterator. The message names the method and the reason. | [What the build refuses](../errors/recover-from-errors.html#what-the-build-refuses) |
| ZERO040 (warning) | A dependency injection scope is kept as an `IServiceScope`, an `IDisposable` or an `object`. That leaves a small object in memory for each scope. Declare it with `var`. | [Limits and differences from .NET](../guides/packages/dependency-injection.html#limits-and-differences-from.net) |
| ZERO041 | A class can't be registered for dependency injection: it is abstract, one of its constructor parameters can't be a service, or the build can't know its type. | [When something is wrong](../guides/packages/dependency-injection.html#when-something-is-wrong) |
| ZERO042 (warning) | A logger class of your own gets a copy of each message, because it may keep it. Nothing frees the copies. Add `IKeepsNothing` to a class that is done with a message when `Log` returns. If it does keep them, hide the warning with `<NoWarn>$(NoWarn);ZERO042</NoWarn>`. | [Send messages somewhere else](../guides/packages/log-messages.html#send-messages-somewhere-else) |
| ZERO043 (warning) | `OnChange` of an `IOptionsMonitor<T>` is called. Settings are read once, so what you give to it never runs. Start the program again to use a changed file. If that is fine, put `#pragma warning disable ZERO043` before the call. F# shows it as FS0044. | [Limits and differences from .NET](../guides/packages/options.html#limits-and-differences-from.net) |
| ZERO044 | An F# build-time quotation failed. Check the marked binding, its host expressions and the operations in the quotation. | [Compile quotations at build time](../fsharp/fsharp-features.html#compile-quotations-at-build-time) |

## Numbers with two meanings

A few numbers are used for two unrelated messages. The text of the message tells which one you have.

| Code | The other meaning |
|---|---|
| ZERO019 | A field is `volatile` on a target where that doesn't work yet. Use `Volatile.Read` and `Volatile.Write` instead. |
| ZERO022 | `ZeroNameTrace`, which turns the numbers of a crash into method names, is missing the file with the numbers or the program's map ([Find where a program stopped](../errors/debug-a-program.html#give-names-to-a-trace-you-saved)). |
| ZERO024 | When building for .NET: a `[ThreadStatic]` field is separate for each [fiber](glossary.html#fiber), and not shared by the fibers of a thread as in zero mode ([What's different on .NET](../platforms/build-for-dotnet.html#fields-with-threadstatic)). |
| ZERO025 | In SDK 0.22.0 only: the message that is now ZERO029. |
