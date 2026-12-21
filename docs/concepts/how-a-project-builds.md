---
title: How a project builds
index: 10
---

# How a project builds

You ran `dotnet build` and got a native program, which is machine code that starts without .NET.
This page explains what happened: which files a project has, what the build does with them, and
how a Debug build differs from a Release build. Read it when something about the build surprises
you. You don't need it to write programs.

If you have no project yet, [Your first program](../get-started/install-with-dotnet.html) makes
one.

## What the project holds

After `dotnet new zero -o Hello` and a build, the folder looks like this:

```text
Hello/
  Hello.csproj        the project file (Hello.fsproj for F#)
  Program.cs          the program (Program.fs for F#)
  .vscode/            settings for debugging it in VS Code
  bin/Debug/zero03/
    Hello             the native program (Hello.exe on Windows)
    ...               other files the build makes, such as Hello.dll and Hello.map
```

`Hello` is the file you run and give to other people. The files next to it are for the build and
for debugging.

**The first line of the project file** names [the SDK](glossary.html#the-sdk):

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
```

The SDK is a NuGet package. It is what makes `dotnet build` produce a native program instead of a
.NET one.

**The first build downloads a compiler.** It is called [bflat](glossary.html#bflat), and it comes
in a second NuGet package, `ZeroCSharp.Bflat.<machine>`, where the machine is `linux-x64`,
`linux-arm64`, `win-x64` or `osx-arm64`. The package also has a linker, the tool that joins
compiled code into one file. So you need to install nothing else to build for your own machine. A
few other targets, such as WebAssembly, download more tools the first time you build for them
([Targets that download
tools](../how-to/platforms/build-for-another-target.html#targets-that-download-tools)).

**`zero03` is the target framework**, where a .NET project has `net10.0`. The SDK sets it, so
your project file doesn't. NuGet reads it to refuse packages made for .NET, which need .NET's
libraries. If you set another `TargetFramework`, the build stops with error `ZERO001`. To build
one project both as a native program and for .NET, see [Build for several
targets](../how-to/platforms/build-for-several-targets.html).

## What dotnet build does

For a C# program for Linux, Windows, Android or UEFI, the build compiles your code twice. The
first compile finds your mistakes, and the second makes the program:

```text
 your .cs files ──▶ C# compiler ──▶ Hello.dll    the errors you see
        │                                         (not a program you run)
        └─────────▶ bflat ────────▶ Hello         the native program
```

1. **The C# compiler** checks your code against the libraries of [zero mode](zero-mode.html),
   which replace .NET's. C# errors come from this step. Using something that isn't in these
   libraries, such as reflection, is an ordinary C# error here. The result, `Hello.dll`, holds
   IL, the intermediate code that a .NET program is made of.
2. **bflat** compiles the same source files again, straight to machine code. It adds the parts of
   the libraries that your program uses, and any [zero
   library](../how-to/libraries/create-a-library.html) that the project references.

Both steps use the language settings of your project (`LangVersion`, `Features` and
`DefineConstants`). The second step runs again only when a source file, a referenced library or a
setting has changed.

### In an F# project

The F# compiler makes `Hello.dll`, and bflat then compiles that file instead of your sources. A
small C# file that the build generates starts the program. For `wasm`, another compiler,
NativeAOT-LLVM, reads the `.dll` directly. The parts of this page about C# settings and the C#
compiler's version don't apply to F#.

### On macOS and the iOS simulator

bflat writes an object file, which is compiled code that isn't a program yet. The linker in the
same package turns it into the program in one more step.

### For WebAssembly, the C64, the X16 and microcontrollers

bflat can't make machine code for these. It writes only IL, and a second compiler,
[NativeAOT-LLVM](glossary.html#nativeaot-llvm-and-the-bitcode-targets), turns the IL into a form
called LLVM bitcode. A C compiler for that machine then makes the program from the bitcode. These
are the extra tools that the first build downloads.

### For .NET

With `ZeroTarget=dotnet` neither bflat nor the linker runs. The result is an ordinary .NET
program.

## Code the build writes for you

Some code is written during the build, by **source generators**: parts of the C# compiler that
add source files to your project. The SDK brings its own, which take the place of work that .NET
does with reflection while a program runs:

| You write | The SDK's generator writes | Page |
|---|---|---|
| `[LibraryImport]` | the call into C | [Call C libraries](../how-to/platforms/call-c-libraries.html) |
| a `[JsonSerializable]` context for `JsonSerializer` | the code that reads and writes the JSON. A member it can't handle yet is error `ZERO019` | [Turn objects into JSON and back](../how-to/text/serialize-json.html) |
| `new XmlSerializer(typeof(T))` | the code that reads and writes the XML. A type or member it can't handle is error `ZERO020` | [Turn objects into XML and back](../how-to/text/serialize-xml.html) |

A generator of your own, in a project or a NuGet package, works in the same way, in C# and in F#
([Generate code at build time](../how-to/libraries/generate-code-at-build-time.html)). bflat
doesn't run generators. It compiles the files that they wrote in the first step.

## Debug and Release

`dotnet build` and `dotnet run` make a **Debug** build, which is for finding mistakes.
`dotnet build -c Release` makes a **Release** build, which is smaller and faster. Measure the
speed of a Release build, and give that one to other people.

| | Debug | Release |
|---|---|---|
| Speed | Not optimized, so that a debugger can stop on any line and show every variable. (`wasm`, `c64`, `cx16`, `pico2` and `r4` are optimized in both) | Optimized |
| Memory checks | On, for the targets below | Off |

A Debug build checks for three kinds of memory mistakes. They are about
[arenas](glossary.html#arena), which are blocks of memory that you free all at once:

| Check | What it finds | Targets where it is on |
|---|---|---|
| Debug checks | An arena or a collection used in a wrong way, for example after it was freed | Linux, macOS, Windows, the iOS simulator, Android, .NET |
| Page protection | Reading memory that was freed. The program stops there, instead of going on with old data | Linux, macOS, Windows, the iOS simulator. Not in a native library |
| Leak report | Arenas, object scopes and `NativeMemory` blocks that were never freed, when the same line made more than one. It is printed when `Main` returns | arm64 Linux, macOS, the iOS simulator, Android |

[Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html) shows the messages of the
first two, and [Find leaks](../how-to/memory/find-memory-leaks.html#read-the-exit-report) how to
read the third.

**`dotnet publish`** makes a Release build and copies the program to the publish folder. That one
file is all you need to give away. The exception is a C library that has to be there when the
program runs, such as `SDL3.dll` on Windows, which is copied next to it.

[SDK properties](sdk-properties.html) lists the settings that change any of this.

<a id="editors-and-the-compiler-version"></a>

## Editors

VS Code has been tried on a Mac with C# projects. Use the C# extension for editing, and CodeLLDB
for debugging, which the project's `.vscode` folder sets up for macOS and Linux ([Debug a
program](../how-to/errors/debug-a-program.html), which also says what is known on Windows). Other
editors, editing F#, and VS Code on Linux haven't been tried yet.

**If the editor shows an error that `dotnet build` doesn't, trust `dotnet build`.** The SDK
always uses the C# compiler that bflat uses, version 5.12 of Roslyn, whichever .NET SDK you have
(it must be 10.0.400 or newer). That is why C# 15's [unions](what-works.html#unions) and [memory
safety rules](safety-rules.html) work in every build. Most editors check your code with a
compiler of their own. An older one marks C# 15 features as errors, and a newer one may treat
preview features a little differently.

## Where it is tested

The packages are tested on GitHub's Windows x64, macOS and Ubuntu 24.04 machines (x64 and arm64).
One of the Ubuntu runs uses the newest .NET 11 SDK. They are also tested in containers with
Ubuntu 22.04, Debian 12 and Fedora 41, which have only the .NET SDK and the tools of the test
script. On Windows arm64, programs that were built on a Mac are run.

## Changes between SDK versions

- **Libraries made with SDK 0.1 or 0.2** have the target framework `zero01` or `zero02`. Pack
  them again to use them with 0.3 or later, which has `zero03`. The name changes only when the
  format of libraries changes, not with every release.
- **`ZeroTarget=wasm`** needs SDK 0.22.0 or later.
- **`-r` and `RuntimeIdentifier`** don't choose the target. SDK 0.22.0 and earlier ignored them
  silently. Later versions stop with error `ZERO030`. Use `ZeroTarget` ([Build for another
  target](../how-to/platforms/build-for-another-target.html)).
