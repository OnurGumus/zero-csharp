---
title: Build for another target
index: 2
---

# Build for another target

A native program runs only on the kind of machine it was built for. If you build `Hello` on a Mac
and send it to someone with a Windows computer, it doesn't start there. You don't need a Windows
computer to fix that: the same project on the same Mac can build a Windows program too.

The kind of machine that a program is for is called its **target**. This page shows how to choose
the target, where the program goes, and which targets there are.

## Build Hello for Windows

You need a project, such as the `Hello` from [Your first
program](../get-started/install-with-dotnet.html). In its folder, name the target after
`-p:ZeroTarget=`:

```bash
dotnet build -c Release -p:ZeroTarget=win-x64
```

The last lines of the build say where the program is:

```text
  Hello -> bin/Release/zero03/win-x64/Hello.exe
```

Send that one file to the other person. They don't need to install .NET. `-c Release` makes the
small, fast version of the program, which is the one to give away. Try it on a real machine of
that kind first, because your own computer can't run it.

## Build for other machines

Each target has a name, and each one that you name gets a folder of its own, so the programs
don't replace each other:

```bash
dotnet build -p:ZeroTarget=linux-arm64    # bin/Debug/zero03/linux-arm64/Hello
dotnet build -p:ZeroTarget=osx-arm64      # bin/Debug/zero03/osx-arm64/Hello
dotnet build -p:ZeroTarget=uefi-x64       # bin/Debug/zero03/uefi-x64/Hello.efi
dotnet build -p:ZeroTarget=wasm           # bin/Debug/zero03/wasm/Hello.wasm
dotnet build -p:ZeroTarget=c64            # bin/Debug/zero03/c64/Hello.prg
```

