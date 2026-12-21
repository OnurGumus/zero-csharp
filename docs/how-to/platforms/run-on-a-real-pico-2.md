---
title: Run on a real Pico 2
index: 100
---

# Run on a real Pico 2

This page takes a program that already runs in the emulator and puts it on a Raspberry Pi Pico
2 on your desk. The board's light blinks, and what the program prints appears in your terminal.

You need the `Blinky` project from [Build for
microcontrollers](build-for-microcontrollers.html#run-a-program-in-the-emulator). It is made
with `dotnet new zeropico -o Blinky`.

## What you need

| Part | What it is for |
|---|---|
| Raspberry Pi Pico 2 | The board. The older Pico, Pico W and Pico H don't work, because they have a different chip ([why](build-for-microcontrollers.html#older-boards-dont-work)). |
| A micro-USB cable that carries data | Connects the board to your computer. It powers the board and installs the program. Some cables only charge, and those don't work. |
| Raspberry Pi Debug Probe (recommended) | A small tool that shows on your computer what the program prints. |

Buy the Pico 2 **with headers** if you don't want to solder. Headers are the two rows of metal
pins that wires and breadboards plug into. The board without them has only holes.

You can start with the board and the cable alone. You will then see the light blink, but not
the printed lines. There are three ways to see those:

- **A Debug Probe.** This page uses it, because it can also install the program for you.
- **A USB-serial adapter for 3.3 V.** It connects to the same three pins and shows the printed
  lines, but it can't install a program. Make sure that it is a 3.3 V adapter and not a 5 V
  one, because the Pico 2's pins work with 3.3 V.
- **The board's own USB cable.** This needs no extra part, but the program must ask for it
  ([below](#the-console-over-usb)).

## Connect the Debug Probe

If you don't have a probe, go on to [the next section](#install-and-watch-it-run).

The Pico 2 has no screen, so the program sends its text out through a pin, one bit after
another. That is called a serial line, or **UART**. The probe receives it and passes it to your
computer over USB. On the probe, this is the port marked **U**.

The port marked **D** is for something else. It connects to the chip's debug pins, through
which the probe can write a program into the board without your pressing any button. It is
optional.

**Unplug both USB cables before you connect the wires.** Wires that touch the wrong pin while
the power is on can damage the board or the probe.

Hold the board with its USB connector at the top. Pin 1 is then at the top left, and pins 2 and
3 are below it. Connect the three wires of the **U** port like this:

| Wire from the probe's U port | Pico 2 pin | What it carries |
|---|---|---|
| yellow (the probe receives) | 1, called GP0 | what the program prints |
| orange (the probe sends) | 2, called GP1 | what you type |
| black (GND) | 3, called GND | ground |

**Ground** is the 0 V that both sides measure from. Without this wire, neither side can tell a
high voltage from a low one, so it is always needed.

With everything connected, it looks like this. The board gets no power from the probe, so it
needs its own USB cable too:

```text
  computer ──USB── Debug Probe  U ──(3 wires)──── GP0, GP1, GND   the console
                                D ──(3-pin cable)─ Pico 2 DEBUG    install, debug
  computer ──USB── Pico 2                                          power
```

The **D** cable goes to the 3-pin connector marked DEBUG at the other end of the board. A Pico
2 without headers has no connector there, only three pads that need soldering.

## Install and watch it run

1. Unplug the Pico 2 from USB.
2. Hold down the **BOOTSEL** button on the board, plug the cable in, and then let the button
   go. The board now shows up on your computer as a drive named `RP2350`.
3. In the project's folder, run:

   ```bash
   dotnet run -p:ZeroRun=board
   ```

`ZeroRun=board` tells `dotnet run` to use the real board instead of the emulator. It builds the
program, copies `Blinky.uf2` to the drive, and the board restarts by itself and runs it.

The light blinks five times a second for five seconds. With a probe connected, the terminal
shows how the program was installed (a line such as `Copying Blinky.uf2 to ...`) and then what
it printed:

```text
Hello from C# on a microcontroller!
Blinked for 5 seconds.

--- exit code 0 ---
```

The board itself adds the last line when a program ends. `dotnet run` waits for it and then
exits with the same code. With no probe or adapter connected, `dotnet run` installs the program
and ends at once with this message instead:

```text
Installed. No serial port found for its console (set PICO_SERIAL, or ZeroBoardSerial, to one).
```

The program is now stored in the board's flash. It runs again each time the board gets power,
until you install another one.

### Install without the button

Holding the button for every new version gets tiring. If the probe's **D** port is connected,
you can leave the button alone. When there is no `RP2350` drive, `dotnet run -p:ZeroRun=board`
writes the program through the probe.

For this it uses OpenOCD, a program that writes to a chip through a probe. You need a version
newer than the last release, 0.12.0, because that one doesn't know the Pico 2's chip. On a Mac,
this builds the current source:

```bash
brew install --HEAD open-ocd
```

## Pass arguments and choose the port

**Arguments** go after two dashes, as for any `dotnet run`. A board has no command line, so
they are written into a copy of the program before it is installed. There is room for at most 8
arguments, and 239 bytes in all, counting one more byte for each argument:

```bash
dotnet run -p:ZeroRun=board -- one two
```

**The serial port** is the name your computer gives the probe. `dotnet run` takes the first USB
serial port that it finds: `/dev/cu.usbmodem*` on macOS, `/dev/ttyACM*` on Linux or a COM port
on Windows. If it picks the wrong one, name the right one, here or in the `PICO_SERIAL`
environment variable:

```bash
dotnet run -p:ZeroRun=board -p:ZeroBoardSerial=/dev/cu.usbmodem1102
```

**A program that never ends**, such as one that blinks forever, keeps `dotnet run` waiting
until you press Ctrl+C. The program on the board goes on. To stop waiting after a minute, add
`-p:ZeroBoardTimeout=60`. `dotnet run` then exits with code 124.

## Type to a program

`dotnet run` shows what the board prints, but it doesn't send what you type. For a program that
reads input, open the port in a serial terminal instead. macOS and most Linux systems have one
called `screen`:

```bash
screen /dev/cu.usbmodem* 115200     # Ctrl-A, then K, to leave
```

`115200` is the speed of the console, in bits per second (its **baud rate**). Both sides must
use the same speed. In this terminal you see what you type, backspace works, and Ctrl-D on an
empty line ends the input.

You can also install without `dotnet run`: hold BOOTSEL, plug the board in and copy the `.uf2`
file to the `RP2350` drive yourself. The program then gets no arguments, and only a serial
terminal shows its output.

<a id="the-console-over-usb"></a>

## See the output without a probe

`UsbSerial.Start()` makes the board's own USB connector act as a serial port on your computer.
Everything the program prints then goes there too, so you need no Debug Probe and no wires.

Put these lines in `Main`, and `using Rp2350;` at the top of the file:

<!-- sample: samples/PicoHardware.cs usb -->
```csharp
UsbSerial.Start();
while (!UsbSerial.IsConnected)           // until a terminal opens it
    Board.WaitForInterrupt();
Console.WriteLine("hello over USB");
string? line = Console.ReadLine();
Console.WriteLine($"you typed {line}");
```

The loop waits until a terminal on your computer opens the port. It is there because output is
thrown away while no terminal has the port open. Your computer needs a moment to notice the new
port, and you need a moment to open it.

Install the program with the BOOTSEL button, and then open the port:

```bash
screen /dev/cu.usbmodem* 115200     # macOS; on Linux /dev/ttyACM0
```

The terminal shows `hello over USB`. Type a line and press Enter, and the program answers with
`you typed` and your line.

While a terminal has the port open, the program waits for it if it is slow. When you unplug the
cable, the output is thrown away again and the program goes on. It doesn't hang.

## When something goes wrong

**The computer doesn't see the board.** The USB cable may carry only power. Try another one,
and hold BOOTSEL while you plug it in.

**The light blinks but nothing is printed.** Check that the probe's three wires come from its
**U** port and not from **D**, and that they are on pins 1, 2 and 3. If all three are there,
the yellow and orange wires may be swapped.

These are the messages `dotnet run -p:ZeroRun=board` can stop with:

| Message | What to do |
|---|---|
| `No Pico 2 to install on: hold BOOTSEL while plugging it in (it shows up as a drive named RP2350), or connect a Debug Probe and install a current OpenOCD, one with RP2350 support` | There is no `RP2350` drive and no OpenOCD. Do either of the two things it names. |
| `this OpenOCD has no RP2350 support` | Your OpenOCD is too old. Install a current one, as [above](#install-without-the-button). |
| `OpenOCD couldn't write the program (above): is the Debug Probe's D port wired to the Pico 2's DEBUG pins, and the Pico 2 powered?` | Check the D cable, and that the board has its own USB cable. Or use the BOOTSEL button. |
| `There is no serial port ...` | The name in `ZeroBoardSerial` or `PICO_SERIAL` is wrong, or the probe isn't plugged in. |
| `Can't read ... for its console: ... (are you in the dialout group?)` | On Linux, your user may not open serial ports. Add it to the `dialout` group and log in again. |
| `Can't open ... for its console` | Another program, such as `screen`, may be using the port. Close it. |

## Differences from the emulator

The same C# runs in both, with these differences on the board:

- **There are no files.** `File.Open` fails, as it would on a full disk.
- **The console is a serial line** and not a channel into your computer, so output needs one of
  the three ways above.
- **The pins, the buses and the second core are there.** [Use a Pico 2's
  pins](use-pico2-hardware.html) is the place to start with them.

The blinking program, the button example, and the repository's test of the pins have been run
on a real Pico 2 (with an RP2350 of stepping A2). They were installed both ways, from the
`RP2350` drive and over a Debug Probe. `ZeroRun=board` hasn't been tried with a board on
Windows yet.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

### Run a sample on the board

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

### Debug on a Pico 2

A print statement can't show you why a value is wrong at a certain line. For that, you want to
stop the program there, step through it and look at its variables. The Debug Probe can do this
through the Pico 2's 3-pin debug connector (SWD, Arm's two-wire debug interface), and VS Code
drives it as it drives a debugger for a program on your Mac. Connect the probe [as
above](#connect-the-debug-probe), with the **D** cable in place.

You also need:

- **OpenOCD with RP2350 support**, from `brew install --HEAD open-ocd`, as
  [above](#install-without-the-button).
- **A GDB for Arm:** `brew install arm-none-eabi-gdb`.
- **VS Code's
  [Cortex-Debug](https://marketplace.visualstudio.com/items?itemName=marus25.cortex-debug)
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
`BlinkSample::Program::s_ticks`, or plain `s_ticks` when no other class has a field of that
name (that is also what hovering shows). A string shows its characters, an array its `Length`
and `Items`: `*s_words->Items[0]`.

Some statics are not described there:

- statics of generic classes (`Comparer<string>`), and of the classes the compiler makes
  (`<>c`);
- the fields after one whose type isn't worked out: a generic struct, or a struct with
  references, which the compiler lays out as it likes. A wrong guess would show a believable
  wrong number, so these are left out instead.

The program is still optimized, so stepping can jump between lines, and a local can show as
unavailable where the compiler keeps it in no fixed place.

### Wokwi

Without a board, [Wokwi](https://wokwi.com)'s simulated Pico 2 runs the same `.uf2`. It needs a
free Wokwi CI token, and the script downloads Wokwi's command-line tool on first use:

```bash
export WOKWI_CLI_TOKEN=...          # from https://wokwi.com/dashboard/ci
./run.sh --pico2 --wokwi Blink      # prints the console, exits with the program's exit code
```

Use it for what QEMU can't check: the boot block, clocks, console, LED and interrupts, where it
found three bugs. Don't use it to check arithmetic: Wokwi gets `double` division wrong in the
last bits (and one sort in Collections differs), while QEMU runs the same code correctly.
Blink, Llama and most samples print exactly what they print in QEMU.
