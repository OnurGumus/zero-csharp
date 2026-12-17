---
title: Platforms
index: 10
---

# Platforms

- [Build for another target](build-for-another-target.html): `ZeroTarget` builds the same project
  for Windows, WebAssembly, the C64 and the rest; which machines build which targets, and the tools
  some targets download.
- [Build for several targets](build-for-several-targets.html): `ZeroTargets` builds Linux, Windows,
  the C64 and .NET from one `dotnet build`, compiling once for the native ones; one package for zero
  and .NET programs.
- [Build for .NET](build-for-dotnet.html): the same project as an ordinary .NET program, for .NET's
  debugger and profilers, two modes for whose `Task` it gets, libraries any .NET project can use,
  and what differs.
- [Make a game window](make-a-game-window.html): a window, drawing and the keyboard with SDL 3 from
  NuGet, shipping it, and bindings for another C library with `ZeroLinkLibrary`.
- [Build for UEFI](build-for-uefi.html): programs the firmware starts with no operating system, running
  them in QEMU, and booting a real PC from a USB stick.
- [Build for microcontrollers](build-for-microcontrollers.html): the Raspberry Pi Pico 2 and the
  Arduino Uno R4, in QEMU or on a real Pico 2, and RISC-V; what fits in their RAM and flash, and why
  `float` beats `double` there.
- [Use the Pico 2's hardware](use-pico2-hardware.html): pins, buses, timers, PIO, both
  cores and USB, with the names `System.Device.Gpio` uses.
- [Build for Android and the iOS simulator](build-for-android-and-ios.html): command-line programs
  (not MAUI apps) run through adb or `xcrun simctl`, built on any machine.
- [Call C libraries](call-c-libraries.html): `[DllImport]` and `[LibraryImport]` bound when linking,
  with no marshalling; linking a library, and macOS's C functions.
- [Build from the repository](build-from-the-repository.html): a clone of the repository and its
  scripts, for DOS and RISC-V or for working on zero-csharp itself.
