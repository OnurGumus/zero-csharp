---
title: Get started
index: 0
---

# Get started

You can write a native program in C# or F# that runs without .NET or a garbage collector.
If you know how to write a loop and call a function in either language, you're ready for the quiz.

## Start here

1. [Run the first quiz step](../tutorial/print-questions.html). The program runs in
   your browser. Predict what it will print, then try changing the answers in the next step.
2. [Build your first program](first-program.html) when you want to change the code.
   You'll need the [.NET SDK and templates](install-with-dotnet.html) on Linux, Windows
   or an Apple Silicon Mac.
3. [Work through the quiz](../tutorial/index.html). Start with six sums and finish with a
   program that remembers mistakes, prints a report and can play another round.

## What changes without a garbage collector?

Think of a quiz with a million questions. If you read each answer into a fresh string,
by default those million strings stay in memory. Instead you can reuse one small buffer
and copy just the answers you want to keep. The tutorial shows both decisions in code.

If you already write .NET programs, [Coming from .NET](../from-dotnet/index.html)
maps familiar calls to their zero-mode equivalents. The
[memory guide](../concepts/memory.html) explains when to reuse a buffer, make an object
or group allocations in an arena.

## Have a particular target in mind?

[Compare the targets](../concepts/targets.html) or [pick a task guide](../how-to/platforms/index.html).
The SDK can [build for another machine](install-with-dotnet.html#build-for-another-target).
You can also [build for WebAssembly](webassembly.html) with the SDK. For
[DOS](dos.html) and RISC-V, [install from the repository](install.html). To try
other programs without installing anything, [run the samples in your browser](browser.html).

<details class="lesson">
<summary>Which machines can run a zero-mode program?</summary>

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

</details>
