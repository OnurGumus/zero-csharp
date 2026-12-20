using System;
using System.Numerics;

namespace CheckedNumbersSample;

public static class Program
{
    // A checked expression chooses the operator on the constrained type.
    static TResult Add<T, TOther, TResult>(T left, TOther right)
        where T : IAdditionOperators<T, TOther, TResult> => checked(left + right);

    static T Divide<T>(T x, T y) where T : IDivisionOperators<T, T, T> => checked(x / y);

    static bool Arithmetic<T>() where T : INumberBase<T>
    {
        checked
        {
            T one = T.One, two = one + one, x = two * two;
            if (x - one != two + one || x / two != two || -T.Zero != T.Zero) return false;
            if (x++ != two + two || --x != two + two) return false;
            return ++x == two + two + one && x-- == two + two + one && x == two + two;
        }
    }

    static bool Bounds<T>() where T : IBinaryInteger<T>, IMinMaxValue<T>
    {
        T max = T.MaxValue, min = T.MinValue;
        if (!Arithmetic<T>() || unchecked(max + T.One) != min ||
            unchecked(min - T.One) != max || unchecked(max * (T.One + T.One)) != T.AllBitsSet - T.One)
            return false;

        T x = max;
        if (Catch.Run(ref x, static (ref T n) => n = checked(n + T.One)) is not OverflowException ||
            Catch.Run(ref x, static (ref T n) => n = checked(n * (T.One + T.One))) is not OverflowException ||
            Catch.Run(ref x, static (ref T n) => { checked { n++; } }) is not OverflowException ||
            x != max) return false;

        x = min;
        if (Catch.Run(ref x, static (ref T n) => n = checked(n - T.One)) is not OverflowException ||
            Catch.Run(ref x, static (ref T n) => { checked { n--; } }) is not OverflowException ||
            x != min) return false;

        x = T.IsNegative(min) ? min : T.One;
        return Catch.Run(ref x, static (ref T n) => n = checked(-n)) is OverflowException;
    }

    static bool DivisionOverflow<T>() where T : ISignedNumber<T>, IMinMaxValue<T>
    {
        T min = T.MinValue;
        return Catch.Run(ref min, static (ref T n) => n = Divide(n, T.NegativeOne))
            is OverflowException;
    }

    public static int Main()
    {
        if (!Bounds<sbyte>() || !Bounds<byte>()) return 1;
        if (!Bounds<short>() || !Bounds<ushort>() || !Bounds<char>()) return 2;
        if (!Bounds<int>() || !Bounds<uint>()) return 3;
        if (!Bounds<long>() || !Bounds<ulong>()) return 4;
        if (!Bounds<nint>() || !Bounds<nuint>()) return 5;
        if (!Arithmetic<Half>() || !Arithmetic<float>() || !Arithmetic<double>() ||
            !Arithmetic<decimal>() || !Arithmetic<BigInteger>()) return 6;
        if (Divide<sbyte>(sbyte.MinValue, -1) != sbyte.MinValue ||
            Divide<short>(short.MinValue, -1) != short.MinValue) return 7;
        if (!double.IsPositiveInfinity(Divide(1.0, 0.0))) return 8;
        if (!DivisionOverflow<int>() || !DivisionOverflow<long>() ||
            !DivisionOverflow<nint>()) return 9;
        int n = 1;
        if (Catch.Run(ref n, static (ref int x) => x = Divide(x, 0))
            is not DivideByZeroException) return 10;
        if (Add<Offset, int, int>(new Offset(int.MaxValue), 1) != int.MinValue ||
            Catch.Run(ref n, static (ref int x) =>
                x = Add<Distance, int, int>(new Distance(int.MaxValue), x))
                    is not OverflowException) return 11;
        Console.WriteLine("PASS checked numbers");
        return 0;
    }
}

// The interface falls back to the regular operator unless the type
// supplies its own checked version. The result can differ from the input type.
readonly struct Offset(int value) : IAdditionOperators<Offset, int, int>
{
    public static int operator +(Offset x, int y) => unchecked(x.Value + y);
    private int Value => value;
}

readonly struct Distance(int value) : IAdditionOperators<Distance, int, int>
{
    public static int operator +(Distance x, int y) => unchecked(x.Value + y);
    public static int operator checked +(Distance x, int y) => checked(x.Value + y);
    private int Value => value;
}
