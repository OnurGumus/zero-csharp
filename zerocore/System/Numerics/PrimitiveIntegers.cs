using System.Numerics;

namespace System;

// Keep the raw bits unsigned for counting and rotation. A narrow signed
// value must lose its sign extension before it is widened to a uint.
public partial struct SByte : IBinaryInteger<sbyte>, ISignedNumber<sbyte>
{
    static sbyte ISignedNumber<sbyte>.NegativeOne => -1;
    static sbyte IIncrementOperators<sbyte>.operator ++(sbyte value) => unchecked((sbyte)(value + 1));
    static sbyte IIncrementOperators<sbyte>.operator checked ++(sbyte value) => checked((sbyte)(value + 1));
    static sbyte IDecrementOperators<sbyte>.operator --(sbyte value) => unchecked((sbyte)(value - 1));
    static sbyte IDecrementOperators<sbyte>.operator checked --(sbyte value) => checked((sbyte)(value - 1));
    public static int Sign(sbyte value) => Math.Sign(value);
    public static sbyte CopySign(sbyte value, sbyte sign) =>
        sign >= 0 ? Math.Abs(value) : value < 0 ? value : (sbyte)-value;
    public static sbyte Log10(sbyte value) =>
        value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : (sbyte)NumberBounds.Log10((uint)value);
    public static bool IsPositive(sbyte value) => value >= 0;
    public static bool IsInteger(sbyte value) => true;
    public static bool IsEvenInteger(sbyte value) => (value & 1) == 0;
    public static bool IsOddInteger(sbyte value) => (value & 1) != 0;
    public static bool IsPow2(sbyte value) => BitOperations.IsPow2(value);
    public static sbyte Log2(sbyte value) =>
        value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : (sbyte)BitOperations.Log2((uint)(byte)value);
    public static (sbyte Quotient, sbyte Remainder) DivRem(sbyte left, sbyte right) =>
        (unchecked((sbyte)(left / right)), unchecked((sbyte)(left % right)));
    public static sbyte LeadingZeroCount(sbyte value) => (sbyte)(BitOperations.LeadingZeroCount((uint)(byte)value) - 24);
    public static sbyte TrailingZeroCount(sbyte value) => (sbyte)BitOperations.TrailingZeroCount((uint)(byte)value | (1u << 8));
    public static sbyte PopCount(sbyte value) => (sbyte)BitOperations.PopCount((uint)(byte)value);
    public static sbyte RotateLeft(sbyte value, int rotateAmount) =>
        (sbyte)(((uint)(byte)value << (rotateAmount & 7)) | ((uint)(byte)value >> (-rotateAmount & 7)));
    public static sbyte RotateRight(sbyte value, int rotateAmount) =>
        (sbyte)(((uint)(byte)value >> (rotateAmount & 7)) | ((uint)(byte)value << (-rotateAmount & 7)));

    int IBinaryInteger<sbyte>.GetByteCount() => 1;
    int IBinaryInteger<sbyte>.GetShortestBitLength() =>
        this < 0 ? 8 + 1 - (int)LeadingZeroCount((sbyte)~this) :
        8 - (int)LeadingZeroCount(this);
    static bool IBinaryInteger<sbyte>.TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out sbyte value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, true, 1, true, out ulong bits);
        value = unchecked((sbyte)bits);
        return ok;
    }
    bool IBinaryInteger<sbyte>.TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 1, true, destination, out bytesWritten);
    static bool IBinaryInteger<sbyte>.TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out sbyte value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, false, 1, true, out ulong bits);
        value = unchecked((sbyte)bits);
        return ok;
    }
    bool IBinaryInteger<sbyte>.TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 1, false, destination, out bytesWritten);
}

