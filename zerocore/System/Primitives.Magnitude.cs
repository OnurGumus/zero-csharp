using System.Numerics;

namespace System;

public partial struct SByte
{
    public static sbyte MaxMagnitude(sbyte x, sbyte y) =>
        NumberBounds.PreferSigned(x, y, true) ? x : y;
    public static sbyte MinMagnitude(sbyte x, sbyte y) =>
        NumberBounds.PreferSigned(x, y, false) ? x : y;
}

public partial struct Byte
{
    static byte INumberBase<byte>.MaxMagnitude(byte x, byte y) => x > y ? x : y;
    static byte INumberBase<byte>.MinMagnitude(byte x, byte y) => x < y ? x : y;
}

public partial struct Int16
{
    public static short MaxMagnitude(short x, short y) =>
        NumberBounds.PreferSigned(x, y, true) ? x : y;
    public static short MinMagnitude(short x, short y) =>
        NumberBounds.PreferSigned(x, y, false) ? x : y;
}

public partial struct UInt16
{
    static ushort INumberBase<ushort>.MaxMagnitude(ushort x, ushort y) => x > y ? x : y;
    static ushort INumberBase<ushort>.MinMagnitude(ushort x, ushort y) => x < y ? x : y;
}

public partial struct Char
{
    static char INumberBase<char>.MaxMagnitude(char x, char y) => x > y ? x : y;
    static char INumberBase<char>.MinMagnitude(char x, char y) => x < y ? x : y;
}

public partial struct Int32
{
    public static int MaxMagnitude(int x, int y) =>
        NumberBounds.PreferSigned(x, y, true) ? x : y;
    public static int MinMagnitude(int x, int y) =>
        NumberBounds.PreferSigned(x, y, false) ? x : y;
}

public partial struct UInt32
{
    static uint INumberBase<uint>.MaxMagnitude(uint x, uint y) => x > y ? x : y;
    static uint INumberBase<uint>.MinMagnitude(uint x, uint y) => x < y ? x : y;
}

public partial struct Int64
{
    public static long MaxMagnitude(long x, long y) =>
        NumberBounds.PreferSigned(x, y, true) ? x : y;
    public static long MinMagnitude(long x, long y) =>
        NumberBounds.PreferSigned(x, y, false) ? x : y;
}

public partial struct UInt64
{
    static ulong INumberBase<ulong>.MaxMagnitude(ulong x, ulong y) => x > y ? x : y;
    static ulong INumberBase<ulong>.MinMagnitude(ulong x, ulong y) => x < y ? x : y;
}

public partial struct IntPtr
{
    public static nint MaxMagnitude(nint x, nint y) =>
        NumberBounds.PreferSigned(x, y, true) ? x : y;
    public static nint MinMagnitude(nint x, nint y) =>
        NumberBounds.PreferSigned(x, y, false) ? x : y;
}

public partial struct UIntPtr
{
    static nuint INumberBase<nuint>.MaxMagnitude(nuint x, nuint y) => x > y ? x : y;
    static nuint INumberBase<nuint>.MinMagnitude(nuint x, nuint y) => x < y ? x : y;
}

public partial struct Half
{
    public static Half MaxMagnitude(Half x, Half y) =>
        new Half(FloatingBits.HalfMagnitude(x._value, y._value, true, false));
    public static Half MaxMagnitudeNumber(Half x, Half y) =>
        new Half(FloatingBits.HalfMagnitude(x._value, y._value, true, true));
    public static Half MinMagnitude(Half x, Half y) =>
        new Half(FloatingBits.HalfMagnitude(x._value, y._value, false, false));
    public static Half MinMagnitudeNumber(Half x, Half y) =>
        new Half(FloatingBits.HalfMagnitude(x._value, y._value, false, true));
}

public partial struct Single
{
    public static float MaxMagnitude(float x, float y) =>
        FloatingBits.Binary32.PreferMagnitude(Bits(x), Bits(y), true, false) ? x : y;
    public static float MaxMagnitudeNumber(float x, float y) =>
        FloatingBits.Binary32.PreferMagnitude(Bits(x), Bits(y), true, true) ? x : y;
    public static float MinMagnitude(float x, float y) =>
        FloatingBits.Binary32.PreferMagnitude(Bits(x), Bits(y), false, false) ? x : y;
    public static float MinMagnitudeNumber(float x, float y) =>
        FloatingBits.Binary32.PreferMagnitude(Bits(x), Bits(y), false, true) ? x : y;
}

public partial struct Double
{
    public static double MaxMagnitude(double x, double y) =>
        FloatingBits.Binary64.PreferMagnitude(Bits(x), Bits(y), true, false) ? x : y;
    public static double MaxMagnitudeNumber(double x, double y) =>
        FloatingBits.Binary64.PreferMagnitude(Bits(x), Bits(y), true, true) ? x : y;
    public static double MinMagnitude(double x, double y) =>
        FloatingBits.Binary64.PreferMagnitude(Bits(x), Bits(y), false, false) ? x : y;
    public static double MinMagnitudeNumber(double x, double y) =>
        FloatingBits.Binary64.PreferMagnitude(Bits(x), Bits(y), false, true) ? x : y;
}
