---
title: Retro machines
index: 11
---

# Retro machines

You can write a program in C# or F# and run it on an 8-bit home computer or under DOS. You don't
need the old machine to try it: each one has an emulator, a program on your PC that behaves like
that computer.

| Machine | Memory for your program | How you build |
|---|---|---|
| [Commodore 64](build-for-c64.html) (1982) | about 50 KB for code, data and everything else | `dotnet build` |
| [Commander X16](build-for-cx16.html) (a new 8-bit computer) | 38 KB, plus 512 KB or more that is reached a piece at a time | `dotnet build`. This target is community-maintained |
| [DOS on a 386 PC](build-for-dos.html) | 2 MB or more | with a clone of the zero-csharp repository |

If you just want to see C# on an old machine, start with the Commodore 64. It is the one the
project tests on every change.

## Commodore 64

- [Build for the Commodore 64](build-for-c64.html) makes a first program, runs it in an emulator,
  and lists what works there.
- [Draw and read keys on the C64](draw-on-the-c64.html) puts text, colors and moving pictures on
  the screen, and reads the keyboard and the joystick.
- [Write a C64 game](write-a-c64-game.html) walks through a paddle-and-ball game that allocates no
  memory while it is played.
- [Fit in 50 KB](fit-in-50-kb.html) says what each C# feature costs in bytes and how to make a
  program smaller.
- [Use memory beyond the C64's 50 KB](use-more-c64-memory.html) keeps data in 8 KB of hidden RAM or
  in a memory expansion.
- [Make a C64 program faster](speed-up-a-c64-program.html) says what is slow at 1 MHz and what to do
  about it.

## Commander X16

- [Build for the Commander X16](build-for-cx16.html) makes a first program, runs it in the emulator,
  and explains the machine's memory.
- [Show text, sprites and a mouse pointer on the X16](draw-on-the-x16.html) also reads the keyboard
  and switches screen modes.
- [Scroll a background of tiles on the X16](scroll-tiles-on-the-x16.html) makes the kind of
  background most games have.
- [Draw a bitmap on the X16](draw-bitmaps-on-the-x16.html) draws lines, circles and triangles in 256
  colors.
- [Draw faster on the X16](draw-faster-on-the-x16.html) rotates and scales pictures and draws the
  walls of a 3D maze, with the video chip's help.
- [Play sound on the X16](play-sound-on-the-x16.html) plays notes and recorded sound.
- [Use files on the X16](use-files-on-the-x16.html) reads and writes the SD card.
- [Keep data in the X16's banked RAM](use-banked-ram-on-the-x16.html) stores arrays far bigger than
  38 KB.
- [Fit a large program on the X16](fit-code-on-the-x16.html) explains what the build does with code
  that is too big, and how to help it.
- [Use math on the X16](calculate-on-the-x16.html) compares the speed and accuracy of `Math`,
  `MathF` and a table of sines.
- [Use the clock, random numbers and fibers on the X16](tell-time-on-the-x16.html) covers dates,
  seeds and timers.

## DOS

- [Build for DOS](build-for-dos.html) sets up the tools and runs a program in an emulated 386.
- [Draw on the VGA screen](draw-on-vga.html) animates a picture in 256 colors without flicker.