public partial struct Byte : IBinaryInteger<byte>, IUnsignedNumber<byte>
{
    static byte IIncrementOperators<byte>.operator ++(byte value) => unchecked((byte)(value + 1));
    static byte IIncrementOperators<byte>.operator checked ++(byte value) => checked((byte)(value + 1));
    static byte IDecrementOperators<byte>.operator --(byte value) => unchecked((byte)(value - 1));
    static byte IDecrementOperators<byte>.operator checked --(byte value) => checked((byte)(value - 1));
    public static int Sign(byte value) => value == 0 ? 0 : 1;
    public static byte Log10(byte value) => (byte)NumberBounds.Log10((uint)value);
    public static bool IsPositive(byte value) => true;
    public static bool IsInteger(byte value) => true;
    public static bool IsEvenInteger(byte value) => (value & 1) == 0;
    public static bool IsOddInteger(byte value) => (value & 1) != 0;
    public static bool IsPow2(byte value) => BitOperations.IsPow2(value);
    public static byte Log2(byte value) => (byte)BitOperations.Log2((uint)value);
    public static (byte Quotient, byte Remainder) DivRem(byte left, byte right) =>
        (unchecked((byte)(left / right)), unchecked((byte)(left % right)));
    public static byte LeadingZeroCount(byte value) => (byte)(BitOperations.LeadingZeroCount((uint)value) - 24);
    public static byte TrailingZeroCount(byte value) => (byte)BitOperations.TrailingZeroCount((uint)value | (1u << 8));
    public static byte PopCount(byte value) => (byte)BitOperations.PopCount((uint)value);
    public static byte RotateLeft(byte value, int rotateAmount) =>
        (byte)(((uint)value << (rotateAmount & 7)) | ((uint)value >> (-rotateAmount & 7)));
    public static byte RotateRight(byte value, int rotateAmount) =>
        (byte)(((uint)value >> (rotateAmount & 7)) | ((uint)value << (-rotateAmount & 7)));

    int IBinaryInteger<byte>.GetByteCount() => 1;
    int IBinaryInteger<byte>.GetShortestBitLength() =>
        8 - (int)LeadingZeroCount(this);
    static bool IBinaryInteger<byte>.TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out byte value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, true, 1, false, out ulong bits);
        value = unchecked((byte)bits);
        return ok;
    }
    bool IBinaryInteger<byte>.TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 1, true, destination, out bytesWritten);
    static bool IBinaryInteger<byte>.TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out byte value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, false, 1, false, out ulong bits);
        value = unchecked((byte)bits);
        return ok;
    }
    bool IBinaryInteger<byte>.TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 1, false, destination, out bytesWritten);
}

public partial struct Int16 : IBinaryInteger<short>, ISignedNumber<short>
{
    static short ISignedNumber<short>.NegativeOne => -1;
    static short IIncrementOperators<short>.operator ++(short value) => unchecked((short)(value + 1));
    static short IIncrementOperators<short>.operator checked ++(short value) => checked((short)(value + 1));
    static short IDecrementOperators<short>.operator --(short value) => unchecked((short)(value - 1));
    static short IDecrementOperators<short>.operator checked --(short value) => checked((short)(value - 1));
    public static int Sign(short value) => Math.Sign(value);
    public static short CopySign(short value, short sign) =>
        sign >= 0 ? Math.Abs(value) : value < 0 ? value : (short)-value;
    public static short Log10(short value) =>
        value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : (short)NumberBounds.Log10((uint)value);
    public static bool IsPositive(short value) => value >= 0;
    public static bool IsInteger(short value) => true;
    public static bool IsEvenInteger(short value) => (value & 1) == 0;
    public static bool IsOddInteger(short value) => (value & 1) != 0;
    public static bool IsPow2(short value) => BitOperations.IsPow2(value);
    public static short Log2(short value) =>
        value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : (short)BitOperations.Log2((uint)(ushort)value);
    public static (short Quotient, short Remainder) DivRem(short left, short right) =>
        (unchecked((short)(left / right)), unchecked((short)(left % right)));
    public static short LeadingZeroCount(short value) => (short)(BitOperations.LeadingZeroCount((uint)(ushort)value) - 16);
    public static short TrailingZeroCount(short value) => (short)BitOperations.TrailingZeroCount((uint)(ushort)value | (1u << 16));
    public static short PopCount(short value) => (short)BitOperations.PopCount((uint)(ushort)value);
    public static short RotateLeft(short value, int rotateAmount) =>
        (short)(((uint)(ushort)value << (rotateAmount & 15)) | ((uint)(ushort)value >> (-rotateAmount & 15)));
    public static short RotateRight(short value, int rotateAmount) =>
        (short)(((uint)(ushort)value >> (rotateAmount & 15)) | ((uint)(ushort)value << (-rotateAmount & 15)));

