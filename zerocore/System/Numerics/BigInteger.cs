using System.Globalization;

namespace System.Numerics;

/// <summary>Signed arbitrary-precision integers, in little-endian groups of nine decimal digits.</summary>
public readonly partial struct BigInteger : INumber<BigInteger>, IComparable
{
    static int INumberBase<BigInteger>.Radix => 2;
    static bool INumberBase<BigInteger>.IsZero(BigInteger value) => value.IsZero;
    public static bool IsNegative(BigInteger value) => value.Sign < 0;
    public static BigInteger CopySign(BigInteger value, BigInteger sign) =>
        IsNegative(value) == IsNegative(sign) ? value : -value;
    static BigInteger IAdditiveIdentity<BigInteger, BigInteger>.AdditiveIdentity => Zero;
    static BigInteger IMultiplicativeIdentity<BigInteger, BigInteger>.MultiplicativeIdentity => One;
    public static BigInteger Min(BigInteger left, BigInteger right) => left <= right ? left : right;
    public static BigInteger Max(BigInteger left, BigInteger right) => left >= right ? left : right;
    public static BigInteger Clamp(BigInteger value, BigInteger min, BigInteger max) =>
        min > max ? throw new ArgumentException() : value < min ? min : value > max ? max : value;

    private const uint Radix = 1000000000;
    private readonly uint[]? _digits;
    private readonly int _length;
    public int Sign { get; }
    public bool IsZero => Sign == 0;
    public bool IsOne => Sign == 1 && _length == 1 && _digits![0] == 1;
    public bool IsEven => IsZero || (_digits![0] & 1) == 0;
    public static BigInteger Zero => default;
    public static BigInteger One { get; } = new(1);
    public static BigInteger MinusOne { get; } = -One;

    private BigInteger(int sign, uint[] digits)
    {
        int n = digits.Length;
        while (n > 0 && digits[n - 1] == 0) n--;
        Sign = n == 0 ? 0 : sign;
        _digits = n == 0 ? null : digits;
        _length = n;
    }
    public BigInteger(int value) : this((long)value) { }
    public BigInteger(uint value) : this((ulong)value) { }
    public BigInteger(long value) : this(value < 0 ? unchecked(0UL - (ulong)value) : (ulong)value)
    {
        if (value < 0) Sign = -1;
    }
    public BigInteger(ulong value)
    {
        if (value == 0) { this = default; return; }
        Sign = 1;
        _length = value < Radix ? 1 : value / Radix < Radix ? 2 : 3;
        _digits = new uint[_length];
        for (int i = 0; i < _length; i++, value /= Radix) _digits[i] = (uint)(value % Radix);
    }
    public static implicit operator BigInteger(int value) => new(value);
    public static implicit operator BigInteger(uint value) => new(value);
    public static implicit operator BigInteger(long value) => new(value);
    public static implicit operator BigInteger(ulong value) => new(value);
    public static explicit operator int(BigInteger value) => checked((int)(long)value);
    public static explicit operator long(BigInteger value)
    {
        long result = 0;
        for (int i = value._length - 1; i >= 0; i--)
            result = checked(result * Radix + (long)value.Sign * value._digits![i]);
        return result;
    }

    private uint Digit(int i) => i < _length ? _digits![i] : 0;
    private static int Magnitude(BigInteger a, BigInteger b)
    {
        if (a._length != b._length) return a._length.CompareTo(b._length);
        for (int i = a._length - 1; i >= 0; i--)
            if (a.Digit(i) != b.Digit(i)) return a.Digit(i) < b.Digit(i) ? -1 : 1;
        return 0;
    }
    public static int Compare(BigInteger left, BigInteger right) => left.CompareTo(right);
    public int CompareTo(object? obj) => obj == null ? 1 :
        obj is BigInteger other ? CompareTo(other) : throw new ArgumentException();
    public int CompareTo(BigInteger other) => Sign == other.Sign ?
        Sign * Magnitude(this, other) : Sign.CompareTo(other.Sign);
    public bool Equals(BigInteger other) => CompareTo(other) == 0;
    public override bool Equals(object? obj) => obj is BigInteger n && Equals(n);
    public override int GetHashCode()
    {
        int hash = Sign;
        for (int i = 0; i < _length; i++) hash = unchecked(31 * hash + (int)Digit(i));
        return hash;
    }
    public static bool operator ==(BigInteger a, BigInteger b) => a.Equals(b);
    public static bool operator !=(BigInteger a, BigInteger b) => !a.Equals(b);
    public static bool operator <(BigInteger a, BigInteger b) => a.CompareTo(b) < 0;
    public static bool operator >(BigInteger a, BigInteger b) => a.CompareTo(b) > 0;
    public static bool operator <=(BigInteger a, BigInteger b) => a.CompareTo(b) <= 0;
    public static bool operator >=(BigInteger a, BigInteger b) => a.CompareTo(b) >= 0;
    public static BigInteger MaxMagnitude(BigInteger x, BigInteger y)
    {
        int order = Magnitude(x, y);
        return order == 0 ? (x.Sign < 0 ? y : x) : order > 0 ? x : y;
    }
    public static BigInteger MinMagnitude(BigInteger x, BigInteger y)
    {
        int order = Magnitude(x, y);
        return order == 0 ? (x.Sign < 0 ? x : y) : order < 0 ? x : y;
    }
    public static BigInteger Abs(BigInteger value) => value.Sign < 0 ? -value : value;
    public static BigInteger Negate(BigInteger value) => -value;
    public static BigInteger Add(BigInteger left, BigInteger right) => left + right;
    public static BigInteger Subtract(BigInteger left, BigInteger right) => left - right;
    public static BigInteger Multiply(BigInteger left, BigInteger right) => left * right;
    public static BigInteger Divide(BigInteger dividend, BigInteger divisor) => dividend / divisor;
    public static BigInteger Remainder(BigInteger dividend, BigInteger divisor) => dividend % divisor;
    public static BigInteger operator +(BigInteger value) => value;
    public static BigInteger operator -(BigInteger value) =>
        value.IsZero ? value : new BigInteger(-value.Sign, value._digits!);
    public static BigInteger operator ++(BigInteger value) => value + One;
    public static BigInteger operator --(BigInteger value) => value - One;
    public static BigInteger operator -(BigInteger a, BigInteger b) => a + (-b);
    public static BigInteger operator +(BigInteger a, BigInteger b)
    {
        if (a.IsZero) return b;
        if (b.IsZero) return a;
        if (Magnitude(a, b) < 0) return b + a;
        bool add = a.Sign == b.Sign;
        uint[] result = new uint[checked(a._length + (add ? 1 : 0))];
        int carry = 0;
        for (int i = 0; i < a._length; i++)
        {
            int n = (int)a.Digit(i) + (add ? (int)b.Digit(i) : -(int)b.Digit(i)) + carry;
            carry = n < 0 ? -1 : n >= Radix ? 1 : 0;
            result[i] = (uint)(n - carry * (int)Radix);
        }
        if (add) result[a._length] = (uint)carry;
        return new(a.Sign, result);
    }

    public static BigInteger operator *(BigInteger a, BigInteger b)
    {
        if (a.IsZero || b.IsZero) return Zero;
        uint[] result = new uint[checked(a._length + b._length)];
        for (int i = 0; i < a._length; i++)
        {
            ulong carry = 0;
            for (int j = 0; j < b._length; j++)
            {
                ulong n = (ulong)a.Digit(i) * b.Digit(j) + carry + result[i + j];
                result[i + j] = (uint)(n % Radix);
                carry = n / Radix;
            }
            result[i + b._length] = (uint)carry;
        }
        return new(a.Sign * b.Sign, result);
    }

    public static BigInteger GreatestCommonDivisor(BigInteger left, BigInteger right)
    {
        left = Abs(left);
        right = Abs(right);
        while (!right.IsZero) (left, right) = (right, left % right);
        return left;
    }

    public static BigInteger ModPow(BigInteger value, BigInteger exponent, BigInteger modulus)
    {
        if (exponent.Sign < 0) throw new ArgumentOutOfRangeException(nameof(exponent));
        BigInteger result = One % modulus;
        if (exponent.IsZero || result.IsZero) return result;
        value %= modulus;
        // Read the exponent once, without constructing successively smaller integers.
        int size = exponent._length;
        Span<uint> words = size <= 64 ? stackalloc uint[size] : new uint[size];
        exponent.WriteWords(words);
        int last = size - 1;
        while (words[last] == 0) last--;
        for (int i = 0; i <= last; i++)
        {
            uint word = words[i];
            for (int bit = 0; bit < 32; bit++)
            {
                if ((word & 1) != 0) result = result * value % modulus;
                word >>= 1;
                if (i == last && word == 0) return result;
                value = value * value % modulus;
            }
        }
        return result;
    }

    public static double Log(BigInteger value) => Log(value, Math.E);
    public static double Log10(BigInteger value) => Log(value, 10);
    public static double Log(BigInteger value, double baseValue)
    {
        if (value.Sign < 0) return double.NaN;
        if (value._length <= 2) return Math.Log(value.AsDouble(), baseValue);
        // Keep the leading three limbs and apply the remaining scale in
        // log space. Even a number too large for double has a finite log.
        int i = value._length - 3;
        double head = ((double)value._digits![i + 2] * Radix + value._digits[i + 1]) * Radix + value._digits[i];
        return Math.Log(head, baseValue) + i * Math.Log(Radix, baseValue);
    }

    public static BigInteger Pow(BigInteger value, int exponent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(exponent);
        BigInteger result = One;
        while (exponent > 0)
        {
            if ((exponent & 1) != 0) result *= value;
            exponent >>= 1;
            if (exponent != 0) value *= value;
        }
        return result;
    }

    public static BigInteger operator /(BigInteger a, BigInteger b) => DivRem(a, b, out _);
    public static BigInteger operator %(BigInteger a, BigInteger b)
    {
        DivRem(a, b, out BigInteger remainder);
        return remainder;
    }

    // Long division. Find each quotient digit by comparing multiples of
    // the divisor with the current window. Reuse the same scratch space.
    public static BigInteger DivRem(BigInteger dividend, BigInteger divisor, out BigInteger remainder)
    {
        if (divisor.IsZero) throw new DivideByZeroException();
        if (Magnitude(dividend, divisor) < 0) { remainder = dividend; return Zero; }
        int width = divisor._length;
        uint[] quotient = new uint[dividend._length - width + 1];
        uint[] rest = new uint[dividend._length + 1];
        new ReadOnlySpan<uint>(dividend._digits, 0, dividend._length).CopyTo(rest);
        Span<uint> product = width < 64 ? stackalloc uint[width + 1] : new uint[width + 1];
        for (int i = quotient.Length - 1; i >= 0; i--)
        {
            uint low = 0, high = Radix;
            while (high - low > 1)
            {
                uint mid = low + (high - low) / 2;
                Scale(divisor, mid, product);
                int j = width;
                while (j >= 0 && product[j] == rest[i + j]) j--;
                if (j < 0 || product[j] < rest[i + j]) low = mid;
                else high = mid;
            }
            quotient[i] = low;
            Scale(divisor, low, product);
            int borrow = 0;
            for (int j = 0; j <= width; j++)
            {
                int n = (int)rest[i + j] - (int)product[j] - borrow;
                borrow = n < 0 ? 1 : 0;
                rest[i + j] = (uint)(n + borrow * (int)Radix);
            }
        }
        remainder = new(dividend.Sign, rest);
        return new(dividend.Sign * divisor.Sign, quotient);
    }

    private static void Scale(BigInteger value, uint factor, Span<uint> product)
    {
        ulong carry = 0;
        for (int i = 0; i < value._length; i++)
        {
            ulong n = (ulong)value.Digit(i) * factor + carry;
            product[i] = (uint)(n % Radix);
            carry = n / Radix;
        }
        product[value._length] = (uint)carry;
    }

    public static BigInteger Parse(string value, IFormatProvider? provider = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Parse(Number.AsSpan(value), provider);
    }
    public static BigInteger Parse(ReadOnlySpan<char> value, IFormatProvider? provider = null) =>
        TryParse(value, provider, out var result) ? result : throw new FormatException();
    public static bool TryParse(string? value, out BigInteger result) => TryParse(value, null, out result);
    public static bool TryParse(string? value, IFormatProvider? provider, out BigInteger result) =>
        TryParse(Number.AsSpan(value), provider, out result);
    public static bool TryParse(ReadOnlySpan<char> value, out BigInteger result) => TryParse(value, null, out result);
    public static bool TryParse(ReadOnlySpan<char> value, IFormatProvider? provider, out BigInteger result) =>
        TryReadNumber(value, NumberStyles.Integer, provider, false, out result);

    public override string ToString() => ToString((IFormatProvider?)null);
    public unsafe string ToString(IFormatProvider? provider)
    {
        if (IsZero) return "0";
        string sign = Sign < 0 ? NumberFormatInfo.GetInstance(provider).NegativeSign : "";
        int size = checked(_length * 9 + sign.Length);
        char* stack = stackalloc char[128];
        char* heap = size <= 128 ? null : (char*)System.Runtime.HeldMemory.Alloc(size, sizeof(char));
        var chars = new Span<char>(heap == null ? stack : heap, size);
        int pos = size;
        for (int i = 0; i < _length; i++)
        {
            uint n = Digit(i);
            for (int j = 0; j < 9; j++)
            {
                chars[--pos] = (char)('0' + n % 10);
                n /= 10;
                if (i == _length - 1 && n == 0) break;
            }
        }
        pos -= sign.Length;
        Number.AsSpan(sign).CopyTo(chars.Slice(pos));
        string text = new string(chars.Slice(pos));
        System.Runtime.HeldMemory.Free(heap);
        return text;
    }
}
