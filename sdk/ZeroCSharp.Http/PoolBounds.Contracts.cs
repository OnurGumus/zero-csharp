using System.Diagnostics.Contracts;

namespace System.Net.Http;

internal static class PoolBounds
{
    // Nonnegative monotonic timestamps and TimeSpan values in ticks.
    // Subtract before comparing so a very long timeout cannot wrap.
    [Pure, NoAlloc, NoLock]
    internal static bool Expired(long start, long now, long timeout)
    {
        Contract.Requires(start >= 0 && now >= 0);
        Contract.Ensures(Contract.Result<bool>() ==
            (now < start || (timeout >= 0 && now - start >= timeout)));
        return now < start || (timeout >= 0 && now - start >= timeout);
    }

    // Only after successfully parsing and buffering the entire response.
    [Pure, NoAlloc, NoLock]
    internal static bool Reusable(bool persistent, bool noBody, bool length, bool chunked, bool clean)
    {
        Contract.Ensures(Contract.Result<bool>() ==
            (persistent && clean && (noBody || length || chunked) && !(length && chunked)));
        return persistent && clean && !(length && chunked) && (noBody || length || chunked);
    }

    [Pure, NoAlloc, NoLock]
    internal static int AfterReturn(int idle, int capacity, bool closed)
    {
        Contract.Requires(idle >= 0 && idle <= capacity);
        Contract.Ensures(Contract.Result<int>() ==
            (closed || idle == capacity ? idle : idle + 1));
        return closed || idle == capacity ? idle : idle + 1;
    }
}
