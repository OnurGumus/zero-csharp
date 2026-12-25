using System.Diagnostics.Contracts;

namespace Microsoft.Extensions.Caching.Memory;

internal static class CacheCapacity
{
    // Same upper bound as HashHelpers.ExpandPrime. EnsureCapacity picks
    // the prime at or above this target when the current table is full.
    internal const int MaxPrime = 0x7FFFFFC3;

    internal static int GrowthTarget(int count)
    {
        Contract.Requires(count >= 0 && count < MaxPrime);
        Contract.Ensures(Contract.Result<int>() > count && Contract.Result<int>() <= MaxPrime);
        Contract.Ensures(Contract.Result<int>() ==
            (count == 0 ? 1 : 2L * count > MaxPrime ? MaxPrime : 2L * count));

        return count == 0 ? 1 : count > MaxPrime / 2 ? MaxPrime : count * 2;
    }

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
