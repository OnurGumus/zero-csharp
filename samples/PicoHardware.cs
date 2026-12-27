// Example: the Pico 2's hardware from C#, one short program per part, for
// docs/platforms/microcontrollers/use-pico2-hardware.md. Board only: ./build.sh --pico2
// PicoHardware, then ./run.sh --pico2 --board PicoHardware <part>, with the
// wiring the page shows for that part. With no part, it blinks the LED and
// prints the chip's temperature, which need no wiring.
//
//   blink   the LED              button   a button on GP15
//   sensor  an I2C sensor        serial   UART1 on GP4/GP5
//   spi     an SPI device        fade     an LED on GP15, by PWM
//   ring    bytes from a handler core1   the second core
//   pio     a PIO program        usb      the console over USB

using System;
using System.Device.Gpio;
using System.Runtime.InteropServices;
using System.Threading;
using Hardware;
using Rp2350;

namespace PicoHardwareSample;

public static class Program
{
    public static int Main(string[] args)
    {
        string part = args.Length > 0 ? args[0] : "";
        switch (part)
        {
            case "button": Button(); break;
            case "sensor": Sensor(); break;
            case "serial": Serial(); break;
            case "spi": Spi(); break;
            case "fade": Fade(); break;
            case "ring": Ring(); break;
            case "core1": Core1(); break;
            case "pio": PioBlink(); break;
            case "usb": Usb(); break;
            default:
                Blink();
                Temperature();
                break;
        }
        return 0;
    }

    static void Blink()
    {
        // docs:blink
        Pin led = Pin.Open(25, PinMode.Output);  // the Pico 2's own LED
        for (int i = 0; i < 10; i++)
        {
            led.Toggle();
            Fiber.Sleep(250);                    // milliseconds
        }
        // docs:end
    }

    // docs:button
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
    // docs:end

    static void Sensor()
    {
        // docs:sensor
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
        // docs:end
    }

    static void Serial()
    {
        // docs:serial
        Uart uart = Uart.Open(1, txPin: 4, rxPin: 5, baudRate: 9600);
        uart.Write("hello\r\n");
        while (true)
        {
            int b = uart.ReadByte();             // waits for one
            uart.WriteByte((byte)b);             // and sends it back
        }
        // docs:end
    }

    static void Spi()
    {
        // docs:spi
        SpiController spi = SpiController.Open(0, sckPin: 18, txPin: 19,
            rxPin: 16, chipSelectPin: 17, clockFrequency: 1_000_000);
        Span<byte> answer = stackalloc byte[4];
        spi.TransferFullDuplex([0x9f, 0, 0, 0], answer); // "who are you?"
        Console.WriteLine($"{answer[1]:x2} {answer[2]:x2} {answer[3]:x2}");
        // docs:end
    }

    static void Fade()
    {
        // docs:fade
        PwmChannel led = PwmChannel.Open(15, frequency: 1000, dutyCycle: 0);
        led.Start();
        for (int step = 0; step <= 100; step++)
        {
            led.DutyCycle = step / 100.0;        // 0: off .. 1: fully on
            Fiber.Sleep(20);
        }
        led.Stop();
        // docs:end
    }

    static void Temperature()
    {
        // docs:temperature
        double celsius = Adc.ReadTemperature();
        int raw = Adc.Read(0);                   // GP26: 0 .. 4095
        Console.WriteLine($"{celsius:F1} C, GP26 at {raw * 3.3 / 4096:F2} V");
        // docs:end
    }

    // docs:ring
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
    // docs:end

    // docs:core1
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
    // docs:end

    static void PioBlink()
    {
        // docs:pio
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
        // docs:end
        Fiber.Sleep(5000);
        sm.Stop();
    }

    static void Usb()
    {
        // docs:usb
        UsbSerial.Start();
        while (!UsbSerial.IsConnected)           // until a terminal opens it
            Board.WaitForInterrupt();
        Console.WriteLine("hello over USB");
        string? line = Console.ReadLine();
        Console.WriteLine($"you typed {line}");
        // docs:end
    }
}
