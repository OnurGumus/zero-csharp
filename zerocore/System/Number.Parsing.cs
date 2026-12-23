// Text to numbers, as .NET's Parse and TryParse read it in the invariant
// culture, for every NumberStyles: the same text is accepted and rejected,
// with the same answer, the same FormatException or OverflowException, and
// the same ArgumentException for a style .NET refuses (scripts/parse-check
// compares the two over millions of strings).
//
// What .NET does and this does too:
// - Integers: whitespace around the number is 0x09-0x0D and ' ' only; with
//   NumberStyles.Number or Float, "1,000", "1.00" and "1e3" are integers,
//   "1.5" overflows. Hex and binary digits take no sign and no "0x"; they are
//   the bits of the type, so sbyte.Parse("FF", NumberStyles.HexNumber) is -1.
// - double, float and Half are correctly rounded, ties to even, from all the
//   digits given (up to .NET's 768, 113 and 22 significant ones; past those
//   only whether a digit isn't zero counts). Too large is Infinity, too small
//   is 0, "-0" is -0.0. "Infinity", "-Infinity" and "NaN" are read in any
//   case, with surrounding whitespace.
// - decimal keeps every digit it can (trailing zeros too: "1.50" has scale
//   2) and rounds the rest half to even, as .NET's NumberToDecimal does,
//   digit for digit.
// - Text ending in '\0' characters reads as if they weren't there.
//
// A double with at most 15 or so digits and a small exponent is one exact
// multiply or divide (Clinger's fast path); a whole number below 2^64 is its
// own bits. Anything else is divided out exactly in big integers, to 63 bits
// and whether anything remains, and rounded once: no double rounding, so
// float and Half are as exact as double.
//
// This file uses nothing but Span, NumberStyles, the exceptions, AsSpan
// and FromChars, so scripts/parse-check can build it into an ordinary .NET
// program.

