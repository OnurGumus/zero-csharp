using System.Diagnostics.Contracts;

namespace System.Net.Http;

internal static class DecompressionBounds
{
    // Probe one byte beyond the remaining allowance to distinguish an
    // exact fit from an overrun, even when the limit is int.MaxValue.
    [Pure, NoAlloc, NoLock]
    internal static int DecodeSize(int remaining, int capacity)
    {
        Contract.Requires(remaining >= 0 && capacity > 0);
        Contract.Ensures(Contract.Result<int>() ==
            ((long)remaining + 1 < capacity ? remaining + 1 : capacity));
        return remaining >= capacity ? capacity : remaining + 1;
    }
}
