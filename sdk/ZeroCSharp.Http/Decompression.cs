using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;

namespace System.Net.Http;

// Only the handler setter instantiates the implementation. A default
// client can trim the compression streams and their Huffman tables.
internal interface IDecompression
{
    DecompressionMethods Methods { get; }
    void Advertise(StringBuilder output, HttpHeaders request, HttpHeaders content);
    IDecodedBody Open(ResponseReader reader, HttpHeaders headers, bool empty);
}

internal interface IDecodedBody
{
    bool Finished { get; }
    int Decode(Span<byte> destination, CancellationToken token);
    byte[] Buffer(int limit, CancellationToken token);
}

internal sealed class Decompression(DecompressionMethods methods) : IDecompression
{
    public DecompressionMethods Methods => methods;
    const string Accept = "Accept-Encoding", Encoding = "Content-Encoding";

    static DecompressionMethods Coding(string name) =>
        name.Equals("gzip", StringComparison.OrdinalIgnoreCase) ? DecompressionMethods.GZip :
        name.Equals("deflate", StringComparison.OrdinalIgnoreCase) ? DecompressionMethods.Deflate :
        DecompressionMethods.None;

    static void Append(StringBuilder output, ref bool started, string value)
    {
        output.Append(started ? ", " : "Accept-Encoding: ").Append(value);
        started = true;
    }

    static void Include(StringBuilder output, ref bool started, HttpHeaders headers,
        ref DecompressionMethods missing)
    {
        if (headers == null || !headers.TryGetValues(Accept, out var values)) return;
        foreach (string value in values)
        {
            Append(output, ref started, value);
            // A caller-supplied quality, including q=0, takes precedence.
            foreach (string item in value.Split(','))
            {
                int end = item.IndexOf(';');
                missing &= ~Coding((end < 0 ? item : item.Substring(0, end)).Trim(' ', '\t'));
            }
        }
    }

    public void Advertise(StringBuilder output, HttpHeaders request, HttpHeaders content)
    {
        bool started = false;
        var missing = methods;
        Include(output, ref started, request, ref missing);
        Include(output, ref started, content, ref missing);
        if ((missing & DecompressionMethods.GZip) != 0) Append(output, ref started, "gzip");
        if ((missing & DecompressionMethods.Deflate) != 0) Append(output, ref started, "deflate");
        if (started) output.Append("\r\n");
    }

    public IDecodedBody Open(ResponseReader reader, HttpHeaders headers, bool empty)
    {
        if (!headers.TryGetValues(Encoding, out var values)) return null;
        var codings = new List<string>();
        foreach (string value in values)
            foreach (string item in value.Split(','))
            {
                string name = item.Trim(' ', '\t');
                if (name.Length == 0) continue;
                if (!HttpHeaders.Token(name)) return null;
                codings.Add(name);
            }
        if (codings.Count == 0) return null;
        var outer = Coding(codings[codings.Count - 1]);
        if ((outer & methods) == 0) return null;

        headers.Remove("Content-Length");
        headers.Remove(Encoding);
        for (int i = 0; i < codings.Count - 1; i++) headers.Add(Encoding, codings[i]);
        return empty ? null : new EncodedInput(reader, outer == DecompressionMethods.GZip);
    }
}

// Feed only HTTP payload bytes to the inflater. Its byte-at-a-time reads
// share one block, which never extends into the next HTTP message.
internal sealed class EncodedInput(ResponseReader reader, bool gzip) : Stream, IDecodedBody, IBufferedInput
{
    const int BlockSize = 4096;
    readonly byte[] _block = new byte[BlockSize];
    readonly CollectionHome _home = CollectionHome.Here();
    CompressionStream _decoder;
    int _next, _end;
    int _untilYield = BlockSize;
    CancellationToken _token;

    public bool Finished { get; private set; }

    bool Available()
    {
        if (_next < _end) return true;
        // Empty DEFLATE blocks and gzip members can span many refills
        // inside a single decoder read without producing any output.
        if (_untilYield == 0)
        {
            Fiber.Yield();
            _token.ThrowIfCancellationRequested();
            _untilYield = _block.Length;
        }
        _next = 0;
        _end = 0;
        Fill();
        return _end != 0;
    }

    void Fill()
    {
        int n = reader.ReadWire(_block.AsSpan(_end, _untilYield));
        _end += n;
        _untilYield -= n;
    }

    // On the first read the block starts at zero. Keep both bytes for
    // the selected decoder, even across an HTTP chunk boundary.
    bool StartsWithZLib()
    {
        if (_end == 1) Fill();
        return _end >= 2 && InflateBits.IsZLibHeader(_block[0], _block[1]);
    }

    int IBufferedInput.ReadBufferedByte() => _next < _end ? _block[_next++] : -1;

    public override int ReadByte() => Available() ? _block[_next++] : -1;

    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        if (count == 0 || !Available()) return 0;
        int n = Math.Min(count, _end - _next);
        _block.AsSpan(_next, n).CopyTo(buffer.AsSpan(offset, n));
        _next += n;
        return n;
    }

    public int Decode(Span<byte> destination, CancellationToken token)
    {
        // A streamed read can use a different, shorter-lived token each
        // time. A failed read discards the reader and its decoder.
        _token = token;
        int n = Decode(destination);
        _token = default;
        return n;
    }

    int Decode(Span<byte> destination)
    {
        if (Finished || destination.IsEmpty) return 0;
        if (_decoder == null)
        {
            // Do not wait for the first byte during ResponseHeadersRead.
            // The first read may take place inside a shorter-lived scope.
            if (!Available()) { Finished = true; return 0; }
            bool zlib = !gzip && StartsWithZLib();
            using var home = _home.Enter();
            const CompressionMode read = CompressionMode.Decompress;
            _decoder = gzip ? new GZipStream(this, read) :
                zlib ? new ZLibStream(this, read) : new DeflateStream(this, read);
        }
        int n = _decoder.Read(destination);
        if (n == 0)
        {
            // DEFLATE can finish before the zero chunk and trailers.
            if (Available()) throw new InvalidDataException("Trailing compressed response data.");
            Finished = true;
        }
        return n;
    }

    public byte[] Buffer(int limit, CancellationToken token)
    {
        var body = new BodyBlocks();
        while (true)
        {
            int n = Decode(body.ReadSpan(limit), token);
            if (n == 0) return body.ToArray();
            if (n > limit - body.Length)
                throw new HttpRequestException("HTTP response exceeds the configured limit.");
            body.Advance(n);
            // Highly compressed input may produce many blocks without a socket wait.
            Fiber.Yield();
            token.ThrowIfCancellationRequested();
        }
    }

    public override bool CanRead => true;
    public override bool CanWrite => false;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() { }
}