    int IBinaryInteger<short>.GetByteCount() => 2;
    int IBinaryInteger<short>.GetShortestBitLength() =>
        this < 0 ? 16 + 1 - (int)LeadingZeroCount((short)~this) :
        16 - (int)LeadingZeroCount(this);
    static bool IBinaryInteger<short>.TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out short value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, true, 2, true, out ulong bits);
        value = unchecked((short)bits);
        return ok;
    }
    bool IBinaryInteger<short>.TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 2, true, destination, out bytesWritten);
    static bool IBinaryInteger<short>.TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out short value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, false, 2, true, out ulong bits);
        value = unchecked((short)bits);
        return ok;
    }
    bool IBinaryInteger<short>.TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 2, false, destination, out bytesWritten);
}

public partial struct UInt16 : IBinaryInteger<ushort>, IUnsignedNumber<ushort>
{
    static ushort IIncrementOperators<ushort>.operator ++(ushort value) => unchecked((ushort)(value + 1));
    static ushort IIncrementOperators<ushort>.operator checked ++(ushort value) => checked((ushort)(value + 1));
    static ushort IDecrementOperators<ushort>.operator --(ushort value) => unchecked((ushort)(value - 1));
    static ushort IDecrementOperators<ushort>.operator checked --(ushort value) => checked((ushort)(value - 1));
    public static int Sign(ushort value) => value == 0 ? 0 : 1;
    public static ushort Log10(ushort value) => (ushort)NumberBounds.Log10((uint)value);
    public static bool IsPositive(ushort value) => true;
    public static bool IsInteger(ushort value) => true;
    public static bool IsEvenInteger(ushort value) => (value & 1) == 0;
    public static bool IsOddInteger(ushort value) => (value & 1) != 0;
    public static bool IsPow2(ushort value) => BitOperations.IsPow2(value);
    public static ushort Log2(ushort value) => (ushort)BitOperations.Log2((uint)value);
    public static (ushort Quotient, ushort Remainder) DivRem(ushort left, ushort right) =>
        (unchecked((ushort)(left / right)), unchecked((ushort)(left % right)));
    public static ushort LeadingZeroCount(ushort value) => (ushort)(BitOperations.LeadingZeroCount((uint)value) - 16);
    public static ushort TrailingZeroCount(ushort value) => (ushort)BitOperations.TrailingZeroCount((uint)value | (1u << 16));
    public static ushort PopCount(ushort value) => (ushort)BitOperations.PopCount((uint)value);
    public static ushort RotateLeft(ushort value, int rotateAmount) =>
        (ushort)(((uint)value << (rotateAmount & 15)) | ((uint)value >> (-rotateAmount & 15)));
    public static ushort RotateRight(ushort value, int rotateAmount) =>
        (ushort)(((uint)value >> (rotateAmount & 15)) | ((uint)value << (-rotateAmount & 15)));

    int IBinaryInteger<ushort>.GetByteCount() => 2;
    int IBinaryInteger<ushort>.GetShortestBitLength() =>
        16 - (int)LeadingZeroCount(this);
    static bool IBinaryInteger<ushort>.TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out ushort value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, true, 2, false, out ulong bits);
        value = unchecked((ushort)bits);
        return ok;
    }
    bool IBinaryInteger<ushort>.TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 2, true, destination, out bytesWritten);
    static bool IBinaryInteger<ushort>.TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out ushort value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, false, 2, false, out ulong bits);
        value = unchecked((ushort)bits);
        return ok;
    }
    bool IBinaryInteger<ushort>.TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 2, false, destination, out bytesWritten);
}

