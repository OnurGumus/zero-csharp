---
title: Build for another target
index: 0
---

# Build for another target

You're developing on a Mac and a colleague needs to run `Hello` on a
Windows x64 computer. Sending your Mac executable won't work. You can
keep the source and build a Windows executable from the same project.

The **host** is where you build. The **target** is where the result will
run. In this example the host is your Mac and the target is `win-x64`.
The first command below produces `Hello.exe`. Send that file to your
colleague and test it on the destination machine.

In the project's folder, name the target on the command line. Each target you name gets its
own folder under `bin/Debug/zero03/`, so programs for several targets sit side by side. The
`wasm` and `c64` lines download tools on their first build, and on a Mac they need Docker
running ([below](#targets-that-download-tools)):

```bash
dotnet build -p:ZeroTarget=win-x64        # bin/Debug/zero03/win-x64/Hello.exe
dotnet build -p:ZeroTarget=wasm           # bin/Debug/zero03/wasm/Hello.wasm
dotnet build -p:ZeroTarget=linux-arm64    # bin/Debug/zero03/linux-arm64/Hello
dotnet build -p:ZeroTarget=osx-arm64      # bin/Debug/zero03/osx-arm64/Hello
dotnet build -p:ZeroTarget=uefi-x64       # bin/Debug/zero03/uefi-x64/Hello.efi
dotnet build -p:ZeroTarget=c64            # bin/Debug/zero03/c64/Hello.prg
```

A build that names no target is for your own machine and goes in `bin/Debug/zero03/`. Naming
your own machine (`-p:ZeroTarget=linux-x64` on Linux x64) puts it in a folder like the others.
The `dotnet` target is the exception: it makes an ordinary .NET program, in
`bin/Debug/net11.0/`. To build several targets with one command, see
[Build for several targets](build-for-several-targets.html).

You can build on Linux (x64 or arm64), Windows x64 and a Mac with Apple Silicon. Each of them
builds for every target in the table below, with two exceptions: Linux arm64 can't build
`c64` or `cx16`, because llvm-mos has no build for it, and `dotnet` builds only on Linux and
macOS, with the .NET SDK 11.0.100 or newer.

| `ZeroTarget` | Makes | More |
|---|---|---|
| `linux-x64`, `linux-arm64` | a Linux program that uses the system's glibc | [Targets](../../concepts/targets.html#native-linux) |
| `linux-musl-x64`, `linux-musl-arm64` | a static Linux program for Alpine, scratch or a glibc system | [Static Linux](#build-a-static-linux-program) |
| `osx-arm64` | a macOS program for Apple Silicon, macOS 12 or newer; no Mac or Xcode needed to build it | [Targets](../../concepts/targets.html#macos-on-apple-silicon) |
| `win-x64`, `win-arm64` | a Windows program | [Targets](../../concepts/targets.html#windows-x64-and-arm64) |
| `iossimulator-arm64`, `android-arm64` | a command-line program for the iOS simulator or Android | [Build for Android and the iOS simulator](build-for-android-and-ios.html) |
| `uefi-x64`, `uefi-arm64` | a program the machine's firmware starts, with no operating system | [Build for UEFI](build-for-uefi.html) |
| `wasm` | a WebAssembly module, for a [WASI](../../concepts/glossary.html#wasi) runtime such as wasmtime, or, with `ZeroWasmModule=page`, for a web page | [Build for WebAssembly](../web/build-for-webassembly.html) |
| `c64`, `cx16` | a program for the Commodore 64, or the Commander X16 (community-maintained) | [Build for the Commodore 64](../retro/build-for-c64.html), [Build for the Commander X16](../retro/build-for-cx16.html) |
| `pico2`, `r4` | a program for the Raspberry Pi Pico 2 (in QEMU or on the real board) or the Arduino Uno R4 (in QEMU only); `dotnet run` runs it in QEMU, an emulator you install yourself | [Build for microcontrollers](build-for-microcontrollers.html) |
| `dotnet` | an ordinary .NET program, run by .NET's runtime | [Build for .NET](build-for-dotnet.html) |

- Pick the target with `ZeroTarget` (or several with `ZeroTargets`). The SDK refuses .NET's
  way, `-r` or `RuntimeIdentifier`, with error `ZERO030`.
- DOS and RISC-V can't be built with `dotnet build`:
  [build DOS programs from the repository](build-from-the-repository.html), and RISC-V as
  [Build for microcontrollers](build-for-microcontrollers.html#risc-v) shows.
- GPU kernels are built with another property, `ZeroGpu`
  ([Run code on the GPU](../speed/run-code-on-the-gpu.html)).

[Targets](../../concepts/targets.html) compares the targets: what works on each and how each
one is tested.

## Build a static Linux program

Use the musl targets when the destination has no C library or uses Alpine.
The SDK includes musl 1.2.5 and LLVM compiler-rt for each architecture.
The same commands work for C# and F#.

```bash
dotnet build -c Release -p:ZeroTarget=linux-musl-x64
dotnet build -c Release -p:ZeroTarget=linux-musl-arm64
```

Copy the executable from `bin/Release/zero03/linux-musl-x64/` or
`bin/Release/zero03/linux-musl-arm64/`. For example, a Dockerfile for
the x64 build of `Hello` can contain just these lines.

```dockerfile
FROM scratch
COPY bin/Release/zero03/linux-musl-x64/Hello /Hello
ENTRYPOINT ["/Hello"]
```

The program needs no dynamic loader. Supply any data files your program
uses, such as CA certificates for HTTPS. On arm64 the kernel must use 4 KB
pages. On x64, musl has no `backtrace`, so crash messages have no stack
frames. Arm64 uses its own stack walker.

To use your own build of musl, point `ZeroMuslDir` at its library folder.
It must contain `crt1.o`, `crti.o`, `libc.a` and `crtn.o` for the target CPU.
A relative path starts at the project directory. The SDK still supplies the
compiler runtime. For a project that builds both architectures, use a
directory per target.

```xml
<PropertyGroup>
  <ZeroTargets>linux-musl-x64;linux-musl-arm64</ZeroTargets>
  <ZeroMuslDir>vendor/$(ZeroTarget)/lib</ZeroMuslDir>
</PropertyGroup>
```

For other C libraries, give [`ZeroLinkLibrary`](call-c-libraries.html) a
static `.a` archive built for musl, or set `ZeroLibraryPath` to the folder
containing `lib<name>.a`. These targets build executables only.
`NativeLib=Shared` and dynamic linking are unsupported.

The SDK package includes `musl-COPYRIGHT.txt` and `compiler-rt-LICENSE.txt`.
Keep the notices with your distribution.

## Targets that download tools

Most targets need only [bflat](../../concepts/glossary.html#bflat), the compiler the SDK
downloads on your first build. `wasm`, `c64`, `cx16`, `pico2` and `r4` need two more tools. A
second compiler, which all five share,
[NativeAOT-LLVM](../../concepts/glossary.html#nativeaot-llvm-and-the-bitcode-targets), turns
the program into LLVM bitcode, and a C toolchain for that machine turns the bitcode into the
program: the WASI SDK (a C compiler and C library for WASI) for `wasm`, [llvm-mos](https://llvm-mos.org/) for
`c64` and `cx16`, and [Arm Toolchain for Embedded](https://github.com/arm/arm-toolchain) for
`pico2` and `r4`. Running a `wasm` program with `dotnet run` also downloads wasmtime.

The first build for such a target downloads the tools it needs, from Microsoft's experimental
.NET package feed (NativeAOT-LLVM) and the other tools' own releases. That is from about 140 MB
(`c64` on Linux) to about 700 MB (`wasm`, `pico2` or `r4` on Windows), and more once unpacked.
Each tool is checked against the hash the SDK names. The tools go in a cache that every
project shares, and an SDK update that pins a newer version of a tool downloads it beside the
old one, which stays until you delete it:

| System | Cache folder |
|---|---|
| any | the folder in `ZERO_TOOLS_CACHE`, when it is set |
| Linux, macOS | otherwise `$XDG_CACHE_HOME/zerocsharp/tools` when `XDG_CACHE_HOME` is set, else `~/.cache/zerocsharp/tools` |
| Windows | otherwise `%LOCALAPPDATA%\ZeroCSharp\tools` |

**On a Mac, Docker has to be running.** Microsoft publishes no NativeAOT-LLVM for Apple
Silicon, so the build runs its Linux version in a container, and for `pico2` and `r4` Arm's
toolchain too. The first time, Docker also pulls the `ubuntu:24.04` image they run in, by
its tag, with no hash check. Docker Desktop works, and so do free alternatives such as
[Colima](https://github.com/abiosoft/colima) (`brew install colima docker`, then
`colima start`) or Podman with a `docker` link. The project, the NuGet package cache and the
tools cache must be in folders the container can mount.
