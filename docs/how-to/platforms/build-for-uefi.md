---
title: Build for UEFI
index: 4
---

# Build for UEFI

UEFI is the firmware of a modern PC: the code that runs when the machine is switched on, before
any operating system. It can start a program of its own, an `.efi` file, with no operating system
underneath and no C library either. This page builds your C# program as such a file, runs it in
QEMU, an emulator, and then boots a real PC with it.

The program has only the firmware, this project's library and a few C functions under it. Minimal
is about 11 KB; Llama, with its language model inside, is 1.1 MB and boots straight into telling a
story. There is no .NET equivalent: .NET needs an operating system under it.

<a id="build-and-run"></a>

## Build a program

Any project builds for UEFI, for x64 or arm64. Set the target in the project file:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTarget>uefi-x64</ZeroTarget>   <!-- or uefi-arm64 -->
  </PropertyGroup>
</Project>
```

Or leave the project as it is and give the target on the command line:

```bash
dotnet build -c Release -p:ZeroTarget=uefi-x64
```

The build makes one file, `bin/Release/zero03/uefi-x64/Hello.efi` for a project named `Hello`.
That file is the whole program.

## Run it in QEMU

`dotnet run` doesn't start a firmware. QEMU does, with OVMF, a UEFI firmware for it. The firmware
looks for a program on removable media at `EFI/BOOT/BOOTX64.EFI`, so put the program there, in a
folder that QEMU shows to the firmware as a disk:

```bash
mkdir -p esp/EFI/BOOT
cp bin/Release/zero03/uefi-x64/Hello.efi esp/EFI/BOOT/BOOTX64.EFI
qemu-system-x86_64 -nographic -net none -m 512 \
  -drive if=pflash,format=raw,readonly=on,file=$OVMF \
  -drive format=raw,file=fat:rw:esp
