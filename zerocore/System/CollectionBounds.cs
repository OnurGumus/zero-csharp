namespace System;

internal static class CollectionBounds
{
    internal static bool Fits(int count, int start, int length) =>
        (uint)start <= (uint)count && (uint)length <= (uint)(count - start);

    // Check for a child before multiplying. Even an almost full Int32
    // index space can have leaves whose index times four would overflow.
    internal static int FirstChild(int index, int count) =>
        index <= ((count - 2) >> 2) ? 4 * index + 1 : -1;
}
