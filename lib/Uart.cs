// The RP2350's UARTs: serial lines, a byte at a time on one wire each way
// (TX out, RX in), to a GPS module, another board, or a USB-serial adapter.
// Only for programs built with ./build.sh --pico2, run on the chip.
//
//   Uart gps = Uart.Open(1, txPin: 4, rxPin: 5, baudRate: 9600);
//   gps.Write("$PMTK220,1000*1F\r\n");
//   int b = gps.ReadByte();                     // waits for one
//   if (gps.DataAvailable) { ... }
//
// UART0 on GP0 and GP1 is the program's console (arm/rp2350.c), at 115200
// baud: use UART1, or UART0 on other pins. The words are System.IO.Ports'
// (BaudRate, Parity, StopBits, DataBits, ReadByte, Write); there is no
// SerialPort object, a Uart is the block's address. The hardware keeps 32
// bytes coming in; read them before more arrive, or they are lost.
//
// Pins: GPIO n is UART((n + 4) / 8 % 2): TX on n % 4 == 0, RX on n % 4 == 1
// (GP0/1, 12/13, 16/17, 28/29 are UART0's; 4/5, 8/9, 20/21, 24/25 UART1's).
// The other two of each four (CTS, RTS) work as TX and RX too, through the
// RP2350's UART_AUX function.
//
// The block is Arm's PL011, found in many chips: Open(UartBlock, ...) runs
// one at any address. The sequence is the pico-sdk's hardware_uart.

using System;
using System.IO.Ports;
using System.Text;
using Hardware;

namespace System.IO.Ports
{
    /// <summary>A serial line's parity bit, as System.IO.Ports has it.</summary>
    public enum Parity
    {
        /// <summary>No parity bit.</summary>
        None = 0,
        /// <summary>Set so that the count of 1 bits is odd.</summary>
        Odd = 1,
        /// <summary>Set so that the count of 1 bits is even.</summary>
        Even = 2,
        /// <summary>Always 1.</summary>
        Mark = 3,
        /// <summary>Always 0.</summary>
        Space = 4,
    }

    /// <summary>A serial line's stop bits, as System.IO.Ports has it.</summary>
    public enum StopBits
    {
        /// <summary>None: not something a UART can do.</summary>
        None = 0,
        /// <summary>One.</summary>
        One = 1,
        /// <summary>Two.</summary>
        Two = 2,
        /// <summary>One and a half: not something the PL011 can do.</summary>
        OnePointFive = 3,
    }
}

