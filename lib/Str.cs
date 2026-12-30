// String support for zero mode.
//
// The core library's string (zerocore/System/String*.cs) has .NET's members
// that search and compare (IndexOf, StartsWith, Contains, Compare, ...),
// Substring, Concat and casing; $"..." with non-string holes is missing.
// This file adds, without a garbage collector:
//
// - System.MemoryExtensions: read-only operations on ReadOnlySpan<char>
//   (SequenceEqual, StartsWith, IndexOf, Trim, Split, ...), with the same
//   names as .NET. Defining AsSpan(string) also switches on C# 14's implicit
//   string -> ReadOnlySpan<char> conversion, so strings can be passed to any
//   span parameter. None of these allocate.
// - Str: parsing, ordinal comparison, and new strings built in an Arena
//   (Str.Format(arena, $"..."), Str.Concat). Arena strings are ordinary
//   strings, freed in bulk when their arena is reset.
// - $"..." works through custom interpolated string handlers:
//   Console.WriteLine($"...") writes straight to stdout,
//   StrBuilder.Append($"...") into the arena.
//
// a + b mallocs a string that is never freed; in a loop, prefer Str.Concat or
// Str.Format, which use the arena. Instead of s.Substring(i, n) use
// s.AsSpan(i, n). A null string acts as an empty one everywhere here.

#nullable enable annotations
using System;
using System.Globalization;
using System.Runtime.CompilerServices;

// Real .NET (dotnet/ZeroCompat) has all of this block already.
#if !ZERO_DOTNET
namespace System.Runtime.CompilerServices
{
    // The compiler finds these by name; the core library doesn't define them.
    public sealed class InterpolatedStringHandlerAttribute : Attribute
    {
    }

    public sealed class InterpolatedStringHandlerArgumentAttribute : Attribute
    {
        public InterpolatedStringHandlerArgumentAttribute(string argument) => Argument = argument;
        public string Argument { get; }
    }
}

namespace System
{
    public static partial class MemoryExtensions
    {
        // ---- string -> span ----------------------------------------------

        /// <summary>The string's characters, without copying. Null gives an empty span.</summary>
        public static ReadOnlySpan<char> AsSpan(this string? text)
        {
            if (text is null)
                return default;
            unsafe
            {
                // SAFETY: zero mode has no GC, so a string never moves and the
                // pointer outlives the fixed block. An arena string is valid until
                // its arena is reset, like any other arena memory.
                fixed (char* p = text)
                    return new ReadOnlySpan<char>(p, text.Length);
            }
        }

        public static ReadOnlySpan<char> AsSpan(this string? text, int start)
        {
            ReadOnlySpan<char> s = text.AsSpan();
            if ((uint)start > (uint)s.Length)
                Environment.FailFast("AsSpan: start out of range");
            return s.Slice(start);
        }

        public static ReadOnlySpan<char> AsSpan(this string? text, int start, int length)
        {
            ReadOnlySpan<char> s = text.AsSpan();
            if ((uint)start > (uint)s.Length || (uint)length > (uint)(s.Length - start))
                Environment.FailFast("AsSpan: range out of range");
            return s.Slice(start, length);
        }

        // ---- array -> span -----------------------------------------------

        /// <summary>Copies the array into destination. A null source is empty.</summary>
        public static void CopyTo<T>(this T[]? source, Span<T> destination)
        {
            if (source != null && source.Length > destination.Length)
                throw new ArgumentException("Destination is too short.", nameof(destination));
            new ReadOnlySpan<T>(source).CopyTo(destination);
        }

        /// <summary>The array's elements, without copying. Null gives an empty span.</summary>
        public static Span<T> AsSpan<T>(this T[]? array) => new Span<T>(array);

        /// <summary>The elements from start on. A start past the end stops the program.</summary>
        public static Span<T> AsSpan<T>(this T[]? array, int start)
            => new Span<T>(array, start, (array?.Length ?? 0) - start);

        /// <summary>length elements from start. A range outside the array stops the program.</summary>
        public static Span<T> AsSpan<T>(this T[]? array, int start, int length) => new Span<T>(array, start, length);

