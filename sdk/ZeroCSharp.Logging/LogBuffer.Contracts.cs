using System;
using System.Diagnostics.Contracts;

namespace Zero.Logging;

internal static class LogBuffer
{
    // Reserve the closing brace and LF on every append. -1 is sticky so
    // an oversized field discards the whole record, even after more fields.
    [Pure, NoAlloc, NoLock]
    internal static int Advance(int used, int count, int capacity)
    {
        Contract.Requires(capacity >= 0);
        Contract.Ensures(Contract.Result<int>() ==
            (used >= 0 && count >= 0 && (long)used + count + 2 <= capacity
                ? used + count : -1));

        return used >= 0 && used <= capacity - 2 &&
            count >= 0 && count <= capacity - 2 - used
            ? used + count : -1;
    }

    [NoAlloc, NoLock]
    internal static void Escape(Span<byte> output, char c)
    {
        output[0] = (byte)'\\';
        output[1] = (byte)'u';
        output[2] = Hex(c >> 12);
        output[3] = Hex((c >> 8) & 15);
        output[4] = Hex((c >> 4) & 15);
        output[5] = Hex(c & 15);
    }

    static byte Hex(int n) => (byte)(n < 10 ? '0' + n : 'A' + n - 10);
}