A few of them, such as `wasm` and `c64`, download extra tools the first time, and on a Mac they
need Docker ([below](#targets-that-download-tools)).

When you name no target, the program is for your own machine and goes directly into
`bin/Debug/zero03/`.

To always build for the same target, put it in the project file instead:

```xml
<PropertyGroup>
  <ZeroTarget>win-x64</ZeroTarget>
</PropertyGroup>
```

To build for more than one with a single command, see [Build for several
targets](#build-for-several-targets).

## All the targets

| `ZeroTarget` | What you get | More |
|---|---|---|
| `linux-x64`, `linux-arm64` | A Linux program for the usual distributions, such as Ubuntu, Debian and Fedora. It uses glibc, their C library | [Targets](targets.html#native-linux) |
| `linux-musl-x64`, `linux-musl-arm64` | A Linux program that needs no C library, so it also runs on Alpine and in an empty container | [Build a static Linux program](#build-a-static-linux-program) |
| `osx-arm64` | A macOS program for Apple Silicon, macOS 12 or newer. You need no Mac and no Xcode to build it | [Targets](targets.html#macos-on-apple-silicon) |
| `win-x64`, `win-arm64` | A Windows program | [Targets](targets.html#windows-x64-and-arm64) |
| `android-arm64`, `iossimulator-arm64` | A command-line program for Android or the iOS simulator, not an app | [Build for Android and the iOS simulator](build-for-android-and-ios.html) |
| `uefi-x64`, `uefi-arm64` | A program that a PC starts instead of an operating system | [Build for UEFI](build-for-uefi.html) |
| `wasm` | A WebAssembly module. It runs in a program such as wasmtime or, with `ZeroWasmModule=page`, in a web page | [Build for WebAssembly](web/build-for-webassembly.html) |
| `c64`, `cx16` | A program for the Commodore 64, or for the Commander X16 (maintained by the community) | [Commodore 64](c64/build-for-c64.html), [Commander X16](x16/build-for-cx16.html) |
| `pico2`, `r4` | A program for a small circuit board: the Raspberry Pi Pico 2, or the Arduino Uno R4 (only in an emulator) | [Build for microcontrollers](microcontrollers/build-for-microcontrollers.html) |
| `dotnet` | An ordinary .NET program, in `bin/Debug/net11.0/` | [Build for .NET](build-for-dotnet.html) |

[Targets](targets.html) compares them: which have files, a network or threads, and
how each one is tested.

Some programs are built in another way:

- **DOS and RISC-V** programs can't be built with `dotnet build`. They need a copy of the source
  repository: see [Build for DOS](build-for-dos.html) and
  [RISC-V](microcontrollers/build-for-microcontrollers.html#risc-v).
- **Code for the graphics processor** is chosen with the property `ZeroGpu` ([Run code on the
  GPU](../guides/speed/run-code-on-the-gpu.html)).

## Machines you can build on

You can build on Linux (x64 or arm64), on Windows x64, and on a Mac with Apple Silicon. Each of
them can build every target in the table, with these exceptions:

| Target | Can't be built on | Why |
|---|---|---|
| `c64`, `cx16` | Linux arm64 | Their C compiler, llvm-mos, has no version for it |
| `dotnet` | Windows | Only Linux and macOS are supported. It also needs the .NET SDK 11.0.100 or newer |

## Targets that download tools

For most targets, the compiler that the SDK downloads on your first build,
[bflat](../reference/glossary.html#bflat), is enough. It can't make programs for `wasm`, `c64`,
`cx16`, `pico2` and `r4`, so these need two more tools:

1. A second compiler,
   [NativeAOT-LLVM](../reference/glossary.html#nativeaot-llvm-and-the-bitcode-targets). It
   turns the program into LLVM bitcode, a form that C compilers can read.
2. A C compiler for that machine, which turns the bitcode into the program: the WASI SDK for
   `wasm`, [llvm-mos](https://llvm-mos.org/) for `c64` and `cx16`, and [Arm Toolchain for
   Embedded](https://github.com/arm/arm-toolchain) for `pico2` and `r4`.

The first build downloads them, so you don't install them yourself. `dotnet run` for `wasm` also
downloads wasmtime, which runs the module.

**The size of the download** is between about 140 MB (`c64` on Linux) and about 700 MB (`wasm`,
`pico2` or `r4` on Windows). It takes more space once it is unpacked. The files come from
Microsoft's experimental .NET package feed and from the releases of the other tools, and the SDK
checks each against a hash that it knows.

**They are kept in one folder** for all your projects. When a new SDK version needs a newer tool,
it downloads that beside the old one. The old one stays until you delete it.

| System | Folder |
|---|---|
| Linux, macOS | `~/.cache/zerocsharp/tools`, or `$XDG_CACHE_HOME/zerocsharp/tools` when `XDG_CACHE_HOME` is set |
| Windows | `%LOCALAPPDATA%\ZeroCSharp\tools` |
| any | the folder in the environment variable `ZERO_TOOLS_CACHE`, when it is set |

### On a Mac, start Docker first

Microsoft has no NativeAOT-LLVM for Apple Silicon. On a Mac the build therefore runs the Linux
version in a container, which needs Docker to be running. For `pico2` and `r4`, Arm's compiler
runs there too.

Docker Desktop works. Free alternatives work as well, such as Podman with a `docker` link, or
[Colima](https://github.com/abiosoft/colima):

```bash
brew install colima docker
colima start
```

The first build downloads the container image `ubuntu:24.04`, which isn't checked against a hash.
The container has to be able to read your project's folder, the NuGet package folder and the
tools folder above.

## Mistakes

**`error ZERO030: Zero mode cannot select a target with -r or RuntimeIdentifier`.** In .NET you
choose the machine with `-r linux-x64`. Here, write `-p:ZeroTarget=linux-x64`.

**`error : ZeroTarget 'nope' isn't supported. Use one of: ...`** The name is misspelled. The
message lists the right ones.

**`error ZERO010: The C library '...' needs a folder for linux-x64`.** The program uses a C
library, and the build needs that library's file for the other machine. [Call C
libraries](../guides/libraries/call-c-libraries.html#build-for-another-machine) shows where to put it.

## Build for several targets

`-p:ZeroTarget=win-x64` builds a program for one kind of machine, which is called a
[target](../reference/glossary.html#target). If you give your program to people on Linux,
Windows and macOS, you would have to run the build three times. This part shows how to list the
targets in the project file, so that one `dotnet build` makes all the programs.

The same list can include .NET itself, which makes an ordinary .NET program from the same code.
The second half of the page shows how to write code for both, and how to make one library package
for both.

### List the targets

Put the names in `ZeroTargets`, separated by semicolons:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.30.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTargets>linux-x64;win-x64;osx-arm64;dotnet</ZeroTargets>
  </PropertyGroup>
</Project>
```

In an F# project, keep the `ItemGroup` that lists your source files as well. Now build:

```bash
dotnet build
```

For a project named `MyApp`, this makes four programs:

```text
bin/Debug/zero03/linux-x64/MyApp
bin/Debug/zero03/win-x64/MyApp.exe
bin/Debug/zero03/osx-arm64/MyApp
bin/Debug/net11.0/MyApp.dll          the .NET program
```

Start the last one with `dotnet bin/Debug/net11.0/MyApp.dll`. The others start by themselves on
their own kind of machine.

Every [target](#all-the-targets) that your machine can build is
allowed in the list. `dotnet` needs the .NET SDK 11 ([Build for .NET](build-for-dotnet.html)).

### One target at a time

To build only one of the targets, name it on the command line:

```bash
dotnet build -p:ZeroTarget=win-x64
```

`dotnet run` and `dotnet publish` work with one program, so with them you always have to name it:

```bash
dotnet run -p:ZeroTarget=osx-arm64
dotnet publish -p:ZeroTarget=win-x64 -o publish/win-x64
```

The `-o` gives each target a publish folder of its own. Without it they all go to the same
folder, `bin/Release/zero03/publish/`, and the newest one replaces the one before.

If you forget the target, the message depends on the list. Without `dotnet` in it, you get the
SDK's error:

```text
error ZERO018: This project builds several targets (linux-x64;win-x64;osx-arm64);
dotnet run and dotnet publish take one: add -p:ZeroTarget=<target>, one of those.
```

With `dotnet` in the list, .NET's own tools stop first. `dotnet run` says
`Your project targets multiple frameworks`, and `dotnet publish` gives error `NETSDK1129`. They
suggest `--framework`, but the answer is the same: add `-p:ZeroTarget=`.

`dotnet clean` removes the programs of every target.

### Write code for only some targets

#### Different code for .NET

The symbol `ZERO_DOTNET` is defined when the code is compiled for .NET, and not when it is
compiled for a native target. So `#if` can choose between the two:

```csharp no-sample
#if ZERO_DOTNET
Console.WriteLine("Built for .NET");
#else
Console.WriteLine("Built without .NET");
#endif
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment: ZERO_DOTNET is defined by the SDK"
#if ZERO_DOTNET
printfn "Built for .NET"
#else
printfn "Built without .NET"
#endif
```

#### Different code for one native target

`#if` can't tell Linux from Windows, because the native targets share one compile. The code is
compiled once into IL, an intermediate form that isn't tied to a machine. Then the build turns
that IL into a program for each target:

```text
                         dotnet build
                        /            \
          zero03 (compiled once)     net11.0 (ZERO_DOTNET)
           /        |        \              |
   linux-x64     win-x64    osx-arm64   .NET program
   native step   native step native step
```

Use an ordinary `if` with a property that is known for each target, such as
`OperatingSystem.IsWindows()`, or `Mos6502.IsSupported` for the Commodore 64. For properties
named `IsSupported`, the native step also leaves the code that can't run out of the program.

If the code for one target doesn't compile for another, build the targets one at a time, and give
each build its own symbol with `DefineConstants`.

### Share a source file with a project that doesn't use this SDK

A plain .NET project, with `Sdk="Microsoft.NET.Sdk"`, can compile the same source file. It may
not have this library's types, such as `Catch`, so the file has to know which project it is in.
Every project that uses the zero SDK defines `ZERO`, in C# and in F#:

| The project | Symbols it defines | To select it, write |
|---|---|---|
| `Microsoft.NET.Sdk` | none | `#if !ZERO` |
| `ZeroCSharp.Sdk`, for a native target | `ZERO` | `#if ZERO && !ZERO_DOTNET` |
| `ZeroCSharp.Sdk`, for .NET | `ZERO` and `ZERO_DOTNET` | `#if ZERO_DOTNET` |

A plain .NET project can also use this library's types, through a package that brings
`ZeroCSharp.Dotnet`. It still doesn't get the symbol `ZERO`. Define it in that project if the
shared file needs it.

<a id="a-library-for-zero-and.net"></a>

### Make a library for zero programs and .NET programs

A library doesn't have one file per target. Its package holds IL, and each program that uses the
library turns that into its own code. So one build of the library serves all native targets, and
only .NET needs a second one. You ask for both with `TargetFrameworks`, as in any .NET library:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.30.0">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <TargetFrameworks>$(ZeroFramework);net11.0</TargetFrameworks>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
</Project>
```

`$(ZeroFramework)` stands for the framework of zero programs, `zero03`. `ZeroDotnetTypes` set to
`Net` makes the .NET build use .NET's own `Task`, streams and sockets. A C# library needs that
line, and stops with error `ZERO016` without it. An F# library works with or without it ([Build
for .NET](build-for-dotnet.html#libraries) explains the difference).

`dotnet pack` then makes one package, which holds both builds:

```text
lib/zero03/Greetings.dll      for zero programs, on every native target
lib/net11.0/Greetings.dll     for .NET programs
```

NuGet gives each project the folder that fits it. So the package works in a zero program, in a
project with `ZeroTargets`, and in a plain .NET project without this SDK. For the .NET half, the
package also names the package with this library's types that it needs: `ZeroCSharp.Dotnet.Net`
here, or `ZeroCSharp.Dotnet` when `ZeroDotnetTypes` isn't `Net`.

### Rules for the project file

Use `ZeroTargets` for a program and `TargetFrameworks` for a library. Error `ZERO001` stops the
build in these cases:

- The project sets both `TargetFrameworks` and a `ZeroTargets` with `dotnet` in it.
- `TargetFrameworks` names something other than `zero03` and .NET 11 or newer. `net8.0` and
  `netstandard2.0`, for example, aren't possible, because this library's version for .NET needs
  .NET 11.

A `Directory.Build.props` file above your project may set `TargetFramework` for other .NET
projects in the same repository. A zero project ignores that and stays a zero project.

## Build a static Linux program

A Linux program normally uses the C library that is installed on the machine. Most distributions
have glibc. Alpine Linux has another one, called musl, and an empty container has none, so a
program built for `linux-x64` doesn't start in either.

A **static** program carries its C library inside. This part builds one, and puts it in a
container image that holds nothing else.

### Build it

Use the target `linux-musl-x64`, or `linux-musl-arm64` for a machine with an arm64 processor. It
works for C# and F# projects, and on every machine the SDK builds on, so also on Windows or a
Mac:

```bash
dotnet build -c Release -p:ZeroTarget=linux-musl-x64
```

For a project named `Hello`, the program is `bin/Release/zero03/linux-musl-x64/Hello`. This one
file runs on Alpine, in an empty container, and on distributions with glibc.

### Put it in an empty container

`FROM scratch` starts a container image with no files at all. Save this as `Dockerfile` in the
project's folder:

```dockerfile
FROM scratch
COPY bin/Release/zero03/linux-musl-x64/Hello /Hello
ENTRYPOINT ["/Hello"]
```

Then build the image and run it:

```bash
docker build -t hello .
docker run --rm hello
```

The image has only your program, so copy in any other file that the program reads. For example, a
program that uses HTTPS needs a file with CA certificates, which it uses to check who it talks
to.

### Use a C library

A static program can't load a library when it starts. So every C library that you link with
[`ZeroLinkLibrary`](../guides/libraries/call-c-libraries.html#call-c-libraries) has to be a static one: a file that ends in `.a`,
built for musl. Give the file's path, or put the folder that holds `lib<name>.a` in
`ZeroLibraryPath`. With another kind of file, the build stops with this error:

```text
error ZERO010: linux-musl-x64 requires a static .a archive for ZeroLinkLibrary '...'.
```

### Use your own build of musl

The SDK brings musl 1.2.5. To use another build of it, set `ZeroMuslDir` to a folder with the
four files `crt1.o`, `crti.o`, `libc.a` and `crtn.o`, made for the processor you build for. A
relative path starts at the project's folder.

A project that builds for both processors needs a folder for each, which you can choose by the
target's name:

```xml
<PropertyGroup>
  <ZeroTargets>linux-musl-x64;linux-musl-arm64</ZeroTargets>
  <ZeroMuslDir>vendor/$(ZeroTarget)/lib</ZeroMuslDir>
</PropertyGroup>
```

A few functions that the compiler itself needs still come from the SDK. They are from LLVM's
compiler-rt.

### Limits

- **Programs only.** A native library (`NativeLib=Shared`) can't be built for these targets, and
  a program can't load a library while it runs.
- **On x64, a crash message doesn't say where the program was**, because musl has no `backtrace`
  function. On arm64 it does.
- **On arm64, Linux must use memory pages of 4 KB.** Some systems are set up with 16 KB or 64 KB
  pages, and the program doesn't start there.

### Licenses

musl and compiler-rt become part of your program, so their license notices belong with it. The
SDK package has them in `musl-COPYRIGHT.txt` and `compiler-rt-LICENSE.txt`. Include both when you
give the program to other people.
