using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime;

namespace System.Numerics;

public readonly partial struct BigInteger
{
    public static BigInteger Parse(string value, NumberStyles style, IFormatProvider? provider = null) =>
        Parse(Number.NotNull(value), style, provider);

    public static BigInteger Parse(ReadOnlySpan<char> value, NumberStyles style, IFormatProvider? provider = null) =>
        TryParse(value, style, provider, out var result) ? result : throw new FormatException();

    public static bool TryParse([NotNullWhen(true)] string? value, NumberStyles style,
        IFormatProvider? provider, out BigInteger result) =>
        TryParse(Number.AsSpan(value), style, provider, out result);

    public static bool TryParse(ReadOnlySpan<char> value, NumberStyles style,
        IFormatProvider? provider, out BigInteger result)
    {
        Number.ValidateIntegerStyle(style);
        return TryReadNumber(value, style, provider, false, out result);
    }

    public static BigInteger Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider) =>
        Parse(utf8Text, NumberStyles.Integer, provider);
    public static BigInteger Parse(ReadOnlySpan<byte> utf8Text, NumberStyles style = NumberStyles.Integer,
        IFormatProvider? provider = null) =>
        TryParse(utf8Text, style, provider, out var result) ? result : throw new FormatException();
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, out BigInteger result) =>
        TryParse(utf8Text, NumberStyles.Integer, null, out result);
    public static bool TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider, out BigInteger result) =>
        TryParse(utf8Text, NumberStyles.Integer, provider, out result);

    public static unsafe bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style,
        IFormatProvider? provider, out BigInteger result)
    {
        Number.ValidateIntegerStyle(style);
        char* heap = utf8Text.Length > 128 ? (char*)HeldMemory.Alloc(utf8Text.Length, sizeof(char)) : null;
        Span<char> space = heap == null ? stackalloc char[128] : new Span<char>(heap, utf8Text.Length);
        var s = Number.Utf16(utf8Text, space, out _, out bool valid);
        try
        {
            if (!valid) { result = default; return false; }
            return TryReadNumber(s, style, provider, true, out result);
        }
        finally { HeldMemory.Free(heap); }
    }

    private static unsafe bool TryReadNumber(ReadOnlySpan<char> s, NumberStyles style,
        IFormatProvider? provider, bool utf8, out BigInteger result)
    {
        result = default;
        if ((style & (NumberStyles.AllowHexSpecifier | NumberStyles.AllowBinarySpecifier)) != 0)
            return TryReadRadix(s, style, out result);

        byte* space = stackalloc byte[128];
        byte* heap = s.Length > 128 ? (byte*)HeldMemory.Alloc(s.Length, 1) : null;
        try
        {
            Number.NumberText n = default;
            n.Digits = heap == null ? space : heap;
            n.Capacity = s.Length;
            n.Integer = true;
            n.Big = true;
            n.Utf8 = utf8;
            if (!Number.ScanDigits(s, style, provider, ref n) ||
                n.Scale < n.Count || n.Scale == int.MaxValue) return false;
            if (n.Count == 0) return true;

            // Scale is the total digit count, including zeros supplied by
            // the exponent. Build base-10^9 groups directly, lowest first.
            uint[] groups = new uint[1 + (n.Scale - 1) / 9];
            for (int i = 0; i < n.Count; i++)
            {
                int group = NumberBounds.DigitGroup(n.Scale, i, 9);
                groups[group] = groups[group] * 10 + n.Digits[i];
            }
            int zeros = (n.Scale - n.Count) % 9;
            int last = NumberBounds.DigitGroup(n.Scale, n.Count - 1, 9);
            while (zeros-- > 0) groups[last] *= 10;
            result = new BigInteger(n.Negative ? -1 : 1, groups);
            return true;
        }
        finally { HeldMemory.Free(heap); }
    }

    private static bool TryReadRadix(ReadOnlySpan<char> s, NumberStyles style, out BigInteger result)
    {
        result = default;
        int width = (style & NumberStyles.AllowHexSpecifier) != 0 ? 4 : 1;
        int consumed = Number.RadixPrefix(s, style, width, out int start, out int end);
        if (consumed == 0 || consumed != s.Length) return false;

        // The highest digit supplies the sign, even for a partial word.
        bool negative = Number.BitsDigit(s[start], width) >= (1 << (width - 1));
        int perWord = 32 / width;
        int count = 1 + (end - start - 1) / perWord;
        Span<uint> words = count <= 64 ? stackalloc uint[count] : new uint[count];
        uint word = negative ? uint.MaxValue : 0;
        for (int i = start; i < end; i++)
        {
            word = (word << width) | (uint)Number.BitsDigit(s[i], width);
            int remaining = end - i - 1;
            if (remaining % perWord == 0) words[NumberBounds.DigitGroup(end, i, perWord)] = word;
        }
        result = FromWords(words, negative);
        return true;
    }
}
