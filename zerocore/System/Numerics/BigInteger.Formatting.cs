using System.Globalization;
using System.Runtime.InteropServices;

namespace System.Numerics;

public readonly partial struct BigInteger
{
    public string ToString(string? format) => ToString(format, null);

    public unsafe string ToString(string? format, IFormatProvider? provider)
    {
        if (format == null || format.Length == 0) return ToString(provider);
        char* stack = stackalloc char[128];
        int length = Format(stack, 128, Number.AsSpan(format), provider);
        if (length <= 128) return Number.FromChars(stack, length);

        char* heap = (char*)NativeMemory.Alloc((nuint)length, sizeof(char));
        try
        {
            int written = Format(heap, length, Number.AsSpan(format), provider);
            if (written > length) throw new FormatException();
            return Number.FromChars(heap, written);
        }
        finally { NativeMemory.Free(heap); }
    }

    public unsafe bool TryFormat(Span<char> destination, out int charsWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null)
    {
        fixed (char* chars = destination)
        {
            int length = Format(chars, destination.Length, format, provider);
            charsWritten = length <= destination.Length ? length : 0;
            return length <= destination.Length;
        }
    }

    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);

    private unsafe int Format(char* chars, int capacity, ReadOnlySpan<char> format, IFormatProvider? provider)
    {
        char letter = Number.ParseFormat(format, out int precision);
        char lower = (char)(letter | 32);
        var sink = new Number.Sink(chars, capacity);
        if (lower == 'x' || lower == 'b')
            FormatRadix(ref sink, lower == 'x' ? 4 : 1, letter == 'x' ? 'a' : 'A', precision);
        else if (letter == '\0' || lower == 'd' || lower == 'g' || lower == 'r')
        {
            // BigInteger treats G and R precision as a minimum digit count.
            if (Sign < 0) sink.Add(NumberFormatInfo.GetInstance(provider).NegativeSign);
            uint high = IsZero ? 0 : Digit(_length - 1);
            int length = IsZero ? 1 : checked((_length - 1) * 9 + 1);
            for (uint n = high; n >= 10; n /= 10) length++;
            sink.Add('0', precision - length);
            if (IsZero) sink.Add('0');
            for (int i = _length - 1; i >= 0; i--)
            {
                uint group = Digit(i);
                for (uint place = Radix / 10; place != 0; place /= 10)
                {
                    if (i == _length - 1 && group < place) continue;
                    sink.Add((char)('0' + group / place % 10));
                }
            }
        }
        else
        {
            sink.Info = Number.InfoFor(provider, letter, ref precision);
            FormatDecimal(ref sink, letter, precision);
        }
        return sink.Length;
    }

    private unsafe void FormatDecimal(ref Number.Sink sink, char format, int precision)
    {
        int size = checked(_length * 9);
        byte* stack = stackalloc byte[128];
        byte* heap = size > 128 ? (byte*)NativeMemory.Alloc((nuint)size) : null;
        try
        {
            byte* digits = heap == null ? stack : heap;
            int start = size;
            for (int i = 0; i < _length; i++)
            {
                uint group = Digit(i);
                for (int j = 0; j < 9; j++)
                {
                    digits[--start] = (byte)(group % 10);
                    group /= 10;
                    if (i == _length - 1 && group == 0) break;
                }
            }
            var n = new Number.Digits { D = digits + start, Count = size - start,
                Scale = size - start, Negative = Sign < 0 };
            Number.EmitInteger(ref n, format, precision, ref sink);
        }
        finally { NativeMemory.Free(heap); }
    }

    private unsafe void FormatRadix(ref Number.Sink sink, int width, char ten, int precision)
    {
        uint* stack = stackalloc uint[64];
        uint* heap = _length > 64 ? (uint*)NativeMemory.Alloc((nuint)_length, sizeof(uint)) : null;
        try
        {
            var words = new Span<uint>(heap == null ? stack : heap, _length);
            // One extra sign bit, even for zero and minus one.
            int count = checked((int)(1 + WriteAndMeasure(words) / width));
            uint mask = (1u << width) - 1;
            char fill = Sign >= 0 ? '0' : width == 1 ? '1' : (char)(ten + 5);
            sink.Add(fill, precision - count);
            int perWord = 32 / width;
            for (int i = count - 1; i >= 0; i--)
            {
                uint word = IsZero ? 0 : words[i / perWord];
                int digit = (int)((word >> (i % perWord * width)) & mask);
                sink.Add((char)(digit < 10 ? '0' + digit : ten + digit - 10));
            }
        }
        finally { NativeMemory.Free(heap); }
    }
}
