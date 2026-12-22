namespace ZeroCSharp.Shapes;

// Enum tables are in unsigned order at the width of the underlying type.
// Widening a negative value directly to ulong would sign-extend it.
internal static class EnumBits
{
    internal static ulong Signed(long value, int width) =>
        unchecked((ulong)value) & (ulong.MaxValue >> (64 - width));
}
