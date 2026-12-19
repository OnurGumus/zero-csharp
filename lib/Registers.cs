// Hardware registers as types, for the code scripts/svd2cs generates from a
// chip's SVD file (lib/Rp2350Registers.cs). A register is its address and
// what may be done with it; its value is a struct over the 32-bit word, with
// a property per field:
//
//   var reset = Chip.Resets.Reset;                    // AtomicRegister<...>
//   reset.ClearBits(ResetsBlock.ResetValue.I2c0Bit);  // one str, no read
//   while (!Chip.Resets.ResetDone.Read().I2c0) { }    // ldr in a loop
//
//   var ctrl = Chip.IoBank0.GpioCtrl(25);             // GP25's (the LED)
//   ctrl.Write(ctrl.Read().WithFuncsel(               // read, change, write
//       IoBank0Block.GpioCtrlValue.FuncselValues.Sio));
//
// Each access is Board.Read or Board.Write, which the build makes a single
// volatile load or store (zero-bitcode arm-ir), and everything here inlines
// to that: no allocation, no delegates, nothing a program doesn't use.
//
// Atomic registers are those of a peripheral that also answers at three
// more addresses, +0x1000 (XOR), +0x2000 (SET) and +0x3000 (CLEAR): a write
// there flips, sets or clears just the bits written, in one bus transaction.
// SetBits and ClearBits use them, so an interrupt handler (or the other core)
// changing other bits of the same register between a read and a write can't
// be undone, as it can by Write(Read().With...). The generator gives them
// only to registers that have them: not the SIO block (the GPIO outputs,
// with registers of its own for that), not the processor's own (PPB), not
// registers whose reading or writing has side effects.
//
// A register is a struct holding an address, so a driver can take the block
// as a parameter (an I2cBlock for I2C0 or I2C1) and a test can point one at
// ordinary memory.

namespace Hardware;

/// <summary>The value of a register: a struct over its 32-bit word.</summary>
public interface IRegisterValue<TSelf> where TSelf : struct, IRegisterValue<TSelf>
{
    /// <summary>The value with this word.</summary>
    static abstract TSelf FromRaw(uint raw);

    /// <summary>The 32-bit word.</summary>
    uint Raw { get; }
}

/// <summary>A register that can be read and written.</summary>
public readonly struct Register<T>(nuint address) where T : struct, IRegisterValue<T>
{
    /// <summary>The register's address.</summary>
    public readonly nuint Address = address;

    /// <summary>Reads the register, once.</summary>
    public T Read() => T.FromRaw(Board.Read(Address));

    /// <summary>Writes the register, once.</summary>
    public void Write(T value) => Board.Write(Address, value.Raw);
}

/// <summary>
/// A register that can be read and written, and has the SET, CLEAR and XOR
/// aliases: SetBits, ClearBits, ToggleBits and WriteMasked change some bits
/// in one write, without a read.
/// </summary>
public readonly struct AtomicRegister<T>(nuint address) where T : struct, IRegisterValue<T>
{
    /// <summary>The register's address.</summary>
    public readonly nuint Address = address;

    /// <summary>Reads the register, once.</summary>
    public T Read() => T.FromRaw(Board.Read(Address));

    /// <summary>Writes the register, once.</summary>
    public void Write(T value) => Board.Write(Address, value.Raw);

    /// <summary>Sets the bits that are set in <paramref name="bits"/>; the others stay as they are.</summary>
    public void SetBits(T bits) => Board.Write(Address + 0x2000, bits.Raw);

    /// <summary>Clears the bits that are set in <paramref name="bits"/>; the others stay as they are.</summary>
    public void ClearBits(T bits) => Board.Write(Address + 0x3000, bits.Raw);

    /// <summary>Flips the bits that are set in <paramref name="bits"/>; the others stay as they are.</summary>
    public void ToggleBits(T bits) => Board.Write(Address + 0x1000, bits.Raw);

    /// <summary>
    /// Gives the bits in <paramref name="mask"/> their values from
    /// <paramref name="value"/>: a read, then one write to the XOR alias, as
    /// the pico-sdk's hw_write_masked. Safe against others changing other
    /// bits in between; not against others changing the same bits.
    /// </summary>
    public void WriteMasked(T value, T mask) =>
        Board.Write(Address + 0x1000, (Board.Read(Address) ^ value.Raw) & mask.Raw);
}

/// <summary>A register that can only be read.</summary>
public readonly struct ReadOnlyRegister<T>(nuint address) where T : struct, IRegisterValue<T>
{
    /// <summary>The register's address.</summary>
    public readonly nuint Address = address;

    /// <summary>Reads the register, once.</summary>
    public T Read() => T.FromRaw(Board.Read(Address));
}

/// <summary>A register that can only be written.</summary>
public readonly struct WriteOnlyRegister<T>(nuint address) where T : struct, IRegisterValue<T>
{
    /// <summary>The register's address.</summary>
    public readonly nuint Address = address;

    /// <summary>Writes the register, once.</summary>
    public void Write(T value) => Board.Write(Address, value.Raw);
}

/// <summary>A register that is one 32-bit number, with no fields: a FIFO, a counter, an address.</summary>
public readonly struct WordRegister(nuint address)
{
    /// <summary>The register's address.</summary>
    public readonly nuint Address = address;

    /// <summary>Reads the register, once.</summary>
    public uint Read() => Board.Read(Address);

    /// <summary>Writes the register, once.</summary>
    public void Write(uint value) => Board.Write(Address, value);
}

/// <summary>A one-number register that can only be read.</summary>
public readonly struct ReadOnlyWordRegister(nuint address)
{
    /// <summary>The register's address.</summary>
    public readonly nuint Address = address;

    /// <summary>Reads the register, once.</summary>
    public uint Read() => Board.Read(Address);
}

/// <summary>A one-number register that can only be written.</summary>
public readonly struct WriteOnlyWordRegister(nuint address)
{
    /// <summary>The register's address.</summary>
    public readonly nuint Address = address;

    /// <summary>Writes the register, once.</summary>
    public void Write(uint value) => Board.Write(Address, value);
}

/// <summary>Where the n-th register of a numbered set is (GPIO0_CTRL ... GPIO47_CTRL).</summary>
public static class RegisterIndex
{
    /// <summary>
    /// The offset of register <paramref name="n"/> of the set numbered from
    /// <paramref name="first"/>, <paramref name="count"/> long, each
    /// <paramref name="stride"/> bytes after the one before. A number outside
    /// the set throws ArgumentOutOfRangeException.
    /// </summary>
    public static nuint Offset(int n, int first, int count, uint stride)
    {
        if ((uint)(n - first) >= (uint)count)
        {
#if ZERO_DOTNET
            throw new System.ArgumentOutOfRangeException(nameof(n), "no such register in the set");
#else
            // Like a bounds check, this can reach the interrupt's own
            // Catch.Run without allocating an exception.
            Internal.Runtime.CompilerHelpers.ThrowHelpers.Fail(
                Internal.Runtime.CompilerHelpers.RuntimeFailure.ArgumentOutOfRange, "no such register in the set (Parameter 'n')");
#endif
        }
        return (nuint)((uint)(n - first) * stride);
    }
}
