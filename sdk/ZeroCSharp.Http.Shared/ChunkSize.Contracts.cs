using System.Diagnostics.Contracts;

namespace System.Net.Http;

internal static class ChunkSize
{
    // One step of HTTP/1.1's hexadecimal chunk length parser. A negative
    // result rejects the chunk before the multiply can overflow.
    [Pure, NoAlloc, NoLock]
    internal static int AppendChunkDigit(int prefix, int digit, int remaining)
    {
        Contract.Requires(prefix >= 0 && remaining >= 0);
        Contract.Requires((uint)digit < 16);
        Contract.Ensures(Contract.Result<int>() ==
            ((long)prefix * 16 + digit <= remaining ? prefix * 16 + digit : -1));

        if (digit > remaining || prefix > (remaining - digit) / 16) return -1;
        return prefix * 16 + digit;
    }

    // A positive value counts payload bytes. Between chunks the CRLF
    // must be consumed before another size can be read.
    internal const int NeedSize = -1;
    internal const int NeedSeparator = -2;
    internal const int Done = 0;

    [Pure, NoAlloc, NoLock]
    internal static int AfterRead(int pending, int count)
    {
        Contract.Requires(pending > 0 && count > 0 && count <= pending);
        Contract.Ensures(Contract.Result<int>() ==
            (count == pending ? NeedSeparator : pending - count));
        return count == pending ? NeedSeparator : pending - count;
    }

    [Pure, NoAlloc, NoLock]
    internal static int Reserve(int budget, int size)
    {
        Contract.Requires(budget >= 0 && size >= 0);
        Contract.Ensures(Contract.Result<int>() == (size > budget ? -1 : budget - size));
        return size > budget ? -1 : budget - size;
    }
}
