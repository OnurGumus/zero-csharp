using System.Numerics;

namespace System.Numerics
{
    // Arithmetic, comparison, parsing and conversions for built-in numbers.
    public partial interface INumberBase<TSelf> : IEquatable<TSelf>, ISpanParsable<TSelf>,
        IUtf8SpanParsable<TSelf>, ISpanFormattable, IUtf8SpanFormattable,
        IAdditionOperators<TSelf, TSelf, TSelf>, ISubtractionOperators<TSelf, TSelf, TSelf>,
        IMultiplyOperators<TSelf, TSelf, TSelf>, IDivisionOperators<TSelf, TSelf, TSelf>,
        IEqualityOperators<TSelf, TSelf, bool>, IAdditiveIdentity<TSelf, TSelf>,
        IMultiplicativeIdentity<TSelf, TSelf>, IUnaryPlusOperators<TSelf, TSelf>,
        IUnaryNegationOperators<TSelf, TSelf>, IIncrementOperators<TSelf>, IDecrementOperators<TSelf>
        where TSelf : INumberBase<TSelf>
    {
        static abstract TSelf Zero { get; }
        static abstract TSelf One { get; }
        static abstract int Radix { get; }
        static abstract TSelf Abs(TSelf value);
        static abstract TSelf MaxMagnitude(TSelf x, TSelf y);
        static abstract TSelf MinMagnitude(TSelf x, TSelf y);
        static abstract TSelf MaxMagnitudeNumber(TSelf x, TSelf y);
        static abstract TSelf MinMagnitudeNumber(TSelf x, TSelf y);

        // Custom numbers only need a character formatter.
        bool IUtf8SpanFormattable.TryFormat(Span<byte> utf8Destination, out int bytesWritten,
            ReadOnlySpan<char> format, IFormatProvider? provider) =>
            Number.TryFormatUtf8<ISpanFormattable>(this, utf8Destination, out bytesWritten, format, provider);

        static abstract bool IsNegative(TSelf value);
        static abstract bool IsPositive(TSelf value);
        static abstract bool IsInteger(TSelf value);
        static abstract bool IsEvenInteger(TSelf value);
        static abstract bool IsOddInteger(TSelf value);
        static abstract bool IsZero(TSelf value);
        static virtual bool IsCanonical(TSelf value) => true;
        static virtual bool IsComplexNumber(TSelf value) => false;
        static virtual bool IsImaginaryNumber(TSelf value) => false;
        static virtual bool IsFinite(TSelf value) => true;
        static virtual bool IsInfinity(TSelf value) => false;
        static virtual bool IsNaN(TSelf value) => false;
        static virtual bool IsNegativeInfinity(TSelf value) => false;
        static virtual bool IsNormal(TSelf value) => !TSelf.IsZero(value);
        static virtual bool IsPositiveInfinity(TSelf value) => false;
        static virtual bool IsRealNumber(TSelf value) => !TSelf.IsNaN(value);
        static virtual bool IsSubnormal(TSelf value) => false;
        static virtual TSelf MultiplyAddEstimate(TSelf left, TSelf right, TSelf addend) =>
            left * right + addend;
    }

    public interface INumber<TSelf> : INumberBase<TSelf>, IComparable, IComparable<TSelf>,
        IComparisonOperators<TSelf, TSelf, bool>, IModulusOperators<TSelf, TSelf, TSelf>
        where TSelf : INumber<TSelf>
    {
        static virtual int Sign(TSelf value) => value == TSelf.Zero ? 0 : value < TSelf.Zero ? -1 :
            value > TSelf.Zero ? 1 : throw new ArithmeticException();
        static virtual TSelf CopySign(TSelf value, TSelf sign)
        {
            if (TSelf.IsNegative(value) == TSelf.IsNegative(sign)) return value;
            TSelf result = -value;
            if (TSelf.IsNegative(result) && !TSelf.IsNegative(sign)) throw new OverflowException();
            return result;
        }
        static virtual TSelf MaxNumber(TSelf x, TSelf y) =>
            TSelf.IsNaN(y) ? x : TSelf.IsNaN(x) ? y : TSelf.Max(x, y);
        static virtual TSelf MinNumber(TSelf x, TSelf y) =>
            TSelf.IsNaN(y) ? x : TSelf.IsNaN(x) ? y : TSelf.Min(x, y);
        // A tie or an unordered comparison selects the second operand,
        // including its sign bit and any NaN payload.
        static virtual TSelf MaxNative(TSelf x, TSelf y) => x > y ? x : y;
        static virtual TSelf MinNative(TSelf x, TSelf y) => x < y ? x : y;
        static virtual TSelf ClampNative(TSelf value, TSelf min, TSelf max) =>
            NumberBounds.ClampNative(value, min, max);

        static abstract TSelf Min(TSelf x, TSelf y);
        static abstract TSelf Max(TSelf x, TSelf y);
        static abstract TSelf Clamp(TSelf value, TSelf min, TSelf max);
    }

    public interface IUnaryPlusOperators<TSelf, TResult> where TSelf : IUnaryPlusOperators<TSelf, TResult>?
    {
        static abstract TResult operator +(TSelf value);
    }

    // Checked operators fall back to the ordinary operator when a type
    // provides no override. In particular, division uses the same rules
    // in both contexts, including the narrowing step for sbyte and short.
    public interface IUnaryNegationOperators<TSelf, TResult> where TSelf : IUnaryNegationOperators<TSelf, TResult>?
    {
        static abstract TResult operator -(TSelf value);
        static virtual TResult operator checked -(TSelf value) => unchecked(-value);
    }

    public interface IAdditionOperators<TSelf, TOther, TResult>
        where TSelf : IAdditionOperators<TSelf, TOther, TResult>?
    {
        static abstract TResult operator +(TSelf left, TOther right);
        static virtual TResult operator checked +(TSelf left, TOther right) => unchecked(left + right);
    }

    public interface ISubtractionOperators<TSelf, TOther, TResult>
        where TSelf : ISubtractionOperators<TSelf, TOther, TResult>?
    {
        static abstract TResult operator -(TSelf left, TOther right);
        static virtual TResult operator checked -(TSelf left, TOther right) => unchecked(left - right);
    }

    public interface IMultiplyOperators<TSelf, TOther, TResult>
        where TSelf : IMultiplyOperators<TSelf, TOther, TResult>?
    {
        static abstract TResult operator *(TSelf left, TOther right);
        static virtual TResult operator checked *(TSelf left, TOther right) => unchecked(left * right);
    }

    public interface IDivisionOperators<TSelf, TOther, TResult>
        where TSelf : IDivisionOperators<TSelf, TOther, TResult>?
    {
        static abstract TResult operator /(TSelf left, TOther right);
        static virtual TResult operator checked /(TSelf left, TOther right) => unchecked(left / right);
    }

    public interface IModulusOperators<TSelf, TOther, TResult>
        where TSelf : IModulusOperators<TSelf, TOther, TResult>?
    {
        static abstract TResult operator %(TSelf left, TOther right);
    }

    public interface IEqualityOperators<TSelf, TOther, TResult>
        where TSelf : IEqualityOperators<TSelf, TOther, TResult>?
    {
        static abstract TResult operator ==(TSelf left, TOther right);
        static abstract TResult operator !=(TSelf left, TOther right);
    }

    public interface IComparisonOperators<TSelf, TOther, TResult> : IEqualityOperators<TSelf, TOther, TResult>
        where TSelf : IComparisonOperators<TSelf, TOther, TResult>?
    {
        static abstract TResult operator <(TSelf left, TOther right);
        static abstract TResult operator >(TSelf left, TOther right);
        static abstract TResult operator <=(TSelf left, TOther right);
        static abstract TResult operator >=(TSelf left, TOther right);
    }

