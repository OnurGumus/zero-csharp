// Written by scripts/gen-vectors.py: change that script, not this file.

using System.Globalization;
using System.Runtime.CompilerServices;

namespace System.Runtime.Intrinsics
{
    // The arithmetic of one vector element, for the vector bodies that run
    // when the compiler has no instruction for an operation. Each method has a
    // branch for each element type .NET's vectors take (byte to double, nint
    // and nuint); the compiler keeps only the branch for T (`default(T) is
    // int` folds; see scripts/gen-vectors.py for why not typeof). Any other T
    // is NotSupportedException, as in .NET.
    internal static class Scalar<T> where T : struct
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static U From<U>(T value) => Unsafe.As<T, U>(ref value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static T To<U>(U value) => Unsafe.As<U, T>(ref value);

        public static T Add(T left, T right)
        {
            if (default(T) is byte) { byte a = From<byte>(left), b = From<byte>(right); return To((byte)(a + b)); }
            if (default(T) is sbyte) { sbyte a = From<sbyte>(left), b = From<sbyte>(right); return To((sbyte)(a + b)); }
            if (default(T) is short) { short a = From<short>(left), b = From<short>(right); return To((short)(a + b)); }
            if (default(T) is ushort) { ushort a = From<ushort>(left), b = From<ushort>(right); return To((ushort)(a + b)); }
            if (default(T) is int) { int a = From<int>(left), b = From<int>(right); return To((int)(a + b)); }
            if (default(T) is uint) { uint a = From<uint>(left), b = From<uint>(right); return To((uint)(a + b)); }
            if (default(T) is long) { long a = From<long>(left), b = From<long>(right); return To((long)(a + b)); }
            if (default(T) is ulong) { ulong a = From<ulong>(left), b = From<ulong>(right); return To((ulong)(a + b)); }
            if (default(T) is nint) { nint a = From<nint>(left), b = From<nint>(right); return To((nint)(a + b)); }
            if (default(T) is nuint) { nuint a = From<nuint>(left), b = From<nuint>(right); return To((nuint)(a + b)); }
            if (default(T) is float) { float a = From<float>(left), b = From<float>(right); return To((float)(a + b)); }
            if (default(T) is double) { double a = From<double>(left), b = From<double>(right); return To((double)(a + b)); }
            throw new NotSupportedException();
        }

        public static T Subtract(T left, T right)
        {
            if (default(T) is byte) { byte a = From<byte>(left), b = From<byte>(right); return To((byte)(a - b)); }
            if (default(T) is sbyte) { sbyte a = From<sbyte>(left), b = From<sbyte>(right); return To((sbyte)(a - b)); }
            if (default(T) is short) { short a = From<short>(left), b = From<short>(right); return To((short)(a - b)); }
            if (default(T) is ushort) { ushort a = From<ushort>(left), b = From<ushort>(right); return To((ushort)(a - b)); }
            if (default(T) is int) { int a = From<int>(left), b = From<int>(right); return To((int)(a - b)); }
            if (default(T) is uint) { uint a = From<uint>(left), b = From<uint>(right); return To((uint)(a - b)); }
            if (default(T) is long) { long a = From<long>(left), b = From<long>(right); return To((long)(a - b)); }
            if (default(T) is ulong) { ulong a = From<ulong>(left), b = From<ulong>(right); return To((ulong)(a - b)); }
            if (default(T) is nint) { nint a = From<nint>(left), b = From<nint>(right); return To((nint)(a - b)); }
            if (default(T) is nuint) { nuint a = From<nuint>(left), b = From<nuint>(right); return To((nuint)(a - b)); }
            if (default(T) is float) { float a = From<float>(left), b = From<float>(right); return To((float)(a - b)); }
            if (default(T) is double) { double a = From<double>(left), b = From<double>(right); return To((double)(a - b)); }
            throw new NotSupportedException();
        }

        public static T Multiply(T left, T right)
        {
            if (default(T) is byte) { byte a = From<byte>(left), b = From<byte>(right); return To((byte)(a * b)); }
            if (default(T) is sbyte) { sbyte a = From<sbyte>(left), b = From<sbyte>(right); return To((sbyte)(a * b)); }
            if (default(T) is short) { short a = From<short>(left), b = From<short>(right); return To((short)(a * b)); }
            if (default(T) is ushort) { ushort a = From<ushort>(left), b = From<ushort>(right); return To((ushort)(a * b)); }
            if (default(T) is int) { int a = From<int>(left), b = From<int>(right); return To((int)(a * b)); }
            if (default(T) is uint) { uint a = From<uint>(left), b = From<uint>(right); return To((uint)(a * b)); }
            if (default(T) is long) { long a = From<long>(left), b = From<long>(right); return To((long)(a * b)); }
            if (default(T) is ulong) { ulong a = From<ulong>(left), b = From<ulong>(right); return To((ulong)(a * b)); }
            if (default(T) is nint) { nint a = From<nint>(left), b = From<nint>(right); return To((nint)(a * b)); }
            if (default(T) is nuint) { nuint a = From<nuint>(left), b = From<nuint>(right); return To((nuint)(a * b)); }
            if (default(T) is float) { float a = From<float>(left), b = From<float>(right); return To((float)(a * b)); }
            if (default(T) is double) { double a = From<double>(left), b = From<double>(right); return To((double)(a * b)); }
            throw new NotSupportedException();
        }

        public static T Divide(T left, T right)
        {
            if (default(T) is byte) { byte a = From<byte>(left), b = From<byte>(right); return To((byte)(a / b)); }
            if (default(T) is sbyte) { sbyte a = From<sbyte>(left), b = From<sbyte>(right); return To((sbyte)(a / b)); }
            if (default(T) is short) { short a = From<short>(left), b = From<short>(right); return To((short)(a / b)); }
            if (default(T) is ushort) { ushort a = From<ushort>(left), b = From<ushort>(right); return To((ushort)(a / b)); }
            if (default(T) is int) { int a = From<int>(left), b = From<int>(right); return To((int)(a / b)); }
            if (default(T) is uint) { uint a = From<uint>(left), b = From<uint>(right); return To((uint)(a / b)); }
            if (default(T) is long) { long a = From<long>(left), b = From<long>(right); return To((long)(a / b)); }
            if (default(T) is ulong) { ulong a = From<ulong>(left), b = From<ulong>(right); return To((ulong)(a / b)); }
            if (default(T) is nint) { nint a = From<nint>(left), b = From<nint>(right); return To((nint)(a / b)); }
            if (default(T) is nuint) { nuint a = From<nuint>(left), b = From<nuint>(right); return To((nuint)(a / b)); }
            if (default(T) is float) { float a = From<float>(left), b = From<float>(right); return To((float)(a / b)); }
            if (default(T) is double) { double a = From<double>(left), b = From<double>(right); return To((double)(a / b)); }
            throw new NotSupportedException();
        }

        public static T Min(T left, T right)
        {
            if (default(T) is byte) { byte a = From<byte>(left), b = From<byte>(right); return To((byte)(a < b ? a : b)); }
            if (default(T) is sbyte) { sbyte a = From<sbyte>(left), b = From<sbyte>(right); return To((sbyte)(a < b ? a : b)); }
            if (default(T) is short) { short a = From<short>(left), b = From<short>(right); return To((short)(a < b ? a : b)); }
            if (default(T) is ushort) { ushort a = From<ushort>(left), b = From<ushort>(right); return To((ushort)(a < b ? a : b)); }
            if (default(T) is int) { int a = From<int>(left), b = From<int>(right); return To((int)(a < b ? a : b)); }
            if (default(T) is uint) { uint a = From<uint>(left), b = From<uint>(right); return To((uint)(a < b ? a : b)); }
            if (default(T) is long) { long a = From<long>(left), b = From<long>(right); return To((long)(a < b ? a : b)); }
            if (default(T) is ulong) { ulong a = From<ulong>(left), b = From<ulong>(right); return To((ulong)(a < b ? a : b)); }
            if (default(T) is nint) { nint a = From<nint>(left), b = From<nint>(right); return To((nint)(a < b ? a : b)); }
            if (default(T) is nuint) { nuint a = From<nuint>(left), b = From<nuint>(right); return To((nuint)(a < b ? a : b)); }
            if (default(T) is float) { float a = From<float>(left), b = From<float>(right); return To((float)(MathF.Min(a, b))); }
            if (default(T) is double) { double a = From<double>(left), b = From<double>(right); return To((double)(Math.Min(a, b))); }
            throw new NotSupportedException();
        }

        public static T Max(T left, T right)
        {
            if (default(T) is byte) { byte a = From<byte>(left), b = From<byte>(right); return To((byte)(a > b ? a : b)); }
            if (default(T) is sbyte) { sbyte a = From<sbyte>(left), b = From<sbyte>(right); return To((sbyte)(a > b ? a : b)); }
            if (default(T) is short) { short a = From<short>(left), b = From<short>(right); return To((short)(a > b ? a : b)); }
            if (default(T) is ushort) { ushort a = From<ushort>(left), b = From<ushort>(right); return To((ushort)(a > b ? a : b)); }
            if (default(T) is int) { int a = From<int>(left), b = From<int>(right); return To((int)(a > b ? a : b)); }
            if (default(T) is uint) { uint a = From<uint>(left), b = From<uint>(right); return To((uint)(a > b ? a : b)); }
            if (default(T) is long) { long a = From<long>(left), b = From<long>(right); return To((long)(a > b ? a : b)); }
            if (default(T) is ulong) { ulong a = From<ulong>(left), b = From<ulong>(right); return To((ulong)(a > b ? a : b)); }
            if (default(T) is nint) { nint a = From<nint>(left), b = From<nint>(right); return To((nint)(a > b ? a : b)); }
            if (default(T) is nuint) { nuint a = From<nuint>(left), b = From<nuint>(right); return To((nuint)(a > b ? a : b)); }
            if (default(T) is float) { float a = From<float>(left), b = From<float>(right); return To((float)(MathF.Max(a, b))); }
            if (default(T) is double) { double a = From<double>(left), b = From<double>(right); return To((double)(Math.Max(a, b))); }
            throw new NotSupportedException();
        }

        public static T Negate(T value)
        {
            if (default(T) is byte) { byte a = From<byte>(value); return To((byte)(0 - a)); }
            if (default(T) is sbyte) { sbyte a = From<sbyte>(value); return To((sbyte)(0 - a)); }
            if (default(T) is short) { short a = From<short>(value); return To((short)(0 - a)); }
            if (default(T) is ushort) { ushort a = From<ushort>(value); return To((ushort)(0 - a)); }
            if (default(T) is int) { int a = From<int>(value); return To((int)(0 - a)); }
            if (default(T) is uint) { uint a = From<uint>(value); return To((uint)(0 - a)); }
            if (default(T) is long) { long a = From<long>(value); return To((long)(0 - a)); }
            if (default(T) is ulong) { ulong a = From<ulong>(value); return To((ulong)(0 - a)); }
            if (default(T) is nint) { nint a = From<nint>(value); return To((nint)(0 - a)); }
            if (default(T) is nuint) { nuint a = From<nuint>(value); return To((nuint)(0 - a)); }
            if (default(T) is float) { float a = From<float>(value); return To((float)(-a)); }
            if (default(T) is double) { double a = From<double>(value); return To((double)(-a)); }
            throw new NotSupportedException();
        }

        public static T Abs(T value)
        {
            if (default(T) is byte) { byte a = From<byte>(value); return To((byte)(a)); }
            if (default(T) is sbyte) { sbyte a = From<sbyte>(value); return To((sbyte)(a < 0 ? 0 - a : a)); }
            if (default(T) is short) { short a = From<short>(value); return To((short)(a < 0 ? 0 - a : a)); }
            if (default(T) is ushort) { ushort a = From<ushort>(value); return To((ushort)(a)); }
            if (default(T) is int) { int a = From<int>(value); return To((int)(a < 0 ? 0 - a : a)); }
            if (default(T) is uint) { uint a = From<uint>(value); return To((uint)(a)); }
            if (default(T) is long) { long a = From<long>(value); return To((long)(a < 0 ? 0 - a : a)); }
            if (default(T) is ulong) { ulong a = From<ulong>(value); return To((ulong)(a)); }
            if (default(T) is nint) { nint a = From<nint>(value); return To((nint)(a < 0 ? 0 - a : a)); }
            if (default(T) is nuint) { nuint a = From<nuint>(value); return To((nuint)(a)); }
            if (default(T) is float) { float a = From<float>(value); return To((float)(MathF.Abs(a))); }
            if (default(T) is double) { double a = From<double>(value); return To((double)(Math.Abs(a))); }
            throw new NotSupportedException();
        }

        public static T Sqrt(T value)
        {
            if (default(T) is byte) { byte a = From<byte>(value); return To((byte)(MathF.Sqrt(a))); }
            if (default(T) is sbyte) { sbyte a = From<sbyte>(value); return To((sbyte)(MathF.Sqrt(a))); }
            if (default(T) is short) { short a = From<short>(value); return To((short)(MathF.Sqrt(a))); }
            if (default(T) is ushort) { ushort a = From<ushort>(value); return To((ushort)(MathF.Sqrt(a))); }
            if (default(T) is int) { int a = From<int>(value); return To((int)(Math.Sqrt(a))); }
            if (default(T) is uint) { uint a = From<uint>(value); return To((uint)(Math.Sqrt(a))); }
            if (default(T) is long) { long a = From<long>(value); return To((long)(Math.Sqrt(a))); }
            if (default(T) is ulong) { ulong a = From<ulong>(value); return To((ulong)(Math.Sqrt(a))); }
            if (default(T) is nint) { nint a = From<nint>(value); return To((nint)(Math.Sqrt(a))); }
            if (default(T) is nuint) { nuint a = From<nuint>(value); return To((nuint)(Math.Sqrt(a))); }
            if (default(T) is float) { float a = From<float>(value); return To((float)(MathF.Sqrt(a))); }
            if (default(T) is double) { double a = From<double>(value); return To((double)(Math.Sqrt(a))); }
            throw new NotSupportedException();
        }

        public static bool Equals(T left, T right)
        {
            if (default(T) is byte) return From<byte>(left) == From<byte>(right);
            if (default(T) is sbyte) return From<sbyte>(left) == From<sbyte>(right);
            if (default(T) is short) return From<short>(left) == From<short>(right);
            if (default(T) is ushort) return From<ushort>(left) == From<ushort>(right);
            if (default(T) is int) return From<int>(left) == From<int>(right);
            if (default(T) is uint) return From<uint>(left) == From<uint>(right);
            if (default(T) is long) return From<long>(left) == From<long>(right);
            if (default(T) is ulong) return From<ulong>(left) == From<ulong>(right);
            if (default(T) is nint) return From<nint>(left) == From<nint>(right);
            if (default(T) is nuint) return From<nuint>(left) == From<nuint>(right);
            if (default(T) is float) return From<float>(left) == From<float>(right);
            if (default(T) is double) return From<double>(left) == From<double>(right);
            throw new NotSupportedException();
        }

        public static bool LessThan(T left, T right)
        {
            if (default(T) is byte) return From<byte>(left) < From<byte>(right);
            if (default(T) is sbyte) return From<sbyte>(left) < From<sbyte>(right);
            if (default(T) is short) return From<short>(left) < From<short>(right);
            if (default(T) is ushort) return From<ushort>(left) < From<ushort>(right);
            if (default(T) is int) return From<int>(left) < From<int>(right);
            if (default(T) is uint) return From<uint>(left) < From<uint>(right);
            if (default(T) is long) return From<long>(left) < From<long>(right);
            if (default(T) is ulong) return From<ulong>(left) < From<ulong>(right);
            if (default(T) is nint) return From<nint>(left) < From<nint>(right);
            if (default(T) is nuint) return From<nuint>(left) < From<nuint>(right);
            if (default(T) is float) return From<float>(left) < From<float>(right);
            if (default(T) is double) return From<double>(left) < From<double>(right);
            throw new NotSupportedException();
        }

        public static bool LessThanOrEqual(T left, T right)
        {
            if (default(T) is byte) return From<byte>(left) <= From<byte>(right);
            if (default(T) is sbyte) return From<sbyte>(left) <= From<sbyte>(right);
            if (default(T) is short) return From<short>(left) <= From<short>(right);
            if (default(T) is ushort) return From<ushort>(left) <= From<ushort>(right);
            if (default(T) is int) return From<int>(left) <= From<int>(right);
            if (default(T) is uint) return From<uint>(left) <= From<uint>(right);
            if (default(T) is long) return From<long>(left) <= From<long>(right);
            if (default(T) is ulong) return From<ulong>(left) <= From<ulong>(right);
            if (default(T) is nint) return From<nint>(left) <= From<nint>(right);
            if (default(T) is nuint) return From<nuint>(left) <= From<nuint>(right);
            if (default(T) is float) return From<float>(left) <= From<float>(right);
            if (default(T) is double) return From<double>(left) <= From<double>(right);
            throw new NotSupportedException();
        }

        public static bool GreaterThan(T left, T right)
        {
            if (default(T) is byte) return From<byte>(left) > From<byte>(right);
            if (default(T) is sbyte) return From<sbyte>(left) > From<sbyte>(right);
            if (default(T) is short) return From<short>(left) > From<short>(right);
            if (default(T) is ushort) return From<ushort>(left) > From<ushort>(right);
            if (default(T) is int) return From<int>(left) > From<int>(right);
            if (default(T) is uint) return From<uint>(left) > From<uint>(right);
            if (default(T) is long) return From<long>(left) > From<long>(right);
            if (default(T) is ulong) return From<ulong>(left) > From<ulong>(right);
            if (default(T) is nint) return From<nint>(left) > From<nint>(right);
            if (default(T) is nuint) return From<nuint>(left) > From<nuint>(right);
            if (default(T) is float) return From<float>(left) > From<float>(right);
            if (default(T) is double) return From<double>(left) > From<double>(right);
            throw new NotSupportedException();
        }

        public static bool GreaterThanOrEqual(T left, T right)
        {
            if (default(T) is byte) return From<byte>(left) >= From<byte>(right);
            if (default(T) is sbyte) return From<sbyte>(left) >= From<sbyte>(right);
            if (default(T) is short) return From<short>(left) >= From<short>(right);
            if (default(T) is ushort) return From<ushort>(left) >= From<ushort>(right);
            if (default(T) is int) return From<int>(left) >= From<int>(right);
            if (default(T) is uint) return From<uint>(left) >= From<uint>(right);
            if (default(T) is long) return From<long>(left) >= From<long>(right);
            if (default(T) is ulong) return From<ulong>(left) >= From<ulong>(right);
            if (default(T) is nint) return From<nint>(left) >= From<nint>(right);
            if (default(T) is nuint) return From<nuint>(left) >= From<nuint>(right);
            if (default(T) is float) return From<float>(left) >= From<float>(right);
            if (default(T) is double) return From<double>(left) >= From<double>(right);
            throw new NotSupportedException();
        }

        public static bool ObjectEquals(T left, T right)
        {
            if (default(T) is byte) return From<byte>(left) == From<byte>(right);
            if (default(T) is sbyte) return From<sbyte>(left) == From<sbyte>(right);
            if (default(T) is short) return From<short>(left) == From<short>(right);
            if (default(T) is ushort) return From<ushort>(left) == From<ushort>(right);
            if (default(T) is int) return From<int>(left) == From<int>(right);
            if (default(T) is uint) return From<uint>(left) == From<uint>(right);
            if (default(T) is long) return From<long>(left) == From<long>(right);
            if (default(T) is ulong) return From<ulong>(left) == From<ulong>(right);
            if (default(T) is nint) return From<nint>(left) == From<nint>(right);
            if (default(T) is nuint) return From<nuint>(left) == From<nuint>(right);
            if (default(T) is float) { float a = From<float>(left), b = From<float>(right); return a == b || (float.IsNaN(a) && float.IsNaN(b)); }
            if (default(T) is double) { double a = From<double>(left), b = From<double>(right); return a == b || (double.IsNaN(a) && double.IsNaN(b)); }
            throw new NotSupportedException();
        }

        public static T ShiftLeft(T value, int shiftCount)
        {
            if (default(T) is byte) { byte a = From<byte>(value); int n = shiftCount & 7; return To((byte)(a << n)); }
            if (default(T) is sbyte) { sbyte a = From<sbyte>(value); int n = shiftCount & 7; return To((sbyte)(a << n)); }
            if (default(T) is short) { short a = From<short>(value); int n = shiftCount & 15; return To((short)(a << n)); }
            if (default(T) is ushort) { ushort a = From<ushort>(value); int n = shiftCount & 15; return To((ushort)(a << n)); }
            if (default(T) is int) { int a = From<int>(value); int n = shiftCount & 31; return To((int)(a << n)); }
            if (default(T) is uint) { uint a = From<uint>(value); int n = shiftCount & 31; return To((uint)(a << n)); }
            if (default(T) is long) { long a = From<long>(value); int n = shiftCount & 63; return To((long)(a << n)); }
            if (default(T) is ulong) { ulong a = From<ulong>(value); int n = shiftCount & 63; return To((ulong)(a << n)); }
            if (default(T) is nint) { nint a = From<nint>(value); int n = shiftCount & (Unsafe.SizeOf<nint>() * 8 - 1); return To((nint)(a << n)); }
            if (default(T) is nuint) { nuint a = From<nuint>(value); int n = shiftCount & (Unsafe.SizeOf<nint>() * 8 - 1); return To((nuint)(a << n)); }
            if (default(T) is float) { int a = From<int>(value); int n = shiftCount & 31; return To((int)(a << n)); }
            if (default(T) is double) { long a = From<long>(value); int n = shiftCount & 63; return To((long)(a << n)); }
            throw new NotSupportedException();
        }

        public static T ShiftRightArithmetic(T value, int shiftCount)
        {
            if (default(T) is byte) { byte a = From<byte>(value); int n = shiftCount & 7; return To((byte)(a >> n)); }
            if (default(T) is sbyte) { sbyte a = From<sbyte>(value); int n = shiftCount & 7; return To((sbyte)(a >> n)); }
            if (default(T) is short) { short a = From<short>(value); int n = shiftCount & 15; return To((short)(a >> n)); }
            if (default(T) is ushort) { ushort a = From<ushort>(value); int n = shiftCount & 15; return To((ushort)(a >> n)); }
            if (default(T) is int) { int a = From<int>(value); int n = shiftCount & 31; return To((int)(a >> n)); }
            if (default(T) is uint) { uint a = From<uint>(value); int n = shiftCount & 31; return To((uint)(a >> n)); }
            if (default(T) is long) { long a = From<long>(value); int n = shiftCount & 63; return To((long)(a >> n)); }
            if (default(T) is ulong) { ulong a = From<ulong>(value); int n = shiftCount & 63; return To((ulong)(a >> n)); }
            if (default(T) is nint) { nint a = From<nint>(value); int n = shiftCount & (Unsafe.SizeOf<nint>() * 8 - 1); return To((nint)(a >> n)); }
            if (default(T) is nuint) { nuint a = From<nuint>(value); int n = shiftCount & (Unsafe.SizeOf<nint>() * 8 - 1); return To((nuint)(a >> n)); }
            if (default(T) is float) { int a = From<int>(value); int n = shiftCount & 31; return To((int)(a >> n)); }
            if (default(T) is double) { long a = From<long>(value); int n = shiftCount & 63; return To((long)(a >> n)); }
            throw new NotSupportedException();
        }

        public static T ShiftRightLogical(T value, int shiftCount)
        {
            if (default(T) is byte) { byte a = From<byte>(value); int n = shiftCount & 7; return To((byte)(a >> n)); }
            if (default(T) is sbyte) { sbyte a = From<sbyte>(value); int n = shiftCount & 7; return To((sbyte)((byte)a >> n)); }
            if (default(T) is short) { short a = From<short>(value); int n = shiftCount & 15; return To((short)((ushort)a >> n)); }
            if (default(T) is ushort) { ushort a = From<ushort>(value); int n = shiftCount & 15; return To((ushort)(a >> n)); }
            if (default(T) is int) { int a = From<int>(value); int n = shiftCount & 31; return To((int)((uint)a >> n)); }
            if (default(T) is uint) { uint a = From<uint>(value); int n = shiftCount & 31; return To((uint)(a >> n)); }
            if (default(T) is long) { long a = From<long>(value); int n = shiftCount & 63; return To((long)((ulong)a >> n)); }
            if (default(T) is ulong) { ulong a = From<ulong>(value); int n = shiftCount & 63; return To((ulong)(a >> n)); }
            if (default(T) is nint) { nint a = From<nint>(value); int n = shiftCount & (Unsafe.SizeOf<nint>() * 8 - 1); return To((nint)((nuint)a >> n)); }
            if (default(T) is nuint) { nuint a = From<nuint>(value); int n = shiftCount & (Unsafe.SizeOf<nint>() * 8 - 1); return To((nuint)(a >> n)); }
            if (default(T) is float) { int a = From<int>(value); int n = shiftCount & 31; return To((int)((uint)a >> n)); }
            if (default(T) is double) { long a = From<long>(value); int n = shiftCount & 63; return To((long)((ulong)a >> n)); }
            throw new NotSupportedException();
        }

        public static uint ExtractMostSignificantBit(T value)
        {
            if (default(T) is byte) return (uint)((byte)From<byte>(value) >> 7) & 1;
            if (default(T) is sbyte) return (uint)((byte)From<sbyte>(value) >> 7) & 1;
            if (default(T) is short) return (uint)((ushort)From<short>(value) >> 15) & 1;
            if (default(T) is ushort) return (uint)((ushort)From<ushort>(value) >> 15) & 1;
            if (default(T) is int) return (uint)((uint)From<int>(value) >> 31) & 1;
            if (default(T) is uint) return (uint)((uint)From<uint>(value) >> 31) & 1;
            if (default(T) is long) return (uint)((ulong)From<long>(value) >> 63) & 1;
            if (default(T) is ulong) return (uint)((ulong)From<ulong>(value) >> 63) & 1;
            if (default(T) is nint) return (uint)((nuint)From<nint>(value) >> (Unsafe.SizeOf<nint>() * 8 - 1)) & 1;
            if (default(T) is nuint) return (uint)((nuint)From<nuint>(value) >> (Unsafe.SizeOf<nint>() * 8 - 1)) & 1;
            if (default(T) is float) return (uint)(From<uint>(value) >> 31);
            if (default(T) is double) return (uint)(From<ulong>(value) >> 63);
            throw new NotSupportedException();
        }

        public static T AllBitsSet()
        {
            if (default(T) is byte) return To(unchecked((byte)(-1)));
            if (default(T) is sbyte) return To(unchecked((sbyte)(-1)));
            if (default(T) is short) return To(unchecked((short)(-1)));
            if (default(T) is ushort) return To(unchecked((ushort)(-1)));
            if (default(T) is int) return To(unchecked((int)(-1)));
            if (default(T) is uint) return To(unchecked((uint)(-1)));
            if (default(T) is long) return To(unchecked((long)(-1)));
            if (default(T) is ulong) return To(unchecked((ulong)(-1)));
            if (default(T) is nint) return To(unchecked((nint)(-1)));
            if (default(T) is nuint) return To(unchecked((nuint)(-1)));
            if (default(T) is float) { uint bits = uint.MaxValue; return Unsafe.As<uint, T>(ref bits); }
            if (default(T) is double) { ulong bits = ulong.MaxValue; return Unsafe.As<ulong, T>(ref bits); }
            throw new NotSupportedException();
        }

        public static T One()
        {
            if (default(T) is byte) return To((byte)1);
            if (default(T) is sbyte) return To((sbyte)1);
            if (default(T) is short) return To((short)1);
            if (default(T) is ushort) return To((ushort)1);
            if (default(T) is int) return To((int)1);
            if (default(T) is uint) return To((uint)1);
            if (default(T) is long) return To((long)1);
            if (default(T) is ulong) return To((ulong)1);
            if (default(T) is nint) return To((nint)1);
            if (default(T) is nuint) return To((nuint)1);
            if (default(T) is float) return To((float)1);
            if (default(T) is double) return To((double)1);
            throw new NotSupportedException();
        }

        public static T FromInt32(int value)
        {
            if (default(T) is byte) return To((byte)value);
            if (default(T) is sbyte) return To((sbyte)value);
            if (default(T) is short) return To((short)value);
            if (default(T) is ushort) return To((ushort)value);
            if (default(T) is int) return To((int)value);
            if (default(T) is uint) return To((uint)value);
            if (default(T) is long) return To((long)value);
            if (default(T) is ulong) return To((ulong)value);
            if (default(T) is nint) return To((nint)value);
            if (default(T) is nuint) return To((nuint)value);
            if (default(T) is float) return To((float)value);
            if (default(T) is double) return To((double)value);
            throw new NotSupportedException();
        }

        public static string ToString(T value)
        {
            if (default(T) is byte) return From<byte>(value).ToString("G", CultureInfo.InvariantCulture);
            if (default(T) is sbyte) return From<sbyte>(value).ToString("G", CultureInfo.InvariantCulture);
            if (default(T) is short) return From<short>(value).ToString("G", CultureInfo.InvariantCulture);
            if (default(T) is ushort) return From<ushort>(value).ToString("G", CultureInfo.InvariantCulture);
            if (default(T) is int) return From<int>(value).ToString("G", CultureInfo.InvariantCulture);
            if (default(T) is uint) return From<uint>(value).ToString("G", CultureInfo.InvariantCulture);
            if (default(T) is long) return From<long>(value).ToString("G", CultureInfo.InvariantCulture);
            if (default(T) is ulong) return From<ulong>(value).ToString("G", CultureInfo.InvariantCulture);
            if (default(T) is nint) return From<nint>(value).ToString("G", CultureInfo.InvariantCulture);
            if (default(T) is nuint) return From<nuint>(value).ToString("G", CultureInfo.InvariantCulture);
            if (default(T) is float) return From<float>(value).ToString("G", CultureInfo.InvariantCulture);
            if (default(T) is double) return From<double>(value).ToString("G", CultureInfo.InvariantCulture);
            throw new NotSupportedException();
        }

        public static bool IsSupported()
        {
            if (default(T) is byte) return true;
            if (default(T) is sbyte) return true;
            if (default(T) is short) return true;
            if (default(T) is ushort) return true;
            if (default(T) is int) return true;
            if (default(T) is uint) return true;
            if (default(T) is long) return true;
            if (default(T) is ulong) return true;
            if (default(T) is nint) return true;
            if (default(T) is nuint) return true;
            if (default(T) is float) return true;
            if (default(T) is double) return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ThrowIfUnsupported()
        {
            if (!(default(T) is byte || default(T) is sbyte || default(T) is short || default(T) is ushort || default(T) is int || default(T) is uint || default(T) is long || default(T) is ulong || default(T) is nint || default(T) is nuint || default(T) is float || default(T) is double))
                ThrowUnsupported();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ThrowUnsupported() => throw new NotSupportedException("Specified type is not supported");
    }

    // Float to integer, as .NET 9 and later convert vector elements on every
    // processor: NaN is 0, and a value out of range is the nearest end.
    internal static class VectorMath
    {
        public static int ToInt32(float x)
            => float.IsNaN(x) ? 0 : x <= -2147483648f ? int.MinValue : x >= 2147483648f ? int.MaxValue : (int)x;

        public static uint ToUInt32(float x)
            => float.IsNaN(x) || x <= 0 ? 0 : x >= 4294967296f ? uint.MaxValue : (uint)x;

        public static long ToInt64(double x)
            => double.IsNaN(x) ? 0 : x <= -9223372036854775808.0 ? long.MinValue : x >= 9223372036854775808.0 ? long.MaxValue : (long)x;

        public static ulong ToUInt64(double x)
            => double.IsNaN(x) || x <= 0 ? 0 : x >= 18446744073709551616.0 ? ulong.MaxValue : (ulong)x;
    }
}
