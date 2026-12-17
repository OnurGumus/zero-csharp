---
title: Use a Pico 2's pins and buses
index: 6
---

# Use a Pico 2's pins and buses

A program on a microcontroller is about what is wired to it: an LED to light, a button to read, a
sensor to ask, a display to draw on. The Pico 2's chip, the RP2350, has hardware for each of those:
pins it can drive and read, controllers for the buses sensors and displays use, timers, PWM, an ADC,
a second core, and PIO, small state machines that run protocols no controller has. This page takes
them one at a time. For each part it says what the part is for, which pins it uses, the C#, and what
you see when it runs.

[Build for microcontrollers](build-for-microcontrollers.html) comes first: it makes a Pico 2
project, runs it in the emulator, and installs it on a real board. This page assumes you have done
that.

## Run an example

Every example on this page needs a real Pico 2. The emulator, QEMU, has no RP2350, so it can't run
the pins, buses or the second core ([What has been tested where](#what-has-been-tested-where)).

1. Make a project from the `zeropico` template, as in
   [Run a program in the emulator](build-for-microcontrollers.html#run-a-program-in-the-emulator).
2. In its `Program.cs`, take out what the template's `Program` class holds (`s_ticks`, `OnTick`
   and the body of `Main`) and put the example there:

   - An example that is only statements goes inside `Main`, before a `return 0;`.
   - An example with methods and fields of its own (`Button`, `Ring`, `Core1`) goes in the class
     beside `Main`, and `Main` calls that method: `Button(); return 0;`.

   Add these lines at the top:

   ```csharp no-sample
   using System.Device.Gpio;
   using System.Runtime.InteropServices;
   using System.Threading;
   using Hardware;
   using Rp2350;
   ```

3. Wire the part as the section shows.
4. Install it and watch its console, as in
   [Run it on a real Pico 2](build-for-microcontrollers.html#run-it-on-a-real-pico-2):

   ```bash
   dotnet run -p:ZeroRun=board
   ```

The names are .NET's where .NET has the thing: `PinMode`, `PinValue` and `PinEventTypes` from
`System.Device.Gpio`, `I2cDevice`'s and `SpiDevice`'s methods, `PwmChannel`'s properties,
`Parity` and `StopBits` from `System.IO.Ports`. The Pico 2's own types live in the `Rp2350`
namespace, and `RingBuffer` and `CriticalSection` in `Hardware`; the
[reference](../../reference/index.html) has every member.

## The pins

The Pico 2's two rows of pins are numbered 1 to 40 around the board; most are GPIO pins, GP0 to
GP28, which a program can drive high (3.3 V) or low (0 V), or read. This page names GPIO numbers;
the board's pin numbers are in brackets.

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

- **GP0 and GP1** are the console's UART (the Debug Probe's). Leave them free.
- **GP25** is the board's own LED.

## Turn a pin on and off

An output pin switches whatever is wired to it on and off. This example blinks the board's own LED,
so it needs no wiring. `Pin.Open` hands a pin to the program, as an output or an input:

<!-- sample: samples/PicoHardware.cs blink -->
```csharp
Pin led = Pin.Open(25, PinMode.Output);  // the Pico 2's own LED
for (int i = 0; i < 10; i++)
{
    led.Toggle();
    Fiber.Sleep(250);                    // milliseconds
}
```

**What you see:** the LED turns over ten times, every quarter of a second: five blinks in two and a
half seconds. `Fiber.Sleep(250)` waits 250 milliseconds; inside a
[fiber](../../concepts/glossary.html#fiber) it lets the other fibers run meanwhile.

`High`, `Low` and `Toggle` are each one store to the chip's SIO block: with a constant pin number, a
`mov` and a `str`, nothing to read first, nothing an interrupt could come in between.

## Read a button

An input pin tells the program whether something connects it to 3.3 V or to ground. A button
connects a pin to ground when pressed. Unpressed, the pin is connected to nothing and reads
whatever it picks up, so `PinMode.InputPullUp` turns on a resistor inside the chip that pulls it up
to 3.3 V: it reads `High` until the button pulls it `Low`.

```text
 GP15 [20] ----+
               |
             [   ]  button
               |
 GND  [18] ----+
```

Instead of reading it over and over, `OnChange` calls a method each time the pin changes:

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

**What you see:** `not pressed` (or `pressed`, if you hold the button as it starts), then, after
five presses, `pressed 5 times`.

`OnPressed` runs in an interrupt: between any two instructions of the rest of the program, as soon as
the pin changes. Keep it short (count, set a flag), don't allocate or print in it, and share data with
the main program through static fields read and written with `Volatile` or `Interlocked`, as here.
The build checks part of this: warning ZERO027 reports a handler that allocates or may wait for a
lock, in its own code or in what it calls, and `[NoAlloc]` or `[NoLock]` on a helper of yours gets
the same check
([Run code on a timer](build-for-microcontrollers.html#run-code-on-a-timer-interrupts)).
`Board.StartTicks` handlers, as in [the ring buffer example](#share-data-with-an-interrupt-handler),
are checked the same way.

- **Bounce:** a real button bounces, closing and opening a few times in a millisecond; a program
  that must count presses exactly ignores changes that come too soon after the last.

## Talk to a sensor over I2C

I2C lets one pair of wires carry many devices: temperature and pressure sensors, most small
displays. The two wires are SDA (data) and SCL (clock), and each device answers at its own address.
The bus needs pull-up resistors, which breakout boards nearly always have.

```text
 Pico 2              sensor
 3V3  [36] -------- VCC
 GND  [38] -------- GND
 GP4  [6]  -------- SDA
 GP5  [7]  -------- SCL
```

<!-- sample: samples/PicoHardware.cs sensor -->
```csharp
I2cController i2c = I2cController.Open(0, sdaPin: 4, sclPin: 5);
I2cTarget sensor = i2c.Target(0x76);     // a BME280's address
Span<byte> id = stackalloc byte[1];
I2cError error = sensor.TryWriteRead([0xd0], id); // register 0xd0
if (error == I2cError.None)
    Console.WriteLine($"chip id 0x{id[0]:x2}");  // 0x60: a BME280
else if (error == I2cError.AddressNotAcknowledged)
    Console.WriteLine("nothing answers at 0x76: check the wiring");
else
    Console.WriteLine("the bus failed (no pull-ups?)");
```

**What you see:** with a BME280 sensor wired up, `chip id 0x60`. With nothing at that address, the
line that says to check the wiring.

`WriteRead` writes the register's number and reads its value without letting go of the bus, as most
sensors want.

- **Errors:** the `Try` methods return what went wrong as an `I2cError` (no answer at the address, a
  refused byte, another controller took the bus, a timeout); `Read`, `Write` and `WriteRead` throw
  `IOException` instead, as .NET's do.
- **.NET IoT drivers:** a driver written for .NET IoT (dotnet/iot) takes a
  `System.Device.I2c.I2cDevice`: `sensor.AsSystemDevice()` gives it one.

## Send and receive over a serial line

A UART sends bytes one bit at a time on one wire and receives on another. GPS modules, other
boards and USB-serial adapters talk this way. Cross the wires: one side's TX goes to the other's RX.

```text
 Pico 2              the other side
 GP4  [6]  (TX) ---> RX
 GP5  [7]  (RX) <--- TX
 GND  [8]  -------- GND
```

<!-- sample: samples/PicoHardware.cs serial -->
```csharp
Uart uart = Uart.Open(1, txPin: 4, rxPin: 5, baudRate: 9600);
uart.Write("hello\r\n");
while (true)
{
    int b = uart.ReadByte();             // waits for one
    uart.WriteByte((byte)b);             // and sends it back
}
```

**What you see:** on the other side, at 9600 baud, `hello`, and then every byte it sends comes back.
The program runs until you stop it.

- **The console's UART:** UART0 on GP0 and GP1 is the program's console; use UART1, or UART0 on
  other pins.
- **Waiting bytes:** the chip keeps 32 received bytes; `DataAvailable` says whether one is waiting.

## Talk to a display or memory over SPI

SPI connects displays, SD cards and flash chips. It is faster than I2C and has a wire per direction
plus a clock, and a chip select for each device.

```text
 Pico 2              device
 GP18 [24] -------- SCK (clock)
 GP19 [25] -------- MOSI / SDI / DIN
 GP16 [21] -------- MISO / SDO
 GP17 [22] -------- CS
 3V3  [36] -------- VCC
 GND  [23] -------- GND
```

<!-- sample: samples/PicoHardware.cs spi -->
```csharp
SpiController spi = SpiController.Open(0, sckPin: 18, txPin: 19,
    rxPin: 16, chipSelectPin: 17, clockFrequency: 1_000_000);
Span<byte> answer = stackalloc byte[4];
spi.TransferFullDuplex([0x9f, 0, 0, 0], answer); // "who are you?"
Console.WriteLine($"{answer[1]:x2} {answer[2]:x2} {answer[3]:x2}");
```

**What you see:** with a flash chip wired up, three bytes in hexadecimal: its maker and its part.

Every byte out brings a byte back. `0x9f` asks a flash chip for its maker and part; the chip select
goes low around each transfer, as most devices want. For a .NET IoT driver,
`spi.AsSystemDevice(settings)` gives a `System.Device.Spi.SpiDevice`.

## Dim an LED

An LED is on or off; dimming it means switching it faster than an eye can follow and changing how
much of each cycle it is on. PWM hardware does the switching, so the program only sets the share.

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

**What you see:** the LED goes from off to fully on over about two seconds (101 steps of 20 ms).

- **Other uses:** servos, motor speed controllers and buzzers take PWM too: a servo wants 50 Hz and
  a pulse 5 to 10% of each period.
- **Pairs:** the two pins of a pair (GP14 and GP15, say) share a frequency.

## Measure a voltage, and the chip's temperature

The ADC turns a voltage on GP26, GP27 or GP28 into a number from 0 (0 V) to 4095 (3.3 V): a
potentiometer, a light sensor, a battery through a divider. The chip has a temperature sensor too,
which needs no wiring.

<!-- sample: samples/PicoHardware.cs temperature -->
```csharp
double celsius = Adc.ReadTemperature();
int raw = Adc.Read(0);                   // GP26: 0 .. 4095
Console.WriteLine($"{celsius:F1} C, GP26 at {raw * 3.3 / 4096:F2} V");
```

**What you see:** one line with the chip's temperature in degrees Celsius and the voltage on GP26.

The first read starts the 48 MHz clock the ADC needs; a program that never reads doesn't pay for it.

## Share data with an interrupt handler

An interrupt handler can come between any two instructions of the main program. A handler that
writes several fields while the program reads them can leave the program seeing half an update.
`RingBuffer` is a queue for exactly one writer and one reader that never locks: the handler writes,
the program reads, and neither waits for the other.

Here a timer calls the handler 100 times a second, through `Board.StartTicks`
([Run code on a timer](build-for-microcontrollers.html#run-code-on-a-timer-interrupts)):

<!-- sample: samples/PicoHardware.cs ring -->
```csharp
static readonly RingBuffer<int> s_samples = new(64);
static int s_count;

// 100 times a second, in an interrupt: write, never wait.
[UnmanagedCallersOnly]
static void OnTick()
{
    s_count++;
    s_samples.TryWrite(s_count);             // false (dropped) if full
}

static void Ring()
{
    // SAFETY: a static [UnmanagedCallersOnly] method.
    unsafe { Board.StartTicks(100, &OnTick); }
    int got = 0;
    while (got < 300)
    {
        while (s_samples.TryRead(out int sample))
        {
            got++;
            if (sample % 100 == 0)
                Console.WriteLine(sample);
        }
        Board.WaitForInterrupt();
    }
    Board.StopTicks();
}
```

**What you see:** `100`, `200` and `300`, a second apart: the program prints every hundredth sample
the handler wrote.

When both sides must change several fields together, `CriticalSection` holds interrupts off on this
core (and keeps the other core out) for a few lines: `using (s_lock.EnterScope()) { ... }`. Keep it
short; every interrupt waits for it.

- **Static constructors:** once a program has a handler, static constructors run with interrupts
  held off, so that no handler finds one half done. Keep static setup short, and never wait in it
  for something a handler does: do the waiting in `Main`.
- **`Lazy<T>`:** if a handler needs a `Lazy<T>` value, initialize it before enabling the interrupt.
  The handler can read a ready value, but it can't wait for a factory that's already running.

## Use the second core

The RP2350 has two cores, so two pieces of work can run at the same time. `Multicore.LaunchCore1`
starts a C# method on the second, running at the same time as `Main`:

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

**What you see:** `core 1 found 168 primes below 1000`.

Core 1 keeps an interrupt handler's rules: no printing and no `new` (the console and the heap were
written for one core; both stop the program with a message if core 1 uses them). It hands its
results to core 0 through a `RingBuffer`, `Volatile` and `Interlocked`, or a `CriticalSection`.

## Run your own protocol on PIO

Some devices, such as WS2812 LEDs, want signals with exact timing that no controller on the chip
makes. PIO makes them: three blocks of four tiny state machines, each running a program of its own,
one instruction a clock cycle, on the pins. It can also add serial ports beyond the chip's own.
Programs are written in pioasm, the language of the pico-sdk's `.pio` files, which
`PioProgram.Assemble` reads:

<!-- sample: samples/PicoHardware.cs pio -->
```csharp
PioProgram square = PioProgram.Assemble("""
    .program square
    .wrap_target
        set pins, 1 [31]
        set pins, 0 [31]
    .wrap
    """);
PioStateMachine sm = PioStateMachine.Start(square, new PioConfig
{
    SetPinBase = 15, SetPinCount = 1,     // drives GP15
    Frequency = 6400,                    // 64 cycles: 100 Hz
});
```

**What you see:** GP15 switches on and off 100 times a second, driven by the state machine. The
full example then waits five seconds (`Fiber.Sleep(5000)`) and stops the machine with
`sm.Stop()`.

`Put` and `Get` go through each machine's FIFOs; `DmaChannel` moves a whole buffer to or from one
without the processor (`dma.Write<uint>(pixels, sm.TxFifoAddress, sm.TxRequest)`).

## The console over USB

With `UsbSerial.Start`, the board's own USB port becomes a serial port on the computer, and the
console goes there too: no Debug Probe, no wiring.

<!-- sample: samples/PicoHardware.cs usb -->
```csharp
UsbSerial.Start();
while (!UsbSerial.IsConnected)           // until a terminal opens it
    Board.WaitForInterrupt();
Console.WriteLine("hello over USB");
string? line = Console.ReadLine();
Console.WriteLine($"you typed {line}");
```

**What you see:** on a Mac, `screen /dev/cu.usbmodem* 115200` opens the port (Ctrl-A K to leave).
The terminal shows `hello over USB`; type a line, and it answers `you typed` and the line.

Output waits while a terminal has the port open and is dropped while none does, so an unplugged
cable never stops a program.

## What has been tested where

QEMU, which runs every other sample here, has no RP2350: it tests what is the same on its boards
(the processor, the interrupt controller, the SPI controller, the PIO assembler, the ring buffer and
critical section). The pins, I2C, UART, PWM, ADC, PIO, DMA, the second core, USB and the 150 MHz
clock run only on the chip, and the repository's test programs `Pins`, `Buses`, `Cores`, `Pio` and
`UsbConsole` check them there, without wiring. If one fails on your board, that is a bug to report.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

Every example on this page is a part of `samples/PicoHardware.cs`. Build it, then run one part on
the board with its wiring in place; with no part, it blinks the LED and prints the temperature:

```bash
./build.sh --pico2 PicoHardware
./run.sh --pico2 --board PicoHardware button    # or sensor, serial, spi, fade,
                                                # ring, core1, pio, usb
```

The checks named in [What has been tested where](#what-has-been-tested-where) are
`samples/Pins.cs`, `Buses.cs`, `Cores.cs`, `Pio.cs` and `UsbConsole.cs`.
