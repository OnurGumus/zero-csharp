---
title: Build for microcontrollers
index: 5
---

# Build for microcontrollers

On .NET, C# reaches a microcontroller through .NET nanoFramework or Meadow, each an interpreter or
runtime of its own on the chip, or stays on a Linux board such as a Raspberry Pi with .NET IoT's
`System.Device.Gpio`. Here the C# is compiled to the chip's own machine code, with no runtime under
it: classes, interfaces, generics, lambdas, arenas, strings and collections, on a chip with no
operating system, for a Raspberry Pi Pico 2 or an Arduino Uno R4.

| Board | Chip | Processor | RAM | Flash |
|---|---|---|---|---|
| Raspberry Pi Pico 2 (`--pico2`) | RP2350 | Cortex-M33, 150 MHz, with a single-precision FPU | 520 KB | 4 MB |
| Arduino Uno R4 (`--r4`) | Renesas RA4M1 | Cortex-M4, 48 MHz, with a single-precision FPU | 32 KB | 256 KB |

The programs run in QEMU, on the board it emulates with the same processor. A Pico 2 program also
runs on the real board ([below](#on-a-real-pico-2)); the Uno R4 is QEMU only so far. The Pico 2's
RISC-V cores are a [third target](#risc-v), in the repository only.

## With dotnet build

Without the repository, `dotnet new zeropico` makes a project for the Pico 2 that blinks its LED from
a C# interrupt handler (`--board r4` makes one for the Uno R4):

```bash
dotnet new install ZeroCSharp.Templates
dotnet new zeropico -o Blinky
cd Blinky
dotnet build      # bin/Debug/zero03/pico2/Blinky.uf2, .elf, and qemu/Blinky.elf
dotnet run        # runs it in QEMU (brew install qemu, or apt install qemu-system-arm)
```

Any project builds for a board with `-p:ZeroTarget=pico2` or `-p:ZeroTarget=r4`, or `<ZeroTarget>`
in its project file, as `zeropico`'s has. For the Pico 2 the build makes three files:
`Blinky.uf2` to copy to the board (hold BOOTSEL while plugging it in, and it shows up as a drive),
`Blinky.elf`, the same program for a debug probe, and `qemu/Blinky.elf`, which `dotnet run` runs in
QEMU. The Uno R4's is for QEMU only, so far. `dotnet run -- one two` passes `one` and `two` to the
program, as on a computer.

Copying the `.uf2` by hand shows nothing of what the program prints, and gives it no arguments. With
`ZeroRun=board`, `dotnet run` runs the program on a real Pico 2 instead of QEMU, and shows its
console in the terminal:

```bash
dotnet run -p:ZeroRun=board -- one two
```

It writes the arguments into a copy of the program, installs that copy, prints what the board sends
until the program ends, and exits with the program's exit code. It installs the first way that
works:

- **From the drive:** a Pico 2 plugged in with BOOTSEL held shows up as a drive named `RP2350`, and
  the `.uf2` is copied to it. That takes the button every time.
- **Over a Debug Probe:** with the probe's D port wired to the Pico 2's DEBUG pins, OpenOCD writes
  the `.elf` to flash, and no button is needed. It takes an OpenOCD newer than 0.12.0, the last
  release, which predates the RP2350 (`brew install --HEAD open-ocd` builds the current source).

The console is the board's UART0 ([below](#on-a-real-pico-2)): the Debug Probe's U port, or any 3.3 V
USB-serial adapter on GP0 and GP1. `dotnet run` reads the first USB serial port it finds
(`/dev/cu.usbmodem*` on macOS, `/dev/ttyACM*` on Linux, a COM port on Windows);
`-p:ZeroBoardSerial=/dev/cu.usbmodem1102` names another, as `PICO_SERIAL` does. A program that never
ends, such as one blinking forever, runs until Ctrl+C; `-p:ZeroBoardTimeout=60` gives up after a
minute instead. On Windows this hasn't been tried on a board yet.

The first build downloads NativeAOT-LLVM and Arm Toolchain for Embedded, and on a Mac it needs
Docker ([Targets that download tools](../../get-started/install-with-dotnet.html#targets-that-download-tools)).

The rest of this page is about the repository's scripts, which build and test its samples.

## Get the tools

```bash
./setup.sh --arm
```

This downloads NativeAOT-LLVM (shared with `--wasm`, `--dos` and `--c64`) and
[Arm Toolchain for Embedded](https://github.com/arm/arm-toolchain) into `tools/`: Arm's own clang,
with [picolibc](https://github.com/picolibc/picolibc), a C library for microcontrollers, built for
every Cortex-M. Arm builds it for macOS, x64 and arm64 Linux, and Windows; `setup.sh` checks the file
against the hash Arm publishes. It also checks for QEMU: `brew install qemu`, or
`sudo apt install qemu-system-arm`.

## Build and run

```bash
./build.sh --pico2 Strings          # bin/pico2/Strings.elf
./run.sh --pico2 Strings            # runs it in QEMU, on a Cortex-M33
./test.sh --pico2                   # every sample, checked as on the other targets
./build.sh --r4                     # the samples that fit in the Uno R4
```

`build.sh` prints each program's size in flash (its code and data) and in RAM before the heap (its
writable data and its two stacks). What's left of the RAM is the heap.

A program behaves like a command: its output, standard input, arguments, files and exit code go to
your machine through *semihosting*, which QEMU provides. `./run.sh --pico2 Files` really writes files
in the current folder, and `./run.sh --pico2 Pipe < file` reads `file`.

## What fits

Code and read-only data stay in flash; RAM holds the writable data, the stacks and the heap.

- **Pico 2:** everything the other targets run except the SIMD benchmarks and the DOS game, Llama
  included. A program needs about 41 KB of RAM before its heap (Hello does), most of it the stacks:
  16 KB each for the processor's stack and the stack managed code keeps its references on, and a
  1 KB guard after the second (see [The two stacks](#the-two-stacks)). Llama's 1.1 MB model stays in
  flash, and its key/value cache, sized for the 64 tokens it makes, is 82 KB of RAM.
- **Uno R4:** 50 of the samples, those that don't need a big heap (`R4_SAMPLES` in `build.sh`). The
  stacks are 4 KB each (with a 256-byte guard), so a program needs 12 to 16 KB of RAM before its
  heap and has 16 to 20 KB left. Arena (which allocates a 16 KB array), Collections, Files, Strings, Queries, Threads, Fibers,
  Patterns, Scratch, Links, Unicode, Cultures and Locales are among those that don't fit. `Arena.Scratch` starts each arena with a 2 KB block on a microcontroller instead
  of 16 KB, and so does each fiber's scratch arena. `Arena.ScratchSize` sets another size, and
  `Arena.ScratchMaxCapacity` a limit.

String literals go to flash too, so the RAM they would cost is free. Flash is read-only: the memory
protection unit makes a write to it fault, in QEMU as on a chip, so a bug that writes to a string
literal or through a null pointer stops the program instead of going unnoticed.

To decide how much of the RAM each part of a program gets, give an arena its own memory with
`Arena.FromBuffer`: a struct with a `fixed` byte array, in a static field, is part of the program's
writable data, so `build.sh` counts it in the RAM the program takes before its heap. It costs as much
flash too, because statics are stored as initialized data and copied to RAM at startup: a 4 KB buffer
adds 4 KB to both figures. That arena never touches the heap and can't grow past its buffer. Keep
`stackalloc` buffers small here: on the Uno R4 the whole stack is 4 KB (see
[The two stacks](#the-two-stacks)). An arena that does use the heap can still take a budget,
`Arena.Create(..., maxCapacity: n)`. See
[An arena in a buffer of your own](../../concepts/memory.html#an-arena-in-a-buffer-of-your-own).

## The two stacks

A desktop program has megabytes of stack. Here a program has two small ones, and a method can use
up one of them without recursing at all:

- the **processor's stack** (16 KB on the Pico 2, 4 KB on the Uno R4): return addresses and the
  locals that are plain numbers;
- the **shadow stack** (the same sizes): the locals that hold references, and structs that contain
  one. NativeAOT-LLVM's code keeps them there so it can find them.

A method takes room for all of its locals when it starts, not as it reaches them. A method with many
queries is the usual way to run out: each query is a struct (see
[Query data](../memory/query-data.html)), and one that holds a lambda goes on the shadow stack, so twenty
queries in `Main` take twenty queries' room for as long as `Main` runs.

Running off the end of the shadow stack would overwrite the data that follows it: a sum then comes
out wrong, a check fails, and the program crashes somewhere else. So the shadow stack ends in a
guard, a sixteenth of its size that the memory protection unit (on RISC-V, physical memory
protection) faults on, and the program stops with a message instead:

```text
  shadow stack, grows up ->           guard: 1 KB (Pico 2), 256 bytes (R4)
  +-------------------------------+---------+
  | Main's frame | a call's | ... | / / / / |  <- a write here stops it:
  +-------------------------------+---------+     "Stack overflow: the
                                                   shadow stack ... ran out"
```

To stay inside it, give a method's queries a method of their own, not inlined, so their room is
taken only while it runs (`[MethodImpl(MethodImplOptions.NoInlining)]`), and recurse less deeply.
The processor's stack has no such guard: running off it still corrupts memory without a word.
`ZERO_STACK_CHECK=1 ./test.sh --r4` (or `--pico2`, `--riscv`) stops any program whose run left
less than an eighth of either stack, at exit; `ZERO_STACK_CHECK=2` also says how much each used.

## The LED, registers and interrupts

`Board` (`lib/Board.cs`) is the hardware: the board's LED, the chip's registers, and the SysTick timer,
which calls a C# method a number of times a second. `samples/Blink.cs` blinks the LED from that
method, an interrupt handler written in C#:

<!-- sample: samples/Blink.cs handler -->
```csharp
// 20 times a second; every fifth tick turns the LED over: two blinks
// a second.
[UnmanagedCallersOnly]
static void OnTick()
{
    s_ticks++;
    if (s_ticks % 5 == 0)
    {
        Board.Led(!Board.LedIsOn);
        s_toggles++;
    }
}
```

The handler is static, takes nothing, and is marked `[UnmanagedCallersOnly]`, because the processor
calls it, not C#. The main program starts the timer and sleeps between ticks:

<!-- sample: samples/Blink.cs blink -->
```csharp
unsafe { Check("the timer starts", Board.StartTicks(20, &OnTick)); }
while (s_ticks < 50)
    Board.WaitForInterrupt();
Board.StopTicks();
```

A handler runs between any two instructions of the rest of the program, so keep it short: count, set
a flag, change a pin. It must not allocate or print. It gets a stack of its own for the references in
its locals, so it can't disturb the code it interrupted; `Blink` checks that too, with a busier
handler at 1000 ticks a second while the main program works.

The build checks the first rule. Warning ZERO027 reports a handler (a method passed to
`Board.StartTicks`, `Interrupts.Attach` or `Pin.OnChange`) that allocates or may wait for a lock,
in its own code or in what it calls in the library, with the calls that lead there:

```text
warning ZERO027: Handlers.Prints runs in an interrupt and allocates:
  Int32.ToString: System.Number::FormatInt64: ...
```

A method marked `[NoAlloc]` or `[NoLock]` gets the same check, in C# and F#: mark the helpers a
handler calls. The check runs in every build but .NET's, against what the library does on that
target (on Linux, `lock` waits on a pthread mutex; on a Pico 2, on interrupts held off), and in
libraries against every target at once, so a library's marked methods are checked where it is
built ([Check at build time](../errors/check-at-build-time.html)). It comes with the next SDK
release; 0.21.0 doesn't have it.
Calls the check can't follow (a delegate, an interface method, another library's code) are
reported as such. It doesn't see shared state: printing a
literal or an interpolated string allocates nothing, but if the main program was in the middle of
printing, the handler's text lands inside its output. `ZeroHandlersCheck=false` turns the warning
off.

`Board.Read` and `Board.Write` reach any hardware register. Use them rather than a pointer: the
compiler may merge, move or drop reads and writes through a pointer (a polling loop that reads a
pointer can be turned into one that reads it once), and `Board`'s happen exactly where they are
written.

```csharp no-sample
Board.Write(0xd0000018, 1u << 15);   // Pico 2: GP15 high (SIO GPIO_OUT_SET)
```

On a Pico 2 there is more than the LED: pins of your own, buttons, I2C sensors and displays, serial
lines, SPI, PWM, the ADC, interrupts from any of them, the second core, PIO and a console over USB.
[Use a Pico 2's pins and buses](use-pico2-hardware.html) shows each, with its wiring.

For several things going on at once (blink one LED, watch a button, print), [fibers](../concurrency/use-fibers.html)
give each its own loop: `Fiber.Spawn` each one, call `Fiber.Sleep` or `Fiber.Yield` in its loop, and
`Fiber.Run`. A fiber's stack is 4 KB by default here; see
[Fibers on a microcontroller](../concurrency/use-fibers.html#fibers-on-a-microcontroller) for what they cost.

## On a real Pico 2

`./build.sh --pico2` writes each program twice: `bin/pico2/<Sample>.elf` for QEMU, and
`bin/pico2/board/<Sample>.uf2` (with its `.elf`) for the board. The board's version starts the chip
itself, at 150 MHz from its 12 MHz crystal, and talks over a serial console instead of semihosting:

- **Console:** UART0, 115200 baud, on GP0 (TX, pin 1) and GP1 (RX, pin 2), with GND on pin 3. The
  Raspberry Pi Debug Probe has a UART port for exactly this; any 3.3 V USB-serial adapter works too.
  What you type is echoed, backspace works, and Ctrl-D on an empty line ends the input.
- **No files:** there is no host to keep them. `File.Open` fails, as it would on a full disk.
- **Arguments:** a board has no command line, so `run.sh` writes the arguments into a copy of the
  program before installing it (`./run.sh --pico2 --board PicoHardware button`). A `.uf2` copied by
  hand runs with none.
- **The end:** the program prints `--- exit code N ---` and the core stops.

To install a program, hold BOOTSEL while plugging the Pico 2 in, so that it shows up as a drive named
`RP2350`, and copy the `.uf2` file to it. Or let the script do it and print the console:

```bash
./run.sh --pico2 --board Strings    # copies to the RP2350 drive, or flashes with a Debug Probe
screen /dev/cu.usbmodem* 115200     # to type to a program, such as Quiz
```

With a Debug Probe wired to the Pico 2's debug pins, `run.sh` writes the program over it with OpenOCD
and no button is needed. OpenOCD 0.12.0, the last release, predates the RP2350: install a newer
one (`brew install --HEAD open-ocd` builds the current source, which has it).

Without a board, [Wokwi](https://wokwi.com)'s simulated Pico 2 runs the same file. It needs a free
Wokwi CI token, and the script downloads Wokwi's command-line tool on first use:

```bash
export WOKWI_CLI_TOKEN=...          # from https://wokwi.com/dashboard/ci
./run.sh --pico2 --wokwi Blink      # prints the console, exits with the program's exit code
```

Use it for what QEMU can't check: the boot block, clocks, console, LED and interrupts, where it found
three bugs. Not for arithmetic: Wokwi gets `double` division wrong in the last bits (and one sort in
Collections differs), while QEMU runs the same code correctly. Blink, Llama and most samples print
exactly what they print in QEMU.

Blink, Pins and PicoHardware's button pass on a real Pico 2 (an RP2350 of stepping A2), installed
both ways: from the RP2350 drive and over a Debug Probe. The switch
to 150 MHz changes the flash interface's timing too; if a board stays silent,
`PICO2_CLOCK=12 ./build.sh --pico2` keeps it on its crystal, which tells a clock problem from a
wiring one.

## Debug on a Pico 2

A program on a board can't be stopped from a print statement: to see why a value is wrong, you want to
stop it at a line, step, and look at its variables. The Debug Probe does that over the Pico 2's
3-pin debug connector (SWD), and VS Code drives it as it drives a debugger on the Mac.

```text
  Mac ──USB── Debug Probe  D ──(3-pin cable)── Pico 2 DEBUG    stop, step, read memory
                           U ──(3 wires)────── GP0 GP1 GND     the console
  Mac ──USB── Pico 2                                           power
```

What's needed, besides the wiring:

- **OpenOCD with RP2350 support.** Its last release, 0.12.0, predates the chip:
  `brew install --HEAD open-ocd` builds the current source, which has it.
- **A GDB for Arm:** `brew install arm-none-eabi-gdb`.
- **VS Code's [Cortex-Debug](https://marketplace.visualstudio.com/items?itemName=marus25.cortex-debug)
  extension.**

Then build with debug information and start the repository's launch entry, **Debug Blink on a Pico 2
(Debug Probe)**: it builds Blink so, writes it to flash over the probe, and stops at `Main`.
Breakpoints go on C# lines, and the call stack shows an interrupt handler under the code it
interrupted.

```bash
ARM_DEBUG=1 ./build.sh --pico2 Blink   # what the launch entry runs first
```

`ARM_DEBUG=1` has the compiler write line and variable information (ILC `-g`), which costs some flash,
as less gets inlined: Blink grows by 752 bytes, about 2.6%. Without it, programs are as before.

Static fields need one more step, because the compiler leaves them out of that information. Next to
each program, the build writes `<Sample>.statics.elf`, only for the debugger: each class's statics,
at the addresses the compiler's layout gives them. Watch them by name, as
`BlinkSample::Program::s_ticks`, or plain `s_ticks` when no other class has a field of that name
(that is also what hovering shows). A string shows its characters, an array its `Length` and
`Items`: `*s_words->Items[0]`.

Not described there:

- statics of generic classes (`Comparer<string>`), and of the classes the compiler makes (`<>c`);
- the fields after one whose type isn't worked out: a generic struct, or a struct with references,
  which the compiler lays out as it likes. A wrong guess would show a believable wrong number, so
  these are left out instead.

The program is still optimized, so stepping can jump between lines, and a local can show as
unavailable where the compiler keeps it in no fixed place.

## float, not double

Both processors do `float` arithmetic in hardware and `double` arithmetic in software, which is many
times slower. C# makes literals and `Math` double, so for loops that need speed (sensors, games,
audio), write `1.5f` and use `MathF`. The RP2350 also has a coprocessor that speeds up `double`; this
build doesn't use it yet.

## RISC-V

The Pico 2's RP2350 has two RISC-V cores (Hazard3) beside its two Arm ones. The repository builds the
same programs for them, from the same bitcode, with clang and picolibc for 32-bit RISC-V in a Docker
image (`docker/riscv.Dockerfile`), and runs them on QEMU's empty RISC-V machine, through the same
semihosting:

```bash
./build.sh --riscv Strings          # bin/riscv/Strings.elf
./run.sh --riscv Strings
./test.sh --riscv                   # every sample that doesn't need Arm's hardware
```

It is in the repository only, with no SDK target, and hasn't run on a real Pico 2's RISC-V cores.
The samples that use Arm's interrupt controller, SysTick or the Pico's peripherals are left out
(`NOT_RISCV` in `build.sh`); `lib/`'s timer interrupts are untested there, since QEMU's empty machine
has no timer. Programs are a little bigger than for the Cortex-M33: Tiny is 20 KB of flash.

## How it works

The same bitcode as for DOS and the Commodore 64 ([Targets](../../concepts/targets.html)), compiled by
Arm's clang for the board's processor. Both sides are 32-bit and little-endian, so unlike on the C64
the bitcode needs no rewriting. `zero-bitcode wasm2arm` writes the program's data as assembly, putting
what nothing writes in `.rodata`; `arm/runtime.c` is zerocore's native half; picolibc's startup code
copies the writable data from flash to RAM and calls `main`. The QEMU boards are laid out like the
real chips: code at `0x10000000` and 520 KB of RAM for the Pico 2 (`arm/an505.ld.in`), 256 KB of flash
at 0 and 32 KB of RAM for the R4 (`arm/an386.ld.in`).

## Why not the Uno R3 or the original Pico

The classic Arduino Uno R3 has 2 KB of RAM, and an 8-bit processor that reads data from flash with
different instructions than from RAM. The smallest program here needs more RAM than that before it
starts. The original Pico, Pico W and Pico H have an RP2040, whose Cortex-M0+ has no divide
instruction and no floating-point unit at all; the RP2350 on the Pico 2 is the better target, and
costs about the same.
