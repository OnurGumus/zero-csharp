using System.Globalization;
using System.Numerics;
using System.Runtime;

namespace System;

// Decimal styles share the culture-aware scanner with BigInteger. Hex and
// binary input are raw bits, sign-extended only at the full 128-bit width.
internal static class WideText
{
    internal static unsafe bool Parse(ReadOnlySpan<byte> text, NumberStyles style,
        IFormatProvider? provider, bool signed, bool throwing, out UInt128 bits)
    {
        Number.ValidateIntegerStyle(style);
        char* heap = text.Length > 128 ? (char*)HeldMemory.Alloc(text.Length, sizeof(char)) : null;
        Span<char> space = heap == null ? stackalloc char[128] : new Span<char>(heap, text.Length);
        try
        {
            var chars = Number.Utf16(text, space, out _, out bool valid);
            if (valid) return Parse(chars, style, provider, signed, throwing, out bits, true);
            if (throwing) throw Number.BadNumber(text);
            bits = default;
            return false;
        }
        finally { HeldMemory.Free(heap); }
    }

    internal static unsafe bool Parse(ReadOnlySpan<char> text, NumberStyles style,
        IFormatProvider? provider, bool signed, bool throwing, out UInt128 bits, bool utf8 = false)
    {
        Number.ValidateIntegerStyle(style);
        bits = default;
        bool valid, fits = true;
        if ((style & (NumberStyles.AllowHexSpecifier | NumberStyles.AllowBinarySpecifier)) != 0)
        {
            int shift = (style & NumberStyles.AllowBinarySpecifier) != 0 ? 1 : 4;
            int read = Number.RadixPrefix(text, style, shift, out int start, out int end);
            valid = read != 0;
            for (int i = read; i < text.Length && valid; i++) valid = text[i] == 0;
            for (int i = start; i < end && valid; i++)
            {
                fits &= (bits.Upper >> (64 - shift)) == 0;
                bits = (bits << shift) | (uint)Number.BitsDigit(text[i], shift);
            }
        }
        else
        {
            byte* digits = stackalloc byte[39];
            var n = new Number.NumberText { Digits = digits, Capacity = 39, Integer = true, Utf8 = utf8 };
            valid = Number.ScanDigits(text, style, provider, ref n);
            fits = n.Scale <= 39 && n.Scale >= n.Count && (signed || !n.Negative) && !n.NonZeroTail;
            if (valid && fits)
            {
                // 38 digits fit unconditionally. Check for a carry on digit 39.
                for (int i = 0; i < n.Scale; i++)
                {
                    uint digit = i < n.Count ? digits[i] : 0u;
                    if (i < 38) bits = bits * 10U + digit;
                    else
                    {
                        UInt128 high = UInt128.BigMul(bits, 10U, out var product);
                        bits = product + digit;
                        fits = high == UInt128.Zero && bits >= product;
                    }
                }
                if (signed && bits.Negative) fits &= n.Negative && bits == Int128.MinValue.Bits;
                if (n.Negative) bits = -bits;
            }
        }
        if (valid && fits) return true;
        bits = default;
        if (!throwing) return false;
        if (!valid) throw Number.BadNumber(text);
        throw new OverflowException(signed ? "Value was either too large or too small for an Int128." :
            "Value was either too large or too small for a UInt128.");
    }

    internal static unsafe string Format(UInt128 bits, bool signed, string? format, IFormatProvider? provider)
    {
        char* stack = stackalloc char[128];
        int length = Emit(bits, signed, stack, 128, Number.AsSpan(format), provider);
        if (length <= 128) return Number.FromChars(stack, length);
        char* buffer = (char*)HeldMemory.Alloc(length, sizeof(char));
        try
        {
            int count = Emit(bits, signed, buffer, length, Number.AsSpan(format), provider);
            if (count > length) throw new FormatException();
            return Number.FromChars(buffer, count);
        }
        finally { HeldMemory.Free(buffer); }
    }

    internal static unsafe bool Write(UInt128 bits, bool signed, Span<char> destination,
        out int written, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        fixed (char* chars = destination)
        {
            int count = Emit(bits, signed, chars, destination.Length, format, provider);
            written = count <= destination.Length ? count : 0;
            return count <= destination.Length;
        }
    }

    private static unsafe int Emit(UInt128 bits, bool signed, char* chars, int capacity,
        ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        char letter = Number.ParseFormat(format, out int precision);
        var sink = new Number.Sink(chars, capacity);
        char lower = (char)(letter | 32);
        if (lower is 'x' or 'b')
        {
            int shift = lower == 'x' ? 4 : 1;
            int count = Math.Max(1, (bits.GetShortestBitLength() + shift - 1) / shift);
            sink.Add('0', precision - count);
            string alphabet = letter == 'x' ? "0123456789abcdef" : "0123456789ABCDEF";
            while (count > 0)
                sink.Add(alphabet[(int)(bits >> (--count * shift)).Lower & ((1 << shift) - 1)]);
            return sink.Length;
        }

        sink.Info = Number.InfoFor(provider, letter, ref precision);
        bool negative = signed && bits.Negative;
        if (negative) bits = -bits;
        byte* digits = stackalloc byte[39];
        int start = 39;
        // Divide four 32-bit limbs by ten. The incoming carry is at most 9.
        do
        {
            ulong carry = 0;
            ulong upper = DivideTen(bits.Upper, ref carry);
            bits = new UInt128(upper, DivideTen(bits.Lower, ref carry));
            digits[--start] = (byte)carry;
        }
        while (bits != UInt128.Zero);
        int length = 39 - start;
        if (letter == '\0' || lower == 'd' || ((lower == 'r' || lower == 'g') && precision <= 0))
        {
            if (negative) sink.Add(sink.Info?.NegativeSign ?? "-");
            if (lower == 'd') sink.Add('0', precision - length);
            for (int i = start; i < 39; i++) sink.Add((char)('0' + digits[i]));
        }
        else
        {
            if (lower == 'r') letter = letter == 'r' ? 'g' : 'G';
            int count = digits[start] == 0 ? 0 : length;
            var n = new Number.Digits { D = digits + start, Count = count, Scale = count, Negative = negative };
            Number.EmitInteger(ref n, letter, precision, ref sink);
        }
        return sink.Length;
    }

    private static ulong DivideTen(ulong limb, ref ulong carry)
    {
        ulong high = (carry << 32) | (limb >> 32);
        ulong low = ((high % 10) << 32) | (uint)limb;
        carry = low % 10;
        return ((high / 10) << 32) | (low / 10);
    }
}
