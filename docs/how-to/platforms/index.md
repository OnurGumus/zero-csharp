---
title: Platforms
index: 10
---

# Platforms

You can write a program on one computer and build it for another kind: a Windows program on a
Mac, for example, or a program for a phone or a small circuit board. The kind of machine that the
program is for is called its **target**. These guides show how to choose it, and how to use what
each machine has.

## Choose where the program runs

- [Build for another target](build-for-another-target.html): make a program for another system
  with one command, and see the list of all the targets.
- [Build for several targets](build-for-several-targets.html): list the targets in the project
  file, so that one `dotnet build` makes every version that you give to people.
- [Build a static Linux program](build-a-static-linux-program.html): make one file that also runs
  on Alpine Linux and in an empty container.
- [Build for .NET](build-for-dotnet.html): run the same source as an ordinary .NET program, for
  example to use .NET's debugger or profilers.
- [What is different on .NET](differences-on-dotnet.html): see what you can't test in that build.

## Build for a particular machine

- [Build for Android and the iOS simulator](build-for-android-and-ios.html): run a command-line
  program on a phone or in the simulator, to test your code there.
- [Build for UEFI](build-for-uefi.html): start a program on a PC that has no operating system.
- [Build for microcontrollers](build-for-microcontrollers.html): make a program for a Raspberry
  Pi Pico 2 or an Arduino Uno R4, and run it in an emulator.
- [Run on a real Pico 2](run-on-a-real-pico-2.html): put that program on the board, and see what
  it prints.

Once a program runs on a board, these pages show what else it can do:

- [Use a Pico 2's pins and buses](use-pico2-hardware.html): read a button and light an LED.
- [Run code on a timer](use-timers-and-interrupts.html): do something at a steady rate, whatever
  else the program is doing.
- [Connect sensors and displays](connect-sensors-and-displays.html): exchange bytes with other
  parts over wires.
- [Use the Pico 2's second core](use-the-second-core.html): let two pieces of work run at the
  same moment.
- [Fit a program into a board's memory](fit-a-microcontroller-program.html): find what uses the
  memory, and limit it.

WebAssembly has its own group, [The web](../web/index.html). DOS, the Commodore 64 and the
Commander X16 are in [Retro machines](../retro/index.html).

## Use code written in C

- [Call C libraries](call-c-libraries.html): call a function of the system or of a library
  written in C.
- [Write bindings for a C library](write-bindings.html): wrap a whole C library in C# methods,
  and share it as a package.
- [Make a game window](make-a-game-window.html): open a window, draw in it and read the keyboard.

## Work on the library itself

- [Build from the repository](build-from-the-repository.html): build with the project's source
  code. You need this only for DOS and RISC-V programs, or to change the library.
