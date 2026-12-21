---
title: Connect sensors and displays
index: 103
---

# Connect sensors and displays

A button or an LED needs one pin. A sensor or a display has more to say, so it sends and
receives whole bytes. This page shows the three common ways to do that with a Raspberry Pi Pico
2, and which wire goes where for each. At the end there is a fourth way, for devices that use
none of the three.

You need a real Pico 2 on which you have already [installed a
program](run-on-a-real-pico-2.html). If you have never connected anything to a board, read
[Before you connect anything](use-pico2-hardware.html#before-you-connect-anything) first. It
has the rules that protect the board, and the most important ones are these: **unplug the USB
cable before you change a wire**, and **never give a GP pin more than 3.3 V**. Buy parts that
work with 3.3 V.

The numbers in square brackets are the pin numbers on the board. Names such as GP4 are what you
write in C#. [Which pin is which](use-pico2-hardware.html#which-pin-is-which) has a picture.

## Which one do you need?

The device decides, not you. Look at the names printed next to its pins:

| The device's pins | It uses | Examples | Section |
|---|---|---|---|
| SDA, SCL | I2C | temperature and pressure sensors, small displays | [I2C](#talk-to-a-sensor-over-i2c) |
| TX, RX | a serial line (UART) | GPS modules, other boards | [Serial line](#send-and-receive-over-a-serial-line) |
| SCK, MOSI, MISO, CS (or DIN, CLK) | SPI | color displays, SD cards, flash memory | [SPI](#talk-to-a-display-or-memory-over-spi) |
| one data pin, with its own timing | none of them | WS2812 LED strips | [PIO](#run-your-own-protocol-on-pio) |

The examples need the `using` lines from [Set up the
project](use-pico2-hardware.html#set-up-the-project) and go inside `Main`. Install and run each
one with:

```bash
dotnet run -p:ZeroRun=board
```

<a id="talk-to-a-sensor-over-i2c"></a>

## Talk to a sensor over I2C

I2C uses two wires for data, and many devices can share them. **SDA** carries the bytes.
**SCL** is the clock: it goes up and down once for each bit, so that both sides know when to
look at SDA. Because the devices share the wires, each one has an **address**, a number that
the program sends first. Only the device with that number answers.

```text
 Pico 2              sensor
 3V3  [36] -------- VCC
 GND  [38] -------- GND
 GP4  [6]  -------- SDA
 GP5  [7]  -------- SCL
```

VCC is the sensor's power, so four wires are enough for everything.

The example uses a BME280, a common sensor for temperature, humidity and pressure. It asks the
sensor what kind of chip it is, which is the best first test of the wiring:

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

With the sensor connected, it prints:

```text
chip id 0x60
```

`I2cController.Open(0, sdaPin: 4, sclPin: 5)` prepares the first of the chip's two I2C
controllers on those two pins. `Target(0x76)` names the device by its address. You find the
address in the sensor's documentation.

Inside, a sensor has numbered places called **registers**. The BME280 keeps its chip number in
register `0xd0`. To read one, you send the register's number and then read the answer.
`TryWriteRead` does both in one step, without letting go of the wires in between, as most
sensors expect.

### When it doesn't answer

| It prints | Cause |
|---|---|
| `nothing answers at 0x76: check the wiring` | No device has this address. SDA and SCL may be swapped, or a wire is missing. The device may also have another address. |
| `the bus failed (no pull-ups?)` | The wires never came back to a high level. See below. |

On an I2C bus, a device can only pull a wire down to 0 V. Something else has to pull it up
again, and that is the job of a **pull-up resistor** between the wire and 3.3 V. Nearly every
sensor that is sold on a small board of its own has them already. The Pico 2 turns on its own
as well, but they are weak and good only for a short wire. If you use a bare chip, add two
resistors.

### Errors and exceptions

The `Try` methods return an `I2cError`, which says what went wrong: no answer at the address, a
byte that the device refused, another controller that took over the bus, or a timeout. `Read`,
`Write` and `WriteRead` throw an `IOException` instead, as .NET's methods do.

### Use a driver written for .NET IoT

Reading a chip's number is easy, but turning a sensor's registers into degrees takes a page of
code. For many sensors, .NET IoT (the dotnet/iot project) has a driver that does it. Such a
driver wants a `System.Device.I2c.I2cDevice`, and `sensor.AsSystemDevice()` gives you one.

<a id="send-and-receive-over-a-serial-line"></a>

## Send and receive over a serial line

A **UART** sends bytes one bit after another on one wire (TX, transmit) and receives them on
another (RX, receive). There is no clock wire. Instead, both sides must be set to the same
speed, the **baud rate**, in bits per second. The device's documentation tells you which.

Cross the two wires. What one side sends, the other receives, so TX goes to RX:

```text
 Pico 2              the other side
 GP4  [6]  (TX) ---> RX
 GP5  [7]  (RX) <--- TX
 GND  [8]  -------- GND
```

This example sends one line and then sends back every byte it gets:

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

If the other side is a USB-serial adapter in your computer, open its port in a serial terminal
at 9600 baud. You see `hello`, and everything you type comes back. The program runs until you
stop it.

- **Use UART1, as here.** The chip has two UARTs, and UART0 on GP0 and GP1 already carries the
  program's own printed output.
- **Read often enough.** The chip keeps 32 bytes that nobody has read yet. When more arrive,
  they are lost. `uart.DataAvailable` says whether a byte is waiting, so you can check without
  stopping the program. `ReadByte` waits until one comes.

<a id="talk-to-a-display-or-memory-over-spi"></a>

## Talk to a display or memory over SPI

SPI is faster than I2C and uses more wires. It has a clock and one wire for each direction.
Devices don't have addresses. Instead, each one gets a **chip select** wire of its own (CS),
and the program makes that wire low to say "I am talking to you".

Unlike a UART's, these wires are not crossed, because their names describe the direction. MOSI
is always from the Pico 2 to the device, and MISO is always from the device to the Pico 2:

```text
 Pico 2              device
 GP18 [24] -------- SCK (clock)
 GP19 [25] -------- MOSI / SDI / DIN
 GP16 [21] -------- MISO / SDO
 GP17 [22] -------- CS
 3V3  [36] -------- VCC
 GND  [23] -------- GND
```

The example asks a flash memory chip what it is:

<!-- sample: samples/PicoHardware.cs spi -->
```csharp
SpiController spi = SpiController.Open(0, sckPin: 18, txPin: 19,
    rxPin: 16, chipSelectPin: 17, clockFrequency: 1_000_000);
Span<byte> answer = stackalloc byte[4];
spi.TransferFullDuplex([0x9f, 0, 0, 0], answer); // "who are you?"
Console.WriteLine($"{answer[1]:x2} {answer[2]:x2} {answer[3]:x2}");
```

It prints three bytes in hexadecimal: the chip's maker and its part number. They depend on the
chip that you have.

SPI always sends and receives at the same time. For every byte that goes out, one comes back.
That is why this example sends four bytes to get three. The first one, `0x9f`, is the question.
While it goes out, the chip can't answer yet, so `answer[0]` means nothing. The three zeros are
there only to receive the answer.

`TransferFullDuplex` makes the chip select wire low before the transfer and high after it.

For a driver from .NET IoT, `spi.AsSystemDevice(settings)` gives you a
`System.Device.Spi.SpiDevice`.

<a id="run-your-own-protocol-on-pio"></a>

## Drive a device with its own protocol: PIO

Some devices follow none of the three. The WS2812 LEDs in color light strips, for example, have
one data wire, and the length of each pulse says whether a bit is 0 or 1. The pulses are
shorter than a microsecond. A C# loop can't time them exactly, because an interrupt may come in
between.

The chip has something for this, called **PIO** (programmable input/output). PIO consists of
twelve very small processors, called state machines, whose only job is to change and read pins
at exact times. Each runs a short program of its own, one instruction per clock cycle, and your
C# code can do something else in the meantime.

These programs are written in a small assembly language of their own, pioasm. This one switches
GP15 on and off:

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

- `set pins, 1` makes the pin high, and `set pins, 0` makes it low.
- `[31]` means "then wait 31 more cycles", so each line takes 32 cycles.
- `.wrap` goes back to `.wrap_target`, so the two lines repeat without end.

One round takes 64 cycles, and `Frequency` asks for 6400 cycles a second. So GP15 goes on and
off 100 times a second. That is too fast to see. To see that it works, connect an LED and a
resistor to GP15 [as here](use-pico2-hardware.html#make-an-led-brighter-and-darker). It looks
half as bright as normal.

The state machine goes on until you stop it with `sm.Stop()`. When `Main` returns, the program
ends, so wait first, for example with `Fiber.Sleep(5000)`.

Bytes for the device go through a small queue between your code and the state machine.
`sm.Put(value)` adds a number, and `sm.Get()` takes one that the state machine has produced.
For a lot of data, such as the colors of a whole light strip, **DMA** hardware can copy an
array into the queue without the processor. `pixels` is an array of numbers here:

```csharp no-sample
DmaChannel dma = DmaChannel.Claim();
dma.Write<uint>(pixels, sm.TxFifoAddress, sm.TxRequest);
```

`Write` returns when all of it has been copied.

The language is the one of Raspberry Pi's pico-sdk, so you can use many of the `.pio` programs
that others have published. Pass the text of the whole file to `PioProgram.Assemble`. If it
finds something that it can't read, it throws a `FormatException` that names the line.

PIO can also add more serial lines when the chip's two UARTs are not enough.

## What has been tested

The I2C, UART, SPI and PIO classes are tested on a real Pico 2 by programs that need no wiring.
For example, the UART talks to itself inside the chip. The emulator can't run them. So the
library is tested, but the sensor or display you connect may still be the first of its kind.
[What has been tested where](use-pico2-hardware.html#what-has-been-tested-where) has the whole
list.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

The examples are parts of `samples/PicoHardware.cs`, for example
`./run.sh --pico2 --board PicoHardware sensor`. The tests are `samples/Buses.cs` and
`samples/Pio.cs`. The code is in `lib/I2c.cs`, `lib/Uart.cs`, `lib/Spi.cs`, `lib/Pio.cs` and
`lib/Dma.cs`.
