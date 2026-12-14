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
}