```

`$OVMF` is the firmware file:

| QEMU from | x64 firmware file |
|---|---|
| Homebrew (`brew install qemu`) | `/opt/homebrew/share/qemu/edk2-x86_64-code.fd` |
| Ubuntu | the `OVMF_CODE` file of the `ovmf` package |

The program's output appears in the terminal. When the program ends, the firmware moves on to its
setup screen. Ctrl+A, then X, quits QEMU.

For arm64 the file is `BOOTAA64.EFI`, the command is `qemu-system-aarch64 -M virt -cpu max`, and
the firmware is `edk2-aarch64-code.fd` (the `qemu-efi-aarch64` package on Ubuntu).

## Draw, read keys, keep files

The program prints with `Console`, as on other targets. For graphics, keys and files there is
[`Uefi`](../../reference/uefi.html), which has the same members as [`Dos`](../../reference/dos.html):

- a 320x200 picture with 256 colors, scaled up on the real screen;
- keys with PC scan codes;
- files on the volume the program was loaded from;
- the PC speaker, on x64.

`Uefi` alone also has `Shutdown` and `Reboot`.

A program written for one runs on the other with one alias. The Vga game, a small game written for
DOS, does that:

<!-- sample: samples/Vga.cs machine -->
```csharp
#if UEFI
using Machine = Uefi;
#else
using Machine = Dos;
#endif
```

When you select `uefi-x64` or `uefi-arm64`, both the SDK's first compile and bflat define
`UEFI`. In SDK 0.22.0 only bflat defined it, so the editor showed the `Dos` branch.

Then each frame is drawn into a buffer and shown at once:

<!-- sample: samples/Vga.cs frame -->
```csharp
Draw(picture, hit);
Machine.WaitFrame();
Machine.Show(picture);
```

[Draw on the VGA screen](../retro/draw-on-vga.html) goes through the game: the palette, drawing,
frames and keys.

- **Keys held down:** UEFI reports key presses but not releases, so `KeyDown` counts a key as held
  until its repeats stop: about half a second after a single press.

## Boot a real PC

1. Format a USB stick as FAT32. This erases it.
2. Copy the program to `\EFI\BOOT\BOOTX64.EFI` on the stick (`BOOTAA64.EFI` for arm64). That is
   where the firmware looks for a program on removable media.
3. Choose the stick in the PC's boot menu.

**Secure Boot has to be off**, because the program isn't signed with a key the firmware trusts.

Started by the firmware this way, the program gets no arguments, its output goes to the screen, and
when it ends the firmware moves on to its next boot option. To run it with arguments, start it from a
UEFI Shell instead.

<a id="whats-different"></a>

## Limits

| | On UEFI |
|---|---|
| Threads | one processor, one thread: a thread runs to its end when it's created, as on DOS. [Fibers](../concurrency/use-fibers.html) work: they take turns on that thread. |
| Stack | 8 MB |
| Files | yes, on the volume the program was loaded from; no `Directory` |
| Network, other programs | no sockets, no [`Process`](../system/start-programs.html) |
| Null references, division by zero | a null reference isn't caught, nor a division by zero on x64 (on arm64 it always throws): check for them yourself ([Catch null references and faults](../errors/catch-null-references.html#what-differs-by-target)) |
| Debug checks | off by default |
| Clock | the processor's counter: on x64 the time-stamp counter, measured against the firmware's `Stall` when first used; on arm64 the generic timer |
| Math | from musl, so `Exp`, `Log`, `Pow`, `Sin` and the like can differ from Linux's in the last digit |
| C functions | only those the UEFI runtime defines: `[DllImport("libc")]` of anything else fails to link ([Call C libraries](call-c-libraries.html#on-the-other-targets)) |
| Memory | the firmware's pool, as much as the machine has |
| Tested | in QEMU on every pull request; not on real PCs by the tests |

See also: [Build for DOS](../retro/build-for-dos.html) and
[How the targets work](../../concepts/targets.html#uefi-with-no-operating-system).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

`./build.sh --uefi` builds the samples for the machine's architecture (`BFLAT_ARCH=x64` or `arm64`
picks one), into `bin/uefi/<Sample>.efi`, and `./run.sh --uefi` runs one in QEMU:

```bash
./build.sh --uefi Vga                # just one
./run.sh --uefi Casts                # prints the output, exits with the program's code
./run.sh --uefi --window Vga         # shows the screen
./run.sh --uefi Quiz < answers.txt   # standard input from a file
./test.sh --uefi                     # every sample
```

It needs QEMU with OVMF (`UEFI_FIRMWARE` names another firmware file), a clang with the Windows
targets as for `--win`, and Python 3, for `dos/fat16.py`, which makes the disk image.

- **How `run.sh` runs it:** it puts the program on a disk with a `STARTUP.NSH`, which the UEFI Shell
  built into OVMF runs. Without `--window`, the program's input, output and errors are files on that
  disk, which `run.sh` fills and prints, and it exits with the program's exit code.
- **Time limit:** a run that hasn't finished after `UEFI_TIMEOUT` seconds (default 300) is stopped
  and exits with 125.
- **Memory:** QEMU gets 1 GB (`UEFI_MEMORY`).
- **Speed:** a program for the Mac's own processor (arm64 on Apple Silicon) runs at full speed under
  Hypervisor.framework; one for the other architecture is emulated, which is much slower.
- **Samples left out:** those that need directories, the network or `Process` (`NOT_UEFI` in
  `build.sh`).
- **A USB stick:** `scripts/uefi-usb.sh /dev/diskN bin/uefi/Llama.efi` erases the stick at
  `/dev/diskN` (`/dev/sdX` on Linux), makes it a FAT32 disk, and copies the program to
  `\EFI\BOOT\BOOTX64.EFI` (or `BOOTAA64.EFI`). It accepts only an external disk and asks before
  erasing it.
- **The C side:** `efi/` supplies the C functions the library calls on UEFI
  ([Targets](../../concepts/targets.html#uefi-with-no-operating-system)).
