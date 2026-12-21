---
title: Build for another target
index: 1
---

# Build for another target

A native program runs only on the kind of machine it was built for. If you build `Hello` on a Mac
and send it to someone with a Windows computer, it doesn't start there. You don't need a Windows
computer to fix that: the same project on the same Mac can build a Windows program too.

The kind of machine that a program is for is called its **target**. This page shows how to choose
the target, where the program goes, and which targets there are.

## Build Hello for Windows

You need a project, such as the `Hello` from [Your first
program](../../get-started/install-with-dotnet.html). In its folder, name the target after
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
targets](build-for-several-targets.html).

## All the targets

| `ZeroTarget` | What you get | More |
|---|---|---|
| `linux-x64`, `linux-arm64` | A Linux program for the usual distributions, such as Ubuntu, Debian and Fedora. It uses glibc, their C library | [Targets](../../concepts/targets.html#native-linux) |
| `linux-musl-x64`, `linux-musl-arm64` | A Linux program that needs no C library, so it also runs on Alpine and in an empty container | [Build a static Linux program](build-a-static-linux-program.html) |
| `osx-arm64` | A macOS program for Apple Silicon, macOS 12 or newer. You need no Mac and no Xcode to build it | [Targets](../../concepts/targets.html#macos-on-apple-silicon) |
| `win-x64`, `win-arm64` | A Windows program | [Targets](../../concepts/targets.html#windows-x64-and-arm64) |
| `android-arm64`, `iossimulator-arm64` | A command-line program for Android or the iOS simulator, not an app | [Build for Android and the iOS simulator](build-for-android-and-ios.html) |
| `uefi-x64`, `uefi-arm64` | A program that a PC starts instead of an operating system | [Build for UEFI](build-for-uefi.html) |
| `wasm` | A WebAssembly module. It runs in a program such as wasmtime or, with `ZeroWasmModule=page`, in a web page | [Build for WebAssembly](../web/build-for-webassembly.html) |
| `c64`, `cx16` | A program for the Commodore 64, or for the Commander X16 (maintained by the community) | [Commodore 64](../retro/build-for-c64.html), [Commander X16](../retro/build-for-cx16.html) |
| `pico2`, `r4` | A program for a small circuit board: the Raspberry Pi Pico 2, or the Arduino Uno R4 (only in an emulator) | [Build for microcontrollers](build-for-microcontrollers.html) |
| `dotnet` | An ordinary .NET program, in `bin/Debug/net11.0/` | [Build for .NET](build-for-dotnet.html) |

[Targets](../../concepts/targets.html) compares them: which have files, a network or threads, and
how each one is tested.

Some programs are built in another way:

- **DOS and RISC-V** programs can't be built with `dotnet build`. They need a copy of the source
  repository: see [Build for DOS](../retro/build-for-dos.html) and
  [RISC-V](build-for-microcontrollers.html#risc-v).
- **Code for the graphics processor** is chosen with the property `ZeroGpu` ([Run code on the
  GPU](../speed/run-code-on-the-gpu.html)).

## Machines you can build on

You can build on Linux (x64 or arm64), on Windows x64, and on a Mac with Apple Silicon. Each of
them can build every target in the table, with these exceptions:

| Target | Can't be built on | Why |
|---|---|---|
| `c64`, `cx16` | Linux arm64 | Their C compiler, llvm-mos, has no version for it |
| `dotnet` | Windows | Only Linux and macOS are supported. It also needs the .NET SDK 11.0.100 or newer |

## Targets that download tools

For most targets, the compiler that the SDK downloads on your first build,
[bflat](../../concepts/glossary.html#bflat), is enough. It can't make programs for `wasm`, `c64`,
`cx16`, `pico2` and `r4`, so these need two more tools:

1. A second compiler,
   [NativeAOT-LLVM](../../concepts/glossary.html#nativeaot-llvm-and-the-bitcode-targets). It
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
libraries](call-c-libraries.html#build-for-another-machine) shows where to put it.
