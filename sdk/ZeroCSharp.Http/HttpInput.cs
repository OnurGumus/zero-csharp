using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;

namespace System.Net.Http;

// One connection lends its reader and line buffer to one message at a
// time. Only the decoder and its budgets reset between messages.
internal abstract class HttpInput(PipeReader reader, int limit, byte[] lineBuffer)
{
    internal const int MaxLine = 8192;
    int _metadata = 65536;
    protected int Budget { get; private set; } = limit;
    int _pending = ChunkSize.NeedSize;

    // A streamed response budgets each chunk independently. Request bodies
    // and buffered responses still charge the sum of the decoded sizes.
    protected bool Streaming { get; set; }
    // Compressed bodies are charged after inflation. Keep the metadata
    // budget for chunk extensions on buffered responses.
    protected bool Decoding { get; set; }
    internal bool Finished => _pending == ChunkSize.Done;
    protected abstract Exception Invalid();
    protected abstract Exception Incomplete();
    protected abstract Exception TooLarge();

    // Copy only the line, so no slice survives AdvanceTo. A delimiter may
    // straddle two segments. Only its first byte needs to be revisited.
    protected ReadOnlySpan<byte> Line(bool metadata = true)
    {
        int scanned = 0;
        while (true)
        {
            var read = reader.ReadAsync().Result;
            var data = read.Buffer;
            var scan = new SequenceReader<byte>(data);
            scan.Advance(scanned);
            if (scan.TryReadTo(out ReadOnlySequence<byte> _, "\r\n"u8))
            {
                int length = checked((int)scan.Consumed) - 2;
                if (length > lineBuffer.Length) throw Invalid();
                if (metadata) Charge(length + 2);
                data.Slice(0, length).CopyTo(lineBuffer);
                reader.AdvanceTo(scan.Position);
                var line = lineBuffer.AsSpan(0, length);
                foreach (byte c in line)
                    if ((c < 32 && c != 9) || c == 127) throw Invalid();
                return line;
            }
            if (data.Length > lineBuffer.Length + 1) throw Invalid();
            if (read.IsCompleted) throw Incomplete();
            scanned = Math.Max(0, (int)data.Length - 1);
            reader.AdvanceTo(data.Start, data.End);
        }
    }

    void Charge(int count)
    {
        _metadata -= count;
        if (_metadata < 0) throw Invalid();
    }

    static void Space(ReadOnlySpan<byte> line, ref int at)
    {
        while (at < line.Length && line[at] is 32 or 9) at++;
    }

    void Name(ReadOnlySpan<byte> line, ref int at)
    {
        int start = at;
        while (at < line.Length && HttpToken.Allowed(line[at])) at++;
        if (start == at) throw Invalid();
    }

    // Ignore extensions only after checking token and quoted-string syntax.
    void Extensions(ReadOnlySpan<byte> line, int at)
    {
        // Line() bounds each extension line even on an unending stream.
        if (!Streaming) Charge(line.Length - at);
        while (at < line.Length)
        {
            Space(line, ref at);
            if (at == line.Length || line[at++] != ';') throw Invalid();
            Space(line, ref at);
            Name(line, ref at);
            int end = at;
            Space(line, ref at);
            if (at == line.Length || line[at] != '=') { at = end; continue; }
            at++;
            Space(line, ref at);
            if (at == line.Length) throw Invalid();
            if (line[at] != '"') { Name(line, ref at); continue; }
            at++;
            while (at < line.Length && line[at] != '"')
            {
                if (line[at] == '\\') at++;
                at++;
            }
            if (at >= line.Length) throw Invalid();
            at++;
        }
    }

    int Size()
    {
        var line = Line(false);
        int at = 0, n = 0;
        while (at < line.Length)
        {
            int c = line[at];
            int digit = c >= '0' && c <= '9' ? c - '0' :
                (c | 32) >= 'a' && (c | 32) <= 'f' ? (c | 32) - 'a' + 10 : -1;
            if (digit < 0) break;
            n = ChunkSize.AppendChunkDigit(n, digit, Streaming || Decoding ? int.MaxValue : Budget);
            if (n < 0) throw TooLarge();
            at++;
        }
        if (at == 0) throw Invalid();
        Extensions(line, at);
        return n;
    }

