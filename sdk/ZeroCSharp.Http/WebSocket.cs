using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.IO.Pipelines;
using static System.Net.WebSockets.WebSocketFrame;

namespace System.Net.WebSockets;

public enum WebSocketMessageType { Text, Binary, Close }
public enum WebSocketState { None, Connecting, Open, CloseSent, CloseReceived, Closed, Aborted }
public enum WebSocketCloseStatus
{
    NormalClosure = 1000, EndpointUnavailable = 1001, ProtocolError = 1002,
    InvalidMessageType = 1003, Empty = 1005, InvalidPayloadData = 1007,
    PolicyViolation = 1008, MessageTooBig = 1009, MandatoryExtension = 1010,
    InternalServerError = 1011
}

public readonly struct ValueWebSocketReceiveResult(int count, WebSocketMessageType type, bool endOfMessage)
{
    public int Count { get; } = count;
    public WebSocketMessageType MessageType { get; } = type;
    public bool EndOfMessage { get; } = endOfMessage;
}

// The server supplies its per-frame deadline and owns upgrade shutdown.
// Plain HTTP programs need no reference to the concrete WebSocket type.
internal interface IWebSocketDeadline
{
    void BeginRequest();
    int Remaining();
    void Disconnected();
}

internal interface IWebSocketUpgrade : IDisposable
{
    void Stop();
}

/// <summary>One send and one receive may be pending together. All operations
/// belong to the same cooperative scheduler.</summary>
public class WebSocket : IWebSocketUpgrade, IHasCollectionHome
{
    internal CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

    const int Text = 1, Binary = 2, Close = 8, Ping = 9, Pong = 10;
    internal NetworkStream Network;
    internal Stream Wire;
    PipeReader _prefetched;
    IWebSocketDeadline _deadline;
    internal WebSocketState Initial;
    readonly bool _client;
    // Enough for a complete masked control frame. Large data payloads
    // can go straight from the socket into the caller's buffer.
    readonly byte[] _input = new byte[ReadAhead];
    readonly byte[] _mask = new byte[4], _header;
    readonly SemaphoreSlim _output = new(1, 1);
    readonly Channel<Memory<byte>> _buffers = Channel.CreateBounded<Memory<byte>>(1);
    readonly Channel<ValueWebSocketReceiveResult> _results = Channel.CreateBounded<ValueWebSocketReceiveResult>(1);
    static readonly Action<object> s_abort = static o => ((WebSocket)o).Abort();
    CancellationToken _readToken;
    CancellationTokenRegistration _cancelRead;
    CancellationTokenSource _stop;
    Task _reader, _sending, _closing, _heartbeat;
    PeriodicTimer _timer;
    int _phase, _incoming, _outgoing, _busy, _close;
    int _pingId;
    long _remaining;
    bool _final, _disposed, _awaitingPong;
    Utf8State _received, _sent;

    internal WebSocket(bool client = false)
    {
        _client = client;
        _header = new byte[HeaderSize(127, client)];
    }

    internal void Start(NetworkStream network, Stream wire, PipeReader prefetched,
        IWebSocketDeadline deadline, int keepAliveMilliseconds)
    {
        Network = network;
        Wire = wire;
        _prefetched = prefetched;
        _deadline = deadline;
        Initial = WebSocketState.Open;
        _reader = ReadLoop();
        if (keepAliveMilliseconds > 0)
        {
            _timer = new PeriodicTimer(TimeSpan.FromMilliseconds(keepAliveMilliseconds));
            _heartbeat = Heartbeat();
        }
    }

    public WebSocketState State => _close switch
    {
        Sent => WebSocketState.CloseSent,
        Received => WebSocketState.CloseReceived,
        Closed => WebSocketState.Closed,
        Aborted => WebSocketState.Aborted,
        _ => Initial
    };
    /// <summary>The agreed subprotocol, or null if none was selected.</summary>
    public string SubProtocol { get; internal set; }
    public WebSocketCloseStatus? CloseStatus { get; private set; }
    public string CloseStatusDescription { get; private set; }

