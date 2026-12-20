// decimal for zero mode: .NET's layout and results (a 96-bit integer, a sign
// and a power of ten from 0 to 28 that divides it), without .NET's code.
// Arithmetic works on 32-bit limbs in stack buffers, so nothing allocates and
// 32-bit targets need no 128-bit support. Results round half to even, as
// .NET's do; scales, signs of zero and trailing zeros follow .NET's rules,
// checked against .NET by fuzzing every operation (scripts/decimal-fuzz).
#nullable enable annotations
using System.Globalization;
using System.Runtime.InteropServices;

namespace System
{
    public readonly unsafe partial struct Decimal : IEquatable<Decimal>, IComparable<Decimal>, IComparable, ISpanFormattable, IKeepsNoArgument
    {
        private const int SignMask = unchecked((int)0x80000000);
        private const int ScaleShift = 16;
        private const int MaxScale = 28;

        // .NET's field order: the flags (sign and scale), then the top 32 bits
        // of the integer, then the low 64.
        private readonly int _flags;
        private readonly uint _hi32;
        private readonly ulong _lo64;

        public static readonly Decimal Zero = default;
        public static readonly Decimal One = new Decimal(1);
        public static readonly Decimal MinusOne = new Decimal(-1);
        public static readonly Decimal MaxValue = new Decimal(-1, -1, -1, false, 0);
        public static readonly Decimal MinValue = new Decimal(-1, -1, -1, true, 0);

        public Decimal(int lo, int mid, int hi, bool isNegative, byte scale)
        {
            if (scale > MaxScale)
                throw new ArgumentOutOfRangeException(nameof(scale));
            _lo64 = (uint)lo | ((ulong)(uint)mid << 32);
            _hi32 = (uint)hi;
            _flags = (scale << ScaleShift) | (isNegative ? SignMask : 0);
        }

        public Decimal(int value) : this((long)value) { }

        public Decimal(uint value) : this((ulong)value) { }

        public Decimal(long value)
        {
            _hi32 = 0;
            if (value >= 0)
            {
                _lo64 = (ulong)value;
                _flags = 0;
            }
            else
            {
                _lo64 = (ulong)(-(value + 1)) + 1;
                _flags = SignMask;
            }
        }

        public Decimal(ulong value)
        {
            _lo64 = value;
            _hi32 = 0;
            _flags = 0;
        }

        public Decimal(double value) => this = FromDouble(value);

        // From the four ints GetBits gives.
        public Decimal(int[] bits) : this(new ReadOnlySpan<int>(bits ?? throw new ArgumentNullException(nameof(bits)))) { }

        public Decimal(ReadOnlySpan<int> bits)
        {
            if (bits.Length != 4 || !IsValidFlags(bits[3]))
                throw new ArgumentException("Decimal constructor requires an array or span of four valid decimal bytes.");
            _lo64 = (uint)bits[0] | ((ulong)(uint)bits[1] << 32);
            _hi32 = (uint)bits[2];
            _flags = bits[3];
        }

        // Only the sign and a scale of at most 28.
        private static bool IsValidFlags(int flags) =>
            (flags & ~(SignMask | (0xFF << ScaleShift))) == 0 && (uint)(flags & (0xFF << ScaleShift)) <= (MaxScale << ScaleShift);

        public Decimal(float value) => this = FromSingle(value);

        private Decimal(ulong lo64, uint hi32, int scale, bool negative)
        {
            _lo64 = lo64;
            _hi32 = hi32;
            _flags = (scale << ScaleShift) | (negative ? SignMask : 0);
        }

        public byte Scale => (byte)(_flags >> ScaleShift);

        private bool Negative => _flags < 0;

        private bool IsZero => _lo64 == 0 && _hi32 == 0;

        // ---- limbs ---------------------------------------------------------

        private void Load(Span<uint> limbs)
        {
            limbs.Clear();
            limbs[0] = (uint)_lo64;
            limbs[1] = (uint)(_lo64 >> 32);
            limbs[2] = _hi32;
        }

        private static bool Fits96(ReadOnlySpan<uint> x)
        {
            for (int i = 3; i < x.Length; i++)
                if (x[i] != 0)
                    return false;
            return true;
        }

        private static bool IsZeroLimbs(ReadOnlySpan<uint> x)
        {
            for (int i = 0; i < x.Length; i++)
                if (x[i] != 0)
                    return false;
            return true;
        }

        // x = x * m + add; false when the result doesn't fit x.
        private static bool MulAdd(Span<uint> x, uint m, uint add)
        {
            ulong carry = add;
            for (int i = 0; i < x.Length; i++)
            {
                ulong t = (ulong)x[i] * m + carry;
                x[i] = (uint)t;
                carry = t >> 32;
            }
            return carry == 0;
        }

        // x = x / d, returning the remainder.
        private static uint DivSmall(Span<uint> x, uint d)
        {
            ulong rem = 0;
            for (int i = x.Length - 1; i >= 0; i--)
            {
                ulong t = (rem << 32) | x[i];
                x[i] = (uint)(t / d);
                rem = t % d;
            }
            return (uint)rem;
        }

        private static int Compare(ReadOnlySpan<uint> x, ReadOnlySpan<uint> y)
        {
            for (int i = x.Length - 1; i >= 0; i--)
            {
                if (x[i] != y[i])
                    return x[i] < y[i] ? -1 : 1;
            }
            return 0;
        }

        private static void Add(Span<uint> x, ReadOnlySpan<uint> y)
        {
            ulong carry = 0;
            for (int i = 0; i < x.Length; i++)
            {
                ulong t = (ulong)x[i] + y[i] + carry;
                x[i] = (uint)t;
                carry = t >> 32;
            }
        }

        // x = x - y, for x >= y.
        private static void Sub(Span<uint> x, ReadOnlySpan<uint> y)
        {
            long borrow = 0;
            for (int i = 0; i < x.Length; i++)
            {
                long t = (long)x[i] - y[i] - borrow;
                x[i] = (uint)t;
                borrow = t < 0 ? 1 : 0;
            }
        }

        private static void ShiftLeft1(Span<uint> x, uint bit)
        {
            for (int i = 0; i < x.Length; i++)
            {
                uint top = x[i] >> 31;
                x[i] = (x[i] << 1) | bit;
                bit = top;
            }
        }

        // Divides x by 10 `count` times, rounding the result half to even over
        // everything dropped; lowers scale by count.
        private static void DropDigits(Span<uint> x, int count)
        {
            bool sticky = false;
            uint last = 0;
            for (int i = 0; i < count; i++)
            {
                if (last != 0)
                    sticky = true;
                last = DivSmall(x, 10);
            }
            if (last > 5 || (last == 5 && (sticky || (x[0] & 1) != 0)))
                MulAdd(x, 1, 1);
        }

        // The result of an operation: rounded, once, to a scale of at most 28
        // and an integer that fits 96 bits; OverflowException when even a
        // scale of 0 doesn't fit.
        private static Decimal Result(Span<uint> x, int scale, bool negative)
        {
            if (!TryResult(x, scale, negative, out Decimal result))
                throw new OverflowException("Value was either too large or too small for a Decimal.");
            return result;
        }

        // False when it doesn't fit (nothing can be caught in zero mode, so
        // parsing asks rather than catches).
        private static bool TryResult(Span<uint> x, int scale, bool negative, out Decimal result)
        {
            result = Zero;
            if (scale > MaxScale + 80)
            {
                // Every digit goes (an integer here has at most 77 digits).
                result = new Decimal(0, 0, MaxScale, negative);
                return true;
            }
            int drop = scale > MaxScale ? scale - MaxScale : 0;
            if (drop > 0 || !Fits96(x))
            {
                Span<uint> t = stackalloc uint[x.Length];
                x.CopyTo(t);
                for (int i = 0; i < drop; i++)
                    DivSmall(t, 10);
                while (!Fits96(t))
                {
                    DivSmall(t, 10);
                    drop++;
                }
                if (drop > scale)
                    return false;
                DropDigits(x, drop);
                scale -= drop;
                // Rounding up can carry past 96 bits: 2^96 ends in 6, so one
                // more digit rounds the same as from the exact value.
                if (!Fits96(x))
                {
                    if (scale == 0)
                        return false;
                    DropDigits(x, 1);
                    scale--;
                }
            }
            result = new Decimal(x[0] | ((ulong)x[1] << 32), x[2], scale, negative);
            return true;
        }

        // ---- arithmetic ----------------------------------------------------

        public static Decimal Add(Decimal a, Decimal b) => AddSub(a, b, false);

        public static Decimal Subtract(Decimal a, Decimal b) => AddSub(a, b, true);

        private static Decimal AddSub(Decimal a, Decimal b, bool subtract)
        {
            bool aNeg = a.Negative, bNeg = b.Negative ^ subtract;
            // As .NET's: the operand with the smaller scale (the first if
            // they're even) is the one scaled up. When it is zero, the result
            // is the other operand as it is, sign and scale; when the two
            // cancel, the zero has its sign.
            bool aFirst = a.Scale <= b.Scale;
            if (a.Scale != b.Scale && (aFirst ? a.IsZero : b.IsZero))
                return aFirst ? new Decimal(b._lo64, b._hi32, b.Scale, bNeg) : a;
            int scale = Math.Max(a.Scale, b.Scale);
            Span<uint> x = stackalloc uint[7];
            Span<uint> y = stackalloc uint[7];
            a.Load(x);
            b.Load(y);
            for (int i = a.Scale; i < scale; i++)
                MulAdd(x, 10, 0);
            for (int i = b.Scale; i < scale; i++)
                MulAdd(y, 10, 0);
            bool negative;
            if (aNeg == bNeg)
            {
                Add(x, y);
                negative = aNeg;
            }
            else
            {
                int c = Compare(x, y);
                if (c > 0)
                {
                    Sub(x, y);
                    negative = aNeg;
                }
                else if (c < 0)
                {
                    Sub(y, x);
                    y.CopyTo(x);
                    negative = bNeg;
                }
                else
                {
                    // Equal and opposite: 1 - 1.000 is 0.000, 1.000 - 1 is
                    // -0.000.
                    x.Clear();
                    negative = aFirst ? aNeg : bNeg;
                }
            }
            return Result(x, scale, negative);
        }

        public static Decimal Multiply(Decimal a, Decimal b)
        {
            Span<uint> x = stackalloc uint[3];
            Span<uint> y = stackalloc uint[3];
            a.Load(x);
            b.Load(y);
            Span<uint> p = stackalloc uint[7];
            p.Clear();
            for (int i = 0; i < 3; i++)
            {
                ulong carry = 0;
                for (int j = 0; j < 3; j++)
                {
                    ulong t = (ulong)x[i] * y[j] + p[i + j] + carry;
                    p[i + j] = (uint)t;
                    carry = t >> 32;
                }
                p[i + 3] = (uint)carry;
            }
            // .NET's two cases for a zero: with both operands under 2^32, a
            // scale above 47 can only round to 0, which is plain 0; with a
            // larger operand, an exact zero product is plain 0. Other zeros
            // keep their sign and scale.
            int scale = a.Scale + b.Scale;
            bool small = a._hi32 == 0 && (a._lo64 >> 32) == 0 && b._hi32 == 0 && (b._lo64 >> 32) == 0;
            if (small ? scale > MaxScale + 19 : IsZeroLimbs(p))
                return Zero;
            return Result(p, scale, a.Negative != b.Negative);
        }

        // q = x / y and r = x % y, bit by bit (y is at most 96 bits).
        private static void DivRem(ReadOnlySpan<uint> x, ReadOnlySpan<uint> y, Span<uint> q, Span<uint> r)
        {
            q.Clear();
            r.Clear();
            for (int bit = x.Length * 32 - 1; bit >= 0; bit--)
            {
                ShiftLeft1(r, (x[bit >> 5] >> (bit & 31)) & 1);
                ShiftLeft1(q, 0);
                if (Compare(r, y) >= 0)
                {
                    Sub(r, y);
                    q[0] |= 1;
                }
            }
        }

        public static Decimal Divide(Decimal a, Decimal b)
        {
            if (b.IsZero)
                throw new DivideByZeroException("Attempted to divide by zero.");
            Span<uint> x = stackalloc uint[4];
            Span<uint> y = stackalloc uint[4];
            a.Load(x);
            b.Load(y);
            Span<uint> q = stackalloc uint[4];
            Span<uint> r = stackalloc uint[4];
            DivRem(x, y, q, r);
            int scale = a.Scale - b.Scale;
            // A quotient that isn't exact at the natural scale loses its
            // trailing zeros at the end, as .NET's does (10/4 is 2.5, while
            // 1.00/1 stays 1.00).
            bool unscale = !IsZeroLimbs(r);
            Span<uint> nq = stackalloc uint[4];
            Span<uint> t = stackalloc uint[4];
            Span<uint> digit = stackalloc uint[4];
            Span<uint> rem = stackalloc uint[4];
            // One more digit of the quotient: (q, r) for x * 10 / y.
            while (scale < 0 || (!IsZeroLimbs(r) && scale < MaxScale))
            {
                q.CopyTo(nq);
                if (!MulAdd(nq, 10, 0))
                    break;
                r.CopyTo(t);
                MulAdd(t, 10, 0);
                DivRem(t, y, digit, rem);
                Add(nq, digit);
                if (!Fits96(nq))
                    break;
                nq.CopyTo(q);
                rem.CopyTo(r);
                scale++;
            }
            if (scale < 0)
                throw new OverflowException("Value was either too large or too small for a Decimal.");
            if (!IsZeroLimbs(r))
            {
                // Round half to even on the remainder.
                r.CopyTo(t);
                ShiftLeft1(t, 0);
                int c = Compare(t, y);
                if (c > 0 || (c == 0 && (q[0] & 1) != 0))
                    MulAdd(q, 1, 1);
            }
            Decimal result = Result(q, scale, a.Negative != b.Negative);
            return unscale ? WithoutTrailingZeros(result) : result;
        }

        private static Decimal WithoutTrailingZeros(Decimal d)
        {
            Span<uint> x = stackalloc uint[3];
            Span<uint> t = stackalloc uint[3];
            d.Load(x);
            int scale = d.Scale;
            while (scale > 0)
            {
                x.CopyTo(t);
                if (DivSmall(t, 10) != 0)
                    break;
                t.CopyTo(x);
                scale--;
            }
            return new Decimal(x[0] | ((ulong)x[1] << 32), x[2], scale, d.Negative);
        }

        // The sign is the dividend's. As .NET's: 0 % x and |a| < |b| give a
        // unchanged, |a| = |b| gives zero at the larger scale.
        public static Decimal Remainder(Decimal a, Decimal b)
        {
            if (b.IsZero)
                throw new DivideByZeroException("Attempted to divide by zero.");
            if (a.IsZero)
                return a;
            int c = Compare(Abs(a), Abs(b));
            if (c < 0)
                return a;
            int scale = Math.Max(a.Scale, b.Scale);
            if (c == 0)
                return new Decimal(0, 0, scale, a.Negative);
            Span<uint> x = stackalloc uint[7];
            Span<uint> y = stackalloc uint[7];
            a.Load(x);
            b.Load(y);
            for (int i = a.Scale; i < scale; i++)
                MulAdd(x, 10, 0);
            for (int i = b.Scale; i < scale; i++)
                MulAdd(y, 10, 0);
            Span<uint> q = stackalloc uint[7];
            Span<uint> r = stackalloc uint[7];
            DivRem(x, y, q, r);
            return Result(r, scale, a.Negative);
        }

        public static Decimal Negate(Decimal d) => new Decimal(d._lo64, d._hi32, d.Scale, !d.Negative);

        public static Decimal Abs(Decimal d) => new Decimal(d._lo64, d._hi32, d.Scale, false);

        public static int Compare(Decimal a, Decimal b)
        {
            bool aZero = a.IsZero, bZero = b.IsZero;
            if (aZero && bZero)
                return 0;
            bool aNeg = a.Negative && !aZero, bNeg = b.Negative && !bZero;
            if (aNeg != bNeg)
                return aNeg ? -1 : 1;
            int scale = Math.Max(a.Scale, b.Scale);
            Span<uint> x = stackalloc uint[7];
            Span<uint> y = stackalloc uint[7];
            a.Load(x);
            b.Load(y);
            for (int i = a.Scale; i < scale; i++)
                MulAdd(x, 10, 0);
            for (int i = b.Scale; i < scale; i++)
                MulAdd(y, 10, 0);
            int c = Compare(x, y);
            return aNeg ? -c : c;
        }

        // ---- rounding ------------------------------------------------------

        // Drops the fractional digits, rounding as `mode` says: 0 toward zero,
        // 1 half to even, 2 half away from zero, 3 toward negative infinity,
        // 4 toward positive infinity.
        private static Decimal RoundTo(Decimal d, int decimals, int mode)
        {
            int scale = d.Scale;
            if (scale <= decimals)
                return d;
            Span<uint> x = stackalloc uint[3];
            d.Load(x);
            bool sticky = false;
            uint last = 0;
            for (int i = decimals; i < scale; i++)
            {
                if (last != 0)
                    sticky = true;
                last = DivSmall(x, 10);
            }
            bool inexact = last != 0 || sticky;
            bool up = mode switch
            {
                1 => last > 5 || (last == 5 && (sticky || (x[0] & 1) != 0)),
                2 => last >= 5,
                3 => inexact && d.Negative,
                4 => inexact && !d.Negative,
                _ => false,
            };
            if (up)
                MulAdd(x, 1, 1);
            return new Decimal(x[0] | ((ulong)x[1] << 32), x[2], decimals, d.Negative);
        }

        public static Decimal Truncate(Decimal d) => RoundTo(d, 0, 0);

        public static Decimal Floor(Decimal d) => RoundTo(d, 0, 3);

        public static Decimal Ceiling(Decimal d) => RoundTo(d, 0, 4);

        public static Decimal Round(Decimal d) => RoundTo(d, 0, 1);

        public static Decimal Round(Decimal d, int decimals) => Round(d, decimals, MidpointRounding.ToEven);

        public static Decimal Round(Decimal d, MidpointRounding mode) => Round(d, 0, mode);

        public static Decimal Round(Decimal d, int decimals, MidpointRounding mode)
        {
            if ((uint)decimals > MaxScale)
                throw new ArgumentOutOfRangeException(nameof(decimals), "Decimal can only round to between 0 and 28 digits of precision.");
            int how = mode switch
            {
                MidpointRounding.ToEven => 1,
                MidpointRounding.AwayFromZero => 2,
                MidpointRounding.ToZero => 0,
                MidpointRounding.ToNegativeInfinity => 3,
                MidpointRounding.ToPositiveInfinity => 4,
                _ => throw Math.InvalidRounding(mode),
            };
            return RoundTo(d, decimals, how);
        }

        // ---- conversions ---------------------------------------------------

        public static implicit operator Decimal(int value) => new Decimal(value);
        public static implicit operator Decimal(uint value) => new Decimal(value);
        public static implicit operator Decimal(long value) => new Decimal(value);
        public static implicit operator Decimal(ulong value) => new Decimal(value);
        public static implicit operator Decimal(short value) => new Decimal(value);
        public static implicit operator Decimal(ushort value) => new Decimal(value);
        public static implicit operator Decimal(sbyte value) => new Decimal(value);
        public static implicit operator Decimal(byte value) => new Decimal(value);
        public static implicit operator Decimal(char value) => new Decimal(value);
        public static explicit operator Decimal(double value) => new Decimal(value);
        public static explicit operator Decimal(float value) => new Decimal(value);

        // The integer part, or OverflowException if it doesn't fit.
        private static bool IntegerPart(Decimal d, out ulong magnitude)
        {
            Decimal t = Truncate(d);
            magnitude = t._lo64;
            return t._hi32 == 0;
        }

        public static explicit operator long(Decimal value)
        {
            if (!IntegerPart(value, out ulong m) || (value.Negative ? m > 0x8000000000000000UL : m > long.MaxValue))
                throw new OverflowException("Value was either too large or too small for an Int64.");
            return value.Negative ? (long)(0 - m) : (long)m;
        }

        public static explicit operator ulong(Decimal value)
        {
            if (!IntegerPart(value, out ulong m) || (value.Negative && m != 0))
                throw new OverflowException("Value was either too large or too small for a UInt64.");
            return m;
        }

        public static explicit operator int(Decimal value)
        {
            const string message = "Value was either too large or too small for an Int32.";
            long v = ToInt64Checked(value, message);
            if (v < int.MinValue || v > int.MaxValue)
                throw new OverflowException(message);
            return (int)v;
        }

        public static explicit operator uint(Decimal value)
        {
            const string message = "Value was either too large or too small for a UInt32.";
            long v = ToInt64Checked(value, message);
            if (v < 0 || v > uint.MaxValue)
                throw new OverflowException(message);
            return (uint)v;
        }

        public static explicit operator short(Decimal value)
        {
            const string message = "Value was either too large or too small for an Int16.";
            long v = ToInt64Checked(value, message);
            if (v < short.MinValue || v > short.MaxValue)
                throw new OverflowException(message);
            return (short)v;
        }

        public static explicit operator ushort(Decimal value)
        {
            const string message = "Value was either too large or too small for a UInt16.";
            long v = ToInt64Checked(value, message);
            if (v < 0 || v > ushort.MaxValue)
                throw new OverflowException(message);
            return (ushort)v;
        }

        public static explicit operator sbyte(Decimal value)
        {
            const string message = "Value was either too large or too small for a signed byte.";
            long v = ToInt64Checked(value, message);
            if (v < sbyte.MinValue || v > sbyte.MaxValue)
                throw new OverflowException(message);
            return (sbyte)v;
        }

        public static explicit operator byte(Decimal value)
        {
            const string message = "Value was either too large or too small for an unsigned byte.";
            long v = ToInt64Checked(value, message);
            if (v < 0 || v > byte.MaxValue)
                throw new OverflowException(message);
            return (byte)v;
        }

        public static explicit operator char(Decimal value)
        {
            const string message = "Value was either too large or too small for a character.";
            long v = ToInt64Checked(value, message);
            if (v < 0 || v > char.MaxValue)
                throw new OverflowException(message);
            return (char)v;
        }

        // The integer part as a long, or OverflowException with the message of
        // the type asked for.
        private static long ToInt64Checked(Decimal value, string message)
        {
            if (!IntegerPart(value, out ulong m) || m > 0x8000000000000000UL)
                throw new OverflowException(message);
            return value.Negative ? (long)(0 - m) : (long)m;
        }

        // Correctly rounded, as .NET 11's: the nearest double (float) to the
        // decimal's value.
        public static explicit operator double(Decimal value)
        {
            ulong bits = Number.DecimalToFloat(value._lo64, value._hi32, value.Scale, Number.DoubleFormat);
            double d = BitConverter.Int64BitsToDouble((long)bits);
            return value.Negative ? -d : d;
        }

        public static explicit operator float(Decimal value)
        {
            ulong bits = Number.DecimalToFloat(value._lo64, value._hi32, value.Scale, Number.SingleFormat);
            float f = BitConverter.Int32BitsToSingle((int)bits);
            return value.Negative ? -f : f;
        }

        // As .NET 11's: the exact value of the double or float, rounded once
        // (half to even) to the largest scale, at most 28, whose integer fits 96
        // bits. So (decimal)1.23 is 1.2299999999999999822364316060, the double
        // nearest 1.23. Zero, and anything that rounds to it, is plain 0.
        private static Decimal FromDouble(double value)
        {
            ulong bits = (ulong)BitConverter.DoubleToInt64Bits(value);
            int biased = (int)((bits >> 52) & 0x7FF);
            if (biased == 0x7FF)
                throw new OverflowException("Value was either too large or too small for a Decimal.");
            ulong m = bits & 0xFFFFFFFFFFFFFUL;
            int exponent = biased == 0 ? -1074 : biased - 1075;
            if (biased != 0)
                m |= 1UL << 52;
            return FromBinary(m, exponent, (long)bits < 0);
        }

        private static Decimal FromSingle(float value)
        {
            uint bits = (uint)BitConverter.SingleToInt32Bits(value);
            int biased = (int)((bits >> 23) & 0xFF);
            if (biased == 0xFF)
                throw new OverflowException("Value was either too large or too small for a Decimal.");
            ulong m = bits & 0x7FFFFFu;
            int exponent = biased == 0 ? -149 : biased - 150;
            if (biased != 0)
                m |= 1UL << 23;
            return FromBinary(m, exponent, (int)bits < 0);
        }

        // m * 2^exponent.
        private static Decimal FromBinary(ulong m, int exponent, bool negative)
        {
            if (m == 0)
                return Zero;
            while ((m & 1) == 0)
            {
                m >>= 1;
                exponent++;
            }
            Span<uint> x = stackalloc uint[4];
            if (exponent >= 0)
            {
                // An integer: m shifted, if it fits 96 bits.
                int length = 64;
                while ((m >> (length - 1)) == 0)
                    length--;
                if (length + exponent > 96)
                    throw new OverflowException("Value was either too large or too small for a Decimal.");
                x.Clear();
                x[0] = (uint)m;
                x[1] = (uint)(m >> 32);
                for (int i = 0; i < exponent; i++)
                    ShiftLeft1(x, 0);
                return new Decimal(x[0] | ((ulong)x[1] << 32), x[2], 0, negative);
            }
            // (m * 5^k) / 10^k, k = -exponent: at scale s that is
            // m * 5^s / 2^(k - s), rounded.
            int k = -exponent;
            int scale = k < MaxScale ? k : MaxScale;
            while (true)
            {
                x.Clear();
                x[0] = (uint)m;
                x[1] = (uint)(m >> 32);
                for (int i = 0; i < scale; i++)
                    MulAdd(x, 5, 0);
                ShiftRightEven(x, k - scale);
                if (x[3] == 0)
                    break;
                scale--;
            }
            if (IsZeroLimbs(x))
                return Zero;
            return new Decimal(x[0] | ((ulong)x[1] << 32), x[2], scale, negative);
        }

        // x = x / 2^shift, rounded half to even (x is 4 limbs).
        private static void ShiftRightEven(Span<uint> x, int shift)
        {
            if (shift == 0)
                return;
            if (shift > 128)
            {
                x.Clear();
                return;
            }
            bool half = ((x[(shift - 1) >> 5] >> ((shift - 1) & 31)) & 1) != 0;
            bool sticky = false;
            for (int b = 0; b < shift - 1 && !sticky; b++)
                sticky = ((x[b >> 5] >> (b & 31)) & 1) != 0;
            int words = shift >> 5, bitsLeft = shift & 31;
            for (int i = 0; i < 4; i++)
            {
                int from = i + words;
                uint lo = from < 4 ? x[from] : 0;
                uint hi = from + 1 < 4 ? x[from + 1] : 0;
                x[i] = bitsLeft == 0 ? lo : (lo >> bitsLeft) | (hi << (32 - bitsLeft));
            }
            if (half && (sticky || (x[0] & 1) != 0))
                MulAdd(x, 1, 1);
        }

        // ---- text ----------------------------------------------------------

        // All the digits, trailing zeros too: 1.50m is "1.50". Formats round
        // half away from zero: 2.675m.ToString("F2") is "2.68".
        public override string ToString() => ToString((string?)null);
        public string ToString(string? format) => ToString(format, null);
        public string ToString(string? format, IFormatProvider? provider) => Number.DecimalToString(_lo64, _hi32, Scale, Negative, format, provider);
        public string ToString(IFormatProvider? provider) => ToString(null, provider);
        public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
            Number.TryFormatDecimal(_lo64, _hi32, Scale, Negative, destination, out charsWritten, format, provider);

        // Text in the provider's symbols (the current culture's by default),
        // read as .NET's Parse reads it: NumberStyles.Number unless a style is
        // given, so "1,234.5" and "5-" are numbers and "1e3" isn't (it is with
        // NumberStyles.Float). Digits past the 29th round half to even.
        public static Decimal Parse(string s) => Parse(Number.NotNull(s), NumberStyles.Number, null);
        public static Decimal Parse(string s, NumberStyles style) => Parse(Number.NotNull(s), style, null);
        public static Decimal Parse(string s, IFormatProvider? provider) => Parse(Number.NotNull(s), NumberStyles.Number, provider);
        public static Decimal Parse(string s, NumberStyles style, IFormatProvider? provider) => Parse(Number.NotNull(s), style, provider);
        public static Decimal Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s, NumberStyles.Number, provider);

