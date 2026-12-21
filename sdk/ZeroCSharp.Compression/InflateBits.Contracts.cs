using System.Diagnostics.Contracts;

namespace System.IO.Compression;

internal static class InflateBits
{
    // RFC 1950 CMF and FLG. A preset dictionary is a valid header,
    // even though the decoder must reject the unsupported dictionary.
    [Pure, NoAlloc, NoLock]
    internal static bool IsZLibHeader(int cmf, int flags)
    {
        Contract.Requires((uint)cmf <= 255 && (uint)flags <= 255);
        Contract.Ensures(Contract.Result<bool>() ==
            (cmf % 16 == 8 && cmf / 16 <= 7 && ((cmf << 8) | flags) % 31 == 0));
        return (cmf & 15) == 8 && cmf <= 120 && (cmf * 256 + flags) % 31 == 0;
    }

    [Pure, NoAlloc, NoLock]
    internal static int Extract(ulong pending, int offset, int count)
    {
        Contract.Requires(offset >= 0 && offset <= 48 && count >= 0 && count <= 16);
        Contract.Requires(offset + count <= 48);
        Contract.Ensures(Contract.Result<int>() >= 0 && Contract.Result<int>() < (1 << count));
        return (int)(pending >> offset) & ((1 << count) - 1);
    }
}
