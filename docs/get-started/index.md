---
title: Get started
index: 0
---

# Get started

Zero C# turns a C# or F# program into one small executable file, often tens of kilobytes (a
hello-world program is 12 KB on Linux x64), that runs on a machine of the same kind with no
.NET installed. You build it with the usual .NET commands, `dotnet build` and `dotnet run`.
The same project can also become a WebAssembly module for a browser, a program a PC starts
with no operating system, or a program for a microcontroller or a Commodore 64, as long as it
fits what that machine offers.

A program built this way is called a *zero-mode* program. These pages take you from nothing to
one of your own. You need to know how to write a loop and call a function in C# or F#.

## The biggest difference

An ordinary .NET program has a garbage collector: memory your program no longer uses is freed
for you. A native zero-mode program has none. Start with an ordinary `Main`.
Objects on the default heap live until exit. For repeated work in a Zero SDK
project, try [one temporary scope per iteration](../how-to/memory/temporary-scopes.html).
Keep configuration outside the loop and return just the result you need.

Things your program makes once and keeps until the end cost nothing extra. It matters when
something is made again and again, in a loop. In one test (with SDK 0.17.0), a program that read a million lines with
`Console.ReadLine()` made a million strings and kept them all: it needed 274 MB. The same task
written to read each line into one reused buffer needed 1.7 MB.

So the habits to learn are these: reuse a buffer where you can, copy out only what you need to
keep, and free a whole batch of objects at once when you're done with them (with an
[arena](../concepts/memory.html)). The tutorial teaches them one step at a time.

Two more things differ: `catch` blocks don't run (a `throw` ends the program, unless
[`Catch.Run`](../how-to/errors/recover-from-errors.html) is waiting for it), and there is no
reflection (asking a type about its members while the program runs).
[Zero mode](../concepts/zero-mode.html) shows what changes and what you keep.

## Your path

You need the .NET SDK 10.0.400 or newer (a .NET 11 SDK works too) on Linux (x64 or arm64),
Windows x64 or a Mac with Apple Silicon. Windows on arm64 runs the programs but can't build them yet.

1. **[Make your first program](install-with-dotnet.html).** Install the templates, build a
   program, change it and run the built file on its own, with no .NET.
2. **[Build the quiz](../tutorial/index.html).** A five-step tutorial: a quiz that reads
   answers into one buffer and remembers only the mistakes.
3. **Then go where you need to:** [From .NET](../from-dotnet/index.html) if you're
   moving existing code, [Memory without a GC](../concepts/memory.html) for the full picture,
   or the [task guides](../how-to/index.html) for a particular job.

Not ready to install anything? [Try the samples in your browser](browser.html).
[Steps 1 to 4](../tutorial/print-questions.html) of the quiz tutorial run in the browser too;
step 5 needs the install.

## Building for another machine

Your first program builds for the computer you're on.
[Build for another target](../how-to/platforms/build-for-another-target.html) shows how to
build the same project for Windows, WebAssembly, the Commodore 64 and most other machines,
and [Targets](../concepts/targets.html) compares them and says what each one needs.

<details class="lesson">
<summary>Which machines can run a zero-mode program?</summary>

- **Linux** (x64, arm64), **macOS** on Apple Silicon and **Windows** (x64, arm64).
- **Android** (arm64) and the **iOS simulator**: command-line programs, not apps.
- **WebAssembly**: command-line programs for a WASI runtime such as wasmtime, and modules for
  web pages.
- **UEFI** (x64, arm64): programs the machine's firmware starts with no operating system.
- **Microcontrollers**: the Raspberry Pi Pico 2 and the Arduino Uno R4, in an emulator (QEMU) or on
  a real Pico 2, and the Pico 2's **RISC-V** cores in QEMU.
- **Retro machines**: DOS on a 386 with a 387, the **Commodore 64** (50 KB for program, heap and
  stack; the tests run it in an emulator) and the **Commander X16** (community-maintained; the
  tests build it but don't run it).
- **GPUs**: a program's GPU functions (kernels) on an Apple Silicon Mac's GPU; for NVIDIA GPUs,
  experimental and not yet run on real hardware.
- **.NET** itself, as an ordinary .NET program, for .NET's debugger and profilers.

DOS and RISC-V are built [from the repository](../how-to/platforms/build-from-the-repository.html);
everything else with `dotnet build`. Some targets need more, such as Docker on a Mac:
[Targets](../concepts/targets.html) lists what each one needs.

</details>
