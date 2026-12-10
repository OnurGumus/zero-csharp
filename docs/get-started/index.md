---
title: Get started
index: 0
---

# Get started

This site documents zero-mode C#: C# compiled by a fork of [bflat](https://flattened.net/) into small
native programs that carry no .NET runtime and no garbage collector. A program here is C#'s syntax,
type checking and generics, compiled to something the size of a C program: the hello-world sample is
about 12 KB on Linux x64.

The same source builds for many targets:

- **Linux** (x64, arm64), **macOS** on Apple Silicon and **Windows** (x64, arm64).
- **Android** (arm64) and the **iOS simulator**: command-line programs, not apps.
- **WebAssembly**: WASI programs run with wasmtime, and modules for web pages.
- **UEFI** (x64, arm64): programs the PC's firmware starts with no operating system.
- **Microcontrollers**: the Raspberry Pi Pico 2 and the Arduino Uno R4, in QEMU or on a real Pico 2,
  and 32-bit **RISC-V**.
- **Retro machines**: DOS on a 386, the **Commodore 64** (50 KB for program, heap and stack) and the
  **Commander X16** (community-maintained).
- **GPUs**: a program's kernels on an Apple Silicon Mac's GPU, and, experimentally, NVIDIA's.
- **.NET** itself, as an ordinary .NET program, for .NET's debugger and profilers.

[Targets](../concepts/targets.html) has the full table: what each needs and how it is tested.

Without a runtime, some of .NET is missing, and memory works differently. `new`, `List<T>` and
string concatenation work as in .NET, but nothing ever frees what they make: the program leaks. For
a short program that's fine. When it matters, arenas free many allocations at once. The repository's
core library (`zerocore/`) and library (`lib/`) give you strings, collections, input and output on
those terms.

## Where to go

1. [Install with dotnet](install-with-dotnet.html): on Linux, Windows or an Apple Silicon Mac,
   `dotnet new zero` and `dotnet build` make a native program, with nothing to clone, for every
   target but DOS and RISC-V. Or [install from the repository](install.html), the bflat fork and its
   prerequisites, which builds those too.
2. [Build your first program](first-program.html) and run it.
3. Run the same program [on WebAssembly](webassembly.html) and [on DOS](dos.html).

Or skip the installing: [run the samples in your browser](browser.html), compiled to WebAssembly from
this site's version of the code.

If you know C# from .NET, [From .NET](../from-dotnet/index.html) maps what you use there to what
you use here.

Then the [tutorial](../tutorial/index.html) builds a small interactive program step by step, the
[concepts](../concepts/index.html) explain how zero mode works and why, and the
[task guides](../how-to/index.html) answer specific questions.
