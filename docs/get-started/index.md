---
title: Get started
index: 0
---

# Get started

Zero C# turns a C# or F# program into one small file that runs without .NET. You write the code in the
language you know and build it with `dotnet build`. The result is a **native program**: the computer
runs it directly, and nobody has to install .NET first.

These pages take you from nothing to a program of your own:

1. **[Your first program](install-with-dotnet.html).** Check the .NET SDK, make a project, run it, change it,
   and copy the finished program to another computer. Start here.
2. **[The quiz tutorial](tutorial/index.html).** Build a small game in five steps, and learn how a program
   uses memory when there is no garbage collector.

If you want to look before you install anything, [run the samples in your browser](browser.html).

After that, go where your work is:

| You want to | Read |
|---|---|
| Move a .NET program that you already have | [From .NET](../from-dotnet/index.html) |
| Write a program that runs for a long time, such as a server | [Memory](../memory/index.html). If you read only one more page, read this one |
| Do one thing: read a file, answer a web request, use a database | [Guides](../guides/index.html) |
| Go on after a failure, debug a program, or find mistakes while you build | [Errors and checks](../errors/index.html) |
| Write F# | [F#](../fsharp/index.html) |
| Build for the web, a microcontroller, a phone or a Commodore 64 | [Platforms](../platforms/index.html) |
| Look up a message, a setting, a word or a class | [Reference](../reference/index.html) |

Every section starts with a page that explains the topic and lists all of its guides. To read a section from start to
end, use the **Next** link at the bottom of each page.

## What you need

To build programs you need the **.NET SDK 10.0.400 or newer** on one of these computers:

- Linux, x64 or arm64
- Windows, x64
- a Mac with Apple Silicon

You don't need a C compiler or any other tool. The first build downloads what it needs from NuGet, .NET's
package site.

To run a finished program you need none of this, not even .NET.

<a id="the-biggest-difference"></a>

## The biggest difference from .NET

Most of your C# or F# works as before: classes, records, lists, dictionaries, LINQ, `async`. What is missing
is the .NET runtime, the part that works in the background while a .NET program runs. We call this way of
building **zero mode**. You will notice it most in how memory is used.

On .NET, the garbage collector looks for objects that your program doesn't use any more, and removes them.
In zero mode there is no garbage collector. An object you make with `new`, or a string you make with `+`,
normally stays in memory until the program ends.

For many programs this changes nothing. A program that asks a name, prints a greeting and ends uses very
little memory, and the operating system takes all of it back at the end. It matters when a program does the
same work again and again. This loop makes 1,000 strings, and in zero mode all of them are still in memory
after the loop:

```csharp no-sample
for (int i = 0; i < 1000; i++)
{
    string line = "Hello, " + names[i % 2];
    total += line.Length;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, run by hand with SDK 0.27.0 inside a complete program"
for i in 0 .. 999 do
    let line = "Hello, " + names[i % 2]
    total <- total + line.Length
```

There are two simple ways to avoid this, and the quiz tutorial teaches both:

- Use the same piece of memory again, instead of making a new object each time.
- Mark the work inside the loop as temporary, with a [temporary scope](../memory/temporary/temporary-scopes.html).
  Its memory is then used again in the next pass.

One other thing works differently from .NET: most of reflection is missing.
[Zero mode](zero-mode.html) explains both, with what to use instead.

## Where a program can run

Without any extra setting, `dotnet build` makes a program for the computer you are on. The same project can
also be built for other machines. You choose the machine, called the **target**, with one option, as
[Build for another target](../platforms/build-for-another-target.html) shows.

| Target | What you can build |
|---|---|
| Linux (x64, arm64), Windows (x64, arm64), macOS on Apple Silicon | command-line programs |
| Android (arm64), the iOS simulator | command-line programs, not apps |
| WebAssembly | programs for a WebAssembly runtime such as wasmtime, and modules for web pages |
| UEFI (x64, arm64) | programs that the computer starts directly, with no operating system |
| Raspberry Pi Pico 2, Arduino Uno R4 | microcontroller programs, run in an emulator (QEMU) or on a real Pico 2 |
| Commodore 64, Commander X16 | programs for old and new 8-bit computers. The Commodore 64 has 50 KB for the program and all its data. The X16 target is maintained by the community; the tests build it but don't run it |
| DOS on a 386 with a 387 | command-line programs |
| GPUs | functions that run on the graphics chip of an Apple Silicon Mac. NVIDIA support is experimental and hasn't been run on real hardware yet |
| .NET itself | an ordinary .NET program, to use .NET's debugger and profilers |

DOS and the Pico 2's RISC-V processor cores can only be built
[from the repository](../platforms/build-from-the-repository.html), not with `dotnet build`. Some
targets need more tools, such as Docker on a Mac. [Targets](../platforms/targets.html) compares them all and
lists what each one needs.