public partial struct Char : IBinaryInteger<char>, IUnsignedNumber<char>
{
    static char IParsable<char>.Parse(string s, IFormatProvider? provider)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.Length == 1 ? s[0] : throw new FormatException();
    }
    static bool IParsable<char>.TryParse([Diagnostics.CodeAnalysis.NotNullWhen(true)] string? s,
        IFormatProvider? provider, out char result) => TryParse(s, out result);
    static char ISpanParsable<char>.Parse(ReadOnlySpan<char> s, IFormatProvider? provider) =>
        s.Length == 1 ? s[0] : throw new FormatException();
    static bool ISpanParsable<char>.TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out char result)
    {
        result = s.Length == 1 ? s[0] : default;
        return s.Length == 1;
    }

    static char IIncrementOperators<char>.operator ++(char value) => unchecked((char)(value + 1));
    static char IIncrementOperators<char>.operator checked ++(char value) => checked((char)(value + 1));
    static char IDecrementOperators<char>.operator --(char value) => unchecked((char)(value - 1));
    static char IDecrementOperators<char>.operator checked --(char value) => checked((char)(value - 1));
    public static bool IsPositive(char value) => true;
    public static bool IsInteger(char value) => true;
    public static bool IsEvenInteger(char value) => (value & 1) == 0;
    public static bool IsOddInteger(char value) => (value & 1) != 0;
    public static bool IsPow2(char value) => BitOperations.IsPow2(value);
    public static char Log2(char value) => (char)BitOperations.Log2((uint)value);
    public static (char Quotient, char Remainder) DivRem(char left, char right) =>
        (unchecked((char)(left / right)), unchecked((char)(left % right)));
    public static char LeadingZeroCount(char value) => (char)(BitOperations.LeadingZeroCount((uint)value) - 16);
    public static char TrailingZeroCount(char value) => (char)BitOperations.TrailingZeroCount((uint)value | (1u << 16));
    public static char PopCount(char value) => (char)BitOperations.PopCount((uint)value);
    public static char RotateLeft(char value, int rotateAmount) =>
        (char)(((uint)value << (rotateAmount & 15)) | ((uint)value >> (-rotateAmount & 15)));
    public static char RotateRight(char value, int rotateAmount) =>
        (char)(((uint)value >> (rotateAmount & 15)) | ((uint)value << (-rotateAmount & 15)));

    int IBinaryInteger<char>.GetByteCount() => 2;
    int IBinaryInteger<char>.GetShortestBitLength() =>
        16 - (int)LeadingZeroCount(this);
    static bool IBinaryInteger<char>.TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out char value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, true, 2, false, out ulong bits);
        value = unchecked((char)bits);
        return ok;
    }
    bool IBinaryInteger<char>.TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 2, true, destination, out bytesWritten);
    static bool IBinaryInteger<char>.TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out char value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, false, 2, false, out ulong bits);
        value = unchecked((char)bits);
        return ok;
    }
    bool IBinaryInteger<char>.TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 2, false, destination, out bytesWritten);
}

