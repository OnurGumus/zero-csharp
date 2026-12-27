---
title: Platforms
index: 0
---

# Platforms

You can write a program on one computer and build it for another kind: a Windows program on a Mac, for example, or a
program for a web page, a small circuit board or a Commodore 64. The kind of machine that the program is for is called
its **target**. You choose it with one setting, and most of your source stays the same.

[Desktops, servers and phones](#desktops-servers-and-phones) · [The web](#the-web) ·
[Microcontrollers](#microcontrollers) · [Retro machines](#retro-machines) ·
[Work on the library itself](#work-on-the-library-itself)

## Desktops, servers and phones

| What you want to do | Guide |
|---|---|
| Compare all the targets, and see what works on each | [Targets](targets.html) |
| Build for another system with one command, for several at once, or for an empty Linux container | [Build for another target](build-for-another-target.html). Start here |
| Run the same source as an ordinary .NET program, to use .NET's debugger or profilers | [Build for .NET](build-for-dotnet.html) |
| Run a command-line program on a phone or in the simulator | [Build for Android and the iOS simulator](build-for-android-and-ios.html) |
| Start a program on a PC that has no operating system | [Build for UEFI](build-for-uefi.html) |

To run code on a graphics card, see [Run code on the GPU](../guides/speed/run-code-on-the-gpu.html).

## The web

Your C# or F# program can run in a web browser. It is compiled to **WebAssembly**, a format for compiled programs that
every current browser can run.

| What you want to do | Guide |
|---|---|
| Compile a console program and run it in your terminal or a page | [Build for WebAssembly](web/build-for-webassembly.html) |
| Build a counter with two buttons, entirely in C# or F# | [Make web components](web/make-web-components.html). Start here for a web page |
| Hold the page's data and rules in C#, draw it with JavaScript, and show it before the module loads | [Keep a page's state in C#](web/keep-page-state-in-csharp.html) |
| Get data from the server while the page is open | [Use HttpClient on a web page](web/use-httpclient-on-a-web-page.html) |
| Build a page, a server and a database that share the same rules | [Build a full-stack todo list](web/todomvc.html) |

To write only the server, see [Serve an HTTP API](../guides/network/serve-http.html). To try programs without installing
anything, see [Try the samples in your browser](../get-started/browser.html).

## Microcontrollers

A microcontroller is a small computer on one chip that controls something, such as a lamp or a motor. You can try all of
the first guide in an emulator, without a board.

| What you want to do | Guide |
|---|---|
| Make a program for a Raspberry Pi Pico 2 or an Arduino Uno R4, and run it in an emulator | [Build for microcontrollers](microcontrollers/build-for-microcontrollers.html). Start here |
| Put that program on the board, and see what it prints | [Run on a real Pico 2](microcontrollers/run-on-a-real-pico-2.html) |
| Read a button, light an LED, or let two pieces of work run at the same moment | [Use a Pico 2's pins](microcontrollers/use-pico2-hardware.html) |
| Do something at a steady rate, whatever else the program is doing | [Run code on a timer](microcontrollers/use-timers-and-interrupts.html) |
| Exchange bytes with other parts over wires | [Connect sensors and displays](microcontrollers/connect-sensors-and-displays.html) |
| Find what uses the memory, and limit it | [Fit a program into a board's memory](microcontrollers/fit-a-microcontroller-program.html) |

## Retro machines

You don't need the old machine to try these: each one has an emulator, a program on your PC that behaves like that
computer. If you just want to see C# on an old machine, start with the Commodore 64. It is the one the project tests on
every change.

| Machine | Memory for your program | How you build |
|---|---|---|
| [Commodore 64](c64/build-for-c64.html) (1982) | about 50 KB for code, data and everything else | `dotnet build` |
| [Commander X16](x16/build-for-cx16.html) (a new 8-bit computer) | 38 KB, plus 512 KB or more that is reached a piece at a time | `dotnet build`. This target is community-maintained |
| [DOS on a 386 PC](build-for-dos.html) | 2 MB or more | with a clone of the zero-csharp repository |

**On the Commodore 64**

| What you want to do | Guide |
|---|---|
| Put text, colors and moving pictures on the screen; read the keyboard and the joystick | [Draw and read keys on the C64](c64/draw-on-the-c64.html) |
| Walk through a game that allocates no memory while it is played | [Write a C64 game](c64/write-a-c64-game.html) |
| Know what each C# feature costs in bytes, and make a program smaller | [Fit in 50 KB](c64/fit-in-50-kb.html) |
| Keep data in hidden or added memory, or make a slow program faster | [More memory and more speed on the C64](c64/use-more-c64-memory.html) |

**On the Commander X16**

| What you want to do | Guide |
|---|---|
| Show text, sprites, a scrolling background or a bitmap | [Draw text, sprites, tiles and bitmaps on the X16](x16/draw-on-the-x16.html) |
| Rotate pictures, draw a 3D maze, or choose a fast math function | [Fast graphics and math on the X16](x16/draw-faster-on-the-x16.html) |
| Play notes and recorded sound, or read the date | [Sound, the clock and random numbers on the X16](x16/play-sound-on-the-x16.html) |
| Read and write the SD card | [Use files on the X16](x16/use-files-on-the-x16.html) |
| Store arrays bigger than 38 KB, or build a program that is too big | [Fit big data and big programs on the X16](x16/use-banked-ram-on-the-x16.html) |

## Work on the library itself

[Build from the repository](build-from-the-repository.html) builds with the project's source code. You need this only
for DOS and RISC-V programs, or to change the library.
