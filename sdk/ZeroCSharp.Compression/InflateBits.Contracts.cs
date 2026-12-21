using System.Diagnostics.Contracts;

namespace System.IO.Compression;

internal static class InflateBits
{
    [Pure, NoAlloc, NoLock]
    internal static int Extract(ulong pending, int offset, int count)
    {
        Contract.Requires(offset >= 0 && offset <= 48 && count >= 0 && count <= 16);
        Contract.Requires(offset + count <= 48);
        Contract.Ensures(Contract.Result<int>() >= 0 && Contract.Result<int>() < (1 << count));
        return (int)(pending >> offset) & ((1 << count) - 1);
    }
}