    public interface IShiftOperators<TSelf, TOther, TResult>
        where TSelf : IShiftOperators<TSelf, TOther, TResult>?
    {
        static abstract TResult operator <<(TSelf value, TOther shift);
        static abstract TResult operator >>(TSelf value, TOther shift);
        static abstract TResult operator >>>(TSelf value, TOther shift);
    }

    public interface IBitwiseOperators<TSelf, TOther, TResult>
        where TSelf : IBitwiseOperators<TSelf, TOther, TResult>?
    {
        static abstract TResult operator &(TSelf left, TOther right);
        static abstract TResult operator |(TSelf left, TOther right);
        static abstract TResult operator ^(TSelf left, TOther right);
        static abstract TResult operator ~(TSelf value);
    }

    public interface IAdditiveIdentity<TSelf, TResult> where TSelf : IAdditiveIdentity<TSelf, TResult>?
    {
        static abstract TResult AdditiveIdentity { get; }
    }

    public interface IMultiplicativeIdentity<TSelf, TResult> where TSelf : IMultiplicativeIdentity<TSelf, TResult>?
    {
        static abstract TResult MultiplicativeIdentity { get; }
    }

    public interface IMinMaxValue<TSelf> where TSelf : IMinMaxValue<TSelf>?
    {
        static abstract TSelf MinValue { get; }
        static abstract TSelf MaxValue { get; }
    }
}

