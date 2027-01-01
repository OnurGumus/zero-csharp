using System.Globalization;
using System.Numerics;

namespace System;

public readonly partial struct UInt128 : IBinaryInteger<UInt128>, IUnsignedNumber<UInt128>,
    IMinMaxValue<UInt128>, IBuiltInNumber<UInt128>
{
    public static UInt128 Zero => default;
    static int INumberBase<UInt128>.Radix => 2;
    static UInt128 IAdditiveIdentity<UInt128, UInt128>.AdditiveIdentity => Zero;
    static UInt128 IMultiplicativeIdentity<UInt128, UInt128>.MultiplicativeIdentity => One;
    public static bool IsZero(UInt128 value) => value == Zero;
    public static bool IsInteger(UInt128 value) => true;
    public static bool IsEvenInteger(UInt128 value) => (value.Lower & 1) == 0;
    public static bool IsOddInteger(UInt128 value) => !IsEvenInteger(value);
    public static bool IsPow2(UInt128 value) => value > Zero && (value & (value - One)) == Zero;
    public static UInt128 Log10(UInt128 value)
    {
        if (IsNegative(value)) throw new ArgumentOutOfRangeException(nameof(value));
        UInt128 count = Zero;
        while (value >= 10) { value /= 10; count++; }
        return count;
    }
    public static UInt128 Max(UInt128 x, UInt128 y) => x > y ? x : y;
    public static UInt128 Min(UInt128 x, UInt128 y) => x < y ? x : y;
    public static UInt128 Clamp(UInt128 value, UInt128 min, UInt128 max) =>
        min > max ? throw new ArgumentException() : Max(min, Min(max, value));
    public int CompareTo(object? value) => value is null ? 1 : value is UInt128 n ?
        CompareTo(n) : throw new ArgumentException("Object must be of type UInt128.", nameof(value));
    public bool Equals(UInt128 other) => this == other;
    public override bool Equals(object? obj) => obj is UInt128 value && this == value;
    public static bool operator !=(UInt128 x, UInt128 y) => !(x == y);
    public static bool operator <(UInt128 x, UInt128 y) => x.CompareTo(y) < 0;
    public static bool operator >(UInt128 x, UInt128 y) => y < x;
    public static bool operator <=(UInt128 x, UInt128 y) => !(y < x);
    public static bool operator >=(UInt128 x, UInt128 y) => !(x < y);
    public static UInt128 operator +(UInt128 value) => value;
    public static UInt128 operator -(UInt128 value) => Zero - value;
    public static UInt128 operator checked -(UInt128 value) => checked(Zero - value);
    public static UInt128 operator ++(UInt128 value) => value + One;
    public static UInt128 operator checked ++(UInt128 value) => checked(value + One);
    public static UInt128 operator --(UInt128 value) => value - One;
    public static UInt128 operator checked --(UInt128 value) => checked(value - One);
    public static UInt128 operator /(UInt128 left, UInt128 right) => DivRem(left, right).Quotient;
    public static UInt128 operator %(UInt128 left, UInt128 right) => DivRem(left, right).Remainder;
    public static UInt128 RotateLeft(UInt128 value, int rotateAmount) =>
        (value << rotateAmount) | (value >>> -rotateAmount);
    public static UInt128 RotateRight(UInt128 value, int rotateAmount) => RotateLeft(value, -rotateAmount);
    public int GetByteCount() => 16;
    public bool TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        this.Write(destination, true, out bytesWritten);
    public static bool TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out UInt128 value)
    {
        bool ok = UInt128.Read(source, isUnsigned, true, false, out var bits);
        value = bits;
        return ok;
    }
    public bool TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        this.Write(destination, false, out bytesWritten);
    public static bool TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out UInt128 value)
    {
        bool ok = UInt128.Read(source, isUnsigned, false, false, out var bits);
        value = bits;
        return ok;
    }

    public static UInt128 CreateChecked<T>(T value) where T : INumberBase<T> =>
        !T.IsBuiltIn ? INumberBase<UInt128>.FromChecked(value) :
        NumberConversion.Wide(value, false, Conversion.Checked);
    public static UInt128 CreateSaturating<T>(T value) where T : INumberBase<T> =>
        !T.IsBuiltIn ? INumberBase<UInt128>.FromSaturating(value) :
        NumberConversion.Wide(value, false, Conversion.Saturating);
    public static UInt128 CreateTruncating<T>(T value) where T : INumberBase<T> =>
        !T.IsBuiltIn ? INumberBase<UInt128>.FromTruncating(value) :
        NumberConversion.Wide(value, false, Conversion.Truncating);
    public static explicit operator UInt128(int value) => (UInt128)(long)value;
    public static explicit operator checked UInt128(int value) => new(0, checked((ulong)value));
    public static implicit operator UInt128(uint value) => (UInt128)(ulong)value;
    public static implicit operator UInt128(byte value) => (UInt128)(ulong)value;
    public static explicit operator UInt128(sbyte value) => (UInt128)(long)value;
    public static explicit operator checked UInt128(sbyte value) => new(0, checked((ulong)value));
    public static explicit operator UInt128(short value) => (UInt128)(long)value;
    public static explicit operator checked UInt128(short value) => new(0, checked((ulong)value));
    public static implicit operator UInt128(ushort value) => (UInt128)(ulong)value;
    public static implicit operator UInt128(char value) => (UInt128)(ulong)value;
    public static explicit operator UInt128(nint value) => (UInt128)(long)value;
    public static explicit operator checked UInt128(nint value) => new(0, checked((ulong)value));
    public static implicit operator UInt128(nuint value) => (UInt128)(ulong)value;
    public static implicit operator UInt128(ulong value) => new(0, value);
    public static explicit operator UInt128(long value) => new(value < 0 ? ulong.MaxValue : 0, (ulong)value);
    public static explicit operator checked UInt128(long value) => new(0, checked((ulong)value));
    public static explicit operator UInt128(Int128 value) => value.Bits;
    public static explicit operator checked UInt128(Int128 value) =>
        value.Bits.Negative ? throw new OverflowException() : value.Bits;
    public static explicit operator long(UInt128 value) => (long)value.Lower;
    public static explicit operator checked long(UInt128 value) => long.CreateChecked(value);
    public static explicit operator ulong(UInt128 value) => (ulong)value.Lower;
    public static explicit operator checked ulong(UInt128 value) => ulong.CreateChecked(value);
    public static explicit operator int(UInt128 value) => (int)value.Lower;
    public static explicit operator checked int(UInt128 value) => int.CreateChecked(value);
    public static explicit operator uint(UInt128 value) => (uint)value.Lower;
    public static explicit operator checked uint(UInt128 value) => uint.CreateChecked(value);
    public static explicit operator nint(UInt128 value) => (nint)value.Lower;
    public static explicit operator checked nint(UInt128 value) => nint.CreateChecked(value);
    public static explicit operator nuint(UInt128 value) => (nuint)value.Lower;
    public static explicit operator checked nuint(UInt128 value) => nuint.CreateChecked(value);
    public static explicit operator short(UInt128 value) => (short)value.Lower;
    public static explicit operator checked short(UInt128 value) => short.CreateChecked(value);
    public static explicit operator ushort(UInt128 value) => (ushort)value.Lower;
    public static explicit operator checked ushort(UInt128 value) => ushort.CreateChecked(value);
    public static explicit operator sbyte(UInt128 value) => (sbyte)value.Lower;
    public static explicit operator checked sbyte(UInt128 value) => sbyte.CreateChecked(value);
    public static explicit operator byte(UInt128 value) => (byte)value.Lower;
    public static explicit operator checked byte(UInt128 value) => byte.CreateChecked(value);
    public static explicit operator char(UInt128 value) => (char)value.Lower;
    public static explicit operator checked char(UInt128 value) => char.CreateChecked(value);
    public static implicit operator BigInteger(UInt128 value) => value.AsBig(false);
    public static explicit operator UInt128(BigInteger value) =>
        value.WideBits(false, Conversion.Checked, out _);
    public static explicit operator double(UInt128 value) => double.CreateChecked(value);
    public static explicit operator UInt128(double value) => CreateSaturating(value);
    public static explicit operator checked UInt128(double value) => CreateChecked(value);
    public static explicit operator float(UInt128 value) => float.CreateChecked(value);
    public static explicit operator UInt128(float value) => CreateSaturating(value);
    public static explicit operator checked UInt128(float value) => CreateChecked(value);
    public static explicit operator Half(UInt128 value) => Half.CreateChecked(value);
    public static explicit operator UInt128(Half value) => CreateSaturating(value);
    public static explicit operator checked UInt128(Half value) => CreateChecked(value);
    public static explicit operator decimal(UInt128 value) => decimal.CreateChecked(value);
    public static explicit operator UInt128(decimal value) => CreateChecked(value);

    public override string ToString() => ToString(null, null);
    public string ToString(IFormatProvider? provider) => ToString(null, provider);
    public string ToString(string? format) => ToString(format, null);
    public string ToString(string? format, IFormatProvider? provider) =>
        WideText.Format(this, false, format, provider);
    public bool TryFormat(Span<char> destination, out int charsWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        WideText.Write(this, false, destination, out charsWritten, format, provider);
    public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten,
        ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
        Number.TryFormatUtf8(this, utf8Destination, out bytesWritten, format, provider);
    public static UInt128 Parse(string s, IFormatProvider? provider) => Parse(s, NumberStyles.Integer, provider);
    public static UInt128 Parse(string s, NumberStyles style = NumberStyles.Integer, IFormatProvider? provider = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Parse(Number.AsSpan(s), style, provider);
    }
    public static bool TryParse(string? s, out UInt128 result) => TryParse(s, null, out result);
    public static bool TryParse(string? s, IFormatProvider? provider, out UInt128 result) =>
        TryParse(s, NumberStyles.Integer, provider, out result);
    public static bool TryParse(string? s, NumberStyles style, IFormatProvider? provider, out UInt128 result) =>
        TryParse(Number.AsSpan(s), style, provider, out result);
    public static UInt128 Parse(ReadOnlySpan<char> s, IFormatProvider? provider) =>
        Parse(s, NumberStyles.Integer, provider);
    public static UInt128 Parse(ReadOnlySpan<char> s, NumberStyles style = NumberStyles.Integer, IFormatProvider? provider = null)
    {
        WideText.Parse(s, style, provider, false, true, out var bits);
        return bits;
    }
    public static bool TryParse(ReadOnlySpan<char> s, out UInt128 result) => TryParse(s, null, out result);
    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out UInt128 result) =>
        TryParse(s, NumberStyles.Integer, provider, out result);
    public static bool TryParse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider? provider, out UInt128 result)
    {
        bool ok = WideText.Parse(s, style, provider, false, false, out var bits);
        result = bits;
        return ok;
    }
    public static UInt128 Parse(ReadOnlySpan<byte> s, IFormatProvider? provider) =>
        Parse(s, NumberStyles.Integer, provider);
    public static UInt128 Parse(ReadOnlySpan<byte> s, NumberStyles style = NumberStyles.Integer, IFormatProvider? provider = null)
    {
        WideText.Parse(s, style, provider, false, true, out var bits);
        return bits;
    }
    public static bool TryParse(ReadOnlySpan<byte> s, out UInt128 result) => TryParse(s, null, out result);
    public static bool TryParse(ReadOnlySpan<byte> s, IFormatProvider? provider, out UInt128 result) =>
        TryParse(s, NumberStyles.Integer, provider, out result);
    public static bool TryParse(ReadOnlySpan<byte> s, NumberStyles style, IFormatProvider? provider, out UInt128 result)
    {
        bool ok = WideText.Parse(s, style, provider, false, false, out var bits);
        result = bits;
        return ok;
    }
}
