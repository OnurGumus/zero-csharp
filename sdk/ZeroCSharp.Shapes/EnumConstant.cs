using System;

namespace ZeroCSharp.Shapes;

internal static class EnumConstant
{
    internal static ulong Bits(object? value) => value switch
    {
        sbyte v => EnumBits.Signed(v, 8),
        short v => EnumBits.Signed(v, 16),
        int v => EnumBits.Signed(v, 32),
        long v => EnumBits.Signed(v, 64),
        _ => Convert.ToUInt64(value)
    };
}
