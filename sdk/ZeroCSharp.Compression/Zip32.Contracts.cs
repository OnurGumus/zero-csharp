using System.Diagnostics.Contracts;

namespace System.IO.Compression;

internal static class Zip32
{
    // The all-ones value is the ZIP64 sentinel. The initial position of
    // a caller's stream can already be outside ZIP32, even near long.MaxValue.
    internal static bool CanAppendZipData(long position, int count)
    {
        Contract.Requires(count >= 0);
        Contract.Ensures(Contract.Result<bool>() ==
            (position >= 0 && (ulong)position + (uint)count < uint.MaxValue));

        return position >= 0 && position < (long)uint.MaxValue - count;
    }
}
