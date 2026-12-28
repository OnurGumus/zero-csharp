---
title: How a project builds
index: 3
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
<Project Sdk="ZeroCSharp.Sdk/0.29.0">
```

The SDK is a NuGet package. It is what makes `dotnet build` produce a native program instead of a
.NET one.

**The first build downloads a compiler.** It is called [bflat](glossary.html#bflat), and it comes
in a second NuGet package, `ZeroCSharp.Bflat.<machine>`, where the machine is `linux-x64`,
`linux-arm64`, `win-x64` or `osx-arm64`. The package also has a linker, the tool that joins
compiled code into one file. So you need to install nothing else to build for your own machine. A
few other targets, such as WebAssembly, download more tools the first time you build for them
([Targets that download
tools](../platforms/build-for-another-target.html#targets-that-download-tools)).

**`zero03` is the target framework**, where a .NET project has `net10.0`. The SDK sets it, so
your project file doesn't. NuGet reads it to refuse packages made for .NET, which need .NET's
libraries. If you set another `TargetFramework`, the build stops with error `ZERO001`. To build
one project both as a native program and for .NET, see [Build for several
targets](../platforms/build-for-another-target.html#build-for-several-targets).

## What dotnet build does

For a C# program for Linux, Windows, Android or UEFI, the build compiles your code twice. The
first compile finds your mistakes, and the second makes the program:

```text
 your .cs files ──▶ C# compiler ──▶ Hello.dll    the errors you see
        │                                         (not a program you run)
        └─────────▶ bflat ────────▶ Hello         the native program
```

1. **The C# compiler** checks your code against the libraries of [zero mode](../get-started/zero-mode.html),
   which replace .NET's. C# errors come from this step. Using something that isn't in these
   libraries, such as reflection, is an ordinary C# error here. The result, `Hello.dll`, holds
   IL, the intermediate code that a .NET program is made of.
2. **bflat** compiles the same source files again, straight to machine code. It adds the parts of
   the libraries that your program uses, and any [zero
   library](../guides/libraries/create-a-library.html) that the project references.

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
| `[LibraryImport]` | the call into C | [Call C libraries](../guides/libraries/call-c-libraries.html#call-c-libraries) |
| a `[JsonSerializable]` context for `JsonSerializer` | the code that reads and writes the JSON. A member it can't handle yet is error `ZERO019` | [Turn objects into JSON and back](../guides/formats/serialize-json.html) |
| `new XmlSerializer(typeof(T))` | the code that reads and writes the XML. A type or member it can't handle is error `ZERO020` | [Turn objects into XML and back](../guides/formats/serialize-xml.html) |

A generator of your own, in a project or a NuGet package, works in the same way, in C# and in F#
([Generate code from a file](../guides/generated-code/generate-code-at-build-time.html)). bflat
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

[Catch arena mistakes](../memory/checks/catch-arena-mistakes.html) shows the messages of the
first two, and [Find leaks](../memory/checks/find-memory-leaks.html#read-the-exit-report) how to
read the third.

**`dotnet publish`** makes a Release build and copies the program to the publish folder. That one
file is all you need to give away. The exception is a C library that has to be there when the
program runs, such as `SDL3.dll` on Windows, which is copied next to it.

[SDK properties](sdk-properties.html) lists the settings that change any of this.

<a id="editors-and-the-compiler-version"></a>

## Editors

VS Code has been tried on a Mac with C# projects. Use the C# extension for editing, and CodeLLDB
for debugging, which the project's `.vscode` folder sets up for macOS and Linux ([Debug a
program](../errors/debug-a-program.html), which also says what is known on Windows). Other
editors, editing F#, and VS Code on Linux haven't been tried yet.

**If the editor shows an error that `dotnet build` doesn't, trust `dotnet build`.** The SDK
always uses the C# compiler that bflat uses, version 5.12 of Roslyn, whichever .NET SDK you have
(it must be 10.0.400 or newer). That is why C# 15's [unions](../from-dotnet/what-works.html#unions) and [memory
safety rules](../memory/safety-rules.html) work in every build. Most editors check your code with a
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
  target](../platforms/build-for-another-target.html)).

## How each target is built

This part is for the curious. It explains how the same C# or F# source becomes a Windows program, a WebAssembly module or a
program for a Commodore 64. You don't need any of it to use a target:  [Targets](../platforms/targets.html) lists them.

Three words come up often. **IL** is what the C# and F# compilers write: instructions for no real processor. A **linker** joins the
compiled pieces of a program into one file. A program is compiled **ahead of time** when it is turned into machine code during the
build, and not while it runs.

### The shared first step

Every target starts the same way. The C# compiler compiles the program against the two
libraries every program uses, [zerocore and lib](glossary.html#zerocore-and-lib), which come as
IL, not machine code. The last step for each program then compiles only what that program
uses: generics are instantiated for its types, calls are inlined across the library boundary,
and code is generated for its target and its instruction set.

lib is the same IL for every target. zerocore is compiled once for each kind of target, because
the kinds differ in more than the processor:

| zerocore build | For |
|---|---|
| plain | Linux, macOS, the iOS simulator, Android |
| `-d LLP64` | Windows and UEFI, where C's `long` is 32 bits |
| `-d WASM` | WebAssembly and DOS: single-threaded, 32-bit, static fields found another way |
| `-d WASM -d C64` (and `-d MOS6502`) | the Commodore 64 and the Commander X16 |
| `-d WASM -d INTERRUPTS` | the microcontrollers and RISC-V |

A project that lists several targets in `ZeroTargets` compiles its IL once and runs only the
last step for each ([Build for several targets](../platforms/build-for-another-target.html#build-for-several-targets)).

From there, the targets take one of two roads. *Bitcode* is the form that a program has inside the LLVM compiler, before it becomes
code for a certain processor:

```text
            C# -> IL (C# compiler, against zerocore and lib)
               /                                 \
  bflat (RyuJIT, ahead of time)        NativeAOT-LLVM -> LLVM bitcode
  Linux, macOS, iOS simulator,        |          |         |         |
  Android, Windows, UEFI             WASI SDK   clang     llvm-mos  Arm's or
                                     WebAssembly i386     C64, X16  RISC-V clang
                                                DOS                 boards