public partial struct Int32 : IBinaryInteger<int>, ISignedNumber<int>
{
    static int ISignedNumber<int>.NegativeOne => -1;
    static int IIncrementOperators<int>.operator ++(int value) => unchecked((int)(value + 1));
    static int IIncrementOperators<int>.operator checked ++(int value) => checked((int)(value + 1));
    static int IDecrementOperators<int>.operator --(int value) => unchecked((int)(value - 1));
    static int IDecrementOperators<int>.operator checked --(int value) => checked((int)(value - 1));
    public static int Sign(int value) => Math.Sign(value);
    public static int CopySign(int value, int sign) =>
        sign >= 0 ? Math.Abs(value) : value < 0 ? value : -value;
    public static int Log10(int value) =>
        value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : NumberBounds.Log10((uint)value);
    public static long BigMul(int left, int right) => (long)left * right;
    public static bool IsPositive(int value) => value >= 0;
    public static bool IsInteger(int value) => true;
    public static bool IsEvenInteger(int value) => (value & 1) == 0;
    public static bool IsOddInteger(int value) => (value & 1) != 0;
    public static bool IsPow2(int value) => BitOperations.IsPow2(value);
    public static int Log2(int value) =>
        value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : (int)BitOperations.Log2((uint)value);
    public static (int Quotient, int Remainder) DivRem(int left, int right) =>
        (unchecked((int)(left / right)), unchecked((int)(left % right)));
    public static int LeadingZeroCount(int value) => (int)BitOperations.LeadingZeroCount((uint)value);
    public static int TrailingZeroCount(int value) => (int)BitOperations.TrailingZeroCount((uint)value);
    public static int PopCount(int value) => (int)BitOperations.PopCount((uint)value);
    public static int RotateLeft(int value, int rotateAmount) =>
        (int)BitOperations.RotateLeft((uint)value, rotateAmount);
    public static int RotateRight(int value, int rotateAmount) =>
        (int)BitOperations.RotateRight((uint)value, rotateAmount);

    int IBinaryInteger<int>.GetByteCount() => 4;
    int IBinaryInteger<int>.GetShortestBitLength() =>
        this < 0 ? 32 + 1 - (int)LeadingZeroCount((int)~this) :
        32 - (int)LeadingZeroCount(this);
    static bool IBinaryInteger<int>.TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out int value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, true, 4, true, out ulong bits);
        value = unchecked((int)bits);
        return ok;
    }
    bool IBinaryInteger<int>.TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 4, true, destination, out bytesWritten);
    static bool IBinaryInteger<int>.TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out int value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, false, 4, true, out ulong bits);
        value = unchecked((int)bits);
        return ok;
    }
    bool IBinaryInteger<int>.TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 4, false, destination, out bytesWritten);
}

public partial struct UInt32 : IBinaryInteger<uint>, IUnsignedNumber<uint>
{
    static uint IIncrementOperators<uint>.operator ++(uint value) => unchecked((uint)(value + 1));
    static uint IIncrementOperators<uint>.operator checked ++(uint value) => checked((uint)(value + 1));
    static uint IDecrementOperators<uint>.operator --(uint value) => unchecked((uint)(value - 1));
    static uint IDecrementOperators<uint>.operator checked --(uint value) => checked((uint)(value - 1));
    public static int Sign(uint value) => value == 0 ? 0 : 1;
    public static uint Log10(uint value) => (uint)NumberBounds.Log10(value);
    public static ulong BigMul(uint left, uint right) => (ulong)left * right;
    public static bool IsPositive(uint value) => true;
    public static bool IsInteger(uint value) => true;
    public static bool IsEvenInteger(uint value) => (value & 1) == 0;
    public static bool IsOddInteger(uint value) => (value & 1) != 0;
    public static bool IsPow2(uint value) => BitOperations.IsPow2(value);
    public static uint Log2(uint value) => (uint)BitOperations.Log2(value);
    public static (uint Quotient, uint Remainder) DivRem(uint left, uint right) =>
        (unchecked((uint)(left / right)), unchecked((uint)(left % right)));
    public static uint LeadingZeroCount(uint value) => (uint)BitOperations.LeadingZeroCount(value);
    public static uint TrailingZeroCount(uint value) => (uint)BitOperations.TrailingZeroCount(value);
    public static uint PopCount(uint value) => (uint)BitOperations.PopCount(value);
    public static uint RotateLeft(uint value, int rotateAmount) =>
        BitOperations.RotateLeft(value, rotateAmount);
    public static uint RotateRight(uint value, int rotateAmount) =>
        BitOperations.RotateRight(value, rotateAmount);

