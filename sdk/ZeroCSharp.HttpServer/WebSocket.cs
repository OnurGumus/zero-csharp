using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using static Microsoft.AspNetCore.Http.WebSocketFrame;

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

/// <summary>One send and one receive may be pending together. All operations
/// belong to the request's cooperative scheduler.</summary>
public sealed class WebSocket : Http11.IUpgrade, IHasCollectionHome
{
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

    const int Text = 1, Binary = 2, Close = 8, Ping = 9, Pong = 10;
    readonly Http11.Connection _connection;
    readonly Stream _input;
    readonly byte[] _mask = new byte[4], _header = new byte[10], _control = new byte[125];
    readonly SemaphoreSlim _output = new(1, 1);
    readonly FiberChannel<Memory<byte>> _buffers = new(1);
    readonly Channel<ValueWebSocketReceiveResult> _results = Channel.CreateBounded<ValueWebSocketReceiveResult>(1);
    static readonly Action<object> s_abort = static o => ((WebSocket)o).Abort();
    CancellationToken _readToken;
    CancellationTokenRegistration _cancelRead;
    CancellationTokenSource _stop;
    Task _reader, _sending, _closing, _heartbeat;
    PeriodicTimer _timer;
    int _phase, _incoming, _outgoing, _busy, _close;
    Memory<byte> _destination;
    int _pingId;
    long _remaining;
    bool _final, _disposed, _awaitingPong;
    Utf8State _received, _sent;

    internal WebSocket(Http11.Connection connection)
    {
        _connection = connection;
        _input = connection.Input.AsStream(leaveOpen: true);
    }

    internal void Start(int keepAliveMilliseconds)
    {
        _reader = Task.Run(ReadLoop);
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
        _ => WebSocketState.Open
    };
    public WebSocketCloseStatus? CloseStatus { get; private set; }
    public string CloseStatusDescription { get; private set; }

    void Enter(int operation)
    {
        int next = BeginOperation(_busy, operation);
        if (next < 0) throw new InvalidOperationException("A WebSocket operation of this kind is already pending.");
        _busy = next;
    }

    public void Abort()
    {
        if (_close == Aborted) return;
        _close = AdvanceClose(_close, Aborted);
        _timer?.Dispose();
        _buffers.Close();
        _connection.Stream.Socket.Close();
    }

    void Http11.IUpgrade.Stop()
    {
        if (_disposed || _stop != null || _close >= Closed) return;
        using var home = _home.Enter();
        _stop = new CancellationTokenSource(1000);
        _stop.Token.Register(s_abort, this);
        if (_close == 0) CloseOutputAsync(WebSocketCloseStatus.EndpointUnavailable, null);
    }

    static void Join(Task task)
    {
        if (task != null) task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
    }

