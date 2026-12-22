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

    // The order of .NET's own tables. Its sort isn't stable, so the names of one
    // value can change places, and it leaves a table alone that is in order.
    internal static (string Name, ulong Bits)[] InOrder((string Name, ulong Bits)[] fields)
    {
        var bits = Array.ConvertAll(fields, f => f.Bits);
        bool sorted = true;
        for (int i = 1; i < bits.Length; i++) sorted &= bits[i - 1] <= bits[i];
        if (!sorted) Array.Sort(bits, fields);
        return fields;
    }
}