```

The bitcode road exists because [bflat](glossary.html#bflat) can't target WebAssembly, a 386, a
6502 or a Cortex-M. Its output isn't tied to a processor until the last step, so one compiler
serves them all, with a small .NET program (`zero-bitcode`, in the SDK's `ZeroCSharp.Bitcode`)
rewriting what is WebAssembly-specific in it. The road has two costs. Managed code keeps some
locals on a **shadow stack** in memory, which every method takes as a hidden argument. And
zerocore implements NativeAOT-LLVM's internal runtime functions, whose names and signatures
aren't documented, so **the compiler versions the repository pins are a set**: a new version can
change a meaning that only shows when a program runs.

### How each target is built

| Target | How |
|---|---|
| Linux | bflat compiles the program, with zerocore as its core library, into one executable. |
| macOS | bflat compiles a Mach-O object, and the SDK's own lld links it against a list of macOS's C functions the SDK carries. |
| iOS simulator | The macOS object, marked as built for the simulator and linked against its C library: the simulator runs the same arm64 code as macOS. |
| Android | bflat builds it as for Linux, with Bionic from its own layout. |
| Windows | bflat, with zerocore's `LLP64` build and lib; the rest of the C library is the Universal CRT. |
| WebAssembly | NativeAOT-LLVM compiles the program to bitcode, and the WASI SDK's clang links it with WASI's C library into a WASI 0.1 module. |
| DOS | bflat's compiler makes 32-bit x86 code only for a Pentium 4 or later, because it always uses SSE2 for floating point. So DOS takes the WebAssembly road's bitcode, compiles it for a 386 with clang, and links a 32-bit Windows console program that HX runs under DOS. |
| UEFI | A UEFI program is a PE file with the Windows calling convention, so bflat makes it as for Windows (`--os uefi`). The firmware hands it a table of its services, and C functions on top of those services, with musl's math functions, take the place of a C library. |
| Commodore 64 | NativeAOT-LLVM only knows 32-bit and 64-bit machines, but [llvm-mos](https://llvm-mos.org/) generates 6502 code from its bitcode. `zero-bitcode` rewrites the bitcode for 2-byte pointers in registers, while memory keeps the 32-bit layout: a pointer in memory is a 4-byte slot holding the address and two zero bytes, so every offset the compiler worked out still holds. Every C function C# imports is bound to a `cs_` name with 32-bit parameters, since C's `int` is 16 bits there. |
| Commander X16 | The C64's road, with llvm-mos's `cx16` platform. |
| Microcontrollers | A Cortex-M is a 32-bit, little-endian Arm processor, which is what the WebAssembly bitcode already assumes, so the bitcode is used as it is. `zero-bitcode` puts read-only data in flash, because RAM is the scarce memory there, and [Arm Toolchain for Embedded](https://github.com/arm/arm-toolchain) compiles and links it. |
| RISC-V | The microcontrollers' bitcode, compiled for 32-bit RISC-V with clang and picolibc. |
| GPU, Metal | Through the bitcode road, where `zero-bitcode` turns the kernels into AIR, the LLVM dialect Apple's Metal compiler reads, and Xcode's tools make the library the program carries. AIR isn't documented by Apple. |
| GPU, CUDA | `zero-bitcode` rewrites the bitcode for LLVM's NVPTX backend, and LLVM compiles it to PTX. |
| .NET | No native step: lib is compiled into the program as source. |

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- **build.sh runs bflat in a container on a Mac**, for every target, not only the bitcode ones.
- **The tests** are the repository's `test.yml`, run on every pull request. "Run" in the
  [testing table](../platforms/targets.html#how-each-target-is-tested) means each sample runs and its output is compared
  with `tests/expected/`.
- **DOS** is `./build.sh --dos`. The disassembly check after linking caught clang emitting the
  486's `cmpxchg`. Tests run in Bochs because its `i386` model refuses newer instructions, as
  QEMU's `486` model doesn't. CI only builds the DOS programs.
- **RISC-V** is `./build.sh --riscv`, with clang and picolibc in a Docker image
  (`docker/riscv.Dockerfile`); `./run.sh --riscv` runs it in QEMU.
- **Linux arm64 with 16 KB or 64 KB pages:** `ARM64_MAX_PAGE_SIZE=65536` makes programs for
  those kernels.
- **The pinned compiler versions** are in `env.sh`.
- **Per-target C files:** `mac/` holds the few C functions that differ from Linux's.
  `android/runtime.c` has three C functions Bionic lacks. `win/start.c` builds `argv` from the
  command line, in UTF-8. `wasm/runtime.c` is linked into every WebAssembly module, and
  `wasm/simd.c` holds the simd128 kernels `TensorPrimitives` and `lib/Kernels.cs` call.
  `dos/runtime.c` is the C library DOS doesn't have and gives C# the PC's hardware
  (`lib/Dos.cs`). `efi/` supplies the C functions zerocore and `lib/` call on UEFI.
  `arm/runtime.c` is linked into the microcontroller programs.