    int IBinaryInteger<uint>.GetByteCount() => 4;
    int IBinaryInteger<uint>.GetShortestBitLength() =>
        32 - (int)LeadingZeroCount(this);
    static bool IBinaryInteger<uint>.TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out uint value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, true, 4, false, out ulong bits);
        value = unchecked((uint)bits);
        return ok;
    }
    bool IBinaryInteger<uint>.TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 4, true, destination, out bytesWritten);
    static bool IBinaryInteger<uint>.TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out uint value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, false, 4, false, out ulong bits);
        value = unchecked((uint)bits);
        return ok;
    }
    bool IBinaryInteger<uint>.TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 4, false, destination, out bytesWritten);
}

public partial struct Int64 : IBinaryInteger<long>, ISignedNumber<long>
{
    static long ISignedNumber<long>.NegativeOne => -1;
    static long IIncrementOperators<long>.operator ++(long value) => unchecked((long)(value + 1));
    static long IIncrementOperators<long>.operator checked ++(long value) => checked((long)(value + 1));
    static long IDecrementOperators<long>.operator --(long value) => unchecked((long)(value - 1));
    static long IDecrementOperators<long>.operator checked --(long value) => checked((long)(value - 1));
    public static int Sign(long value) => Math.Sign(value);
    public static long CopySign(long value, long sign) =>
        sign >= 0 ? Math.Abs(value) : value < 0 ? value : -value;
    public static long Log10(long value) =>
        value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : NumberBounds.Log10((ulong)value);
    public static bool IsPositive(long value) => value >= 0;
    public static bool IsInteger(long value) => true;
    public static bool IsEvenInteger(long value) => (value & 1) == 0;
    public static bool IsOddInteger(long value) => (value & 1) != 0;
    public static bool IsPow2(long value) => BitOperations.IsPow2(value);
    public static long Log2(long value) =>
        value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : (long)BitOperations.Log2((ulong)value);
    public static (long Quotient, long Remainder) DivRem(long left, long right) =>
        (unchecked((long)(left / right)), unchecked((long)(left % right)));
    public static long LeadingZeroCount(long value) => (long)BitOperations.LeadingZeroCount((ulong)value);
    public static long TrailingZeroCount(long value) => (long)BitOperations.TrailingZeroCount((ulong)value);
    public static long PopCount(long value) => (long)BitOperations.PopCount((ulong)value);
    public static long RotateLeft(long value, int rotateAmount) =>
        (long)BitOperations.RotateLeft((ulong)value, rotateAmount);
    public static long RotateRight(long value, int rotateAmount) =>
        (long)BitOperations.RotateRight((ulong)value, rotateAmount);

    int IBinaryInteger<long>.GetByteCount() => 8;
    int IBinaryInteger<long>.GetShortestBitLength() =>
        this < 0 ? 64 + 1 - (int)LeadingZeroCount((long)~this) :
        64 - (int)LeadingZeroCount(this);
    static bool IBinaryInteger<long>.TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out long value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, true, 8, true, out ulong bits);
        value = unchecked((long)bits);
        return ok;
    }
    bool IBinaryInteger<long>.TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 8, true, destination, out bytesWritten);
    static bool IBinaryInteger<long>.TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out long value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, false, 8, true, out ulong bits);
        value = unchecked((long)bits);
        return ok;
    }
    bool IBinaryInteger<long>.TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 8, false, destination, out bytesWritten);
}

