namespace System.Numerics;

public interface ISignedNumber<TSelf> : INumberBase<TSelf> where TSelf : ISignedNumber<TSelf>
{
    static abstract TSelf NegativeOne { get; }
}

public interface IUnsignedNumber<TSelf> : INumberBase<TSelf> where TSelf : IUnsignedNumber<TSelf> { }

public interface IIncrementOperators<TSelf> where TSelf : IIncrementOperators<TSelf>?
{
    static abstract TSelf operator ++(TSelf value);
    static virtual TSelf operator checked ++(TSelf value) => unchecked(++value);
}

public interface IDecrementOperators<TSelf> where TSelf : IDecrementOperators<TSelf>?
{
    static abstract TSelf operator --(TSelf value);
    static virtual TSelf operator checked --(TSelf value) => unchecked(--value);
}

public interface IBinaryNumber<TSelf> : INumber<TSelf>, IBitwiseOperators<TSelf, TSelf, TSelf>
    where TSelf : IBinaryNumber<TSelf>
{
    static virtual TSelf AllBitsSet => ~TSelf.Zero;
    static abstract bool IsPow2(TSelf value);
    static abstract TSelf Log2(TSelf value);
}

public enum DivisionRounding { Truncate, Floor, Ceiling, AwayFromZero, Euclidean }

public interface IBinaryInteger<TSelf> : IBinaryNumber<TSelf>, IShiftOperators<TSelf, int, TSelf>
    where TSelf : IBinaryInteger<TSelf>
{
    static abstract (TSelf Quotient, TSelf Remainder) DivRem(TSelf left, TSelf right);

    static virtual (TSelf Quotient, TSelf Remainder) DivRem(TSelf left, TSelf right, DivisionRounding mode)
    {
        var pair = TSelf.DivRem(left, right);
        if (mode == DivisionRounding.Truncate || TSelf.IsZero(pair.Remainder)) return pair;
        bool negative = TSelf.IsNegative(left) != TSelf.IsNegative(right);
        bool adjust = mode switch
        {
            DivisionRounding.Floor => negative,
            DivisionRounding.Ceiling => !negative,
            DivisionRounding.AwayFromZero => true,
            DivisionRounding.Euclidean => TSelf.IsNegative(pair.Remainder),
            _ => throw new ArgumentException()
        };
        if (!adjust) return pair;
        // Changing the quotient by one changes the remainder by one divisor.
        return negative
            ? (pair.Quotient - TSelf.One, pair.Remainder + right)
            : (pair.Quotient + TSelf.One, pair.Remainder - right);
    }

    static virtual TSelf Divide(TSelf left, TSelf right, DivisionRounding mode) =>
        TSelf.DivRem(left, right, mode).Quotient;
    static virtual TSelf Remainder(TSelf left, TSelf right, DivisionRounding mode) =>
        TSelf.DivRem(left, right, mode).Remainder;

    static virtual TSelf Log10(TSelf value)
    {
        if (TSelf.IsNegative(value)) throw new ArgumentOutOfRangeException(nameof(value));
        TSelf ten = TSelf.CreateChecked(10);
        TSelf result = TSelf.Zero;
        while (value >= ten)
        {
            value /= ten;
            result++;
        }
        return result;
    }

    static abstract TSelf LeadingZeroCount(TSelf value);
    static abstract TSelf TrailingZeroCount(TSelf value);
    static abstract TSelf PopCount(TSelf value);
    static abstract TSelf RotateLeft(TSelf value, int rotateAmount);
    static abstract TSelf RotateRight(TSelf value, int rotateAmount);
    int GetByteCount();
    int GetShortestBitLength();

    static abstract bool TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out TSelf value);
    static abstract bool TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out TSelf value);
    bool TryWriteBigEndian(Span<byte> destination, out int bytesWritten);
    bool TryWriteLittleEndian(Span<byte> destination, out int bytesWritten);

    static virtual TSelf ReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned) =>
        TSelf.TryReadBigEndian(source, isUnsigned, out var value) ? value : throw new OverflowException();
    static virtual TSelf ReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned) =>
        TSelf.TryReadLittleEndian(source, isUnsigned, out var value) ? value : throw new OverflowException();

    static virtual TSelf ReadBigEndian(byte[] source, bool isUnsigned) =>
        TSelf.ReadBigEndian(new ReadOnlySpan<byte>(source), isUnsigned);
    static virtual TSelf ReadLittleEndian(byte[] source, bool isUnsigned) =>
        TSelf.ReadLittleEndian(new ReadOnlySpan<byte>(source), isUnsigned);
    static virtual TSelf ReadBigEndian(byte[] source, int startIndex, bool isUnsigned) =>
        TSelf.ReadBigEndian(new ReadOnlySpan<byte>(source).Slice(startIndex), isUnsigned);
    static virtual TSelf ReadLittleEndian(byte[] source, int startIndex, bool isUnsigned) =>
        TSelf.ReadLittleEndian(new ReadOnlySpan<byte>(source).Slice(startIndex), isUnsigned);

    int WriteBigEndian(Span<byte> destination) =>
        TryWriteBigEndian(destination, out int n) ? n : throw new ArgumentException();
    int WriteLittleEndian(Span<byte> destination) =>
        TryWriteLittleEndian(destination, out int n) ? n : throw new ArgumentException();
    int WriteBigEndian(byte[] destination) => WriteBigEndian(new Span<byte>(destination));
    int WriteLittleEndian(byte[] destination) => WriteLittleEndian(new Span<byte>(destination));
    int WriteBigEndian(byte[] destination, int startIndex) =>
        WriteBigEndian(new Span<byte>(destination).Slice(startIndex));
    int WriteLittleEndian(byte[] destination, int startIndex) =>
        WriteLittleEndian(new Span<byte>(destination).Slice(startIndex));
}

public readonly partial struct BigInteger : IBinaryInteger<BigInteger>, ISignedNumber<BigInteger>
{
    static BigInteger ISignedNumber<BigInteger>.NegativeOne => MinusOne;
    static BigInteger IBinaryInteger<BigInteger>.Log10(BigInteger value) => IntegerLog10(value);
    int IBinaryInteger<BigInteger>.GetShortestBitLength() =>
        checked((int)GetBitLength() + (Sign < 0 ? 1 : 0));
    int IBinaryInteger<BigInteger>.GetByteCount() => BinaryByteCount(GetBitLength());
    bool IBinaryInteger<BigInteger>.TryWriteBigEndian(Span<byte> destination, out int bytesWritten) =>
        WriteBinary(destination, true, out bytesWritten);
    bool IBinaryInteger<BigInteger>.TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) =>
        WriteBinary(destination, false, out bytesWritten);
    static bool IBinaryInteger<BigInteger>.TryReadBigEndian(ReadOnlySpan<byte> source,
        bool isUnsigned, out BigInteger value)
    {
        value = new BigInteger(source, isUnsigned, true);
        return true;
    }
    static bool IBinaryInteger<BigInteger>.TryReadLittleEndian(ReadOnlySpan<byte> source,
        bool isUnsigned, out BigInteger value)
    {
        value = new BigInteger(source, isUnsigned, false);
        return true;
    }
}
