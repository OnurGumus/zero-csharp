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

    internal byte[] BufferBody(int limit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Begin(limit)) return Array.Empty<byte>();
        var state = new ReadState(connection, reader, default, token) { Budget = limit };
        RunRead(ref state);
        return state.Bytes;
    }

    struct StartState(Func<int> read)
    {
        internal Func<int> Read = read;
        internal Task<int> Task;
    }

    static readonly CatchAction<StartState> s_start =
        static (ref StartState state) => state.Task = HttpClient.RunInCallerScope(state.Read);

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<int>(cancellationToken);
        var start = new StartState(() => Receive(buffer.Span, cancellationToken));
        if (!Begin(buffer.Length)) return new ValueTask<int>(0);
        var error = Catch.Run(ref start, s_start);
        if (error != null)
        {
            _busy = false;
            Release(false);
            throw error;
        }
        return new ValueTask<int>(start.Task);
    }

    ref struct ReadState(HttpConnection connection, ResponseReader parser, Span<byte> destination,
        CancellationToken token)
    {
        internal HttpConnection Connection = connection;
        internal ResponseReader Parser = parser;
        internal Span<byte> Destination = destination;
        internal CancellationToken Token = token;
        internal CancellationTokenRegistration Cancel;
        internal byte[] Bytes;
        internal int Budget;
        internal int Count;
    }

    // Registration can itself exhaust the caller's arena. Protect setup
    // and attach once for the entire operation, even for one-byte chunks.
    static readonly CatchAction<ReadState> s_read = static (ref ReadState state) =>
    {
        state.Cancel = state.Connection.AbortOnCancel(state.Token);
        // Buffer limits are always positive. Zero requests one stream read.
        if (state.Budget == 0)
        {
            state.Count = state.Parser.ReadBody(state.Destination, state.Token);
            return;
        }
        int limit = state.Budget;
        var body = new BodyBlocks();
        while (!state.Parser.Complete)
        {
            int n = state.Parser.ReadBody(body.ReadSpan(limit), state.Token);
            if (n == 0) break;
            state.Budget = ChunkSize.Reserve(state.Budget, n);
            if (state.Budget < 0) return;
            body.Advance(n);
            // Forwarding a compressed response may expand many blocks
            // without waiting for another socket read.
            if (state.Token.CanBeCanceled && !state.Parser.Complete)
            {
                Fiber.Yield();
                state.Token.ThrowIfCancellationRequested();
            }
        }
        state.Bytes = body.ToArray();
    };

    int Receive(Span<byte> buffer, CancellationToken token)
    {
        var state = new ReadState(connection, reader, buffer, token);
        RunRead(ref state);
        return state.Count;
    }

    void RunRead(ref ReadState state)
    {
        var token = state.Token;
        var error = Catch.Run(ref state, s_read);
        // Detach before either closing the connection or lending it again.
        state.Cancel.Dispose();
        _busy = false;
        if (error is OutOfMemoryException)
        {
            // Zero uses a preallocated exception. Don't allocate a message
            // in the exhausted arena before releasing the connection.
            Release(false);
            throw error;
        }
        if (error != null || !connection.Healthy || _disposed || token.IsCancellationRequested)
        {
            // A TLS exception may be in the arena that Release destroys.
            string message = error == null ? "HTTP read failed." : new string(error.Message.AsSpan());
            Release(false);
            token.ThrowIfCancellationRequested();
            if (_disposed) throw new ObjectDisposedException(nameof(ResponseStream));
            throw new IOException(message);
        }
        // The last read may both drain a fixed-length response and
        // exceed the buffer limit. Keep that clean socket reusable.
        if (reader.Complete) Release(true);
        if (state.Budget < 0)
        {
            Dispose();
            throw new HttpRequestException("HTTP response exceeds the configured limit.");
        }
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

    internal override byte[] Bytes => RequestBytes(default);

    internal override byte[] RequestBytes(CancellationToken token)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(HttpContent));
        if (_buffer != null) return _buffer;
        if (_opened) throw new InvalidOperationException("The response stream has already been opened.");
        _opened = true;
        using var home = _home.Enter();
        return _buffer = _stream.BufferBody(limit, token);
    }

    public override Stream ReadAsStream()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(HttpContent));
        if (_buffer != null) return base.ReadAsStream();
        _opened = true;
        return _stream;
    }

    public override Task<string> ReadAsStringAsync() => HttpClient.RunInCallerScope(ReadAsString);
    public override Task<byte[]> ReadAsByteArrayAsync() => HttpClient.RunInCallerScope(ReadAsByteArray);
    public override void Dispose()
    {
        _disposed = true;
        _stream.Dispose();
    }
}