        /// <summary>The elements in a range: array.AsSpan(1..^1).</summary>
        public static Span<T> AsSpan<T>(this T[]? array, Range range)
        {
            (int start, int length) = range.GetOffsetAndLength(array?.Length ?? 0);
            return new Span<T>(array, start, length);
        }

        // ---- array, string -> memory ----------------------------------------

        /// <summary>The array as Memory, which (unlike a span) an async method can keep.</summary>
        public static Memory<T> AsMemory<T>(this T[]? array) => new Memory<T>(array);

        public static Memory<T> AsMemory<T>(this T[]? array, int start)
            => new Memory<T>(array, start, (array?.Length ?? 0) - start);

        public static Memory<T> AsMemory<T>(this T[]? array, int start, int length) => new Memory<T>(array, start, length);

        /// <summary>The string's characters as ReadOnlyMemory, without copying.</summary>
        public static ReadOnlyMemory<char> AsMemory(this string? text)
            => text == null ? default : new ReadOnlyMemory<char>(null, 0, text.Length, text);

        // ---- comparison ---------------------------------------------------

        /// <summary>Ordinal equality: the replacement for a == b.</summary>
        public static bool SequenceEqual(this ReadOnlySpan<char> span, ReadOnlySpan<char> other)
        {
            if (span.Length != other.Length)
                return false;
            for (int i = 0; i < span.Length; i++)
                if (span[i] != other[i])
                    return false;
            return true;
        }

        public static bool StartsWith(this ReadOnlySpan<char> span, ReadOnlySpan<char> value)
            => value.Length <= span.Length && span.Slice(0, value.Length).SequenceEqual(value);

        // Bytes, for UTF-8 text (lib/Json*.cs).
        public static bool SequenceEqual(this ReadOnlySpan<byte> span, ReadOnlySpan<byte> other)
        {
            if (span.Length != other.Length)
                return false;
            for (int i = 0; i < span.Length; i++)
                if (span[i] != other[i])
                    return false;
            return true;
        }

        /// <summary>Whether the two hold equal items, in the same order, by T's own equality (as .NET's).</summary>
        public static bool SequenceEqual<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> other) where T : IEquatable<T>?
        {
            if (span.Length != other.Length)
                return false;
            for (int i = 0; i < span.Length; i++)
            {
                T item = span[i];
                if (item == null ? other[i] != null : !item.Equals(other[i]))
                    return false;
            }
            return true;
        }

        /// <summary>The same for a Span (as .NET has it: a generic method's T isn't inferred through the conversion to ReadOnlySpan).</summary>
        public static bool SequenceEqual<T>(this Span<T> span, ReadOnlySpan<T> other) where T : IEquatable<T>?
            => ((ReadOnlySpan<T>)span).SequenceEqual(other);

        public static bool StartsWith(this ReadOnlySpan<byte> span, ReadOnlySpan<byte> value)
            => value.Length <= span.Length && span.Slice(0, value.Length).SequenceEqual(value);

        public static int IndexOf(this ReadOnlySpan<byte> span, byte value)
        {
            for (int i = 0; i < span.Length; i++)
                if (span[i] == value)
                    return i;
            return -1;
        }

        public static bool EndsWith(this ReadOnlySpan<char> span, ReadOnlySpan<char> value)
            => value.Length <= span.Length && span.Slice(span.Length - value.Length).SequenceEqual(value);

        // ---- search -------------------------------------------------------

        public static int IndexOf(this ReadOnlySpan<char> span, char value)
        {
            for (int i = 0; i < span.Length; i++)
                if (span[i] == value)
                    return i;
            return -1;
        }

        /// <summary>First index of <paramref name="value"/>, or -1. An empty value is found at 0.</summary>
        public static int IndexOf(this ReadOnlySpan<char> span, ReadOnlySpan<char> value)
        {
            for (int i = 0; i <= span.Length - value.Length; i++)
                if (span.Slice(i, value.Length).SequenceEqual(value))
                    return i;
            return -1;
        }

        public static int LastIndexOf(this ReadOnlySpan<char> span, char value)
        {
            for (int i = span.Length - 1; i >= 0; i--)
                if (span[i] == value)
                    return i;
            return -1;
        }