public partial struct UInt64 : IBinaryInteger<ulong>, IUnsignedNumber<ulong>
{
    static ulong IIncrementOperators<ulong>.operator ++(ulong value) => unchecked((ulong)(value + 1));
    static ulong IIncrementOperators<ulong>.operator checked ++(ulong value) => checked((ulong)(value + 1));
    static ulong IDecrementOperators<ulong>.operator --(ulong value) => unchecked((ulong)(value - 1));
    static ulong IDecrementOperators<ulong>.operator checked --(ulong value) => checked((ulong)(value - 1));
    public static int Sign(ulong value) => value == 0 ? 0 : 1;
    public static ulong Log10(ulong value) => (ulong)NumberBounds.Log10(value);
    public static bool IsPositive(ulong value) => true;
    public static bool IsInteger(ulong value) => true;
    public static bool IsEvenInteger(ulong value) => (value & 1) == 0;
    public static bool IsOddInteger(ulong value) => (value & 1) != 0;
    public static bool IsPow2(ulong value) => BitOperations.IsPow2(value);
    public static ulong Log2(ulong value) => (ulong)BitOperations.Log2(value);
    public static (ulong Quotient, ulong Remainder) DivRem(ulong left, ulong right) =>
        (unchecked((ulong)(left / right)), unchecked((ulong)(left % right)));
    public static ulong LeadingZeroCount(ulong value) => (ulong)BitOperations.LeadingZeroCount(value);
    public static ulong TrailingZeroCount(ulong value) => (ulong)BitOperations.TrailingZeroCount(value);
    public static ulong PopCount(ulong value) => (ulong)BitOperations.PopCount(value);
    public static ulong RotateLeft(ulong value, int rotateAmount) =>
        BitOperations.RotateLeft(value, rotateAmount);
    public static ulong RotateRight(ulong value, int rotateAmount) =>
        BitOperations.RotateRight(value, rotateAmount);

    int IBinaryInteger<ulong>.GetByteCount() => 8;
    int IBinaryInteger<ulong>.GetShortestBitLength() =>
        64 - (int)LeadingZeroCount(this);
    static bool IBinaryInteger<ulong>.TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out ulong value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, true, 8, false, out ulong bits);
        value = unchecked((ulong)bits);
        return ok;
    }
    bool IBinaryInteger<ulong>.TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 8, true, destination, out bytesWritten);
    static bool IBinaryInteger<ulong>.TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out ulong value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, false, 8, false, out ulong bits);
        value = unchecked((ulong)bits);
        return ok;
    }
    bool IBinaryInteger<ulong>.TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), 8, false, destination, out bytesWritten);
}

public partial struct IntPtr : IBinaryInteger<nint>, ISignedNumber<nint>
{
    static nint ISignedNumber<nint>.NegativeOne => -1;
    static nint IIncrementOperators<nint>.operator ++(nint value) => unchecked((nint)(value + 1));
    static nint IIncrementOperators<nint>.operator checked ++(nint value) => checked((nint)(value + 1));
    static nint IDecrementOperators<nint>.operator --(nint value) => unchecked((nint)(value - 1));
    static nint IDecrementOperators<nint>.operator checked --(nint value) => checked((nint)(value - 1));
    public static int Sign(nint value) => value < 0 ? -1 : value > 0 ? 1 : 0;
    public static nint CopySign(nint value, nint sign) =>
        sign >= 0 ? Math.Abs(value) : value < 0 ? value : -value;
    public static nint Log10(nint value) =>
        value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : (nint)NumberBounds.Log10((ulong)value);
    public static bool IsPositive(nint value) => value >= 0;
    public static bool IsInteger(nint value) => true;
    public static bool IsEvenInteger(nint value) => (value & 1) == 0;
    public static bool IsOddInteger(nint value) => (value & 1) != 0;
    public static bool IsPow2(nint value) => BitOperations.IsPow2(value);
    public static nint Log2(nint value) =>
        value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : (nint)BitOperations.Log2((nuint)value);
    public static nint LeadingZeroCount(nint value) => (nint)BitOperations.LeadingZeroCount((nuint)value);
    public static nint TrailingZeroCount(nint value) => (nint)BitOperations.TrailingZeroCount((nuint)value);
    public static nint PopCount(nint value) => (nint)BitOperations.PopCount((nuint)value);
    public static nint RotateLeft(nint value, int rotateAmount) =>
        (nint)BitOperations.RotateLeft((nuint)value, rotateAmount);
    public static nint RotateRight(nint value, int rotateAmount) =>
        (nint)BitOperations.RotateRight((nuint)value, rotateAmount);

