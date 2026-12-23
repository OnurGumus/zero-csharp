namespace System.IO;

internal static class BinaryReadBounds
{
    internal const int BufferSize = 128;

    // Each output slot can take one byte, or two with UTF-16. A partial
    // scalar may already hold up to three bytes. Always read at least one
    // more byte to make progress. Cap before doubling to avoid overflow.
    internal static int NextBlock(int remaining, bool utf16, bool pending)
    {
        if (remaining > BufferSize) return BufferSize;
        int bytes = utf16 ? remaining * 2 : remaining;
        if (pending)
        {
            int reserve = utf16 ? 3 : 1;
            bytes = bytes > reserve ? bytes - reserve : 1;
        }
        return bytes > BufferSize ? BufferSize : bytes;
    }
}