namespace System
{
    public partial struct SByte : IMinMaxValue<sbyte>
    {
        static sbyte INumberBase<sbyte>.Zero => 0;
        static sbyte INumberBase<sbyte>.One => 1;
        public static sbyte CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<sbyte>.FromChecked(value) :
            unchecked((sbyte)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Checked));
        public static sbyte CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<sbyte>.FromSaturating(value) :
            unchecked((sbyte)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Saturating));
        public static sbyte CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<sbyte>.FromTruncating(value) :
            unchecked((sbyte)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Truncating));
        static int INumberBase<sbyte>.Radix => 2;
        static bool INumberBase<sbyte>.IsZero(sbyte value) => value == 0;
        static bool INumberBase<sbyte>.IsNegative(sbyte value) => value < 0;
        static sbyte IUnaryPlusOperators<sbyte, sbyte>.operator +(sbyte value) => value;
        static sbyte IUnaryNegationOperators<sbyte, sbyte>.operator -(sbyte value) => unchecked((sbyte)(-value));
        static sbyte IUnaryNegationOperators<sbyte, sbyte>.operator checked -(sbyte value) => checked((sbyte)(-value));
        static sbyte INumber<sbyte>.Min(sbyte x, sbyte y) => (sbyte)Math.Min(x, y);
        static sbyte INumber<sbyte>.Max(sbyte x, sbyte y) => (sbyte)Math.Max(x, y);
        static sbyte INumber<sbyte>.Clamp(sbyte value, sbyte min, sbyte max) => (sbyte)Math.Clamp(value, min, max);
        static sbyte IAdditionOperators<sbyte, sbyte, sbyte>.operator +(sbyte a, sbyte b) => unchecked((sbyte)(a + b));
        static sbyte IAdditionOperators<sbyte, sbyte, sbyte>.operator checked +(sbyte a, sbyte b) => checked((sbyte)(a + b));
        static sbyte ISubtractionOperators<sbyte, sbyte, sbyte>.operator -(sbyte a, sbyte b) => unchecked((sbyte)(a - b));
        static sbyte ISubtractionOperators<sbyte, sbyte, sbyte>.operator checked -(sbyte a, sbyte b) => checked((sbyte)(a - b));
        static sbyte IMultiplyOperators<sbyte, sbyte, sbyte>.operator *(sbyte a, sbyte b) => unchecked((sbyte)(a * b));
        static sbyte IMultiplyOperators<sbyte, sbyte, sbyte>.operator checked *(sbyte a, sbyte b) => checked((sbyte)(a * b));
        static sbyte IDivisionOperators<sbyte, sbyte, sbyte>.operator /(sbyte a, sbyte b) => unchecked((sbyte)(a / b));
        static sbyte IModulusOperators<sbyte, sbyte, sbyte>.operator %(sbyte a, sbyte b) => unchecked((sbyte)(a % b));
        static bool IEqualityOperators<sbyte, sbyte, bool>.operator ==(sbyte a, sbyte b) => a == b;
        static bool IEqualityOperators<sbyte, sbyte, bool>.operator !=(sbyte a, sbyte b) => a != b;
        static bool IComparisonOperators<sbyte, sbyte, bool>.operator <(sbyte a, sbyte b) => a < b;
        static bool IComparisonOperators<sbyte, sbyte, bool>.operator >(sbyte a, sbyte b) => a > b;
        static bool IComparisonOperators<sbyte, sbyte, bool>.operator <=(sbyte a, sbyte b) => a <= b;
        static bool IComparisonOperators<sbyte, sbyte, bool>.operator >=(sbyte a, sbyte b) => a >= b;
        static sbyte IShiftOperators<sbyte, int, sbyte>.operator <<(sbyte value, int shift) => unchecked((sbyte)(value << (shift & 7)));
        static sbyte IShiftOperators<sbyte, int, sbyte>.operator >>(sbyte value, int shift) => unchecked((sbyte)(value >> (shift & 7)));
        static sbyte IShiftOperators<sbyte, int, sbyte>.operator >>>(sbyte value, int shift) => unchecked((sbyte)((byte)value >>> (shift & 7)));
        static sbyte IBitwiseOperators<sbyte, sbyte, sbyte>.operator &(sbyte a, sbyte b) => unchecked((sbyte)(a & b));
        static sbyte IBitwiseOperators<sbyte, sbyte, sbyte>.operator |(sbyte a, sbyte b) => unchecked((sbyte)(a | b));
        static sbyte IBitwiseOperators<sbyte, sbyte, sbyte>.operator ^(sbyte a, sbyte b) => unchecked((sbyte)(a ^ b));
        static sbyte IBitwiseOperators<sbyte, sbyte, sbyte>.operator ~(sbyte value) => unchecked((sbyte)(~value));
        static sbyte IAdditiveIdentity<sbyte, sbyte>.AdditiveIdentity => 0;
        static sbyte IMultiplicativeIdentity<sbyte, sbyte>.MultiplicativeIdentity => 1;
        static sbyte IMinMaxValue<sbyte>.MinValue => MinValue;
        static sbyte IMinMaxValue<sbyte>.MaxValue => MaxValue;
    }

    public partial struct Byte : IMinMaxValue<byte>
    {
        static byte INumberBase<byte>.Zero => 0;
        static byte INumberBase<byte>.One => 1;
        public static byte CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<byte>.FromChecked(value) :
            unchecked((byte)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Checked));
        public static byte CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<byte>.FromSaturating(value) :
            unchecked((byte)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Saturating));
        public static byte CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<byte>.FromTruncating(value) :
            unchecked((byte)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Truncating));
        static int INumberBase<byte>.Radix => 2;
        static bool INumberBase<byte>.IsZero(byte value) => value == 0;
        static bool INumberBase<byte>.IsNegative(byte value) => false;
        static byte INumberBase<byte>.Abs(byte value) => value;
        static byte IUnaryPlusOperators<byte, byte>.operator +(byte value) => value;
        static byte IUnaryNegationOperators<byte, byte>.operator -(byte value) => unchecked((byte)(-value));
        static byte IUnaryNegationOperators<byte, byte>.operator checked -(byte value) => checked((byte)(-value));
        static byte INumber<byte>.Min(byte x, byte y) => (byte)Math.Min(x, y);
        static byte INumber<byte>.Max(byte x, byte y) => (byte)Math.Max(x, y);
        static byte INumber<byte>.Clamp(byte value, byte min, byte max) => (byte)Math.Clamp(value, min, max);
        static byte IAdditionOperators<byte, byte, byte>.operator +(byte a, byte b) => unchecked((byte)(a + b));
        static byte IAdditionOperators<byte, byte, byte>.operator checked +(byte a, byte b) => checked((byte)(a + b));
        static byte ISubtractionOperators<byte, byte, byte>.operator -(byte a, byte b) => unchecked((byte)(a - b));
        static byte ISubtractionOperators<byte, byte, byte>.operator checked -(byte a, byte b) => checked((byte)(a - b));
        static byte IMultiplyOperators<byte, byte, byte>.operator *(byte a, byte b) => unchecked((byte)(a * b));
        static byte IMultiplyOperators<byte, byte, byte>.operator checked *(byte a, byte b) => checked((byte)(a * b));
        static byte IDivisionOperators<byte, byte, byte>.operator /(byte a, byte b) => unchecked((byte)(a / b));
        static byte IModulusOperators<byte, byte, byte>.operator %(byte a, byte b) => unchecked((byte)(a % b));
        static bool IEqualityOperators<byte, byte, bool>.operator ==(byte a, byte b) => a == b;
        static bool IEqualityOperators<byte, byte, bool>.operator !=(byte a, byte b) => a != b;
        static bool IComparisonOperators<byte, byte, bool>.operator <(byte a, byte b) => a < b;
        static bool IComparisonOperators<byte, byte, bool>.operator >(byte a, byte b) => a > b;
        static bool IComparisonOperators<byte, byte, bool>.operator <=(byte a, byte b) => a <= b;
        static bool IComparisonOperators<byte, byte, bool>.operator >=(byte a, byte b) => a >= b;
        static byte IShiftOperators<byte, int, byte>.operator <<(byte value, int shift) => unchecked((byte)(value << (shift & 7)));
        static byte IShiftOperators<byte, int, byte>.operator >>(byte value, int shift) => unchecked((byte)(value >> (shift & 7)));
        static byte IShiftOperators<byte, int, byte>.operator >>>(byte value, int shift) => unchecked((byte)(value >>> (shift & 7)));
        static byte IBitwiseOperators<byte, byte, byte>.operator &(byte a, byte b) => unchecked((byte)(a & b));
        static byte IBitwiseOperators<byte, byte, byte>.operator |(byte a, byte b) => unchecked((byte)(a | b));
        static byte IBitwiseOperators<byte, byte, byte>.operator ^(byte a, byte b) => unchecked((byte)(a ^ b));
        static byte IBitwiseOperators<byte, byte, byte>.operator ~(byte value) => unchecked((byte)(~value));
        static byte IAdditiveIdentity<byte, byte>.AdditiveIdentity => 0;
        static byte IMultiplicativeIdentity<byte, byte>.MultiplicativeIdentity => 1;
        static byte IMinMaxValue<byte>.MinValue => MinValue;
        static byte IMinMaxValue<byte>.MaxValue => MaxValue;
    }

    public partial struct Int16 : IMinMaxValue<short>
    {
        static short INumberBase<short>.Zero => 0;
        static short INumberBase<short>.One => 1;
        public static short CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<short>.FromChecked(value) :
            unchecked((short)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Checked));
        public static short CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<short>.FromSaturating(value) :
            unchecked((short)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Saturating));
        public static short CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<short>.FromTruncating(value) :
            unchecked((short)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Truncating));
        static int INumberBase<short>.Radix => 2;
        static bool INumberBase<short>.IsZero(short value) => value == 0;
        static bool INumberBase<short>.IsNegative(short value) => value < 0;
        static short IUnaryPlusOperators<short, short>.operator +(short value) => value;
        static short IUnaryNegationOperators<short, short>.operator -(short value) => unchecked((short)(-value));
        static short IUnaryNegationOperators<short, short>.operator checked -(short value) => checked((short)(-value));
        static short INumber<short>.Min(short x, short y) => (short)Math.Min(x, y);
        static short INumber<short>.Max(short x, short y) => (short)Math.Max(x, y);
        static short INumber<short>.Clamp(short value, short min, short max) => (short)Math.Clamp(value, min, max);
        static short IAdditionOperators<short, short, short>.operator +(short a, short b) => unchecked((short)(a + b));
        static short IAdditionOperators<short, short, short>.operator checked +(short a, short b) => checked((short)(a + b));
        static short ISubtractionOperators<short, short, short>.operator -(short a, short b) => unchecked((short)(a - b));
        static short ISubtractionOperators<short, short, short>.operator checked -(short a, short b) => checked((short)(a - b));
        static short IMultiplyOperators<short, short, short>.operator *(short a, short b) => unchecked((short)(a * b));
        static short IMultiplyOperators<short, short, short>.operator checked *(short a, short b) => checked((short)(a * b));
        static short IDivisionOperators<short, short, short>.operator /(short a, short b) => unchecked((short)(a / b));
        static short IModulusOperators<short, short, short>.operator %(short a, short b) => unchecked((short)(a % b));
        static bool IEqualityOperators<short, short, bool>.operator ==(short a, short b) => a == b;
        static bool IEqualityOperators<short, short, bool>.operator !=(short a, short b) => a != b;
        static bool IComparisonOperators<short, short, bool>.operator <(short a, short b) => a < b;
        static bool IComparisonOperators<short, short, bool>.operator >(short a, short b) => a > b;
        static bool IComparisonOperators<short, short, bool>.operator <=(short a, short b) => a <= b;
        static bool IComparisonOperators<short, short, bool>.operator >=(short a, short b) => a >= b;
        static short IShiftOperators<short, int, short>.operator <<(short value, int shift) => unchecked((short)(value << (shift & 15)));
        static short IShiftOperators<short, int, short>.operator >>(short value, int shift) => unchecked((short)(value >> (shift & 15)));
        static short IShiftOperators<short, int, short>.operator >>>(short value, int shift) => unchecked((short)((ushort)value >>> (shift & 15)));
        static short IBitwiseOperators<short, short, short>.operator &(short a, short b) => unchecked((short)(a & b));
        static short IBitwiseOperators<short, short, short>.operator |(short a, short b) => unchecked((short)(a | b));
        static short IBitwiseOperators<short, short, short>.operator ^(short a, short b) => unchecked((short)(a ^ b));
        static short IBitwiseOperators<short, short, short>.operator ~(short value) => unchecked((short)(~value));
        static short IAdditiveIdentity<short, short>.AdditiveIdentity => 0;
        static short IMultiplicativeIdentity<short, short>.MultiplicativeIdentity => 1;
        static short IMinMaxValue<short>.MinValue => MinValue;
        static short IMinMaxValue<short>.MaxValue => MaxValue;
    }

    public partial struct UInt16 : IMinMaxValue<ushort>
    {
        static ushort INumberBase<ushort>.Zero => 0;
        static ushort INumberBase<ushort>.One => 1;
        public static ushort CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<ushort>.FromChecked(value) :
            unchecked((ushort)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Checked));
        public static ushort CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<ushort>.FromSaturating(value) :
            unchecked((ushort)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Saturating));
        public static ushort CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<ushort>.FromTruncating(value) :
            unchecked((ushort)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Truncating));
        static int INumberBase<ushort>.Radix => 2;
        static bool INumberBase<ushort>.IsZero(ushort value) => value == 0;
        static bool INumberBase<ushort>.IsNegative(ushort value) => false;
        static ushort INumberBase<ushort>.Abs(ushort value) => value;
        static ushort IUnaryPlusOperators<ushort, ushort>.operator +(ushort value) => value;
        static ushort IUnaryNegationOperators<ushort, ushort>.operator -(ushort value) => unchecked((ushort)(-value));
        static ushort IUnaryNegationOperators<ushort, ushort>.operator checked -(ushort value) => checked((ushort)(-value));
        static ushort INumber<ushort>.Min(ushort x, ushort y) => (ushort)Math.Min(x, y);
        static ushort INumber<ushort>.Max(ushort x, ushort y) => (ushort)Math.Max(x, y);
        static ushort INumber<ushort>.Clamp(ushort value, ushort min, ushort max) => (ushort)Math.Clamp(value, min, max);
        static ushort IAdditionOperators<ushort, ushort, ushort>.operator +(ushort a, ushort b) => unchecked((ushort)(a + b));
        static ushort IAdditionOperators<ushort, ushort, ushort>.operator checked +(ushort a, ushort b) => checked((ushort)(a + b));
        static ushort ISubtractionOperators<ushort, ushort, ushort>.operator -(ushort a, ushort b) => unchecked((ushort)(a - b));
        static ushort ISubtractionOperators<ushort, ushort, ushort>.operator checked -(ushort a, ushort b) => checked((ushort)(a - b));
        static ushort IMultiplyOperators<ushort, ushort, ushort>.operator *(ushort a, ushort b) => unchecked((ushort)(a * b));
        static ushort IMultiplyOperators<ushort, ushort, ushort>.operator checked *(ushort a, ushort b) => checked((ushort)(a * b));
        static ushort IDivisionOperators<ushort, ushort, ushort>.operator /(ushort a, ushort b) => unchecked((ushort)(a / b));
        static ushort IModulusOperators<ushort, ushort, ushort>.operator %(ushort a, ushort b) => unchecked((ushort)(a % b));
        static bool IEqualityOperators<ushort, ushort, bool>.operator ==(ushort a, ushort b) => a == b;
        static bool IEqualityOperators<ushort, ushort, bool>.operator !=(ushort a, ushort b) => a != b;
        static bool IComparisonOperators<ushort, ushort, bool>.operator <(ushort a, ushort b) => a < b;
        static bool IComparisonOperators<ushort, ushort, bool>.operator >(ushort a, ushort b) => a > b;
        static bool IComparisonOperators<ushort, ushort, bool>.operator <=(ushort a, ushort b) => a <= b;
        static bool IComparisonOperators<ushort, ushort, bool>.operator >=(ushort a, ushort b) => a >= b;
        static ushort IShiftOperators<ushort, int, ushort>.operator <<(ushort value, int shift) => unchecked((ushort)(value << (shift & 15)));
        static ushort IShiftOperators<ushort, int, ushort>.operator >>(ushort value, int shift) => unchecked((ushort)(value >> (shift & 15)));
        static ushort IShiftOperators<ushort, int, ushort>.operator >>>(ushort value, int shift) => unchecked((ushort)(value >>> (shift & 15)));
        static ushort IBitwiseOperators<ushort, ushort, ushort>.operator &(ushort a, ushort b) => unchecked((ushort)(a & b));
        static ushort IBitwiseOperators<ushort, ushort, ushort>.operator |(ushort a, ushort b) => unchecked((ushort)(a | b));
        static ushort IBitwiseOperators<ushort, ushort, ushort>.operator ^(ushort a, ushort b) => unchecked((ushort)(a ^ b));
        static ushort IBitwiseOperators<ushort, ushort, ushort>.operator ~(ushort value) => unchecked((ushort)(~value));
        static ushort IAdditiveIdentity<ushort, ushort>.AdditiveIdentity => 0;
        static ushort IMultiplicativeIdentity<ushort, ushort>.MultiplicativeIdentity => 1;
        static ushort IMinMaxValue<ushort>.MinValue => MinValue;
        static ushort IMinMaxValue<ushort>.MaxValue => MaxValue;
    }

    public partial struct Char : IMinMaxValue<char>
    {
        static char INumberBase<char>.Zero => (char)0;
        static char INumberBase<char>.One => (char)1;
        public static char CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<char>.FromChecked(value) :
            unchecked((char)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Checked));
        public static char CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<char>.FromSaturating(value) :
            unchecked((char)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Saturating));
        public static char CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<char>.FromTruncating(value) :
            unchecked((char)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Truncating));
        static int INumberBase<char>.Radix => 2;
        static bool INumberBase<char>.IsZero(char value) => value == 0;
        static bool INumberBase<char>.IsNegative(char value) => false;
        static char INumberBase<char>.Abs(char value) => value;
        static char IUnaryPlusOperators<char, char>.operator +(char value) => value;
        static char IUnaryNegationOperators<char, char>.operator -(char value) => unchecked((char)(-value));
        static char IUnaryNegationOperators<char, char>.operator checked -(char value) => checked((char)(-value));
        static char INumber<char>.Min(char x, char y) => (char)Math.Min(x, y);
        static char INumber<char>.Max(char x, char y) => (char)Math.Max(x, y);
        static char INumber<char>.Clamp(char value, char min, char max) => (char)Math.Clamp(value, min, max);
        static char IAdditionOperators<char, char, char>.operator +(char a, char b) => unchecked((char)(a + b));
        static char IAdditionOperators<char, char, char>.operator checked +(char a, char b) => checked((char)(a + b));
        static char ISubtractionOperators<char, char, char>.operator -(char a, char b) => unchecked((char)(a - b));
        static char ISubtractionOperators<char, char, char>.operator checked -(char a, char b) => checked((char)(a - b));
        static char IMultiplyOperators<char, char, char>.operator *(char a, char b) => unchecked((char)(a * b));
        static char IMultiplyOperators<char, char, char>.operator checked *(char a, char b) => checked((char)(a * b));
        static char IDivisionOperators<char, char, char>.operator /(char a, char b) => unchecked((char)(a / b));
        static char IModulusOperators<char, char, char>.operator %(char a, char b) => unchecked((char)(a % b));
        static bool IEqualityOperators<char, char, bool>.operator ==(char a, char b) => a == b;
        static bool IEqualityOperators<char, char, bool>.operator !=(char a, char b) => a != b;
        static bool IComparisonOperators<char, char, bool>.operator <(char a, char b) => a < b;
        static bool IComparisonOperators<char, char, bool>.operator >(char a, char b) => a > b;
        static bool IComparisonOperators<char, char, bool>.operator <=(char a, char b) => a <= b;
        static bool IComparisonOperators<char, char, bool>.operator >=(char a, char b) => a >= b;
        static char IShiftOperators<char, int, char>.operator <<(char value, int shift) => unchecked((char)(value << (shift & 15)));
        static char IShiftOperators<char, int, char>.operator >>(char value, int shift) => unchecked((char)(value >> (shift & 15)));
        static char IShiftOperators<char, int, char>.operator >>>(char value, int shift) => unchecked((char)(value >>> (shift & 15)));
        static char IBitwiseOperators<char, char, char>.operator &(char a, char b) => unchecked((char)(a & b));
        static char IBitwiseOperators<char, char, char>.operator |(char a, char b) => unchecked((char)(a | b));
        static char IBitwiseOperators<char, char, char>.operator ^(char a, char b) => unchecked((char)(a ^ b));
        static char IBitwiseOperators<char, char, char>.operator ~(char value) => unchecked((char)(~value));
        static char IAdditiveIdentity<char, char>.AdditiveIdentity => (char)0;
        static char IMultiplicativeIdentity<char, char>.MultiplicativeIdentity => (char)1;
        static char IMinMaxValue<char>.MinValue => MinValue;
        static char IMinMaxValue<char>.MaxValue => MaxValue;
    }

    public partial struct Int32 : IMinMaxValue<int>
    {
        static int INumberBase<int>.Zero => 0;
        static int INumberBase<int>.One => 1;
        public static int CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<int>.FromChecked(value) :
            unchecked((int)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Checked));
        public static int CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<int>.FromSaturating(value) :
            unchecked((int)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Saturating));
        public static int CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<int>.FromTruncating(value) :
            unchecked((int)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Truncating));
        static int INumberBase<int>.Radix => 2;
        static bool INumberBase<int>.IsZero(int value) => value == 0;
        static bool INumberBase<int>.IsNegative(int value) => value < 0;
        static int IUnaryPlusOperators<int, int>.operator +(int value) => value;
        static int IUnaryNegationOperators<int, int>.operator -(int value) => unchecked((int)(-value));
        static int IUnaryNegationOperators<int, int>.operator checked -(int value) => checked(-value);
        static int INumber<int>.Min(int x, int y) => Math.Min(x, y);
        static int INumber<int>.Max(int x, int y) => Math.Max(x, y);
        static int INumber<int>.Clamp(int value, int min, int max) => Math.Clamp(value, min, max);
        static int IAdditionOperators<int, int, int>.operator +(int a, int b) => a + b;
        static int IAdditionOperators<int, int, int>.operator checked +(int a, int b) => checked(a + b);
        static int ISubtractionOperators<int, int, int>.operator -(int a, int b) => a - b;
        static int ISubtractionOperators<int, int, int>.operator checked -(int a, int b) => checked(a - b);
        static int IMultiplyOperators<int, int, int>.operator *(int a, int b) => a * b;
        static int IMultiplyOperators<int, int, int>.operator checked *(int a, int b) => checked(a * b);
        static int IDivisionOperators<int, int, int>.operator /(int a, int b) => a / b;
        static int IModulusOperators<int, int, int>.operator %(int a, int b) => a % b;
        static bool IEqualityOperators<int, int, bool>.operator ==(int a, int b) => a == b;
        static bool IEqualityOperators<int, int, bool>.operator !=(int a, int b) => a != b;
        static bool IComparisonOperators<int, int, bool>.operator <(int a, int b) => a < b;
        static bool IComparisonOperators<int, int, bool>.operator >(int a, int b) => a > b;
        static bool IComparisonOperators<int, int, bool>.operator <=(int a, int b) => a <= b;
        static bool IComparisonOperators<int, int, bool>.operator >=(int a, int b) => a >= b;
        static int IShiftOperators<int, int, int>.operator <<(int value, int shift) => value << shift;
        static int IShiftOperators<int, int, int>.operator >>(int value, int shift) => value >> shift;
        static int IShiftOperators<int, int, int>.operator >>>(int value, int shift) => value >>> shift;
        static int IBitwiseOperators<int, int, int>.operator &(int a, int b) => a & b;
        static int IBitwiseOperators<int, int, int>.operator |(int a, int b) => a | b;
        static int IBitwiseOperators<int, int, int>.operator ^(int a, int b) => a ^ b;
        static int IBitwiseOperators<int, int, int>.operator ~(int value) => ~value;
        static int IAdditiveIdentity<int, int>.AdditiveIdentity => 0;
        static int IMultiplicativeIdentity<int, int>.MultiplicativeIdentity => 1;
        static int IMinMaxValue<int>.MinValue => MinValue;
        static int IMinMaxValue<int>.MaxValue => MaxValue;
    }

    public partial struct UInt32 : IMinMaxValue<uint>
    {
        static uint INumberBase<uint>.Zero => 0;
        static uint INumberBase<uint>.One => 1;
        public static uint CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<uint>.FromChecked(value) :
            unchecked((uint)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Checked));
        public static uint CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<uint>.FromSaturating(value) :
            unchecked((uint)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Saturating));
        public static uint CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<uint>.FromTruncating(value) :
            unchecked((uint)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Truncating));
        static int INumberBase<uint>.Radix => 2;
        static bool INumberBase<uint>.IsZero(uint value) => value == 0;
        static bool INumberBase<uint>.IsNegative(uint value) => false;
        static uint INumberBase<uint>.Abs(uint value) => value;
        static uint IUnaryPlusOperators<uint, uint>.operator +(uint value) => value;
        static uint IUnaryNegationOperators<uint, uint>.operator -(uint value) => unchecked((uint)(-value));
        static uint IUnaryNegationOperators<uint, uint>.operator checked -(uint value) => checked(0u - value);
        static uint INumber<uint>.Min(uint x, uint y) => Math.Min(x, y);
        static uint INumber<uint>.Max(uint x, uint y) => Math.Max(x, y);
        static uint INumber<uint>.Clamp(uint value, uint min, uint max) => Math.Clamp(value, min, max);
        static uint IAdditionOperators<uint, uint, uint>.operator +(uint a, uint b) => a + b;
        static uint IAdditionOperators<uint, uint, uint>.operator checked +(uint a, uint b) => checked(a + b);
        static uint ISubtractionOperators<uint, uint, uint>.operator -(uint a, uint b) => a - b;
        static uint ISubtractionOperators<uint, uint, uint>.operator checked -(uint a, uint b) => checked(a - b);
        static uint IMultiplyOperators<uint, uint, uint>.operator *(uint a, uint b) => a * b;
        static uint IMultiplyOperators<uint, uint, uint>.operator checked *(uint a, uint b) => checked(a * b);
        static uint IDivisionOperators<uint, uint, uint>.operator /(uint a, uint b) => a / b;
        static uint IModulusOperators<uint, uint, uint>.operator %(uint a, uint b) => a % b;
        static bool IEqualityOperators<uint, uint, bool>.operator ==(uint a, uint b) => a == b;
        static bool IEqualityOperators<uint, uint, bool>.operator !=(uint a, uint b) => a != b;
        static bool IComparisonOperators<uint, uint, bool>.operator <(uint a, uint b) => a < b;
        static bool IComparisonOperators<uint, uint, bool>.operator >(uint a, uint b) => a > b;
        static bool IComparisonOperators<uint, uint, bool>.operator <=(uint a, uint b) => a <= b;
        static bool IComparisonOperators<uint, uint, bool>.operator >=(uint a, uint b) => a >= b;
        static uint IShiftOperators<uint, int, uint>.operator <<(uint value, int shift) => value << shift;
        static uint IShiftOperators<uint, int, uint>.operator >>(uint value, int shift) => value >> shift;
        static uint IShiftOperators<uint, int, uint>.operator >>>(uint value, int shift) => value >>> shift;
        static uint IBitwiseOperators<uint, uint, uint>.operator &(uint a, uint b) => a & b;
        static uint IBitwiseOperators<uint, uint, uint>.operator |(uint a, uint b) => a | b;
        static uint IBitwiseOperators<uint, uint, uint>.operator ^(uint a, uint b) => a ^ b;
        static uint IBitwiseOperators<uint, uint, uint>.operator ~(uint value) => ~value;
        static uint IAdditiveIdentity<uint, uint>.AdditiveIdentity => 0;
        static uint IMultiplicativeIdentity<uint, uint>.MultiplicativeIdentity => 1;
        static uint IMinMaxValue<uint>.MinValue => MinValue;
        static uint IMinMaxValue<uint>.MaxValue => MaxValue;
    }

    public partial struct Int64 : IMinMaxValue<long>
    {
        static long INumberBase<long>.Zero => 0;
        static long INumberBase<long>.One => 1;
        public static long CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<long>.FromChecked(value) :
            unchecked((long)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Checked));
        public static long CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<long>.FromSaturating(value) :
            unchecked((long)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Saturating));
        public static long CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<long>.FromTruncating(value) :
            unchecked((long)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Truncating));
        static int INumberBase<long>.Radix => 2;
        static bool INumberBase<long>.IsZero(long value) => value == 0;
        static bool INumberBase<long>.IsNegative(long value) => value < 0;
        static long IUnaryPlusOperators<long, long>.operator +(long value) => value;
        static long IUnaryNegationOperators<long, long>.operator -(long value) => unchecked((long)(-value));
        static long IUnaryNegationOperators<long, long>.operator checked -(long value) => checked(-value);
        static long INumber<long>.Min(long x, long y) => Math.Min(x, y);
        static long INumber<long>.Max(long x, long y) => Math.Max(x, y);
        static long INumber<long>.Clamp(long value, long min, long max) => Math.Clamp(value, min, max);
        static long IAdditionOperators<long, long, long>.operator +(long a, long b) => a + b;
        static long IAdditionOperators<long, long, long>.operator checked +(long a, long b) => checked(a + b);
        static long ISubtractionOperators<long, long, long>.operator -(long a, long b) => a - b;
        static long ISubtractionOperators<long, long, long>.operator checked -(long a, long b) => checked(a - b);
        static long IMultiplyOperators<long, long, long>.operator *(long a, long b) => a * b;
        static long IMultiplyOperators<long, long, long>.operator checked *(long a, long b) => checked(a * b);
        static long IDivisionOperators<long, long, long>.operator /(long a, long b) => a / b;
        static long IModulusOperators<long, long, long>.operator %(long a, long b) => a % b;
        static bool IEqualityOperators<long, long, bool>.operator ==(long a, long b) => a == b;
        static bool IEqualityOperators<long, long, bool>.operator !=(long a, long b) => a != b;
        static bool IComparisonOperators<long, long, bool>.operator <(long a, long b) => a < b;
        static bool IComparisonOperators<long, long, bool>.operator >(long a, long b) => a > b;
        static bool IComparisonOperators<long, long, bool>.operator <=(long a, long b) => a <= b;
        static bool IComparisonOperators<long, long, bool>.operator >=(long a, long b) => a >= b;
        static long IShiftOperators<long, int, long>.operator <<(long value, int shift) => value << shift;
        static long IShiftOperators<long, int, long>.operator >>(long value, int shift) => value >> shift;
        static long IShiftOperators<long, int, long>.operator >>>(long value, int shift) => value >>> shift;
        static long IBitwiseOperators<long, long, long>.operator &(long a, long b) => a & b;
        static long IBitwiseOperators<long, long, long>.operator |(long a, long b) => a | b;
        static long IBitwiseOperators<long, long, long>.operator ^(long a, long b) => a ^ b;
        static long IBitwiseOperators<long, long, long>.operator ~(long value) => ~value;
        static long IAdditiveIdentity<long, long>.AdditiveIdentity => 0;
        static long IMultiplicativeIdentity<long, long>.MultiplicativeIdentity => 1;
        static long IMinMaxValue<long>.MinValue => MinValue;
        static long IMinMaxValue<long>.MaxValue => MaxValue;
    }

    public partial struct UInt64 : IMinMaxValue<ulong>
    {
        static ulong INumberBase<ulong>.Zero => 0;
        static ulong INumberBase<ulong>.One => 1;
        public static ulong CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<ulong>.FromChecked(value) :
            unchecked((ulong)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Checked));
        public static ulong CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<ulong>.FromSaturating(value) :
            unchecked((ulong)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Saturating));
        public static ulong CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<ulong>.FromTruncating(value) :
            unchecked((ulong)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Truncating));
        static int INumberBase<ulong>.Radix => 2;
        static bool INumberBase<ulong>.IsZero(ulong value) => value == 0;
        static bool INumberBase<ulong>.IsNegative(ulong value) => false;
        static ulong INumberBase<ulong>.Abs(ulong value) => value;
        static ulong IUnaryPlusOperators<ulong, ulong>.operator +(ulong value) => value;
        static ulong IUnaryNegationOperators<ulong, ulong>.operator -(ulong value) => unchecked((ulong)(0UL - value));
        static ulong IUnaryNegationOperators<ulong, ulong>.operator checked -(ulong value) => checked(0UL - value);
        static ulong INumber<ulong>.Min(ulong x, ulong y) => Math.Min(x, y);
        static ulong INumber<ulong>.Max(ulong x, ulong y) => Math.Max(x, y);
        static ulong INumber<ulong>.Clamp(ulong value, ulong min, ulong max) => Math.Clamp(value, min, max);
        static ulong IAdditionOperators<ulong, ulong, ulong>.operator +(ulong a, ulong b) => a + b;
        static ulong IAdditionOperators<ulong, ulong, ulong>.operator checked +(ulong a, ulong b) => checked(a + b);
        static ulong ISubtractionOperators<ulong, ulong, ulong>.operator -(ulong a, ulong b) => a - b;
        static ulong ISubtractionOperators<ulong, ulong, ulong>.operator checked -(ulong a, ulong b) => checked(a - b);
        static ulong IMultiplyOperators<ulong, ulong, ulong>.operator *(ulong a, ulong b) => a * b;
        static ulong IMultiplyOperators<ulong, ulong, ulong>.operator checked *(ulong a, ulong b) => checked(a * b);
        static ulong IDivisionOperators<ulong, ulong, ulong>.operator /(ulong a, ulong b) => a / b;
        static ulong IModulusOperators<ulong, ulong, ulong>.operator %(ulong a, ulong b) => a % b;
        static bool IEqualityOperators<ulong, ulong, bool>.operator ==(ulong a, ulong b) => a == b;
        static bool IEqualityOperators<ulong, ulong, bool>.operator !=(ulong a, ulong b) => a != b;
        static bool IComparisonOperators<ulong, ulong, bool>.operator <(ulong a, ulong b) => a < b;
        static bool IComparisonOperators<ulong, ulong, bool>.operator >(ulong a, ulong b) => a > b;
        static bool IComparisonOperators<ulong, ulong, bool>.operator <=(ulong a, ulong b) => a <= b;
        static bool IComparisonOperators<ulong, ulong, bool>.operator >=(ulong a, ulong b) => a >= b;
        static ulong IShiftOperators<ulong, int, ulong>.operator <<(ulong value, int shift) => value << shift;
        static ulong IShiftOperators<ulong, int, ulong>.operator >>(ulong value, int shift) => value >> shift;
        static ulong IShiftOperators<ulong, int, ulong>.operator >>>(ulong value, int shift) => value >>> shift;
        static ulong IBitwiseOperators<ulong, ulong, ulong>.operator &(ulong a, ulong b) => a & b;
        static ulong IBitwiseOperators<ulong, ulong, ulong>.operator |(ulong a, ulong b) => a | b;
        static ulong IBitwiseOperators<ulong, ulong, ulong>.operator ^(ulong a, ulong b) => a ^ b;
        static ulong IBitwiseOperators<ulong, ulong, ulong>.operator ~(ulong value) => ~value;
        static ulong IAdditiveIdentity<ulong, ulong>.AdditiveIdentity => 0;
        static ulong IMultiplicativeIdentity<ulong, ulong>.MultiplicativeIdentity => 1;
        static ulong IMinMaxValue<ulong>.MinValue => MinValue;
        static ulong IMinMaxValue<ulong>.MaxValue => MaxValue;
    }

    public partial struct IntPtr : IMinMaxValue<nint>
    {
        static nint INumberBase<nint>.Zero => 0;
        static nint INumberBase<nint>.One => 1;
        public static nint CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<nint>.FromChecked(value) :
            unchecked((nint)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Checked));
        public static nint CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<nint>.FromSaturating(value) :
            unchecked((nint)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Saturating));
        public static nint CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<nint>.FromTruncating(value) :
            unchecked((nint)NumberConversion.Integer(value, (long)MinValue, (ulong)MaxValue, Conversion.Truncating));
        static int INumberBase<nint>.Radix => 2;
        static bool INumberBase<nint>.IsZero(nint value) => value == 0;
        static bool INumberBase<nint>.IsNegative(nint value) => value < 0;
        static nint IUnaryPlusOperators<nint, nint>.operator +(nint value) => value;
        static nint IUnaryNegationOperators<nint, nint>.operator -(nint value) => unchecked((nint)(-value));
        static nint IUnaryNegationOperators<nint, nint>.operator checked -(nint value) => checked(-value);
        static nint INumber<nint>.Clamp(nint value, nint min, nint max) => min > max ? throw new ArgumentException() : value < min ? min : value > max ? max : value;
        static nint IAdditionOperators<nint, nint, nint>.operator +(nint a, nint b) => a + b;
        static nint IAdditionOperators<nint, nint, nint>.operator checked +(nint a, nint b) => checked(a + b);
        static nint ISubtractionOperators<nint, nint, nint>.operator -(nint a, nint b) => a - b;
        static nint ISubtractionOperators<nint, nint, nint>.operator checked -(nint a, nint b) => checked(a - b);
        static nint IMultiplyOperators<nint, nint, nint>.operator *(nint a, nint b) => a * b;
        static nint IMultiplyOperators<nint, nint, nint>.operator checked *(nint a, nint b) => checked(a * b);
        static nint IDivisionOperators<nint, nint, nint>.operator /(nint a, nint b) => a / b;
        static nint IModulusOperators<nint, nint, nint>.operator %(nint a, nint b) => a % b;
        static bool IEqualityOperators<nint, nint, bool>.operator ==(nint a, nint b) => a == b;
        static bool IEqualityOperators<nint, nint, bool>.operator !=(nint a, nint b) => a != b;
        static bool IComparisonOperators<nint, nint, bool>.operator <(nint a, nint b) => a < b;
        static bool IComparisonOperators<nint, nint, bool>.operator >(nint a, nint b) => a > b;
        static bool IComparisonOperators<nint, nint, bool>.operator <=(nint a, nint b) => a <= b;
        static bool IComparisonOperators<nint, nint, bool>.operator >=(nint a, nint b) => a >= b;
        static nint IShiftOperators<nint, int, nint>.operator <<(nint value, int shift) => value << shift;
        static nint IShiftOperators<nint, int, nint>.operator >>(nint value, int shift) => value >> shift;
        static nint IShiftOperators<nint, int, nint>.operator >>>(nint value, int shift) => value >>> shift;
        static nint IBitwiseOperators<nint, nint, nint>.operator &(nint a, nint b) => a & b;
        static nint IBitwiseOperators<nint, nint, nint>.operator |(nint a, nint b) => a | b;
        static nint IBitwiseOperators<nint, nint, nint>.operator ^(nint a, nint b) => a ^ b;
        static nint IBitwiseOperators<nint, nint, nint>.operator ~(nint value) => ~value;
        static nint IAdditiveIdentity<nint, nint>.AdditiveIdentity => 0;
        static nint IMultiplicativeIdentity<nint, nint>.MultiplicativeIdentity => 1;
        static nint IMinMaxValue<nint>.MinValue => MinValue;
        static nint IMinMaxValue<nint>.MaxValue => MaxValue;
    }

    public partial struct UIntPtr : IMinMaxValue<nuint>
    {
        static nuint INumberBase<nuint>.Zero => 0;
        static nuint INumberBase<nuint>.One => 1;
        public static nuint CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<nuint>.FromChecked(value) :
            unchecked((nuint)NumberConversion.Integer(value, 0, (ulong)~(nuint)0, Conversion.Checked));
        public static nuint CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<nuint>.FromSaturating(value) :
            unchecked((nuint)NumberConversion.Integer(value, 0, (ulong)~(nuint)0, Conversion.Saturating));
        public static nuint CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<nuint>.FromTruncating(value) :
            unchecked((nuint)NumberConversion.Integer(value, 0, (ulong)~(nuint)0, Conversion.Truncating));
        static int INumberBase<nuint>.Radix => 2;
        static bool INumberBase<nuint>.IsZero(nuint value) => value == 0;
        static bool INumberBase<nuint>.IsNegative(nuint value) => false;
        static nuint INumberBase<nuint>.Abs(nuint value) => value;
        static nuint IUnaryPlusOperators<nuint, nuint>.operator +(nuint value) => value;
        static nuint IUnaryNegationOperators<nuint, nuint>.operator -(nuint value) => unchecked((nuint)((nuint)0 - value));
        static nuint IUnaryNegationOperators<nuint, nuint>.operator checked -(nuint value) => checked((nuint)0 - value);
        static nuint INumber<nuint>.Min(nuint x, nuint y) => Math.Min(x, y);
        static nuint INumber<nuint>.Max(nuint x, nuint y) => Math.Max(x, y);
        static nuint INumber<nuint>.Clamp(nuint value, nuint min, nuint max) => min > max ? throw new ArgumentException() : value < min ? min : value > max ? max : value;
        static nuint IAdditionOperators<nuint, nuint, nuint>.operator +(nuint a, nuint b) => a + b;
        static nuint IAdditionOperators<nuint, nuint, nuint>.operator checked +(nuint a, nuint b) => checked(a + b);
        static nuint ISubtractionOperators<nuint, nuint, nuint>.operator -(nuint a, nuint b) => a - b;
        static nuint ISubtractionOperators<nuint, nuint, nuint>.operator checked -(nuint a, nuint b) => checked(a - b);
        static nuint IMultiplyOperators<nuint, nuint, nuint>.operator *(nuint a, nuint b) => a * b;
        static nuint IMultiplyOperators<nuint, nuint, nuint>.operator checked *(nuint a, nuint b) => checked(a * b);
        static nuint IDivisionOperators<nuint, nuint, nuint>.operator /(nuint a, nuint b) => a / b;
        static nuint IModulusOperators<nuint, nuint, nuint>.operator %(nuint a, nuint b) => a % b;
        static bool IEqualityOperators<nuint, nuint, bool>.operator ==(nuint a, nuint b) => a == b;
        static bool IEqualityOperators<nuint, nuint, bool>.operator !=(nuint a, nuint b) => a != b;
        static bool IComparisonOperators<nuint, nuint, bool>.operator <(nuint a, nuint b) => a < b;
        static bool IComparisonOperators<nuint, nuint, bool>.operator >(nuint a, nuint b) => a > b;
        static bool IComparisonOperators<nuint, nuint, bool>.operator <=(nuint a, nuint b) => a <= b;
        static bool IComparisonOperators<nuint, nuint, bool>.operator >=(nuint a, nuint b) => a >= b;
        static nuint IShiftOperators<nuint, int, nuint>.operator <<(nuint value, int shift) => value << shift;
        static nuint IShiftOperators<nuint, int, nuint>.operator >>(nuint value, int shift) => value >> shift;
        static nuint IShiftOperators<nuint, int, nuint>.operator >>>(nuint value, int shift) => value >>> shift;
        static nuint IBitwiseOperators<nuint, nuint, nuint>.operator &(nuint a, nuint b) => a & b;
        static nuint IBitwiseOperators<nuint, nuint, nuint>.operator |(nuint a, nuint b) => a | b;
        static nuint IBitwiseOperators<nuint, nuint, nuint>.operator ^(nuint a, nuint b) => a ^ b;
        static nuint IBitwiseOperators<nuint, nuint, nuint>.operator ~(nuint value) => ~value;
        static nuint IAdditiveIdentity<nuint, nuint>.AdditiveIdentity => 0;
        static nuint IMultiplicativeIdentity<nuint, nuint>.MultiplicativeIdentity => 1;
        public static nuint MinValue => 0;
        public static nuint MaxValue => ~(nuint)0;
    }

    public partial struct Single : INumber<float>, IMinMaxValue<float>
    {
        static float INumberBase<float>.Zero => 0;
        static float INumberBase<float>.One => 1;
        public static float CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<float>.FromChecked(value) :
            NumberConversion.Single(value);
        public static float CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<float>.FromSaturating(value) :
            NumberConversion.Single(value);
        public static float CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<float>.FromTruncating(value) :
            NumberConversion.Single(value);
        static int INumberBase<float>.Radix => 2;
        static bool INumberBase<float>.IsZero(float value) => value == 0;
        static float INumberBase<float>.Abs(float value) => Math.Abs(value);
        static float IUnaryPlusOperators<float, float>.operator +(float value) => value;
        static float IUnaryNegationOperators<float, float>.operator -(float value) => unchecked((float)(-value));
        static float INumber<float>.Min(float x, float y) => Math.Min(x, y);
        static float INumber<float>.Max(float x, float y) => Math.Max(x, y);
        public static float MaxNative(float x, float y) => x > y ? x : y;
        public static float MinNative(float x, float y) => x < y ? x : y;
        public static float ClampNative(float value, float min, float max) =>
            NumberBounds.ClampNative(value, min, max);
        static float INumber<float>.Clamp(float value, float min, float max) =>
            // Unlike Math.Clamp, looks at NaN bounds and the sign of zero.
            min > max ? Math.Clamp(value, min, max) : Math.Min(Math.Max(value, min), max);
        static float IAdditionOperators<float, float, float>.operator +(float a, float b) => a + b;
        static float ISubtractionOperators<float, float, float>.operator -(float a, float b) => a - b;
        static float IMultiplyOperators<float, float, float>.operator *(float a, float b) => a * b;
        static float IDivisionOperators<float, float, float>.operator /(float a, float b) => a / b;
        static float IModulusOperators<float, float, float>.operator %(float a, float b) => a % b;
        static bool IEqualityOperators<float, float, bool>.operator ==(float a, float b) => a == b;
        static bool IEqualityOperators<float, float, bool>.operator !=(float a, float b) => a != b;
        static bool IComparisonOperators<float, float, bool>.operator <(float a, float b) => a < b;
        static bool IComparisonOperators<float, float, bool>.operator >(float a, float b) => a > b;
        static bool IComparisonOperators<float, float, bool>.operator <=(float a, float b) => a <= b;
        static bool IComparisonOperators<float, float, bool>.operator >=(float a, float b) => a >= b;
        static float IAdditiveIdentity<float, float>.AdditiveIdentity => 0;
        static float IMultiplicativeIdentity<float, float>.MultiplicativeIdentity => 1;
        static float IMinMaxValue<float>.MinValue => MinValue;
        static float IMinMaxValue<float>.MaxValue => MaxValue;
    }

    public partial struct Double : INumber<double>, IMinMaxValue<double>
    {
        static double INumberBase<double>.Zero => 0;
        static double INumberBase<double>.One => 1;
        public static double CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<double>.FromChecked(value) :
            NumberConversion.Double(value);
        public static double CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<double>.FromSaturating(value) :
            NumberConversion.Double(value);
        public static double CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<double>.FromTruncating(value) :
            NumberConversion.Double(value);
        static int INumberBase<double>.Radix => 2;
        static bool INumberBase<double>.IsZero(double value) => value == 0;
        static double INumberBase<double>.Abs(double value) => Math.Abs(value);
        static double IUnaryPlusOperators<double, double>.operator +(double value) => value;
        static double IUnaryNegationOperators<double, double>.operator -(double value) => unchecked((double)(-value));
        static double INumber<double>.Min(double x, double y) => Math.Min(x, y);
        static double INumber<double>.Max(double x, double y) => Math.Max(x, y);
        public static double MaxNative(double x, double y) => x > y ? x : y;
        public static double MinNative(double x, double y) => x < y ? x : y;
        public static double ClampNative(double value, double min, double max) =>
            NumberBounds.ClampNative(value, min, max);
        static double INumber<double>.Clamp(double value, double min, double max) =>
            // Unlike Math.Clamp, looks at NaN bounds and the sign of zero.
            min > max ? Math.Clamp(value, min, max) : Math.Min(Math.Max(value, min), max);
        static double IAdditionOperators<double, double, double>.operator +(double a, double b) => a + b;
        static double ISubtractionOperators<double, double, double>.operator -(double a, double b) => a - b;
        static double IMultiplyOperators<double, double, double>.operator *(double a, double b) => a * b;
        static double IDivisionOperators<double, double, double>.operator /(double a, double b) => a / b;
        static double IModulusOperators<double, double, double>.operator %(double a, double b) => a % b;
        static bool IEqualityOperators<double, double, bool>.operator ==(double a, double b) => a == b;
        static bool IEqualityOperators<double, double, bool>.operator !=(double a, double b) => a != b;
        static bool IComparisonOperators<double, double, bool>.operator <(double a, double b) => a < b;
        static bool IComparisonOperators<double, double, bool>.operator >(double a, double b) => a > b;
        static bool IComparisonOperators<double, double, bool>.operator <=(double a, double b) => a <= b;
        static bool IComparisonOperators<double, double, bool>.operator >=(double a, double b) => a >= b;
        static double IAdditiveIdentity<double, double>.AdditiveIdentity => 0;
        static double IMultiplicativeIdentity<double, double>.MultiplicativeIdentity => 1;
        static double IMinMaxValue<double>.MinValue => MinValue;
        static double IMinMaxValue<double>.MaxValue => MaxValue;
    }

    public partial struct Decimal : INumber<decimal>, IMinMaxValue<decimal>
    {
        static decimal INumberBase<decimal>.Zero => 0;
        static decimal INumberBase<decimal>.One => 1;
        public static decimal CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<decimal>.FromChecked(value) :
            NumberConversion.DecimalValue(value, Conversion.Checked);
        public static decimal CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<decimal>.FromSaturating(value) :
            NumberConversion.DecimalValue(value, Conversion.Saturating);
        public static decimal CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<decimal>.FromTruncating(value) :
            NumberConversion.DecimalValue(value, Conversion.Truncating);
        static int INumberBase<decimal>.Radix => 10;
        static bool INumberBase<decimal>.IsZero(decimal value) => value == 0;
        static decimal IAdditiveIdentity<decimal, decimal>.AdditiveIdentity => 0;
        static decimal IMultiplicativeIdentity<decimal, decimal>.MultiplicativeIdentity => 1;
        static decimal IMinMaxValue<decimal>.MinValue => MinValue;
        static decimal IMinMaxValue<decimal>.MaxValue => MaxValue;
    }

    public partial struct Half : INumber<Half>, IMinMaxValue<Half>
    {
        public static Half CreateChecked<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<Half>.FromChecked(value) :
            NumberConversion.HalfValue(value);
        public static Half CreateSaturating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<Half>.FromSaturating(value) :
            NumberConversion.HalfValue(value);
        public static Half CreateTruncating<T>(T value) where T : INumberBase<T> =>
            !T.IsBuiltIn ? INumberBase<Half>.FromTruncating(value) :
            NumberConversion.HalfValue(value);
        static int INumberBase<Half>.Radix => 2;
        static bool INumberBase<Half>.IsZero(Half value) => value == Zero;
        static Half IAdditiveIdentity<Half, Half>.AdditiveIdentity => Zero;
        static Half IMultiplicativeIdentity<Half, Half>.MultiplicativeIdentity => One;
        public static Half MaxNative(Half x, Half y) => x > y ? x : y;
        public static Half MinNative(Half x, Half y) => x < y ? x : y;
        public static Half ClampNative(Half value, Half min, Half max) =>
            NumberBounds.ClampNative(value, min, max);
        static Half INumber<Half>.Clamp(Half value, Half min, Half max) =>
            min > max ? throw new ArgumentException() : Half.Min(Half.Max(value, min), max);
    }
}
