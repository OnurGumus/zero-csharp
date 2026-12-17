using System.Diagnostics.Contracts;

namespace System.Net.ServerSentEvents;

internal static class EventParserBounds
{
    internal const long MaxMilliseconds = long.MaxValue / 10000;
    internal const int MaxBytes = 16 * 1024 * 1024;

    [Pure, NoAlloc, NoLock]
    internal static long RetryDigit(long value, int digit)
    {
        Contract.Requires(value >= 0 && value <= MaxMilliseconds && (uint)digit < 10);
        Contract.Ensures(Contract.Result<long>() ==
            (value * 10 + digit <= MaxMilliseconds ? value * 10 + digit : -1));
        long next = value * 10 + digit;
        return next <= MaxMilliseconds ? next : -1;
    }

    [Pure, NoAlloc, NoLock]
    internal static int AppendSize(int used, int count)
    {
        Contract.Requires(used >= 0 && used <= MaxBytes && count >= 0);
        Contract.Ensures(Contract.Result<int>() ==
            ((long)used + count <= MaxBytes ? used + count : -1));
        return count <= MaxBytes - used ? used + count : -1;
    }
}
