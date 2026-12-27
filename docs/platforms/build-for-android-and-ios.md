---
title: Build for Android and the iOS simulator
index: 10
---

# Build for Android and the iOS simulator

You can run your C# or F# code on an Android phone or in the iOS simulator, to check that it
works there. What you build is a **command-line program**: it reads text and prints text, as in a
terminal. It isn't an app. There is no window, no icon, and nothing for an app store. If you need
an app, use .NET MAUI.

At the end of this page you will have run a program on a phone, or in the simulator, with
`dotnet run`.

| | Android | iOS simulator |
|---|---|---|
| Name of the target | `android-arm64` | `iossimulator-arm64` |
| You can build it on | Linux, Windows x64, a Mac with Apple Silicon | the same |
| You can run it on | a phone or an emulator | a Mac with Apple Silicon and Xcode |
| A real device | yes, with USB debugging on | no: an iPhone runs only signed apps |

The examples use a project named `Hello`, from [Your first
program](../get-started/install-with-dotnet.html). It needs no changes.

## Run a program on Android

`dotnet run` reaches the phone through **adb**, a tool of Google's that copies files to a device
and starts programs on it. Get two things ready:

1. **Install adb.** Android Studio brings it. Without Android Studio, install Google's [platform
   tools](https://developer.android.com/tools/releases/platform-tools). You don't need the
   Android NDK, Google's kit for C programs.
2. **Connect a device.** Turn on USB debugging in the phone's developer options and connect it
   with a cable, or start an emulator in Android Studio. `adb devices` lists what it found.

Then run the program. Anything after `--` goes to the program as its arguments:

```bash
dotnet run -p:ZeroTarget=android-arm64 -- some arguments
```

The program's output appears in your terminal, its input comes from your keyboard, and its exit
code becomes the exit code of `dotnet run`.

`dotnet run` copies the program to the folder `/data/local/tmp/zero` on the device, where Android
lets adb start programs, and the program runs in that folder. So a file name without a path means
a file on the phone, and not one in your project.

To build without running, use `dotnet build` with the same property. The program is then
`bin/Debug/zero03/android-arm64/Hello`.

### When it doesn't start

| What happens | What to do |
|---|---|
| "there's no adb" | Install it, or put its path in the property `ZeroAdb`. The build looks in `ANDROID_HOME`, then in Android Studio's folder, then on `PATH` |
| "adb found no Android device to run on" | Connect a phone with USB debugging on, or start an emulator |
| Several devices are connected | Set the environment variable `ANDROID_SERIAL` to one of the names that `adb devices` prints |
| On Windows, an argument with a space in it arrives as two | This is a known limit of `dotnet run` for Android on Windows |

## Run a program in the iOS simulator

This needs a Mac with Apple Silicon and Xcode, with Xcode's iOS platform installed:

```bash
dotnet run -p:ZeroTarget=iossimulator-arm64 -- some arguments
```

The program runs in the simulator that is open. If none is open, `dotnet run` starts the first
iPhone simulator that it finds. Arguments and the exit code work as on Android. The program
starts in your project's folder, so it can open the files there.

Two properties change which simulator it is:

| Property | What it does | Default |
|---|---|---|
| `ZeroIosSimulator` | Chooses a simulator by its name, such as `iPhone 16`, or by its UDID | the open one, or else the first iPhone |
| `ZeroIosMinimum` | Sets the oldest iOS version the program starts on | `17.0` |

You can build the program on Linux or Windows too, with `dotnet build`, and copy it to a Mac. It
is `bin/Debug/zero03/iossimulator-arm64/Hello`.

**What a successful run tells you.** It shows that your code works with iOS's C library. It
doesn't show that the code would work in an app on an iPhone. There it would run inside its own
folder, and its main thread would have a stack of only 1 MB. The stack is the memory for the
local variables of the methods that are running.

## Limits

- **No window and no touch.** For a window on Windows, macOS or Linux, see [Make a game
  window](../guides/libraries/make-a-game-window.html).
- **Programs only.** You can't build a native library (`NativeLib=Shared`) for these targets, or
  run code on the phone's graphics processor (`ZeroGpu`).

## How it works

An Android program is built like a Linux one, but it uses Bionic, Android's C library. The
compiler's package has what it needs of Bionic. The program can be loaded at any address, as
Android requires, and it works on newer phones that use memory pages of 16 KB.

A simulator program is built like a macOS one, because the simulator runs the same arm64 code as
the Mac. Xcode's tool `simctl` starts it.

[Targets](targets.html#android) says how both are tested.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

`./build.sh --android` and `./build.sh --ios` build the samples, and `./run.sh` runs them:

```bash
./build.sh --android Core     # bin/android/Core
./run.sh --android Core       # on the connected phone or emulator
./build.sh --ios Core         # bin/ios/Core, on a Mac
./run.sh --ios Core           # in the booted simulator, or the first iPhone
```

`./test.sh --android` and `./test.sh --ios` run every sample.

- **Without a device,** `./run.sh --android` starts the first virtual device that Android Studio
  made, without a window. `ANDROID_AVD` picks another.
- **Without an emulator,** set `ANDROID_RUN=container`. The programs then run in an arm64 Linux
  container that has only Android's loader and C library, from `android/sysroot/`. CI runs them
  this way.
- **For iOS,** `IOS_SIMULATOR` picks a simulator. `simctl spawn` starts programs in another
  folder, and the simulator has no shell. So `ios/launch.c`, a small simulator program, moves to
  the caller's folder and then becomes the program.