        public static bool Contains(this ReadOnlySpan<char> span, char value) => span.IndexOf(value) >= 0;

        public static bool Contains(this ReadOnlySpan<char> span, ReadOnlySpan<char> value) => span.IndexOf(value) >= 0;

        // ---- comparing with a StringComparison, and casing ------------------
        //
        // As .NET's: the culture comparisons are the invariant culture's, which
        // here is ordinal; ignoring case compares upper cases. The casing
        // methods write into destination and return how many chars they wrote,
        // or -1 if it is too short; nothing is allocated.

        static CompareOptions Options(StringComparison comparisonType) => comparisonType switch
        {
            StringComparison.CurrentCulture or StringComparison.InvariantCulture => CompareOptions.None,
            StringComparison.CurrentCultureIgnoreCase or StringComparison.InvariantCultureIgnoreCase => CompareOptions.IgnoreCase,
            StringComparison.Ordinal => CompareOptions.Ordinal,
            StringComparison.OrdinalIgnoreCase => CompareOptions.OrdinalIgnoreCase,
            _ => throw new ArgumentException("The string comparison type passed in is currently not supported.", "comparisonType"),
        };

        static CompareInfo Invariant => CultureInfo.InvariantCulture.CompareInfo;

        public static bool Equals(this ReadOnlySpan<char> span, ReadOnlySpan<char> other, StringComparison comparisonType)
        {
            CompareOptions options = Options(comparisonType);
            return span.Length == other.Length && Invariant.Compare(span, other, options) == 0;
        }

        public static int CompareTo(this ReadOnlySpan<char> span, ReadOnlySpan<char> other, StringComparison comparisonType)
            => Invariant.Compare(span, other, Options(comparisonType));

        public static bool StartsWith(this ReadOnlySpan<char> span, ReadOnlySpan<char> value, StringComparison comparisonType)
            => Invariant.IsPrefix(span, value, Options(comparisonType));

        public static bool EndsWith(this ReadOnlySpan<char> span, ReadOnlySpan<char> value, StringComparison comparisonType)
            => Invariant.IsSuffix(span, value, Options(comparisonType));

        public static int IndexOf(this ReadOnlySpan<char> span, ReadOnlySpan<char> value, StringComparison comparisonType)
            => Invariant.IndexOf(span, value, Options(comparisonType));

        public static int LastIndexOf(this ReadOnlySpan<char> span, ReadOnlySpan<char> value, StringComparison comparisonType)
            => Invariant.LastIndexOf(span, value, Options(comparisonType));

        public static bool Contains(this ReadOnlySpan<char> span, ReadOnlySpan<char> value, StringComparison comparisonType)
            => span.IndexOf(value, comparisonType) >= 0;

        public static int ToUpperInvariant(this ReadOnlySpan<char> source, Span<char> destination) => ChangeCase(source, destination, true);
        public static int ToLowerInvariant(this ReadOnlySpan<char> source, Span<char> destination) => ChangeCase(source, destination, false);
        public static int ToUpper(this ReadOnlySpan<char> source, Span<char> destination, CultureInfo culture)
            => ChangeCase(source, destination, true, (culture ?? CultureInfo.CurrentCulture).TextInfo);
        public static int ToLower(this ReadOnlySpan<char> source, Span<char> destination, CultureInfo culture)
            => ChangeCase(source, destination, false, (culture ?? CultureInfo.CurrentCulture).TextInfo);

