// Written by scripts/gen-vectors.py: change that script, not this file.

#nullable enable annotations
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace System.Runtime.Intrinsics
{
    [Intrinsic]
    public readonly struct Vector128<T> : IEquatable<Vector128<T>> where T : struct
    {
        internal readonly ulong _00;
        internal readonly ulong _01;

        public static int Count
        {
            [Intrinsic]
            get
            {
                Scalar<T>.ThrowIfUnsupported();
                return 16 / Unsafe.SizeOf<T>();
            }
        }

        public static Vector128<T> Zero
        {
            [Intrinsic]
            get => default;
        }

        public static Vector128<T> One
        {
            [Intrinsic]
            get => Vector128.Create(Scalar<T>.One());
        }

        public static Vector128<T> AllBitsSet
        {
            [Intrinsic]
            get => Vector128.Create(Scalar<T>.AllBitsSet());
        }

        // 0, 1, 2, ...
        public static Vector128<T> Indices
        {
            [Intrinsic]
            get
            {
                Unsafe.SkipInit(out Vector128<T> result);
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
        public static Vector128<T> operator +(Vector128<T> left, Vector128<T> right)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Add(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator -(Vector128<T> left, Vector128<T> right)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Subtract(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator *(Vector128<T> left, Vector128<T> right)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Multiply(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator *(Vector128<T> left, T right)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Multiply(left.GetElementUnsafe(i), right));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator *(T left, Vector128<T> right)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Multiply(left, right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator /(Vector128<T> left, Vector128<T> right)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Divide(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator /(Vector128<T> left, T right)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Divide(left.GetElementUnsafe(i), right));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator -(Vector128<T> vector)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Negate(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator +(Vector128<T> value) => value;

        [Intrinsic]
        public static Vector128<T> operator &(Vector128<T> left, Vector128<T> right)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < 2; i++)
                Vector128.Lane(ref result, i) = Vector128.Lane(ref left, i) & Vector128.Lane(ref right, i);
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator |(Vector128<T> left, Vector128<T> right)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < 2; i++)
                Vector128.Lane(ref result, i) = Vector128.Lane(ref left, i) | Vector128.Lane(ref right, i);
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator ^(Vector128<T> left, Vector128<T> right)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < 2; i++)
                Vector128.Lane(ref result, i) = Vector128.Lane(ref left, i) ^ Vector128.Lane(ref right, i);
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator ~(Vector128<T> vector)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < 2; i++)
                Vector128.Lane(ref result, i) = ~Vector128.Lane(ref vector, i);
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator <<(Vector128<T> value, int shiftCount)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.ShiftLeft(value.GetElementUnsafe(i), shiftCount));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator >>(Vector128<T> value, int shiftCount)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.ShiftRightArithmetic(value.GetElementUnsafe(i), shiftCount));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> operator >>>(Vector128<T> value, int shiftCount)
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.ShiftRightLogical(value.GetElementUnsafe(i), shiftCount));
            return result;
        }

        [Intrinsic]
        public static bool operator ==(Vector128<T> left, Vector128<T> right)
        {
            for (int i = 0; i < Count; i++)
            {
                if (!Scalar<T>.Equals(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        [Intrinsic]
        public static bool operator !=(Vector128<T> left, Vector128<T> right)
        {
            for (int i = 0; i < Count; i++)
            {
                if (!Scalar<T>.Equals(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }
            return false;
        }

        // Unlike ==, a NaN element equals a NaN element, as double.Equals.
        public bool Equals(Vector128<T> other)
        {
            for (int i = 0; i < Count; i++)
            {
                if (!Scalar<T>.ObjectEquals(GetElementUnsafe(i), other.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        public override bool Equals(object? obj) => obj is Vector128<T> other && Equals(other);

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
            return Unsafe.Add(ref Unsafe.As<Vector128<T>, T>(ref Unsafe.AsRef(in this)), index);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetElementUnsafe(int index, T value)
        {
            Scalar<T>.ThrowIfUnsupported();
            Unsafe.Add(ref Unsafe.As<Vector128<T>, T>(ref Unsafe.AsRef(in this)), index) = value;
        }
    }

    public static class Vector128
    {
        public static bool IsHardwareAccelerated
        {
            [Intrinsic]
            get => false;
        }

        [Intrinsic]
        public static Vector128<TTo> As<TFrom, TTo>(this Vector128<TFrom> vector)
            where TFrom : struct
            where TTo : struct
        {
            Scalar<TFrom>.ThrowIfUnsupported();
            Scalar<TTo>.ThrowIfUnsupported();
            return Unsafe.As<Vector128<TFrom>, Vector128<TTo>>(ref vector);
        }

        [Intrinsic]
        public static Vector128<byte> AsByte<T>(this Vector128<T> vector) where T : struct => vector.As<T, byte>();

        [Intrinsic]
        public static Vector128<sbyte> AsSByte<T>(this Vector128<T> vector) where T : struct => vector.As<T, sbyte>();

        [Intrinsic]
        public static Vector128<short> AsInt16<T>(this Vector128<T> vector) where T : struct => vector.As<T, short>();

        [Intrinsic]
        public static Vector128<ushort> AsUInt16<T>(this Vector128<T> vector) where T : struct => vector.As<T, ushort>();

        [Intrinsic]
        public static Vector128<int> AsInt32<T>(this Vector128<T> vector) where T : struct => vector.As<T, int>();

        [Intrinsic]
        public static Vector128<uint> AsUInt32<T>(this Vector128<T> vector) where T : struct => vector.As<T, uint>();

        [Intrinsic]
        public static Vector128<long> AsInt64<T>(this Vector128<T> vector) where T : struct => vector.As<T, long>();

        [Intrinsic]
        public static Vector128<ulong> AsUInt64<T>(this Vector128<T> vector) where T : struct => vector.As<T, ulong>();

        [Intrinsic]
        public static Vector128<nint> AsNInt<T>(this Vector128<T> vector) where T : struct => vector.As<T, nint>();

        [Intrinsic]
        public static Vector128<nuint> AsNUInt<T>(this Vector128<T> vector) where T : struct => vector.As<T, nuint>();

        [Intrinsic]
        public static Vector128<float> AsSingle<T>(this Vector128<T> vector) where T : struct => vector.As<T, float>();

        [Intrinsic]
        public static Vector128<double> AsDouble<T>(this Vector128<T> vector) where T : struct => vector.As<T, double>();

        [Intrinsic]
        public static Vector128<T> Create<T>(T value) where T : struct
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Vector128<T>.Count; i++)
                result.SetElementUnsafe(i, value);
            return result;
        }

        [Intrinsic]
        public static Vector128<byte> Create(byte value) => Create<byte>(value);

        [Intrinsic]
        public static Vector128<sbyte> Create(sbyte value) => Create<sbyte>(value);

        [Intrinsic]
        public static Vector128<short> Create(short value) => Create<short>(value);

        [Intrinsic]
        public static Vector128<ushort> Create(ushort value) => Create<ushort>(value);

        [Intrinsic]
        public static Vector128<int> Create(int value) => Create<int>(value);

        [Intrinsic]
        public static Vector128<uint> Create(uint value) => Create<uint>(value);

        [Intrinsic]
        public static Vector128<long> Create(long value) => Create<long>(value);

        [Intrinsic]
        public static Vector128<ulong> Create(ulong value) => Create<ulong>(value);

        [Intrinsic]
        public static Vector128<nint> Create(nint value) => Create<nint>(value);

        [Intrinsic]
        public static Vector128<nuint> Create(nuint value) => Create<nuint>(value);

        [Intrinsic]
        public static Vector128<float> Create(float value) => Create<float>(value);

        [Intrinsic]
        public static Vector128<double> Create(double value) => Create<double>(value);

        [Intrinsic]
        public static Vector128<byte> Create(byte e0, byte e1, byte e2, byte e3, byte e4, byte e5, byte e6, byte e7, byte e8, byte e9, byte e10, byte e11, byte e12, byte e13, byte e14, byte e15)
        {
            Unsafe.SkipInit(out Vector128<byte> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            result.SetElementUnsafe(2, e2);
            result.SetElementUnsafe(3, e3);
            result.SetElementUnsafe(4, e4);
            result.SetElementUnsafe(5, e5);
            result.SetElementUnsafe(6, e6);
            result.SetElementUnsafe(7, e7);
            result.SetElementUnsafe(8, e8);
            result.SetElementUnsafe(9, e9);
            result.SetElementUnsafe(10, e10);
            result.SetElementUnsafe(11, e11);
            result.SetElementUnsafe(12, e12);
            result.SetElementUnsafe(13, e13);
            result.SetElementUnsafe(14, e14);
            result.SetElementUnsafe(15, e15);
            return result;
        }

        [Intrinsic]
        public static Vector128<sbyte> Create(sbyte e0, sbyte e1, sbyte e2, sbyte e3, sbyte e4, sbyte e5, sbyte e6, sbyte e7, sbyte e8, sbyte e9, sbyte e10, sbyte e11, sbyte e12, sbyte e13, sbyte e14, sbyte e15)
        {
            Unsafe.SkipInit(out Vector128<sbyte> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            result.SetElementUnsafe(2, e2);
            result.SetElementUnsafe(3, e3);
            result.SetElementUnsafe(4, e4);
            result.SetElementUnsafe(5, e5);
            result.SetElementUnsafe(6, e6);
            result.SetElementUnsafe(7, e7);
            result.SetElementUnsafe(8, e8);
            result.SetElementUnsafe(9, e9);
            result.SetElementUnsafe(10, e10);
            result.SetElementUnsafe(11, e11);
            result.SetElementUnsafe(12, e12);
            result.SetElementUnsafe(13, e13);
            result.SetElementUnsafe(14, e14);
            result.SetElementUnsafe(15, e15);
            return result;
        }

        [Intrinsic]
        public static Vector128<short> Create(short e0, short e1, short e2, short e3, short e4, short e5, short e6, short e7)
        {
            Unsafe.SkipInit(out Vector128<short> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            result.SetElementUnsafe(2, e2);
            result.SetElementUnsafe(3, e3);
            result.SetElementUnsafe(4, e4);
            result.SetElementUnsafe(5, e5);
            result.SetElementUnsafe(6, e6);
            result.SetElementUnsafe(7, e7);
            return result;
        }

        [Intrinsic]
        public static Vector128<ushort> Create(ushort e0, ushort e1, ushort e2, ushort e3, ushort e4, ushort e5, ushort e6, ushort e7)
        {
            Unsafe.SkipInit(out Vector128<ushort> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            result.SetElementUnsafe(2, e2);
            result.SetElementUnsafe(3, e3);
            result.SetElementUnsafe(4, e4);
            result.SetElementUnsafe(5, e5);
            result.SetElementUnsafe(6, e6);
            result.SetElementUnsafe(7, e7);
            return result;
        }

        [Intrinsic]
        public static Vector128<int> Create(int e0, int e1, int e2, int e3)
        {
            Unsafe.SkipInit(out Vector128<int> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            result.SetElementUnsafe(2, e2);
            result.SetElementUnsafe(3, e3);
            return result;
        }

        [Intrinsic]
        public static Vector128<uint> Create(uint e0, uint e1, uint e2, uint e3)
        {
            Unsafe.SkipInit(out Vector128<uint> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            result.SetElementUnsafe(2, e2);
            result.SetElementUnsafe(3, e3);
            return result;
        }

        [Intrinsic]
        public static Vector128<long> Create(long e0, long e1)
        {
            Unsafe.SkipInit(out Vector128<long> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            return result;
        }

        [Intrinsic]
        public static Vector128<ulong> Create(ulong e0, ulong e1)
        {
            Unsafe.SkipInit(out Vector128<ulong> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            return result;
        }

        [Intrinsic]
        public static Vector128<float> Create(float e0, float e1, float e2, float e3)
        {
            Unsafe.SkipInit(out Vector128<float> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            result.SetElementUnsafe(2, e2);
            result.SetElementUnsafe(3, e3);
            return result;
        }

        [Intrinsic]
        public static Vector128<double> Create(double e0, double e1)
        {
            Unsafe.SkipInit(out Vector128<double> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            return result;
        }

        public static Vector128<byte> Create(Vector64<byte> lower, Vector64<byte> upper) => Combine(lower, upper);

        public static Vector128<sbyte> Create(Vector64<sbyte> lower, Vector64<sbyte> upper) => Combine(lower, upper);

        public static Vector128<short> Create(Vector64<short> lower, Vector64<short> upper) => Combine(lower, upper);

        public static Vector128<ushort> Create(Vector64<ushort> lower, Vector64<ushort> upper) => Combine(lower, upper);

        public static Vector128<int> Create(Vector64<int> lower, Vector64<int> upper) => Combine(lower, upper);

        public static Vector128<uint> Create(Vector64<uint> lower, Vector64<uint> upper) => Combine(lower, upper);

        public static Vector128<long> Create(Vector64<long> lower, Vector64<long> upper) => Combine(lower, upper);

        public static Vector128<ulong> Create(Vector64<ulong> lower, Vector64<ulong> upper) => Combine(lower, upper);

        public static Vector128<nint> Create(Vector64<nint> lower, Vector64<nint> upper) => Combine(lower, upper);

        public static Vector128<nuint> Create(Vector64<nuint> lower, Vector64<nuint> upper) => Combine(lower, upper);

        public static Vector128<float> Create(Vector64<float> lower, Vector64<float> upper) => Combine(lower, upper);

        public static Vector128<double> Create(Vector64<double> lower, Vector64<double> upper) => Combine(lower, upper);

        public static Vector128<T> Create<T>(Vector64<T> lower, Vector64<T> upper) where T : struct => Combine(lower, upper);

        // The value in each half.
        public static Vector128<T> Create<T>(Vector64<T> value) where T : struct => Combine(value, value);

        internal static Vector128<T> Combine<T>(Vector64<T> lower, Vector64<T> upper) where T : struct
        {
            Unsafe.SkipInit(out Vector128<T> result);
            Unsafe.As<Vector128<T>, Vector64<T>>(ref result) = lower;
            Unsafe.Add(ref Unsafe.As<Vector128<T>, Vector64<T>>(ref result), 1) = upper;
            return result;
        }

        public static Vector128<T> Create<T>(ReadOnlySpan<T> values) where T : struct
        {
            if (values.Length < Vector128<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(values));
            return LoadUnsafe(ref MemoryMarshal.GetReference(values));
        }

        public static Vector128<T> Create<T>(T[] values) where T : struct
        {
            if (values.Length < Vector128<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(values));
            return LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(values));
        }

        public static Vector128<T> Create<T>(T[] values, int index) where T : struct
        {
            if (index < 0 || values.Length - index < Vector128<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(values), (nuint)index);
        }

        [Intrinsic]
        public static Vector128<T> CreateScalar<T>(T value) where T : struct
        {
            Vector128<T> result = default;
            result.SetElementUnsafe(0, value);
            return result;
        }

        [Intrinsic]
        public static Vector128<T> CreateScalarUnsafe<T>(T value) where T : struct
        {
            Unsafe.SkipInit(out Vector128<T> result);
            result.SetElementUnsafe(0, value);
            return result;
        }

        [Intrinsic]
        public static Vector128<byte> CreateScalar(byte value) => CreateScalar<byte>(value);

        [Intrinsic]
        public static Vector128<byte> CreateScalarUnsafe(byte value) => CreateScalarUnsafe<byte>(value);

        [Intrinsic]
        public static Vector128<sbyte> CreateScalar(sbyte value) => CreateScalar<sbyte>(value);

        [Intrinsic]
        public static Vector128<sbyte> CreateScalarUnsafe(sbyte value) => CreateScalarUnsafe<sbyte>(value);

        [Intrinsic]
        public static Vector128<short> CreateScalar(short value) => CreateScalar<short>(value);

        [Intrinsic]
        public static Vector128<short> CreateScalarUnsafe(short value) => CreateScalarUnsafe<short>(value);

        [Intrinsic]
        public static Vector128<ushort> CreateScalar(ushort value) => CreateScalar<ushort>(value);

        [Intrinsic]
        public static Vector128<ushort> CreateScalarUnsafe(ushort value) => CreateScalarUnsafe<ushort>(value);

        [Intrinsic]
        public static Vector128<int> CreateScalar(int value) => CreateScalar<int>(value);

        [Intrinsic]
        public static Vector128<int> CreateScalarUnsafe(int value) => CreateScalarUnsafe<int>(value);

        [Intrinsic]
        public static Vector128<uint> CreateScalar(uint value) => CreateScalar<uint>(value);

        [Intrinsic]
        public static Vector128<uint> CreateScalarUnsafe(uint value) => CreateScalarUnsafe<uint>(value);

        [Intrinsic]
        public static Vector128<long> CreateScalar(long value) => CreateScalar<long>(value);

        [Intrinsic]
        public static Vector128<long> CreateScalarUnsafe(long value) => CreateScalarUnsafe<long>(value);

        [Intrinsic]
        public static Vector128<ulong> CreateScalar(ulong value) => CreateScalar<ulong>(value);

        [Intrinsic]
        public static Vector128<ulong> CreateScalarUnsafe(ulong value) => CreateScalarUnsafe<ulong>(value);

        [Intrinsic]
        public static Vector128<nint> CreateScalar(nint value) => CreateScalar<nint>(value);

        [Intrinsic]
        public static Vector128<nint> CreateScalarUnsafe(nint value) => CreateScalarUnsafe<nint>(value);

        [Intrinsic]
        public static Vector128<nuint> CreateScalar(nuint value) => CreateScalar<nuint>(value);

        [Intrinsic]
        public static Vector128<nuint> CreateScalarUnsafe(nuint value) => CreateScalarUnsafe<nuint>(value);

        [Intrinsic]
        public static Vector128<float> CreateScalar(float value) => CreateScalar<float>(value);

        [Intrinsic]
        public static Vector128<float> CreateScalarUnsafe(float value) => CreateScalarUnsafe<float>(value);

        [Intrinsic]
        public static Vector128<double> CreateScalar(double value) => CreateScalar<double>(value);

        [Intrinsic]
        public static Vector128<double> CreateScalarUnsafe(double value) => CreateScalarUnsafe<double>(value);

        [Intrinsic]
        public static T GetElement<T>(this Vector128<T> vector, int index) where T : struct
        {
            if ((uint)index >= (uint)Vector128<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return vector.GetElementUnsafe(index);
        }

        [Intrinsic]
        public static Vector128<T> WithElement<T>(this Vector128<T> vector, int index, T value) where T : struct
        {
            if ((uint)index >= (uint)Vector128<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            Vector128<T> result = vector;
            result.SetElementUnsafe(index, value);
            return result;
        }

        [Intrinsic]
        public static T ToScalar<T>(this Vector128<T> vector) where T : struct => vector.GetElementUnsafe(0);

        [Intrinsic]
        public static Vector64<T> GetLower<T>(this Vector128<T> vector) where T : struct
            => Unsafe.As<Vector128<T>, Vector64<T>>(ref vector);

        [Intrinsic]
        public static Vector64<T> GetUpper<T>(this Vector128<T> vector) where T : struct
            => Unsafe.Add(ref Unsafe.As<Vector128<T>, Vector64<T>>(ref vector), 1);

        [Intrinsic]
        public static Vector128<T> WithLower<T>(this Vector128<T> vector, Vector64<T> value) where T : struct
            => Combine(value, vector.GetUpper());

        [Intrinsic]
        public static Vector128<T> WithUpper<T>(this Vector128<T> vector, Vector64<T> value) where T : struct
            => Combine(vector.GetLower(), value);

        [Intrinsic]
        public static Vector256<T> ToVector256<T>(this Vector128<T> vector) where T : struct
            => Vector256.Combine(vector, default(Vector128<T>));

        [Intrinsic]
        public static Vector256<T> ToVector256Unsafe<T>(this Vector128<T> vector) where T : struct
        {
            Unsafe.SkipInit(out Vector256<T> result);
            Unsafe.As<Vector256<T>, Vector128<T>>(ref result) = vector;
            return result;
        }

        [Intrinsic]
        public static Vector128<T> Add<T>(Vector128<T> left, Vector128<T> right) where T : struct => left + right;

        [Intrinsic]
        public static Vector128<T> Subtract<T>(Vector128<T> left, Vector128<T> right) where T : struct => left - right;

        [Intrinsic]
        public static Vector128<T> Multiply<T>(Vector128<T> left, Vector128<T> right) where T : struct => left * right;

        [Intrinsic]
        public static Vector128<T> Divide<T>(Vector128<T> left, Vector128<T> right) where T : struct => left / right;

        [Intrinsic]
        public static Vector128<T> Multiply<T>(Vector128<T> left, T right) where T : struct => left * right;

        [Intrinsic]
        public static Vector128<T> Multiply<T>(T left, Vector128<T> right) where T : struct => left * right;

        [Intrinsic]
        public static Vector128<T> Divide<T>(Vector128<T> left, T right) where T : struct => left / right;

        [Intrinsic]
        public static Vector128<T> Negate<T>(Vector128<T> vector) where T : struct => -vector;

        [Intrinsic]
        public static Vector128<T> OnesComplement<T>(Vector128<T> vector) where T : struct => ~vector;

        [Intrinsic]
        public static Vector128<T> BitwiseAnd<T>(Vector128<T> left, Vector128<T> right) where T : struct => left & right;

        [Intrinsic]
        public static Vector128<T> BitwiseOr<T>(Vector128<T> left, Vector128<T> right) where T : struct => left | right;

        [Intrinsic]
        public static Vector128<T> Xor<T>(Vector128<T> left, Vector128<T> right) where T : struct => left ^ right;

        [Intrinsic]
        public static Vector128<T> AndNot<T>(Vector128<T> left, Vector128<T> right) where T : struct => left & ~right;

        [Intrinsic]
        public static Vector128<T> ConditionalSelect<T>(Vector128<T> condition, Vector128<T> left, Vector128<T> right) where T : struct
            => (left & condition) | (right & ~condition);

        [Intrinsic]
        public static Vector128<T> Abs<T>(Vector128<T> vector) where T : struct
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Vector128<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Abs(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> Sqrt<T>(Vector128<T> vector) where T : struct
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Vector128<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Sqrt(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> Min<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Vector128<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Min(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> Max<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Vector128<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Max(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<float> Floor(Vector128<float> vector)
        {
            Unsafe.SkipInit(out Vector128<float> result);
            for (int i = 0; i < Vector128<float>.Count; i++)
                result.SetElementUnsafe(i, MathF.Floor(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<double> Floor(Vector128<double> vector)
        {
            Unsafe.SkipInit(out Vector128<double> result);
            for (int i = 0; i < Vector128<double>.Count; i++)
                result.SetElementUnsafe(i, Math.Floor(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<float> Ceiling(Vector128<float> vector)
        {
            Unsafe.SkipInit(out Vector128<float> result);
            for (int i = 0; i < Vector128<float>.Count; i++)
                result.SetElementUnsafe(i, MathF.Ceiling(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<double> Ceiling(Vector128<double> vector)
        {
            Unsafe.SkipInit(out Vector128<double> result);
            for (int i = 0; i < Vector128<double>.Count; i++)
                result.SetElementUnsafe(i, Math.Ceiling(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<float> Round(Vector128<float> vector)
        {
            Unsafe.SkipInit(out Vector128<float> result);
            for (int i = 0; i < Vector128<float>.Count; i++)
                result.SetElementUnsafe(i, MathF.Round(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<double> Round(Vector128<double> vector)
        {
            Unsafe.SkipInit(out Vector128<double> result);
            for (int i = 0; i < Vector128<double>.Count; i++)
                result.SetElementUnsafe(i, Math.Round(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<float> Truncate(Vector128<float> vector)
        {
            Unsafe.SkipInit(out Vector128<float> result);
            for (int i = 0; i < Vector128<float>.Count; i++)
                result.SetElementUnsafe(i, MathF.Truncate(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<double> Truncate(Vector128<double> vector)
        {
            Unsafe.SkipInit(out Vector128<double> result);
            for (int i = 0; i < Vector128<double>.Count; i++)
                result.SetElementUnsafe(i, Math.Truncate(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<float> Round(Vector128<float> vector, MidpointRounding mode)
        {
            Unsafe.SkipInit(out Vector128<float> result);
            for (int i = 0; i < Vector128<float>.Count; i++)
                result.SetElementUnsafe(i, (float)Math.Round((double)vector.GetElementUnsafe(i), mode));
            return result;
        }

        [Intrinsic]
        public static Vector128<double> Round(Vector128<double> vector, MidpointRounding mode)
        {
            Unsafe.SkipInit(out Vector128<double> result);
            for (int i = 0; i < Vector128<double>.Count; i++)
                result.SetElementUnsafe(i, Math.Round(vector.GetElementUnsafe(i), mode));
            return result;
        }

        [Intrinsic]
        public static Vector128<T> Equals<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Vector128<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Equals(left.GetElementUnsafe(i), right.GetElementUnsafe(i)) ? Scalar<T>.AllBitsSet() : default);
            return result;
        }

        [Intrinsic]
        public static bool EqualsAll<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            for (int i = 0; i < Vector128<T>.Count; i++)
            {
                if (!Scalar<T>.Equals(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        [Intrinsic]
        public static bool EqualsAny<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            for (int i = 0; i < Vector128<T>.Count; i++)
            {
                if (Scalar<T>.Equals(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }
            return false;
        }

        [Intrinsic]
        public static Vector128<T> LessThan<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Vector128<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.LessThan(left.GetElementUnsafe(i), right.GetElementUnsafe(i)) ? Scalar<T>.AllBitsSet() : default);
            return result;
        }

        [Intrinsic]
        public static bool LessThanAll<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            for (int i = 0; i < Vector128<T>.Count; i++)
            {
                if (!Scalar<T>.LessThan(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        [Intrinsic]
        public static bool LessThanAny<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            for (int i = 0; i < Vector128<T>.Count; i++)
            {
                if (Scalar<T>.LessThan(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }
            return false;
        }

        [Intrinsic]
        public static Vector128<T> LessThanOrEqual<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Vector128<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.LessThanOrEqual(left.GetElementUnsafe(i), right.GetElementUnsafe(i)) ? Scalar<T>.AllBitsSet() : default);
            return result;
        }

        [Intrinsic]
        public static bool LessThanOrEqualAll<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            for (int i = 0; i < Vector128<T>.Count; i++)
            {
                if (!Scalar<T>.LessThanOrEqual(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        [Intrinsic]
        public static bool LessThanOrEqualAny<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            for (int i = 0; i < Vector128<T>.Count; i++)
            {
                if (Scalar<T>.LessThanOrEqual(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }
            return false;
        }

        [Intrinsic]
        public static Vector128<T> GreaterThan<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Vector128<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.GreaterThan(left.GetElementUnsafe(i), right.GetElementUnsafe(i)) ? Scalar<T>.AllBitsSet() : default);
            return result;
        }

        [Intrinsic]
        public static bool GreaterThanAll<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            for (int i = 0; i < Vector128<T>.Count; i++)
            {
                if (!Scalar<T>.GreaterThan(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        [Intrinsic]
        public static bool GreaterThanAny<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            for (int i = 0; i < Vector128<T>.Count; i++)
            {
                if (Scalar<T>.GreaterThan(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }
            return false;
        }

        [Intrinsic]
        public static Vector128<T> GreaterThanOrEqual<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector128<T> result);
            for (int i = 0; i < Vector128<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.GreaterThanOrEqual(left.GetElementUnsafe(i), right.GetElementUnsafe(i)) ? Scalar<T>.AllBitsSet() : default);
            return result;
        }

        [Intrinsic]
        public static bool GreaterThanOrEqualAll<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            for (int i = 0; i < Vector128<T>.Count; i++)
            {
                if (!Scalar<T>.GreaterThanOrEqual(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        [Intrinsic]
        public static bool GreaterThanOrEqualAny<T>(Vector128<T> left, Vector128<T> right) where T : struct
        {
            for (int i = 0; i < Vector128<T>.Count; i++)
            {
                if (Scalar<T>.GreaterThanOrEqual(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }
            return false;
        }

        [Intrinsic]
        public static Vector128<byte> ShiftLeft(Vector128<byte> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector128<sbyte> ShiftLeft(Vector128<sbyte> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector128<short> ShiftLeft(Vector128<short> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector128<ushort> ShiftLeft(Vector128<ushort> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector128<int> ShiftLeft(Vector128<int> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector128<uint> ShiftLeft(Vector128<uint> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector128<long> ShiftLeft(Vector128<long> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector128<ulong> ShiftLeft(Vector128<ulong> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector128<nint> ShiftLeft(Vector128<nint> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector128<nuint> ShiftLeft(Vector128<nuint> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector128<byte> ShiftRightLogical(Vector128<byte> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector128<sbyte> ShiftRightLogical(Vector128<sbyte> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector128<short> ShiftRightLogical(Vector128<short> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector128<ushort> ShiftRightLogical(Vector128<ushort> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector128<int> ShiftRightLogical(Vector128<int> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector128<uint> ShiftRightLogical(Vector128<uint> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector128<long> ShiftRightLogical(Vector128<long> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector128<ulong> ShiftRightLogical(Vector128<ulong> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector128<nint> ShiftRightLogical(Vector128<nint> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector128<nuint> ShiftRightLogical(Vector128<nuint> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector128<sbyte> ShiftRightArithmetic(Vector128<sbyte> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector128<short> ShiftRightArithmetic(Vector128<short> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector128<int> ShiftRightArithmetic(Vector128<int> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector128<long> ShiftRightArithmetic(Vector128<long> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector128<nint> ShiftRightArithmetic(Vector128<nint> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector128<double> ConvertToDouble(Vector128<long> vector)
        {
            Unsafe.SkipInit(out Vector128<double> result);
            for (int i = 0; i < Vector128<long>.Count; i++)
                result.SetElementUnsafe(i, (double)vector.GetElementUnsafe(i));
            return result;
        }

        [Intrinsic]
        public static Vector128<double> ConvertToDouble(Vector128<ulong> vector)
        {
            Unsafe.SkipInit(out Vector128<double> result);
            for (int i = 0; i < Vector128<ulong>.Count; i++)
                result.SetElementUnsafe(i, (double)vector.GetElementUnsafe(i));
            return result;
        }

        [Intrinsic]
        public static Vector128<float> ConvertToSingle(Vector128<int> vector)
        {
            Unsafe.SkipInit(out Vector128<float> result);
            for (int i = 0; i < Vector128<int>.Count; i++)
                result.SetElementUnsafe(i, (float)vector.GetElementUnsafe(i));
            return result;
        }

        [Intrinsic]
        public static Vector128<float> ConvertToSingle(Vector128<uint> vector)
        {
            Unsafe.SkipInit(out Vector128<float> result);
            for (int i = 0; i < Vector128<uint>.Count; i++)
                result.SetElementUnsafe(i, (float)vector.GetElementUnsafe(i));
            return result;
        }

        [Intrinsic]
        public static Vector128<int> ConvertToInt32(Vector128<float> vector)
        {
            Unsafe.SkipInit(out Vector128<int> result);
            for (int i = 0; i < Vector128<float>.Count; i++)
                result.SetElementUnsafe(i, VectorMath.ToInt32(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<uint> ConvertToUInt32(Vector128<float> vector)
        {
            Unsafe.SkipInit(out Vector128<uint> result);
            for (int i = 0; i < Vector128<float>.Count; i++)
                result.SetElementUnsafe(i, VectorMath.ToUInt32(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<long> ConvertToInt64(Vector128<double> vector)
        {
            Unsafe.SkipInit(out Vector128<long> result);
            for (int i = 0; i < Vector128<double>.Count; i++)
                result.SetElementUnsafe(i, VectorMath.ToInt64(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector128<ulong> ConvertToUInt64(Vector128<double> vector)
        {
            Unsafe.SkipInit(out Vector128<ulong> result);
            for (int i = 0; i < Vector128<double>.Count; i++)
                result.SetElementUnsafe(i, VectorMath.ToUInt64(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static T Sum<T>(Vector128<T> vector) where T : struct
            => Scalar<T>.Add(Vector64.Sum(vector.GetLower()), Vector64.Sum(vector.GetUpper()));

        [Intrinsic]
        public static T Dot<T>(Vector128<T> left, Vector128<T> right) where T : struct => Sum(left * right);

        [Intrinsic]
        public static uint ExtractMostSignificantBits<T>(this Vector128<T> vector) where T : struct
        {
            uint bits = 0;
            for (int i = 0; i < Vector128<T>.Count; i++)
                bits |= Scalar<T>.ExtractMostSignificantBit(vector.GetElementUnsafe(i)) << i;
            return bits;
        }

#pragma warning disable CS8500 // a pointer to T, which may be any struct, as in .NET
        [Intrinsic]
        public static unsafe Vector128<T> Load<T>(T* source) where T : struct => LoadUnsafe(ref *source);

        [Intrinsic]
        public static unsafe void Store<T>(this Vector128<T> source, T* destination) where T : struct => source.StoreUnsafe(ref *destination);
#pragma warning restore CS8500

        [Intrinsic]
        public static Vector128<T> LoadUnsafe<T>(ref readonly T source) where T : struct
        {
            Scalar<T>.ThrowIfUnsupported();
            return Unsafe.ReadUnaligned<Vector128<T>>(in Unsafe.As<T, byte>(ref Unsafe.AsRef(in source)));
        }

        [Intrinsic]
        public static Vector128<T> LoadUnsafe<T>(ref readonly T source, nuint elementOffset) where T : struct
        {
            Scalar<T>.ThrowIfUnsupported();
            return Unsafe.ReadUnaligned<Vector128<T>>(in Unsafe.As<T, byte>(ref Unsafe.Add(ref Unsafe.AsRef(in source), (nint)elementOffset)));
        }

        [Intrinsic]
        public static void StoreUnsafe<T>(this Vector128<T> source, ref T destination) where T : struct
        {
            Scalar<T>.ThrowIfUnsupported();
            Unsafe.WriteUnaligned(ref Unsafe.As<T, byte>(ref destination), source);
        }

        [Intrinsic]
        public static void StoreUnsafe<T>(this Vector128<T> source, ref T destination, nuint elementOffset) where T : struct
        {
            Scalar<T>.ThrowIfUnsupported();
            Unsafe.WriteUnaligned(ref Unsafe.As<T, byte>(ref Unsafe.Add(ref destination, (nint)elementOffset)), source);
        }

        public static void CopyTo<T>(this Vector128<T> vector, T[] destination) where T : struct
        {
            if (destination.Length < Vector128<T>.Count)
                throw new ArgumentException("Destination is too short.", nameof(destination));
            vector.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(destination));
        }

        public static void CopyTo<T>(this Vector128<T> vector, T[] destination, int startIndex) where T : struct
        {
            if ((uint)startIndex >= (uint)destination.Length)
                throw new ArgumentOutOfRangeException(nameof(startIndex));
            if (destination.Length - startIndex < Vector128<T>.Count)
                throw new ArgumentException("Destination is too short.", nameof(destination));
            vector.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(destination), (nuint)startIndex);
        }

        public static void CopyTo<T>(this Vector128<T> vector, Span<T> destination) where T : struct
        {
            if (destination.Length < Vector128<T>.Count)
                throw new ArgumentException("Destination is too short.", nameof(destination));
            vector.StoreUnsafe(ref MemoryMarshal.GetReference(destination));
        }

        public static bool TryCopyTo<T>(this Vector128<T> vector, Span<T> destination) where T : struct
        {
            if (destination.Length < Vector128<T>.Count)
                return false;
            vector.StoreUnsafe(ref MemoryMarshal.GetReference(destination));
            return true;
        }

        // Lane i of the vector as a ulong, for the bitwise operators.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ref ulong Lane<T>(ref Vector128<T> vector, int i) where T : struct
            => ref Unsafe.Add(ref Unsafe.As<Vector128<T>, ulong>(ref vector), i);
    }
}
