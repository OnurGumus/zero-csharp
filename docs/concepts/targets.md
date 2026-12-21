---
title: Targets
index: 5
---

# Targets

You write one program, and the SDK builds it for many machines: desktops and phones, the web,
PCs with no operating system, 8-bit computers, microcontrollers, GPUs, and .NET itself. One
project property picks the machine:

```bash
dotnet build -p:ZeroTarget=win-x64      # bin/Debug/zero03/win-x64/Hello.exe
dotnet build -p:ZeroTarget=uefi-x64     # bin/Debug/zero03/uefi-x64/Hello.efi
dotnet build -p:ZeroTarget=c64          # bin/Debug/zero03/c64/Hello.prg
```

The source stays the same. What changes from machine to machine is what the program finds
there: a file system or none, threads or one processor, 16 GB or 50 KB. This page answers three
questions in three tables: which targets there are, what works on each, and how far each one is
tested. A short section per target follows, with what is special about it and a link to the
page with the commands. [Build for another target](../how-to/platforms/build-for-another-target.html)
shows `ZeroTarget` in a new project, and
[Build for several targets](../how-to/platforms/build-for-several-targets.html) builds for many
at once.

<a id="the-targets-at-a-glance"></a>

## Which targets there are

| Target | `ZeroTarget` | What you get | The SDK builds it on | Docker on a Mac |
|---|---|---|---|---|
| Linux x64, arm64 | `linux-x64`, `linux-arm64` | one executable that uses the system's glibc | any SDK host | no |
| Static Linux x64, arm64 | `linux-musl-x64`, `linux-musl-arm64` | one executable with musl linked in | any SDK host | no |
| macOS, Apple Silicon | `osx-arm64` | a macOS program, macOS 12 or newer | any SDK host | no |
| iOS simulator | `iossimulator-arm64` | a command-line program for the simulator | any SDK host; it runs on an Apple Silicon Mac with Xcode | no |
| Android arm64 | `android-arm64` | a command-line program, no app | any SDK host | no |
| Windows x64 | `win-x64` | a Windows program (`.exe`) | any SDK host | no |
| Windows arm64 | `win-arm64` | a Windows program (`.exe`) | any SDK host | no |
| WebAssembly | `wasm` | a module for WASI runtimes or for a web page | any SDK host | yes |
| DOS, 386 with a 387 | none: repository only | a DOS program | Linux, macOS | yes |
| UEFI x64, arm64 | `uefi-x64`, `uefi-arm64` | an `.efi` file the PC's firmware starts, with no operating system | any SDK host | no |
| Commodore 64 | `c64` | a `.prg` file | any SDK host but Linux arm64 | yes |
| Commander X16 (community) | `cx16` | a program for the X16 | any SDK host but Linux arm64 | yes |
| Raspberry Pi Pico 2 | `pico2` | a `.uf2` for the board, and an `.elf` for QEMU | any SDK host | yes |
| Arduino Uno R4 | `r4` | an `.elf` for QEMU | any SDK host | yes |
| RISC-V (the Pico 2's Hazard3 cores) | none: repository only | a program that runs in QEMU | Linux, macOS | yes |
| GPU kernels, Metal | `osx-arm64` with `ZeroGpu=Metal` | a macOS program that runs its kernels on the GPU | an Apple Silicon Mac with Xcode | yes |
| GPU kernels, CUDA (experimental) | `linux-x64`, `linux-arm64` with `ZeroGpu=Cuda` | a Linux program that runs its kernels on an NVIDIA GPU | any SDK host | no |
| .NET | `dotnet` | an ordinary .NET program | Linux, macOS, Windows x64 and arm64 (.NET SDK 11) | no |

- **The SDK hosts** are Linux x64 and arm64, Windows x64, and Apple Silicon Macs. Windows on
  arm64 runs programs but can't build them yet.
- **Docker on a Mac:** the targets marked "yes" need a second compiler,
  [NativeAOT-LLVM](glossary.html#nativeaot-llvm-and-the-bitcode-targets), which has no build
  for Apple Silicon. On a Mac the SDK runs its Linux build in a container, so Docker (or a
  free alternative) must be running.
- **Repository only** means the target needs a clone of the zero-csharp repository and its
  build script ([Build from the repository](../how-to/platforms/build-from-the-repository.html)): the SDK has no `ZeroTarget` for it.

## What works where

Each target's own page has the details. The iOS simulator runs macOS's code, so it answers as
macOS does.

| Target | Console | Files | Sockets | Fibers | Threads | Faults caught | Debug checks |
|---|---|---|---|---|---|---|---|
| Linux, macOS | yes | yes | yes | yes | yes | after the first `Catch.Run` | on, with page protection |
| Windows | yes | yes | yes | yes | yes | after the first `Catch.Run` | on, with page protection |
| iOS simulator | standard input and output | yes, inside the simulator | yes | yes | yes | after the first `Catch.Run` | on, with page protection |
| Android | standard input and output | yes | yes | yes | yes | after the first `Catch.Run` | on, no page protection |
| WebAssembly | standard input and output | only folders the runtime grants | no | no | one thread | always throws, caught from SDK 0.26.0 | off |
| DOS | screen, keyboard, mouse | yes | no | yes | one thread | always throws | off |
| UEFI | screen and keys | on the volume it was loaded from; no directories | no | yes | one thread | **not caught** | off |
| Commodore 64 | screen, keyboard, a line at a time | no | no | yes | no; no `Parallel.For` | always throws | off |
| Commander X16 | screen and keyboard | SD card or a drive on the serial bus | no | yes | no; no `Parallel.For` | always throws | off |
| Pico 2, Uno R4, RISC-V in QEMU | through the host (semihosting) | in the host's folder | no | yes | one thread | always throws | off |
| Pico 2, the real board | UART0, or USB | no | no | yes | one thread; the second core has an API of its own | always throws | off |
| .NET | yes | yes | yes | each fiber is a thread, one runs at a time | yes | yes, and `catch` blocks run | on, no page protection |

What the columns mean:

- **Fibers** are many functions taking turns on one thread, each with its own stack: the
  library's `Task`, `async` and `await`, timers and channels run on them
  ([fiber](glossary.html#fiber), [Run green threads](../how-to/concurrency/use-fibers.html)).
- **Threads** means `Parallel.For` and `Task.RunOnThread` use the system's threads. Where it says
  "one thread", `Parallel.For` runs the loop on that thread and gives the same answers; on UEFI,
  a thread runs to its end when it is created
  ([Choose threads, fibers or tasks](../how-to/concurrency/run-in-parallel.html)).
- **Faults caught** says whether a null dereference comes back to
  [`Catch.Run`](glossary.html#catch.run) as a `NullReferenceException`. "After the first
  `Catch.Run`" means a fault handler is set up then; before it, the fault ends the program.
  "Always throws" means the compiled code tests for null itself. On WebAssembly the throw
  reaches `Catch.Run` from SDK 0.26.0 on. Earlier versions end the program. An
  integer division by zero is caught the same way on x64, and always throws on arm64. On UEFI neither is caught, except a
  division by zero on arm64, which always throws: check for them yourself
  ([Catch null references and faults](../how-to/errors/catch-null-references.html#what-differs-by-target)).
- **Debug checks** are what a Debug build turns on by default: checks on arenas and collections,
  and page protection, which makes freed arena memory unreadable so a use after free stops the
  program ([debug checks](glossary.html#debug-checks-and-page-protection),
  [Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html#sdk-defaults)).
- **Sockets:** a program that uses them on a system without them fails to link
  ([Use the network](../how-to/network/use-the-network.html#limits)).
- **GPU kernels** run inside a macOS or Linux program, which has that system's column.

## How each target is tested

The repository's tests build the samples for each target, run them, and compare what each
prints with what it should print. They run on every pull request.

| Target | Tests on every pull request | On real hardware |
|---|---|---|
| Linux x64, arm64 | run | yes |
| macOS, Apple Silicon | run | yes |
| iOS simulator | run | simulator only, no device |
| Android arm64 | run, in a container with Android's loader and C library | in the emulator, by hand |
| Windows x64 | run, under Wine and on Windows | yes |
| Windows arm64 | run, on Windows on arm64 | yes, the test machine |
| WebAssembly | run, in wasmtime and Node | in browsers, by hand |
| DOS | built, and checked for instructions a 386 lacks; not run | no |
| UEFI x64, arm64 | run, in QEMU | not by the tests |
| Commodore 64 | run, in VICE | no |
| Commander X16 | the SDK's tests build it; not run | no |
| Raspberry Pi Pico 2 | run, in QEMU | yes, by hand |
| Arduino Uno R4 | run, in QEMU | no |
| RISC-V | run, in QEMU | no |
| GPU kernels, Metal | checked up to Metal's input, not run | yes, by hand |
| GPU kernels, CUDA | checked by NVIDIA's `ptxas`, not run | never run on an NVIDIA GPU |
| .NET | run | yes |

"By hand" means someone ran it once, and nothing checks it again.

## Native Linux

The default Linux targets, `linux-x64` and `linux-arm64`, link the system's GNU C
library (glibc). These are the reference builds for the other targets.
[Your first program](../get-started/install-with-dotnet.html) builds one.

- **Static linking.** For Alpine or a system without a C library,
  [build a static Linux program](../how-to/platforms/build-for-another-target.html#build-a-static-linux-program).
  The SDK links musl into the executable. On x64 this leaves crash traces without frames.
- **Instruction sets come only from the build.** The program doesn't ask the processor what it
  supports, so `Avx2.IsSupported` is `false` unless the project names that instruction set in
  `ZeroInstructionSet` ([Use SIMD](../how-to/speed/use-simd.html)).
- **4 KB pages on arm64.** Programs are linked for a 4 KB maximum page size, which keeps them
  small. They don't load on kernels with 16 KB or 64 KB pages; the repository can build programs
  for those ([below](#in-the-zero-csharp-repository)).

## macOS on Apple Silicon

Any SDK host builds a macOS program: no Mac and no Xcode are needed. The program runs on
macOS 12 or newer, with an ad-hoc signature. Programs start at about 50 KB, because macOS on
arm64 aligns each of a program's segments to 16 KB pages.

## iOS simulator

The program is a console program for the simulator, with no app bundle. `dotnet run` starts it
the way test runners start programs there. Passing in the simulator shows that the code and
iOS's C library work together. It doesn't show the program would run on an iPhone, where only
a signed app runs, inside its own folder, with a 1 MB main-thread stack.
[Build for Android and the iOS simulator](../how-to/platforms/build-for-android-and-ios.html)
has the commands.

## Android

An Android command-line program is a Linux program linked against Android's C library, Bionic.
The Android NDK isn't needed to build it. It is position-independent and aligned for 16 KB
pages, as newer phones need. The tests run the samples in an arm64 Linux container with only
Android's loader and C library; the emulator runs them on Android itself, with its security
rules.
[Build for Android and the iOS simulator](../how-to/platforms/build-for-android-and-ios.html)
has the commands.

## Windows x64 and arm64

A Windows program uses Windows' Universal C runtime. Its command line is turned into arguments
in UTF-8, as on Linux. Text ends lines with `\r\n`, as Windows programs do.

- The SDK builds both from any of its hosts. Building on Windows arm64 itself isn't supported
  yet.
- The tests run every x64 program under Wine and on Windows, with Windows' page heap checking
  every heap access. arm64 programs run on a Windows on arm64 machine, because arm64 Wine crashes
  in a container on Apple Silicon.

## WebAssembly

A WebAssembly module runs in a WASI runtime such as wasmtime, like a command
([WASI](glossary.html#wasi)). A [page module](glossary.html#page-module)
(`ZeroWasmModule=page`) stays loaded in a web page instead, and the page calls its exports
([Make web components](../how-to/web/make-web-components.html)).

- **32-bit pointers**, so structs that hold pointers are smaller.
- **SIMD:** `Vector128<T>` code works, each operation running its C# body element by element;
  C# gets no WebAssembly SIMD instructions. `TensorPrimitives` and the library's `Kernels` call
  SIMD kernels written in C instead, behind `PackedSimd.IsSupported`, which is true in this
  build.
- **One thread, no fibers.**
- **Catching a throw.** From SDK 0.26.0, [`Catch.Run`](../how-to/web/build-for-webassembly.html#exceptions)
  can recover from a managed throw. A module that uses it needs a host with standard
  WebAssembly exception handling (`try_table`).
- **Callbacks into C# or F#.** A page can call the module's `UnmanagedCallersOnly` exports
  once its entry point has returned. The module has one
  [shadow stack](glossary.html#shadow-stack), so a C function it calls can't call back into the
  module while it runs.

[Build for WebAssembly](../how-to/web/build-for-webassembly.html) has the commands and the full
list.

## DOS on a 386

A DOS program runs on a 386 with a 387 (or a 486DX) and 2 MB of memory, under the
[HX DOS extender](https://github.com/Baron-von-Riedesel/HX). It has one thread. C# gets the PC's
screen, keyboard, mouse, speaker and files through the library's `Dos` class. DOS needs the
repository: the SDK doesn't build for it.

After linking, the build checks each program for any instruction a 386 or 387 lacks, and fails
if it finds one. Tests run in the Bochs emulator; they take too long for the pull-request tests,
which only build.
[Build for DOS](../how-to/retro/build-for-dos.html) has the commands.

## UEFI, with no operating system

A UEFI program for x64 or arm64 is started by the PC's firmware, with no operating system and no
C library underneath. It gets an 8 MB stack, one thread (fibers work), files on the volume it was
loaded from, and graphics and keys through [`Uefi`](../reference/uefi.html), which has the same
members as `Dos`. Math functions come from musl.
[Build for UEFI](../how-to/platforms/build-for-uefi.html) runs one in QEMU and boots a PC with
it.

## The Commodore 64

The C64 has an 8-bit processor, the 6502, with 16-bit addresses. A program, its heap and its
stack share 50 KB: hello world is 8 KB, and arithmetic on `double` alone is 22 KB of software.
It has one thread, no files, and the keyboard for input. Tests run the real `.prg` in the VICE
emulator and read its output and exit code from outside.
[Build for the Commodore 64](../how-to/retro/build-for-c64.html) has the commands, and
[Fit in 50 KB](../how-to/retro/fit-in-50-kb.html) what each feature costs.

## The Commander X16

The [Commander X16](https://www.commanderx16.com/) is a 65C02 with 38 KB of fixed RAM and banked
RAM beyond it. It is built like the C64, with another memory map. Code that doesn't fit the fixed
RAM moves into RAM banks by itself. This target is community-maintained: the repository's tests
don't run it, and changes to the C64's runtime aren't carried over by themselves.
[Build for the Commander X16](../how-to/retro/build-for-cx16.html) has the details.

## Microcontrollers

`pico2` builds for the Raspberry Pi Pico 2's Cortex-M33, and `r4` for the Arduino Uno R4's
Cortex-M4. The programs run in QEMU, on an emulated board with the same processor. Output,
input, arguments, files and the exit code reach your machine through
[semihosting](glossary.html#semihosting), so they test like any other target. The Pico 2's
programs also run on the real board.
[Build for microcontrollers](../how-to/platforms/build-for-microcontrollers.html) has the
commands, and [Use a Pico 2's pins and buses](../how-to/platforms/use-pico2-hardware.html) its
hardware.

## RISC-V

The Pico 2 has two RISC-V cores (Hazard3) beside its two Arm ones. The repository builds the
microcontroller programs for 32-bit RISC-V too, and runs them in QEMU. It is in the repository
only, and hasn't run on a real Pico 2's RISC-V cores.
[Build for microcontrollers](../how-to/platforms/build-for-microcontrollers.html#risc-v) has the
commands.

## The GPU (Metal)

A macOS program's kernels, its methods marked `[RuntimeExport("Name")]`, can also run on the GPU
of an Apple Silicon Mac. The same C# is compiled twice: for the CPU as a macOS program, and for
the GPU into a library the program carries. Anything a GPU can't run, such as a call into the
runtime or a `double`, is a build error that names it. Apple doesn't document the format the
build hands to Metal, so a new Xcode can break this target.
[Run code on the GPU](../how-to/speed/run-code-on-the-gpu.html) shows how to write and launch
kernels.

## NVIDIA GPUs (CUDA)

The same kernels can be built for NVIDIA GPUs, into a Linux program, which opens CUDA's driver
when it starts. Building needs nothing from NVIDIA. It is experimental: no kernel has run on an
NVIDIA GPU yet.

## .NET

`ZeroTarget=dotnet` builds the same source as an ordinary .NET program, which .NET's runtime and
garbage collector run. There is no native step: the C# compiler's output is the program. The
library is compiled into it as source, so its `Task`, streams, sockets and `Console` take the
place of .NET's, unless `ZeroDotnetTypes=Net` gives the program .NET's own
([ZeroDotnetTypes](glossary.html#zerodotnettypes)). The point is .NET's debugger and profilers,
libraries any .NET project can use, and checking that the library answers as .NET does: the
tests run the samples on .NET against the same expected output.
[Build for .NET](../how-to/platforms/build-for-dotnet.html) has the details.

## How one source becomes each program

This section explains the build for the curious. Nothing in it is needed to use a target.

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
last step for each ([Build for several targets](../how-to/platforms/build-for-several-targets.html)).

From there, the targets take one of two roads:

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
  [testing table](#how-each-target-is-tested) means each sample runs and its output is compared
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