        // A culture's casing differs from the invariant one only in the BMP
        // (Turkish i, İ and ı), so its TextInfo cases those chars.
        static int ChangeCase(ReadOnlySpan<char> source, Span<char> destination, bool upper, TextInfo? text = null)
        {
            unsafe
            {
                // SAFETY: only the addresses are compared, to refuse buffers
                // that overlap, as .NET does.
                fixed (char* s = source)
                fixed (char* d = destination)
                {
                    if (source.Length > 0 && destination.Length > 0 && s < d + destination.Length && d < s + source.Length)
                        throw new InvalidOperationException("This operation is invalid on overlapping buffers.");
                }
            }
            if (destination.Length < source.Length)
                return -1;
            int i = 0;
            while (i < source.Length)
            {
                if (System.Text.Rune.DecodeFromUtf16(source.Slice(i), out System.Text.Rune rune, out int used) != System.Buffers.OperationStatus.Done)
                {
                    destination[i] = source[i]; // a lone surrogate stays as it is
                    i++;
                    continue;
                }
                if (text != null && rune.IsBmp)
                {
                    destination[i] = upper ? text.ToUpper(source[i]) : text.ToLower(source[i]);
                    i++;
                    continue;
                }
                rune = upper ? System.Text.Rune.ToUpperInvariant(rune) : System.Text.Rune.ToLowerInvariant(rune);
                i += rune.EncodeToUtf16(destination.Slice(i));
            }
            return source.Length;
        }

        // ---- trimming (returns a slice, never copies) -----------------------

        public static ReadOnlySpan<char> Trim(this ReadOnlySpan<char> span) => span.TrimStart().TrimEnd();

        public static ReadOnlySpan<char> TrimStart(this ReadOnlySpan<char> span)
        {
            int i = 0;
            while (i < span.Length && Str.IsWhiteSpace(span[i]))
                i++;
            return span.Slice(i);
        }

        public static ReadOnlySpan<char> TrimEnd(this ReadOnlySpan<char> span)
        {
            int end = span.Length;
            while (end > 0 && Str.IsWhiteSpace(span[end - 1]))
                end--;
            return span.Slice(0, end);
        }

        // ---- splitting ------------------------------------------------------
        //
        // As .NET 9's: each part's Range in the source, without allocating:
        // foreach (Range r in text.AsSpan().Split(',')) uses text.AsSpan()[r].
        // "a,,b" gives three ranges and an empty source one empty range.

        public static SpanSplitEnumerator<T> Split<T>(this ReadOnlySpan<T> source, T separator) where T : IEquatable<T>?
            => new SpanSplitEnumerator<T>(source, separator);

        /// <summary>Splits on the sequence <paramref name="separator"/>; an empty one gives the whole source.</summary>
        public static SpanSplitEnumerator<T> Split<T>(this ReadOnlySpan<T> source, ReadOnlySpan<T> separator) where T : IEquatable<T>?
            => new SpanSplitEnumerator<T>(source, separator, single: true);

        /// <summary>Splits on any of <paramref name="separators"/>; for chars, none means whitespace.</summary>
        public static SpanSplitEnumerator<T> SplitAny<T>(this ReadOnlySpan<T> source, [System.Diagnostics.CodeAnalysis.UnscopedRef] params ReadOnlySpan<T> separators) where T : IEquatable<T>?
            => new SpanSplitEnumerator<T>(source, separators, single: false);

