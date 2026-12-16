using System.Diagnostics.Contracts;

namespace Microsoft.AspNetCore.Http;

internal static class WebSocketFrame
{
    [Pure, NoAlloc, NoLock]
    internal static bool AllowedOpcode(int opcode, bool fragmented, bool final, int marker)
    {
        Contract.Requires(opcode >= 0 && opcode < 16 && marker >= 0 && marker <= 127);
        Contract.Ensures(Contract.Result<bool>() ==
            ((opcode == 0 && fragmented) ||
             ((opcode == 1 || opcode == 2) && !fragmented) ||
             ((opcode == 8 || opcode == 9 || opcode == 10) && final && marker <= 125)));

        if (opcode >= 8) return opcode <= 10 && final && marker < 126;
        return fragmented ? opcode == 0 : opcode == 1 || opcode == 2;
    }

    // Read the eight-byte field as signed big endian. A set high bit is
    // invalid, as is a longer form than needed.
    [Pure, NoAlloc, NoLock]
    internal static long PayloadLength(int marker, long extended)
    {
        Contract.Requires(marker >= 0 && marker <= 127);
        Contract.Ensures(Contract.Result<long>() == (marker < 126 ? marker :
            marker == 126 ? (extended >= 126 && extended <= 65535 ? extended : -1) :
            (extended >= 65536 ? extended : -1)));

        if (marker < 126) return marker;
        if (marker == 126 && extended >= 126 && extended <= 65535) return extended;
        if (marker == 127 && extended > 65535) return extended;
        return -1;
    }

    [Pure, NoAlloc, NoLock]
    internal static int PayloadSlice(long remaining, int capacity)
    {
        Contract.Requires(remaining >= 0 && capacity >= 0);
        Contract.Ensures(Contract.Result<int>() >= 0 && Contract.Result<int>() <= capacity);
        Contract.Ensures(Contract.Result<int>() <= remaining);
        Contract.Ensures(Contract.Result<int>() == remaining || Contract.Result<int>() == capacity);
        return remaining < capacity ? (int)remaining : capacity;
    }

    [Pure, NoAlloc, NoLock]
    internal static int MaskIndex(int phase, int offset)
    {
        Contract.Requires(phase >= 0 && phase < 4 && offset >= 0);
        Contract.Ensures((uint)Contract.Result<int>() < 4);
        Contract.Ensures(Contract.Result<int>() == (((long)phase + offset) & 3));
        return (phase + (offset & 3)) & 3;
    }
}