namespace Rp2350
{
    /// <summary>A UART (Arm PL011): a serial line. Just the block's address: copying one is free.</summary>
    public readonly struct Uart
    {
        readonly UartBlock _registers;

        Uart(UartBlock registers) => _registers = registers;

        /// <summary>
        /// Takes UART <paramref name="uartId"/> (0 or 1) out of reset and runs
        /// it on <paramref name="txPin"/> and <paramref name="rxPin"/> (-1 for
        /// a direction not used) at <paramref name="baudRate"/> bits a second.
        /// </summary>
        public static Uart Open(int uartId, int txPin, int rxPin, int baudRate = 115200,
            Parity parity = Parity.None, int dataBits = 8, StopBits stopBits = StopBits.One)
        {
            if ((uint)uartId > 1)
                throw new ArgumentOutOfRangeException(nameof(uartId), "The RP2350 has UART0 and UART1.");
            var txFunction = PinFunction(uartId, txPin, transmit: true);
            var rxFunction = PinFunction(uartId, rxPin, transmit: false);
            Peripherals.Restart(uartId == 0 ? ResetsBlock.ResetValue.Uart0Bit : ResetsBlock.ResetValue.Uart1Bit);
            // The pins before the UART runs: switched on first, it took the
            // unconnected RX for a start bit and kept a byte that was never
            // sent (a real Pico 2: the first read gave 255). A pull-up on RX:
            // a line with nothing on it reads idle (high).
            if (txPin >= 0)
                Peripherals.Connect(txPin, txFunction);
            if (rxPin >= 0)
                Peripherals.Connect(rxPin, rxFunction, pullUp: true);
            return Open(uartId == 0 ? Chip.Uart0 : Chip.Uart1, Peripherals.ClockHz, baudRate, parity, dataBits, stopBits);
        }

        // UART or UART_AUX, for this pin as TX or RX of this UART.
        static IoBank0Block.GpioCtrlValue.FuncselValues PinFunction(int uartId, int pin, bool transmit)
        {
            if (pin < 0)
                return IoBank0Block.GpioCtrlValue.FuncselValues.Null;
            if (pin < 48 && ((pin + 4) >> 3 & 1) == uartId)
            {
                int role = pin & 3;
                if (role == (transmit ? 0 : 1))
                    return IoBank0Block.GpioCtrlValue.FuncselValues.Uart;
                if (role == (transmit ? 2 : 3))
                    return IoBank0Block.GpioCtrlValue.FuncselValues.UartAux;
            }
            throw new ArgumentException($"GPIO{pin} can't be the {(transmit ? "TX" : "RX")} pin of UART{uartId}.",
                transmit ? "txPin" : "rxPin");
        }

        /// <summary>
        /// Runs the PL011 at <paramref name="registers"/>, whose clock runs at
        /// <paramref name="clockHz"/>: for a chip other than the RP2350, or a
        /// UART whose reset and pins are already seen to.
        /// </summary>
        public static Uart Open(UartBlock registers, uint clockHz, int baudRate = 115200,
            Parity parity = Parity.None, int dataBits = 8, StopBits stopBits = StopBits.One)
        {
            if (baudRate <= 0)
                throw new ArgumentOutOfRangeException(nameof(baudRate), "The baud rate must be positive.");
            if (dataBits < 5 || dataBits > 8)
                throw new ArgumentOutOfRangeException(nameof(dataBits), "A PL011 sends 5 to 8 data bits.");
            if (stopBits != StopBits.One && stopBits != StopBits.Two)
                throw new ArgumentOutOfRangeException(nameof(stopBits), "A PL011 sends one or two stop bits.");
            if ((uint)parity > (uint)Parity.Space)
                throw new ArgumentOutOfRangeException(nameof(parity));

            registers.Uartcr.Write(new(0));
            // The divisor in 64ths, rounded: 8 * clock / baud + 1, halved.
            ulong divisor = 8UL * clockHz / (uint)baudRate + 1;
            uint integer = (uint)(divisor >> 7), fraction = (uint)(divisor & 0x7f) >> 1;
            if (integer == 0 || integer >= 0xffff)
                throw new ArgumentOutOfRangeException(nameof(baudRate), "Too fast or too slow for the UART's clock.");
            registers.Uartibrd.Write(new(integer));
            registers.Uartfbrd.Write(new(fraction));
            // The format; this write also latches the divisor. FIFOs on.
            registers.UartlcrH.Write(new UartBlock.UartlcrHValue(0)
                .WithWlen((uint)dataBits - 5).WithFen(true)
                .WithStp2(stopBits == StopBits.Two)
                .WithPen(parity != Parity.None)
                .WithEps(parity == Parity.Even || parity == Parity.Space)
                .WithSps(parity == Parity.Mark || parity == Parity.Space));
            registers.Uartcr.Write(new UartBlock.UartcrValue(0).WithUarten(true).WithTxe(true).WithRxe(true));
            return new Uart(registers);
        }

        /// <summary>Its registers.</summary>
        public UartBlock Registers => _registers;

        /// <summary>Whether a received byte is waiting: ReadByte then returns at once.</summary>
        public bool DataAvailable => !_registers.Uartfr.Read().Rxfe;

        /// <summary>Sends <paramref name="buffer"/>, waiting for room in the 32-byte FIFO as it goes.</summary>
        public void Write(ReadOnlySpan<byte> buffer)
        {
            foreach (byte b in buffer)
                WriteByte(b);
        }

        /// <summary>Sends one byte.</summary>
        public void WriteByte(byte value)
        {
            while (_registers.Uartfr.Read().Txff) { }
            _registers.Uartdr.Write(new(value));
        }

        /// <summary>Sends <paramref name="text"/> as UTF-8.</summary>
        public void Write(string? text)
        {
            if (text == null)
                return;
            ReadOnlySpan<char> rest = text;
            Span<byte> bytes = stackalloc byte[96];
            while (!rest.IsEmpty)
            {
                // 32 characters at a time (at most 96 bytes), not splitting
                // a surrogate pair.
                int n = Math.Min(rest.Length, 32);
                if (n < rest.Length && char.IsHighSurrogate(rest[n - 1]))
                    n--;
                int count = Encoding.UTF8.GetBytes(rest[..n], bytes);
                Write(bytes[..count]);
                rest = rest[n..];
            }
        }

        /// <summary>Waits for a byte and returns it.</summary>
        public int ReadByte()
        {
            while (_registers.Uartfr.Read().Rxfe) { }
            return (int)_registers.Uartdr.Read().Data;
        }

        /// <summary>
        /// Waits for a byte, then takes the ones that have arrived, up to
        /// <paramref name="buffer"/>'s length, without waiting for more.
        /// Returns how many (0 only for an empty buffer).
        /// </summary>
        public int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty)
                return 0;
            buffer[0] = (byte)ReadByte();
            int n = 1;
            while (n < buffer.Length && DataAvailable)
                buffer[n++] = (byte)_registers.Uartdr.Read().Data;
            return n;
        }

        /// <summary>Waits until everything written has gone out on the wire.</summary>
        public void Flush()
        {
            while (_registers.Uartfr.Read().Busy) { }
        }

        /// <summary>
        /// Connects the UART's output to its own input inside the chip (the
        /// PL011's loopback): what is written is read back, and nothing goes
        /// out on the pin. For testing without wires.
        /// </summary>
        // A read and a write, not the RP2350's set/clear aliases: other
        // chips' PL011s have none.
        public void SetLoopback(bool on) => _registers.Uartcr.Write(_registers.Uartcr.Read().WithLbe(on));
    }
}
