using System.Diagnostics.Contracts;

namespace Microsoft.Extensions.Caching.Memory;

internal static class CacheCapacity
{
    // Two nonnegative long sizes fit in an unsigned sum, even when their
    // signed sum would wrap. Subtract first in the actual admission check.
    internal static bool FitsCacheLimit(long used, long size, long limit)
    {
        Contract.Requires(used >= 0 && size >= 0 && limit >= 0);
        Contract.Ensures(Contract.Result<bool>() ==
            ((ulong)used + (ulong)size <= (ulong)limit));

        return size <= limit - used;
    }
}
