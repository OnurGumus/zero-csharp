using System.Globalization;
using System.Numerics;

namespace System;

public readonly partial struct Int128 : IBinaryInteger<Int128>, ISignedNumber<Int128>,
    IMinMaxValue<Int128>, IBuiltInNumber<Int128>
{
    public static Int128 Zero => default;
    static int INumberBase<Int128>.Radix => 2;
    static Int128 IAdditiveIdentity<Int128, Int128>.AdditiveIdentity => Zero;
    static Int128 IMultiplicativeIdentity<Int128, Int128>.MultiplicativeIdentity => One;
    public static bool IsZero(Int128 value) => value == Zero;
    public static bool IsInteger(Int128 value) => true;
    public static bool IsEvenInteger(Int128 value) => (value.Bits.Lower & 1) == 0;
    public static bool IsOddInteger(Int128 value) => !IsEvenInteger(value);
    public static bool IsPow2(Int128 value) => value > Zero && (value & (value - One)) == Zero;
    public static Int128 Log10(Int128 value)
    {
        if (IsNegative(value)) throw new ArgumentOutOfRangeException(nameof(value));
        Int128 count = Zero;
        while (value >= 10) { value /= 10; count++; }
        return count;
    }
    public static Int128 Max(Int128 x, Int128 y) => x > y ? x : y;
    public static Int128 Min(Int128 x, Int128 y) => x < y ? x : y;
    public static Int128 Clamp(Int128 value, Int128 min, Int128 max) =>
        min > max ? throw new ArgumentException() : Max(min, Min(max, value));
    public int CompareTo(object? value) => value is null ? 1 : value is Int128 n ?
        CompareTo(n) : throw new ArgumentException("Object must be of type Int128.", nameof(value));
    public bool Equals(Int128 other) => this == other;
    public override bool Equals(object? obj) => obj is Int128 value && this == value;
    public static bool operator !=(Int128 x, Int128 y) => !(x == y);
    public static bool operator <(Int128 x, Int128 y) => x.CompareTo(y) < 0;
    public static bool operator >(Int128 x, Int128 y) => y < x;
    public static bool operator <=(Int128 x, Int128 y) => !(y < x);
    public static bool operator >=(Int128 x, Int128 y) => !(x < y);
    public static Int128 operator +(Int128 value) => value;
    public static Int128 operator -(Int128 value) => Zero - value;
    public static Int128 operator checked -(Int128 value) => checked(Zero - value);
    public static Int128 operator ++(Int128 value) => value + One;
    public static Int128 operator checked ++(Int128 value) => checked(value + One);
    public static Int128 operator --(Int128 value) => value - One;
    public static Int128 operator checked --(Int128 value) => checked(value - One);
    public static Int128 operator /(Int128 left, Int128 right) => DivRem(left, right).Quotient;
    public static Int128 operator %(Int128 left, Int128 right) => DivRem(left, right).Remainder;
    public static Int128 RotateLeft(Int128 value, int rotateAmount) =>
        (value << rotateAmount) | (value >>> -rotateAmount);
    public static Int128 RotateRight(Int128 value, int rotateAmount) => RotateLeft(value, -rotateAmount);
    public int GetByteCount() => 16;
    public bool TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        Bits.Write(destination, true, out bytesWritten);
    public static bool TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out Int128 value)
    {
        bool ok = UInt128.Read(source, isUnsigned, true, true, out var bits);
        value = new(bits);
        return ok;
    }
    public bool TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        Bits.Write(destination, false, out bytesWritten);
    public static bool TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out Int128 value)
    {
        bool ok = UInt128.Read(source, isUnsigned, false, true, out var bits);
        value = new(bits);
        return ok;
    }

    public static Int128 CreateChecked<T>(T value) where T : INumberBase<T> =>
        !T.IsBuiltIn ? INumberBase<Int128>.FromChecked(value) :
        new Int128(NumberConversion.Wide(value, true, Conversion.Checked));
    public static Int128 CreateSaturating<T>(T value) where T : INumberBase<T> =>
        !T.IsBuiltIn ? INumberBase<Int128>.FromSaturating(value) :
        new Int128(NumberConversion.Wide(value, true, Conversion.Saturating));
    public static Int128 CreateTruncating<T>(T value) where T : INumberBase<T> =>
        !T.IsBuiltIn ? INumberBase<Int128>.FromTruncating(value) :
        new Int128(NumberConversion.Wide(value, true, Conversion.Truncating));
    public static implicit operator Int128(int value) => (Int128)(long)value;
    public static implicit operator Int128(uint value) => (Int128)(ulong)value;
    public static implicit operator Int128(byte value) => (Int128)(ulong)value;
    public static implicit operator Int128(sbyte value) => (Int128)(long)value;
    public static implicit operator Int128(short value) => (Int128)(long)value;
    public static implicit operator Int128(ushort value) => (Int128)(ulong)value;
    public static implicit operator Int128(char value) => (Int128)(ulong)value;
    public static implicit operator Int128(nint value) => (Int128)(long)value;
    public static implicit operator Int128(nuint value) => (Int128)(ulong)value;
    public static implicit operator Int128(ulong value) => new(0, value);
    public static implicit operator Int128(long value) => new(value < 0 ? ulong.MaxValue : 0, (ulong)value);
    public static explicit operator Int128(UInt128 value) => new(value);
    public static explicit operator checked Int128(UInt128 value) =>
        value.Negative ? throw new OverflowException() : new(value);
    public static explicit operator long(Int128 value) => (long)value.Bits.Lower;
    public static explicit operator checked long(Int128 value) => long.CreateChecked(value);
    public static explicit operator ulong(Int128 value) => (ulong)value.Bits.Lower;
    public static explicit operator checked ulong(Int128 value) => ulong.CreateChecked(value);
    public static explicit operator int(Int128 value) => (int)value.Bits.Lower;
    public static explicit operator checked int(Int128 value) => int.CreateChecked(value);
    public static explicit operator uint(Int128 value) => (uint)value.Bits.Lower;
    public static explicit operator checked uint(Int128 value) => uint.CreateChecked(value);
    public static explicit operator nint(Int128 value) => (nint)value.Bits.Lower;
    public static explicit operator checked nint(Int128 value) => nint.CreateChecked(value);
    public static explicit operator nuint(Int128 value) => (nuint)value.Bits.Lower;
    public static explicit operator checked nuint(Int128 value) => nuint.CreateChecked(value);
    public static explicit operator short(Int128 value) => (short)value.Bits.Lower;
    public static explicit operator checked short(Int128 value) => short.CreateChecked(value);
    public static explicit operator ushort(Int128 value) => (ushort)value.Bits.Lower;
    public static explicit operator checked ushort(Int128 value) => ushort.CreateChecked(value);
    public static explicit operator sbyte(Int128 value) => (sbyte)value.Bits.Lower;
    public static explicit operator checked sbyte(Int128 value) => sbyte.CreateChecked(value);
    public static explicit operator byte(Int128 value) => (byte)value.Bits.Lower;
    public static explicit operator checked byte(Int128 value) => byte.CreateChecked(value);
    public static explicit operator char(Int128 value) => (char)value.Bits.Lower;
    public static explicit operator checked char(Int128 value) => char.CreateChecked(value);
    public static implicit operator BigInteger(Int128 value) => value.Bits.AsBig(true);
    public static explicit operator Int128(BigInteger value) =>
        new(value.WideBits(true, Conversion.Checked, out _));
    public static explicit operator double(Int128 value) => double.CreateChecked(value);
    public static explicit operator Int128(double value) => CreateSaturating(value);
    public static explicit operator checked Int128(double value) => CreateChecked(value);
    public static explicit operator float(Int128 value) => float.CreateChecked(value);
    public static explicit operator Int128(float value) => CreateSaturating(value);
    public static explicit operator checked Int128(float value) => CreateChecked(value);
    public static explicit operator Half(Int128 value) => Half.CreateChecked(value);
    public static explicit operator Int128(Half value) => CreateSaturating(value);
    public static explicit operator checked Int128(Half value) => CreateChecked(value);
    public static explicit operator decimal(Int128 value) => decimal.CreateChecked(value);
    public static explicit operator Int128(decimal value) => CreateChecked(value);

    public override string ToString() => ToString(null, null);
    public string ToString(IFormatProvider? provider) => ToString(null, provider);
    public string ToString(string? format) => ToString(format, null);
    public string ToString(string? format, IFormatProvider? provider) =>
        WideText.Format(Bits, true, format, provider);
    public bool TryFormat(Span<char> destination, out int charsWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        WideText.Write(Bits, true, destination, out charsWritten, format, provider);
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
    public static Int128 Parse(string s, IFormatProvider? provider) => Parse(s, NumberStyles.Integer, provider);
    public static Int128 Parse(string s, NumberStyles style = NumberStyles.Integer, IFormatProvider? provider = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Parse(Number.AsSpan(s), style, provider);
    }
    public static bool TryParse(string? s, out Int128 result) => TryParse(s, null, out result);
    public static bool TryParse(string? s, IFormatProvider? provider, out Int128 result) =>
        TryParse(s, NumberStyles.Integer, provider, out result);
    public static bool TryParse(string? s, NumberStyles style, IFormatProvider? provider, out Int128 result) =>
        TryParse(Number.AsSpan(s), style, provider, out result);
    public static Int128 Parse(ReadOnlySpan<char> s, IFormatProvider? provider) =>
        Parse(s, NumberStyles.Integer, provider);
    public static Int128 Parse(ReadOnlySpan<char> s, NumberStyles style = NumberStyles.Integer, IFormatProvider? provider = null)
    {
        WideText.Parse(s, style, provider, true, true, out var bits);
        return new(bits);
    }
    public static bool TryParse(ReadOnlySpan<char> s, out Int128 result) => TryParse(s, null, out result);
    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out Int128 result) =>
        TryParse(s, NumberStyles.Integer, provider, out result);
    public static bool TryParse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider? provider, out Int128 result)
    {
        bool ok = WideText.Parse(s, style, provider, true, false, out var bits);
        result = new(bits);
        return ok;
    }
    public static Int128 Parse(ReadOnlySpan<byte> s, IFormatProvider? provider) =>
        Parse(s, NumberStyles.Integer, provider);
    public static Int128 Parse(ReadOnlySpan<byte> s, NumberStyles style = NumberStyles.Integer, IFormatProvider? provider = null)
    {
        WideText.Parse(s, style, provider, true, true, out var bits);
        return new(bits);
    }
    public static bool TryParse(ReadOnlySpan<byte> s, out Int128 result) => TryParse(s, null, out result);
    public static bool TryParse(ReadOnlySpan<byte> s, IFormatProvider? provider, out Int128 result) =>
        TryParse(s, NumberStyles.Integer, provider, out result);
    public static bool TryParse(ReadOnlySpan<byte> s, NumberStyles style, IFormatProvider? provider, out Int128 result)
    {
        bool ok = WideText.Parse(s, style, provider, true, false, out var bits);
        result = new(bits);
        return ok;
    }
}
