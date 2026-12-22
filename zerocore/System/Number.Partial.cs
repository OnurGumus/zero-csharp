using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Runtime;

namespace System;

internal static unsafe partial class Number
{
    internal static bool ScanDigits(ReadOnlySpan<char> s, NumberStyles style,
        IFormatProvider? provider, ref NumberText n)
    {
        NumberFormatInfo? info = InfoFor(provider);
        return info == null ? Scan(s, style, ref n) : s_culture!.Scan(s, style, ref n, info);
    }

    internal static int RadixPrefix(ReadOnlySpan<char> s, NumberStyles style, int digitBits,
        out int start, out int end)
    {
        start = 0;
        if ((style & NumberStyles.AllowLeadingWhite) != 0)
            while (start < s.Length && IsWhite(s[start])) start++;
        end = start;
        while (end < s.Length && BitsDigit(s[end], digitBits) >= 0) end++;
        if (start == end) return 0;
        int p = end;
        if ((style & NumberStyles.AllowTrailingWhite) != 0)
            while (p < s.Length && IsWhite(s[p])) p++;
        return p;
    }

    private static bool SymbolAt(ReadOnlySpan<char> s, int start, string symbol, bool utf8)
    {
        if (symbol.Length == 0 || symbol.Length > s.Length - start ||
            !TextCasing.EqualsIgnoreCase(s.Slice(start, symbol.Length), AsSpan(symbol))) return false;
        if (!utf8 || symbol.Length == s.Length - start) return true;

        // .NET 11's UTF-8 prefix comparison treats a final three-byte
        // non-ASCII fragment differently from an exact match ("∞" vs "∞x").
        int ascii = 0;
        while (ascii < symbol.Length && symbol[ascii] < 128) ascii++;
        return ascii == symbol.Length ||
            System.Text.Encoding.UTF8.GetByteCount(AsSpan(symbol).Slice(ascii & ~3)) != 3;
    }

    private static int SymbolPrefix(ReadOnlySpan<char> s, IFormatProvider? provider, bool utf8)
    {
        var info = NumberFormatInfo.GetInstance(provider);
        int p = 0;
        while (p < s.Length && IsWhiteSpace(s[p])) p++;
        if (SymbolAt(s, p, info.NegativeInfinitySymbol, utf8)) p += info.NegativeInfinitySymbol.Length;
        else
        {
            if (SymbolAt(s, p, info.PositiveSign, utf8)) p += info.PositiveSign.Length;
            else if (SymbolAt(s, p, info.NegativeSign, utf8)) p += info.NegativeSign.Length;
            if (SymbolAt(s, p, info.NaNSymbol, utf8)) p += info.NaNSymbol.Length;
            else if (SymbolAt(s, p, info.PositiveInfinitySymbol, utf8)) p += info.PositiveInfinitySymbol.Length;
            else return 0;
        }
        while (p < s.Length && IsWhiteSpace(s[p])) p++;
        return p;
    }

    // Scan once for the boundary with no digit buffer. The normal parser
    // converts just that token, so overflow cannot fall back to a shorter token.
    private static int Prefix<T>(ReadOnlySpan<char> s, NumberStyles style,
        IFormatProvider? provider, bool utf8)
    {
        bool binaryFloat = typeof(T) == typeof(double) || typeof(T) == typeof(float) || typeof(T) == typeof(Half);
        if (binaryFloat || typeof(T) == typeof(decimal)) ValidateFloatStyle(style);
        else ValidateIntegerStyle(style);
        if ((style & (NumberStyles.AllowHexSpecifier | NumberStyles.AllowBinarySpecifier)) != 0)
        {
            int p = RadixPrefix(s, style, (style & NumberStyles.AllowHexSpecifier) != 0 ? 4 : 1, out _, out _);
            if (p != 0 && typeof(T) != typeof(BigInteger))
                while (p < s.Length && s[p] == '\0') p++;
            return p;
        }
        NumberText n = default;
        n.Utf8 = utf8;
        NumberFormatInfo? info = InfoFor(provider);
        if (!(info == null ? ScanPrefix(s, style, ref n) : s_culture!.ScanPrefix(s, style, ref n, info)))
            return binaryFloat ? SymbolPrefix(s, provider, utf8) : 0;
        int end = n.Consumed;
        while (end < s.Length && s[end] == '\0') end++;
        return end;
    }

    internal static bool Partial<T>(ReadOnlySpan<char> s, NumberStyles style,
        IFormatProvider? provider, [MaybeNullWhen(false)] out T result, out int consumed) where T : INumberBase<T>
    {
        consumed = Prefix<T>(s, style, provider, false);
        if (consumed != 0 && T.TryParse(s.Slice(0, consumed), style, provider, out result)) return true;
        consumed = 0;
        result = default;
        return false;
    }

    internal static bool Partial<T>(ReadOnlySpan<byte> utf8, NumberStyles style,
        IFormatProvider? provider, [MaybeNullWhen(false)] out T result, out int consumed) where T : INumberBase<T>
    {
        char* heap = utf8.Length > 128 ? (char*)HeldMemory.Alloc(utf8.Length, sizeof(char)) : null;
        Span<char> space = heap == null ? stackalloc char[128] : new Span<char>(heap, utf8.Length);
        // Ignore malformed bytes beyond the token. Reparse the original bytes
        // so culture-specific UTF-8 separator rules and validation still apply.
        var s = Utf16(utf8, space, out _, out _);
        try
        {
            int chars = Prefix<T>(s, style, provider, true);
            if (chars > 0)
            {
                int bytes = System.Text.Encoding.UTF8.GetByteCount(s.Slice(0, chars));
                if (bytes <= utf8.Length && T.TryParse(utf8.Slice(0, bytes), style, provider, out result))
                {
                    consumed = bytes;
                    return true;
                }
            }
            result = default;
            consumed = 0;
            return false;
        }
        finally { HeldMemory.Free(heap); }
    }
}
