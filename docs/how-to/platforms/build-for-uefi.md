---
title: Build for UEFI
index: 4
---

# Build for UEFI

A UEFI program is an `.efi` file that a PC's firmware starts directly, with no operating system
underneath and no C library either. A program has the firmware, zerocore, `lib/` and a few C files,
and nothing else. Minimal is about 11 KB; Llama, with its language model inside, is 1.1 MB and boots
straight into telling a story. There is no .NET equivalent: .NET needs an operating system under it.

## Build and run

Any project builds for UEFI, for x64 or arm64:

```bash
dotnet build -c Release -p:ZeroTarget=uefi-x64   # bin/Release/zero03/uefi-x64/Hello.efi
```

`dotnet run` doesn't start a firmware. To run the program in QEMU with OVMF, the UEFI firmware, put it
where firmware looks for one on removable media, `EFI/BOOT/BOOTX64.EFI`, and let QEMU show that folder
as a disk:

```bash
mkdir -p esp/EFI/BOOT
cp bin/Release/zero03/uefi-x64/Hello.efi esp/EFI/BOOT/BOOTX64.EFI
qemu-system-x86_64 -nographic -net none -m 512 \
  -drive if=pflash,format=raw,readonly=on,file=$OVMF \
  -drive format=raw,file=fat:rw:esp
```

`$OVMF` is the firmware file: `/opt/homebrew/share/qemu/edk2-x86_64-code.fd` with Homebrew's QEMU
(`brew install qemu`), or the `OVMF_CODE` file of Ubuntu's `ovmf` package. The program's output
appears in the terminal; when it ends, the firmware moves on to its setup screen (Ctrl+A, then X,
quits QEMU). For arm64 it is `BOOTAA64.EFI`, `qemu-system-aarch64 -M virt -cpu max` and
`edk2-aarch64-code.fd` (`qemu-efi-aarch64` on Ubuntu).

## Draw, read keys, keep files

[`Uefi`](../../reference/uefi.html) has the same members as [`Dos`](../../reference/dos.html): a 320x200
picture with 256 colors, scaled up on the real screen; keys with PC scan codes; files on the volume
the program was loaded from; the PC speaker on x64. A program written for one runs on the other with
one alias. The Vga game does that:

```csharp no-sample
#if UEFI
using Machine = Uefi;
#else
using Machine = Dos;
#endif
```

When you select `uefi-x64` or `uefi-arm64`, both the SDK's first compile and bflat define
`UEFI`. In SDK 0.22.0 only bflat defined it, so the editor showed the `Dos` branch.

UEFI reports key presses but not releases, so `KeyDown`
counts a key as held until its repeats stop: about half a second after a single press. `Uefi` also has
`Shutdown` and `Reboot`.

## Boot a real PC

```bash
scripts/uefi-usb.sh /dev/diskN bin/uefi/Llama.efi
```

This erases the USB stick at `/dev/diskN`, makes it a FAT32 disk, and puts the program where the
firmware looks for one on removable media: `\EFI\BOOT\BOOTX64.EFI` (or `BOOTAA64.EFI` for arm64).
Choose the stick in the PC's boot menu. **Secure Boot has to be off**, because the program isn't
signed with a key the firmware trusts.

Started by the firmware this way, the program gets no arguments, its output goes to the screen, and
when it ends the firmware moves on to its next boot option. To run it with arguments, start it from a
UEFI Shell instead.

## What's different

- **One processor, one thread.** A thread runs to its end when it's created, as on DOS.
  [Fibers](../concurrency/use-fibers.html) do work: they take turns on that thread.
- **No directories, sockets or other programs.** Files work, but `Directory`, the network and
  [`Process`](../system/start-programs.html) don't; `build.sh` leaves those samples out (`NOT_UEFI`).
- **The clock** is the processor's counter: on x64 the time-stamp counter, measured against the
  firmware's `Stall` when first used; on arm64 the generic timer.
- **Math** comes from musl, so `Exp`, `Log`, `Pow`, `Sin` and the like can differ from Linux's in the
  last digit.
- **C# can call only the C functions `efi/` defines.** `[DllImport("libc")]` of anything else fails to
  link.
- **Memory** is the firmware's pool, as much as the machine has; QEMU gets 1 GB (`UEFI_MEMORY`).

## In this repository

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
targets as for `--win`, and Python 3, for `dos/fat16.py`, which makes the disk image. `run.sh --uefi`
puts the program on a disk with a `STARTUP.NSH`, which the UEFI Shell built into OVMF runs. Without
`--window`, the program's input, output and errors are files on that disk, which `run.sh` fills and
prints, and it exits with the program's exit code; a run that hasn't finished after `UEFI_TIMEOUT`
seconds (default 300) is stopped and exits with 125. A program for the Mac's own processor (arm64 on
Apple Silicon) runs at full speed under Hypervisor.framework; one for the other architecture is
emulated, which is much slower. [Targets](../../concepts/targets.html#uefi-with-no-operating-system)
says what `efi/` supplies.

See also: [Build for DOS](../retro/build-for-dos.html) and [How the targets work](../../concepts/targets.html).