        /// <summary>The ranges of a span's parts, for foreach (Split and SplitAny), as .NET's.</summary>
        public ref struct SpanSplitEnumerator<T> where T : IEquatable<T>?
        {
            readonly ReadOnlySpan<T> _source;
            readonly T? _separator;
            readonly ReadOnlySpan<T> _separators;
            // The search for the next separator, chosen by the constructor (null
            // once the last part is out). A pointer, not a switch on a mode: a
            // program has only the searches its splits use, as on a C64 every
            // unused one costs hundreds of bytes.
            delegate*<ReadOnlySpan<T>, T, ReadOnlySpan<T>, out int, int> _find;
            int _startCurrent, _endCurrent, _startNext;

            internal SpanSplitEnumerator(ReadOnlySpan<T> source, T separator)
            {
                _source = source;
                _separator = separator;
                _separators = default;
                unsafe { _find = &FindOne; } // SAFETY: a static method's own address
                _startCurrent = _endCurrent = _startNext = 0;
            }

            internal SpanSplitEnumerator(ReadOnlySpan<T> source, ReadOnlySpan<T> separators, bool single)
            {
                _source = source;
                _separator = default;
                _separators = separators;
                unsafe
                {
                    // SAFETY: static methods' own addresses, of this exact signature.
                    if (single)
                        _find = separators.IsEmpty ? &FindNone : &FindSequence;
                    else
                        _find = separators.IsEmpty && typeof(T) == typeof(char) ? &FindWhiteSpace : &FindAny;
                }
                _startCurrent = _endCurrent = _startNext = 0;
            }

            public SpanSplitEnumerator<T> GetEnumerator() => this;

            public readonly ReadOnlySpan<T> Source => _source;

            public Range Current => new Range(_startCurrent, _endCurrent);

            public bool MoveNext()
            {
                if (_find == null)
                    return false;
                int found, length;
                unsafe { found = _find(_source.Slice(_startNext), _separator!, _separators, out length); } // SAFETY: _find is one of the Find methods below
                _startCurrent = _startNext;
                if (found >= 0)
                {
                    _endCurrent = _startCurrent + found;
                    _startNext = _endCurrent + length;
                }
                else
                {
                    _startNext = _endCurrent = _source.Length;
                    _find = null;
                }
                return true;
            }

            static int FindOne(ReadOnlySpan<T> rest, T separator, ReadOnlySpan<T> separators, out int length)
            {
                length = 1;
                for (int i = 0; i < rest.Length; i++)
                    if (Same(separator, rest[i]))
                        return i;
                return -1;
            }

            static int FindAny(ReadOnlySpan<T> rest, T separator, ReadOnlySpan<T> separators, out int length)
            {
                length = 1;
                return rest.IndexOfAny(separators);
            }

            static int FindSequence(ReadOnlySpan<T> rest, T separator, ReadOnlySpan<T> separators, out int length)
            {
                length = separators.Length;
                for (int i = 0; i <= rest.Length - length; i++)
                    if (rest.Slice(i, length).SequenceEqual(separators))
                        return i;
                return -1;
            }

            static int FindNone(ReadOnlySpan<T> rest, T separator, ReadOnlySpan<T> separators, out int length)
            {
                length = 1;
                return -1;
            }

            // Only for T == char (SplitAny with no separators).
            static int FindWhiteSpace(ReadOnlySpan<T> rest, T separator, ReadOnlySpan<T> separators, out int length)
            {
                length = 1;
                for (int i = 0; i < rest.Length; i++)
                {
                    char c;
                    unsafe { c = Unsafe.As<T, char>(ref Unsafe.AsRef(in rest[i])); } // SAFETY: only chosen when T is char
                    if (char.IsWhiteSpace(c))
                        return i;
                }
                return -1;
            }
        }

        // ---- the same operations on a string receiver ----------------------
        // C# converts string to ReadOnlySpan<char> for arguments, not for the
        // receiver of an extension method, so "abc".StartsWith(span) needs
        // these. With a string or char argument, string's own members answer.

        public static bool SequenceEqual(this string? text, ReadOnlySpan<char> other) => text.AsSpan().SequenceEqual(other);
        public static bool StartsWith(this string text, ReadOnlySpan<char> value) => text.AsSpan().StartsWith(value);
        public static bool EndsWith(this string text, ReadOnlySpan<char> value) => text.AsSpan().EndsWith(value);
        public static int IndexOf(this string text, ReadOnlySpan<char> value) => text.AsSpan().IndexOf(value);
        public static bool Contains(this string text, ReadOnlySpan<char> value) => text.AsSpan().Contains(value);
    }
}
#endif

public static class Str
{
    /// <summary>Same set as .NET's char.IsWhiteSpace.</summary>
    public static bool IsWhiteSpace(char c)
        => c == ' ' || (c >= 0x09 && c <= 0x0D) || c == 0x85 || c == 0xA0 || c == 0x1680
        || (c >= 0x2000 && c <= 0x200A) || c == 0x2028 || c == 0x2029 || c == 0x202F
        || c == 0x205F || c == 0x3000;

    /// <summary>Ordinal comparison: negative, zero or positive, like string.CompareOrdinal.</summary>
    public static int Compare(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        int n = a.Length < b.Length ? a.Length : b.Length;
        for (int i = 0; i < n; i++)
            if (a[i] != b[i])
                return a[i] - b[i];
        return a.Length - b.Length;
    }

