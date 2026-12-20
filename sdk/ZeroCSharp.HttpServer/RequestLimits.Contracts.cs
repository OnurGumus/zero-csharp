using System.Diagnostics.Contracts;

namespace Microsoft.AspNetCore.Http;

internal static class RequestLimits
{
    // Each connection owns one worker, including while idle. The extra
    // workers cannot increase the number of simultaneous request handlers.
    [Pure, NoAlloc, NoLock]
    internal static int ConnectionCapacity(int concurrent, int idle)
    {
        Contract.Requires(concurrent >= 1 && concurrent <= 4096 && idle >= 0 && idle <= 4096);
        Contract.Ensures(Contract.Result<int>() == (long)concurrent + idle);
        return concurrent + idle;
    }

    // A negative result means the next decimal digit would exceed the
    // configured limit. Never multiply the prefix until it fits.
    [Pure, NoAlloc, NoLock]
    internal static int AppendDecimal(int prefix, int digit, int limit)
    {
        Contract.Requires(prefix >= 0 && limit >= 0);
        Contract.Requires((uint)digit < 10);
        Contract.Ensures(Contract.Result<int>() ==
            ((long)prefix * 10 + digit <= limit ? prefix * 10 + digit : -1));

        if (digit > limit || prefix > (limit - digit) / 10) return -1;
        return prefix * 10 + digit;
    }

    [Pure, NoAlloc, NoLock]
    internal static int AppendPortDigit(int prefix, char c)
    {
        Contract.Requires(prefix >= 0 && prefix <= 65535);
        Contract.Ensures(Contract.Result<int>() ==
            (c >= '0' && c <= '9' && prefix * 10 + (c - '0') <= 65535
                ? prefix * 10 + (c - '0') : -1));

        if (c < '0' || c > '9') return -1;
        return AppendDecimal(prefix, c - '0', 65535);
    }

    // A read can contain the end of the headers, the body and bytes
    // beyond this request. Only the body belongs in the destination.
    [Pure, NoAlloc, NoLock]
    internal static int BufferedBody(int used, int start, int length)
    {
        Contract.Requires(start >= 0 && used >= start && length >= 0);
        Contract.Ensures(Contract.Result<int>() >= 0 && Contract.Result<int>() <= length);
        Contract.Ensures(Contract.Result<int>() <= used - start);
        Contract.Ensures(Contract.Result<int>() == used - start || Contract.Result<int>() == length);
        return used - start < length ? used - start : length;
    }

    // Emit one hex digit from the low end of a response chunk length.
    [Pure, NoAlloc, NoLock]
    internal static int ChunkDigit(int size)
    {
        Contract.Requires(size >= 0);
        Contract.Ensures((uint)Contract.Result<int>() < 16);
        Contract.Ensures((long)(size >> 4) * 16 + Contract.Result<int>() == size);
        return size & 15;
    }

    [Pure, NoAlloc, NoLock]
    internal static bool CanReuse(bool persistent, bool stopped, bool bodyFinished)
    {
        Contract.Ensures(Contract.Result<bool>() == (persistent && !stopped && bodyFinished));
        return persistent && !stopped && bodyFinished;
    }
}
