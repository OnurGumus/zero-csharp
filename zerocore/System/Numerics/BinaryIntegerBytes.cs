namespace System.Numerics;

// Fixed-width integers. The source's signedness is independent of the
// destination's. Extra high bytes are legal only when they extend its sign.
internal static class BinaryIntegerBytes
{
    internal static bool TryRead(ReadOnlySpan<byte> source, bool unsigned, bool bigEndian,
        int size, bool signed, out ulong value)
    {
        value = 0;
        int n = source.Length;
        if (n == 0) return true;
        bool negative = !unsigned && source[bigEndian ? 0 : n - 1] >= 128;
        if (negative && !signed) return false;
        uint extension = negative ? 255u : 0u;
        for (int i = n - 1; i >= size; i--)
            if (source[NumberBounds.ByteIndex(i, n, bigEndian)] != extension) return false;

        // When the input fills the destination, the retained sign bit
        // must still describe the original value.
        if (signed && n >= size &&
            (source[NumberBounds.ByteIndex(size - 1, n, bigEndian)] >= 128) != negative)
            return false;

        value = negative ? ulong.MaxValue : 0;
        for (int i = Math.Min(n, size) - 1; i >= 0; i--)
            value = (value << 8) | source[NumberBounds.ByteIndex(i, n, bigEndian)];
        return true;
    }

    internal static bool TryWrite(ulong value, int size, bool bigEndian, Span<byte> destination,
        out int bytesWritten)
    {
        if (destination.Length < size) { bytesWritten = 0; return false; }
        for (int i = 0; i < size; i++)
            destination[NumberBounds.ByteIndex(i, size, bigEndian)] = (byte)(value >> (8 * i));
        bytesWritten = size;
        return true;
    }
}
