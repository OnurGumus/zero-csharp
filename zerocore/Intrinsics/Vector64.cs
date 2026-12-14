// Written by scripts/gen-vectors.py: change that script, not this file.

#nullable enable annotations
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace System.Runtime.Intrinsics
{
    [Intrinsic]
    public readonly struct Vector64<T> : IEquatable<Vector64<T>> where T : struct
    {
        internal readonly ulong _00;

        public static int Count
        {
            [Intrinsic]
            get
            {
                Scalar<T>.ThrowIfUnsupported();
                return 8 / Unsafe.SizeOf<T>();
            }
        }

        public static Vector64<T> Zero
        {
            [Intrinsic]
            get => default;
        }

        public static Vector64<T> One
        {
            [Intrinsic]
            get => Vector64.Create(Scalar<T>.One());
        }

        public static Vector64<T> AllBitsSet
        {
            [Intrinsic]
            get => Vector64.Create(Scalar<T>.AllBitsSet());
        }

        // 0, 1, 2, ...
        public static Vector64<T> Indices
        {
            [Intrinsic]
            get
            {
                Unsafe.SkipInit(out Vector64<T> result);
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
        public static Vector64<T> operator +(Vector64<T> left, Vector64<T> right)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Add(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator -(Vector64<T> left, Vector64<T> right)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Subtract(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator *(Vector64<T> left, Vector64<T> right)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Multiply(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator *(Vector64<T> left, T right)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Multiply(left.GetElementUnsafe(i), right));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator *(T left, Vector64<T> right)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Multiply(left, right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator /(Vector64<T> left, Vector64<T> right)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Divide(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator /(Vector64<T> left, T right)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Divide(left.GetElementUnsafe(i), right));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator -(Vector64<T> vector)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Negate(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator +(Vector64<T> value) => value;

        [Intrinsic]
        public static Vector64<T> operator &(Vector64<T> left, Vector64<T> right)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < 1; i++)
                Vector64.Lane(ref result, i) = Vector64.Lane(ref left, i) & Vector64.Lane(ref right, i);
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator |(Vector64<T> left, Vector64<T> right)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < 1; i++)
                Vector64.Lane(ref result, i) = Vector64.Lane(ref left, i) | Vector64.Lane(ref right, i);
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator ^(Vector64<T> left, Vector64<T> right)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < 1; i++)
                Vector64.Lane(ref result, i) = Vector64.Lane(ref left, i) ^ Vector64.Lane(ref right, i);
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator ~(Vector64<T> vector)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < 1; i++)
                Vector64.Lane(ref result, i) = ~Vector64.Lane(ref vector, i);
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator <<(Vector64<T> value, int shiftCount)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.ShiftLeft(value.GetElementUnsafe(i), shiftCount));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator >>(Vector64<T> value, int shiftCount)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.ShiftRightArithmetic(value.GetElementUnsafe(i), shiftCount));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> operator >>>(Vector64<T> value, int shiftCount)
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.ShiftRightLogical(value.GetElementUnsafe(i), shiftCount));
            return result;
        }

        [Intrinsic]
        public static bool operator ==(Vector64<T> left, Vector64<T> right)
        {
            for (int i = 0; i < Count; i++)
            {
                if (!Scalar<T>.Equals(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        [Intrinsic]
        public static bool operator !=(Vector64<T> left, Vector64<T> right)
        {
            for (int i = 0; i < Count; i++)
            {
                if (!Scalar<T>.Equals(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }
            return false;
        }

        // Unlike ==, a NaN element equals a NaN element, as double.Equals.
        public bool Equals(Vector64<T> other)
        {
            for (int i = 0; i < Count; i++)
            {
                if (!Scalar<T>.ObjectEquals(GetElementUnsafe(i), other.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        public override bool Equals(object? obj) => obj is Vector64<T> other && Equals(other);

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
            return Unsafe.Add(ref Unsafe.As<Vector64<T>, T>(ref Unsafe.AsRef(in this)), index);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetElementUnsafe(int index, T value)
        {
            Scalar<T>.ThrowIfUnsupported();
            Unsafe.Add(ref Unsafe.As<Vector64<T>, T>(ref Unsafe.AsRef(in this)), index) = value;
        }
    }

    public static class Vector64
    {
        public static bool IsHardwareAccelerated
        {
            [Intrinsic]
            get => false;
        }

        [Intrinsic]
        public static Vector64<TTo> As<TFrom, TTo>(this Vector64<TFrom> vector)
            where TFrom : struct
            where TTo : struct
        {
            Scalar<TFrom>.ThrowIfUnsupported();
            Scalar<TTo>.ThrowIfUnsupported();
            return Unsafe.As<Vector64<TFrom>, Vector64<TTo>>(ref vector);
        }

        [Intrinsic]
        public static Vector64<byte> AsByte<T>(this Vector64<T> vector) where T : struct => vector.As<T, byte>();

        [Intrinsic]
        public static Vector64<sbyte> AsSByte<T>(this Vector64<T> vector) where T : struct => vector.As<T, sbyte>();

        [Intrinsic]
        public static Vector64<short> AsInt16<T>(this Vector64<T> vector) where T : struct => vector.As<T, short>();

        [Intrinsic]
        public static Vector64<ushort> AsUInt16<T>(this Vector64<T> vector) where T : struct => vector.As<T, ushort>();

        [Intrinsic]
        public static Vector64<int> AsInt32<T>(this Vector64<T> vector) where T : struct => vector.As<T, int>();

        [Intrinsic]
        public static Vector64<uint> AsUInt32<T>(this Vector64<T> vector) where T : struct => vector.As<T, uint>();

        [Intrinsic]
        public static Vector64<long> AsInt64<T>(this Vector64<T> vector) where T : struct => vector.As<T, long>();

        [Intrinsic]
        public static Vector64<ulong> AsUInt64<T>(this Vector64<T> vector) where T : struct => vector.As<T, ulong>();

        [Intrinsic]
        public static Vector64<nint> AsNInt<T>(this Vector64<T> vector) where T : struct => vector.As<T, nint>();

        [Intrinsic]
        public static Vector64<nuint> AsNUInt<T>(this Vector64<T> vector) where T : struct => vector.As<T, nuint>();

        [Intrinsic]
        public static Vector64<float> AsSingle<T>(this Vector64<T> vector) where T : struct => vector.As<T, float>();

        [Intrinsic]
        public static Vector64<double> AsDouble<T>(this Vector64<T> vector) where T : struct => vector.As<T, double>();

        [Intrinsic]
        public static Vector64<T> Create<T>(T value) where T : struct
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Vector64<T>.Count; i++)
                result.SetElementUnsafe(i, value);
            return result;
        }

        [Intrinsic]
        public static Vector64<byte> Create(byte value) => Create<byte>(value);

        [Intrinsic]
        public static Vector64<sbyte> Create(sbyte value) => Create<sbyte>(value);

        [Intrinsic]
        public static Vector64<short> Create(short value) => Create<short>(value);

        [Intrinsic]
        public static Vector64<ushort> Create(ushort value) => Create<ushort>(value);

        [Intrinsic]
        public static Vector64<int> Create(int value) => Create<int>(value);

        [Intrinsic]
        public static Vector64<uint> Create(uint value) => Create<uint>(value);

        [Intrinsic]
        public static Vector64<long> Create(long value) => Create<long>(value);

        [Intrinsic]
        public static Vector64<ulong> Create(ulong value) => Create<ulong>(value);

        [Intrinsic]
        public static Vector64<nint> Create(nint value) => Create<nint>(value);

        [Intrinsic]
        public static Vector64<nuint> Create(nuint value) => Create<nuint>(value);

        [Intrinsic]
        public static Vector64<float> Create(float value) => Create<float>(value);

        [Intrinsic]
        public static Vector64<double> Create(double value) => Create<double>(value);

        [Intrinsic]
        public static Vector64<byte> Create(byte e0, byte e1, byte e2, byte e3, byte e4, byte e5, byte e6, byte e7)
        {
            Unsafe.SkipInit(out Vector64<byte> result);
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
        public static Vector64<sbyte> Create(sbyte e0, sbyte e1, sbyte e2, sbyte e3, sbyte e4, sbyte e5, sbyte e6, sbyte e7)
        {
            Unsafe.SkipInit(out Vector64<sbyte> result);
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
        public static Vector64<short> Create(short e0, short e1, short e2, short e3)
        {
            Unsafe.SkipInit(out Vector64<short> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            result.SetElementUnsafe(2, e2);
            result.SetElementUnsafe(3, e3);
            return result;
        }

        [Intrinsic]
        public static Vector64<ushort> Create(ushort e0, ushort e1, ushort e2, ushort e3)
        {
            Unsafe.SkipInit(out Vector64<ushort> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            result.SetElementUnsafe(2, e2);
            result.SetElementUnsafe(3, e3);
            return result;
        }

        [Intrinsic]
        public static Vector64<int> Create(int e0, int e1)
        {
            Unsafe.SkipInit(out Vector64<int> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            return result;
        }

        [Intrinsic]
        public static Vector64<uint> Create(uint e0, uint e1)
        {
            Unsafe.SkipInit(out Vector64<uint> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            return result;
        }

        [Intrinsic]
        public static Vector64<float> Create(float e0, float e1)
        {
            Unsafe.SkipInit(out Vector64<float> result);
            result.SetElementUnsafe(0, e0);
            result.SetElementUnsafe(1, e1);
            return result;
        }

        public static Vector64<T> Create<T>(ReadOnlySpan<T> values) where T : struct
        {
            if (values.Length < Vector64<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(values));
            return LoadUnsafe(ref MemoryMarshal.GetReference(values));
        }

        public static Vector64<T> Create<T>(T[] values) where T : struct
        {
            if (values.Length < Vector64<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(values));
            return LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(values));
        }

        public static Vector64<T> Create<T>(T[] values, int index) where T : struct
        {
            if (index < 0 || values.Length - index < Vector64<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(values), (nuint)index);
        }

        [Intrinsic]
        public static Vector64<T> CreateScalar<T>(T value) where T : struct
        {
            Vector64<T> result = default;
            result.SetElementUnsafe(0, value);
            return result;
        }

        [Intrinsic]
        public static Vector64<T> CreateScalarUnsafe<T>(T value) where T : struct
        {
            Unsafe.SkipInit(out Vector64<T> result);
            result.SetElementUnsafe(0, value);
            return result;
        }

        [Intrinsic]
        public static Vector64<byte> CreateScalar(byte value) => CreateScalar<byte>(value);

        [Intrinsic]
        public static Vector64<byte> CreateScalarUnsafe(byte value) => CreateScalarUnsafe<byte>(value);

        [Intrinsic]
        public static Vector64<sbyte> CreateScalar(sbyte value) => CreateScalar<sbyte>(value);

        [Intrinsic]
        public static Vector64<sbyte> CreateScalarUnsafe(sbyte value) => CreateScalarUnsafe<sbyte>(value);

        [Intrinsic]
        public static Vector64<short> CreateScalar(short value) => CreateScalar<short>(value);

        [Intrinsic]
        public static Vector64<short> CreateScalarUnsafe(short value) => CreateScalarUnsafe<short>(value);

        [Intrinsic]
        public static Vector64<ushort> CreateScalar(ushort value) => CreateScalar<ushort>(value);

        [Intrinsic]
        public static Vector64<ushort> CreateScalarUnsafe(ushort value) => CreateScalarUnsafe<ushort>(value);

        [Intrinsic]
        public static Vector64<int> CreateScalar(int value) => CreateScalar<int>(value);

        [Intrinsic]
        public static Vector64<int> CreateScalarUnsafe(int value) => CreateScalarUnsafe<int>(value);

        [Intrinsic]
        public static Vector64<uint> CreateScalar(uint value) => CreateScalar<uint>(value);

        [Intrinsic]
        public static Vector64<uint> CreateScalarUnsafe(uint value) => CreateScalarUnsafe<uint>(value);

        [Intrinsic]
        public static Vector64<long> CreateScalar(long value) => CreateScalar<long>(value);

        [Intrinsic]
        public static Vector64<long> CreateScalarUnsafe(long value) => CreateScalarUnsafe<long>(value);

        [Intrinsic]
        public static Vector64<ulong> CreateScalar(ulong value) => CreateScalar<ulong>(value);

        [Intrinsic]
        public static Vector64<ulong> CreateScalarUnsafe(ulong value) => CreateScalarUnsafe<ulong>(value);

        [Intrinsic]
        public static Vector64<nint> CreateScalar(nint value) => CreateScalar<nint>(value);

        [Intrinsic]
        public static Vector64<nint> CreateScalarUnsafe(nint value) => CreateScalarUnsafe<nint>(value);

        [Intrinsic]
        public static Vector64<nuint> CreateScalar(nuint value) => CreateScalar<nuint>(value);

        [Intrinsic]
        public static Vector64<nuint> CreateScalarUnsafe(nuint value) => CreateScalarUnsafe<nuint>(value);

        [Intrinsic]
        public static Vector64<float> CreateScalar(float value) => CreateScalar<float>(value);

        [Intrinsic]
        public static Vector64<float> CreateScalarUnsafe(float value) => CreateScalarUnsafe<float>(value);

        [Intrinsic]
        public static Vector64<double> CreateScalar(double value) => CreateScalar<double>(value);

        [Intrinsic]
        public static Vector64<double> CreateScalarUnsafe(double value) => CreateScalarUnsafe<double>(value);

        [Intrinsic]
        public static T GetElement<T>(this Vector64<T> vector, int index) where T : struct
        {
            if ((uint)index >= (uint)Vector64<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return vector.GetElementUnsafe(index);
        }

        [Intrinsic]
        public static Vector64<T> WithElement<T>(this Vector64<T> vector, int index, T value) where T : struct
        {
            if ((uint)index >= (uint)Vector64<T>.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            Vector64<T> result = vector;
            result.SetElementUnsafe(index, value);
            return result;
        }

        [Intrinsic]
        public static T ToScalar<T>(this Vector64<T> vector) where T : struct => vector.GetElementUnsafe(0);

        [Intrinsic]
        public static Vector128<T> ToVector128<T>(this Vector64<T> vector) where T : struct
            => Vector128.Combine(vector, default(Vector64<T>));

        [Intrinsic]
        public static Vector128<T> ToVector128Unsafe<T>(this Vector64<T> vector) where T : struct
        {
            Unsafe.SkipInit(out Vector128<T> result);
            Unsafe.As<Vector128<T>, Vector64<T>>(ref result) = vector;
            return result;
        }

        [Intrinsic]
        public static Vector64<T> Add<T>(Vector64<T> left, Vector64<T> right) where T : struct => left + right;

        [Intrinsic]
        public static Vector64<T> Subtract<T>(Vector64<T> left, Vector64<T> right) where T : struct => left - right;

        [Intrinsic]
        public static Vector64<T> Multiply<T>(Vector64<T> left, Vector64<T> right) where T : struct => left * right;

        [Intrinsic]
        public static Vector64<T> Divide<T>(Vector64<T> left, Vector64<T> right) where T : struct => left / right;

        [Intrinsic]
        public static Vector64<T> Multiply<T>(Vector64<T> left, T right) where T : struct => left * right;

        [Intrinsic]
        public static Vector64<T> Multiply<T>(T left, Vector64<T> right) where T : struct => left * right;

        [Intrinsic]
        public static Vector64<T> Divide<T>(Vector64<T> left, T right) where T : struct => left / right;

        [Intrinsic]
        public static Vector64<T> Negate<T>(Vector64<T> vector) where T : struct => -vector;

        [Intrinsic]
        public static Vector64<T> OnesComplement<T>(Vector64<T> vector) where T : struct => ~vector;

        [Intrinsic]
        public static Vector64<T> BitwiseAnd<T>(Vector64<T> left, Vector64<T> right) where T : struct => left & right;

        [Intrinsic]
        public static Vector64<T> BitwiseOr<T>(Vector64<T> left, Vector64<T> right) where T : struct => left | right;

        [Intrinsic]
        public static Vector64<T> Xor<T>(Vector64<T> left, Vector64<T> right) where T : struct => left ^ right;

        [Intrinsic]
        public static Vector64<T> AndNot<T>(Vector64<T> left, Vector64<T> right) where T : struct => left & ~right;

        [Intrinsic]
        public static Vector64<T> ConditionalSelect<T>(Vector64<T> condition, Vector64<T> left, Vector64<T> right) where T : struct
            => (left & condition) | (right & ~condition);

        [Intrinsic]
        public static Vector64<T> Abs<T>(Vector64<T> vector) where T : struct
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Vector64<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Abs(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> Sqrt<T>(Vector64<T> vector) where T : struct
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Vector64<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Sqrt(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> Min<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Vector64<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Min(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> Max<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Vector64<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Max(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<float> Floor(Vector64<float> vector)
        {
            Unsafe.SkipInit(out Vector64<float> result);
            for (int i = 0; i < Vector64<float>.Count; i++)
                result.SetElementUnsafe(i, MathF.Floor(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<double> Floor(Vector64<double> vector)
        {
            Unsafe.SkipInit(out Vector64<double> result);
            for (int i = 0; i < Vector64<double>.Count; i++)
                result.SetElementUnsafe(i, Math.Floor(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<float> Ceiling(Vector64<float> vector)
        {
            Unsafe.SkipInit(out Vector64<float> result);
            for (int i = 0; i < Vector64<float>.Count; i++)
                result.SetElementUnsafe(i, MathF.Ceiling(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<double> Ceiling(Vector64<double> vector)
        {
            Unsafe.SkipInit(out Vector64<double> result);
            for (int i = 0; i < Vector64<double>.Count; i++)
                result.SetElementUnsafe(i, Math.Ceiling(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<float> Round(Vector64<float> vector)
        {
            Unsafe.SkipInit(out Vector64<float> result);
            for (int i = 0; i < Vector64<float>.Count; i++)
                result.SetElementUnsafe(i, MathF.Round(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<double> Round(Vector64<double> vector)
        {
            Unsafe.SkipInit(out Vector64<double> result);
            for (int i = 0; i < Vector64<double>.Count; i++)
                result.SetElementUnsafe(i, Math.Round(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<float> Truncate(Vector64<float> vector)
        {
            Unsafe.SkipInit(out Vector64<float> result);
            for (int i = 0; i < Vector64<float>.Count; i++)
                result.SetElementUnsafe(i, MathF.Truncate(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<double> Truncate(Vector64<double> vector)
        {
            Unsafe.SkipInit(out Vector64<double> result);
            for (int i = 0; i < Vector64<double>.Count; i++)
                result.SetElementUnsafe(i, Math.Truncate(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<float> Round(Vector64<float> vector, MidpointRounding mode)
        {
            Unsafe.SkipInit(out Vector64<float> result);
            for (int i = 0; i < Vector64<float>.Count; i++)
                result.SetElementUnsafe(i, (float)Math.Round((double)vector.GetElementUnsafe(i), mode));
            return result;
        }

        [Intrinsic]
        public static Vector64<double> Round(Vector64<double> vector, MidpointRounding mode)
        {
            Unsafe.SkipInit(out Vector64<double> result);
            for (int i = 0; i < Vector64<double>.Count; i++)
                result.SetElementUnsafe(i, Math.Round(vector.GetElementUnsafe(i), mode));
            return result;
        }

        [Intrinsic]
        public static Vector64<T> Equals<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Vector64<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.Equals(left.GetElementUnsafe(i), right.GetElementUnsafe(i)) ? Scalar<T>.AllBitsSet() : default);
            return result;
        }

        [Intrinsic]
        public static bool EqualsAll<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            for (int i = 0; i < Vector64<T>.Count; i++)
            {
                if (!Scalar<T>.Equals(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        [Intrinsic]
        public static bool EqualsAny<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            for (int i = 0; i < Vector64<T>.Count; i++)
            {
                if (Scalar<T>.Equals(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }
            return false;
        }

        [Intrinsic]
        public static Vector64<T> LessThan<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Vector64<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.LessThan(left.GetElementUnsafe(i), right.GetElementUnsafe(i)) ? Scalar<T>.AllBitsSet() : default);
            return result;
        }

        [Intrinsic]
        public static bool LessThanAll<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            for (int i = 0; i < Vector64<T>.Count; i++)
            {
                if (!Scalar<T>.LessThan(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        [Intrinsic]
        public static bool LessThanAny<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            for (int i = 0; i < Vector64<T>.Count; i++)
            {
                if (Scalar<T>.LessThan(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }
            return false;
        }

        [Intrinsic]
        public static Vector64<T> LessThanOrEqual<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Vector64<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.LessThanOrEqual(left.GetElementUnsafe(i), right.GetElementUnsafe(i)) ? Scalar<T>.AllBitsSet() : default);
            return result;
        }

        [Intrinsic]
        public static bool LessThanOrEqualAll<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            for (int i = 0; i < Vector64<T>.Count; i++)
            {
                if (!Scalar<T>.LessThanOrEqual(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        [Intrinsic]
        public static bool LessThanOrEqualAny<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            for (int i = 0; i < Vector64<T>.Count; i++)
            {
                if (Scalar<T>.LessThanOrEqual(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }
            return false;
        }

        [Intrinsic]
        public static Vector64<T> GreaterThan<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Vector64<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.GreaterThan(left.GetElementUnsafe(i), right.GetElementUnsafe(i)) ? Scalar<T>.AllBitsSet() : default);
            return result;
        }

        [Intrinsic]
        public static bool GreaterThanAll<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            for (int i = 0; i < Vector64<T>.Count; i++)
            {
                if (!Scalar<T>.GreaterThan(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        [Intrinsic]
        public static bool GreaterThanAny<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            for (int i = 0; i < Vector64<T>.Count; i++)
            {
                if (Scalar<T>.GreaterThan(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }
            return false;
        }

        [Intrinsic]
        public static Vector64<T> GreaterThanOrEqual<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            Unsafe.SkipInit(out Vector64<T> result);
            for (int i = 0; i < Vector64<T>.Count; i++)
                result.SetElementUnsafe(i, Scalar<T>.GreaterThanOrEqual(left.GetElementUnsafe(i), right.GetElementUnsafe(i)) ? Scalar<T>.AllBitsSet() : default);
            return result;
        }

        [Intrinsic]
        public static bool GreaterThanOrEqualAll<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            for (int i = 0; i < Vector64<T>.Count; i++)
            {
                if (!Scalar<T>.GreaterThanOrEqual(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return false;
            }
            return true;
        }

        [Intrinsic]
        public static bool GreaterThanOrEqualAny<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            for (int i = 0; i < Vector64<T>.Count; i++)
            {
                if (Scalar<T>.GreaterThanOrEqual(left.GetElementUnsafe(i), right.GetElementUnsafe(i)))
                    return true;
            }
            return false;
        }

        [Intrinsic]
        public static Vector64<byte> ShiftLeft(Vector64<byte> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector64<sbyte> ShiftLeft(Vector64<sbyte> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector64<short> ShiftLeft(Vector64<short> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector64<ushort> ShiftLeft(Vector64<ushort> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector64<int> ShiftLeft(Vector64<int> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector64<uint> ShiftLeft(Vector64<uint> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector64<long> ShiftLeft(Vector64<long> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector64<ulong> ShiftLeft(Vector64<ulong> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector64<nint> ShiftLeft(Vector64<nint> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector64<nuint> ShiftLeft(Vector64<nuint> vector, int shiftCount) => vector << shiftCount;

        [Intrinsic]
        public static Vector64<byte> ShiftRightLogical(Vector64<byte> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector64<sbyte> ShiftRightLogical(Vector64<sbyte> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector64<short> ShiftRightLogical(Vector64<short> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector64<ushort> ShiftRightLogical(Vector64<ushort> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector64<int> ShiftRightLogical(Vector64<int> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector64<uint> ShiftRightLogical(Vector64<uint> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector64<long> ShiftRightLogical(Vector64<long> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector64<ulong> ShiftRightLogical(Vector64<ulong> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector64<nint> ShiftRightLogical(Vector64<nint> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector64<nuint> ShiftRightLogical(Vector64<nuint> vector, int shiftCount) => vector >>> shiftCount;

        [Intrinsic]
        public static Vector64<sbyte> ShiftRightArithmetic(Vector64<sbyte> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector64<short> ShiftRightArithmetic(Vector64<short> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector64<int> ShiftRightArithmetic(Vector64<int> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector64<long> ShiftRightArithmetic(Vector64<long> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector64<nint> ShiftRightArithmetic(Vector64<nint> vector, int shiftCount) => vector >> shiftCount;

        [Intrinsic]
        public static Vector64<float> ConvertToSingle(Vector64<int> vector)
        {
            Unsafe.SkipInit(out Vector64<float> result);
            for (int i = 0; i < Vector64<int>.Count; i++)
                result.SetElementUnsafe(i, (float)vector.GetElementUnsafe(i));
            return result;
        }

        [Intrinsic]
        public static Vector64<float> ConvertToSingle(Vector64<uint> vector)
        {
            Unsafe.SkipInit(out Vector64<float> result);
            for (int i = 0; i < Vector64<uint>.Count; i++)
                result.SetElementUnsafe(i, (float)vector.GetElementUnsafe(i));
            return result;
        }

        [Intrinsic]
        public static Vector64<int> ConvertToInt32(Vector64<float> vector)
        {
            Unsafe.SkipInit(out Vector64<int> result);
            for (int i = 0; i < Vector64<float>.Count; i++)
                result.SetElementUnsafe(i, VectorMath.ToInt32(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static Vector64<uint> ConvertToUInt32(Vector64<float> vector)
        {
            Unsafe.SkipInit(out Vector64<uint> result);
            for (int i = 0; i < Vector64<float>.Count; i++)
                result.SetElementUnsafe(i, VectorMath.ToUInt32(vector.GetElementUnsafe(i)));
            return result;
        }

        [Intrinsic]
        public static T Sum<T>(Vector64<T> vector) where T : struct
        {
            T sum = default;
            for (int i = 0; i < Vector64<T>.Count; i++)
                sum = Scalar<T>.Add(sum, vector.GetElementUnsafe(i));
            return sum;
        }

        [Intrinsic]
        public static T Dot<T>(Vector64<T> left, Vector64<T> right) where T : struct
        {
            T sum = default;
            for (int i = 0; i < Vector64<T>.Count; i++)
                sum = Scalar<T>.Add(sum, Scalar<T>.Multiply(left.GetElementUnsafe(i), right.GetElementUnsafe(i)));
            return sum;
        }

        [Intrinsic]
        public static uint ExtractMostSignificantBits<T>(this Vector64<T> vector) where T : struct
        {
            uint bits = 0;
            for (int i = 0; i < Vector64<T>.Count; i++)
                bits |= Scalar<T>.ExtractMostSignificantBit(vector.GetElementUnsafe(i)) << i;
            return bits;
        }

#pragma warning disable CS8500 // a pointer to T, which may be any struct, as in .NET
        [Intrinsic]
        public static unsafe Vector64<T> Load<T>(T* source) where T : struct => LoadUnsafe(ref *source);

        [Intrinsic]
        public static unsafe void Store<T>(this Vector64<T> source, T* destination) where T : struct => source.StoreUnsafe(ref *destination);
#pragma warning restore CS8500

        [Intrinsic]
        public static Vector64<T> LoadUnsafe<T>(ref readonly T source) where T : struct
        {
            Scalar<T>.ThrowIfUnsupported();
            return Unsafe.ReadUnaligned<Vector64<T>>(in Unsafe.As<T, byte>(ref Unsafe.AsRef(in source)));
        }

        [Intrinsic]
        public static Vector64<T> LoadUnsafe<T>(ref readonly T source, nuint elementOffset) where T : struct
        {
            Scalar<T>.ThrowIfUnsupported();
            return Unsafe.ReadUnaligned<Vector64<T>>(in Unsafe.As<T, byte>(ref Unsafe.Add(ref Unsafe.AsRef(in source), (nint)elementOffset)));
        }

        [Intrinsic]
        public static void StoreUnsafe<T>(this Vector64<T> source, ref T destination) where T : struct
        {
            Scalar<T>.ThrowIfUnsupported();
            Unsafe.WriteUnaligned(ref Unsafe.As<T, byte>(ref destination), source);
        }

        [Intrinsic]
        public static void StoreUnsafe<T>(this Vector64<T> source, ref T destination, nuint elementOffset) where T : struct
        {
            Scalar<T>.ThrowIfUnsupported();
            Unsafe.WriteUnaligned(ref Unsafe.As<T, byte>(ref Unsafe.Add(ref destination, (nint)elementOffset)), source);
        }

        public static void CopyTo<T>(this Vector64<T> vector, T[] destination) where T : struct
        {
            if (destination.Length < Vector64<T>.Count)
                throw new ArgumentException("Destination is too short.", nameof(destination));
            vector.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(destination));
        }

        public static void CopyTo<T>(this Vector64<T> vector, T[] destination, int startIndex) where T : struct
        {
            if ((uint)startIndex >= (uint)destination.Length)
                throw new ArgumentOutOfRangeException(nameof(startIndex));
            if (destination.Length - startIndex < Vector64<T>.Count)
                throw new ArgumentException("Destination is too short.", nameof(destination));
            vector.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(destination), (nuint)startIndex);
        }

        public static void CopyTo<T>(this Vector64<T> vector, Span<T> destination) where T : struct
        {
            if (destination.Length < Vector64<T>.Count)
                throw new ArgumentException("Destination is too short.", nameof(destination));
            vector.StoreUnsafe(ref MemoryMarshal.GetReference(destination));
        }

        public static bool TryCopyTo<T>(this Vector64<T> vector, Span<T> destination) where T : struct
        {
            if (destination.Length < Vector64<T>.Count)
                return false;
            vector.StoreUnsafe(ref MemoryMarshal.GetReference(destination));
            return true;
        }

        // Lane i of the vector as a ulong, for the bitwise operators.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ref ulong Lane<T>(ref Vector64<T> vector, int i) where T : struct
            => ref Unsafe.Add(ref Unsafe.As<Vector64<T>, ulong>(ref vector), i);
    }
}
