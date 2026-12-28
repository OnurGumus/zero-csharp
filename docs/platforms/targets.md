---
title: Targets
index: 1
---

# Targets

A **target** is the kind of machine that a program is built for. You can write one program and build it for a desktop computer, a
phone, a web page, a PC without an operating system, a small circuit board or a computer from 1982. You choose the target with
the property `ZeroTarget`:

```bash
dotnet build -p:ZeroTarget=win-x64      # bin/Debug/zero03/win-x64/Hello.exe
dotnet build -p:ZeroTarget=uefi-x64     # bin/Debug/zero03/uefi-x64/Hello.efi
dotnet build -p:ZeroTarget=c64          # bin/Debug/zero03/c64/Hello.prg
```

Without the property, you get a program for the computer that you are using.

This page is for looking things up. It has three tables, and then a short section for each target:

- [Which targets there are](#which-targets-there-are), and what you need to build for them
- [What works where](#what-works-where): files, network, threads and so on
- [How each target is tested](#how-each-target-is-tested), so that you know how far you can trust it

To build for another machine for the first time, read [Build for another
target](build-for-another-target.html). It goes through one example. [Build for several
targets](build-for-another-target.html#build-for-several-targets) makes many versions with one command.

<a id="the-targets-at-a-glance"></a>

## Which targets there are

"Any SDK host" means every computer on which you can use the Zero SDK: Linux (x64 and arm64), Windows x64, and Macs with Apple
Silicon.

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
| GPU kernels, CUDA | `linux-x64`, `linux-arm64` with `ZeroGpu=Cuda` | a Linux program that runs its kernels on an NVIDIA GPU | any SDK host | no |
| .NET | `dotnet` | an ordinary .NET program | Linux, macOS; Windows x64 and arm64 with a Zero SDK newer than 0.27.0 (all need the .NET SDK 11) | no |

- **Windows on arm64** can run zero programs, but you can't build native programs on it yet.
- **Docker on a Mac:** the targets marked "yes" need [a second
  compiler](../reference/glossary.html#nativeaot-llvm-and-the-bitcode-targets), which doesn't exist for Apple Silicon. On a Mac, the SDK
  runs the Linux version of it in a container. So Docker, or a free alternative, must be running.
- **Repository only** means the target needs a clone of the zero-csharp repository and its
  build script ([Build from the repository](build-from-the-repository.html)): the SDK has no `ZeroTarget` for it.
- **glibc and musl** are two versions of the C library, which every Linux program needs. Most systems have glibc installed. With
  musl, the library is inside your program, so nothing has to be installed.

## What works where

The words at the top of the columns are explained below the table. Each target's own page has the details.

| Target | Console | Files | Sockets | Fibers | Threads | Null reference caught | Debug checks |
|---|---|---|---|---|---|---|---|
| Linux, macOS | yes | yes | yes | yes | yes | yes | on, with page protection |
| Windows | yes | yes | yes | yes | yes | yes | on, with page protection |
| iOS simulator | standard input and output | yes, inside the simulator | yes | yes | yes | yes | on, with page protection |
| Android | standard input and output | yes | yes | yes | yes | yes | on, no page protection |
| WebAssembly | standard input and output | only folders the runtime grants | no | no | one thread | yes, from SDK 0.26.0 | off |
| DOS | screen, keyboard, mouse | yes | no | yes | one thread | yes | off |
| UEFI | screen and keys | on the volume it was loaded from; no directories | no | yes | one thread | **no** | off |
| Commodore 64 | screen, keyboard, a line at a time | no | no | yes | no; no `Parallel.For` | yes | off |
| Commander X16 | screen and keyboard | SD card or a drive on the serial bus | no | yes | no; no `Parallel.For` | yes | off |
| Pico 2, Uno R4, RISC-V in QEMU | through the host (semihosting) | in the host's folder | no | yes | one thread | yes | off |
| Pico 2, the real board | UART0, or USB | no | no | yes | one thread; the second core has an API of its own | yes | off |
| .NET | yes | yes | yes | each fiber is a thread, one runs at a time | yes | yes | on, no page protection |

What the columns mean:

- **Files** and **Sockets** say whether you can read and write files, and use the network. A program that uses sockets on a target
  without them stops the build with a link error ([Use the network](../guides/network/use-the-network.html#limits)).
- **Fibers** are functions that take turns on one thread. Async methods use them to wait, and so do timers and channels. On
  WebAssembly, the only target without fibers, timers and channels don't work, and an async method runs only [as long as it never
  has to wait](../guides/concurrency/use-async-and-await.html#limits) ([Use fibers](../guides/concurrency/use-fibers.html)).
- **Threads** means `Parallel.For` and `Task.RunOnThread` use the system's threads. Where it says
  "one thread", `Parallel.For` runs the loop on that thread and gives the same answers; on UEFI,
  a thread runs to its end when it is created
  ([Run a loop on every processor](../guides/concurrency/use-threads.html#run-a-loop-on-every-processor)).
- **Null reference caught** says what happens when your code uses a null reference inside
  a `try` or [`Catch.Run`](../reference/glossary.html#catch.run). With "yes" you get a `NullReferenceException`, and the program can go on. **On UEFI nothing
  notices the mistake**, so the program goes on with wrong data or crashes. Test for null yourself there. Dividing a whole number by
  zero is the same, except that UEFI on arm64 does notice it
  ([Catch null references and faults](../errors/catch-null-references.html#what-differs-by-target)).
- **Debug checks** says whether a Debug build looks for mistakes with memory while the program runs. **Page protection** makes
  freed arena memory unreadable, so a program that still uses it stops at once, and doesn't go on with wrong data ([debug checks](../reference/glossary.html#debug-checks-and-page-protection),
  [Catch arena mistakes](../memory/checks/catch-arena-mistakes.html#sdk-defaults)).
- **GPU kernels** run inside a macOS or Linux program, which has that system's column.

## How each target is tested

Every change to Zero is tested before it is accepted. The tests build the sample programs that work on each target, run them, and
compare what they print with what they should print. For most small machines they use an **emulator**: a program that behaves
like the other machine. The last column says whether the samples also ran on the real thing.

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
| GPU kernels, CUDA | checked by NVIDIA's `ptxas`, not run | yes, by hand on an NVIDIA A40 (Linux x64) |
| .NET | run | yes |

"By hand" means that someone tried it, but it isn't tried again after each change. wasmtime and Node run WebAssembly outside a
browser. Wine runs Windows programs on Linux, QEMU emulates PCs and boards, and VICE emulates the Commodore 64.

## Native Linux

The default Linux targets, `linux-x64` and `linux-arm64`, link the system's GNU C
library (glibc). These are the reference builds for the other targets.
[Your first program](../get-started/install-with-dotnet.html) builds one.

- **Static linking.** For Alpine or a system without a C library,
  [build a static Linux program](build-for-another-target.html#build-a-static-linux-program).
  The SDK links musl into the executable. On x64 this leaves crash traces without frames.
- **Instruction sets come only from the build.** The program doesn't ask the processor what it
  supports, so `Avx2.IsSupported` is `false` unless the project names that instruction set in
  `ZeroInstructionSet` ([Use SIMD](../guides/speed/use-simd.html#use-simd)).
- **4 KB pages on arm64.** Programs are linked for a 4 KB maximum page size, which keeps them
  small. They don't load on kernels with 16 KB or 64 KB pages; the repository can build programs
  for those ([In the zero-csharp repository](../reference/how-a-project-builds.html#in-the-zero-csharp-repository)).

## macOS on Apple Silicon

Any SDK host builds a macOS program: no Mac and no Xcode are needed. The program runs on
macOS 12 or newer, with an ad-hoc signature. Programs start at about 50 KB, because macOS on
arm64 aligns each of a program's segments to 16 KB pages.

## iOS simulator

The program is a console program for the simulator, with no app bundle. `dotnet run` starts it
the way test runners start programs there. Passing in the simulator shows that the code and
iOS's C library work together. It doesn't show the program would run on an iPhone, where only
a signed app runs, inside its own folder, with a 1 MB main-thread stack.
[Build for Android and the iOS simulator](build-for-android-and-ios.html)
has the commands.

## Android

An Android command-line program is a Linux program linked against Android's C library, Bionic.
The Android NDK isn't needed to build it. It is position-independent and aligned for 16 KB
pages, as newer phones need. The tests run the samples in an arm64 Linux container with only
Android's loader and C library; the emulator runs them on Android itself, with its security
rules.
[Build for Android and the iOS simulator](build-for-android-and-ios.html)
has the commands.

## Windows x64 and arm64

A Windows program uses Windows' Universal C runtime. Its command line is turned into arguments
in UTF-8, as on Linux. Text ends lines with `\r\n`, as Windows programs do.

- For zero's sockets, the oldest supported Windows release is **Windows 10 version 2004**.
  This applies to native programs and to `ZeroTarget=dotnet` with zero's sockets.
  That is when [WSAPoll](https://learn.microsoft.com/en-us/windows/win32/api/winsock2/nf-winsock2-wsapoll)
  began reporting failed TCP connections with the events the scheduler waits for.
  On earlier releases, a refused connection without a deadline may wait forever.
  `ZeroDotnetTypes=Net` uses .NET's own sockets.
- The SDK builds both from any of its hosts. Building on Windows arm64 itself isn't supported
  yet.
- The tests run every x64 program under Wine and on Windows, with Windows' page heap checking
  every heap access. arm64 programs run on a Windows on arm64 machine, because arm64 Wine crashes
  in a container on Apple Silicon.

## WebAssembly

A WebAssembly module runs in a WASI runtime such as wasmtime, like a command
([WASI](../reference/glossary.html#wasi)). A [page module](../reference/glossary.html#page-module)
(`ZeroWasmModule=page`) stays loaded in a web page instead, and the page calls its exports
([Make web components](web/make-web-components.html)).

- **32-bit pointers**, so structs that hold pointers are smaller.
- **SIMD:** `Vector128<T>` code works, each operation running its C# body element by element;
  C# gets no WebAssembly SIMD instructions. `TensorPrimitives` and the library's `Kernels` call
  SIMD kernels written in C instead, behind `PackedSimd.IsSupported`, which is true in this
  build.
- **One thread, no fibers.**
- **Catching a throw.** A module with a `try`, `using` or `Catch.Run` needs a host with standard WebAssembly
  exception handling (`try_table`) ([Exceptions](web/build-for-webassembly.html#exceptions)).
- **Callbacks into C# or F#.** A page can call the module's `UnmanagedCallersOnly` exports
  once its entry point has returned. The module has one
  [shadow stack](../reference/glossary.html#shadow-stack), so a C function it calls can't call back into the
  module while it runs.

[Build for WebAssembly](web/build-for-webassembly.html) has the commands and the full
list.

## DOS on a 386

A DOS program runs on a 386 with a 387 (or a 486DX) and 2 MB of memory, under the
[HX DOS extender](https://github.com/Baron-von-Riedesel/HX). It has one thread. C# gets the PC's
screen, keyboard, mouse, speaker and files through the library's `Dos` class. DOS needs the
repository: the SDK doesn't build for it.

The build fails if the program contains an instruction that a 386 or 387 doesn't have.
[Build for DOS](build-for-dos.html) has the commands.

## UEFI, with no operating system

A UEFI program for x64 or arm64 is started by the PC's firmware, with no operating system and no
C library underneath. It gets an 8 MB stack, one thread (fibers work), files on the volume it was
loaded from, and graphics and keys through [`Uefi`](../reference/library/uefi.html), which has the same
members as `Dos`. Math functions come from musl.
[Build for UEFI](build-for-uefi.html) runs one in QEMU and boots a PC with
it.

## The Commodore 64

The C64 has an 8-bit processor, the 6502, with 16-bit addresses. A program, its heap and its
stack share 50 KB: hello world is 8 KB, and arithmetic on `double` alone is 22 KB of software.
It has one thread, no files, and the keyboard for input. Tests run the real `.prg` in the VICE
emulator and read its output and exit code from outside.
[Build for the Commodore 64](c64/build-for-c64.html) has the commands, and
[Fit in 50 KB](c64/fit-in-50-kb.html) what each feature costs.

## The Commander X16

The [Commander X16](https://www.commanderx16.com/) is a 65C02 with 38 KB of fixed RAM and banked
RAM beyond it. It is built like the C64, with another memory map. Code that doesn't fit the fixed
RAM moves into RAM banks by itself. This target is community-maintained: the repository's tests
don't run it, and changes to the C64's runtime aren't carried over by themselves.
[Build for the Commander X16](x16/build-for-cx16.html) has the details.

## Microcontrollers

`pico2` builds for the Raspberry Pi Pico 2's Cortex-M33, and `r4` for the Arduino Uno R4's
Cortex-M4. The programs run in QEMU, on an emulated board with the same processor. Output,
input, arguments, files and the exit code reach your machine through
[semihosting](../reference/glossary.html#semihosting), so they test like any other target. The Pico 2's
programs also run on the real board.
[Build for microcontrollers](microcontrollers/build-for-microcontrollers.html) has the
commands, and [Use a Pico 2's pins and buses](microcontrollers/use-pico2-hardware.html) its
hardware.

## RISC-V

The Pico 2 has two RISC-V cores (Hazard3) beside its two Arm ones. The repository builds the
microcontroller programs for 32-bit RISC-V too, and runs them in QEMU. It is in the repository
only, and hasn't run on a real Pico 2's RISC-V cores.
[Build for microcontrollers](microcontrollers/build-for-microcontrollers.html#risc-v) has the
commands.

## The GPU (Metal)

A macOS program's kernels, its methods marked `[RuntimeExport("Name")]`, can also run on the GPU
of an Apple Silicon Mac. Anything a GPU can't run, such as a call into the
runtime or a `double`, is a build error that names it. Apple doesn't document the format the
build hands to Metal, so a new Xcode can break this target.
[Run code on the GPU](../guides/speed/run-code-on-the-gpu.html) shows how to write and launch
kernels.

## NVIDIA GPUs (CUDA)

The same kernels can be built for NVIDIA GPUs, into a Linux program, which opens CUDA's driver
when it starts. Building needs nothing from NVIDIA. The [CUDA examples](../guides/speed/run-code-on-the-gpu.html#run-on-nvidia-gpus)
passed on an NVIDIA A40 with Linux x64. Linux ARM64 execution remains untested.

## .NET

`ZeroTarget=dotnet` builds the same source as an ordinary .NET program, which runs with .NET's garbage collector. Use it for .NET's
debugger and profilers, to compare results, and to make libraries that any .NET project can call.
[Build for .NET](build-for-dotnet.html) has the details.

<a id="how-one-source-becomes-each-program"></a>
<a id="the-shared-first-step"></a>
<a id="how-each-target-is-built"></a>
<a id="in-the-zero-csharp-repository"></a>

## See also

- [How each target is built](../reference/how-a-project-builds.html#how-each-target-is-built): the compilers and linkers behind each target.
- [Limits](../from-dotnet/limits.html): what doesn't work as in .NET on any target.
