using ZeroCSharp.Layouts;

static class LayoutSpecs
{
    [Prove, NoAlloc]
    static bool FieldAlignment(int end, int alignment)
    {
        Prove.Assume(end >= 0);
        Prove.Assume(alignment == 1 || alignment == 2 || alignment == 4 || alignment == 8);
        int start = Alignment.RoundUp(end, alignment);
        if (start == -1)
            return (long)end + alignment - 1 > int.MaxValue;
        return start >= end && start - end < alignment && (start & (alignment - 1)) == 0;
    }
}
