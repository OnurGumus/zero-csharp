---
title: Use a Pico 2's pins
index: 3
---

# Use a Pico 2's pins

This page connects simple parts to a Raspberry Pi Pico 2 and uses them from C#. You will blink
the board's own light, read a button, make an LED brighter and darker, and measure a voltage.
You don't need to know any electronics. Each section shows which wire goes where, and explains
why.

Parts that need more than one signal are in
[Connect sensors and displays](connect-sensors-and-displays.html).

You need a real Pico 2 and must have installed a program on it once, as in [Run on a real Pico
2](run-on-a-real-pico-2.html). The emulator has none of the hardware used here.

## Before you connect anything

**You need a breadboard and some jumper wires.** A breadboard is a plastic board full of holes.
You push parts and wires into the holes, and nothing is soldered. Inside, the five holes of
each short row are joined. Two wires in the same short row are therefore connected to each
other. The Pico 2 (with headers) sits across the gap in the middle, so that each of its pins
gets a row of its own.

**Electricity needs a way back.** Current flows from a pin through your part and back to a pin
called **GND** (ground), which is the 0 V that everything is measured from. A part with only
one wire connected does nothing.

Four rules protect the board:

- **Unplug the USB cable before you change any wire.** Plug it in again when you have checked
  the wiring.
- **Never give a GP pin more than 3.3 V.** Pin 40 (VBUS) carries the 5 V of the USB cable, so
  don't connect it to a GP pin.
- **Never connect a power pin straight to GND.** Those are pins 36 (3V3), 39 (VSYS) and 40
  (VBUS). That is a short circuit.
- **Always put a resistor in series with an LED.** A resistor limits the current. Without it,
  an LED can take more than the pin can give, and either of them can be damaged.

A pin can drive an LED, but not a motor. It gives only a few thousandths of an ampere.

<a id="the-pins"></a>

## Which pin is which

Hold the board with the USB connector at the top. The pins are numbered 1 to 40 around it, down
the left side and up the right side. Those are the numbers in square brackets on this page.

Most pins also have a name such as GP15. This is the number that you use in C#. **GPIO** stands
for "general-purpose input/output": a pin that your program can use as it likes. The program
can **drive** a GPIO pin, which means that it puts 3.3 V (high) or 0 V (low) on the pin. Or it
can **read** the pin, which tells whether something outside makes it high or low.

```text
             USB
      +--------------+
 GP0  | 1         40 |  VBUS
 GP1  | 2         39 |  VSYS
 GND  | 3         38 |  GND
 GP2  | 4         37 |  3V3_EN
 GP3  | 5         36 |  3V3 (out)
 GP4  | 6         35 |  ADC_VREF
 GP5  | 7         34 |  GP28
 GND  | 8         33 |  GND
 ...                 ...
 GP14 | 19        22 |  GP17
 GP15 | 20        21 |  GP16
      +--------------+
```

- Leave **GP0 and GP1** free. The program's printed output goes through them to the Debug
  Probe.
- **GP25** has no pin on the outside. It is connected to the board's own LED.
- **3V3 (out)**, pin 36, gives 3.3 V to the parts that you connect.

<a id="run-an-example"></a>

## Set up the project