    // ---- parsing ---------------------------------------------------------
    // Invariant-culture number parsing. Stricter than .NET's defaults: no
    // surrounding whitespace (Trim() first) and no thousands separators. Each
    // returns false on malformed input or overflow, and sets value to 0.

    /// <summary>An optional sign followed by decimal digits.</summary>
    public static bool TryParse(ReadOnlySpan<char> s, out long value)
    {
        value = 0;
        bool negative = s.Length > 0 && s[0] == '-';
        int start = s.Length > 0 && (s[0] == '-' || s[0] == '+') ? 1 : 0;
        if (!TryParseDigits(s.Slice(start), negative ? 9223372036854775808UL : 9223372036854775807UL, out ulong magnitude))
            return false;
        value = negative ? (long)(0 - magnitude) : (long)magnitude;
        return true;
    }

    public static bool TryParse(ReadOnlySpan<char> s, out int value)
    {
        value = 0;
        if (!TryParse(s, out long wide) || wide < -2147483648L || wide > 2147483647L)
            return false;
        value = (int)wide;
        return true;
    }

    /// <summary>An optional '+' followed by decimal digits.</summary>
    public static bool TryParse(ReadOnlySpan<char> s, out ulong value)
    {
        int start = s.Length > 0 && s[0] == '+' ? 1 : 0;
        return TryParseDigits(s.Slice(start), 18446744073709551615UL, out value);
    }

    /// <summary>Hex digits (either case) with an optional 0x prefix, up to 64 bits.</summary>
    public static bool TryParseHex(ReadOnlySpan<char> s, out ulong value)
    {
        value = 0;
        if (s.Length >= 2 && s[0] == '0' && (s[1] == 'x' || s[1] == 'X'))
            s = s.Slice(2);
        if (s.Length == 0)
            return false;

        ulong result = 0;
        int significant = 0;
        for (int i = 0; i < s.Length; i++)
        {
            int digit = HexDigit(s[i]);
            if (digit < 0)
                return false;
            if (result != 0 || digit != 0)
                significant++;
            if (significant > 16)
                return false;
            result = (result << 4) | (uint)digit;
        }
        value = result;
        return true;
    }

    /// <summary>
    /// [sign] digits [. digits] [e|E [sign] digits], or NaN / Infinity / -Infinity (what
    /// Fmt prints; case-insensitive, "inf" too). ".5" and "5." are accepted, like .NET.
    /// Too large gives +-Infinity and too small gives 0, also like .NET.
    /// Correctly rounded: this is double.TryParse with the sign, the point and the
    /// exponent allowed, and nothing around the number.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<char> s, out double value)
    {
        value = 0;
        if (s.Length == 0 || IsWhiteSpace(s[0]) || IsWhiteSpace(s[s.Length - 1]) || s[s.Length - 1] == '\0')
            return false;
        bool negative = s[0] == '-';
        if (EqualsIgnoreCase(s[0] == '-' || s[0] == '+' ? s.Slice(1) : s, "inf"))
        {
            value = negative ? double.NegativeInfinity : double.PositiveInfinity;
            return true;
        }
        return double.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            null, out value);
    }

    static bool TryParseDigits(ReadOnlySpan<char> digits, ulong limit, out ulong value)
    {
        value = 0;
        if (digits.Length == 0)
            return false;

        ulong result = 0;
        for (int i = 0; i < digits.Length; i++)
        {
            uint digit = (uint)(digits[i] - '0');
            if (digit > 9 || result > (limit - digit) / 10)
                return false;
            result = result * 10 + digit;
        }
        value = result;
        return true;
    }

    static int HexDigit(char c)
    {
        if (c >= '0' && c <= '9') return c - '0';
        if (c >= 'a' && c <= 'f') return c - 'a' + 10;
        if (c >= 'A' && c <= 'F') return c - 'A' + 10;
        return -1;
    }

    static bool EqualsIgnoreCase(ReadOnlySpan<char> text, ReadOnlySpan<char> lowercase)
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

    // ---- arena strings ---------------------------------------------------

    /// <summary>
    /// $"..." into a new string in <paramref name="arena"/>. Returns null if the
    /// arena isn't created or is out of memory.
    /// </summary>
    /// <safety>The string is freed with the rest of the arena (Restore, Reset, Destroy).</safety>
    public static string? Format(Arena arena, [InterpolatedStringHandlerArgument("arena")] ref StrBuilder.InterpolatedHandler handler)
        => handler.TakeString();

    /// <summary>Copies <paramref name="text"/> into a new string in <paramref name="arena"/>, or returns null.</summary>
    public static string? ToArenaString(Arena arena, ReadOnlySpan<char> text) => Concat(arena, text, default);

    public static string? Concat(Arena arena, ReadOnlySpan<char> a, ReadOnlySpan<char> b) => Concat(arena, a, b, default);

    /// <summary>The replacement for a + b + c. Returns null if the arena is out of memory.</summary>
    public static string? Concat(Arena arena, ReadOnlySpan<char> a, ReadOnlySpan<char> b, ReadOnlySpan<char> c)
