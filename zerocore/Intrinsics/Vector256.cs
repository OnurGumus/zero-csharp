// Written by scripts/gen-vectors.py: change that script, not this file.

#nullable enable annotations
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace System.Runtime.Intrinsics
{
    [Intrinsic]
    public readonly struct Vector256<T> : IEquatable<Vector256<T>> where T : struct
    {
        internal readonly Vector128<T> _lower;
        internal readonly Vector128<T> _upper;

        public static int Count
        {
            [Intrinsic]
            get
            {
                Scalar<T>.ThrowIfUnsupported();
                return 32 / Unsafe.SizeOf<T>();
            }
        }

        public static Vector256<T> Zero
        {
            [Intrinsic]
            get => default;
        }

        public static Vector256<T> One
        {
            [Intrinsic]
            get => Vector256.Create(Scalar<T>.One());
        }

        public static Vector256<T> AllBitsSet
        {
            [Intrinsic]
            get => Vector256.Create(Scalar<T>.AllBitsSet());
        }

        // 0, 1, 2, ...
        public static Vector256<T> Indices
        {
            [Intrinsic]
            get
            {
                Unsafe.SkipInit(out Vector256<T> result);
                for (int i = 0; i < Count; i++)
                    result.SetElementUnsafe(i, Scalar<T>.FromInt32(i));
                return result;
            }
        }

        public static bool IsSupported
        {
            [Intrinsic]
            get => Scalar<T>.IsSupported();
        }

        public T this[int index] => this.GetElement(index);

        [Intrinsic]
        public static Vector256<T> operator +(Vector256<T> left, Vector256<T> right) => Vector256.Combine(left._lower + right._lower, left._upper + right._upper);

        [Intrinsic]
        public static Vector256<T> operator -(Vector256<T> left, Vector256<T> right) => Vector256.Combine(left._lower - right._lower, left._upper - right._upper);

        [Intrinsic]
        public static Vector256<T> operator *(Vector256<T> left, Vector256<T> right) => Vector256.Combine(left._lower * right._lower, left._upper * right._upper);

        [Intrinsic]
        public static Vector256<T> operator *(Vector256<T> left, T right) => Vector256.Combine(left._lower * right, left._upper * right);

        [Intrinsic]
        public static Vector256<T> operator *(T left, Vector256<T> right) => Vector256.Combine(left * right._lower, left * right._upper);

        [Intrinsic]
        public static Vector256<T> operator /(Vector256<T> left, Vector256<T> right) => Vector256.Combine(left._lower / right._lower, left._upper / right._upper);

        [Intrinsic]
        public static Vector256<T> operator /(Vector256<T> left, T right) => Vector256.Combine(left._lower / right, left._upper / right);

        [Intrinsic]
        public static Vector256<T> operator -(Vector256<T> vector) => Vector256.Combine(-vector._lower, -vector._upper);

        [Intrinsic]
        public static Vector256<T> operator +(Vector256<T> value) => value;

        [Intrinsic]
        public static Vector256<T> operator &(Vector256<T> left, Vector256<T> right) => Vector256.Combine(left._lower & right._lower, left._upper & right._upper);

        [Intrinsic]
        public static Vector256<T> operator |(Vector256<T> left, Vector256<T> right) => Vector256.Combine(left._lower | right._lower, left._upper | right._upper);

        [Intrinsic]
        public static Vector256<T> operator ^(Vector256<T> left, Vector256<T> right) => Vector256.Combine(left._lower ^ right._lower, left._upper ^ right._upper);

        [Intrinsic]
        public static Vector256<T> operator ~(Vector256<T> vector) => Vector256.Combine(~vector._lower, ~vector._upper);

        [Intrinsic]
        public static Vector256<T> operator <<(Vector256<T> value, int shiftCount) => Vector256.Combine(value._lower << shiftCount, value._upper << shiftCount);

        [Intrinsic]
        public static Vector256<T> operator >>(Vector256<T> value, int shiftCount) => Vector256.Combine(value._lower >> shiftCount, value._upper >> shiftCount);

        [Intrinsic]
        public static Vector256<T> operator >>>(Vector256<T> value, int shiftCount) => Vector256.Combine(value._lower >>> shiftCount, value._upper >>> shiftCount);

        [Intrinsic]
        public static bool operator ==(Vector256<T> left, Vector256<T> right) => left._lower == right._lower && left._upper == right._upper;

        [Intrinsic]
        public static bool operator !=(Vector256<T> left, Vector256<T> right) => left._lower != right._lower || left._upper != right._upper;

        public bool Equals(Vector256<T> other) => _lower.Equals(other._lower) && _upper.Equals(other._upper);

        public override bool Equals(object? obj) => obj is Vector256<T> other && Equals(other);

        public override int GetHashCode()
        {
            HashCode hash = default;
            for (int i = 0; i < Count; i++)
                hash.Add(this.GetElementUnsafe(i));
            return hash.ToHashCode();
        }

        // "<1, 2, 3, 4>", in the invariant culture, as .NET.
        public override string ToString()
        {
            string separator = NumberFormatInfo.InvariantInfo.NumberGroupSeparator;
            var s = new StringBuilder();
            s.Append('<');
            for (int i = 0; i < Count; i++)
            {
                if (i > 0)
                {
                    s.Append(separator);
                    s.Append(' ');
                }
                s.Append(Scalar<T>.ToString(this.GetElementUnsafe(i)));
            }
            s.Append('>');
            return s.ToString();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal T GetElementUnsafe(int index)
        {
            Scalar<T>.ThrowIfUnsupported();
            return Unsafe.Add(ref Unsafe.As<Vector256<T>, T>(ref Unsafe.AsRef(in this)), index);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetElementUnsafe(int index, T value)
        {
            Scalar<T>.ThrowIfUnsupported();
            Unsafe.Add(ref Unsafe.As<Vector256<T>, T>(ref Unsafe.AsRef(in this)), index) = value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetLowerUnsafe(Vector128<T> value) => Unsafe.AsRef(in _lower) = value;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetUpperUnsafe(Vector128<T> value) => Unsafe.AsRef(in _upper) = value;
    }

    public static class Vector256
    {
        public static bool IsHardwareAccelerated
        {
            [Intrinsic]
            get => false;
        }

        [Intrinsic]
        public static Vector256<TTo> As<TFrom, TTo>(this Vector256<TFrom> vector)
            where TFrom : struct
            where TTo : struct
        {
            Scalar<TFrom>.ThrowIfUnsupported();
            Scalar<TTo>.ThrowIfUnsupported();
            return Unsafe.As<Vector256<TFrom>, Vector256<TTo>>(ref vector);
        }

        [Intrinsic]
        public static Vector256<byte> AsByte<T>(this Vector256<T> vector) where T : struct => vector.As<T, byte>();

        [Intrinsic]
        public static Vector256<sbyte> AsSByte<T>(this Vector256<T> vector) where T : struct => vector.As<T, sbyte>();

        [Intrinsic]
        public static Vector256<short> AsInt16<T>(this Vector256<T> vector) where T : struct => vector.As<T, short>();

        [Intrinsic]
        public static Vector256<ushort> AsUInt16<T>(this Vector256<T> vector) where T : struct => vector.As<T, ushort>();

        [Intrinsic]
        public static Vector256<int> AsInt32<T>(this Vector256<T> vector) where T : struct => vector.As<T, int>();

        [Intrinsic]
        public static Vector256<uint> AsUInt32<T>(this Vector256<T> vector) where T : struct => vector.As<T, uint>();

        [Intrinsic]
        public static Vector256<long> AsInt64<T>(this Vector256<T> vector) where T : struct => vector.As<T, long>();

        [Intrinsic]
        public static Vector256<ulong> AsUInt64<T>(this Vector256<T> vector) where T : struct => vector.As<T, ulong>();

        [Intrinsic]
        public static Vector256<nint> AsNInt<T>(this Vector256<T> vector) where T : struct => vector.As<T, nint>();

        [Intrinsic]
        public static Vector256<nuint> AsNUInt<T>(this Vector256<T> vector) where T : struct => vector.As<T, nuint>();

        [Intrinsic]
        public static Vector256<float> AsSingle<T>(this Vector256<T> vector) where T : struct => vector.As<T, float>();

        [Intrinsic]
        public static Vector256<double> AsDouble<T>(this Vector256<T> vector) where T : struct => vector.As<T, double>();

        [Intrinsic]
        public static Vector256<T> Create<T>(T value) where T : struct
        {
            Vector128<T> half = Vector128.Create(value);
            return Combine(half, half);
        }

        [Intrinsic]
        public static Vector256<byte> Create(byte value) => Create<byte>(value);

        [Intrinsic]
        public static Vector256<sbyte> Create(sbyte value) => Create<sbyte>(value);

        [Intrinsic]
        public static Vector256<short> Create(short value) => Create<short>(value);

        [Intrinsic]
        public static Vector256<ushort> Create(ushort value) => Create<ushort>(value);

        [Intrinsic]
        public static Vector256<int> Create(int value) => Create<int>(value);

        [Intrinsic]
        public static Vector256<uint> Create(uint value) => Create<uint>(value);

        [Intrinsic]
        public static Vector256<long> Create(long value) => Create<long>(value);

        [Intrinsic]
        public static Vector256<ulong> Create(ulong value) => Create<ulong>(value);

        [Intrinsic]
        public static Vector256<nint> Create(nint value) => Create<nint>(value);

        [Intrinsic]
        public static Vector256<nuint> Create(nuint value) => Create<nuint>(value);

        [Intrinsic]
        public static Vector256<float> Create(float value) => Create<float>(value);

        [Intrinsic]
        public static Vector256<double> Create(double value) => Create<double>(value);

        [Intrinsic]
        public static Vector256<byte> Create(byte e0, byte e1, byte e2, byte e3, byte e4, byte e5, byte e6, byte e7, byte e8, byte e9, byte e10, byte e11, byte e12, byte e13, byte e14, byte e15, byte e16, byte e17, byte e18, byte e19, byte e20, byte e21, byte e22, byte e23, byte e24, byte e25, byte e26, byte e27, byte e28, byte e29, byte e30, byte e31)
            => Combine(Vector128.Create(e0, e1, e2, e3, e4, e5, e6, e7, e8, e9, e10, e11, e12, e13, e14, e15), Vector128.Create(e16, e17, e18, e19, e20, e21, e22, e23, e24, e25, e26, e27, e28, e29, e30, e31));

        [Intrinsic]
        public static Vector256<sbyte> Create(sbyte e0, sbyte e1, sbyte e2, sbyte e3, sbyte e4, sbyte e5, sbyte e6, sbyte e7, sbyte e8, sbyte e9, sbyte e10, sbyte e11, sbyte e12, sbyte e13, sbyte e14, sbyte e15, sbyte e16, sbyte e17, sbyte e18, sbyte e19, sbyte e20, sbyte e21, sbyte e22, sbyte e23, sbyte e24, sbyte e25, sbyte e26, sbyte e27, sbyte e28, sbyte e29, sbyte e30, sbyte e31)
            => Combine(Vector128.Create(e0, e1, e2, e3, e4, e5, e6, e7, e8, e9, e10, e11, e12, e13, e14, e15), Vector128.Create(e16, e17, e18, e19, e20, e21, e22, e23, e24, e25, e26, e27, e28, e29, e30, e31));

        [Intrinsic]
        public static Vector256<short> Create(short e0, short e1, short e2, short e3, short e4, short e5, short e6, short e7, short e8, short e9, short e10, short e11, short e12, short e13, short e14, short e15)
            => Combine(Vector128.Create(e0, e1, e2, e3, e4, e5, e6, e7), Vector128.Create(e8, e9, e10, e11, e12, e13, e14, e15));

        [Intrinsic]
        public static Vector256<ushort> Create(ushort e0, ushort e1, ushort e2, ushort e3, ushort e4, ushort e5, ushort e6, ushort e7, ushort e8, ushort e9, ushort e10, ushort e11, ushort e12, ushort e13, ushort e14, ushort e15)
            => Combine(Vector128.Create(e0, e1, e2, e3, e4, e5, e6, e7), Vector128.Create(e8, e9, e10, e11, e12, e13, e14, e15));

        [Intrinsic]
        public static Vector256<int> Create(int e0, int e1, int e2, int e3, int e4, int e5, int e6, int e7)
            => Combine(Vector128.Create(e0, e1, e2, e3), Vector128.Create(e4, e5, e6, e7));

        [Intrinsic]
        public static Vector256<uint> Create(uint e0, uint e1, uint e2, uint e3, uint e4, uint e5, uint e6, uint e7)
            => Combine(Vector128.Create(e0, e1, e2, e3), Vector128.Create(e4, e5, e6, e7));

        [Intrinsic]
        public static Vector256<long> Create(long e0, long e1, long e2, long e3)
            => Combine(Vector128.Create(e0, e1), Vector128.Create(e2, e3));

        [Intrinsic]
        public static Vector256<ulong> Create(ulong e0, ulong e1, ulong e2, ulong e3)
            => Combine(Vector128.Create(e0, e1), Vector128.Create(e2, e3));

        [Intrinsic]
        public static Vector256<float> Create(float e0, float e1, float e2, float e3, float e4, float e5, float e6, float e7)
            => Combine(Vector128.Create(e0, e1, e2, e3), Vector128.Create(e4, e5, e6, e7));

        [Intrinsic]
        public static Vector256<double> Create(double e0, double e1, double e2, double e3)
            => Combine(Vector128.Create(e0, e1), Vector128.Create(e2, e3));

        public static Vector256<byte> Create(Vector128<byte> lower, Vector128<byte> upper) => Combine(lower, upper);

        public static Vector256<sbyte> Create(Vector128<sbyte> lower, Vector128<sbyte> upper) => Combine(lower, upper);

        public static Vector256<short> Create(Vector128<short> lower, Vector128<short> upper) => Combine(lower, upper);

        public static Vector256<ushort> Create(Vector128<ushort> lower, Vector128<ushort> upper) => Combine(lower, upper);

        public static Vector256<int> Create(Vector128<int> lower, Vector128<int> upper) => Combine(lower, upper);

        public static Vector256<uint> Create(Vector128<uint> lower, Vector128<uint> upper) => Combine(lower, upper);

        public static Vector256<long> Create(Vector128<long> lower, Vector128<long> upper) => Combine(lower, upper);

        public static Vector256<ulong> Create(Vector128<ulong> lower, Vector128<ulong> upper) => Combine(lower, upper);

        public static Vector256<nint> Create(Vector128<nint> lower, Vector128<nint> upper) => Combine(lower, upper);

        public static Vector256<nuint> Create(Vector128<nuint> lower, Vector128<nuint> upper) => Combine(lower, upper);

        public static Vector256<float> Create(Vector128<float> lower, Vector128<float> upper) => Combine(lower, upper);

        public static Vector256<double> Create(Vector128<double> lower, Vector128<double> upper) => Combine(lower, upper);

        public static Vector256<T> Create<T>(Vector128<T> lower, Vector128<T> upper) where T : struct => Combine(lower, upper);

        // The value in each half.
        public static Vector256<T> Create<T>(Vector128<T> value) where T : struct => Combine(value, value);

        // The value in each quarter.
        public static Vector256<T> Create<T>(Vector64<T> value) where T : struct
        {
            Vector128<T> half = Vector128.Create(value);
            return Combine(half, half);
        }

        internal static Vector256<T> Combine<T>(Vector128<T> lower, Vector128<T> upper) where T : struct
        {
            Unsafe.SkipInit(out Vector256<T> result);
            Unsafe.As<Vector256<T>, Vector128<T>>(ref result) = lower;
            Unsafe.Add(ref Unsafe.As<Vector256<T>, Vector128<T>>(ref result), 1) = upper;
            return result;
        }

        public static Vector256<T> Create<T>(ReadOnlySpan<T> values) where T : struct
        {
            if (values.Length < Vector256<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(values));
            return LoadUnsafe(ref MemoryMarshal.GetReference(values));
        }

        public static Vector256<T> Create<T>(T[] values) where T : struct
        {
            if (values.Length < Vector256<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(values));
            return LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(values));
        }

        public static Vector256<T> Create<T>(T[] values, int index) where T : struct
        {
            if (index < 0 || values.Length - index < Vector256<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(values), (nuint)index);
        }

        [Intrinsic]
        public static Vector256<T> CreateScalar<T>(T value) where T : struct
        {
            Vector256<T> result = default;
            result.SetElementUnsafe(0, value);
            return result;
        }

        [Intrinsic]
        public static Vector256<T> CreateScalarUnsafe<T>(T value) where T : struct
        {
            Unsafe.SkipInit(out Vector256<T> result);
            result.SetElementUnsafe(0, value);
            return result;
        }

        [Intrinsic]
        public static Vector256<byte> CreateScalar(byte value) => CreateScalar<byte>(value);

        [Intrinsic]
        public static Vector256<byte> CreateScalarUnsafe(byte value) => CreateScalarUnsafe<byte>(value);

        [Intrinsic]
        public static Vector256<sbyte> CreateScalar(sbyte value) => CreateScalar<sbyte>(value);

        [Intrinsic]
        public static Vector256<sbyte> CreateScalarUnsafe(sbyte value) => CreateScalarUnsafe<sbyte>(value);

        [Intrinsic]
        public static Vector256<short> CreateScalar(short value) => CreateScalar<short>(value);

        [Intrinsic]
        public static Vector256<short> CreateScalarUnsafe(short value) => CreateScalarUnsafe<short>(value);

        [Intrinsic]
        public static Vector256<ushort> CreateScalar(ushort value) => CreateScalar<ushort>(value);

        [Intrinsic]
        public static Vector256<ushort> CreateScalarUnsafe(ushort value) => CreateScalarUnsafe<ushort>(value);

        [Intrinsic]
        public static Vector256<int> CreateScalar(int value) => CreateScalar<int>(value);

        [Intrinsic]
        public static Vector256<int> CreateScalarUnsafe(int value) => CreateScalarUnsafe<int>(value);

        [Intrinsic]
        public static Vector256<uint> CreateScalar(uint value) => CreateScalar<uint>(value);

        [Intrinsic]
        public static Vector256<uint> CreateScalarUnsafe(uint value) => CreateScalarUnsafe<uint>(value);

        [Intrinsic]
        public static Vector256<long> CreateScalar(long value) => CreateScalar<long>(value);

        [Intrinsic]
        public static Vector256<long> CreateScalarUnsafe(long value) => CreateScalarUnsafe<long>(value);

        [Intrinsic]
        public static Vector256<ulong> CreateScalar(ulong value) => CreateScalar<ulong>(value);

        [Intrinsic]
        public static Vector256<ulong> CreateScalarUnsafe(ulong value) => CreateScalarUnsafe<ulong>(value);

        [Intrinsic]
        public static Vector256<nint> CreateScalar(nint value) => CreateScalar<nint>(value);

        [Intrinsic]
        public static Vector256<nint> CreateScalarUnsafe(nint value) => CreateScalarUnsafe<nint>(value);

        [Intrinsic]
        public static Vector256<nuint> CreateScalar(nuint value) => CreateScalar<nuint>(value);

        [Intrinsic]
        public static Vector256<nuint> CreateScalarUnsafe(nuint value) => CreateScalarUnsafe<nuint>(value);

        [Intrinsic]
        public static Vector256<float> CreateScalar(float value) => CreateScalar<float>(value);

        [Intrinsic]
        public static Vector256<float> CreateScalarUnsafe(float value) => CreateScalarUnsafe<float>(value);

        [Intrinsic]
        public static Vector256<double> CreateScalar(double value) => CreateScalar<double>(value);

        [Intrinsic]
        public static Vector256<double> CreateScalarUnsafe(double value) => CreateScalarUnsafe<double>(value);

        [Intrinsic]
        public static T GetElement<T>(this Vector256<T> vector, int index) where T : struct
        {
            if ((uint)index >= (uint)Vector256<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return vector.GetElementUnsafe(index);
        }

        [Intrinsic]
        public static Vector256<T> WithElement<T>(this Vector256<T> vector, int index, T value) where T : struct
        {
            if ((uint)index >= (uint)Vector256<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            Vector256<T> result = vector;
            result.SetElementUnsafe(index, value);
            return result;
        }

        [Intrinsic]
        public static T ToScalar<T>(this Vector256<T> vector) where T : struct => vector.GetElementUnsafe(0);

        [Intrinsic]
        public static Vector128<T> GetLower<T>(this Vector256<T> vector) where T : struct
            => Unsafe.As<Vector256<T>, Vector128<T>>(ref vector);

        [Intrinsic]
        public static Vector128<T> GetUpper<T>(this Vector256<T> vector) where T : struct
            => Unsafe.Add(ref Unsafe.As<Vector256<T>, Vector128<T>>(ref vector), 1);

        [Intrinsic]
        public static Vector256<T> WithLower<T>(this Vector256<T> vector, Vector128<T> value) where T : struct
            => Combine(value, vector.GetUpper());

        [Intrinsic]
        public static Vector256<T> WithUpper<T>(this Vector256<T> vector, Vector128<T> value) where T : struct
            => Combine(vector.GetLower(), value);

        [Intrinsic]
        public static Vector256<T> Add<T>(Vector256<T> left, Vector256<T> right) where T : struct => left + right;

        [Intrinsic]
        public static Vector256<T> Subtract<T>(Vector256<T> left, Vector256<T> right) where T : struct => left - right;

        [Intrinsic]
        public static Vector256<T> Multiply<T>(Vector256<T> left, Vector256<T> right) where T : struct => left * right;

        [Intrinsic]
        public static Vector256<T> Divide<T>(Vector256<T> left, Vector256<T> right) where T : struct => left / right;

        [Intrinsic]
        public static Vector256<T> Multiply<T>(Vector256<T> left, T right) where T : struct => left * right;

        [Intrinsic]
        public static Vector256<T> Multiply<T>(T left, Vector256<T> right) where T : struct => left * right;

        [Intrinsic]
        public static Vector256<T> Divide<T>(Vector256<T> left, T right) where T : struct => left / right;

        [Intrinsic]
        public static Vector256<T> Negate<T>(Vector256<T> vector) where T : struct => -vector;

        [Intrinsic]
        public static Vector256<T> OnesComplement<T>(Vector256<T> vector) where T : struct => ~vector;

        [Intrinsic]
        public static Vector256<T> BitwiseAnd<T>(Vector256<T> left, Vector256<T> right) where T : struct => left & right;

        [Intrinsic]
        public static Vector256<T> BitwiseOr<T>(Vector256<T> left, Vector256<T> right) where T : struct => left | right;

        [Intrinsic]
        public static Vector256<T> Xor<T>(Vector256<T> left, Vector256<T> right) where T : struct => left ^ right;

        [Intrinsic]
        public static Vector256<T> AndNot<T>(Vector256<T> left, Vector256<T> right) where T : struct => left & ~right;

        [Intrinsic]
        public static Vector256<T> ConditionalSelect<T>(Vector256<T> condition, Vector256<T> left, Vector256<T> right) where T : struct
            => (left & condition) | (right & ~condition);

        [Intrinsic]
        public static Vector256<T> Abs<T>(Vector256<T> vector) where T : struct
            => Combine(Vector128.Abs(vector._lower), Vector128.Abs(vector._upper));

        [Intrinsic]
        public static Vector256<T> Sqrt<T>(Vector256<T> vector) where T : struct
            => Combine(Vector128.Sqrt(vector._lower), Vector128.Sqrt(vector._upper));

        [Intrinsic]
        public static Vector256<T> Min<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Combine(Vector128.Min(left._lower, right._lower), Vector128.Min(left._upper, right._upper));

        [Intrinsic]
        public static Vector256<T> Max<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Combine(Vector128.Max(left._lower, right._lower), Vector128.Max(left._upper, right._upper));

        [Intrinsic]
        public static Vector256<float> Floor(Vector256<float> vector)
            => Combine(Vector128.Floor(vector._lower), Vector128.Floor(vector._upper));

        [Intrinsic]
        public static Vector256<double> Floor(Vector256<double> vector)
            => Combine(Vector128.Floor(vector._lower), Vector128.Floor(vector._upper));

        [Intrinsic]
        public static Vector256<float> Ceiling(Vector256<float> vector)
            => Combine(Vector128.Ceiling(vector._lower), Vector128.Ceiling(vector._upper));

        [Intrinsic]
        public static Vector256<double> Ceiling(Vector256<double> vector)
            => Combine(Vector128.Ceiling(vector._lower), Vector128.Ceiling(vector._upper));

        [Intrinsic]
        public static Vector256<float> Round(Vector256<float> vector)
            => Combine(Vector128.Round(vector._lower), Vector128.Round(vector._upper));

        [Intrinsic]
        public static Vector256<double> Round(Vector256<double> vector)
            => Combine(Vector128.Round(vector._lower), Vector128.Round(vector._upper));

        [Intrinsic]
        public static Vector256<float> Truncate(Vector256<float> vector)
            => Combine(Vector128.Truncate(vector._lower), Vector128.Truncate(vector._upper));

        [Intrinsic]
        public static Vector256<double> Truncate(Vector256<double> vector)
            => Combine(Vector128.Truncate(vector._lower), Vector128.Truncate(vector._upper));

        [Intrinsic]
        public static Vector256<float> Round(Vector256<float> vector, MidpointRounding mode)
            => Combine(Vector128.Round(vector._lower, mode), Vector128.Round(vector._upper, mode));

        [Intrinsic]
        public static Vector256<double> Round(Vector256<double> vector, MidpointRounding mode)
            => Combine(Vector128.Round(vector._lower, mode), Vector128.Round(vector._upper, mode));

        [Intrinsic]
        public static Vector256<T> Equals<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Combine(Vector128.Equals(left._lower, right._lower), Vector128.Equals(left._upper, right._upper));

        [Intrinsic]
        public static bool EqualsAll<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Vector128.EqualsAll(left._lower, right._lower) && Vector128.EqualsAll(left._upper, right._upper);

        [Intrinsic]
        public static bool EqualsAny<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Vector128.EqualsAny(left._lower, right._lower) || Vector128.EqualsAny(left._upper, right._upper);

        [Intrinsic]
        public static Vector256<T> LessThan<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Combine(Vector128.LessThan(left._lower, right._lower), Vector128.LessThan(left._upper, right._upper));

        [Intrinsic]
        public static bool LessThanAll<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Vector128.LessThanAll(left._lower, right._lower) && Vector128.LessThanAll(left._upper, right._upper);

        [Intrinsic]
        public static bool LessThanAny<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Vector128.LessThanAny(left._lower, right._lower) || Vector128.LessThanAny(left._upper, right._upper);

        [Intrinsic]
        public static Vector256<T> LessThanOrEqual<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Combine(Vector128.LessThanOrEqual(left._lower, right._lower), Vector128.LessThanOrEqual(left._upper, right._upper));

        [Intrinsic]
        public static bool LessThanOrEqualAll<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Vector128.LessThanOrEqualAll(left._lower, right._lower) && Vector128.LessThanOrEqualAll(left._upper, right._upper);

        [Intrinsic]
        public static bool LessThanOrEqualAny<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Vector128.LessThanOrEqualAny(left._lower, right._lower) || Vector128.LessThanOrEqualAny(left._upper, right._upper);

        [Intrinsic]
        public static Vector256<T> GreaterThan<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Combine(Vector128.GreaterThan(left._lower, right._lower), Vector128.GreaterThan(left._upper, right._upper));

        [Intrinsic]
        public static bool GreaterThanAll<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Vector128.GreaterThanAll(left._lower, right._lower) && Vector128.GreaterThanAll(left._upper, right._upper);

        [Intrinsic]
        public static bool GreaterThanAny<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Vector128.GreaterThanAny(left._lower, right._lower) || Vector128.GreaterThanAny(left._upper, right._upper);

        [Intrinsic]
        public static Vector256<T> GreaterThanOrEqual<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Combine(Vector128.GreaterThanOrEqual(left._lower, right._lower), Vector128.GreaterThanOrEqual(left._upper, right._upper));

        [Intrinsic]
        public static bool GreaterThanOrEqualAll<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Vector128.GreaterThanOrEqualAll(left._lower, right._lower) && Vector128.GreaterThanOrEqualAll(left._upper, right._upper);

        [Intrinsic]
        public static bool GreaterThanOrEqualAny<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Vector128.GreaterThanOrEqualAny(left._lower, right._lower) || Vector128.GreaterThanOrEqualAny(left._upper, right._upper);

        [Intrinsic]
        public static Vector256<byte> ShiftLeft(Vector256<byte> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector256<sbyte> ShiftLeft(Vector256<sbyte> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector256<short> ShiftLeft(Vector256<short> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector256<ushort> ShiftLeft(Vector256<ushort> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector256<int> ShiftLeft(Vector256<int> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector256<uint> ShiftLeft(Vector256<uint> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector256<long> ShiftLeft(Vector256<long> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector256<ulong> ShiftLeft(Vector256<ulong> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector256<nint> ShiftLeft(Vector256<nint> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector256<nuint> ShiftLeft(Vector256<nuint> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector256<byte> ShiftRightLogical(Vector256<byte> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector256<sbyte> ShiftRightLogical(Vector256<sbyte> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector256<short> ShiftRightLogical(Vector256<short> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector256<ushort> ShiftRightLogical(Vector256<ushort> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector256<int> ShiftRightLogical(Vector256<int> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector256<uint> ShiftRightLogical(Vector256<uint> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector256<long> ShiftRightLogical(Vector256<long> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector256<ulong> ShiftRightLogical(Vector256<ulong> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector256<nint> ShiftRightLogical(Vector256<nint> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector256<nuint> ShiftRightLogical(Vector256<nuint> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector256<sbyte> ShiftRightArithmetic(Vector256<sbyte> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector256<short> ShiftRightArithmetic(Vector256<short> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector256<int> ShiftRightArithmetic(Vector256<int> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector256<long> ShiftRightArithmetic(Vector256<long> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector256<nint> ShiftRightArithmetic(Vector256<nint> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector256<double> ConvertToDouble(Vector256<long> vector)
            => Combine(Vector128.ConvertToDouble(vector._lower), Vector128.ConvertToDouble(vector._upper));

        [Intrinsic]
        public static Vector256<double> ConvertToDouble(Vector256<ulong> vector)
            => Combine(Vector128.ConvertToDouble(vector._lower), Vector128.ConvertToDouble(vector._upper));

        [Intrinsic]
        public static Vector256<float> ConvertToSingle(Vector256<int> vector)
            => Combine(Vector128.ConvertToSingle(vector._lower), Vector128.ConvertToSingle(vector._upper));

        [Intrinsic]
        public static Vector256<float> ConvertToSingle(Vector256<uint> vector)
            => Combine(Vector128.ConvertToSingle(vector._lower), Vector128.ConvertToSingle(vector._upper));

        [Intrinsic]
        public static Vector256<int> ConvertToInt32(Vector256<float> vector)
            => Combine(Vector128.ConvertToInt32(vector._lower), Vector128.ConvertToInt32(vector._upper));

        [Intrinsic]
        public static Vector256<uint> ConvertToUInt32(Vector256<float> vector)
            => Combine(Vector128.ConvertToUInt32(vector._lower), Vector128.ConvertToUInt32(vector._upper));

        [Intrinsic]
        public static Vector256<long> ConvertToInt64(Vector256<double> vector)
            => Combine(Vector128.ConvertToInt64(vector._lower), Vector128.ConvertToInt64(vector._upper));

        [Intrinsic]
        public static Vector256<ulong> ConvertToUInt64(Vector256<double> vector)
            => Combine(Vector128.ConvertToUInt64(vector._lower), Vector128.ConvertToUInt64(vector._upper));

        [Intrinsic]
        public static T Sum<T>(Vector256<T> vector) where T : struct
            => Scalar<T>.Add(Vector128.Sum(vector._lower), Vector128.Sum(vector._upper));

        [Intrinsic]
        public static T Dot<T>(Vector256<T> left, Vector256<T> right) where T : struct
            => Scalar<T>.Add(Vector128.Dot(left._lower, right._lower), Vector128.Dot(left._upper, right._upper));

        [Intrinsic]
        public static uint ExtractMostSignificantBits<T>(this Vector256<T> vector) where T : struct
            => Vector128.ExtractMostSignificantBits(vector._lower)
               | (Vector128.ExtractMostSignificantBits(vector._upper) << Vector128<T>.Count);

#pragma warning disable CS8500 // a pointer to T, which may be any struct, as in .NET
        [Intrinsic]
        public static unsafe Vector256<T> Load<T>(T* source) where T : struct => LoadUnsafe(ref *source);

        [Intrinsic]
        public static unsafe void Store<T>(this Vector256<T> source, T* destination) where T : struct => source.StoreUnsafe(ref *destination);
#pragma warning restore CS8500

        [Intrinsic]
        public static Vector256<T> LoadUnsafe<T>(ref readonly T source) where T : struct
        {
            Scalar<T>.ThrowIfUnsupported();
            return Unsafe.ReadUnaligned<Vector256<T>>(in Unsafe.As<T, byte>(ref Unsafe.AsRef(in source)));
        }

        [Intrinsic]
        public static Vector256<T> LoadUnsafe<T>(ref readonly T source, nuint elementOffset) where T : struct
        {
            Scalar<T>.ThrowIfUnsupported();
            return Unsafe.ReadUnaligned<Vector256<T>>(in Unsafe.As<T, byte>(ref Unsafe.Add(ref Unsafe.AsRef(in source), (nint)elementOffset)));
        }

        [Intrinsic]
        public static void StoreUnsafe<T>(this Vector256<T> source, ref T destination) where T : struct
        {
            Scalar<T>.ThrowIfUnsupported();
            Unsafe.WriteUnaligned(ref Unsafe.As<T, byte>(ref destination), source);
        }

        [Intrinsic]
        public static void StoreUnsafe<T>(this Vector256<T> source, ref T destination, nuint elementOffset) where T : struct
        {
            Scalar<T>.ThrowIfUnsupported();
            Unsafe.WriteUnaligned(ref Unsafe.As<T, byte>(ref Unsafe.Add(ref destination, (nint)elementOffset)), source);
        }

        public static void CopyTo<T>(this Vector256<T> vector, T[] destination) where T : struct
        {
            if (destination.Length < Vector256<T>.Count)
                throw new ArgumentException("Destination is too short.", nameof(destination));
            vector.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(destination));
        }

        public static void CopyTo<T>(this Vector256<T> vector, T[] destination, int startIndex) where T : struct
        {
            if ((uint)startIndex >= (uint)destination.Length)
                throw new ArgumentOutOfRangeException(nameof(startIndex));
            if (destination.Length - startIndex < Vector256<T>.Count)
                throw new ArgumentException("Destination is too short.", nameof(destination));
            vector.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(destination), (nuint)startIndex);
        }

        public static void CopyTo<T>(this Vector256<T> vector, Span<T> destination) where T : struct
        {
            if (destination.Length < Vector256<T>.Count)
                throw new ArgumentException("Destination is too short.", nameof(destination));
            vector.StoreUnsafe(ref MemoryMarshal.GetReference(destination));
        }

        public static bool TryCopyTo<T>(this Vector256<T> vector, Span<T> destination) where T : struct
        {
            if (destination.Length < Vector256<T>.Count)
                return false;
            vector.StoreUnsafe(ref MemoryMarshal.GetReference(destination));
            return true;
        }
    }
}