    // Trailers never become request or response headers. Consume the empty
    // line before allowing the connection to carry another message.
    void Trailers()
    {
        while (true)
        {
            var line = Line();
            if (line.IsEmpty) return;
            int at = 0;
            Name(line, ref at);
            if (at == line.Length || line[at] != ':') throw Invalid();
        }
    }

    protected int Data(Span<byte> destination, bool allowEof = false)
    {
        var read = reader.ReadAsync().Result;
        var data = read.Buffer;
        int count = (int)Math.Min(data.Length, destination.Length);
        var block = data.Slice(0, count);
        block.CopyTo(destination);
        reader.AdvanceTo(block.End);
        if (count == 0 && !allowEof) throw Incomplete();
        return count;
    }

    // Check framing before requesting storage. A full block can be followed
    // by the terminal chunk and trailers without another allocation.
    bool HasChunk()
    {
        if (Finished) return false;
        if (_pending == ChunkSize.NeedSeparator)
        {
            if (!Line(false).IsEmpty) throw Invalid();
            _pending = ChunkSize.NeedSize;
        }
        if (_pending == ChunkSize.NeedSize)
        {
            int size = Size();
            if (size == 0)
            {
                Trailers();
                _pending = ChunkSize.Done;
                return false;
            }
            if (!Streaming && !Decoding) Budget = ChunkSize.Reserve(Budget, size);
            if (Budget < 0) throw TooLarge();
            _pending = size;
        }
        return true;
    }

    internal int ReadChunk(Span<byte> destination) =>
        !destination.IsEmpty && HasChunk() ? Payload(destination) : 0;

    int Payload(Span<byte> destination)
    {
        int count = Data(destination.Slice(0, Math.Min(_pending, destination.Length)));
        _pending = ChunkSize.AfterRead(_pending, count);
        return count;
    }

    // Decode straight into body blocks. Never resize or recopy prior blocks
    // while reading, and never retain a slice of connection-owned storage.
    internal byte[] ReadChunks()
    {
        var body = new BodyBlocks();
        while (HasChunk())
            body.Advance(Payload(body.ChunkSpan(_pending, Budget)));
        return body.ToArray();
    }
}

// Fill each block across short reads. Only the final, exact-sized array
// needs to hold the entire body, even beyond 1 GiB in a non-collecting heap.
internal struct BodyBlocks
{
    List<byte[]> _full;
    byte[] _block;
    int _used;
    internal int Length { get; private set; }

    void StartBlock(int size)
    {
        if (_block != null) (_full ??= new List<byte[]>()).Add(_block);
        _block = new byte[size];
        _used = 0;
    }

    // Chunk framing has already reserved the pending bytes.
    internal Span<byte> ChunkSpan(int pending, int budget)
    {
        if (_block == null || _used == _block.Length)
            StartBlock(ChunkSize.BlockCapacity(pending, budget, _used));
        return _block.AsSpan(_used);
    }

    // For an unknown length, leave room for one over-limit byte. The
    // caller must reject it before advancing the cumulative length.
    internal Span<byte> ReadSpan(int limit)
    {
        if (_block == null || _used == _block.Length)
            StartBlock(DecompressionBounds.DecodeSize(limit - Length, 4096));
        return _block.AsSpan(_used);
    }

    internal void Advance(int count)
    {
        _used += count;
        Length += count;
    }

    internal byte[] ToArray()
    {
        if (Length == 0) return Array.Empty<byte>();
        if (_full == null && _used == _block.Length) return _block;
        var bytes = new byte[Length];
        int offset = 0;
        if (_full != null)
            foreach (var part in _full)
            {
                part.AsSpan().CopyTo(bytes.AsSpan(offset));
                offset += part.Length;
            }
        _block.AsSpan(0, _used).CopyTo(bytes.AsSpan(offset));
        return bytes;
    }
}
