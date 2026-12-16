using System.Diagnostics.Contracts;

namespace System.Net.WebSockets;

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

    // One cooperative scheduler owns the socket. No yield occurs between
    // testing the operation mask and storing the returned mask.
    internal const int Reading = 1, Writing = 2;

    [Pure, NoAlloc, NoLock]
    internal static int BeginOperation(int busy, int direction)
    {
        Contract.Requires((uint)busy <= 3 && (direction == Reading || direction == Writing));
        Contract.Ensures(Contract.Result<int>() ==
            ((busy & direction) == 0 ? busy + direction : -1));
        return (busy & direction) != 0 ? -1 : busy | direction;
    }

    internal const int Sent = 1, Received = 2, Closed = 3, Aborted = 4;

    [Pure, NoAlloc, NoLock]
    internal static int AdvanceClose(int state, int signal)
    {
        Contract.Requires((uint)state <= Aborted);
        Contract.Requires(signal == Sent || signal == Received || signal == Aborted);
        Contract.Ensures(Contract.Result<int>() == (state >= Closed ? state :
            signal == Aborted ? Aborted : (state | signal)));
        if (state == Closed || state == Aborted) return state;
        return signal == Aborted ? Aborted : state | signal;
    }

    // A partial read of a final frame still belongs to the active message.
    [Pure, NoAlloc, NoLock]
    internal static int FragmentType(int active, int opcode, bool end)
    {
        Contract.Requires((uint)active <= 2 && (uint)opcode <= 2);
        Contract.Requires((active == 0) != (opcode == 0));
        Contract.Ensures(Contract.Result<int>() == (end ? 0 : active + opcode));
        return end ? 0 : opcode == 0 ? active : opcode;
    }

    internal const int PacketSize = 4096;

    // Only the first write carries the header and mask. An empty message
    // still writes that prefix once.
    [Pure, NoAlloc, NoLock]
    internal static int SendChunk(int length, int offset, int prefix)
    {
        Contract.Requires(length >= 0 && offset >= 0 && offset <= length);
        Contract.Requires(prefix >= 0 && prefix <= 14);
        Contract.Ensures(Contract.Result<int>() >= 0 && Contract.Result<int>() <= length - offset);
        Contract.Ensures(Contract.Result<int>() <= PacketSize - prefix);
        Contract.Ensures(Contract.Result<int>() == length - offset ||
            Contract.Result<int>() == PacketSize - prefix);
        int available = PacketSize - prefix;
        return length - offset < available ? length - offset : available;
    }

    internal const int ReadAhead = 256;

    // Only client-to-server frames have a four-byte mask after the length.
    [Pure, NoAlloc, NoLock]
    internal static int HeaderSize(int marker, bool masked)
    {
        Contract.Requires(marker >= 0 && marker <= 127);
        Contract.Ensures(Contract.Result<int>() ==
            (marker < 126 ? 2 : marker == 126 ? 4 : 10) + (masked ? 4 : 0));
        return (masked ? 6 : 2) + (marker == 127 ? 8 : marker == 126 ? 2 : 0);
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