#nullable enable annotations
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace System
{
    internal static unsafe partial class Number
    {
        internal const int Parsed = 0;
        internal const int NotANumber = 1;
        internal const int OutOfRange = 2;

        // ---- styles ----------------------------------------------------------

        private const NumberStyles AllStyles = NumberStyles.Any | NumberStyles.AllowHexSpecifier | NumberStyles.AllowBinarySpecifier;

        internal static void ValidateIntegerStyle(NumberStyles style)
        {
            if ((style & ~AllStyles) != 0)
                throw new ArgumentException("An undefined NumberStyles value is being used.", "style");
            if ((style & NumberStyles.AllowHexSpecifier) != 0 && (style & ~NumberStyles.HexNumber) != 0
                || (style & NumberStyles.AllowBinarySpecifier) != 0 && (style & ~NumberStyles.BinaryNumber) != 0)
                throw new ArgumentException("With the AllowHexSpecifier or AllowBinarySpecifier bit set in the enum bit field, the only other valid bits that can be combined into the enum value must be AllowLeadingWhite and AllowTrailingWhite.", "style");
        }

        internal static void ValidateFloatStyle(NumberStyles style)
        {
            if ((style & ~AllStyles) != 0)
                throw new ArgumentException("An undefined NumberStyles value is being used.", "style");
            if ((style & (NumberStyles.AllowHexSpecifier | NumberStyles.AllowBinarySpecifier)) != 0)
                throw new ArgumentException("The number styles AllowHexSpecifier and AllowBinarySpecifier are not supported on floating point data types.", "style");
        }

        internal static ReadOnlySpan<char> NotNull(string s)
        {
            if (s is null)
                throw new ArgumentNullException("s");
            return AsSpan(s);
        }

        internal static FormatException BadNumber(ReadOnlySpan<char> s)
        {
            fixed (char* chars = s)
                return new FormatException("The input string '" + FromChars(chars, s.Length) + "' was not in a correct format.");
        }

        // ---- integers --------------------------------------------------------

        // Parse for an integer type of `bits` bits (`maxDigits` decimal digits):
        // the value's bits, which the caller truncates to its type.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static ulong ParseInteger(ReadOnlySpan<char> s, NumberStyles style, bool signed, int bits, int maxDigits, string overflowMessage, IFormatProvider? provider)
        {
            ValidateIntegerStyle(style);
            NumberFormatInfo? info = InfoFor(provider);
            int status;
            ulong raw;
            if (style == NumberStyles.Integer && info == null)
            {
                fixed (char* p = s)
                    status = ParseIntegerStyle(p, p + s.Length, signed, bits, maxDigits, out raw);
            }
            else
                status = ParseIntegerCore(s, style, signed, bits, maxDigits, info, false, out raw);
            if (status == NotANumber)
                throw BadNumber(s);
            if (status == OutOfRange)
                throw new OverflowException(overflowMessage);
            return raw;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool TryParseInteger(ReadOnlySpan<char> s, NumberStyles style, bool signed, int bits, int maxDigits, IFormatProvider? provider, out ulong raw)
        {
            ValidateIntegerStyle(style);
            NumberFormatInfo? info = InfoFor(provider);
            int status;
            if (style == NumberStyles.Integer && info == null)
            {
                fixed (char* p = s)
                    status = ParseIntegerStyle(p, p + s.Length, signed, bits, maxDigits, out raw);
            }
            else
                status = ParseIntegerCore(s, style, signed, bits, maxDigits, info, false, out raw);
            if (status == Parsed)
                return true;
            raw = 0;
            return false;
        }

        // The same from UTF-8. The default style reads the bytes themselves;
        // the others read them as UTF-16 (see Utf16).
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static ulong ParseInteger(ReadOnlySpan<byte> utf8, NumberStyles style, bool signed, int bits, int maxDigits, string overflowMessage, IFormatProvider? provider)
        {
            ValidateIntegerStyle(style);
            NumberFormatInfo? info = InfoFor(provider);
            int status;
            ulong raw;
            if (style == NumberStyles.Integer && info == null)
            {
                fixed (byte* p = utf8)
                    status = ParseIntegerStyle(p, p + utf8.Length, signed, bits, maxDigits, out raw);
            }
            else
                status = ParseIntegerUtf16(utf8, style, signed, bits, maxDigits, info, out raw);
            if (status == NotANumber)
                throw BadNumber(utf8);
            if (status == OutOfRange)
                throw new OverflowException(overflowMessage);
            return raw;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool TryParseInteger(ReadOnlySpan<byte> utf8, NumberStyles style, bool signed, int bits, int maxDigits, IFormatProvider? provider, out ulong raw)
        {
            ValidateIntegerStyle(style);
            NumberFormatInfo? info = InfoFor(provider);
            int status;
            if (style == NumberStyles.Integer && info == null)
            {
                fixed (byte* p = utf8)
                    status = ParseIntegerStyle(p, p + utf8.Length, signed, bits, maxDigits, out raw);
            }
            else
                status = ParseIntegerUtf16(utf8, style, signed, bits, maxDigits, info, out raw);
            if (status == Parsed)
                return true;
            raw = 0;
            return false;
        }

        // The same in the default style, NumberStyles.Integer, which Parse and
        // TryParse without a style take. These never reach the general
        // scanner: a program that parses only so doesn't carry it (on a 6502,
        // most of what int.TryParse costs). A culture's own signs go through
        // its scanner, which only a culture brings.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static ulong ParseInteger(ReadOnlySpan<char> s, bool signed, int bits, int maxDigits, string overflowMessage, IFormatProvider? provider)
        {
            int status = ParseIntegerDefault(s, signed, bits, maxDigits, provider, out ulong raw);
            if (status == NotANumber)
                throw BadNumber(s);
            if (status == OutOfRange)
                throw new OverflowException(overflowMessage);
            return raw;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool TryParseInteger(ReadOnlySpan<char> s, bool signed, int bits, int maxDigits, IFormatProvider? provider, out ulong raw)
        {
            if (ParseIntegerDefault(s, signed, bits, maxDigits, provider, out raw) == Parsed)
                return true;
            raw = 0;
            return false;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static ulong ParseInteger(ReadOnlySpan<byte> utf8, bool signed, int bits, int maxDigits, string overflowMessage, IFormatProvider? provider)
        {
            int status = ParseIntegerDefault(utf8, signed, bits, maxDigits, provider, out ulong raw);
            if (status == NotANumber)
                throw BadNumber(utf8);
            if (status == OutOfRange)
                throw new OverflowException(overflowMessage);
            return raw;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool TryParseInteger(ReadOnlySpan<byte> utf8, bool signed, int bits, int maxDigits, IFormatProvider? provider, out ulong raw)
        {
            if (ParseIntegerDefault(utf8, signed, bits, maxDigits, provider, out raw) == Parsed)
                return true;
            raw = 0;
            return false;
        }

        private static int ParseIntegerDefault(ReadOnlySpan<char> s, bool signed, int bits, int maxDigits, IFormatProvider? provider, out ulong raw)
        {
            NumberFormatInfo? info = InfoFor(provider);
            if (info != null)
                return ParseIntegerCulture(s, signed, bits, maxDigits, info, false, out raw);
            fixed (char* p = s)
                return ParseIntegerStyle(p, p + s.Length, signed, bits, maxDigits, out raw);
        }

        private static int ParseIntegerDefault(ReadOnlySpan<byte> utf8, bool signed, int bits, int maxDigits, IFormatProvider? provider, out ulong raw)
        {
            NumberFormatInfo? info = InfoFor(provider);
            if (info != null)
                return ParseIntegerCulture(utf8, signed, bits, maxDigits, info, out raw);
            fixed (byte* p = utf8)
                return ParseIntegerStyle(p, p + utf8.Length, signed, bits, maxDigits, out raw);
        }

        // (Its own method: the stackalloc would cost the fast path too.)
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int ParseIntegerCulture(ReadOnlySpan<byte> utf8, bool signed, int bits, int maxDigits, NumberFormatInfo info, out ulong raw)
        {
            Span<char> space = stackalloc char[Utf16Space(utf8)];
            ReadOnlySpan<char> s = Utf16(utf8, space, out char* heap, out bool valid);
            raw = 0;
            int status = valid ? ParseIntegerCulture(s, signed, bits, maxDigits, info, true, out raw) : NotANumber;
            NativeMemory.Free(heap);
            return status;
        }

        // NumberStyles.Integer by a culture's symbols.
        private static int ParseIntegerCulture(ReadOnlySpan<char> s, bool signed, int bits, int maxDigits, NumberFormatInfo info, bool utf8, out ulong raw)
        {
            raw = 0;
            byte* digits = stackalloc byte[maxDigits];
            NumberText n = default;
            n.Digits = digits;
            n.Capacity = maxDigits;
            n.Integer = true;
            n.Utf8 = utf8;
            if (!s_culture!.Scan(s, NumberStyles.Integer, ref n, info))
                return NotANumber;
            return ToInteger(ref n, signed, bits, maxDigits, out raw);
        }

        private static int ParseIntegerUtf16(ReadOnlySpan<byte> utf8, NumberStyles style, bool signed, int bits, int maxDigits, NumberFormatInfo? info, out ulong raw)
        {
            Span<char> space = stackalloc char[Utf16Space(utf8)];
            ReadOnlySpan<char> s = Utf16(utf8, space, out char* heap, out bool valid);
            raw = 0;
            int status = valid ? ParseIntegerCore(s, style, signed, bits, maxDigits, info, true, out raw) : NotANumber;
            NativeMemory.Free(heap);
            return status;
        }

        // NumberStyles.Integer with the invariant culture's signs, the style
        // Parse and TryParse take by default, read as .NET's own fast path
        // reads it: whitespace, a sign, digits, whitespace (and '\0's), in
        // chars or UTF-8 bytes. The same answers as ParseIntegerCore, without
        // its scanner, buffer and style tests, in 16 bits for 8- and 16-bit
        // types and otherwise in 32 bits up to 9
        // significant digits, which on a 6502 is several times faster than 64.
        private static int ParseIntegerStyle<TChar>(TChar* p, TChar* end, bool signed, int bits, int maxDigits, out ulong raw)
            where TChar : unmanaged
        {
            raw = 0;
            while (p < end && IsWhite(Unit(p)))
                p++;
            bool negative = false;
            if (p < end && (Unit(p) == '-' || Unit(p) == '+'))
            {
                negative = Unit(p) == '-';
                p++;
            }
            TChar* start = p;
            if (bits <= 16)
            {
                // 8- and 16-bit types in 16 bits, 15% faster on a 6502. Only
                // the 5th significant digit can pass 65,535; past it the
                // number is too large, but the rest must still be digits.
                ushort value = 0;
                byte digits = 0;
                bool tooLarge = false;
                for (; p < end; p++)
                {
                    uint digit = Unit(p) - '0';
                    if (digit > 9)
                        break;
                    if (digits >= 5 || digits == 4 && (value > 6553 || value == 6553 && digit > 5))
                        tooLarge = true;
                    else
                    {
                        value = (ushort)(value * 10 + digit);
                        if (value != 0)
                            digits++;
                    }
                }
                if (p == start || !OnlyWhite(p, end))
                    return NotANumber;
                uint limit = bits == 8 ? 0xFFu : 0xFFFFu;
                if (signed)
                    limit = (limit >> 1) + (negative ? 1u : 0u);
                else if (negative && value != 0)
                    return OutOfRange;
                if (tooLarge || value > limit)
                    return OutOfRange;
                raw = negative ? 0 - (ulong)value : value;
                return Parsed;
            }
            uint small = 0;
            byte count = 0; // significant digits: leading zeros aren't
            for (; p < end; p++)
            {
                uint digit = Unit(p) - '0';
                if (digit > 9)
                    break;
                if (count == 9)
                    return ParseLongInteger(p, end, small, signed, bits, maxDigits, negative, out raw);
                small = small * 10 + digit;
                if (small != 0)
                    count++;
            }
            if (p == start || !OnlyWhite(p, end))
                return NotANumber;
            // At most 999,999,999, which every 32- and 64-bit type holds:
            // only a negative unsigned number can be out of range.
            if (!signed && negative && small != 0)
                return OutOfRange;
            raw = negative ? 0 - (ulong)small : small;
            return Parsed;
        }

        // From the 10th significant digit, at p, on: in a ulong. Up to 19
        // digits always fit, so only a 20th can overflow it.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int ParseLongInteger<TChar>(TChar* p, TChar* end, uint small, bool signed, int bits, int maxDigits, bool negative, out ulong raw)
            where TChar : unmanaged
        {
            raw = 0;
            ulong value = small;
            int count = 9;
            bool overflow = false;
            for (; p < end; p++)
            {
                uint digit = Unit(p) - '0';
                if (digit > 9)
                    break;
                if (count >= maxDigits || count == 19 && (value > ulong.MaxValue / 10 || value == ulong.MaxValue / 10 && digit > ulong.MaxValue % 10))
                    overflow = true;
                else if (!overflow)
                    value = value * 10 + digit;
                count++;
            }
            if (!OnlyWhite(p, end))
                return NotANumber;
            if (overflow || value > Limit(signed, bits, negative) || !signed && negative)
                return OutOfRange;
            raw = negative ? 0 - value : value;
            return Parsed;
        }

        // The largest magnitude an integer type holds: a negative signed one
        // one more. (No 64-bit shift by a variable: a 6502 loops for those.)
        private static ulong Limit(bool signed, int bits, bool negative)
        {
            ulong max = bits == 8 ? 0xFFUL : bits == 16 ? 0xFFFFUL : bits == 32 ? 0xFFFFFFFFUL : 0xFFFFFFFFFFFFFFFFUL;
            return signed ? (max >> 1) + (negative ? 1UL : 0UL) : max;
        }

        // A char or UTF-8 byte's value. (sizeof(TChar) is known for each.)
        private static uint Unit<TChar>(TChar* p) where TChar : unmanaged => sizeof(TChar) == 1 ? *(byte*)p : *(char*)p;

        private static bool IsWhite(uint c) => c == ' ' || c - '\t' <= '\r' - '\t';

        // Only whitespace, then only '\0's, to the end.
        private static bool OnlyWhite<TChar>(TChar* p, TChar* end) where TChar : unmanaged
        {
            while (p < end && IsWhite(Unit(p)))
                p++;
            while (p < end && Unit(p) == 0)
                p++;
            return p == end;
        }

        // UTF-8 text as the same text in UTF-16, for parsing it: in `space`
        // when it is big enough (a char per byte always is), which the caller
        // stackallocs Utf16Space(utf8) chars for. Longer text goes to native
        // memory, `heap`, which the caller frees with NativeMemory.Free once
        // it has parsed (null when the stack held it): zero mode has no GC, so
        // a char[] would stay until its arena ends, a parsing loop would keep
        // growing, and .NET's TryParse allocates nothing. As .NET decodes it,
        // an ill-formed sequence is one U+FFFD for each maximal part of a
        // valid one, so "4\xFFx" reads (and fails) as "4\uFFFDx". Decoded
        // here, not by Encoding.UTF8, which would cost a small machine 2 KB.
        internal static int Utf16Space(ReadOnlySpan<byte> utf8) => utf8.Length <= 128 ? utf8.Length : 0;


        // A FormatException for UTF-8 text, with the text as .NET gives it:
        // none when the bytes aren't UTF-8.
        internal static FormatException BadNumber(ReadOnlySpan<byte> utf8)
        {
            Span<char> space = stackalloc char[Utf16Space(utf8)];
            ReadOnlySpan<char> s = Utf16(utf8, space, out char* heap, out bool valid);
            FormatException e = valid ? BadNumber(s) : new FormatException("Input string was not in a correct format.");
            NativeMemory.Free(heap);
            return e;
        }

        // `valid` is false when the bytes aren't UTF-8: then they are never a
        // number, as .NET matches UTF-8 bytes, which a U+FFFD that stands for
        // bad bytes doesn't (it could be a culture's sign or symbol here).
        internal static ReadOnlySpan<char> Utf16(ReadOnlySpan<byte> utf8, Span<char> space, out char* heap, out bool valid)
        {
            valid = true;
            heap = null;
            if (space.Length < utf8.Length)
            {
                heap = (char*)NativeMemory.Alloc((nuint)utf8.Length, sizeof(char));
                space = new Span<char>(heap, utf8.Length);
            }
            int count;
            fixed (byte* bytes = utf8)
            fixed (char* chars = space)
            {
                byte* p = bytes;
                byte* end = bytes + utf8.Length;
                char* o = chars;
                while (p < end)
                {
                    uint b = *p++;
                    if (b < 0x80)
                    {
                        *o++ = (char)b;
                        continue;
                    }
                    // How many bytes follow, and the range the first of them
                    // must be in: no overlong forms, surrogates or past U+10FFFF.
                    int more = b >= 0xC2 && b <= 0xDF ? 1 : b >= 0xE0 && b <= 0xEF ? 2 : b >= 0xF0 && b <= 0xF4 ? 3 : 0;
                    uint low = b == 0xE0 ? 0xA0u : b == 0xF0 ? 0x90u : 0x80u;
                    uint high = b == 0xED ? 0x9Fu : b == 0xF4 ? 0x8Fu : 0xBFu;
                    uint c = b & (0x3Fu >> more);
                    int k = 0;
                    while (k < more && p < end && *p >= low && *p <= high)
                    {
                        c = (c << 6) | (*p++ & 0x3Fu);
                        low = 0x80;
                        high = 0xBF;
                        k++;
                    }
                    if (more == 0 || k < more)
                    {
                        *o++ = '\uFFFD';
                        valid = false;
                    }
                    else if (c < 0x10000)
                        *o++ = (char)c;
                    else
                    {
                        *o++ = (char)(0xD7C0 + (c >> 10));
                        *o++ = (char)(0xDC00 | (c & 0x3FF));
                    }
                }
                count = (int)(o - chars);
            }
            return space.Slice(0, count);
        }

        private static int ParseIntegerCore(ReadOnlySpan<char> s, NumberStyles style, bool signed, int bits, int maxDigits, NumberFormatInfo? info, bool utf8, out ulong raw)
        {
            raw = 0;
            if ((style & NumberStyles.AllowHexSpecifier) != 0)
                return ParseBits(s, style, bits, 4, out raw);
            if ((style & NumberStyles.AllowBinarySpecifier) != 0)
                return ParseBits(s, style, bits, 1, out raw);

            byte* digits = stackalloc byte[maxDigits];
            NumberText n = default;
            n.Digits = digits;
            n.Capacity = maxDigits;
            n.Integer = true;
            n.Utf8 = utf8;
            if (!(info == null ? Scan(s, style, ref n) : s_culture!.Scan(s, style, ref n, info)))
                return NotANumber;
            return ToInteger(ref n, signed, bits, maxDigits, out raw);
        }

        // The integer a scanned number is: the digits, then Scale - Count
        // zeros; nothing may follow the point.
        private static int ToInteger(ref NumberText n, bool signed, int bits, int maxDigits, out ulong raw)
        {
            raw = 0;
            byte* digits = n.Digits;
            if (n.Scale > maxDigits || n.Scale < n.Count || (!signed && n.Negative) || n.NonZeroTail)
                return OutOfRange;
            ulong limit = Limit(signed, bits, n.Negative);
            // At most maxDigits digits. The first 9 always fit in a uint, and up
            // to 19 in a ulong, so only a 20th can overflow, and the limit is
            // checked once at the end: no division a digit, and 64-bit
            // arithmetic only past 9 digits (a 6502 does both a byte or a bit
            // at a time, thousands of cycles each).
            int scale = n.Scale;
            int i = 0;
            uint small = 0;
            for (; i < scale && i < 9; i++)
                small = small * 10 + (i < n.Count ? digits[i] : 0u);
            ulong value = small;
            for (; i < scale; i++)
            {
                uint digit = i < n.Count ? digits[i] : 0u;
                if (i == 19 && (value > ulong.MaxValue / 10 || value == ulong.MaxValue / 10 && digit > ulong.MaxValue % 10))
                    return OutOfRange;
                value = value * 10 + digit;
            }
            if (value > limit)
                return OutOfRange;
            raw = n.Negative ? 0 - value : value;
            return Parsed;
        }

        // Hex (4 bits a digit) or binary (1): no sign, no prefix, at most
        // `bits` bits once leading zeros are dropped.
        private static int ParseBits(ReadOnlySpan<char> s, NumberStyles style, int bits, int digitBits, out ulong raw)
        {
            raw = 0;
            int p = 0;
            if ((style & NumberStyles.AllowLeadingWhite) != 0)
            {
                while (p < s.Length && IsWhite(s[p]))
                    p++;
            }
            if (p == s.Length || BitsDigit(s[p], digitBits) < 0)
                return NotANumber;

            ulong value = 0;
            int significant = 0;
            bool overflow = false;
            for (; p < s.Length; p++)
            {
                int digit = BitsDigit(s[p], digitBits);
                if (digit < 0)
                    break;
                if (value == 0 && digit == 0)
                    continue;
                if (significant == bits / digitBits)
                    overflow = true;
                else
                {
                    value = (value << digitBits) | (uint)digit;
                    significant++;
                }
            }
            if ((style & NumberStyles.AllowTrailingWhite) != 0)
            {
                while (p < s.Length && IsWhite(s[p]))
                    p++;
            }
            if (!OnlyNulls(s, p))
                return NotANumber;
            if (overflow)
                return OutOfRange;
            raw = value;
            return Parsed;
        }

        internal static int BitsDigit(char c, int digitBits)
        {
            if (digitBits == 1)
                return c == '0' ? 0 : c == '1' ? 1 : -1;
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        // ---- the text of a number --------------------------------------------

        // The significant digits as .NET's NumberBuffer keeps them: no leading
        // zeros, no trailing ones, and the value is 0.D1D2D3... * 10^Scale.
        internal struct NumberText
        {
            public byte* Digits;
            public int Capacity;
            public int Count;
            public int Scale;
            public bool Negative;
            public bool NonZeroTail; // a digit past Capacity wasn't zero
            public bool Integer;
            public bool Decimal;     // keeps trailing zeros and a zero's scale
            public int Consumed;     // how many characters ScanPrefix read
            public bool Utf8;        // from UTF-8: a space isn't a no-break space
            public bool Big;         // for a BigInteger
        }

        private const int StateSign = 1;
        private const int StateParens = 2;
        private const int StateDigits = 4;
        private const int StateNonZero = 8;
        private const int StateDecimal = 16;
        private const int StateCurrency = 32;

        private const char CurrencySymbol = '\u00A4';

        private static bool IsWhite(char c) => c == ' ' || (uint)(c - '\t') <= '\r' - '\t';
        private static bool IsDigit(char c) => (uint)(c - '0') <= 9;
        private static char At(ReadOnlySpan<char> s, int i) => i < s.Length ? s[i] : '\0';

        private static bool OnlyNulls(ReadOnlySpan<char> s, int p)
        {
            for (; p < s.Length; p++)
            {
                if (s[p] != '\0')
                    return false;
            }
            return true;
        }

        private static bool Scan(ReadOnlySpan<char> s, NumberStyles style, ref NumberText n) =>
            ScanPrefix(s, style, ref n) && OnlyNulls(s, n.Consumed);

        // The steps of .NET's TryParseNumber, in the invariant culture. Says
        // where the number ended rather than checking what follows: a flag to
        // choose costs a C64 program that parses an integer 1 KB.
        private static bool ScanPrefix(ReadOnlySpan<char> s, NumberStyles style, ref NumberText n)
        {
            int state = 0;
            bool currency = (style & NumberStyles.AllowCurrencySymbol) != 0;
            int p = 0;
            char ch = At(s, 0);

            // Whitespace, a sign or '(' and the currency symbol, in any order;
            // no whitespace between a sign and the digits ("- 5"), unless the
            // currency symbol came first.
            while (true)
            {
                if (!IsWhite(ch) || (style & NumberStyles.AllowLeadingWhite) == 0
                    || ((state & StateSign) != 0 && (state & StateCurrency) == 0))
                {
                    if ((style & NumberStyles.AllowLeadingSign) != 0 && (state & StateSign) == 0 && (ch == '+' || ch == '-'))
                    {
                        state |= StateSign;
                        if (ch == '-')
                            n.Negative = true;
                    }
                    else if (ch == '(' && (style & NumberStyles.AllowParentheses) != 0 && (state & StateSign) == 0)
                    {
                        state |= StateSign | StateParens;
                        n.Negative = true;
                    }
                    else if (currency && ch == CurrencySymbol)
                    {
                        state |= StateCurrency;
                        currency = false;
                    }
                    else
                        break;
                }
                ch = At(s, ++p);
            }

            // Digits, the point and group separators.
            int count = 0;
            int end = 0;
            while (true)
            {
                if (IsDigit(ch))
                {
                    state |= StateDigits;
                    if (ch != '0' || (state & StateNonZero) != 0)
                    {
                        if (count < n.Capacity)
                        {
                            n.Digits[count] = (byte)(ch - '0');
                            if (ch != '0' || n.Decimal)
                                end = count + 1;
                        }
                        else if (ch != '0')
                            n.NonZeroTail = true;
                        if ((state & StateDecimal) == 0)
                            n.Scale++;
                        count++;
                        state |= StateNonZero;
                    }
                    else if ((state & StateDecimal) != 0)
                        n.Scale--;
                }
                else if ((style & NumberStyles.AllowDecimalPoint) != 0 && (state & StateDecimal) == 0 && ch == '.')
                    state |= StateDecimal;
                else if ((style & NumberStyles.AllowThousands) != 0 && (state & StateDigits) != 0
                    && (state & StateDecimal) == 0 && ch == ',')
                {
                }
                else
                    break;
                ch = At(s, ++p);
            }
            n.Count = end;
            if ((state & StateDigits) == 0)
                return false;

            // The exponent; an 'e' without digits after it isn't one.
            if ((ch == 'E' || ch == 'e') && (style & NumberStyles.AllowExponent) != 0)
            {
                int before = p;
                ch = At(s, ++p);
                bool negative = false;
                if (ch == '+')
                    ch = At(s, ++p);
                else if (ch == '-')
                {
                    negative = true;
                    ch = At(s, ++p);
                }
                if (IsDigit(ch))
                {
                    int exponent = 0;
                    do
                    {
                        if (exponent >= 100_000_000)
                        {
                            // Far past any result but 0 or Infinity.
                            exponent = int.MaxValue;
                            n.Scale = 0;
                            while (IsDigit(ch))
                                ch = At(s, ++p);
                            break;
                        }
                        exponent = exponent * 10 + (ch - '0');
                        ch = At(s, ++p);
                    }
                    while (IsDigit(ch));
                    n.Scale += negative ? -exponent : exponent;
                }
                else
                {
                    p = before;
                    ch = At(s, p);
                }
            }

            // Whitespace, a trailing sign, ')' and the currency symbol.
            while (true)
            {
                if (!IsWhite(ch) || (style & NumberStyles.AllowTrailingWhite) == 0)
                {
                    if ((style & NumberStyles.AllowTrailingSign) != 0 && (state & StateSign) == 0 && (ch == '+' || ch == '-'))
                    {
                        state |= StateSign;
                        if (ch == '-')
                            n.Negative = true;
                    }
                    else if (ch == ')' && (state & StateParens) != 0)
                        state &= ~StateParens;
                    else if (currency && ch == CurrencySymbol)
                        currency = false;
                    else
                        break;
                }
                ch = At(s, ++p);
            }
            if ((state & StateParens) != 0)
                return false;
            if ((state & StateNonZero) == 0)
            {
                // A decimal zero keeps its scale ("0.00" is 0.00).
                if (!n.Decimal)
                    n.Scale = 0;
                // An integer zero has no sign, unless it had a point ("-0.0").
                if (n.Integer && (state & StateDecimal) == 0)
                    n.Negative = false;
            }
            n.Consumed = p;
            return true;
        }

        // ---- decimal -------------------------------------------------------------

        // .NET's buffer for decimal: 29 digits and one to round with.
        private const int DecimalDigits = 30;

        // A decimal's parts: its 96-bit integer, scale and sign.
        internal struct DecimalParts
        {
            public ulong Lo64;
            public uint Hi32;
            public int Scale;
            public bool Negative;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static void ValidateDecimalStyle(NumberStyles style)
        {
            if ((style & (NumberStyles.AllowHexSpecifier | NumberStyles.AllowBinarySpecifier)) != 0 && (style & ~AllStyles) == 0)
                throw new ArgumentException("The number styles AllowHexSpecifier and AllowBinarySpecifier are not supported on the decimal type.", "style");
            ValidateFloatStyle(style);
        }

        // After ValidateDecimalStyle, and InfoFor for the info.
        internal static int TryParseDecimal(ReadOnlySpan<char> s, NumberStyles style, NumberFormatInfo? info, out DecimalParts value, bool utf8 = false)
        {
            value = default;
            byte* digits = stackalloc byte[DecimalDigits];
            NumberText n = default;
            n.Digits = digits;
            n.Capacity = DecimalDigits;
            n.Decimal = true;
            n.Utf8 = utf8;
            if (!(info == null ? Scan(s, style, ref n) : s_culture!.Scan(s, style, ref n, info)))
                return NotANumber;
            if (!ToDecimal(ref n, out value))
            {
                value = default;
                return OutOfRange;
            }
            return Parsed;
        }

        // The digit after `p`, or -1 past the last.
        private static int NextDigit(ref NumberText n, ref int p) => ++p < n.Count ? n.Digits[p] : -1;

        // .NET's NumberToDecimal, step for step: up to 29 digits (fewer when
        // they don't fit 96 bits) at a scale of at most 28, the next digit
        // rounding half to even. False when even scale 0 doesn't fit.
        private static bool ToDecimal(ref NumberText n, out DecimalParts value)
        {
            value = default;
            value.Negative = n.Negative;
            int p = 0;
            int e = n.Scale;
            int c = n.Count > 0 ? n.Digits[0] : -1;
            if (c < 0)
            {
                // Zero, at the scale written (at most 28).
                value.Scale = -e < 0 ? 0 : -e > 28 ? 28 : -e;
                return true;
            }
            if (e > 29)
                return false;

            ulong low64 = 0;
            while (e > -28)
            {
                e--;
                low64 = low64 * 10 + (uint)c;
                c = NextDigit(ref n, ref p);
                if (low64 >= 0xFFFFFFFFFFFFFFFFUL / 10)
                    break;
                if (c < 0)
                {
                    while (e > 0)
                    {
                        e--;
                        low64 *= 10;
                        if (low64 >= 0xFFFFFFFFFFFFFFFFUL / 10)
                            break;
                    }
                    break;
                }
            }

            uint high = 0;
            while ((e > 0 || (c >= 0 && e > -28))
                && (high < 0xFFFFFFFFu / 10 || (high == 0xFFFFFFFFu / 10
                    && (low64 < 0x9999999999999999UL || (low64 == 0x9999999999999999UL && c <= 5)))))
            {
                ulong tmpLow = (ulong)(uint)low64 * 10;
                ulong tmp64 = (ulong)(uint)(low64 >> 32) * 10 + (tmpLow >> 32);
                low64 = (uint)tmpLow + (tmp64 << 32);
                high = (uint)(tmp64 >> 32) + high * 10;
                if (c >= 0)
                {
                    low64 += (uint)c;
                    if (low64 < (uint)c)
                        high++;
                    c = NextDigit(ref n, ref p);
                }
                e--;
            }

            bool roundUp = c >= 5;
            if (c == 5 && (low64 & 1) == 0)
            {
                // A tie rounds to the even side: up only if something follows.
                bool zeroTail = !n.NonZeroTail;
                c = NextDigit(ref n, ref p);
                while (c >= 0 && zeroTail)
                {
                    zeroTail = c == 0;
                    c = NextDigit(ref n, ref p);
                }
                roundUp = !zeroTail;
            }
            if (roundUp && ++low64 == 0 && ++high == 0)
            {
                // Carried past 96 bits: one digit fewer.
                low64 = 0x999999999999999AUL;
                high = 0xFFFFFFFFu / 10;
                e++;
            }
            if (e > 0)
                return false;
            if (e <= -29)
            {
                // A zero (or less than half the smallest step) past scale 28.
                value.Scale = 28;
                return true;
            }
            value.Lo64 = low64;
            value.Hi32 = high;
            value.Scale = -e;
            return true;
        }

        // ---- double, float and Half ------------------------------------------

        // A binary floating-point format: `precision` significand bits (with
        // the implicit one), `exponentBits`, and NaN's bits.
        internal struct FloatFormat
        {
            public int Precision;
            public int ExponentBits;
            public int MaxDigits;  // .NET's: past these only a nonzero tail counts
            public int MaxScale;   // 10^MaxScale and above is Infinity
            public int MinScale;   // below 10^MinScale is 0
            public ulong NaN;
        }

        internal static FloatFormat DoubleFormat => new FloatFormat
        {
            Precision = 53, ExponentBits = 11, MaxDigits = 768, MaxScale = 309, MinScale = -324, NaN = 0xFFF8000000000000UL,
        };

        internal static FloatFormat SingleFormat => new FloatFormat
        {
            Precision = 24, ExponentBits = 8, MaxDigits = 113, MaxScale = 39, MinScale = -46, NaN = 0xFFC00000UL,
        };

        internal static FloatFormat HalfFormat => new FloatFormat
        {
            Precision = 11, ExponentBits = 5, MaxDigits = 22, MaxScale = 5, MinScale = -8, NaN = 0xFE00UL,
        };

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static ulong ParseFloat(ReadOnlySpan<char> s, NumberStyles style, FloatFormat format, IFormatProvider? provider)
        {
            ValidateFloatStyle(style);
            if (!ParseFloatCore(s, style, format, InfoFor(provider), false, out ulong bits))
                throw BadNumber(s);
            return bits;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool TryParseFloat(ReadOnlySpan<char> s, NumberStyles style, FloatFormat format, IFormatProvider? provider, out ulong bits)
        {
            ValidateFloatStyle(style);
            return ParseFloatCore(s, style, format, InfoFor(provider), false, out bits);
        }

        // The same from UTF-8, read as UTF-16 (see Utf16).
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static ulong ParseFloat(ReadOnlySpan<byte> utf8, NumberStyles style, FloatFormat format, IFormatProvider? provider)
        {
            if (!TryParseFloat(utf8, style, format, provider, out ulong bits))
                throw BadNumber(utf8);
            return bits;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool TryParseFloat(ReadOnlySpan<byte> utf8, NumberStyles style, FloatFormat format, IFormatProvider? provider, out ulong bits)
        {
            ValidateFloatStyle(style);
            NumberFormatInfo? info = InfoFor(provider); // may throw: before Utf16
            Span<char> space = stackalloc char[Utf16Space(utf8)];
            ReadOnlySpan<char> s = Utf16(utf8, space, out char* heap, out bool valid);
            bits = 0;
            bool parsed = valid && ParseFloatCore(s, style, format, info, true, out bits);
            NativeMemory.Free(heap);
            return parsed;
        }

        private static bool ParseFloatCore(ReadOnlySpan<char> s, NumberStyles style, FloatFormat format, NumberFormatInfo? info, bool utf8, out ulong bits)
        {
            byte* digits = stackalloc byte[format.MaxDigits];
            NumberText n = default;
            n.Digits = digits;
            n.Capacity = format.MaxDigits;
            n.Utf8 = utf8;
            if (info == null ? Scan(s, style, ref n) : s_culture!.Scan(s, style, ref n, info))
            {
                bits = ToFloat(ref n, format);
                return true;
            }
            return info == null ? ParseSymbol(s, format, out bits) : s_culture!.ParseSymbol(s, format, info, out bits);
        }

        // "Infinity", "-Infinity", "NaN", "+Infinity", "+NaN" and "-NaN", in
        // any case, with whitespace around them, whatever the style.
        private static bool ParseSymbol(ReadOnlySpan<char> s, out bool negative, out bool infinity)
        {
            negative = false;
            infinity = false;
            int start = 0, end = s.Length;
            while (start < end && IsWhiteSpace(s[start]))
                start++;
            while (end > start && IsWhiteSpace(s[end - 1]))
                end--;
            ReadOnlySpan<char> text = s.Slice(start, end - start);
            if (text.Length > 0 && (text[0] == '+' || text[0] == '-'))
            {
                negative = text[0] == '-';
                text = text.Slice(1);
            }
            if (EqualsIgnoreCase(text, "infinity"))
                return infinity = true;
            if (EqualsIgnoreCase(text, "nan"))
                return true;
            return false;
        }

        private static bool ParseSymbol(ReadOnlySpan<char> s, FloatFormat format, out ulong bits)
        {
            bits = 0;
            if (!ParseSymbol(s, out bool negative, out bool infinity))
                return false;
            if (!infinity)
            {
                bits = format.NaN;
                return true;
            }
            int fraction = format.Precision - 1;
            bits = ((1UL << format.ExponentBits) - 1) << fraction;
            if (negative)
                bits |= 1UL << (fraction + format.ExponentBits);
            return true;
        }

        // char.IsWhiteSpace's set, without the Unicode tables.
        private static bool IsWhiteSpace(char c)
            => c == ' ' || (c >= '\t' && c <= '\r') || c == '\u0085' || c == '\u00A0' || c == '\u1680'
            || (c >= '\u2000' && c <= '\u200A') || c == '\u2028' || c == '\u2029' || c == '\u202F'
            || c == '\u205F' || c == '\u3000';

        private static bool EqualsIgnoreCase(ReadOnlySpan<char> text, string lowercase)
        {
            if (text.Length != lowercase.Length)
                return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= 'A' && c <= 'Z')
                    c = (char)(c + 32);
                if (c != lowercase[i])
                    return false;
            }
            return true;
        }

        private static ulong ToFloat(ref NumberText n, FloatFormat format)
        {
            ulong sign = n.Negative ? 1UL << (format.Precision - 1 + format.ExponentBits) : 0;
            if (n.Count == 0 || n.Scale < format.MinScale)
                return sign;
            if (n.Scale > format.MaxScale)
                return sign | Infinity(format);

            // The value is digits * 10^exponent.
            int exponent = n.Scale - n.Count;
            if (n.Count <= 19)
            {
                ulong digits = 0;
                for (int i = 0; i < n.Count; i++)
                    digits = digits * 10 + n.Digits[i];

                // A whole number below 2^64: its bits as they are.
                ulong whole = digits;
                int e = exponent;
                while (e > 0 && whole <= 0xFFFFFFFFFFFFFFFFUL / 10)
                {
                    whole *= 10;
                    e--;
                }
                if (e == 0)
                    return sign | Round(whole, 0, n.NonZeroTail, format);

                // Both exact as doubles, so one multiply or divide rounds
                // correctly (Clinger's fast path); only for double, as for
                // float or Half that would round twice.
                if (format.Precision == 53 && !n.NonZeroTail && digits <= 1UL << 53 && exponent >= -22 && exponent <= 22)
                {
                    double value = exponent >= 0 ? digits * Pow10(exponent) : digits / Pow10(-exponent);
                    return sign | *(ulong*)&value;
                }
            }
            return sign | Divide(ref n, exponent, format);
        }

        private static ulong Infinity(FloatFormat format) =>
            ((1UL << format.ExponentBits) - 1) << (format.Precision - 1);

        // 10^n, exact for n <= 22: every power and product is a representable
        // integer.
        private static double Pow10(int n)
        {
            double result = 1;
            double power = 10;
            while (n > 0)
            {
                if ((n & 1) != 0)
                    result *= power;
                power *= power;
                n >>= 1;
            }
            return result;
        }

        // The value (q + a little, if `sticky`) * 2^e2, rounded once to the
        // format, ties to even: its bits, without the sign.
        private static ulong Round(ulong q, int e2, bool sticky, FloatFormat format)
        {
            if (q == 0)
                return 0;
            int fractionBits = format.Precision - 1;
            int maxExponent = (1 << (format.ExponentBits - 1)) - 1;
            int minExponent = 1 - maxExponent;
            int length = 64;
            while ((q >> (length - 1)) == 0)
                length--;
            int top = length - 1 + e2; // the power of two of the leading bit
            if (top > maxExponent)
                return Infinity(format);

            // The power of two of the last bit kept: fixed for denormals.
            int unit = (top > minExponent ? top : minExponent) - fractionBits;
            int drop = unit - e2;
            ulong whole;
            if (drop <= 0)
                whole = q << -drop; // fits: length - drop <= precision
            else if (drop > 64)
                return 0; // below half the smallest denormal
            else
            {
                whole = drop == 64 ? 0 : q >> drop;
                ulong rest = drop == 64 ? q : q & ((1UL << drop) - 1);
                ulong half = 1UL << (drop - 1);
                if (rest > half || (rest == half && (sticky || (whole & 1) != 0)))
                    whole++;
                if (whole == 1UL << format.Precision)
                {
                    whole >>= 1;
                    unit++;
                }
            }

            if (whole < 1UL << fractionBits)
                return whole; // denormal, or 0
            int biased = unit + fractionBits + maxExponent;
            if (biased >= (1 << format.ExponentBits) - 1)
                return Infinity(format);
            return ((ulong)biased << fractionBits) | (whole & ((1UL << fractionBits) - 1));
        }

        // ---- exact division ----------------------------------------------------

        // Big enough for 768 digits over 5^1092, shifted to 63 bits more.
        private const int ParseLimbs = 90;

        private struct ParseBig
        {
            public int Length;
            public fixed uint L[ParseLimbs];
        }

        // digits * 10^exponent = (digits * 5^exponent) * 2^exponent, as a
        // quotient of big integers, divided out to 62 or 63 bits; the remainder
        // (or a digit past the 768th) only says the value is a little more.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong Divide(ref NumberText n, int exponent, FloatFormat format)
        {
            ParseBig top, bottom;
            top.Length = 0;
            bottom.Length = 0;
            for (int i = 0; i < n.Count; i += 9)
            {
                int take = n.Count - i < 9 ? n.Count - i : 9;
                uint chunk = 0, factor = 1;
                for (int j = 0; j < take; j++)
                {
                    chunk = chunk * 10 + n.Digits[i + j];
                    factor *= 10;
                }
                BigMulAdd(&top, factor, chunk);
            }
            BigMulAdd(&bottom, 1, 1);
            if (exponent >= 0)
                BigMulPow5(&top, exponent);
            else
                BigMulPow5(&bottom, -exponent);
            int e2 = exponent;

            // Shift so that top / bottom is in [2^61, 2^63).
            int shift = 62 - (BigBitLength(&top) - BigBitLength(&bottom));
            if (shift > 0)
                BigShiftLeft(&top, shift);
            else
                BigShiftLeft(&bottom, -shift);
            e2 -= shift;

            // Long division, a bit at a time, from 2^62 down.
            BigShiftLeft(&bottom, 62);
            ulong q = 0;
            for (int bit = 62; bit >= 0; bit--)
            {
                q <<= 1;
                if (BigCompare(&top, &bottom) >= 0)
                {
                    BigSub(&top, &bottom);
                    q |= 1;
                }
                BigShiftRight1(&bottom);
            }
            return Round(q, e2, top.Length != 0 || n.NonZeroTail, format);
        }

        // x = x / divisor, returning the remainder.
        private static uint BigDivSmall(ParseBig* x, uint divisor)
        {
            ulong rem = 0;
            for (int i = x->Length - 1; i >= 0; i--)
            {
                ulong t = (rem << 32) | x->L[i];
                x->L[i] = (uint)(t / divisor);
                rem = t % divisor;
            }
            while (x->Length > 0 && x->L[x->Length - 1] == 0)
                x->Length--;
            return (uint)rem;
        }

        // ---- decimal to double, float ---------------------------------------------

        // A decimal's value (lo64, hi32) / 10^scale, correctly rounded to the
        // format: its bits, without the sign (as .NET 11's conversion).
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static ulong DecimalToFloat(ulong lo64, uint hi32, int scale, FloatFormat format)
        {
            uint* x = stackalloc uint[3];
            x[0] = (uint)lo64;
            x[1] = (uint)(lo64 >> 32);
            x[2] = hi32;
            byte* digits = stackalloc byte[29];
            int count = 0;
            while ((x[0] | x[1] | x[2]) != 0)
            {
                ulong rem = 0;
                for (int i = 2; i >= 0; i--)
                {
                    ulong t = (rem << 32) | x[i];
                    x[i] = (uint)(t / 10);
                    rem = t % 10;
                }
                digits[count++] = (byte)rem;
            }
            for (int i = 0, j = count - 1; i < j; i++, j--)
            {
                byte t = digits[i];
                digits[i] = digits[j];
                digits[j] = t;
            }
            NumberText n = default;
            n.Digits = digits;
            n.Capacity = 29;
            n.Scale = count - scale;
            while (count > 0 && digits[count - 1] == 0)
                count--;
            n.Count = count;
            return ToFloat(ref n, format);
        }

        // ---- rounding to decimal places -----------------------------------------

        // .NET 11's Math.Round(value, digits, mode) for a finite value below
        // 2^52 (2^23 for float) and digits > 0: the exact value rounded to
        // `digits` places, then the nearest double (float) to that. `bits` is
        // the value's; `mode` is MidpointRounding's.
        //
        // A binary value m * 2^-k is exactly (m * 5^k) / 10^k, so its decimal
        // digits are those of the integer m * 5^k: rounding is a matter of
        // looking at the digits dropped.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static ulong RoundToDigits(ulong bits, int digits, int mode, FloatFormat format)
        {
            int fractionBits = format.Precision - 1;
            bool negative = (bits >> (fractionBits + format.ExponentBits)) != 0;
            int biased = (int)((bits >> fractionBits) & ((1UL << format.ExponentBits) - 1));
            ulong m = bits & ((1UL << fractionBits) - 1);
            int bias = (1 << (format.ExponentBits - 1)) - 1;
            int k;
            if (biased == 0)
                k = bias - 1 + fractionBits;
            else
            {
                m |= 1UL << fractionBits;
                k = bias + fractionBits - biased;
            }
            if (m == 0 || (long)digits >= k)
                return bits; // a multiple of 10^-digits already
            while ((m & 1) == 0)
            {
                m >>= 1;
                k--;
            }
            if (digits >= k)
                return bits;

            // The digits of m * 5^k, most significant first.
            ParseBig n;
            n.L[0] = (uint)m;
            n.L[1] = (uint)(m >> 32);
            n.Length = n.L[1] != 0 ? 2 : 1;
            BigMulPow5(&n, k);
            const int MaxDigits = 800;
            byte* all = stackalloc byte[MaxDigits];
            int count = 0;
            while (n.Length > 0)
            {
                uint chunk = BigDivSmall(&n, 1000000000);
                for (int j = 0; j < 9; j++)
                {
                    all[count++] = (byte)(chunk % 10);
                    chunk /= 10;
                }
            }
            while (count > 0 && all[count - 1] == 0)
                count--;
            for (int i = 0, j = count - 1; i < j; i++, j--)
            {
                byte t = all[i];
                all[i] = all[j];
                all[j] = t;
            }

            // Kept: the first `kept` digits (the integer part of value *
            // 10^digits); the rest are dropped.
            int kept = count - (k - digits);
            int half; // the dropped part against one half: -1, 0 or 1
            bool remainder;
            if (kept < 0)
            {
                half = -1; // below 0.1
                remainder = true;
                kept = 0;
            }
            else
            {
                remainder = false;
                for (int i = kept; i < count; i++)
                    remainder |= all[i] != 0;
                int first = all[kept];
                bool rest = false;
                for (int i = kept + 1; i < count; i++)
                    rest |= all[i] != 0;
                half = first > 5 ? 1 : first < 5 ? -1 : rest ? 1 : 0;
            }
            bool odd = kept > 0 && (all[kept - 1] & 1) != 0;
            bool up = mode switch
            {
                0 => half > 0 || (half == 0 && odd),     // ToEven
                1 => half >= 0,                          // AwayFromZero
                2 => false,                              // ToZero
                3 => negative && remainder,              // ToNegativeInfinity
                _ => !negative && remainder,             // ToPositiveInfinity
            };

            // value = 0.D1D2...Dkept * 10^(kept - digits), plus one unit in the
            // last place if rounding up.
            int scale = kept - digits;
            if (up)
            {
                int i = kept - 1;
                while (i >= 0 && all[i] == 9)
                    all[i--] = 0;
                if (i >= 0)
                    all[i]++;
                else
                {
                    // 999 + 1: a 1 in front.
                    all[0] = 1;
                    for (int j = 1; j <= kept; j++)
                        all[j] = 0;
                    kept++;
                    scale++;
                }
            }
            while (kept > 0 && all[kept - 1] == 0)
                kept--;
            NumberText text = default;
            text.Digits = all;
            text.Capacity = MaxDigits;
            text.Count = kept;
            text.Scale = scale;
            text.Negative = negative;
            if (kept > format.MaxDigits)
            {
                for (int i = format.MaxDigits; i < kept; i++)
                    text.NonZeroTail |= all[i] != 0;
                text.Count = format.MaxDigits;
            }
            return ToFloat(ref text, format);
        }

        // x = x * factor + add.
        private static void BigMulAdd(ParseBig* x, uint factor, uint add)
        {
            ulong carry = add;
            for (int i = 0; i < x->Length; i++)
            {
                ulong product = (ulong)x->L[i] * factor + carry;
                x->L[i] = (uint)product;
                carry = product >> 32;
            }
            if (carry != 0)
                x->L[x->Length++] = (uint)carry;
        }

        private static void BigMulPow5(ParseBig* x, int power)
        {
            while (power >= 13)
            {
                BigMulAdd(x, 1220703125, 0); // 5^13
                power -= 13;
            }
            uint factor = 1;
            while (power-- > 0)
                factor *= 5;
            if (factor != 1)
                BigMulAdd(x, factor, 0);
        }

        private static int BigBitLength(ParseBig* x)
        {
            if (x->Length == 0)
                return 0;
            uint high = x->L[x->Length - 1];
            int bits = 32;
            while ((high >> (bits - 1)) == 0)
                bits--;
            return (x->Length - 1) * 32 + bits;
        }

        private static void BigShiftLeft(ParseBig* x, int shift)
        {
            if (x->Length == 0 || shift == 0)
                return;
            int words = shift / 32;
            int bits = shift % 32;
            int length = x->Length;
            if (bits == 0)
            {
                for (int i = length - 1; i >= 0; i--)
                    x->L[i + words] = x->L[i];
            }
            else
            {
                x->L[length + words] = 0;
                for (int i = length - 1; i >= 0; i--)
                {
                    x->L[i + words + 1] |= x->L[i] >> (32 - bits);
                    x->L[i + words] = x->L[i] << bits;
                }
                length++;
            }
            for (int i = 0; i < words; i++)
                x->L[i] = 0;
            length += words;
            while (length > 0 && x->L[length - 1] == 0)
                length--;
            x->Length = length;
        }

        private static void BigShiftRight1(ParseBig* x)
        {
            int length = x->Length;
            for (int i = 0; i < length; i++)
                x->L[i] = (x->L[i] >> 1) | (i + 1 < length ? x->L[i + 1] << 31 : 0);
            if (length > 0 && x->L[length - 1] == 0)
                x->Length = length - 1;
        }

        private static int BigCompare(ParseBig* a, ParseBig* b)
        {
            if (a->Length != b->Length)
                return a->Length < b->Length ? -1 : 1;
            for (int i = a->Length - 1; i >= 0; i--)
            {
                if (a->L[i] != b->L[i])
                    return a->L[i] < b->L[i] ? -1 : 1;
            }
            return 0;
        }

        // a -= b, for a >= b.
        private static void BigSub(ParseBig* a, ParseBig* b)
        {
            long borrow = 0;
            for (int i = 0; i < a->Length; i++)
            {
                long difference = (long)a->L[i] - (i < b->Length ? b->L[i] : 0) + borrow;
                a->L[i] = (uint)difference;
                borrow = difference >> 32;
            }
            int length = a->Length;
            while (length > 0 && a->L[length - 1] == 0)
                length--;
            a->Length = length;
        }
    }
}
