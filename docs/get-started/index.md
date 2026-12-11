---
title: Get started
index: 0
---

# Get started

This site documents zero-mode C#: C# compiled by a fork of [bflat](https://flattened.net/) into small
native programs that carry no .NET runtime and no garbage collector. A program here is C#'s syntax,
type checking and generics, compiled to something the size of a C program: the hello-world sample is
about 12 KB.

The same source builds for many targets:

- **Native Linux**, x64 or arm64. On macOS the compiler runs in a Linux container.
- **macOS on Apple Silicon**, programs that run on the Mac directly, and the **iOS simulator**.
- **Android** on arm64, command-line programs run through adb.
- **Windows x64**, tested under Wine and, in CI, on Windows.
- **WebAssembly** (WASI), run with wasmtime.
- **DOS on a 386**, run under FreeDOS in an emulator, or on old hardware.
- **UEFI**, x64 or arm64: a program the PC's firmware starts with no operating system, run in QEMU
  or booted from a USB stick ([Build for UEFI](../how-to/platforms/build-for-uefi.html)).
- **Microcontrollers**: the Raspberry Pi Pico 2 and the Arduino Uno R4, run in QEMU
  ([Build for microcontrollers](../how-to/platforms/build-for-microcontrollers.html)).
- **.NET**, as an ordinary .NET program, for .NET's debugger and profilers
  ([Build for .NET](../how-to/platforms/build-for-dotnet.html)).

Programs that are small enough also build for a **Commodore 64**, an 8-bit machine with 50 KB for a
program ([Build for the Commodore 64](../how-to/retro/build-for-c64.html)). And a program's kernels can
run on the GPU ([Run code on the GPU](../how-to/speed/run-code-on-the-gpu.html)).

Without a runtime, some of C# is missing, and memory works differently: `new` allocates and nothing
ever frees it, so programs allocate from arenas that they free all at once. The repository's core
library (`zerocore/`) and library (`lib/`) give you strings, collections, input and output on those
terms.

## Where to go

1. [Install with dotnet](install-with-dotnet.html): on Linux, Windows or an Apple Silicon Mac,
   `dotnet new zero` and `dotnet build` make a native program, with nothing to clone, for Linux,
   macOS, Windows, Android, UEFI, the Commodore 64 or a microcontroller. Or
   [install from the repository](install.html), the bflat fork and its prerequisites, which also
   builds for WebAssembly and DOS.
2. [Build your first program](first-program.html) and run it.
3. Run the same program [on WebAssembly](webassembly.html) and [on DOS](dos.html).

Or skip the installing: [run the samples in your browser](browser.html), compiled to WebAssembly from
this site's version of the code.

If you know C# from .NET, [Coming from .NET](../from-dotnet/what-to-use-instead.html) maps what you use there to what
you use here.

Then the [tutorial](../tutorial/index.html) builds a small interactive program step by step, the
[concepts](../concepts/index.html) explain how zero mode works and why, and the
[task guides](../how-to/index.html) answer specific questions.
