using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace System
{
    public partial struct SByte
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out sbyte result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out sbyte result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out sbyte result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct Byte
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out byte result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out byte result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out byte result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct Int16
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out short result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out short result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out short result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct UInt16
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out ushort result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out ushort result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out ushort result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct Int32
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out int result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out int result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out int result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct UInt32
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out uint result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out uint result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out uint result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct Int64
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out long result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out long result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out long result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct UInt64
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out ulong result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out ulong result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out ulong result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct Int128
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out Int128 result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out Int128 result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out Int128 result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct UInt128
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out UInt128 result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out UInt128 result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out UInt128 result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct IntPtr
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out nint result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out nint result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out nint result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct UIntPtr
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out nuint result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out nuint result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out nuint result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct Single
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out float result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out float result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out float result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct Double
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out double result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out double result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out double result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct Decimal
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out decimal result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out decimal result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out decimal result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

    public partial struct Half
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out Half result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out Half result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out Half result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }

}

namespace System.Numerics
{
    public partial struct BigInteger
    {
        public static bool TryParsePartial([NotNullWhen(true)] string? s, NumberStyles style,
            IFormatProvider? provider, out BigInteger result, out int charsConsumed) =>
            Number.Partial(Number.AsSpan(s), style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<char> s, NumberStyles style,
            IFormatProvider? provider, out BigInteger result, out int charsConsumed) =>
            Number.Partial(s, style, provider, out result, out charsConsumed);
        public static bool TryParsePartial(ReadOnlySpan<byte> utf8Text, NumberStyles style,
            IFormatProvider? provider, out BigInteger result, out int bytesConsumed) =>
            Number.Partial(utf8Text, style, provider, out result, out bytesConsumed);
    }
}
