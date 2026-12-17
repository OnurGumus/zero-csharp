---
title: Build for microcontrollers
index: 5
---

# Build for microcontrollers

A microcontroller is a computer on one small chip, with no operating system, a few hundred
kilobytes of memory and pins to wire LEDs, buttons and sensors to. This page puts a C# program
on one: a Raspberry Pi Pico 2 or an Arduino Uno R4. You write ordinary C# (classes, interfaces,
generics, lambdas, strings, collections), `dotnet build` compiles it to the chip's own machine
code, and nothing else runs under it. You can start without any hardware: `dotnet run` runs the
program in an emulator on your computer.

The two boards:

| Board | Chip | Speed | Memory for data (RAM) | Memory for the program (flash) |
|---|---|---|---|---|
| Raspberry Pi Pico 2 | RP2350, an Arm Cortex-M33 | 150 MHz | 520 KB | 4 MB |
| Arduino Uno R4 | Renesas RA4M1, an Arm Cortex-M4 | 48 MHz | 32 KB | 256 KB |

The program's code, and data it only reads, stay in flash. RAM holds everything the program
changes while it runs. For scale, a desktop program has a thousand times more of both.

| Board | In the emulator | On the real board |
|---|---|---|
| Pico 2 | yes | yes ([below](#run-it-on-a-real-pico-2)) |
| Uno R4 | yes | not yet |

On .NET, C# reaches a microcontroller through .NET nanoFramework or Meadow, each a runtime of
its own on the chip, or stays on a Linux board such as a Raspberry Pi with .NET IoT's
`System.Device.Gpio`. Here there is no runtime on the chip: the program is the chip's machine
code.

<a id="with-dotnet-build"></a>

## Run a program in the emulator

QEMU is a program that pretends to be a board's processor and memory, so a microcontroller
program runs on your computer and prints in your terminal. Install it once:

```bash
brew install qemu                  # macOS
sudo apt install qemu-system-arm   # Debian, Ubuntu
```

On a Mac, Docker has to be running too ([Targets that download
tools](../../get-started/install-with-dotnet.html#targets-that-download-tools) says why). Then
make a project from the `zeropico` template, build it and run it:

```bash
dotnet new install ZeroCSharp.Templates
dotnet new zeropico -o Blinky
cd Blinky
dotnet build
dotnet run
```

The first build downloads the compilers these boards need, a few hundred megabytes, once:
[NativeAOT-LLVM](../../concepts/glossary.html#nativeaot-llvm-and-the-bitcode-targets) and
[Arm Toolchain for Embedded](https://github.com/arm/arm-toolchain).

The template's program blinks the board's LED and prints two lines:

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

`dotnet run` prints, five seconds apart:

```text
Hello from C# on a microcontroller!
Blinked for 5 seconds.
```

The emulator has no LED to look at, so only the printed lines show. `OnTick` is an interrupt
handler: [Run code on a timer](#run-code-on-a-timer-interrupts) explains it.

The project file sets `<ZeroTarget>pico2</ZeroTarget>`. That is all that makes it a Pico 2
project. Any project builds for a board the same way:

```bash
dotnet build -p:ZeroTarget=pico2
dotnet build -p:ZeroTarget=r4                # the Arduino Uno R4
dotnet new zeropico --board r4 -o BlinkyR4   # a project for the Uno R4
```

A Pico 2 build makes three files in `bin/Debug/zero03/pico2/`:

| File | What it is for |
|---|---|
| `Blinky.uf2` | the real board: UF2 is the file format the Pico 2 accepts when you copy a program onto it |
| `Blinky.elf` | the same program, for writing to the board with a Debug Probe (below) |
| `qemu/Blinky.elf` | the emulator: `dotnet run` runs this one |

An Uno R4 build makes only the emulator's `r4/Blinky.elf`, so far.

In the emulator a program behaves like a command on your computer. Its output, its input, its
arguments, its files and its exit code all go to your machine through
[semihosting](../../concepts/glossary.html#semihosting), a channel the emulator provides.
`dotnet run -- one two` passes `one` and `two` to `Main`, as on a computer. A program that writes
a file writes it in your current folder.

QEMU has no Pico 2 or Uno R4. It runs the program on an Arm board of its own with the same
processor, laid out like the real chip: the same addresses for code and RAM, and the same
amounts.

<a id="on-a-real-pico-2"></a>

## Run it on a real Pico 2

### What you need

| Part | Why |
|---|---|
| A Raspberry Pi Pico 2 | The board. Not the original Pico, Pico W or Pico H: those have an older chip ([why](#why-not-the-uno-r3-or-the-original-pico)). |
| A micro-USB cable that carries data | Plugs the Pico 2 into your computer: it powers the board and installs programs. |
| A Raspberry Pi Debug Probe, or any 3.3 V USB-serial adapter | Shows what the program prints. Without one you see only the LED. |

The Debug Probe is a small board from Raspberry Pi with two ports. Its **U** port is a serial
line (a UART) that carries the program's console: what it prints, and what you type. Its **D**
port reaches the chip's debug pins, so the program can be written to the board without pressing
any button, and stopped in a debugger. A USB-serial adapter does only what the U port does.

Wire it like this. No soldering is needed if your board has its pins already fitted:

```text
  computer ──USB── Debug Probe  U ──(3 wires)──── GP0, GP1, GND   the console
                                D ──(3-pin cable)─ Pico 2 DEBUG    install, debug
  computer ──USB── Pico 2                                          power
```

The console wires go to the Pico 2's pins 1 (GP0, the board's TX), 2 (GP1, its RX) and 3
(GND). The console runs at 115200 baud. The **D** cable is optional; the console is not, if you
want to see output.

### Install and watch it run

`dotnet run` with `ZeroRun=board` puts the program on the board instead of in QEMU, and shows
its console in your terminal:

```bash
dotnet run -p:ZeroRun=board
```

It installs the program the first way that works:

1. **From the drive.** Hold the **BOOTSEL** button on the Pico 2 while you plug its USB cable
   in. The board shows up on your computer as a drive named `RP2350`, and the `.uf2` file is
   copied to it. The board restarts and runs the program. This takes the button every time.
2. **Over the Debug Probe.** With the probe's **D** port wired to the Pico 2's DEBUG pins,
   OpenOCD, a program that writes to a chip's flash through a probe, writes the `.elf` file. No
   button is needed. It takes an OpenOCD newer than 0.12.0, the last release, which predates
   the RP2350: `brew install --HEAD open-ocd` builds the current source, which has it.

Then it prints what the board sends until the program ends. The LED blinks five times a second
for five seconds. After a line that says how the program was installed (such as
`Copying Blinky.uf2 to ...`), the terminal shows the two lines from before, then a blank line
and the line the board ends every program with:

```text
Hello from C# on a microcontroller!
Blinked for 5 seconds.

--- exit code 0 ---
```

`dotnet run` exits with the program's exit code.

- **Arguments:** `dotnet run -p:ZeroRun=board -- one two` passes them. A board has no command
  line, so they are written into a copy of the program before it is installed.
- **Typing to a program:** `dotnet run` shows what the board prints but doesn't send it what
  you type. For a program that reads input, open the console in a serial terminal instead,
  such as `screen /dev/cu.usbmodem* 115200` on a Mac. There, what you type is echoed,
  backspace works, and Ctrl-D on an empty line ends the input.
- **Which serial port:** `dotnet run` reads the first USB serial port it finds
  (`/dev/cu.usbmodem*` on macOS, `/dev/ttyACM*` on Linux, a COM port on Windows).
  `-p:ZeroBoardSerial=/dev/cu.usbmodem1102` names another, as the `PICO_SERIAL` environment
  variable does. With none found, it installs the program and says so.
- **Programs that never end,** such as one blinking forever, run until Ctrl+C.
  `-p:ZeroBoardTimeout=60` gives up after a minute instead.
- **Without `dotnet run`:** copy the `.uf2` to the `RP2350` drive yourself. The program runs,
  but with no arguments, and you see its output only in a serial terminal such as
  `screen /dev/cu.usbmodem* 115200` on a Mac.

On the board, a program differs from the emulator in two ways: there are no files
(`File.Open` fails, as it would on a full disk), and the program starts the chip itself, at
150 MHz from its 12 MHz crystal.

If nothing happens:

- The computer doesn't see the board: the USB cable may carry only power. Try another.
- No output: check that the probe's cable is in **U**, not **D**, and the three wires are on
  pins 1, 2 and 3.
- [Use a Pico 2's pins and buses](use-pico2-hardware.html) wires LEDs, buttons and sensors,
  and lists what has been checked on a real board.

## Control the board

`Board` is the hardware every board has: the LED, the chip's registers and a timer.

| Member | What it does |
|---|---|
| `Board.Led(bool on)`, `Board.LedIsOn` | turns the board's LED on or off, and reads it back |
| `Board.StartTicks(hz, &Handler)` | calls `Handler` `hz` times a second, from the timer; false if the timer can't count that rate |
| `Board.StopTicks()` | stops the calls |
| `Board.WaitForInterrupt()` | sleeps until the next interrupt (a tick, for one) has been handled |
| `Board.Read(address)`, `Board.Write(address, value)` | read or write any 32-bit hardware register |
| `Board.ClockHz` | the processor's clock, in cycles per second |

A register is a memory address the chip's hardware answers at: writing a bit there can turn a
pin on, and reading one says whether a timer has stopped. The chip's datasheet lists them.
`samples/Blink.cs` reads and writes the timer's registers, the same on every Cortex-M
(`Check` is the sample's own test helper,
[Opaque() and Check()](../../concepts/glossary.html#opaque-and-check)):

<!-- sample: samples/Blink.cs registers -->
```csharp
// SysTick's control register, the same on every Cortex-M: stopped now,
// so its enable bit reads 0; its reload register reads back a value.
const nuint SysTickControl = 0xE000E010, SysTickReload = 0xE000E014;
Check("SysTick stopped", (Board.Read(SysTickControl) & 1) == 0);
Board.Write(SysTickReload, 12345);
Check("a register reads back", Board.Read(SysTickReload) == 12345);
```

On a Pico 2, this sets the output bit of pin GP15. The pin itself goes high only if it has
already been made an output, which takes more register writes; a `Pin` from
[Use a Pico 2's pins and buses](use-pico2-hardware.html) does all of it:

```csharp no-sample
Board.Write(0xd0000018, 1u << 15);   // Pico 2: GP15 high (SIO GPIO_OUT_SET)
```

Use `Board.Read` and `Board.Write` rather than a pointer. The compiler may merge, move or drop
reads and writes through a pointer: a loop that waits for a register to change can be turned
into one that reads it once. `Board`'s reads and writes happen exactly where they are written.

On a Pico 2 there is more than the LED: pins of your own, buttons, I2C sensors and displays,
serial lines, SPI, PWM, the ADC, interrupts from any of them, the second core, PIO and a console
over USB. [Use a Pico 2's pins and buses](use-pico2-hardware.html) shows each, with its wiring,
and names each part with .NET's names where .NET has the thing.

<a id="the-led-registers-and-interrupts"></a>

## Run code on a timer: interrupts

An interrupt is the hardware stopping your program between two instructions to run a method,
then going back. A timer can do that a number of times a second, which is how a microcontroller
does something on a beat without a loop that counts. `samples/Blink.cs` blinks the LED from
such a method, an interrupt handler written in C#:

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

The handler is static, takes nothing, and is marked `[UnmanagedCallersOnly]`, because the
processor calls it, not C#. The main program starts the timer and sleeps between ticks:

<!-- sample: samples/Blink.cs blink -->
```csharp
unsafe { Check("the timer starts", Board.StartTicks(20, &OnTick)); }
while (s_ticks < 50)
    Board.WaitForInterrupt();
Board.StopTicks();
```

Blink prints:

```text
Blinking for 2.5 seconds...
50 ticks, 10 toggles
200 ticks during C# work, references intact
PASS
```

A handler runs between any two instructions of the rest of the program, so keep it short:
count, set a flag, change a pin. It must not allocate or print. It gets a stack of its own for
the references in its locals, so it can't disturb the code it interrupted; Blink checks that
too (its third line), with a busier handler at 1000 ticks a second while the main program
works.

The build checks the first rule. Warning ZERO027 reports a handler that allocates or may wait
for a lock, in its own code or in what it calls in the library, with the calls that lead there:

```text
warning ZERO027: Handlers.Prints runs in an interrupt and allocates:
  Int32.ToString: System.Number::FormatInt64: ...
```

- **What counts as a handler:** a method passed to `Board.StartTicks`, `Interrupts.Attach` or
  `Pin.OnChange`.
- **What a handler calls** in the program is checked with it.
- **Other methods:** a method marked `[NoAlloc]` or `[NoLock]` gets the same check, in C# and
  F#, whether a handler calls it or not.
  [Check that a method never allocates or waits](../memory/check-a-method-never-allocates.html)
  shows what the check reports and what it allows.
- **Where it runs:** in every build but .NET's. A program for a Pico 2 or an Uno R4 is
  checked against what the library does on the microcontrollers (there `lock` holds
  interrupts off; on Linux it waits on a pthread mutex). A library is checked against all
  four builds of the library at once, where it is built
  ([Limits](../memory/check-a-method-never-allocates.html#limits)).
- **What it can't follow:** calls through a delegate, an interface method, or another library's
  code are reported as such.
- **What it doesn't see:** shared state. Printing a literal or an interpolated string allocates
  nothing, but if the main program was in the middle of printing, the handler's text lands
  inside its output.
- **Versions:** it comes with SDK 0.22.0; 0.21.0 doesn't have it.
- **Turning it off:** `ZeroHandlersCheck=false`.

To share data safely between a handler and the main program, see
[Share data with an interrupt handler](use-pico2-hardware.html#share-data-with-an-interrupt-handler).

For several things going on at once (blink one LED, watch a button, print), a
[fiber](../../concepts/glossary.html#fiber) gives each its own loop: `Fiber.Spawn` each one,
call `Fiber.Sleep` or `Fiber.Yield` in its loop, and `Fiber.Run`
([Use fibers](../concurrency/use-fibers.html)). A fiber's stack is 4 KB by default here;
[Fibers on a microcontroller](../concurrency/use-fibers.html#fibers-on-a-microcontroller) says
what they cost.

<a id="what-fits"></a>

## How much fits

| | Pico 2 | Uno R4 |
|---|---|---|
| RAM a program takes before its heap | about 41 KB (Hello) | 12 to 16 KB |
| RAM left for the heap | the rest of 520 KB | 16 to 20 KB |
| Each of the two stacks | 16 KB | 4 KB |
| Guard after the second stack | 1 KB | 256 bytes |
| What runs | nearly everything the other targets run, a small [language model](../speed/run-a-language-model.html) included | programs that don't need a big heap |

Most of the RAM before the heap is the two stacks ([below](#the-two-stacks)). The language
model's 1.1 MB of weights stay in flash, and its key/value cache, sized for the 64 tokens it
makes, takes 82 KB of RAM.

- **String literals** go to flash too, so the RAM they would cost is free.
- **Flash is read-only.** The chip's memory protection unit makes a write to it fault, in QEMU
  as on a chip. So a bug that writes to a string literal or through a null pointer stops the
  program instead of going unnoticed.
- **Scratch memory starts small.** `Arena.Scratch` (see
  [scratch memory](../../concepts/glossary.html#scratch-memory)) starts each arena with a
  2 KB block on a microcontroller instead of 16 KB, and so does each fiber's scratch arena.
  `Arena.ScratchSize` sets another size, and `Arena.ScratchMaxCapacity` a limit.

### Give each part of a program its own memory

To decide how much of the RAM each part of a program gets, give an
[arena](../../concepts/glossary.html#arena) its own memory with `Arena.FromBuffer`. A struct
with a `fixed` byte array, in a static field, is part of the program's writable data, so it is
counted in the RAM the program takes before its heap. It costs as much flash too, because
statics are stored in flash and copied to RAM at startup: a 4 KB buffer adds 4 KB to both. That
arena never touches the heap and can't grow past its buffer. An arena that does use the heap can
still take a budget, `Arena.Create(..., maxCapacity: n)`. See
[An arena in a buffer of your own](../../concepts/memory.html#an-arena-in-a-buffer-of-your-own).

Keep `stackalloc` buffers small here: on the Uno R4 the whole stack is 4 KB.

### The two stacks

A desktop program has megabytes of stack. Here a program has two small ones, and a method can
use up one of them without recursing at all:

| Stack | Holds | Size |
|---|---|---|
| the processor's stack | return addresses, and the locals that are plain numbers | 16 KB (Pico 2), 4 KB (Uno R4) |
| the [shadow stack](../../concepts/glossary.html#shadow-stack) | the locals that hold references, and structs that contain one; the compiled code keeps them there so it can find them | the same |

A method takes room for all of its locals when it starts, not as it reaches them. A method with
many queries is the usual way to run out. Each query is a struct (see
[Query data](../memory/query-data.html)), and one that holds a lambda goes on the shadow stack,
so twenty queries in `Main` take twenty queries' room for as long as `Main` runs.

Running off the end of the shadow stack would overwrite the data that follows it: a sum then
comes out wrong, a check fails, and the program crashes somewhere else. So the shadow stack ends
in a guard, a sixteenth of its size, that the memory protection unit faults on. The program stops
with a message instead:

```text
  shadow stack, grows up ->           guard: 1 KB (Pico 2), 256 bytes (R4)
  +-------------------------------+---------+
  | Main's frame | a call's | ... | / / / / |  <- a write here stops it:
  +-------------------------------+---------+     "Stack overflow: the
                                                   shadow stack ... ran out"
```

To stay inside it:

- give a method's queries a method of their own, not inlined
  (`[MethodImpl(MethodImplOptions.NoInlining)]`), so their room is taken only while it runs;
- recurse less deeply.

The processor's stack has no such guard: running off it still corrupts memory without a word.

## Prefer float to double

Both processors have a floating-point unit for single precision only. They do `float`
arithmetic in hardware and `double` arithmetic in software, which is many times slower. C#
makes literals and `Math` double, so for loops that need speed (sensors, games, audio), write
`1.5f` and use `MathF`.

## Limits

| | In QEMU | On a real Pico 2 | On a real Uno R4 |
|---|---|---|---|
| Build and run with `dotnet` | yes | yes (`ZeroRun=board`) | no: QEMU only so far |
| Output, input, arguments, exit code | through semihosting | over the UART console | not yet |
| Files | real files on your computer | none: `File.Open` fails | not yet |
| LED, timer interrupts | yes | yes | not yet |
| Pins, I2C, UART, PWM, ADC, PIO, DMA, second core, USB, 150 MHz clock | no: QEMU has no RP2350 | yes ([what was checked](use-pico2-hardware.html#what-has-been-tested-where)) | not yet |

- **Tried on a real board:** Blink, the Pins check and the button example pass on a real Pico 2
  (an RP2350 of stepping A2), installed both ways: from the `RP2350` drive and over a Debug
  Probe.
- **`ZeroRun=board` on Windows** hasn't been tried on a board yet.
- **Arguments on a board** go into a 256-byte slot in the program, at most 8 of them.
- **The RP2350's `double` coprocessor**, which speeds up `double`, isn't used yet.
- **The Pico 2's RISC-V cores** are built for only from the repository, and haven't run on a
  real board ([RISC-V](#risc-v)).

## Why not the Uno R3 or the original Pico

The classic Arduino Uno R3 has 2 KB of RAM, and an 8-bit processor that reads data from flash
with different instructions than from RAM. The smallest program here needs more RAM than that
before it starts. The original Pico, Pico W and Pico H have an RP2040, whose Cortex-M0+ has no
divide instruction and no floating-point unit at all. The RP2350 on the Pico 2 is the better
target, and costs about the same.

## How it works

The microcontrollers use the same bitcode as WebAssembly, DOS and the Commodore 64
([Targets](../../concepts/targets.html)): NativeAOT-LLVM compiles the C# to LLVM bitcode, and
Arm's clang compiles that for the board's processor. Both sides are 32-bit and little-endian,
so unlike on the C64 the bitcode needs no rewriting. Arm Toolchain for Embedded brings
[picolibc](https://github.com/picolibc/picolibc), a C library for microcontrollers, built for
every Cortex-M.

```text
 your .cs ──▶ NativeAOT-LLVM ──▶ bitcode ──▶ Arm's clang + picolibc ──▶ .elf / .uf2
```

`zero-bitcode wasm2arm` writes the program's data as assembly, putting what nothing writes in
read-only data, which stays in flash. At startup, picolibc's code copies the writable data from
flash to RAM and calls `main`. A linker script, the file that tells the linker where code and
RAM are, lays each QEMU board out like the real chip: code at `0x10000000` and 520 KB of RAM for
the Pico 2, 256 KB of flash at 0 and 32 KB of RAM for the R4.

The real Pico 2's program carries its own startup code instead of semihosting: it sets the
clocks to 150 MHz from the 12 MHz crystal, runs the console on UART0, and prints
`--- exit code N ---` and stops the core when the program ends.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository. SDK
projects don't need it.

`Board` is in `lib/Board.cs`. The board runtimes are `arm/runtime.c` (zerocore's native half),
`arm/semihost.c` (QEMU) and `arm/rp2350.c` (a real Pico 2). The linker scripts are
`arm/an505.ld.in` (Pico 2 in QEMU) and `arm/an386.ld.in` (Uno R4 in QEMU).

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

### On a real Pico 2 from the repository

`./build.sh --pico2` writes each program twice: `bin/pico2/<Sample>.elf` for QEMU, and
`bin/pico2/board/<Sample>.uf2` (with its `.elf`) for the board.

```bash
./run.sh --pico2 --board Strings    # copies to the RP2350 drive, or flashes with a Debug Probe
./run.sh --pico2 --board PicoHardware button   # arguments go into a copy of the program
screen /dev/cu.usbmodem* 115200     # to type to a program, such as Quiz
```

The switch to 150 MHz changes the flash interface's timing too. If a board stays silent,
`PICO2_CLOCK=12 ./build.sh --pico2` keeps it on its crystal, which tells a clock problem from a
wiring one.

### Wokwi

Without a board, [Wokwi](https://wokwi.com)'s simulated Pico 2 runs the same `.uf2`. It needs a
free Wokwi CI token, and the script downloads Wokwi's command-line tool on first use:

```bash
export WOKWI_CLI_TOKEN=...          # from https://wokwi.com/dashboard/ci
./run.sh --pico2 --wokwi Blink      # prints the console, exits with the program's exit code
```

Use it for what QEMU can't check: the boot block, clocks, console, LED and interrupts, where it
found three bugs. Not for arithmetic: Wokwi gets `double` division wrong in the last bits (and
one sort in Collections differs), while QEMU runs the same code correctly. Blink, Llama and most
samples print exactly what they print in QEMU.

### Debug on a Pico 2

A program on a board can't be stopped from a print statement. To see why a value is wrong, you
want to stop it at a line, step, and look at its variables. The Debug Probe does that over the
Pico 2's 3-pin debug connector (SWD, Arm's two-wire debug interface), and VS Code drives it as
it drives a debugger on the Mac. The wiring is the one in
[What you need](#what-you-need), with the **D** cable in place.

What's needed, besides the wiring:

- **OpenOCD with RP2350 support.** Its last release, 0.12.0, predates the chip:
  `brew install --HEAD open-ocd` builds the current source, which has it.
- **A GDB for Arm:** `brew install arm-none-eabi-gdb`.
- **VS Code's [Cortex-Debug](https://marketplace.visualstudio.com/items?itemName=marus25.cortex-debug)
  extension.**

Then start the repository's launch entry, **Debug Blink on a Pico 2 (Debug Probe)**. It builds
Blink with debug information, writes it to flash over the probe, and stops at `Main`.
Breakpoints go on C# lines, and the call stack shows an interrupt handler under the code it
interrupted.

```bash
ARM_DEBUG=1 ./build.sh --pico2 Blink   # what the launch entry runs first
```

`ARM_DEBUG=1` has the compiler write line and variable information (ILC `-g`), which costs some
flash, as less gets inlined: Blink grows by 752 bytes, about 2.6%. Without it, programs are as
before.

Static fields need one more step, because the compiler leaves them out of that information.
Next to each program, the build writes `<Sample>.statics.elf`, only for the debugger: each
class's statics, at the addresses the compiler's layout gives them. Watch them by name, as
`BlinkSample::Program::s_ticks`, or plain `s_ticks` when no other class has a field of that name
(that is also what hovering shows). A string shows its characters, an array its `Length` and
`Items`: `*s_words->Items[0]`.

Not described there:

- statics of generic classes (`Comparer<string>`), and of the classes the compiler makes
  (`<>c`);
- the fields after one whose type isn't worked out: a generic struct, or a struct with
  references, which the compiler lays out as it likes. A wrong guess would show a believable
  wrong number, so these are left out instead.

The program is still optimized, so stepping can jump between lines, and a local can show as
unavailable where the compiler keeps it in no fixed place.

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
left out (`NOT_RISCV` in `build.sh`). `lib/`'s timer interrupts are untested there, since QEMU's
empty machine has no timer. Programs are a little bigger than for the Cortex-M33: Tiny is 20 KB
of flash.
