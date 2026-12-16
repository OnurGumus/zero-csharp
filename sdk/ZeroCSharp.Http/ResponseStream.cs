using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Http;

// The reader and the socket buffers belong to the connection. Detach them
// together before returning it to the pool or releasing its arena.
internal sealed class ResponseStream(SocketsHttpHandler handler, HttpConnection connection,
    ResponseReader reader) : Stream
{
    bool _busy, _disposed;
    static readonly Action<object> s_abort = static state => ((HttpConnection)state).Abort();

    public override bool CanRead => !_disposed;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    void Release(bool clean)
    {
        var current = connection;
        connection = null;
        bool reuse = clean && reader.CanReuse;
        reader = null;
        handler.Release(current, reuse);
    }

    protected override void Dispose(bool disposing)
    {
        if (_disposed) return;
        _disposed = true;
        if (connection == null) return;
        // A suspended read still needs its arena when the socket wakes it.
        if (_busy) connection.Abort();
        else Release(false);
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        return Read(buffer.AsSpan(offset, count));
    }

    bool Begin(int length)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ResponseStream));
        if (_busy) throw new InvalidOperationException("A response read is already pending.");
        if (length == 0 || connection == null) return false;
        return _busy = true;
    }

    public override int Read(Span<byte> buffer) => Begin(buffer.Length) ? Receive(buffer, default) : 0;

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<int>(cancellationToken);
        if (!Begin(buffer.Length)) return new ValueTask<int>(0);
        // Task.Run starts a fresh fiber. Keep transient read allocations
        // in the caller's scope, which must stay alive until completion.
        var home = CollectionHome.Here();
        return new ValueTask<int>(Task.Run(() =>
        {
            using var scope = home.Enter();
            return Receive(buffer.Span, cancellationToken);
        }));
    }

    ref struct ReadState(ResponseReader parser, Span<byte> destination)
    {
        internal ResponseReader Parser = parser;
        internal Span<byte> Destination = destination;
        internal int Count;
    }

    static readonly CatchAction<ReadState> s_read =
        static (ref ReadState state) => state.Count = state.Parser.ReadBody(state.Destination);

    int Receive(Span<byte> buffer, CancellationToken token)
    {
        var cancel = token.Register(s_abort, connection);
        var state = new ReadState(reader, buffer);
        var error = Catch.Run(ref state, s_read);
        cancel.Dispose();
        _busy = false;
        if (error != null || !connection.Healthy || _disposed || token.IsCancellationRequested)
        {
            // A TLS exception may be in the arena that Release destroys.
            string message = error == null ? "HTTP read failed." : new string(error.Message.AsSpan());
            Release(false);
            token.ThrowIfCancellationRequested();
            if (_disposed) throw new ObjectDisposedException(nameof(ResponseStream));
            throw new IOException(message);
        }
        if (reader.Complete) Release(true);
        return state.Count;
    }
}

// Buffered-only programs never instantiate this type and can trim the
// entire response stream implementation, including its async read path.
internal abstract class StreamLease : HttpContent
{
    internal abstract void Attach(HttpConnection connection, ResponseReader reader);
}

// Explicitly asking for a string or byte array still enforces the client's
// buffering limit. Only the stream can read an unbounded response.
internal sealed class StreamingContent(SocketsHttpHandler handler, int limit) : StreamLease
{
    readonly CollectionHome _home = CollectionHome.Here();
    ResponseStream _stream;
    byte[] _buffer;
    bool _opened, _disposed;

    internal override void Attach(HttpConnection connection, ResponseReader reader) =>
        _stream = new ResponseStream(handler, connection, reader);

    internal override byte[] Bytes
    {
        get
        {
            if (_disposed) throw new ObjectDisposedException(nameof(HttpContent));
            if (_buffer != null) return _buffer;
            if (_opened) throw new InvalidOperationException("The response stream has already been opened.");
            _opened = true;
            using var home = _home.Enter();
            using var body = new MemoryStream();
            Span<byte> block = stackalloc byte[4096];
            int n;
            while ((n = _stream.Read(block)) != 0)
            {
                if (n > limit - body.Length)
                {
                    _stream.Dispose();
                    throw new HttpRequestException("HTTP response exceeds the configured limit.");
                }
                body.Write(block.Slice(0, n));
            }
            return _buffer = body.ToArray();
        }
    }

    public override Stream ReadAsStream()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(HttpContent));
        if (_buffer != null) return base.ReadAsStream();
        _opened = true;
        return _stream;
    }

    public override Task<string> ReadAsStringAsync() => Task.Run(ReadAsString);
    public override Task<byte[]> ReadAsByteArrayAsync() => Task.Run(ReadAsByteArray);
    public override void Dispose()
    {
        _disposed = true;
        _stream.Dispose();
    }
}
