---
title: Targets
index: 5
---

# Targets

The same C# source builds for desktops and phones, for the web, for machines with no operating
system, for 8-bit computers and microcontrollers, for GPUs, and for .NET itself. This page says which
targets there are, how far each one is tested, and what changes along the way. The how-to pages it
links to have the commands.

## The targets at a glance

With the .NET SDK packages, `-p:ZeroTarget=<value>` picks the target
([Install with dotnet](../get-started/install-with-dotnet.html#build-for-another-target)). A target
marked "repository only" needs a clone of this repository and its `build.sh`.

| Target | `ZeroTarget` | Builds on | Docker on a Mac | CI | Real hardware |
|---|---|---|---|---|---|
| Linux x64, arm64 | `linux-x64`, `linux-arm64` | any SDK host | no | runs | yes |
| macOS, Apple Silicon | `osx-arm64` | any SDK host | no | runs | yes |
| iOS simulator | `iossimulator-arm64` | any SDK host; runs on an Apple Silicon Mac with Xcode | no | runs | simulator only, no device |
| Android arm64, command line | `android-arm64` | any SDK host | no | runs, in a container with Android's loader and C library | emulator, by hand |
| Windows x64 | `win-x64` | any SDK host | no | runs, under Wine and on Windows | yes |
| Windows arm64 | `win-arm64` | any SDK host | no | runs, on Windows on arm64 | yes, CI's runner |
| WebAssembly (WASI, web pages) | `wasm` | any SDK host | yes | runs, in wasmtime and Node | browsers, by hand |
| DOS, 386 with a 387 | repository only | Linux, macOS | yes | builds, and checks for 386 instructions | no |
| UEFI x64, arm64 | `uefi-x64`, `uefi-arm64` | any SDK host | no | runs, in QEMU | not by CI |
| Commodore 64 | `c64` | not Linux arm64 | yes | runs, in VICE | no |
| Commander X16 (community) | `cx16` | not Linux arm64 | yes | the SDK's tests build it; not run | no |
| Raspberry Pi Pico 2 | `pico2` | any SDK host | yes | runs, in QEMU | yes, by hand |
| Arduino Uno R4 | `r4` | any SDK host | yes | runs, in QEMU | no |
| RISC-V (the Pico 2's Hazard3 cores) | repository only | Linux, macOS | yes | runs, in QEMU | no |
| GPU kernels, Metal | `osx-arm64` with `ZeroGpu=Metal` | an Apple Silicon Mac with Xcode | yes | checked up to Metal's input, not run | yes, by hand |
| GPU kernels, CUDA (experimental) | `linux-x64`, `linux-arm64` with `ZeroGpu=Cuda` | any SDK host | no | checked by `ptxas`, not run | never run on an NVIDIA GPU |
| .NET | `dotnet` | Linux, macOS (.NET SDK 11) | no | runs | yes |

The SDK hosts are Linux x64 and arm64, Windows x64 and Apple Silicon Macs. "Docker on a Mac" is for
the SDK: the targets that go through NativeAOT-LLVM run its Linux build in a container there. The
repository's `build.sh` runs bflat itself in a container on a Mac, for every target. "CI" is the
repository's `test.yml`, on every pull request; "runs" means each sample runs and its output is
compared with what it should print. "By hand" means someone ran it, and nothing checks it again.

## The shared first step

Every target starts the same way. The C# compiler compiles the program against `zerocore/` (the core
library) and `lib/`, which are IL assemblies, not native code. The last step for each program then
compiles only what that program uses: generics are instantiated for its types, calls are inlined
across the library boundary, and code is generated for its target and its `-m` flags.

`lib/` is the same IL for every target. zerocore is compiled once for each kind of target, because
the kinds differ in more than the processor:

| zerocore build | For |
|---|---|
| plain | Linux, macOS, the iOS simulator, Android |
| `-d LLP64` | Windows and UEFI, where C's `long` is 32 bits |
| `-d WASM` | WebAssembly and DOS: single-threaded, 32-bit, static fields found another way |
| `-d WASM -d C64` (and `-d MOS6502`) | the Commodore 64 and the Commander X16 |
| `-d WASM -d INTERRUPTS` | the microcontrollers and RISC-V |

A project that lists several targets in `ZeroTargets` compiles its IL once and runs only the last
step for each ([Build for several targets](../how-to/platforms/build-for-several-targets.html)).

From there, the targets take one of two roads:

```text
            C# -> IL (C# compiler, against zerocore and lib/)
               /                                 \
  bflat (RyuJIT, ahead of time)        NativeAOT-LLVM -> LLVM bitcode
  Linux, macOS, iOS simulator,        |          |         |         |
  Android, Windows, UEFI             WASI SDK   clang     llvm-mos  Arm's or
                                     WebAssembly i386     C64, X16  RISC-V clang
                                                DOS                 boards
```

The bitcode road exists because bflat can't target WebAssembly, a 386, a 6502 or a Cortex-M. Its
output isn't tied to a processor until the last step, so one compiler serves them all, with a small
.NET program (`zero-bitcode`, in `sdk/ZeroCSharp.Bitcode`) rewriting what is WebAssembly-specific in
it. The road has two costs. Managed code keeps some locals on a **shadow stack** in memory, which
every method takes as a hidden argument. And zerocore implements NativeAOT-LLVM's internal runtime
functions, whose names and signatures aren't documented, so **the compiler versions pinned in
`env.sh` are a set**: a new version can change a meaning that only shows when a program runs.

## Native Linux

bflat compiles the program, with zerocore as its core library, into one executable for Linux on x64
or arm64 that links only the system's C library. This is the reference target: every other one is
compared with its output.

- **Instruction sets come only from `-m`** (`ZeroInstructionSet`). There is no run-time CPU
  detection, so `Avx2.IsSupported` is `false` unless the build names the instruction set
  ([Use SIMD](../how-to/speed/use-simd.html)).
- **4 KB pages on arm64.** Programs are linked for a 4 KB maximum page size, which keeps them small.
  They don't load on kernels with 16 KB or 64 KB pages; the repository's `ARM64_MAX_PAGE_SIZE=65536`
  makes programs for those.

[Your first program](../get-started/first-program.html) builds one.

## macOS on Apple Silicon

bflat compiles a Mach-O object, and a linker makes a macOS program of it: the SDK's own lld, against
a list of macOS's C functions it carries, so no Mac and no Xcode are needed to build one. The program
runs on macOS 12 or newer, with an ad-hoc signature. Programs start at about 50 KB, because macOS
arm64 aligns each of a program's segments to 16 KB pages. `mac/` holds the few C functions that
differ from Linux's.

## iOS simulator

The iOS simulator runs the same arm64 code as macOS, so the program is the macOS object, marked as
built for the simulator and linked against its C library. It is a console program, with no app
bundle, run the way test runners start programs there. Passing in the simulator shows that the code
and iOS's C library work together, not that the program would run on an iPhone, where only a signed
app runs, inside its own folder, with a 1 MB main-thread stack.
[Build for Android and the iOS simulator](../how-to/platforms/build-for-android-and-ios.html) has the
commands.

## Android

An Android command-line program is a Linux program linked against Android's C library, Bionic, so
bflat builds it as for Linux, with Bionic from its layout: the Android NDK isn't needed. It is
position-independent and aligned for 16 KB pages, as newer phones need. Three C functions Bionic
lacks come from `android/runtime.c`. CI runs the samples in an arm64 Linux container with only
Android's loader and C library; the emulator runs them on Android itself, with its security rules.
[Build for Android and the iOS simulator](../how-to/platforms/build-for-android-and-ios.html) has the
commands.

## Windows x64 and arm64

bflat builds a Windows program with the same zerocore (its `LLP64` build) and `lib/`. `win/start.c`
builds `argv` from the command line, in UTF-8 as on Linux; the rest of the C library is Windows'
Universal CRT. Text ends lines with `\r\n`, as Windows programs do. CI runs every x64 program under
Wine and on Windows, with Windows' page heap checking every heap access; arm64 programs run on CI's
Windows on arm64 runner (arm64 Wine crashes in a container on Apple Silicon). The SDK builds both on
any of its hosts; building on Windows arm64 itself isn't supported yet.

## WebAssembly

NativeAOT-LLVM compiles the program to bitcode, and the WASI SDK's clang links it with
`wasm/runtime.c` and WASI's C library, into a WASI 0.1 module that wasmtime runs. A page module
(`ZeroWasmModule=page`) stays loaded in a web page instead, and the page calls its exports
([Make web components](../how-to/web/make-web-components.html)).

- **32-bit pointers**, so structs that hold pointers are smaller.
- **SIMD:** `Vector128<T>` code works, each operation running its C# body element by element; C# gets
  no simd128 instructions. `TensorPrimitives` and `lib/Kernels.cs` call simd128 kernels written in C
  (`wasm/simd.c`) instead, behind `PackedSimd.IsSupported`, which is true in this build.
- **One thread, no fibers.** Modules using `Catch.Run` require standard WebAssembly exception
  handling (`try_table`).
- **Callbacks into C# or F#.** A page can call the module's `UnmanagedCallersOnly` exports
  once its entry point has returned. The module has one shadow stack, so a C function it
  calls can't call back into the module while it runs.

[Build for WebAssembly](../how-to/web/build-for-webassembly.html) has the commands and the full list.

## DOS on a 386

bflat's compiler makes 32-bit x86 code only for a Pentium 4 or later, because it always uses SSE2 for
floating point. The DOS build takes the WebAssembly route's bitcode instead, compiles it for a 386
with clang, and links a 32-bit Windows console program that the
[HX DOS extender](https://github.com/Baron-von-Riedesel/HX) runs under DOS. `dos/runtime.c` is the C
library there isn't, and gives C# the PC's screen, keyboard, mouse, speaker and files (`lib/Dos.cs`).

It needs a 386 with a 387 (or a 486DX), 2 MB of memory, and one thread. After linking, the build
disassembles each program and fails on any instruction a 386 or 387 lacks; that check caught clang
emitting the 486's `cmpxchg`. Tests run in Bochs, whose `i386` model refuses newer instructions, as
QEMU's `486` model doesn't. They take too long for CI, which only builds.
[Build for DOS](../how-to/retro/build-for-dos.html) has the commands.

## UEFI, with no operating system

A UEFI program is a PE file with the Windows calling convention, so bflat makes it as for Windows
(`--os uefi`), for x64 or arm64. The firmware loads it and hands it a table of its services; there is
no operating system and no C library, so `efi/` supplies the C functions zerocore and `lib/` call, on
top of those services, and musl's math functions. A program gets an 8 MB stack, one thread (fibers
work), files on the volume it was loaded from, and graphics and keys through
[`Uefi`](../reference/uefi.html), which has the same members as `Dos`.
[Build for UEFI](../how-to/platforms/build-for-uefi.html) runs one in QEMU and boots a PC with it.

## The Commodore 64

The 6502 is an 8-bit processor with 16-bit addresses. NativeAOT-LLVM only knows 32-bit and 64-bit
machines, but its output is bitcode, and [llvm-mos](https://llvm-mos.org/) generates 6502 code from
bitcode. `zero-bitcode` rewrites the bitcode for 2-byte pointers in registers, while memory keeps the
32-bit layout (a pointer in memory is a 4-byte slot holding the address and two zero bytes, so every
offset the compiler worked out still holds). Every C function C# imports is bound to a `cs_` name
with 32-bit parameters, since C's `int` is 16 bits there.

A program, its heap and its stack share 50 KB: hello world is 8 KB, arithmetic on `double` alone is
22 KB of software. One thread, no files, the keyboard for input. Tests run the real `.prg` in VICE
and read its output and exit code from outside.
[Build for the Commodore 64](../how-to/retro/build-for-c64.html) has the commands, and
[Fit in 50 KB](../how-to/retro/fit-in-50-kb.html) what each feature costs.

## The Commander X16

The [Commander X16](https://www.commanderx16.com/) is a 65C02 with 38 KB of fixed RAM and banked RAM
beyond it. It uses the C64's road with another memory map: llvm-mos has a `cx16` platform. Code that
doesn't fit the fixed RAM moves into RAM banks by itself. This target is community-maintained: CI's
tests don't run it, and changes to the C64's runtime aren't carried over by themselves.
[Build for the Commander X16](../how-to/retro/build-for-cx16.html) has the details.

## Microcontrollers

A Cortex-M is a 32-bit, little-endian Arm processor, which is what the WebAssembly bitcode already
assumes, so `pico2` (the Raspberry Pi Pico 2's Cortex-M33) and `r4` (the Arduino Uno R4's Cortex-M4)
take the bitcode as it is. `zero-bitcode` puts read-only data in flash, because RAM is the scarce
memory there, and [Arm Toolchain for Embedded](https://github.com/arm/arm-toolchain) compiles and
links it with `arm/runtime.c`. The programs run in QEMU, on a board with the same processor. Output,
input, arguments, files and the exit code reach the host through semihosting, so they test like any
other target. The Pico 2's programs also run on the real board.
[Build for microcontrollers](../how-to/platforms/build-for-microcontrollers.html) has the commands.

## RISC-V

The Pico 2 has two RISC-V cores (Hazard3) beside its two Arm ones. `./build.sh --riscv` builds the
microcontrollers' bitcode for 32-bit RISC-V instead, with clang and picolibc in a Docker image
(`docker/riscv.Dockerfile`), and `./run.sh --riscv` runs it in QEMU. It is in the repository only, and
hasn't run on a real Pico 2's RISC-V cores.
[Build for microcontrollers](../how-to/platforms/build-for-microcontrollers.html#risc-v) has the
commands.

## The GPU (Metal)

A macOS program's kernels, its methods marked `[RuntimeExport("Name")]`, can also run on the GPU of
an Apple Silicon Mac. The same C# is compiled twice: for the CPU as a macOS program, and through the
bitcode road for the GPU, where `zero-bitcode` turns the kernels into AIR, the LLVM dialect Apple's
Metal compiler reads, and Xcode's tools make a library the program carries. Anything a GPU can't run,
such as a call into the runtime or a `double`, is a build error that names it. AIR isn't documented
by Apple, so a new Xcode can break this target.
[Run code on the GPU](../how-to/speed/run-code-on-the-gpu.html) shows how to write and launch
kernels.

## NVIDIA GPUs (CUDA)

The same kernels can be built for NVIDIA GPUs, into a Linux program: `zero-bitcode` rewrites the
bitcode for LLVM's NVPTX backend, LLVM compiles it to PTX, and the program opens CUDA's driver when it
starts, so building needs nothing from NVIDIA. It is experimental: no kernel has run on an NVIDIA GPU
yet.

## .NET

`ZeroTarget=dotnet` builds the same source as an ordinary .NET program, which .NET's runtime and
garbage collector run. There is no native step: the C# compiler's IL is the program. `lib/` is
compiled into it as source, so its `Task`, streams, sockets and `Console` take the place of .NET's,
unless `ZeroDotnetTypes=Net` gives the program .NET's own. The point is .NET's debugger and
profilers, libraries any .NET project can use, and checking that zerocore answers as .NET does: CI
runs the samples on .NET against the same expected output.
[Build for .NET](../how-to/platforms/build-for-dotnet.html) has the details.
