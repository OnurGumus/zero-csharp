using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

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

/// <summary>A server socket scoped to the upgraded request. I/O yields the
/// worker fiber. Await each operation before starting the next.</summary>
public sealed class WebSocket : IDisposable, IHasCollectionHome
{
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

    const int Text = 1, Binary = 2, Close = 8, Ping = 9, Pong = 10;
    readonly Http11.Connection _connection;
    readonly Stream _input;
    readonly byte[] _mask = new byte[4];
    int _phase, _incoming, _outgoing;
    long _remaining;
    bool _final;
    Utf8State _received, _sent;

    internal WebSocket(Http11.Connection connection)
    {
        _connection = connection;
        // Retain bytes already read past the HTTP header terminator.
        _input = connection.Input.AsStream(leaveOpen: true);
    }

    public WebSocketState State { get; private set; } = WebSocketState.Open;
    public WebSocketCloseStatus? CloseStatus { get; private set; }
    public string CloseStatusDescription { get; private set; }

    public void Dispose()
    {
        if (State != WebSocketState.Closed) State = WebSocketState.Aborted;
        _connection.Stream.Close();
    }

    void WriteFrame(int opcode, ReadOnlySpan<byte> data, bool final)
    {
        Span<byte> header = stackalloc byte[10];
        header[0] = (byte)(opcode | (final ? 128 : 0));
        int size = 2;
        if (data.Length <= 125) header[1] = (byte)data.Length;
        else if (data.Length <= 65535)
        {
            header[1] = 126;
            BinaryPrimitives.WriteUInt16BigEndian(header.Slice(2), (ushort)data.Length);
            size = 4;
        }
        else
        {
            header[1] = 127;
            BinaryPrimitives.WriteUInt64BigEndian(header.Slice(2), (ulong)data.Length);
            size = 10;
        }
        var stream = _connection.Stream;
        stream.Write(header.Slice(0, size));
        if (stream.Error == SocketError.Success && !data.IsEmpty) stream.Write(data);
        if (stream.Error != SocketError.Success)
        {
            State = WebSocketState.Aborted;
            throw new IOException("WebSocket write failed.");
        }
    }

    public ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, bool endOfMessage)
    {
        if (State != WebSocketState.Open) throw new InvalidOperationException("Socket is closing.");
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
        WriteFrame(_outgoing == 0 ? opcode : 0, buffer.Span, endOfMessage);
        _outgoing = endOfMessage ? 0 : opcode;
        _sent = next;
        return ValueTask.CompletedTask;
    }

    static bool ValidStatus(int code) => code is >= 1000 and <= 1003 or >= 1007 and <= 1014
        or >= 3000 and <= 4999;

    public Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string statusDescription)
    {
        if (State != WebSocketState.Open) throw new InvalidOperationException("Socket is closing.");
        Span<byte> data = stackalloc byte[125];
        int size = 0;
        if (closeStatus != WebSocketCloseStatus.Empty)
        {
            if (!ValidStatus((int)closeStatus)) throw new ArgumentOutOfRangeException(nameof(closeStatus));
            BinaryPrimitives.WriteUInt16BigEndian(data, (ushort)closeStatus);
            size = 2;
        }
        if (!string.IsNullOrEmpty(statusDescription))
        {
            if (size == 0 || !Encoding.UTF8.TryGetBytes(statusDescription.AsSpan(), data.Slice(2), out int n))
                throw new ArgumentException("Invalid close reason.");
            size += n;
        }
        WriteFrame(Close, data.Slice(0, size), true);
        State = WebSocketState.CloseSent;
        return Task.CompletedTask;
    }

    /// <summary>Send a close and consume input until the peer replies.</summary>
    public Task CloseAsync(WebSocketCloseStatus closeStatus, string statusDescription)
    {
        if (State == WebSocketState.Open) CloseOutputAsync(closeStatus, statusDescription);
        if (State == WebSocketState.CloseSent)
        {
            byte[] discard = new byte[1024];
            while (State == WebSocketState.CloseSent) ReceiveAsync(discard).GetAwaiter().GetResult();
        }
        return Task.CompletedTask;
    }

    void Fail(WebSocketCloseStatus code = WebSocketCloseStatus.ProtocolError)
    {
        if (State == WebSocketState.Open) CloseOutputAsync(code, null);
        State = WebSocketState.Aborted;
        throw new IOException("Invalid WebSocket frame.");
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
        Span<byte> scratch = stackalloc byte[125];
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
                if (opcode != 0) _incoming = opcode;
                return true;
            }

            var payload = scratch.Slice(0, marker);
            _input.ReadExactly(payload);
            Unmask(payload);
            _remaining = 0;
            if (opcode == Ping) WriteFrame(Pong, payload, true);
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
            if (State == WebSocketState.Open) WriteFrame(Close, payload, true);
            State = WebSocketState.Closed;
            return false;
        }
    }

    public ValueTask<ValueWebSocketReceiveResult> ReceiveAsync(Memory<byte> buffer)
    {
        if (State != WebSocketState.Open && State != WebSocketState.CloseSent)
            throw new InvalidOperationException("Socket is closed.");
        if (buffer.Length == 0) throw new ArgumentException("Expected a nonempty receive buffer.");
        if (_remaining == 0 && !NextFrame())
            return new(new ValueWebSocketReceiveResult(0, WebSocketMessageType.Close, true));

        int take = WebSocketFrame.PayloadSlice(_remaining, buffer.Length);
        int n = take == 0 ? 0 : _input.Read(buffer.Span.Slice(0, take));
        if (n == 0 && take != 0)
        {
            State = WebSocketState.Aborted;
            throw new EndOfStreamException();
        }
        var data = buffer.Span.Slice(0, n);
        Unmask(data);
        _remaining -= n;
        bool end = _final && _remaining == 0;
        var type = _incoming == Text ? WebSocketMessageType.Text : WebSocketMessageType.Binary;
        if (_incoming == Text && !_received.Valid(data, end)) Fail(WebSocketCloseStatus.InvalidPayloadData);
        if (end) _incoming = 0;
        return new(new ValueWebSocketReceiveResult(n, type, end));
    }

    // A scalar can cross both frame and caller-buffer boundaries.
    struct Utf8State
    {
        int _pending, _scalar, _minimum;

        internal bool Valid(ReadOnlySpan<byte> data, bool final)
        {
            foreach (byte b in data)
            {
                if (_pending != 0)
                {
                    if ((b & 0xc0) != 0x80) return false;
                    _scalar = (_scalar << 6) | (b & 63);
                    if (--_pending == 0 && (_scalar < _minimum || !Rune.IsValid(_scalar))) return false;
                }
                else if (b >= 128)
                {
                    if (b < 0xc2 || b > 0xf4) return false;
                    _pending = b < 0xe0 ? 1 : b < 0xf0 ? 2 : 3;
                    _minimum = _pending == 1 ? 128 : _pending == 2 ? 2048 : 65536;
                    _scalar = b & (63 >> _pending);
                }
            }
            return !final || _pending == 0;
        }
    }
}
