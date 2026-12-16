static class PathSpecs
{
    // Joining any three parts either rejects an oversize result before
    // allocation or leaves exactly enough room for both separators and names.
    [Prove, NoAlloc, NoThrow]
    static bool PathJoinFits(int a, int b, int c, bool first, bool second)
    {
        Prove.Assume(a >= 0 && b >= 0 && c >= 0);
        long needed = (long)a + b + c + (first ? 1 : 0) + (second ? 1 : 0);
        int pair = PathBounds.JoinedLength(a, b, first);
        if (pair < 0) return needed > int.MaxValue / 2;
        int size = PathBounds.JoinedLength(pair, c, second);
        if (needed > int.MaxValue / 2) return size == -1;
        return pair == checked(a + b + (first ? 1 : 0))
            && pair <= size && size == needed;
    }
}
