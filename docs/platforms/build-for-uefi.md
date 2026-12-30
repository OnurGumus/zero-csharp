---
title: Build for UEFI
index: 9
---

# Build for UEFI

When you switch on a PC, a program that is stored in the machine runs first and then starts
Windows or Linux. That first program is the **firmware**, and on modern PCs it follows a standard
called **UEFI**. The firmware can also start a program of yours, with no operating system on the
machine at all.

On this page you build a C# or F# program for UEFI, run it in an emulator, and then start a real
PC with it. The program is about 16 KB. .NET can't do this, because it needs an operating system.

<a id="build-and-run"></a>

## Build a program

Your project needs no changes. This page uses the `Hello` project from [Your first
program](../get-started/install-with-dotnet.html), which prints one line. Build it with the
target `uefi-x64`, or `uefi-arm64` for a machine with an arm64 processor:

```bash
dotnet build -c Release -p:ZeroTarget=uefi-x64
```

This makes one file, which is the whole program:

```text
bin/Release/zero03/uefi-x64/Hello.efi
```

To always build for UEFI, put the target in the project file:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.29.1">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>uefi-x64</ZeroTarget>   <!-- or uefi-arm64 -->
  </PropertyGroup>
</Project>
```

## Run it in an emulator

`dotnet run` can't start an `.efi` file. QEMU can. It is an emulator: a program that behaves like
a whole PC. Install it with `brew install qemu` on a Mac, or
`sudo apt install qemu-system-x86 ovmf` on Ubuntu.

The PC inside QEMU needs a disk with your program on it. The firmware looks for a program at one
fixed place on a disk, `EFI/BOOT/BOOTX64.EFI`. So make a folder `esp` with that path in it, and
copy the program there:

```bash
mkdir -p esp/EFI/BOOT
cp bin/Release/zero03/uefi-x64/Hello.efi esp/EFI/BOOT/BOOTX64.EFI
```

QEMU also needs a UEFI firmware, which is a file called OVMF. Set `OVMF` to where it is:

| QEMU from | File |
|---|---|
| Homebrew | `/opt/homebrew/share/qemu/edk2-x86_64-code.fd` |
| Ubuntu | the `OVMF_CODE` file of the `ovmf` package |

```bash
OVMF=/opt/homebrew/share/qemu/edk2-x86_64-code.fd
qemu-system-x86_64 -nographic -net none -m 512 \
  -drive if=pflash,format=raw,readonly=on,file=$OVMF \
  -drive format=raw,file=fat:rw:esp