#if ZERO_DOTNET
        => HandOut(arena, InArena(arena, a, b, c));

    static string? InArena(Arena arena, ReadOnlySpan<char> a, ReadOnlySpan<char> b, ReadOnlySpan<char> c)
#endif
    {
        long length = (long)a.Length + b.Length + c.Length;
        if (length > StrBounds.MaxLength)
            return null;

        byte* obj = AllocStringObject(arena, (int)length);
        if (obj == null)
            return null;

        Span<char> chars;
        unsafe { chars = new Span<char>(obj + RuntimeHelpers.OffsetToStringData, (int)length); } // SAFETY: AllocStringObject made room for length chars.
        a.CopyTo(chars);
        b.CopyTo(chars.Slice(a.Length));
        c.CopyTo(chars.Slice(a.Length + b.Length));
        unsafe { return MakeString(obj, (int)length); } // SAFETY: obj has room for length chars.
    }

    /// <summary>
    /// ToArenaString for a string that stays in the arena's own memory, where
    /// .NET's collector doesn't look (a StrDict's keys, a Regex's names). Pass
    /// it through HandOut before a caller gets it.
    /// </summary>
    internal static string? InArena(Arena arena, ReadOnlySpan<char> text)
#if ZERO_DOTNET
        => InArena(arena, text, default, default);
#else
        => ToArenaString(arena, text);
#endif

    /// <summary>
    /// A string from <paramref name="arena"/>'s memory, for the caller to keep.
    /// </summary>
    /// <remarks>
    /// Natively that is the string itself: the SDK checks what leaves a
    /// temporary round, and copies results and exceptions out of it. Nothing
    /// does on .NET, where an exception can take a string along in a message,
    /// its Data or a field of its own. There the collector gets a copy of any
    /// string whose arena an open round will rewind.
    /// </remarks>
    internal static string? HandOut(Arena arena, string? text)
#if ZERO_DOTNET
        => text != null && arena.InTemporary ? new string(text.AsSpan()) : text;
#else
        => text;
#endif

    // A zero-mode string object is [MethodTable*][int length][chars...]: the core
    // library allocates objects with plain calloc, no header in front, and the layout is
    // fixed by the compiler (RuntimeHelpers.OffsetToStringData). So a string
    // laid out in arena memory is a real string.

    static nint s_stringMethodTable;

    /// <summary>Room for a string object of <paramref name="length"/> chars plus a terminator, or null.</summary>
    internal static byte* AllocStringObject(Arena arena, int length)
#if ZERO_DOTNET
    {
        // Real .NET's objects have a word in front of them (lock and
        // RuntimeHelpers.GetHashCode use it): room for it, zeroed, so that a
        // string in arena memory is a well-formed object there too. The GC
        // leaves it alone, as it does .NET's own objects outside its heap.
        byte* memory = (byte*)arena.Alloc(StrBounds.ObjectSize(length) + (nuint)sizeof(nint), (nuint)sizeof(nint), zero: false);
        if (memory == null)
            return null;
        unsafe { *(nint*)memory = 0; } // SAFETY: the first word of what Alloc gave
        return memory + sizeof(nint);
    }
