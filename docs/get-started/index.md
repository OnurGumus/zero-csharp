---
title: Get started
index: 0
---

# Get started

Build a C# or F# program that asks your name and greets you. Then run
the executable directly. You need the .NET SDK to build it, but the
computer that runs it needs no .NET installation.

## Run your first program

Use the .NET SDK 10.0.400 or newer on Linux (x64 or arm64), Windows x64
or an Apple Silicon Mac. [Check your setup](install-with-dotnet.html#what-you-need)
or [try a sample in your browser](browser.html).

Pick C# or F# and run these commands in a terminal. Install the templates
once, then create a project called `Hello`.

```bash
dotnet new install ZeroCSharp.Templates
dotnet new zero -o Hello
cd Hello
dotnet run
```

<div class="fs-alt" data-format="bash"></div>

```bash
dotnet new install ZeroCSharp.Templates
dotnet new zero -lang F# -o Hello
cd Hello
dotnet run
```

Type `Ann` and press Enter.

```text
What's your name? Ann
Hello, Ann!
```

Now run the file that `dotnet run` built. On Linux or macOS, run
`./bin/Debug/zero03/Hello`. In Windows PowerShell, run
`.\bin\Debug\zero03\Hello.exe`. This time press Enter without typing
a name. You should see `Hello, world!`.

Open `Program.cs` or `Program.fs`. Find the line that supplies `"world"`,
replace it with `"friend"` and run `dotnet run` again. Press Enter at the
prompt. The new executable greets you with `Hello, friend!`.

<a id="the-biggest-difference"></a>

## What if you greet a thousand people?

The greeting program reads a name into a buffer with room for 64
characters. Once you've printed the greeting, the next name can go in
the same space. That's how the [quiz tutorial](../tutorial/index.html)
reads one answer after another.

Why reuse the buffer? On .NET, the garbage collector can reclaim a
string once you stop using it. In a native Zero program, a new string on
the default heap stays allocated until the program exits. For a program
that greets one person and exits, that makes little difference.

When each turn needs new objects, start with a
[temporary scope](../how-to/memory/temporary-scopes.html). Open it
inside the loop with `Temporary.Open()`. Zero can reuse the objects'
storage at the end of that turn.

## Where to go next

- [Read the greeting program](install-with-dotnet.html#read-it-and-change-it)
  and build a copy you can share.
- [Build the quiz](../tutorial/index.html) to ask questions, check answers
  and show the player which ones they missed.
- [Bring a .NET program to Zero](../from-dotnet/index.html) if you already
  have code you want to run.
- [Explore zero mode](../concepts/zero-mode.html) to see how memory,
  exceptions and reflection work.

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
