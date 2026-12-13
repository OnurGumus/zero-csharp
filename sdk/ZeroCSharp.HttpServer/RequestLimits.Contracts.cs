using System.Diagnostics.Contracts;

namespace Microsoft.AspNetCore.Http;

internal static class RequestLimits
{
    // A negative result means the next decimal digit would exceed the
    // configured body limit. Never multiply the prefix until it fits.
    [Pure, NoAlloc, NoLock]
    internal static int AppendLength(int prefix, int digit, int limit)
    {
        Contract.Requires(prefix >= 0 && limit >= 0);
        Contract.Requires((uint)digit < 10);
        Contract.Ensures(Contract.Result<int>() ==
            ((long)prefix * 10 + digit <= limit ? prefix * 10 + digit : -1));

        if (digit > limit || prefix > (limit - digit) / 10) return -1;
        return prefix * 10 + digit;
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
}
