using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

// Arm64 instructions, under the names .NET gives them.
//
// IsSupported is decided at compile time: when compiling for arm64 the compiler
// replaces it with true or false according to the -m flags passed to bflat, and
// replaces each method call with its instruction. For any other target nothing
// is replaced, so IsSupported has to say false itself. The methods' bodies
// never run: check IsSupported before calling them.
namespace System.Runtime.Intrinsics.Arm
{
    [Intrinsic]
    public abstract unsafe class AdvSimd
    {
        public static bool IsSupported => false;

        public static Vector128<float> Add(Vector128<float> left, Vector128<float> right) => Add(left, right);
        public static Vector128<int> Add(Vector128<int> left, Vector128<int> right) => Add(left, right);
        public static Vector128<float> Subtract(Vector128<float> left, Vector128<float> right) => Subtract(left, right);
        public static Vector128<float> Multiply(Vector128<float> left, Vector128<float> right) => Multiply(left, right);
        public static Vector128<float> Max(Vector128<float> left, Vector128<float> right) => Max(left, right);
        public static Vector128<float> Min(Vector128<float> left, Vector128<float> right) => Min(left, right);
        public static Vector128<float> FusedMultiplyAdd(Vector128<float> addend, Vector128<float> left, Vector128<float> right) => FusedMultiplyAdd(addend, left, right);
        public static Vector128<float> RoundToNearest(Vector128<float> value) => RoundToNearest(value);
        public static Vector128<int> ConvertToInt32RoundToEven(Vector128<float> value) => ConvertToInt32RoundToEven(value);
        public static Vector128<uint> ShiftLeftLogical(Vector128<uint> value, byte count) => ShiftLeftLogical(value, count);
        public static Vector128<float> DuplicateToVector128(float value) => DuplicateToVector128(value);
        public static Vector128<int> DuplicateToVector128(int value) => DuplicateToVector128(value);
        public static Vector128<float> LoadVector128(float* address) => LoadVector128(address);
        public static Vector128<int> LoadVector128(int* address) => LoadVector128(address);
        public static Vector128<sbyte> LoadVector128(sbyte* address) => LoadVector128(address);
        public static void Store(float* address, Vector128<float> source) => Store(address, source);
        public static void Store(int* address, Vector128<int> source) => Store(address, source);
        public static Vector64<byte> PopCount(Vector64<byte> value) => PopCount(value);
        public static Vector128<float> Abs(Vector128<float> value) => Abs(value);
        public static Vector128<float> CompareLessThan(Vector128<float> left, Vector128<float> right) => CompareLessThan(left, right);
        public static Vector128<float> BitwiseSelect(Vector128<float> select, Vector128<float> left, Vector128<float> right) => BitwiseSelect(select, left, right);

        // Seq's Sum, Min and Max (lib/SeqSimd.cs).
        public static Vector128<long> LoadVector128(long* address) => LoadVector128(address);
        public static Vector128<int> Xor(Vector128<int> left, Vector128<int> right) => Xor(left, right);
        public static Vector128<int> And(Vector128<int> left, Vector128<int> right) => And(left, right);
        public static Vector128<int> Or(Vector128<int> left, Vector128<int> right) => Or(left, right);
        public static Vector128<int> Min(Vector128<int> left, Vector128<int> right) => Min(left, right);
        public static Vector128<int> Max(Vector128<int> left, Vector128<int> right) => Max(left, right);
        public static Vector128<long> BitwiseSelect(Vector128<long> select, Vector128<long> left, Vector128<long> right) => BitwiseSelect(select, left, right);

        [Intrinsic]
        public abstract class Arm64
        {
            public static bool IsSupported => false;

            public static Vector128<double> ZipLow(Vector128<double> left, Vector128<double> right) => ZipLow(left, right);
            public static Vector128<double> ZipHigh(Vector128<double> left, Vector128<double> right) => ZipHigh(left, right);
            public static Vector128<double> DuplicateSelectedScalarToVector128(Vector128<double> value, [ConstantExpected(Max = (byte)1)] byte index)
                => DuplicateSelectedScalarToVector128(value, index);

            public static Vector128<float> Divide(Vector128<float> left, Vector128<float> right) => Divide(left, right);
            public static Vector128<float> AddPairwise(Vector128<float> left, Vector128<float> right) => AddPairwise(left, right);
            public static Vector64<int> AddAcross(Vector128<int> value) => AddAcross(value);
            public static Vector64<float> MaxAcross(Vector128<float> value) => MaxAcross(value);
            public static Vector64<ushort> AddAcross(Vector64<byte> value) => AddAcross(value);
            public static Vector64<int> MinAcross(Vector128<int> value) => MinAcross(value);
            public static Vector64<int> MaxAcross(Vector128<int> value) => MaxAcross(value);
            public static Vector128<long> CompareGreaterThan(Vector128<long> left, Vector128<long> right) => CompareGreaterThan(left, right);
        }
    }

    // SDOT/UDOT, ARMv8.2 and later (-m dotprod).
    [Intrinsic]
    public abstract class Dp
    {
        public static bool IsSupported => false;

        public static Vector128<int> DotProduct(Vector128<int> addend, Vector128<sbyte> left, Vector128<sbyte> right) => DotProduct(addend, left, right);
    }

    // clz and rbit, in every arm64 processor; BitOperations uses them.
    [Intrinsic]
    public abstract class ArmBase
    {
        public static bool IsSupported => false;

        public static int LeadingZeroCount(uint value) => LeadingZeroCount(value);
        public static uint ReverseElementBits(uint value) => ReverseElementBits(value);

        [Intrinsic]
        public abstract class Arm64
        {
            public static bool IsSupported => false;

            public static int LeadingZeroCount(ulong value) => LeadingZeroCount(value);
            public static ulong ReverseElementBits(ulong value) => ReverseElementBits(value);
        }
    }
}
