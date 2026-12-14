using System.Buffers;
using System.IO;
using System.IO.Pipelines;

namespace System.Net.Http;

// Compiled into both HTTP packages. The connection owns the reader. The
// line scratch space, metadata budget and decoder belong to one message.
internal abstract class HttpInput(PipeReader reader, int limit)
{
    readonly byte[] _line = new byte[8192];
    int _metadata = 65536;
    protected int Budget { get; private set; } = limit;
    int _pending = ChunkSize.NeedSize;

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
                if (length > _line.Length) throw Invalid();
                if (metadata) Charge(length + 2);
                data.Slice(0, length).CopyTo(_line);
                reader.AdvanceTo(scan.Position);
                var line = _line.AsSpan(0, length);
                foreach (byte c in line)
                    if ((c < 32 && c != 9) || c == 127) throw Invalid();
                return line;
            }
            if (data.Length > _line.Length + 1) throw Invalid();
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

    static bool Token(byte c) =>
        (uint)(c - '0') < 10 || (uint)((c | 32) - 'a') < 26 ||
        "!#$%&'*+-.^_`|~"u8.IndexOf(c) >= 0;

    static void Space(ReadOnlySpan<byte> line, ref int at)
    {
        while (at < line.Length && line[at] is 32 or 9) at++;
    }

    void Name(ReadOnlySpan<byte> line, ref int at)
    {
        int start = at;
        while (at < line.Length && Token(line[at])) at++;
        if (start == at) throw Invalid();
    }

    // Ignore extensions only after checking token and quoted-string syntax.
    void Extensions(ReadOnlySpan<byte> line, int at)
    {
        Charge(line.Length - at);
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
            n = ChunkSize.AppendChunkDigit(n, digit, Budget);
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

    internal int ReadChunk(Span<byte> destination)
    {
        if (destination.IsEmpty || Finished) return 0;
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
                return 0;
            }
            Budget = ChunkSize.Reserve(Budget, size);
            if (Budget < 0) throw TooLarge();
            _pending = size;
        }
        int count = Data(destination.Slice(0, Math.Min(_pending, destination.Length)));
        _pending = ChunkSize.AfterRead(_pending, count);
        return count;
    }
}
