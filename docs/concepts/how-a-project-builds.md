---
title: How a project builds
index: 9
---

# How a project builds

[Your first program](../get-started/install-with-dotnet.html) ran `dotnet new zero` and
`dotnet run` and got a native program. This page explains what happened in between: what the
project holds, the compilers `dotnet build` runs, the difference between Debug and Release
builds, and which editors work. It ends with where the SDK is tested and what changed between
its versions. Read it when something about the build surprises you.

## What the project holds

```text
Hello/
  Hello.csproj        names the SDK (Hello.fsproj for F#)
  Program.cs          the program (Program.fs for F#)
  .vscode/            settings for debugging it in VS Code
  bin/Debug/zero03/
    Hello             the native program (Hello.exe on Windows)
    ...               by-products of the build, such as Hello.dll and Hello.map
```

The project file's `<Project Sdk="ZeroCSharp.Sdk/...">` element names
[the SDK](glossary.html#the-sdk): the NuGet package that makes `dotnet build` produce a native
program.

On the first build, the SDK downloads the compiler for your machine,
[bflat](glossary.html#bflat), in a second package, `ZeroCSharp.Bflat.<machine>` (`linux-x64`,
`linux-arm64`, `win-x64` or `osx-arm64`). It brings its own linker too, which is why nothing
else needs installing to build for your own machine. Some other targets download more tools
the first time
([Targets that download tools](../how-to/platforms/build-for-another-target.html#targets-that-download-tools)).

`zero03` in the output path is the project's target framework, which the SDK sets. It keeps
ordinary .NET packages out of the project: they need .NET's libraries, which a zero-mode
program doesn't have ([zero03](glossary.html#zero03)). A project that sets any other
`TargetFramework` gets error `ZERO001`. For zero mode and .NET together, use `ZeroTargets`
with `dotnet`, or `TargetFrameworks` with `zero03` and `net11.0` (or newer); both need the
.NET 11 SDK
([Build for several targets](../how-to/platforms/build-for-several-targets.html)).

## What dotnet build does

For a C# program for Linux, Windows, Android or UEFI, it compiles your code twice:

```text
 your .cs files ──▶ C# compiler ──▶ Hello.dll    the errors you see
        │                                         (not a program you run)
        └─────────▶ bflat ────────▶ Hello         the native program
```

1. The C# compiler compiles your code against zero mode's own libraries
   ([zerocore and lib](glossary.html#zerocore-and-lib)) into an IL `.dll`, the bytecode an
   ordinary .NET program would run. C# errors come from here. Reflection
   (`GetType().GetMethods()`, `MethodInfo`), or any other .NET API that zero mode doesn't
   have, is an error here.
2. bflat compiles the same sources again, not the `.dll`, into the native program, with
   those libraries and any [zero libraries](../how-to/libraries/create-a-library.html) the
   project references.

In a C# project, both compile with the project's language settings (`LangVersion`,
`Features` and `DefineConstants`). bflat runs again only when a source, a referenced library
or a setting changed.

- **The C# compiler is pinned** to the one bflat uses (Roslyn, the C# compiler, version
  5.12). So C# 15's
  [unions](what-works.html#unions) and the [memory safety rules](safety-rules.html) work in
  `dotnet build` whichever compiler your .NET SDK (10.0.400 or newer) bundles.
- **The SDK brings source generators of its own**, code that writes code at build time: its
  own versions of .NET's `[LibraryImport]` and JSON generators, and one that writes the XML
  serializer .NET would build by reflection when the program runs. A generator of your own
  runs the same way, from a project or a NuGet package
  ([Generate code at build time](../how-to/libraries/generate-code-at-build-time.html)).
  bflat runs no generators itself: it gets the files they wrote. Among them:

| You write | The SDK's generator | Page |
|---|---|---|
| `[LibraryImport]` | makes the call into C | [Call C libraries](../how-to/platforms/call-c-libraries.html) |
| a `[JsonSerializable]` context for `JsonSerializer` | writes the serializer; a member it can't serialize yet is error `ZERO019` | [Turn objects into JSON and back](../how-to/text/serialize-json.html) |
| `new XmlSerializer(typeof(T))` | writes the serializer; a type or member it can't serialize is error `ZERO020` | [Turn objects into XML and back](../how-to/text/serialize-xml.html) |

The other cases differ from the picture:

- **F#.** The F# compiler makes the `.dll`, and bflat compiles that `.dll` (with a small
  generated C# entry point) instead of your sources; on `wasm`, NativeAOT-LLVM reads the F#
  `.dll` itself. The compiler pin, the C# language
  settings bflat gets and the SDK's C# generators don't apply; your own generators also run
  in F#
  ([In an F# project](../how-to/libraries/generate-code-at-build-time.html#in-an-f-project)).
- **macOS and the iOS simulator.** bflat writes an object file, and the linker in the bflat
  package links the program in one more step.
- **`wasm`, `c64`, `cx16`, `pico2` and `r4`.** bflat writes only IL.
  [NativeAOT-LLVM](glossary.html#nativeaot-llvm-and-the-bitcode-targets) turns it into LLVM
  bitcode, and a C toolchain for that machine makes the program
  ([Targets that download tools](../how-to/platforms/build-for-another-target.html#targets-that-download-tools)).
- **`dotnet`.** bflat doesn't run at all: the program is an ordinary .NET one.

## Debug and Release

`dotnet build` and `dotnet run` make a Debug build. `-c Release` makes a Release build.

| | Debug | Release |
|---|---|---|
| Optimized | no, so a debugger can stop on any line and show the variables; `wasm`, `c64`, `cx16`, `pico2` and `r4` are optimized either way | yes |
| Memory checks | on Linux, macOS, Windows, the iOS simulator, Android and .NET (see below) | off |
| Use it to | write and debug | time and ship |

Zero-mode programs can group allocations in an [arena](glossary.html#arena) and free them all
at once. Debug builds check arenas for misuse on Linux, macOS, Windows, the iOS simulator,
Android and .NET. On Linux, macOS, Windows and the iOS simulator (programs, not native
libraries), page protection also makes freed
arena memory inaccessible, so a use after free stops the program instead of reading stale
data. [Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html) shows these checks.

On arm64 Linux, macOS, the iOS simulator and Android, a Debug build also lists, when `Main`
returns, the arenas never destroyed, object scopes never disposed and `NativeMemory` blocks
never freed that the same place made more than once:
[Find leaks](../how-to/memory/find-memory-leaks.html#read-the-exit-report) shows how to read
it.

`dotnet publish` builds Release and copies the program to the publish folder. A program
needs nothing next to it, unless a C library it links with has a file for run time, like
SDL's `SDL3.dll` on Windows: that's copied too.

[SDK properties](sdk-properties.html) lists the SDK's properties, with their defaults in Debug
and Release.

<a id="editors-and-the-compiler-version"></a>

## Editors

VS Code has been checked on a Mac with C# projects: the C# extension for editing, and
CodeLLDB, the debugger the templates' `.vscode` sets up for macOS and Linux
([Debug a program](../how-to/errors/debug-a-program.html), which also covers what is known on
Windows). Other editors, F# editing, and VS Code on Linux haven't been checked yet.

If your editor and `dotnet build` disagree about a C# error, `dotnet build` is right. Most
editors check code with the C# compiler they bundle, not the pinned one. An editor whose compiler is
older than Roslyn 5.12 can mark C# 15 features as errors that `dotnet build` accepts, and a
newer one may treat preview features a little differently.

## Where it is tested

The packages are tested on GitHub's Windows x64 and macOS runners and its Ubuntu 24.04
runners (x64 and arm64), on one Ubuntu leg with the newest .NET 11 SDK, and in Ubuntu 22.04,
Debian 12 and Fedora 41 containers that have only the .NET SDK and the tools the test script
uses. On Windows arm64, programs built on a Mac are run.

## Changes between SDK versions

- **`zero03`** means zero mode with the library format of SDK 0.3. Libraries packed with SDK
  0.1 or 0.2 (target framework `zero01` or `zero02`) need re-packing for 0.3 and later. From 0.3 on,
  the framework changes only when the library format breaks, not with every release.
- **`ZeroTarget=wasm`** exists from SDK 0.22.0 on.
- **`-r` and `RuntimeIdentifier`** were silently ignored when choosing the target by SDK
  0.22.0 and earlier. Later versions stop with `ZERO030`: pick the target with `ZeroTarget`
  instead ([Build for another target](../how-to/platforms/build-for-another-target.html)).