```

The two `-drive` lines give the PC its firmware and its disk. `fat:rw:esp` shows the folder `esp`
as a disk. `-nographic` puts the PC's screen in your terminal, so you see:

```text
Hello from zero-mode!
```

When the program ends, the firmware goes on and shows its setup menu. Press Ctrl+A and then X to
quit QEMU.

**For arm64,** change three things: name the file `BOOTAA64.EFI`, start QEMU with
`qemu-system-aarch64 -M virt -cpu max`, and use the firmware `edk2-aarch64-code.fd` (on Ubuntu,
from the package `qemu-efi-aarch64`).

## Start a real PC with it

1. Format a USB stick as FAT32. This deletes everything on it.
2. Copy the program to `\EFI\BOOT\BOOTX64.EFI` on the stick, or to `BOOTAA64.EFI` in that folder
   for arm64.
3. Turn off **Secure Boot** in the PC's firmware settings. With it on, the firmware starts only
   programs signed with a key that it knows, and yours isn't.
4. Restart the PC and choose the stick in its boot menu.

The output appears on the screen. When the program ends, the firmware goes on with the next thing
it can start, usually the operating system. A program started this way gets no arguments. To give
it some, start it from a UEFI Shell, which is a simple command line that some firmware has.

## Draw, read keys and keep files

`Console` prints text, as everywhere. For the rest, the library has a class
[`Uefi`](../reference/library/uefi.html), which can:

- draw a picture of 320 by 200 pixels in 256 colors, made larger to fill the screen;
- read which keys are pressed;
- read and write files on the disk that the program was started from;
- play tones on the PC speaker, on x64;
- turn the machine off or restart it, with `Shutdown` and `Reboot`.

Apart from the last two, [`Dos`](../reference/library/dos.html) has the same members. So a program
written for one also runs on the other. `Vga`, a small game among the project's samples, chooses
the class once at the top:

<!-- sample: samples/Vga.cs machine -->
```csharp
#if UEFI
using Machine = Uefi;
#else
using Machine = Dos;
#endif
```

The SDK defines the symbol `UEFI` when you build for `uefi-x64` or `uefi-arm64`. (In SDK 0.22.0
an editor didn't see it, and showed the `Dos` line as the active one.) The rest of the game says
`Machine`. For example, this shows one frame. `Draw` fills an array with the colors of the
picture, and `Show` copies it to the screen:

<!-- sample: samples/Vga.cs frame -->
```csharp
Draw(picture, hit);
Machine.WaitFrame();
Machine.Show(picture);
```

[Draw on the VGA screen](build-for-dos.html#draw-on-the-vga-screen) explains the whole game.

**Keys that are held down** work a little differently here. The firmware says when a key is
pressed, but not when it is let go. `KeyDown` therefore treats a key as held until the firmware
stops repeating it, which is about half a second after a single press.

<a id="whats-different"></a>

## Limits

| | On UEFI |
|---|---|
| Threads | One. When you start a thread, it runs to its end before the program goes on. [Fibers](../guides/concurrency/use-fibers.html), which are functions that take turns on one thread, work |
| Stack (the memory for local variables) | 8 MB |
| Other memory | As much as the machine has |
| Files | On the disk that the program was started from. There is no `Directory` class |
| Network and other programs | No sockets, and no [`Process`](../guides/system/start-programs.html) |
| Null references | Not caught: neither a `catch` block nor `Catch.Run` gets them, so test for `null` yourself ([What differs by target](../errors/catch-null-references.html#what-differs-by-target)) |
| Division by zero | Not caught on x64. On arm64 it always throws |
| Checks of a Debug build | Off, unless you turn them on ([SDK properties](../reference/sdk-properties.html#checks-and-reports)) |
| Time | Measured with a counter in the processor. On x64 the program compares it with the firmware's clock when it first needs it |
| `Math` | `Exp`, `Log`, `Pow`, `Sin` and similar functions can differ from Linux's in the last digit, because they come from another C library, musl |
| Calling C | `[DllImport("libc")]` works only for the few functions that the library itself brings. Any other stops the build ([Call C libraries](../guides/libraries/call-c-libraries.html#on-the-other-targets)) |
| Tested | In QEMU, for every change to the library. The automatic tests don't use real PCs |

See also [Build for DOS](build-for-dos.html), and
[Targets](targets.html#uefi-with-no-operating-system) for how this target is
built.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

`./build.sh --uefi` builds the samples into `bin/uefi/<Sample>.efi`, for the machine's own
architecture. `BFLAT_ARCH=x64` or `arm64` chooses one. `./run.sh --uefi` runs a sample in QEMU:

```bash
./build.sh --uefi Vga                # just one
./run.sh --uefi Casts                # prints the output, exits with the program's code
./run.sh --uefi --window Vga         # shows the screen
./run.sh --uefi Quiz < answers.txt   # standard input from a file
./test.sh --uefi                     # every sample
```

It needs QEMU with OVMF (`UEFI_FIRMWARE` names another firmware file), a clang that can build for
Windows, as `--win` does, and Python 3, for `dos/fat16.py`, which makes the disk image.

- **How `run.sh` runs it:** it puts the program on a disk with a `STARTUP.NSH`, which the UEFI
  Shell in OVMF runs. Without `--window`, the program's input, output and errors are files on
  that disk. `run.sh` fills and prints them, and exits with the program's exit code.
- **Time limit:** a run that takes longer than `UEFI_TIMEOUT` seconds (default 300) is stopped
  and exits with 125.
- **Memory:** QEMU gets 1 GB (`UEFI_MEMORY`).
- **Speed:** a program for the Mac's own processor (arm64 on Apple Silicon) runs at full speed
  under Hypervisor.framework. One for the other architecture is emulated, which is much slower.
- **Samples left out:** those that need directories, the network or `Process` (`NOT_UEFI` in
  `build.sh`).
- **Sizes:** `Minimal` is about 11 KB. `Llama`, which holds a language model and tells a story,
  is 1.1 MB.
- **A USB stick:** `scripts/uefi-usb.sh /dev/diskN bin/uefi/Llama.efi` erases the stick at
  `/dev/diskN` (`/dev/sdX` on Linux), makes it a FAT32 disk, and copies the program to
  `\EFI\BOOT\BOOTX64.EFI` (or `BOOTAA64.EFI`). It accepts only an external disk and asks before
  it erases anything.
- **The C side:** `efi/` has the C functions that the library calls on UEFI
  ([Targets](targets.html#uefi-with-no-operating-system)).