Make a project as in [Build for
microcontrollers](build-for-microcontrollers.html#run-a-program-in-the-emulator), and put these
lines at the top of `Program.cs`:

```csharp no-sample
using System;
using System.Device.Gpio;
using System.Threading;
using Hardware;
using Rp2350;
```

Then take out what the template's `Program` class contains and put in the example that you want
to try. Here is the whole file for the first one:

```csharp no-sample
public static class Program
{
    public static int Main()
    {
        // the example's lines go here
        return 0;
    }
}
```

The button example has a field and methods of its own. Put those in the class, next to `Main`,
and call the method from `Main` with `Button();`.

Connect the part, plug the board in with the BOOTSEL button held down, and run:

```bash
dotnet run -p:ZeroRun=board
```

## Turn a pin on and off

This example blinks the board's own LED, so there is nothing to connect:

<!-- sample: samples/PicoHardware.cs blink -->
```csharp
Pin led = Pin.Open(25, PinMode.Output);  // the Pico 2's own LED
for (int i = 0; i < 10; i++)
{
    led.Toggle();
    Fiber.Sleep(250);                    // milliseconds
}
```

The LED changes ten times, once every quarter of a second. That makes five blinks in two and a
half seconds.

`Pin.Open(25, PinMode.Output)` prepares pin GP25 for your program to drive. It starts low, so
the LED is off. `Toggle()` switches it to the other state. `High()` and `Low()` set a state
directly.

`Fiber.Sleep(250)` waits 250 milliseconds. In a program with several
[fibers](../../reference/glossary.html#fiber), which are functions that take turns, the others
run in the meantime.

## Read a button

A push button is two pieces of metal that touch while you press it. Connect one side to GP15
and the other side to GND:

```text
 GP15 [20] ----+
               |
             [   ]  button
               |
 GND  [18] ----+
```

While you press the button, GP15 is connected to 0 V, so the program reads `Low`. But when you
let go, the pin is connected to nothing at all. It then picks up electrical noise from around
it and reads high or low at random.

The cure is a **pull-up resistor**. It connects the pin weakly to 3.3 V. With the button up,
the pin reads `High`. With the button down, the direct connection to 0 V wins, and the pin
reads `Low`. The chip has such resistors built in, and `PinMode.InputPullUp` turns one on, so
you don't need to add a part:

| Button | GP15 is connected to | The program reads |
|---|---|---|
| up | 3.3 V, through the pull-up | `High` |
| down | 0 V, directly | `Low` |

The program below doesn't ask for the state again and again. `OnChange` tells the chip to call
`OnPressed` each time the pin goes from high to low (`Falling`), which is each time the button
goes down:

<!-- sample: samples/PicoHardware.cs button -->
```csharp
static int s_presses;

// Runs in an interrupt, each time GP15 falls: the button went down.
static void OnPressed(Pin pin, PinEventTypes events)
{
    Interlocked.Increment(ref s_presses);
}

static void Button()
{
    Pin button = Pin.Open(15, PinMode.InputPullUp);
    Console.WriteLine(button.Read() == PinValue.Low
        ? "pressed" : "not pressed");
    // SAFETY: OnPressed is a static method; it lives as long as the program.
    unsafe { button.OnChange(PinEventTypes.Falling, &OnPressed); }
    while (Volatile.Read(ref s_presses) < 5)
        Board.WaitForInterrupt();            // sleep until it changes
    Console.WriteLine("pressed 5 times");
}
```

It prints `not pressed` (or `pressed`, if you hold the button down as it starts), and after
five presses it prints the second line:

```text
not pressed
pressed 5 times
```

`OnPressed` is an interrupt handler. The chip stops `Main` between two instructions, runs the
method and lets `Main` go on. So keep it short, and don't create objects or print in it. The
count is changed with `Interlocked` and read with `Volatile`, so that `Main` always sees the
newest value. [Run code on a timer](use-timers-and-interrupts.html#keep-the-handler-short)
explains these rules, and the warning that the build gives when a handler breaks one.

**One press may count as two.** The metal inside a button bounces: it closes and opens a few
times within about a millisecond. If you must count exactly, ignore a change that comes too
soon after the last one.

<a id="dim-an-led"></a>

## Make an LED brighter and darker

A pin is either on or off, so it can't give half the light. But it can switch on and off so
fast that you can't see it. If it is on for half of the time, the LED looks half as bright.

The share of the time that the pin is on is called the **duty cycle**. It goes from 0 (always
off) to 1 (always on):

```text
 duty cycle 0.25   ██______██______██______██______    dim
 duty cycle 0.75   ██████__██████__██████__██████__    bright
```

This method is called **PWM** (pulse-width modulation). The chip has hardware that does the
switching, so your program only sets the duty cycle.

You need an LED and a 330 Ω resistor. The resistor's direction doesn't matter, but the LED's
does. Its longer leg goes towards the resistor:

```text
 GP15 [20] ---[ 330 Ω ]---|>|--- GND [18]
                          LED (long leg towards the resistor)
```

<!-- sample: samples/PicoHardware.cs fade -->
```csharp
PwmChannel led = PwmChannel.Open(15, frequency: 1000, dutyCycle: 0);
led.Start();
for (int step = 0; step <= 100; step++)
{
    led.DutyCycle = step / 100.0;        // 0: off .. 1: fully on
    Fiber.Sleep(20);
}
led.Stop();
```

The LED goes from off to fully on in about two seconds. There are 101 steps of 20 milliseconds
each. The `frequency` of 1000 means that the pin goes on and off 1000 times a second, which is
too fast to see.

If the LED stays dark, turn it around.

PWM controls more than light. A small **servo**, a motor that turns to an angle, expects 50
pulses a second, each 5 to 10% of the time long, and the length sets the angle. Motor speed
controllers and buzzers use PWM too. Connect only the signal wire of a servo to a GP
pin. Its power has to come from somewhere else, because a pin can't give enough. Join the GND of
that power supply to a GND pin of the Pico 2 too, or the servo can't read the signal.

Neighbouring pins work in pairs, such as GP14 and GP15. Both pins of a pair always have the
same frequency, though each has its own duty cycle.

<a id="measure-a-voltage-and-the-chips-temperature"></a>

## Measure a voltage

Some parts don't say just on or off. A knob or a light sensor gives a voltage somewhere between
0 and 3.3 V. The chip can measure it with its **ADC** (analog-to-digital converter), which
turns a voltage into a number from 0 (0 V) to 4095 (3.3 V).

Only three pins can do this: GP26, GP27 and GP28. In C# they are inputs 0, 1 and 2. Input 0 is
GP26, which is pin 31 on the board.

The chip has a temperature sensor inside too, so you can try this without connecting anything:

<!-- sample: samples/PicoHardware.cs temperature -->
```csharp
double celsius = Adc.ReadTemperature();
int raw = Adc.Read(0);                   // GP26: 0 .. 4095
Console.WriteLine($"{celsius:F1} C, GP26 at {raw * 3.3 / 4096:F2} V");
```

It prints one line with the temperature of the chip in degrees Celsius and the voltage on GP26.
With nothing connected to GP26, that voltage means nothing.

A battery often has more than 3.3 V, and that would damage the pin. It has to go through a
**voltage divider** first: two resistors in a row that pass on only a fixed part of the
voltage.

## If it doesn't work

- **Nothing happens at all.** Run the first example, which needs no wiring. If the board's own
  LED blinks, the program and the board are fine, and the problem is in the wires.
- **Check the pin numbers.** GP15 is the pin with the number 20 on the board. It is easy to use
  pin 15 by mistake.
- **Check that every part has a wire to GND.**
- **`The RP2350's pins are GPIO 0 to 47.`** An `ArgumentOutOfRangeException` with this text
  means that the number given to `Pin.Open` is not a GPIO number at all. The Pico 2 has fewer
  than that on the outside: GP0 to GP22 and GP26 to GP28.

## The names are .NET's

If you have used .NET IoT on a Raspberry Pi, you know many of these names. `PinMode`,
`PinValue` and `PinEventTypes` come from `System.Device.Gpio`, and `PwmChannel` has the same
properties as .NET's. What only the Pico 2 has is in the `Rp2350` namespace. The
[reference](../../reference/library/index.html) lists every member.

`High`, `Low` and `Toggle` are fast. With a constant pin number, each is two machine
instructions, and no interrupt can come in the middle of the change.

<a id="what-has-been-tested-where"></a>

## What has been tested where

Not everything on the microcontroller pages can be tested automatically, because the emulator
has no RP2350, which is the Pico 2's chip.

| Part | How it is tested |
|---|---|
| the processor, timer interrupts, `RingBuffer`, `CriticalSection`, the SPI controller, the PIO assembler | automatically, in the emulator |
| pins, I2C, UART, PWM, ADC, PIO, DMA, the second core, USB, the 150 MHz clock | only on the chip, by the repository's test programs, which somebody starts by hand |

The test programs for the chip need no wiring. So they check the chip and the library, but not
a particular sensor or display. The blinking program, the pin tests and the button example have
been run on a real board. If something on these pages fails on yours, please [report
it](https://github.com/OnurGumus/zero-csharp/issues).

<a id="use-the-second-core"></a>

## Use the Pico 2's second core

The Pico 2's chip has two processor cores, so it can do two pieces of work at the same moment.
An ordinary program uses only the first one, core 0. This part starts a method on the second
one, core 1, and brings its results back to `Main`.

This is useful when one job must not wait for another: for example, one core calculates while
the other reads sensors and prints.

You need a real Pico 2, because the emulator's board has one core. There, `LaunchCore1` throws
`PlatformNotSupportedException` with
`This board has one core (QEMU's stands in for the RP2350's two).` [Run on a real Pico
2](run-on-a-real-pico-2.html) shows how to install a program.

### Start a method on core 1

Core 1 looks for prime numbers here, and `Main`'s core counts them:

<!-- sample: samples/PicoHardware.cs core1 -->
```csharp
static readonly RingBuffer<int> s_results = new(16);

// Core 1: work, no printing, no new objects; results through a ring.
[UnmanagedCallersOnly]
static void Core1Main()
{
    for (int n = 2; n < 1000; n++)
    {
        bool prime = true;
        for (int d = 2; d * d <= n && prime; d++)
            prime = n % d != 0;
        if (prime)
            while (!s_results.TryWrite(n)) { }
    }
    while (!s_results.TryWrite(0)) { }       // done
}

static void Core1()
{
    // SAFETY: a static [UnmanagedCallersOnly] method.
    unsafe { Multicore.LaunchCore1(&Core1Main); }
    int count = 0;
    while (true)
    {
        if (!s_results.TryRead(out int prime))
            continue;
        if (prime == 0)
            break;
        count++;
    }
    Console.WriteLine($"core 1 found {count} primes below 1000");
}
```

Put these members in the `Program` class of a project made with `dotnet new zeropico`, and call
`Core1()` from `Main`. Add these lines at the top of the file:

```csharp no-sample
using Hardware;
using Rp2350;
```

The program prints:

```text
core 1 found 168 primes below 1000
```

`Multicore.LaunchCore1(&Core1Main)` starts the method and returns as soon as core 1 has taken
it, so both cores then run at the same time. As with a timer handler, the method is `static`,
has no parameters and is marked `[UnmanagedCallersOnly]`, because the hardware starts it.
`&Core1Main` is the method's address, and passing one needs an `unsafe` block.

The two cores share the same memory, but they must not change the same data at the same moment.
So the results go through a `RingBuffer`, a queue with a fixed number of places in which one
side writes and the other reads:

```text
 core 1                      s_results (16 places)          core 0
 finds 2, 3, 5, ...  ──TryWrite──▶ [2][3][5][ ]... ──TryRead──▶ counts them
```

`TryWrite` returns `false` while the queue is full, and `while (!s_results.TryWrite(n)) { }`
tries again until core 0 has made room. A 0 at the end tells core 0 that there are no more
results.

### What core 1 must not do

The console and the memory allocator were written for one core. So code on core 1 may not
print, and it may not create objects or strings with `new`. If it does either, the program
stops with one of these messages:

```text
zero mode: core 1 printed (Console): leave that to core 0
zero mode: core 1 allocated (new, a string, a list): leave that to core 0
```

Do these on core 0 instead: create the objects before you start core 1, and send the results
back for printing. Fibers don't run on core 1 either.

To share something other than a queue, use `Volatile` and `Interlocked` for single numbers, or
a [`CriticalSection`](use-timers-and-interrupts.html#change-several-fields-together) when
several fields have to change together.

### Details

- You can start core 1 once in a program. A second call throws `InvalidOperationException` with
  `Core 1 has already been started.`
- Core 1 has two stacks of 8 KB each, half of what `Main` has ([the two
  stacks](fit-a-microcontroller-program.html#the-two-stacks)).
- When the method returns, core 1 sleeps. When the program ends, on either core, both stop.
- An exception on core 1 that nothing catches ends the program.

<a id="the-console-over-usb"></a>
<a id="share-data-with-an-interrupt-handler"></a>
<a id="talk-to-a-sensor-over-i2c"></a>
<a id="talk-to-a-display-or-memory-over-spi"></a>
<a id="send-and-receive-over-a-serial-line"></a>
<a id="run-your-own-protocol-on-pio"></a>

## See also

| You want to | Read |
|---|---|
| connect a sensor, a display, a GPS module or a light strip | [Connect sensors and displays](connect-sensors-and-displays.html) |
| run code at a steady rate, or pass data out of a handler | [Run code on a timer](use-timers-and-interrupts.html) |
| see printed output without a Debug Probe | [See the output without a probe](run-on-a-real-pico-2.html#see-the-output-without-a-probe) |

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

This section is for people working on zero-csharp itself, with a clone of the repository.

Every example here and on [Connect sensors and displays](connect-sensors-and-displays.html) is
a part of `samples/PicoHardware.cs`. Build it, then run one part on the board with its wiring
in place. With no part, it blinks the LED and prints the temperature:

```bash
./build.sh --pico2 PicoHardware
./run.sh --pico2 --board PicoHardware button    # or sensor, serial, spi, fade,
                                                # ring, core1, pio, usb
```

The tests to run on a real board are `samples/Pins.cs`, `Buses.cs`, `Cores.cs`, `Pio.cs` and
`UsbConsole.cs`.

This section is for people working on zero-csharp itself, with a clone of the repository.

The example is part of `samples/PicoHardware.cs`:
`./run.sh --pico2 --board PicoHardware core1`. The test is `samples/Cores.cs`, which runs only
on a real board. The code is in `lib/Multicore.cs` and `arm/rp2350.c`.