    int IBinaryInteger<nint>.GetByteCount() => Size;
    int IBinaryInteger<nint>.GetShortestBitLength() =>
        this < 0 ? Size * 8 + 1 - (int)LeadingZeroCount((nint)~this) :
        Size * 8 - (int)LeadingZeroCount(this);
    static bool IBinaryInteger<nint>.TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out nint value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, true, Size, true, out ulong bits);
        value = unchecked((nint)bits);
        return ok;
    }
    bool IBinaryInteger<nint>.TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), Size, true, destination, out bytesWritten);
    static bool IBinaryInteger<nint>.TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out nint value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, false, Size, true, out ulong bits);
        value = unchecked((nint)bits);
        return ok;
    }
    bool IBinaryInteger<nint>.TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), Size, false, destination, out bytesWritten);
}

public partial struct UIntPtr : IBinaryInteger<nuint>, IUnsignedNumber<nuint>
{
    static nuint IIncrementOperators<nuint>.operator ++(nuint value) => unchecked((nuint)(value + 1));
    static nuint IIncrementOperators<nuint>.operator checked ++(nuint value) => checked((nuint)(value + 1));
    static nuint IDecrementOperators<nuint>.operator --(nuint value) => unchecked((nuint)(value - 1));
    static nuint IDecrementOperators<nuint>.operator checked --(nuint value) => checked((nuint)(value - 1));
    public static int Sign(nuint value) => value == 0 ? 0 : 1;
    public static nuint Log10(nuint value) => (nuint)NumberBounds.Log10((ulong)value);
    public static bool IsPositive(nuint value) => true;
    public static bool IsInteger(nuint value) => true;
    public static bool IsEvenInteger(nuint value) => (value & 1) == 0;
    public static bool IsOddInteger(nuint value) => (value & 1) != 0;
    public static bool IsPow2(nuint value) => BitOperations.IsPow2(value);
    public static nuint Log2(nuint value) => (nuint)BitOperations.Log2(value);
    public static (nuint Quotient, nuint Remainder) DivRem(nuint left, nuint right) =>
        (unchecked((nuint)(left / right)), unchecked((nuint)(left % right)));
    public static nuint LeadingZeroCount(nuint value) => (nuint)BitOperations.LeadingZeroCount(value);
    public static nuint TrailingZeroCount(nuint value) => (nuint)BitOperations.TrailingZeroCount(value);
    public static nuint PopCount(nuint value) => (nuint)BitOperations.PopCount(value);
    public static nuint RotateLeft(nuint value, int rotateAmount) =>
        BitOperations.RotateLeft(value, rotateAmount);
    public static nuint RotateRight(nuint value, int rotateAmount) =>
        BitOperations.RotateRight(value, rotateAmount);

    int IBinaryInteger<nuint>.GetByteCount() => Size;
    int IBinaryInteger<nuint>.GetShortestBitLength() =>
        Size * 8 - (int)LeadingZeroCount(this);
    static bool IBinaryInteger<nuint>.TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out nuint value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, true, Size, false, out ulong bits);
        value = unchecked((nuint)bits);
        return ok;
    }
    bool IBinaryInteger<nuint>.TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), Size, true, destination, out bytesWritten);
    static bool IBinaryInteger<nuint>.TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out nuint value)
    {
        bool ok = BinaryIntegerBytes.TryRead(source, isUnsigned, false, Size, false, out ulong bits);
        value = unchecked((nuint)bits);
        return ok;
    }
    bool IBinaryInteger<nuint>.TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        BinaryIntegerBytes.TryWrite(unchecked((ulong)this), Size, false, destination, out bytesWritten);
}
