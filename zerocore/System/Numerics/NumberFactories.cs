using System.Numerics;
using System.Runtime.CompilerServices;
using System.Diagnostics.CodeAnalysis;

namespace System.Numerics
{
    public partial interface INumberBase<TSelf> where TSelf : INumberBase<TSelf>
    {
        // Closed generic calls can discard the hook path for built-in pairs.
        internal static virtual bool IsBuiltIn => false;

        // A conversion belongs to either type. Ask the destination first.
        // Only a declined conversion falls through. An overflow propagates.
        protected static abstract bool TryConvertFromChecked<TOther>(TOther value,
            [MaybeNullWhen(false)] out TSelf result) where TOther : INumberBase<TOther>;
        protected static abstract bool TryConvertToChecked<TOther>(TSelf value,
            [MaybeNullWhen(false)] out TOther result) where TOther : INumberBase<TOther>;

        static virtual TSelf CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther> =>
            FromChecked(value);

        internal static TSelf FromChecked<TOther>(TOther value) where TOther : INumberBase<TOther>
        {
            if (typeof(TSelf) == typeof(TOther)) return Unsafe.As<TOther, TSelf>(ref value);
            if (TSelf.TryConvertFromChecked(value, out var result) ||
                TOther.TryConvertToChecked<TSelf>(value, out result)) return result;
            throw new NotSupportedException();
        }

        protected static abstract bool TryConvertFromSaturating<TOther>(TOther value,
            [MaybeNullWhen(false)] out TSelf result) where TOther : INumberBase<TOther>;
        protected static abstract bool TryConvertToSaturating<TOther>(TSelf value,
            [MaybeNullWhen(false)] out TOther result) where TOther : INumberBase<TOther>;

        static virtual TSelf CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther> =>
            FromSaturating(value);

        internal static TSelf FromSaturating<TOther>(TOther value) where TOther : INumberBase<TOther>
        {
            if (typeof(TSelf) == typeof(TOther)) return Unsafe.As<TOther, TSelf>(ref value);
            if (TSelf.TryConvertFromSaturating(value, out var result) ||
                TOther.TryConvertToSaturating<TSelf>(value, out result)) return result;
            throw new NotSupportedException();
        }

        protected static abstract bool TryConvertFromTruncating<TOther>(TOther value,
            [MaybeNullWhen(false)] out TSelf result) where TOther : INumberBase<TOther>;
        protected static abstract bool TryConvertToTruncating<TOther>(TSelf value,
            [MaybeNullWhen(false)] out TOther result) where TOther : INumberBase<TOther>;

        static virtual TSelf CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther> =>
            FromTruncating(value);

        internal static TSelf FromTruncating<TOther>(TOther value) where TOther : INumberBase<TOther>
        {
            if (typeof(TSelf) == typeof(TOther)) return Unsafe.As<TOther, TSelf>(ref value);
            if (TSelf.TryConvertFromTruncating(value, out var result) ||
                TOther.TryConvertToTruncating<TSelf>(value, out result)) return result;
            throw new NotSupportedException();
        }
    }

    // Built-in pairs have a direct, closed conversion in each factory. If
    // either endpoint is external, only that endpoint knows its representation.
    internal interface IBuiltInNumber<TSelf> : INumberBase<TSelf> where TSelf : IBuiltInNumber<TSelf>
    {
        static bool INumberBase<TSelf>.IsBuiltIn => true;

        // Only the IEEE types distinguish NaN from the other operand.
        static TSelf INumberBase<TSelf>.MaxMagnitudeNumber(TSelf x, TSelf y) => TSelf.MaxMagnitude(x, y);
        static TSelf INumberBase<TSelf>.MinMagnitudeNumber(TSelf x, TSelf y) => TSelf.MinMagnitude(x, y);

        static bool INumberBase<TSelf>.TryConvertFromChecked<TOther>(TOther value,
            [MaybeNullWhen(false)] out TSelf result)
        {
            if (!TOther.IsBuiltIn) { result = default; return false; }
            result = TSelf.CreateChecked(value);
            return true;
        }

        static bool INumberBase<TSelf>.TryConvertToChecked<TOther>(TSelf value,
            [MaybeNullWhen(false)] out TOther result)
        {
            if (!TOther.IsBuiltIn) { result = default; return false; }
            result = TOther.CreateChecked(value);
            return true;
        }

        static bool INumberBase<TSelf>.TryConvertFromSaturating<TOther>(TOther value,
            [MaybeNullWhen(false)] out TSelf result)
        {
            if (!TOther.IsBuiltIn) { result = default; return false; }
            result = TSelf.CreateSaturating(value);
            return true;
        }

        static bool INumberBase<TSelf>.TryConvertToSaturating<TOther>(TSelf value,
            [MaybeNullWhen(false)] out TOther result)
        {
            if (!TOther.IsBuiltIn) { result = default; return false; }
            result = TOther.CreateSaturating(value);
            return true;
        }

        static bool INumberBase<TSelf>.TryConvertFromTruncating<TOther>(TOther value,
            [MaybeNullWhen(false)] out TSelf result)
        {
            if (!TOther.IsBuiltIn) { result = default; return false; }
            result = TSelf.CreateTruncating(value);
            return true;
        }

        static bool INumberBase<TSelf>.TryConvertToTruncating<TOther>(TSelf value,
            [MaybeNullWhen(false)] out TOther result)
        {
            if (!TOther.IsBuiltIn) { result = default; return false; }
            result = TOther.CreateTruncating(value);
            return true;
        }
    }

    public readonly partial struct BigInteger : IBuiltInNumber<BigInteger> { }
}

namespace System
{
    public partial struct SByte : IBuiltInNumber<sbyte> { }
    public partial struct Byte : IBuiltInNumber<byte> { }
    public partial struct Int16 : IBuiltInNumber<short> { }
    public partial struct UInt16 : IBuiltInNumber<ushort> { }
    public partial struct Char : IBuiltInNumber<char> { }
    public partial struct Int32 : IBuiltInNumber<int> { }
    public partial struct UInt32 : IBuiltInNumber<uint> { }
    public partial struct Int64 : IBuiltInNumber<long> { }
    public partial struct UInt64 : IBuiltInNumber<ulong> { }
    public partial struct IntPtr : IBuiltInNumber<nint> { }
    public partial struct UIntPtr : IBuiltInNumber<nuint> { }
    public partial struct Single : IBuiltInNumber<float> { }
    public partial struct Double : IBuiltInNumber<double> { }
    public partial struct Decimal : IBuiltInNumber<decimal> { }
    public partial struct Half : IBuiltInNumber<Half> { }
}
