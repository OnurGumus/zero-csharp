using System.Diagnostics.Contracts;

namespace System.Net.Http;

internal static class ChunkSize
{
    // A length may exceed the largest buffer. -1 means read to EOF.
    [Pure, NoAlloc, NoLock]
    internal static int ReadSize(long remaining, int available)
    {
        Contract.Requires(remaining >= -1 && available >= 0);
        Contract.Ensures(Contract.Result<int>() ==
            (remaining < 0 || remaining > available ? available : (int)remaining));
        return remaining < 0 || remaining >= available ? available : (int)remaining;
    }

    // The final CR of a partial line can pair with the next read's LF.
    [Pure, NoAlloc, NoLock]
    internal static int ResumeScan(int length) => length == 0 ? 0 : length - 1;

    [Pure, NoAlloc, NoLock]
    internal static int Digit(int c) => c >= '0' && c <= '9' ? c - '0' :
        (c | 32) >= 'a' && (c | 32) <= 'f' ? (c | 32) - 'a' + 10 : -1;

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

    // A small single chunk or tail can fit exactly. After a short block,
    // aggregate small chunks so a stream of one-byte chunks cannot force
    // an allocation per chunk. The budget already excludes pending bytes.
    [Pure, NoAlloc, NoLock]
    internal static int BlockCapacity(int pending, int budget, int previous)
    {
        Contract.Requires(pending > 0 && budget >= 0);
        Contract.Ensures(Contract.Result<int>() > 0 && Contract.Result<int>() <= 4096);
        Contract.Ensures(Contract.Result<int>() ==
            (pending <= 256 && (previous == 0 || previous == 4096) ? pending :
                (long)pending + budget < 4096 ? pending + budget : 4096));

        if (pending <= 256 && (previous == 0 || previous == 4096)) return pending;
        return (long)pending + budget < 4096 ? pending + budget : 4096;
    }
}
