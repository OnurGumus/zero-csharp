---
title: Build for microcontrollers
index: 1
---

# Build for microcontrollers

A **microcontroller** is a whole computer on one small chip. It has a processor, a little
memory and metal pins that you can wire to lights, buttons and sensors. It has no operating
system: your program is the only thing that runs.

This page makes a small C# program for such a chip and runs it on your computer, in an
emulator, so you don't need any hardware to start. At the end you will have a program that
blinks a light and prints two lines, and you will know which page to read next to put it on a
real board.

Two boards are supported:

| Board | Emulator | Real board |
|---|---|---|
| Raspberry Pi Pico 2 | yes | yes: [Run on a real Pico 2](run-on-a-real-pico-2.html) |
| Arduino Uno R4 | yes | not yet |

If you want to buy one, buy the Pico 2.

<a id="with-dotnet-build"></a>

## Run a program in the emulator

An **emulator** is a program that behaves like another computer's processor and memory. The one
used here is QEMU. Install it once:

```bash
brew install qemu                  # macOS
sudo apt install qemu-system-arm   # Debian, Ubuntu
```

On Windows, get it from [qemu.org](https://www.qemu.org/download/).

On a Mac, Docker has to be running as well, because one of the compilers has no version for
Apple Silicon and runs in a Linux container ([Targets that download
tools](../build-for-another-target.html#targets-that-download-tools)).

Now make a project from the `zeropico` template, build it and run it:

```bash
dotnet new install ZeroCSharp.Templates
dotnet new zeropico -o Blinky
cd Blinky
dotnet build
dotnet run
```

The first build takes longer than later ones. It downloads the compilers for these boards, a
few hundred megabytes, and keeps them for every later project.

`dotnet run` prints the first line at once and the second five seconds later:

```text
Hello from C# on a microcontroller!
Blinked for 5 seconds.
```

During those five seconds the program turned the board's light on and off. The emulator has no
light to look at, so there you see only the printed lines. A real board shows both.

## What the program does

This is the whole program. An **LED** is a small light, and both boards have one built in:

<!-- sample: sdk/ZeroCSharp.Templates/content/zeropico/Program.cs program -->
```csharp
using System;
using System.Runtime.InteropServices;

public static class Program
{
    // Changed by the interrupt handler, read by Main.
    static int s_ticks;

    // 10 times a second: the LED turns over every tick, five blinks a
    // second. A handler is static, takes nothing, and is short: no
    // allocating, no printing.
    [UnmanagedCallersOnly]
    static void OnTick()
    {
        s_ticks++;
        Board.Led(!Board.LedIsOn);
    }

    public static int Main()
    {
        Console.WriteLine("Hello from C# on a microcontroller!");
        unsafe { Board.StartTicks(10, &OnTick); }
        while (s_ticks < 50)
            Board.WaitForInterrupt();       // sleeps until the next tick
        Board.StopTicks();
        Board.Led(false);
        Console.WriteLine($"Blinked for {s_ticks / 10} seconds.");
        return 0;
    }
}
```

Two things are new here if you come from .NET.

**`OnTick` is not called by your code.** `Board.StartTicks(10, &OnTick)` tells a timer in the
chip to call it 10 times a second. Each time, the chip stops `Main` for a moment, runs
`OnTick`, and lets `Main` go on. This is called an **interrupt**, and `OnTick` is an interrupt
handler. Each call switches the LED to its other state, so ten calls a second make five blinks.

A handler has to follow a few rules, such as never allocating memory. [Run code on a
timer](use-timers-and-interrupts.html) explains the rules and the unusual-looking
`[UnmanagedCallersOnly]`, `unsafe` and `&OnTick`.

**`Main` waits by sleeping.** `Board.WaitForInterrupt()` lets the processor rest until the next
interrupt has been handled. Without it, the loop would check `s_ticks` as fast as it can and
use power for nothing. When `OnTick` has run 50 times, `Main` stops the timer and prints the
last line.

## Use another project or board

One setting in the project file makes this a Pico 2 project:

```xml
<ZeroTarget>pico2</ZeroTarget>
```

You can add the same setting to any SDK project, in C# or F#. You can also give it for one
build on the command line. Use `r4` for the Arduino Uno R4:

```bash
dotnet build -p:ZeroTarget=pico2
dotnet build -p:ZeroTarget=r4
dotnet new zeropico --board r4 -o BlinkyR4   # a new project for the Uno R4
```

A build for the Pico 2 makes three files in `bin/Debug/zero03/pico2/`:

| File | Use |
|---|---|
| `Blinky.uf2` | copy this one onto a real board |
| `Blinky.elf` | the same program, for installing with a Debug Probe, a small tool you connect to the board |
| `qemu/Blinky.elf` | the emulator's version, which `dotnet run` starts |

A build for the Uno R4 makes only the emulator's file, `r4/Blinky.elf`.

## What works in the emulator

In the emulator, a program can use your computer much as an ordinary console program does. What
it prints goes to your terminal, and it can read what you type. Files it writes appear in your
current folder. Its exit code becomes the exit code of `dotnet run`, and arguments go after two
dashes:

```bash
dotnet run -- one two      # Main gets "one" and "two"
```

This works through [semihosting](../../reference/glossary.html#semihosting), a channel through
which an emulated program can ask your computer to do things for it.

QEMU doesn't have a Pico 2 or an Uno R4. It runs the program on another Arm board, with the
same kind of processor and with the same amounts of memory at the same addresses. So it is a
good test of your C# code, and of the timer and the LED calls above. It can't test anything
else that is wired to the Pico 2's pins, because it has no such pins.

<a id="on-a-real-pico-2"></a>
<a id="run-it-on-a-real-pico-2"></a>
<a id="what-you-need"></a>
<a id="install-and-watch-it-run"></a>
<a id="the-led-registers-and-interrupts"></a>
<a id="run-code-on-a-timer-interrupts"></a>
<a id="on-a-real-pico-2-from-the-repository"></a>
<a id="wokwi"></a>
<a id="debug-on-a-pico-2"></a>

## Where to go next

| You want to | Read |
|---|---|
| put this program on a real board | [Run on a real Pico 2](run-on-a-real-pico-2.html) |
| light an LED, read a button, measure a voltage | [Use a Pico 2's pins](use-pico2-hardware.html) |
| connect a sensor, a display or another board | [Connect sensors and displays](connect-sensors-and-displays.html) |
| do something 100 times a second, or react at once | [Run code on a timer](use-timers-and-interrupts.html) |
| do two pieces of work at the same time | [Use the Pico 2's second core](use-pico2-hardware.html#use-the-pico-2s-second-core) |
| find out why a program stopped with "Stack overflow" or ran out of memory | [Fit a program into a board's memory](fit-a-microcontroller-program.html) |

A program that has to do several things in turn, such as blink an LED, watch a button and
print, can give each its own loop with a [fiber](../../reference/glossary.html#fiber). A fiber
is a function that pauses while it waits and lets the others run. Start each one with
`Fiber.Spawn`, call `Fiber.Sleep` or `Fiber.Yield` in its loop, and then call `Fiber.Run`. [Use
fibers](../../guides/concurrency/use-fibers.html) has examples, and [Fibers on a
microcontroller](../../guides/concurrency/use-fibers.html#fibers-on-a-microcontroller) says how much
memory they need.

## Control the board

`Board` holds what both boards have in common: the LED, the timer and the chip's registers.

| Member | What it does |
|---|---|
| `Board.Led(bool on)`, `Board.LedIsOn` | turns the board's LED on or off, and says whether it is on |
| `Board.StartTicks(hz, &Handler)` | calls `Handler` `hz` times a second; returns false if the timer can't count at that rate |
| `Board.StopTicks()` | stops those calls |
| `Board.WaitForInterrupt()` | sleeps until the next interrupt has been handled |
| `Board.Read(address)`, `Board.Write(address, value)` | reads or writes any 32-bit hardware register |
| `Board.ClockHz` | the speed of the processor, in cycles per second |

### Read and write a register

You need this only for a part of the chip that the library has no class for.

A **register** is a memory address that belongs to the hardware instead of to memory. Writing a
number there makes the chip do something, such as start a timer. Reading there asks the chip
something, such as whether the timer is running. The chip's datasheet lists every address and
what each bit means.

This example uses two registers of the timer that every Arm Cortex-M chip has, called SysTick.
The lowest bit of the first one says whether the timer is running. `Check` is a helper of the
sample this comes from, which reports a failure if its second argument is false:

<!-- sample: samples/Blink.cs registers -->
```csharp
// SysTick's control register, the same on every Cortex-M: stopped now,
// so its enable bit reads 0; its reload register reads back a value.
const nuint SysTickControl = 0xE000E010, SysTickReload = 0xE000E014;
Check("SysTick stopped", (Board.Read(SysTickControl) & 1) == 0);
Board.Write(SysTickReload, 12345);
Check("a register reads back", Board.Read(SysTickReload) == 12345);
```

Use `Board.Read` and `Board.Write` for this, not a pointer. A compiler assumes that memory
changes only when the program writes to it, so it may merge, move or drop reads and writes made
through a pointer. A loop that waits for a register to change could then read it once and wait
forever. `Board`'s reads and writes happen exactly where you write them.

One write is often not enough. The next line sets the output bit of the Pico 2's pin GP15, but
the voltage on the pin changes only if other registers have made the pin an output first:

```csharp no-sample
Board.Write(0xd0000018, 1u << 15);   // Pico 2: GP15 high (SIO GPIO_OUT_SET)
```

So for a pin, use `Pin` from [Use a Pico 2's pins](use-pico2-hardware.html), which does all the
steps.

## Prefer float to double

Both processors have hardware for `float` arithmetic, but not for `double`. A `double`
calculation runs as a small piece of software instead, which is many times slower. This is easy
to miss, because `1.5` and `Math.Sin` are `double` in C#. In loops that need speed, write
`1.5f` and use `MathF`:

```csharp no-sample
float slow = (float)(Math.Sin(x) * 1.5);   // double arithmetic, in software
float fast = MathF.Sin(x) * 1.5f;          // float arithmetic, in hardware
```

<a id="what-fits"></a>
<a id="how-much-fits"></a>
<a id="the-two-stacks"></a>
<a id="give-each-part-of-a-program-its-own-memory"></a>

## The boards compared

Flash is memory that keeps its contents without power. It holds the program and the data the
program only reads. RAM holds everything the program changes while it runs.

| | Raspberry Pi Pico 2 | Arduino Uno R4 |
|---|---|---|
| Chip | RP2350, with an Arm Cortex-M33 | Renesas RA4M1, with an Arm Cortex-M4 |
| Speed | 150 MHz | 48 MHz |
| RAM | 520 KB | 32 KB |
| Flash | 4 MB | 256 KB |
| Which programs fit | nearly every program the other targets run | programs that don't need a big heap |

[Fit a program into a board's memory](fit-a-microcontroller-program.html) says how the RAM is
divided and what to do when it is not enough.

<a id="why-not-the-uno-r3-or-the-original-pico"></a>

### Older boards don't work

The Arduino Uno **R3** has 2 KB of RAM, and the smallest program here needs more than that
before it starts. Its 8-bit processor also needs different instructions to read data from flash
than from RAM.

The original Pico, Pico W and Pico H have an older chip, the RP2040. Its processor has no
instruction for division and no hardware for `float`. The Pico 2 costs about the same and has
both.

## Limits

| | In QEMU | On a real Pico 2 | On a real Uno R4 |
|---|---|---|---|
| Build and run with `dotnet` | yes | yes (`ZeroRun=board`) | no: QEMU only so far |
| Output, input, arguments, exit code | through semihosting | through the board's serial console | not yet |
| Files | real files on your computer | none: `File.Open` fails | not yet |
| LED, timer interrupts | yes | yes | not yet |
| Pins, I2C, UART, PWM, ADC, PIO, DMA, second core, USB, 150 MHz clock | no: QEMU has no RP2350 | yes ([what was checked](use-pico2-hardware.html#what-has-been-tested-where)) | not yet |

- The RP2350 has extra hardware that speeds up `double`. Programs don't use it yet.
- The RP2350 also has two RISC-V processor cores beside its Arm cores. Programs for those can
  be built only from the repository, and haven't run on a real board ([RISC-V](#risc-v)).

Other ways to use C# on small devices are .NET nanoFramework and Meadow, which put a runtime of
their own on the chip, and .NET itself on a Linux board such as a Raspberry Pi. Here there is
no runtime on the chip. The program is the chip's own machine code.

## How it works

Two compilers work one after the other:

```text
 your .cs ──▶ NativeAOT-LLVM ──▶ bitcode ──▶ Arm's clang + picolibc ──▶ .elf / .uf2
```

[NativeAOT-LLVM](../../reference/glossary.html#nativeaot-llvm-and-the-bitcode-targets) turns the
C# into bitcode, a form of the program that is not yet tied to one processor. Clang, from [Arm
Toolchain for Embedded](https://github.com/arm/arm-toolchain), then turns the bitcode into
instructions for the board's processor. The same toolchain brings
[picolibc](https://github.com/picolibc/picolibc), a C library made for microcontrollers.

The WebAssembly, DOS and Commodore 64 targets start from the same bitcode
([Targets](../targets.html)). The boards' processors are 32-bit and little-endian,
as the bitcode assumes, so it needs no rewriting here as it does for the Commodore 64.

Data that nothing writes is put in the read-only part of the program, which stays in flash.
When the program starts, picolibc's code copies the data that can change from flash to RAM and
then calls `main`. A linker script, which is a file that says where code and RAM are, lays each
QEMU board out like the real chip: code at `0x10000000` and 520 KB of RAM for the Pico 2, 256
KB of flash at 0 and 32 KB of RAM for the Uno R4.

The program for a real Pico 2 has its own startup code in place of semihosting. It sets the
clock to 150 MHz from the board's 12 MHz crystal and connects the console to the serial port
UART0. When the program ends, it prints `--- exit code N ---` and stops the processor core.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository. SDK
projects don't need it.

`Board` is in `lib/Board.cs`. The board runtimes are `arm/runtime.c` (zerocore's native half),
`arm/semihost.c` (QEMU) and `arm/rp2350.c` (a real Pico 2). The linker scripts are
`arm/an505.ld.in` (Pico 2 in QEMU) and `arm/an386.ld.in` (Uno R4 in QEMU).
`zero-bitcode wasm2arm` writes the program's data as assembly and decides what can stay in
flash.

### Get the tools

```bash
./setup.sh --arm
```

This downloads NativeAOT-LLVM (shared with `--wasm`, `--dos` and `--c64`) and Arm Toolchain for
Embedded into `tools/`. Arm builds it for macOS, x64 and arm64 Linux, and Windows; `setup.sh`
checks the file against the hash Arm publishes. It also checks for QEMU.

### Build and run

```bash
./build.sh --pico2 Strings          # bin/pico2/Strings.elf
./run.sh --pico2 Strings            # runs it in QEMU, on a Cortex-M33
./test.sh --pico2                   # every sample, checked as on the other targets
./build.sh --r4                     # the samples that fit in the Uno R4
```

`build.sh` prints each program's size in flash (its code and data) and in RAM before the heap
(its writable data and its two stacks); what's left of the RAM is the heap. A static
`FromBuffer` buffer is counted in that RAM figure. Through semihosting,
`./run.sh --pico2 Files` really writes files in the current folder, and
`./run.sh --pico2 Pipe < file` reads `file`.

- **Pico 2:** every sample but the SIMD benchmarks and the DOS game, Llama included.
- **Uno R4:** 50 of the samples (`R4_SAMPLES` in `build.sh`). Arena (which allocates a 16 KB
  array), Collections, Files, Strings, Queries, Threads, Fibers, Patterns, Scratch, Links,
  Unicode, Cultures and Locales are among those that don't fit.
- **Stack check:** `ZERO_STACK_CHECK=1 ./test.sh --r4` (or `--pico2`, `--riscv`) stops any
  program whose run left less than an eighth of either stack, at exit; `ZERO_STACK_CHECK=2`
  also says how much each used.

[Run on a real Pico 2](run-on-a-real-pico-2.html#in-the-zero-csharp-repository) has the
repository's commands for a board, for the Wokwi simulator and for debugging.

### RISC-V

The Pico 2's RP2350 has two RISC-V cores (Hazard3) beside its two Arm ones. The repository
builds the same programs for them, from the same bitcode, with clang and picolibc for 32-bit
RISC-V in a Docker image (`docker/riscv.Dockerfile`), and runs them on QEMU's empty RISC-V
machine, through the same semihosting. On RISC-V, physical memory protection guards the shadow
stack.

```bash
./build.sh --riscv Strings          # bin/riscv/Strings.elf
./run.sh --riscv Strings
./test.sh --riscv                   # every sample that doesn't need Arm's hardware
```

It is in the repository only, with no SDK target, and hasn't run on a real Pico 2's RISC-V
cores. The samples that use Arm's interrupt controller, SysTick or the Pico's peripherals are
left out (`NOT_RISCV` in `build.sh`). `lib/`'s timer interrupts are untested there, since
QEMU's empty machine has no timer. Programs are a little bigger than for the Cortex-M33: Tiny
is 20 KB of flash.
