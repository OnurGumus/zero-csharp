---
title: Build for Android and the iOS simulator
index: 7
---

# Build for Android and the iOS simulator

On .NET, a C# program for a phone is a MAUI app: an APK or an IPA with a window, a runtime and an app
around your code. A zero program for Android or iOS is something smaller: a **command-line program**,
the kind `adb shell` runs on Android, or a test runner starts in the iOS simulator. There is no APK,
no IPA, no window and no app store here. What you get is a way to run and test the same C# on
Android's and iOS's own C libraries, in a few kilobytes.

| | Android | iOS simulator |
|---|---|---|
| `ZeroTarget` | `android-arm64` | `iossimulator-arm64` |
| Builds on | Linux, Windows x64, Apple Silicon Macs | the same |
| Runs on | a phone or emulator, through adb | the simulator, on an Apple Silicon Mac with Xcode |
| A real device | phones with USB debugging | no: only a signed app runs on an iPhone |

## Android

An `android-arm64` program is built on any machine, as a Linux one is: bflat links it against
Android's C library, Bionic, which the bflat package carries, so the Android NDK isn't needed. It's
position-independent, as Android requires, and aligned for the 16 KB pages of newer phones.

```bash
dotnet build -p:ZeroTarget=android-arm64       # bin/Debug/zero03/android-arm64/Hello
dotnet run -p:ZeroTarget=android-arm64 -- some arguments
```

`dotnet run` copies the program to `/data/local/tmp/zero` on the phone (with USB debugging on) or
emulator that adb finds, where adb may run programs, and runs it there. Its arguments, standard input
and output, and exit code pass through. The program runs in that folder on the device, so a relative
path names a file there, not in the project.

adb comes from `ANDROID_HOME`, or else the folder Android Studio installs it in, or else `PATH`;
`ZeroAdb` names another, and adb's own `ANDROID_SERIAL` picks one of several devices. Without adb or
a device, `dotnet run` says which is missing. On Windows, `dotnet run` passes an argument with a space
in it as two.

## The iOS simulator

An `iossimulator-arm64` program is built the same way as a macOS one, on any machine: iOS runs the
same arm64 code, and the package's lld links it against a list of C functions that names both
systems. On an Apple Silicon Mac with Xcode's iOS platform, `dotnet run` runs it in the simulator that
is booted, or else in the first iPhone simulator, which it boots, through `xcrun simctl spawn`:

```bash
dotnet build -p:ZeroTarget=iossimulator-arm64  # bin/Debug/zero03/iossimulator-arm64/Hello
dotnet run -p:ZeroTarget=iossimulator-arm64 -- some arguments
```

The program starts in the project's folder, as with the other targets, gets its arguments, and its
exit code is `dotnet run`'s. `ZeroIosSimulator` picks a simulator by name (`iPhone 16`) or UDID, and
`ZeroIosMinimum` the oldest iOS it starts on (17.0 by default).

A simulator program is a Mac process with iOS's C library: passing there shows that the code runs on
iOS, not that it fits an iPhone, where only a signed app runs, inside its own folder, with a 1 MB
stack on the main thread.

## What neither has

- **No app, window or touch.** A program reads standard input and writes standard output. For a
  window, see [Make a game window](make-a-game-window.html), which covers the desktops.
- **Programs only.** No native libraries (`NativeLib=Shared`) and no `ZeroGpu`.

## In this repository

`./build.sh --android` and `./build.sh --ios` build the samples, and `./run.sh` runs them:

```bash
./build.sh --android Core     # bin/android/Core
./run.sh --android Core       # on the connected phone or emulator
./build.sh --ios Core         # bin/ios/Core, on a Mac
./run.sh --ios Core           # in the booted simulator, or the first iPhone
```

With no device connected, `./run.sh --android` starts the first virtual device Android Studio made
(`ANDROID_AVD` picks another), without a window. With `ANDROID_RUN=container`, the programs run in an
arm64 Linux container instead, with only Android's loader and C library from `android/sysroot/`:
that is how CI runs them, without an emulator. For iOS, `ios/launch.c`, a small simulator program,
moves to the caller's directory and then becomes the program, since `simctl spawn` starts programs
elsewhere and the simulator has no shell. `IOS_SIMULATOR` picks a simulator. `./test.sh --android` and
`./test.sh --ios` run every sample.

See also: [Targets](../../concepts/targets.html#android).
