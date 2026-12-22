using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Runtime;

namespace System.Numerics
{
    public partial interface INumberBase<TSelf> where TSelf : INumberBase<TSelf>
    {
        static abstract TSelf Parse(string s, NumberStyles style, IFormatProvider? provider);
        static abstract TSelf Parse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider? provider);
        static abstract bool TryParse([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, [MaybeNullWhen(false)] out TSelf result);
        static abstract bool TryParse(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, [MaybeNullWhen(false)] out TSelf result);

        static virtual TSelf Parse(ReadOnlySpan<byte> utf8Text, NumberStyles style, IFormatProvider? provider) =>
            Number.ParseUtf8<TSelf>(utf8Text, style, provider, true);
        static virtual bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, [MaybeNullWhen(false)] out TSelf result) =>
            Number.TryParseUtf8(utf8Text, style, provider, true, out result);

        static TSelf IUtf8SpanParsable<TSelf>.Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider) =>
            Number.ParseUtf8<TSelf>(utf8Text, default, provider, false);
        static bool IUtf8SpanParsable<TSelf>.TryParse(ReadOnlySpan<byte> utf8Text,
            IFormatProvider? provider, [MaybeNullWhen(false)] out TSelf result) =>
            Number.TryParseUtf8(utf8Text, default, provider, false, out result);

        // A user-defined type without a prefix parser consumes the whole input.
        static virtual bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, [MaybeNullWhen(false)] out TSelf result, out int charsConsumed)
        {
            if (s != null) return TSelf.TryParsePartial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
            result = default;
            charsConsumed = 0;
            return false;
        }

        static virtual bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, [MaybeNullWhen(false)] out TSelf result, out int charsConsumed)
        {
            bool ok = TSelf.TryParse(s, style, provider, out result);
            charsConsumed = ok ? s.Length : 0;
            return ok;
        }

        static virtual bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, [MaybeNullWhen(false)] out TSelf result, out int bytesConsumed)
        {
            bool ok = TSelf.TryParse(utf8Text, style, provider, out result);
            bytesConsumed = ok ? utf8Text.Length : 0;
            return ok;
        }
    }
}

namespace System
{
    public partial struct Char
    {
        // Like .NET, char reads one code unit even when a numeric style is supplied.
        static char INumberBase<char>.Parse(string s, NumberStyles style, IFormatProvider? provider) =>
            Number.NotNull(s).Length == 1 ? s[0] : throw new FormatException();
        static char INumberBase<char>.Parse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider? provider) =>
            s.Length == 1 ? s[0] : throw new FormatException();
        static bool INumberBase<char>.TryParse([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out char result) => TryParse(s, out result);
        static bool INumberBase<char>.TryParse(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out char result)
        {
            result = s.Length == 1 ? s[0] : default;
            return s.Length == 1;
        }
    }

    internal static unsafe partial class Number
    {
        internal static T ParseUtf8<T>(ReadOnlySpan<byte> utf8, NumberStyles style,
            IFormatProvider? provider, bool styled) where T : INumberBase<T>
        {
            char* heap = utf8.Length > 128 ? (char*)HeldMemory.Alloc(utf8.Length, sizeof(char)) : null;
            Span<char> space = heap == null ? stackalloc char[128] : new Span<char>(heap, utf8.Length);
            ReadOnlySpan<char> s = Utf16(utf8, space, out _, out bool valid);
            try
            {
                if (!valid) throw new FormatException();
                return styled ? T.Parse(s, style, provider) : T.Parse(s, provider);
            }
            finally { HeldMemory.Free(heap); }
        }

        internal static bool TryParseUtf8<T>(ReadOnlySpan<byte> utf8, NumberStyles style,
            IFormatProvider? provider, bool styled, [MaybeNullWhen(false)] out T result) where T : INumberBase<T>
        {
            char* heap = utf8.Length > 128 ? (char*)HeldMemory.Alloc(utf8.Length, sizeof(char)) : null;
            Span<char> space = heap == null ? stackalloc char[128] : new Span<char>(heap, utf8.Length);
            ReadOnlySpan<char> s = Utf16(utf8, space, out _, out bool valid);
            try
            {
                if (!valid) { result = default; return false; }
                return styled ? T.TryParse(s, style, provider, out result) : T.TryParse(s, provider, out result);
            }
            finally { HeldMemory.Free(heap); }
        }
    }
}