    void Enter(int operation)
    {
        int next = BeginOperation(_busy, operation);
        if (next < 0) throw new InvalidOperationException("A WebSocket operation of this kind is already pending.");
        _busy = next;
    }

    public virtual void Abort()
    {
        if (_close == Aborted) return;
        _close = AdvanceClose(_close, Aborted);
        _timer?.Dispose();
        _buffers.Writer.TryComplete();
        Network?.Socket.Close();
        if (!_disposed) _deadline?.Disconnected();
    }

    void IWebSocketUpgrade.Stop()
    {
        if (_disposed || _stop != null || _close >= Closed) return;
        using var home = _home.Enter();
        _stop = new CancellationTokenSource(1000);
        _stop.Token.Register(s_abort, this);
        if (_close == 0) CloseOutputAsync(WebSocketCloseStatus.EndpointUnavailable, null);
    }

    internal static void Join(Task task)
    {
        if (task != null) task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
    }

    public virtual void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stop?.Dispose();
        Abort();
        Join(_reader);
        Join(_heartbeat);
        Join(_sending);
        Join(_closing);
    }

    async Task Heartbeat()
    {
        var interval = _timer.Period;
        var nonce = new byte[4];
        while (await _timer.WaitForNextTickAsync())
        {
            if (_close != 0) return;
            if (_awaitingPong) { Abort(); return; }
            BinaryPrimitives.WriteInt32BigEndian(nonce, ++_pingId);
            await WriteFrame(Ping, nonce, true, default);
            // Discard ticks missed behind a blocked writer. The peer gets
            // a full interval from transmission, even after a long wait.
            if (_close != 0) return;
            _timer.Period = interval;
        }
    }

    // All writers, including control replies, share one frame boundary.
    // NetworkStream reports errors through Error. TLS and the random
    // generator can throw. Observe either failure before releasing the
    // gate because a throw skips finally blocks in zero mode.
    async Task WriteFrame(int opcode, ReadOnlyMemory<byte> data, bool final, CancellationToken token)
    {
        // A queued close can be stuck behind a write with no timeout.
        // Abort wakes that write. Still take the gate to finish cleanup in
        // order, then let NetworkStream handle cancellation during I/O.
        bool tls = Wire != Network;
        var cancel = tls || _output.CurrentCount == 0 ? token.Register(s_abort, this) : default;
        await _output.WaitAsync();
        if (!tls) cancel.Dispose();
        bool failed = _close == Aborted || token.IsCancellationRequested;
        if (!failed)
        {
            _header[0] = (byte)(opcode | (final ? 128 : 0));
            int size = 2;
            if (data.Length <= 125) _header[1] = (byte)data.Length;
            else if (data.Length <= 65535)
            {
                _header[1] = 126;
                BinaryPrimitives.WriteUInt16BigEndian(_header.AsSpan(2), (ushort)data.Length);
                size = 4;
            }
            else
            {
                _header[1] = 127;
                BinaryPrimitives.WriteUInt64BigEndian(_header.AsSpan(2), (ulong)data.Length);
                size = 10;
            }
            // A prompt reply may arrive before the write continuation runs.
            if (opcode == Ping) _awaitingPong = true;
            var send = WritePacket(_header, size, data, token);
            await send.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            failed = !send.IsCompletedSuccessfully || Network.Error != SocketError.Success;
        }
        // TLS only checks its token before the synchronous write.
        if (tls) cancel.Dispose();
        if (opcode < Close)
        {
            _sending = null;
            _busy &= ~Writing;
        }
        if (failed) Abort();
        _output.Release();
        if (failed)
        {
            token.ThrowIfCancellationRequested();
            throw new IOException("WebSocket write failed.");
        }
    }

    // Only client programs link the masking writer and random generator.
    internal virtual async Task WritePacket(byte[] header, int size, ReadOnlyMemory<byte> data,
        CancellationToken token)
    {
        await Network.WriteAsync(header.AsMemory(0, size), token);
        if (Network.Error == SocketError.Success && !data.IsEmpty)
            await Network.WriteAsync(data, token);
    }

    public ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType,
        bool endOfMessage, CancellationToken cancellationToken = default)
    {
        if (State != WebSocketState.Open) throw new InvalidOperationException("Socket is not open.");
        if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled(cancellationToken);
        int opcode = messageType switch
        {
            WebSocketMessageType.Text => Text,
            WebSocketMessageType.Binary => Binary,
            _ => throw new ArgumentOutOfRangeException(nameof(messageType))
        };
        if (_outgoing != 0 && opcode != _outgoing)
            throw new InvalidOperationException("Cannot change type during a message.");
        var next = _sent;
        if (opcode == Text && !next.Valid(buffer.Span, endOfMessage))
            throw new ArgumentException("Invalid UTF-8.");
        Enter(Writing);
        int wire = _outgoing == 0 ? opcode : 0;
        _outgoing = FragmentType(_outgoing, wire, endOfMessage);
        _sent = next;
        // The caller keeps the message scope alive until the send ends.
        // Allocate suspended writes there and borrow the task for Dispose
        // only while pending. A synchronous write already ran its cleanup.
        var send = WriteFrame(wire, buffer, endOfMessage, cancellationToken);
        if (!send.IsCompleted) _sending = send;
        return new ValueTask(send);
    }

    static bool ValidStatus(int code) => code is >= 1000 and <= 1003 or >= 1007 and <= 1014
        or >= 3000 and <= 4999;

    public Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string statusDescription,
        CancellationToken cancellationToken = default)
    {
        if (State != WebSocketState.Open && State != WebSocketState.CloseReceived)
            throw new InvalidOperationException("Socket is not open.");
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled(cancellationToken);
        byte[] data = new byte[125];
        int size = 0;
        if (closeStatus != WebSocketCloseStatus.Empty)
        {
            if (!ValidStatus((int)closeStatus)) throw new ArgumentOutOfRangeException(nameof(closeStatus));
            BinaryPrimitives.WriteUInt16BigEndian(data, (ushort)closeStatus);
            size = 2;
        }
        if (!string.IsNullOrEmpty(statusDescription))
        {
            if (size == 0 || !Encoding.UTF8.TryGetBytes(statusDescription.AsSpan(), data.AsSpan(2), out int n))
                throw new ArgumentException("Invalid close reason.");
            size += n;
        }
        using var home = _home.Enter();
        _close = AdvanceClose(_close, Sent);
        _timer?.Dispose();
        return _closing = WriteFrame(Close, data.AsMemory(0, size), true, cancellationToken);
    }

    public async Task CloseAsync(WebSocketCloseStatus closeStatus, string statusDescription,
        CancellationToken cancellationToken = default)
    {
        if ((_busy & Reading) != 0)
            throw new InvalidOperationException("Use CloseOutputAsync while a receive is pending.");
        if (_close == 0 || _close == Received)
            await CloseOutputAsync(closeStatus, statusDescription, cancellationToken);
        if (_close == Sent)
        {
            byte[] discard = new byte[1024];
            while (_close == Sent) await ReceiveAsync(discard, cancellationToken);
        }
    }

    void Fail(WebSocketCloseStatus code = WebSocketCloseStatus.ProtocolError)
    {
        if (_close == 0) CloseOutputAsync(code, null).Wait();
        Abort();
        throw new IOException("Invalid WebSocket frame.");
    }

    public ValueTask<ValueWebSocketReceiveResult> ReceiveAsync(Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        if (State != WebSocketState.Open && State != WebSocketState.CloseSent) throw new InvalidOperationException("Socket is closed.");
        if (buffer.Length == 0) throw new ArgumentException("Expected a nonempty receive buffer.");
        if (cancellationToken.IsCancellationRequested)
            return ValueTask.FromCanceled<ValueWebSocketReceiveResult>(cancellationToken);
        Enter(Reading);
        // Unregister only after the reader has stopped using the buffer.
        // Publishing cancellation earlier would let the caller reuse it.
        _readToken = cancellationToken;
        _cancelRead = cancellationToken.Register(s_abort, this);
        _buffers.Writer.TryWrite(buffer);
        return _results.Reader.ReadAsync();
    }

    // One long-lived read loop per connection. Both channel waits and the
    // socket's receive operation are reusable, even on a long idle wait.
    async Task ReadLoop()
    {
        var reader = ReadFrames();
        await reader.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (reader.IsCompletedSuccessfully) return;
        var error = _readToken.IsCancellationRequested ? new OperationCanceledException() : reader.Exception;
        FinishRead();
        Abort();
        _results.Writer.TryComplete(error);
    }

    void FinishRead()
    {
        _readToken = default;
        _cancelRead.Dispose();
        _cancelRead = default;
        _busy &= ~Reading;
    }

    // The HTTP parser may have read past the upgrade. Drain those bytes
    // first. After that, wait on the socket without parking a reader fiber.
    ValueTask<int> Read(Memory<byte> target)
    {
        var input = _prefetched;
        if (input != null && input.TryRead(out var read))
        {
            var bytes = read.Buffer;
            int n = PayloadSlice(bytes.Length, target.Length);
            bytes.Slice(0, n).CopyTo(target.Span);
            input.AdvanceTo(bytes.GetPosition(n));
            return new ValueTask<int>(n);
        }
        // After the upgrade only this reader consumes the transport.
        _prefetched = null;
        if (_deadline != null)
        {
            int remaining = _deadline.Remaining();
            if (remaining == 0) throw new IOException("WebSocket frame timed out.");
            Network.ReadTimeout = remaining;
        }
        return Wire.ReadAsync(target);
    }

    void CheckRead(int count)
    {
        if (count == 0 || _close == Aborted) throw new EndOfStreamException();
        if (_deadline != null && _deadline.Remaining() == 0) throw new IOException("WebSocket frame timed out.");
    }

    async Task ReadFrames()
    {
        int start = 0, end = 0;
        while (await _buffers.Reader.WaitToReadAsync())
        {
            if (!_buffers.Reader.TryRead(out var buffer)) continue;
            if (_close == Aborted) throw new EndOfStreamException();
            while (_remaining == 0)
            {
                _deadline?.BeginRequest();
                int opcode, size;
                while (!TryHeader(_input.AsSpan(start, end - start), out opcode, out size))
                {
                    // Preserve only a partial header or control frame.
                    if (start != 0)
                    {
                        _input.AsSpan(start, end - start).CopyTo(_input);
                        end -= start;
                        start = 0;
                    }
                    int read = await Read(_input.AsMemory(end));
                    CheckRead(read);
                    end += read;
                }
                start += size;
                if (opcode < Close) break;
                int length = (int)_remaining;
                _remaining = 0;
                await Control(opcode, _input.AsMemory(start, length));
                start += length;
                if (opcode == Close) break;
            }

            ValueWebSocketReceiveResult result;
            if (_close == Closed || _close == Received)
                result = new(0, WebSocketMessageType.Close, true);
            else
            {
                int take = PayloadSlice(_remaining, buffer.Length);
                int count = Math.Min(end - start, take);
                if (count != 0)
                {
                    _input.AsSpan(start, count).CopyTo(buffer.Span);
                    start += count;
                }
                else if (take != 0)
                {
                    count = await Read(buffer.Slice(0, take));
                    CheckRead(count);
                }
                result = Decode(buffer.Span.Slice(0, count));
            }
            _readToken.ThrowIfCancellationRequested();
            FinishRead();
            _results.Writer.TryWrite(result);
            if (result.MessageType == WebSocketMessageType.Close) return;
        }
    }

    void Unmask(Span<byte> data)
    {
        if (_client) return;
        for (int i = 0; i < data.Length; i++)
            data[i] ^= _mask[WebSocketFrame.MaskIndex(_phase, i)];
        _phase = WebSocketFrame.MaskIndex(_phase, data.Length);
    }

    // Validate each field as soon as it arrives. A control frame fits
    // entirely in the staging buffer, including its mask and payload.
    bool TryHeader(ReadOnlySpan<byte> bytes, out int opcode, out int size)
    {
        opcode = size = 0;
        if (bytes.Length < 2) return false;
        opcode = bytes[0] & 15;
        bool final = (bytes[0] & 128) != 0;
        int marker = bytes[1] & 127;
        bool masked = (bytes[1] & 128) != 0;
        if ((bytes[0] & 112) != 0 || masked == _client) Fail();
        if (!AllowedOpcode(opcode, _incoming != 0, final, marker)) Fail();

        size = HeaderSize(marker, masked);
        if (bytes.Length < HeaderSize(marker, false)) return false;
        long extended = marker == 126 ? BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(2)) :
            marker == 127 ? BinaryPrimitives.ReadInt64BigEndian(bytes.Slice(2)) : 0;
        long length = PayloadLength(marker, extended);
        if (length < 0) Fail();
        if (bytes.Length < size || (opcode >= Close && bytes.Length < size + marker)) return false;

        if (masked) bytes.Slice(size - 4, 4).CopyTo(_mask);
        _phase = 0;
        _remaining = length;
        _final = final;
        if (opcode < Close) _incoming = FragmentType(_incoming, opcode, false);
        return true;
    }

    async Task Control(int opcode, Memory<byte> payload)
    {
        Unmask(payload.Span);
        if (opcode == Ping && _close == 0)
            await WriteFrame(Pong, payload, true, default);
        if (opcode == Pong && payload.Length == 4 && BinaryPrimitives.ReadInt32BigEndian(payload.Span) == _pingId)
            _awaitingPong = false;
        if (opcode != Close) return;

        if (payload.Length == 1) Fail();
        CloseStatus = WebSocketCloseStatus.Empty;
        if (payload.Length >= 2)
        {
            int code = BinaryPrimitives.ReadUInt16BigEndian(payload.Span);
            if (!ValidStatus(code)) Fail();
            var reason = payload.Span.Slice(2);
            if (!new Utf8State().Valid(reason, true)) Fail(WebSocketCloseStatus.InvalidPayloadData);
            CloseStatus = (WebSocketCloseStatus)code;
            CloseStatusDescription = Encoding.UTF8.GetString(reason);
        }
        _close = AdvanceClose(_close, Received);
        _timer?.Dispose();
        // The server echoes a peer close automatically. A client can
        // inspect the status and choose its own CloseOutputAsync reply.
        if (_client && _close == Received) return;
        if (_close == Received)
        {
            await WriteFrame(Close, payload, true, default);
            _close = AdvanceClose(_close, Sent);
        }
        else if (_closing != null) await _closing;
    }

    ValueWebSocketReceiveResult Decode(Span<byte> data)
    {
        int n = data.Length;
        Unmask(data);
        _remaining -= n;
        bool end = _final && _remaining == 0;
        var type = _incoming == Text ? WebSocketMessageType.Text : WebSocketMessageType.Binary;
        if (_incoming == Text && !_received.Valid(data, end)) Fail(WebSocketCloseStatus.InvalidPayloadData);
        _incoming = FragmentType(_incoming, 0, end);
        return new(n, type, end);
    }

    // A scalar can cross both frame and caller-buffer boundaries.
    struct Utf8State
    {
        int _pending, _low, _high;

        internal bool Valid(ReadOnlySpan<byte> data, bool final)
        {
            foreach (byte b in data)
            {
                if (_pending != 0)
                {
                    if (b < _low || b > _high) return false;
                    _pending--;
                    _low = 0x80;
                    _high = 0xbf;
                }
                else if (b >= 128)
                {
                    if (b < 0xc2 || b > 0xf4) return false;
                    _pending = b < 0xe0 ? 1 : b < 0xf0 ? 2 : 3;
                    // Reject overlong encodings, surrogates and values above
                    // U+10FFFF as soon as the second byte makes them inevitable.
                    _low = b == 0xe0 ? 0xa0 : b == 0xf0 ? 0x90 : 0x80;
                    _high = b == 0xed ? 0x9f : b == 0xf4 ? 0x8f : 0xbf;
                }
            }
            return !final || _pending == 0;
        }
    }
}