#else
        => (byte*)arena.Alloc(StrBounds.ObjectSize(length), (nuint)sizeof(nint), zero: false);
#endif

    /// <summary>Writes the object header and terminator around chars already in place.</summary>
    /// <safety>obj must come from AllocStringObject with capacity for at least length chars.</safety>
    internal static unsafe string MakeString(byte* obj, int length)
    {
        if (s_stringMethodTable == 0)
        {
            unsafe
            {
                // SAFETY: a literal is a real string object; its method table pointer
                // sits OffsetToStringData bytes before its first char.
                fixed (char* p = "x")
                    s_stringMethodTable = *(nint*)((byte*)p - RuntimeHelpers.OffsetToStringData);
            }
        }

        unsafe
        {
            // SAFETY: the caller guarantees obj has room for the header, length chars
            // and a terminator; with them written, obj is a string object.
            *(nint*)obj = s_stringMethodTable;
            *(int*)(obj + sizeof(nint)) = length;
            ((char*)(obj + RuntimeHelpers.OffsetToStringData))[length] = '\0';
            nint address = (nint)obj;
            return Unsafe.As<nint, string>(ref address);
        }
    }
}

/// <summary>
/// Number formatting shared by Out and StrBuilder, into a caller's buffer.
/// An integer without a format takes the small path here (Int, UInt), which
/// prints what .NET prints in fewer bytes of code than the general one, so a
/// program that only prints whole numbers stays small on a C64. Everything
/// else, {x:X4} and every double, goes through the value's TryFormat: .NET's
/// format strings, from zerocore (System/Number.Formatting.cs).
/// </summary>
static class Fmt
{
    /// <summary>Enough for any value without a format, and most with one.</summary>
    public const int MaxChars = 64;

    public static int UInt(ulong value, Span<char> dest)
    {
        Span<char> digits = stackalloc char[20];
        int n = 0;
        do
        {
            digits[n++] = (char)('0' + (int)(value % 10));
            value /= 10;
        } while (value != 0);

        for (int i = 0; i < n; i++)
            dest[i] = digits[n - 1 - i];
        return n;
    }

    public static int Int(long value, Span<char> dest)
    {
        if (value >= 0)
            return UInt((ulong)value, dest);
        // Negate as ulong so long.MinValue works too.
        dest[0] = '-';
        return 1 + UInt(0 - (ulong)value, dest.Slice(1));
    }

    /// <summary>
    /// value.TryFormat with the format ("X4", "F2", ... or null), or -1 if the
    /// text needs more than dest. A format .NET doesn't know, such as a
    /// custom "0.00", throws FormatException. A null has no text.
    /// </summary>
    public static int Format<T>(T value, string? format, Span<char> dest) where T : ISpanFormattable?
        => value is null ? 0 : value.TryFormat(dest, out int written, format.AsSpan(), null) ? written : -1;

    /// <summary>
    /// Whether Long is for this type: its texts are often longer than MaxChars,
    /// and its TryFormat writes straight into the buffer. JsonNode, XElement
    /// and others make the whole text first, so each try would leave a copy.
    /// Numbers get that long only with a format such as F100, and Long would
    /// cost every program that formats one 1 KB on the Uno R4.
    /// </summary>
    // Ask RuntimeHelpers.IsReferenceOrContainsReferences<T>() first, in the
    // caller's own condition. Then the compiler leaves Long out of programs
    // that only format numbers. typeof(T) == typeof(Uri) would make an object.
    internal static bool WritesLong<T>(T value) => value is Uri or System.Numerics.BigInteger;

    /// <summary>
    /// The text of a value that Format found too long for MaxChars. The caller
    /// frees the memory it is in.
    /// </summary>
    internal static ReadOnlySpan<char> Long<T>(T value, string? format, scoped ref HeldRoom memory) where T : ISpanFormattable?
    {
        for (int size = 4 * MaxChars; ; size = checked(size * 2))
        {
            Span<char> room = memory.Chars(size);
            int length = Format(value, format, room);
            if (length >= 0)
                return room.Slice(0, length);
        }
    }

    public static ReadOnlySpan<char> Bool(bool value) => value ? "True" : "False";
}
