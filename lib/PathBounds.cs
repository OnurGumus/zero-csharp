using System.Diagnostics.Contracts;

// Shared by Path and the DotNetProve specs. Inputs are nonnegative lengths.
// Reserve space for the UTF-16 result before appending either piece.
internal static class PathBounds
{
    [NoAlloc, NoThrow]
    internal static int JoinedLength(int left, int right, bool separator)
    {
        Contract.Requires(left >= 0 && right >= 0);
        Contract.Ensures(Contract.Result<int>() ==
            ((long)left + right + (separator ? 1 : 0) > StrBounds.MaxLength
                ? -1 : left + right + (separator ? 1 : 0)));

        int room = StrBounds.MaxLength - left - (separator ? 1 : 0);
        return right > room ? -1 : left + right + (separator ? 1 : 0);
    }
}
