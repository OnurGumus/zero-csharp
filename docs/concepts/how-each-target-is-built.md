---
title: How each target is built
index: 11
---

# How each target is built

This page is for the curious. It explains how the same C# or F# source becomes a Windows program, a WebAssembly module or a
program for a Commodore 64. You don't need any of it to use a target: [Targets](targets.html) lists them, and [How a project
builds](how-a-project-builds.html) explains what `dotnet build` does on your computer.

Three words come up often. **IL** is what the C# and F# compilers write: instructions for no real processor. A **linker** joins the
compiled pieces of a program into one file. A program is compiled **ahead of time** when it is turned into machine code during the
build, and not while it runs.

## The shared first step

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

## How each target is built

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
  [testing table](targets.html#how-each-target-is-tested) means each sample runs and its output is compared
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