    public void Dispose()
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
        var nonce = new byte[4];
        while (await _timer.WaitForNextTickAsync())
        {
            if (_close != 0) return;
            if (_awaitingPong) { Abort(); return; }
            BinaryPrimitives.WriteInt32BigEndian(nonce, ++_pingId);
            _awaitingPong = true;
            await WriteFrame(Ping, nonce, true, default);
        }
    }

    // All writers, including control replies, share one frame boundary.
    // NetworkStream reports errors through Error. Release the gate before
    // throwing since a throw skips finally blocks in zero mode.
    async Task WriteFrame(int opcode, ReadOnlyMemory<byte> data, bool final, CancellationToken token)
    {
        await _output.WaitAsync();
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
            var stream = _connection.Stream;
            await stream.WriteAsync(_header.AsMemory(0, size), token);
            if (stream.Error == SocketError.Success && !data.IsEmpty)
                await stream.WriteAsync(data, token);
            failed = stream.Error != SocketError.Success;
        }
        if (opcode < Close) _busy &= ~Writing;
        if (failed) Abort();
        _output.Release();
        if (failed)
        {
            token.ThrowIfCancellationRequested();
            throw new IOException("WebSocket write failed.");
        }
    }

    public ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType,
        bool endOfMessage, CancellationToken cancellationToken = default)
    {
        if (_close != 0) throw new InvalidOperationException("Socket is closing.");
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
        using var home = _home.Enter();
        _sending = WriteFrame(wire, buffer, endOfMessage, cancellationToken);
        return new ValueTask(_sending);
    }

    static bool ValidStatus(int code) => code is >= 1000 and <= 1003 or >= 1007 and <= 1014
        or >= 3000 and <= 4999;

    public Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string statusDescription,
        CancellationToken cancellationToken = default)
    {
        if (_close != 0) throw new InvalidOperationException("Socket is closing.");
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
        if (_close == 0) await CloseOutputAsync(closeStatus, statusDescription, cancellationToken);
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
        if (_close != 0 && _close != Sent) throw new InvalidOperationException("Socket is closed.");
        if (buffer.Length == 0) throw new ArgumentException("Expected a nonempty receive buffer.");
        if (cancellationToken.IsCancellationRequested)
            return ValueTask.FromCanceled<ValueWebSocketReceiveResult>(cancellationToken);
        Enter(Reading);
        // Unregister only after the reader has stopped using the buffer.
        // Publishing cancellation earlier would let the caller reuse it.
        _readToken = cancellationToken;
        _cancelRead = cancellationToken.Register(s_abort, this);
        _buffers.Send(buffer);
        return _results.Reader.ReadAsync();
    }

    // One parked reader per socket, with reusable channel waits. Starting
    // a receive returns to the handler even when no bytes are available.
    void ReadLoop()
    {
        using var home = _home.Enter();
        Func<ValueWebSocketReceiveResult> read = ReadPart;
        while (_buffers.Receive(out _destination))
        {
            var error = Catch.Run(read, out var result);
            _destination = default;
            bool canceled = _readToken.IsCancellationRequested;
            _readToken = default;
            _cancelRead.Dispose();
            _cancelRead = default;
            _busy &= ~Reading;
            if (error != null || canceled)
            {
                Abort();
                _results.Writer.TryComplete(canceled ? new OperationCanceledException() : error);
                return;
            }
            _results.Writer.TryWrite(result);
            if (result.MessageType == WebSocketMessageType.Close) return;
        }
    }

    void Unmask(Span<byte> data)
    {
        for (int i = 0; i < data.Length; i++)
            data[i] ^= _mask[WebSocketFrame.MaskIndex(_phase, i)];
        _phase = WebSocketFrame.MaskIndex(_phase, data.Length);
    }

    // Return false for a close. Ping and pong never alter a fragmented
    // message's opcode or incremental UTF-8 state.
    bool NextFrame()
    {
        Span<byte> scratch = _control;
        while (true)
        {
            _connection.BeginRequest();
            _input.ReadExactly(scratch.Slice(0, 2));
            int opcode = scratch[0] & 15;
            _final = (scratch[0] & 128) != 0;
            int marker = scratch[1] & 127;
            if ((scratch[0] & 112) != 0 || (scratch[1] & 128) == 0) Fail();
            if (!WebSocketFrame.AllowedOpcode(opcode, _incoming != 0, _final, marker)) Fail();

            long extended = 0;
            if (marker >= 126)
            {
                _input.ReadExactly(scratch.Slice(0, marker == 126 ? 2 : 8));
                extended = marker == 126 ? BinaryPrimitives.ReadUInt16BigEndian(scratch) :
                    BinaryPrimitives.ReadInt64BigEndian(scratch);
            }
            _remaining = WebSocketFrame.PayloadLength(marker, extended);
            if (_remaining < 0) Fail();
            _input.ReadExactly(_mask);
            _phase = 0;
            if (opcode < Close)
            {
                _incoming = FragmentType(_incoming, opcode, false);
                return true;
            }

            var payload = scratch.Slice(0, marker);
            _input.ReadExactly(payload);
            Unmask(payload);
            _remaining = 0;
            if (opcode == Ping && _close == 0)
                WriteFrame(Pong, _control.AsMemory(0, marker), true, default).Wait();
            if (opcode == Pong && marker == 4 && BinaryPrimitives.ReadInt32BigEndian(payload) == _pingId)
                _awaitingPong = false;
            if (opcode != Close) continue;

            if (marker == 1) Fail();
            CloseStatus = WebSocketCloseStatus.Empty;
            if (marker >= 2)
            {
                int code = BinaryPrimitives.ReadUInt16BigEndian(payload);
                if (!ValidStatus(code)) Fail();
                var reason = payload.Slice(2);
                if (!new Utf8State().Valid(reason, true)) Fail(WebSocketCloseStatus.InvalidPayloadData);
                CloseStatus = (WebSocketCloseStatus)code;
                using (_home.Enter()) CloseStatusDescription = Encoding.UTF8.GetString(reason);
            }
            _close = AdvanceClose(_close, Received);
            _timer?.Dispose();
            if (_close == Received)
            {
                WriteFrame(Close, _control.AsMemory(0, marker), true, default).Wait();
                _close = AdvanceClose(_close, Sent);
            }
            else _closing?.Wait();
            return false;
        }
    }

    ValueWebSocketReceiveResult ReadPart()
    {
        var buffer = _destination;
        if (_remaining == 0 && !NextFrame())
            return new(0, WebSocketMessageType.Close, true);

        int take = WebSocketFrame.PayloadSlice(_remaining, buffer.Length);
        int n = take == 0 ? 0 : _input.Read(buffer.Span.Slice(0, take));
        if (n == 0 && take != 0)
        {
            Abort();
            throw new EndOfStreamException();
        }
        var data = buffer.Span.Slice(0, n);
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
