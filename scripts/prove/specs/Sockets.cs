using System.Net.Http;
using System.Net.Sockets;

static class SocketSpecs
{
    // Induction step at each sendto, including the first call (sent = 0)
    // and a retry after WouldBlock. The only successful exit is at length.
    [Prove, NoAlloc]
    static bool SocketSend(int length, int sent, int count)
    {
        Prove.Assume(length >= 0 && sent >= 0 && sent <= length);
        Prove.Assume(count >= -1 && count <= length - sent);
        int next = SocketProgress.Sent(sent, count);
        if (next < sent || next > length) return false;
        if (count < 0) return next == sent;
        if (SocketProgress.Stalled(length, count)) return count == 0 && length > 0;
        return next == (long)sent + count && (next == length || next > sent);
    }

    [ProveFails("returns false")]
    static bool RetryZeroSend(int length)
    {
        Prove.Assume(length > 0);
        return SocketProgress.Sent(0, 0) > 0;
    }

    [Prove, NoAlloc]
    static bool SocketReceive(int length, int count)
    {
        Prove.Assume(length >= 0 && count >= -1 && count <= length);
        int received = SocketProgress.Received(count);
        return received >= 0 && received <= length && (count < 0 ? received == 0 : received == count);
    }

    [ProveFails("returns false")]
    static bool ReceiveNegative(int count)
    {
        Prove.Assume(count >= -1);
        int received = count; // incorrectly expose the raw syscall result
        return received >= 0;
    }

    // Arbitrary prior failure, including none. Both Write and WriteAsync
    // gate on CanWrite and use the same transition on completion.
    [Prove, NoAlloc]
    static bool SocketWrite(int previous, int error, int sent, int length)
    {
        Prove.Assume(0 <= sent && sent <= length);
        var before = (SocketError)previous;
        if (!SocketProgress.CanWrite(before)) return previous != 0;
        if (previous != 0) return false;
        var result = SocketProgress.Result((SocketError)error, sent, length);
        var after = SocketProgress.AfterWrite(before, result, sent, length);
        if ((result == SocketError.Success) != (sent == length && error == 0)) return false;
        if (sent == 0 || sent == length) return after == before;
        return after == result && !SocketProgress.CanWrite(after) &&
            SocketProgress.AfterWrite(after, SocketError.Success, 0, 0) == after;
    }

    [ProveFails("returns false")]
    static bool ForgetCutoff(int error)
    {
        Prove.Assume(error != 0);
        var failure = SocketProgress.AfterWrite(0, (SocketError)error, 1, 2);
        return SocketProgress.AfterWrite(failure, 0, 0, 0) == 0;
    }

    // ReportError replaces only a recoverable result, and Usable clears
    // only such a result before allowing another operation.
    [Prove, NoAlloc]
    static bool SocketErrorOrder(int previous, bool open)
    {
        var error = (SocketError)previous;
        bool mayReplace = SocketProgress.CanContinue(error, open);
        if (error == SocketError.Success || error == SocketError.TimedOut) return mayReplace;
        if (error == SocketError.OperationAborted) return mayReplace == open;
        return !mayReplace;
    }

    [ProveFails("returns false")]
    static bool LoseWriteReset()
    {
        var error = SocketError.TimedOut;
        if (error == SocketError.Success) error = SocketError.ConnectionReset;
        return !SocketProgress.CanContinue(error, true);
    }

    // One size digit, CRLF, one or two data bytes, CRLF, 0 CRLF CRLF.
    // Split is the end offset of the first buffer. Model HttpInput.Line's
    // retained prefix, then Payload's one or two reads. The result packs
    // the decoded size and bytes, or -1 for rejection. No extensions.
    static bool Line(int start, int length, int split, bool broken)
    {
        int buffered = split - start;
        if (buffered <= 0 || buffered >= length + 2) return true;
        int resume = broken ? buffered : ChunkSize.ResumeScan(buffered);
        return resume <= length;
    }

    static int Decode(byte digit, byte a, byte b, int budget, int split, bool framing, bool broken)
    {
        if (!Line(0, 1, split, broken)) return -1;
        int d = ChunkSize.Digit(digit);
        if (d < 0) return -1;
        int size = ChunkSize.AppendChunkDigit(0, d, budget);
        if (size < 1 || size > 2) return -1;
        int left = ChunkSize.Reserve(budget, size);
        if (left < 0) return -1;
        int available = split <= 3 ? size : split - 3;
        int first = ChunkSize.ReadSize(size, available);
        int pending = ChunkSize.AfterRead(size, first);
        int body = first == 2 ? a * 256 + b : a;
        if (pending > 0)
        {
            body = body * 256 + b;
            pending = ChunkSize.AfterRead(pending, 1);
        }
        int end = 3 + size;
        if (pending != ChunkSize.NeedSeparator || !framing ||
            !Line(end, 0, split, broken) || !Line(end + 2, 1, split, broken) ||
            !Line(end + 5, 0, split, broken)) return -1;
        return size * 65536 + body;
    }

    [Prove]
    static bool ChunkSplit(byte digit, byte a, byte b, int budget, int split, bool framing)
    {
        Prove.Assume(budget >= 0 && split >= 0 && split <= 12);
        int whole = Decode(digit, a, b, budget, 12, framing, false);
        int parts = Decode(digit, a, b, budget, split, framing, false);
        int expected = !framing ? -1 : digit == '1' && budget >= 1 ? 65536 + a :
            digit == '2' && budget >= 2 ? 131072 + 256 * a + b : -1;
        return whole == expected && parts == whole;
    }

    [ProveFails("returns false")]
    static bool SkipSplitCR(int split)
    {
        Prove.Assume(split >= 0 && split <= 12);
        return Decode(50, 1, 2, 2, split, true, true) == Decode(50, 1, 2, 2, 12, true, false);
    }
}