        public static Decimal Parse(ReadOnlySpan<char> s, NumberStyles style = NumberStyles.Number, IFormatProvider? provider = null)
        {
            int status = Number.TryParseDecimal(s, style, provider, out Number.DecimalParts parts);
            if (status == Number.NotANumber)
                throw Number.BadNumber(s);
            if (status == Number.OutOfRange)
                throw new OverflowException("Value was either too large or too small for a Decimal.");
            return new Decimal(parts.Lo64, parts.Hi32, parts.Scale, parts.Negative);
        }

        public static bool TryParse(string? s, out Decimal result) => TryParse(Number.AsSpan(s), NumberStyles.Number, null, out result);
        public static bool TryParse(ReadOnlySpan<char> s, out Decimal result) => TryParse(s, NumberStyles.Number, null, out result);
        public static bool TryParse(string? s, IFormatProvider? provider, out Decimal result) => TryParse(Number.AsSpan(s), NumberStyles.Number, provider, out result);
        public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out Decimal result) => TryParse(s, NumberStyles.Number, provider, out result);
        public static bool TryParse(string? s, NumberStyles style, IFormatProvider? provider, out Decimal result) => TryParse(Number.AsSpan(s), style, provider, out result);

        public static bool TryParse(ReadOnlySpan<char> s, NumberStyles style, IFormatProvider? provider, out Decimal result)
        {
            bool parsed = Number.TryParseDecimal(s, style, provider, out Number.DecimalParts parts) == Number.Parsed;
            result = new Decimal(parts.Lo64, parts.Hi32, parts.Scale, parts.Negative);
            return parsed;
        }

        // UTF-8 text, read as the same text in UTF-16, except that (as in
        // .NET) a space doesn't stand for a no-break space in the culture's
        // symbols.
        public static Decimal Parse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider) => Parse(utf8Text, NumberStyles.Number, provider);

        public static Decimal Parse(ReadOnlySpan<byte> utf8Text, NumberStyles style = NumberStyles.Number, IFormatProvider? provider = null)
        {
            Number.ValidateDecimalStyle(style);
            Span<char> space = stackalloc char[Number.Utf16Space(utf8Text)];
            ReadOnlySpan<char> s = Number.Utf16(utf8Text, space, out char* heap, out bool valid);
            Number.DecimalParts parts = default;
            int status = valid ? Number.TryParseDecimal(s, style, provider, out parts, utf8: true) : Number.NotANumber;
            NativeMemory.Free(heap);
            if (status == Number.NotANumber)
                throw Number.BadNumber(utf8Text);
            if (status == Number.OutOfRange)
                throw new OverflowException("Value was either too large or too small for a Decimal.");
            return new Decimal(parts.Lo64, parts.Hi32, parts.Scale, parts.Negative);
        }

        public static bool TryParse(ReadOnlySpan<byte> utf8Text, out Decimal result) => TryParse(utf8Text, NumberStyles.Number, null, out result);
        public static bool TryParse(ReadOnlySpan<byte> utf8Text, IFormatProvider? provider, out Decimal result) => TryParse(utf8Text, NumberStyles.Number, provider, out result);

        public static bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style, IFormatProvider? provider, out Decimal result)
        {
            Number.ValidateDecimalStyle(style);
            Span<char> space = stackalloc char[Number.Utf16Space(utf8Text)];
            ReadOnlySpan<char> s = Number.Utf16(utf8Text, space, out char* heap, out bool valid);
            Number.DecimalParts parts = default;
            bool parsed = valid && Number.TryParseDecimal(s, style, provider, out parts, utf8: true) == Number.Parsed;
            NativeMemory.Free(heap);
            result = new Decimal(parts.Lo64, parts.Hi32, parts.Scale, parts.Negative);
            return parsed;
        }

        // As TryFormat to chars, in UTF-8: false, and nothing written, if the
        // bytes don't fit.
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default, IFormatProvider? provider = null)
        {
            Span<char> chars = stackalloc char[128];
            int written;
            while (!TryFormat(chars, out written, format, provider))
                chars = new char[chars.Length * 2];
            return System.Text.Encoding.UTF8.TryGetBytes(chars.Slice(0, written), utf8Destination, out bytesWritten);
        }

        // ---- equality ------------------------------------------------------

        public bool Equals(Decimal other) => Compare(this, other) == 0;

        public override bool Equals(object? obj) => obj is Decimal other && Compare(this, other) == 0;

        // Equal values hash alike: 1.0 and 1.00 drop their trailing zeros first.
        public override int GetHashCode()
        {
            if (IsZero)
                return 0;
            Span<uint> x = stackalloc uint[3];
            Load(x);
            int scale = Scale;
            Span<uint> t = stackalloc uint[3];
            while (scale > 0)
            {
                x.CopyTo(t);
                if (DivSmall(t, 10) != 0)
                    break;
                t.CopyTo(x);
                scale--;
            }
            int h = (int)x[0] ^ (int)(x[1] * 31) ^ (int)(x[2] * 961) ^ (scale << 24);
            return Negative ? ~h : h;
        }

        public int CompareTo(Decimal other) => Compare(this, other);

        public int CompareTo(object? obj)
            => obj is Decimal other ? Compare(this, other) : obj == null ? 1 : throw new ArgumentException("Object must be of type Decimal.");

        // ---- operators -----------------------------------------------------

        public static Decimal operator +(Decimal d) => d;
        public static Decimal operator -(Decimal d) => Negate(d);
        public static Decimal operator ++(Decimal d) => Add(d, One);
        public static Decimal operator --(Decimal d) => Subtract(d, One);
        public static Decimal operator +(Decimal a, Decimal b) => Add(a, b);
        public static Decimal operator -(Decimal a, Decimal b) => Subtract(a, b);
        public static Decimal operator *(Decimal a, Decimal b) => Multiply(a, b);
        public static Decimal operator /(Decimal a, Decimal b) => Divide(a, b);
        public static Decimal operator %(Decimal a, Decimal b) => Remainder(a, b);
        public static bool operator ==(Decimal a, Decimal b) => Compare(a, b) == 0;
        public static bool operator !=(Decimal a, Decimal b) => Compare(a, b) != 0;
        public static bool operator <(Decimal a, Decimal b) => Compare(a, b) < 0;
        public static bool operator <=(Decimal a, Decimal b) => Compare(a, b) <= 0;
        public static bool operator >(Decimal a, Decimal b) => Compare(a, b) > 0;
        public static bool operator >=(Decimal a, Decimal b) => Compare(a, b) >= 0;

        // As .NET's: of two equal values, Max gives the first and Min the
        // second (1.0m and 1.00m are equal but print differently).
        public static Decimal Min(Decimal x, Decimal y) => Compare(x, y) < 0 ? x : y;
        public static Decimal Max(Decimal x, Decimal y) => Compare(x, y) >= 0 ? x : y;
        public static int Sign(Decimal d) => d.IsZero ? 0 : d.Negative ? -1 : 1;

        public static bool Equals(Decimal d1, Decimal d2) => Compare(d1, d2) == 0;

        public static Decimal Clamp(Decimal value, Decimal min, Decimal max)
        {
            if (Compare(min, max) > 0)
                throw new ArgumentException("'" + min.ToString() + "' cannot be greater than " + max.ToString() + ".");
            return Compare(value, min) < 0 ? min : Compare(value, max) > 0 ? max : value;
        }

        // The magnitude of `value` with the sign of `sign`, scale kept.
        public static Decimal CopySign(Decimal value, Decimal sign) => new Decimal(value._lo64, value._hi32, value.Scale, sign.Negative);

        // Of equal magnitudes, the positive one.
        public static Decimal MaxMagnitude(Decimal x, Decimal y)
        {
            int c = Compare(Abs(x), Abs(y));
            return c > 0 ? x : c < 0 ? y : x.Negative ? y : x;
        }

        // Of equal magnitudes, the negative one.
        public static Decimal MinMagnitude(Decimal x, Decimal y)
        {
            int c = Compare(Abs(x), Abs(y));
            return c < 0 ? x : c > 0 ? y : x.Negative ? x : y;
        }

        // The sign bit, so a negative zero is negative.
        public static bool IsNegative(Decimal value) => value.Negative;
        public static bool IsPositive(Decimal value) => !value.Negative;

        public static bool IsInteger(Decimal value) => Compare(value, Truncate(value)) == 0;
        public static bool IsEvenInteger(Decimal value) { Decimal t = Truncate(value); return Compare(value, t) == 0 && (t._lo64 & 1) == 0; }
        public static bool IsOddInteger(Decimal value) { Decimal t = Truncate(value); return Compare(value, t) == 0 && (t._lo64 & 1) != 0; }

        // Without trailing zeros after the point: 1.5m is, 1.50m and 0.0m
        // aren't.
        public static bool IsCanonical(Decimal value)
        {
            if (value.Scale == 0)
                return true;
            Span<uint> x = stackalloc uint[3];
            value.Load(x);
            return DivSmall(x, 10) != 0;
        }

        // The four ints .NET's GetBits gives: low, middle and high 32 bits,
        // then the sign and scale.
        public static int[] GetBits(Decimal d) => new int[] { (int)(uint)d._lo64, (int)(uint)(d._lo64 >> 32), (int)d._hi32, d._flags };

        public static int GetBits(Decimal d, Span<int> destination)
        {
            if (!TryGetBits(d, destination, out int written))
                throw new ArgumentException("Destination is too short.", nameof(destination));
            return written;
        }

        public static bool TryGetBits(Decimal d, Span<int> destination, out int valuesWritten)
        {
            if (destination.Length < 4)
            {
                valuesWritten = 0;
                return false;
            }
            destination[0] = (int)(uint)d._lo64;
            destination[1] = (int)(uint)(d._lo64 >> 32);
            destination[2] = (int)d._hi32;
            destination[3] = d._flags;
            valuesWritten = 4;
            return true;
        }

        // ---- the named conversions ------------------------------------------

        // As the casts: the integer part, or OverflowException.
        public static byte ToByte(Decimal value) => (byte)value;
        public static sbyte ToSByte(Decimal value) => (sbyte)value;
        public static short ToInt16(Decimal value) => (short)value;
        public static ushort ToUInt16(Decimal value) => (ushort)value;
        public static int ToInt32(Decimal d) => (int)d;
        public static uint ToUInt32(Decimal d) => (uint)d;
        public static long ToInt64(Decimal d) => (long)d;
        public static ulong ToUInt64(Decimal d) => (ulong)d;
        public static double ToDouble(Decimal d) => (double)d;
        public static float ToSingle(Decimal d) => (float)d;

        // OLE Automation currency: the value in ten-thousandths (rounded half
        // to even) as a long, and back.
        public static long ToOACurrency(Decimal value)
        {
            Decimal r = RoundTo(value, 4, 1);
            Span<uint> x = stackalloc uint[4];
            r.Load(x);
            for (int i = r.Scale; i < 4; i++)
                MulAdd(x, 10, 0);
            ulong m = x[0] | ((ulong)x[1] << 32);
            if (x[2] != 0 || x[3] != 0 || m > (value.Negative ? 0x8000000000000000UL : (ulong)long.MaxValue))
                throw new OverflowException("Value was either too large or too small for a Currency.");
            return value.Negative ? (long)(0 - m) : (long)m;
        }

        // Without trailing zeros, as .NET's: 129500 is 12.95m; 0 is 0.0000m.
        public static Decimal FromOACurrency(long cy)
        {
            ulong m = cy < 0 ? 0 - (ulong)cy : (ulong)cy;
            int scale = 4;
            if (m != 0)
            {
                while (scale != 0 && m % 10 == 0)
                {
                    scale--;
                    m /= 10;
                }
            }
            return new Decimal(m, 0, scale, cy < 0);
        }
    }
}
