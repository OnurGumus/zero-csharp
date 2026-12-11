---
title: Platforms
index: 10
---

# Platforms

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
  Arduino Uno R4, in QEMU; what fits in their RAM and flash, and why `float` beats `double` there.
- [Use the Pico 2's hardware](use-pico2-hardware.html): pins, buses, timers, PIO, both
  cores and USB, with the names `System.Device.Gpio` uses.
- Android and the iOS simulator: command-line programs, run through adb or `xcrun simctl`; see
  [Android](../../get-started/install-with-dotnet.html#android) and
  [The iOS simulator](../../get-started/install-with-dotnet.html#the-ios-simulator).
