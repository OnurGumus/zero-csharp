// Example: Interlocked beyond int, long and nint (zerocore/System/Threading.cs):
// references and the generic methods, the other number types, 8- and 16-bit
// variables that share a word with their neighbours, a 16-bit one across two
// words, packed int and long fields, And and Or, and enums. Core checks the
// int, long and nint basics.
// Not among the Uno R4's programs, which stay the size they were; the Pico 2
// runs it.
// Exit code = number of failed checks.
// Build: ./build.sh Atomics

using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace AtomicsSample;

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void Section(string section)
    {
        Console.WriteLine($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Console.WriteLine($"  FAIL: {name}");
        }
    }

    // Hide a value from the optimizer, which would otherwise do the math at
    // build time and never run the code being tested.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static double Opaque(double value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static float Opaque(float value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Opaque(int value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string Opaque(string value) => value;

    static bool s_straddles;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Packed
    {
        public byte Prefix;
        public int Word;
        public long Wide;
    }

    static bool PackedFields()
    {
        unsafe
        {
            // SAFETY: align 16 bytes inside the buffer so the fields start
            // at offsets 1 and 5. Inspect the backing bytes through aligned loads.
            byte* bytes = stackalloc byte[24];
            long* storage = (long*)(((nuint)bytes + 7) & ~(nuint)7);
            storage[0] = storage[1] = 0;
            ref Packed fields = ref *(Packed*)storage;
#if !ZERO_DOTNET
            if (RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Arm or Architecture.RiscV32)
            {
                return Catch.Run(ref fields, static (ref Packed p) => Interlocked.CompareExchange(ref p.Word, 1, 0)) is DataMisalignedException
                    && Catch.Run(ref fields, static (ref Packed p) => Interlocked.Exchange<int>(ref p.Word, 1)) is DataMisalignedException
                    && Catch.Run(ref fields, static (ref Packed p) => Interlocked.Increment(ref p.Word)) is DataMisalignedException
                    && Catch.Run(ref fields, static (ref Packed p) => Interlocked.Or(ref p.Word, 1)) is DataMisalignedException
                    && Catch.Run(ref fields, static (ref Packed p) => Interlocked.CompareExchange<long>(ref p.Wide, 1, 0)) is DataMisalignedException
                    && Catch.Run(ref fields, static (ref Packed p) => Interlocked.Exchange(ref p.Wide, 1)) is DataMisalignedException
                    && Catch.Run(ref fields, static (ref Packed p) => Interlocked.Add(ref p.Wide, 1)) is DataMisalignedException
                    && Catch.Run(ref fields, static (ref Packed p) => Interlocked.And(ref p.Wide, 1)) is DataMisalignedException
                    && Catch.Run(ref fields, static (ref Packed p) => Interlocked.Read(ref p.Wide)) is DataMisalignedException
                    && storage[0] == 0 && storage[1] == 0;
            }
#else
            // .NET's ARM64 behaviour depends on the processor. Exercise the
            // same packed layout with both fields aligned there.
            if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
            {
                fields = ref *(Packed*)((byte*)storage + 3);
                return Interlocked.CompareExchange(ref fields.Word, 1, 0) == 0
                    && Interlocked.Increment(ref fields.Wide) == 1
                    && storage[0] == 1L << 32 && storage[1] == 1;
            }
#endif
            return Interlocked.CompareExchange(ref fields.Word, 1, 0) == 0
                && Interlocked.Increment(ref fields.Wide) == 1
                && storage[0] == 0x0000_0100_0000_0100L && storage[1] == 0;
        }
    }

    static bool Straddles()
    {
        unsafe
        {
            // An 8-aligned spot made by hand: a 32-bit target's stack may
            // only be 4-aligned.
            byte* bytes = stackalloc byte[16];
            ulong* word = (ulong*)(((nuint)bytes + 7) & ~(nuint)7);
            // SAFETY: word and bytes 3 and 4 past it are inside the 16 above.
            *word = 0x0807_0605_0403_0201UL + (uint)Opaque(0);
            ref short across = ref *(short*)((byte*)word + 3);
            return Interlocked.CompareExchange(ref across, 0x1234, 0x0504) == 0x0504
                && Interlocked.CompareExchange(ref across, 0x5678, 0x0504) == 0x1234
                && Interlocked.Exchange(ref across, unchecked((short)0xABCD)) == 0x1234
                && *word == 0x0807_06AB_CD03_0201UL;
        }
    }

    public static int Main()
    {
        string held = Opaque("a"), replacement = Opaque("b");
        Check("a reference: CompareExchange<T>", Interlocked.CompareExchange(ref held, replacement, "x") == "a" && held == "a"
            && (object)Interlocked.CompareExchange(ref held, replacement, held) == (object)"a" && (object)held == (object)replacement);
        object? boxed = null;
        Check("object, Exchange<T>", Interlocked.CompareExchange<object?>(ref boxed, held, null) == null && (object?)boxed == (object)replacement
            && (object)Interlocked.Exchange(ref held, "c") == (object)replacement && held == "c");
        DayOfWeek day = (DayOfWeek)Opaque((int)DayOfWeek.Monday);
        Check("an enum", Interlocked.CompareExchange(ref day, DayOfWeek.Friday, DayOfWeek.Monday) == DayOfWeek.Monday && day == DayOfWeek.Friday);
        Volatile.Write(ref boxed, held);
        Check("Volatile.Read<T> and Write<T>", (object?)Volatile.Read(ref boxed) == (object)held && Volatile.Read(ref held) == "c");
        Section("References and generics");

        uint unsigned = (uint)Opaque(3);
        ulong wideUnsigned = ulong.MaxValue;
        Check("uint and ulong", Interlocked.CompareExchange(ref unsigned, 4u, 3u) == 3u && unsigned == 4u
            && Interlocked.Exchange(ref wideUnsigned, 1ul) == ulong.MaxValue && wideUnsigned == 1ul);
        float single = Opaque(1.5f);
        double precise = Opaque(-0.0);
        Check("float and double compare bit for bit", Interlocked.CompareExchange(ref single, 2.5f, 1.5f) == 1.5f && single == 2.5f
            && Interlocked.CompareExchange(ref precise, 1.0, 0.0) == 0.0 && double.IsNegative(precise)
            && Interlocked.Exchange(ref precise, 3.0) == 0.0 && precise == 3.0);
        uint tally = (uint)Opaque(0);
        ulong wideCount = ulong.MaxValue;
        Check("uint and ulong Add, Increment, Decrement", Interlocked.Decrement(ref tally) == uint.MaxValue && Interlocked.Increment(ref tally) == 0u
            && Interlocked.Add(ref tally, 5u) == 5u && Interlocked.Increment(ref wideCount) == 0ul && Interlocked.Decrement(ref wideCount) == ulong.MaxValue);
        Section("Other number types");

        Span<byte> bytes = stackalloc byte[] { 1, 2, 3, 4 };
        Check("a byte leaves its neighbours", Interlocked.CompareExchange(ref bytes[2], 30, 3) == 3 && Interlocked.Exchange(ref bytes[1], 20) == 2
            && Interlocked.CompareExchange(ref bytes[3], 9, 5) == 4 && bytes[0] == 1 && bytes[1] == 20 && bytes[2] == 30 && bytes[3] == 4);
        Span<short> halves = stackalloc short[] { -1, 2 };
        Check("a short", Interlocked.CompareExchange(ref halves[1], -2, 2) == 2 && Interlocked.Exchange(ref halves[0], 7) == -1 && halves[0] == 7 && halves[1] == -2);
        // A short 3 bytes past an 8-byte boundary, as in a packed struct,
        // spans two words; the bytes around it stay as they were. The
        // microcontrollers (32-bit Arm and RISC-V) throw
        // DataMisalignedException instead: no 64-bit exclusive to do it with.
        // (.NET has no RiscV32, and doesn't run on them.)
        Exception? straddleError = Catch.Run(static () => s_straddles = Straddles());
        bool noDoubleword =
#if ZERO_DOTNET
            false;
#else
            RuntimeInformation.ProcessArchitecture is Architecture.Arm or Architecture.RiscV32;
#endif
        Check("a short across two words", noDoubleword
            ? straddleError is DataMisalignedException
            : straddleError == null && s_straddles);
        Check("packed int and long", PackedFields());
        Section("Small and packed variables");

        int bits = Opaque(0b1100);
        long wideBits = 1L << 40 | 1;
        uint unsignedBits = (uint)Opaque(0xF0);
        ulong wideUnsignedBits = 0xFF00ul;
        Check("And and Or return what was there", Interlocked.And(ref bits, 0b0100) == 0b1100 && Interlocked.Or(ref bits, 0b0001) == 0b0100 && bits == 0b0101
            && Interlocked.Or(ref wideBits, 2) == (1L << 40 | 1) && Interlocked.And(ref wideBits, 1L << 40) == (1L << 40 | 3) && Interlocked.Read(ref wideBits) == 1L << 40
            && Interlocked.And(ref unsignedBits, 0x30u) == 0xF0u && unsignedBits == 0x30u
            && Interlocked.Or(ref wideUnsignedBits, 0xFul) == 0xFF00ul && Interlocked.Read(ref wideUnsignedBits) == 0xFF0Ful);
        NumberStyles styles = (NumberStyles)Opaque((int)NumberStyles.AllowHexSpecifier);
        Span<byte> smallBits = stackalloc byte[] { 0x0F, 0x55 };
        short halfBits = (short)Opaque(0x0F0F);
        Check("And and Or of an enum, a byte and a short", Interlocked.Or(ref styles, NumberStyles.AllowLeadingWhite) == NumberStyles.AllowHexSpecifier
            && styles == (NumberStyles.AllowHexSpecifier | NumberStyles.AllowLeadingWhite)
            && Interlocked.And(ref smallBits[0], (byte)0x3C) == 0x0F && smallBits[0] == 0x0C && smallBits[1] == 0x55
            && Interlocked.Or(ref halfBits, (short)0x7000) == 0x0F0F && halfBits == 0x7F0F);
        Section("And and Or");

        Console.WriteLine();
        if (s_failures == 0)
            Console.WriteLine("All checks passed.");
        else
            Console.WriteLine($"{s_failures} checks FAILED.");
        return s_failures;
    }
}
