namespace ZeroCSharp.Layouts;

internal static class Alignment
{
    // -1 means the field or the tail padding would overflow the layout.
    internal static int RoundUp(int end, int alignment)
    {
        int mask = alignment - 1;
        return end > int.MaxValue - mask ? -1 : (end + mask) & ~mask;
    }
}
