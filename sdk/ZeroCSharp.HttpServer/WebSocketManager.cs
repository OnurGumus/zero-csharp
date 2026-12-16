using System;
using System.Buffers.Binary;
using System.IO;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

namespace Microsoft.AspNetCore.Http;

/// <summary>Upgrade a bodyless HTTP/1.1 GET inside its request handler.</summary>
public readonly struct WebSocketManager
{
    readonly HttpContext _context;
    internal WebSocketManager(HttpContext context) => _context = context;

    static bool ContainsToken(string list, string token)
    {
        foreach (string part in list.Split(','))
            if (part.Trim(' ', '\t').Equals(token, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public bool IsWebSocketRequest
    {
        get
        {
            var request = _context.Request;
            var fields = request.Headers;
            Span<byte> nonce = stackalloc byte[16];
            // KeepAlive excludes HTTP/1.0 and Connection: close.
            return request.Method == "GET" && request.KeepAlive &&
                request.ContentLength.GetValueOrDefault() == 0 && !fields.ContainsKey("Transfer-Encoding") &&
                fields.TryGetValue("Connection", out string options) && ContainsToken(options, "Upgrade") &&
                fields.TryGetValue("Upgrade", out string upgrade) && ContainsToken(upgrade, "websocket") &&
                fields.TryGetValue("Sec-WebSocket-Version", out string version) && version == "13" &&
                fields.TryGetValue("Sec-WebSocket-Key", out string key) && key.Length == 24 &&
                Convert.TryFromBase64String(key, nonce, out int count) && count == 16;
        }
    }

    public Task<WebSocket> AcceptWebSocketAsync(int keepAliveMilliseconds = 0)
    {
        var response = _context.Response;
        if (keepAliveMilliseconds < 0 || keepAliveMilliseconds >= response.Connection.Timeout)
            throw new ArgumentOutOfRangeException(nameof(keepAliveMilliseconds));
        if (response.Connection.Stopping) throw new InvalidOperationException("Server is stopping.");
        if (!response.CanUpgrade) throw new InvalidOperationException("HTTP response already in use.");
        if (!IsWebSocketRequest) throw new BadRequest(400);
        string key = _context.Request.Headers["Sec-WebSocket-Key"];
        byte[] headers = Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\n" +
            "Upgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + AcceptKey(key) + "\r\n\r\n");
        // The server retains the upgrade until handler cleanup, even if
        // the call originated in a temporary application scope.
        using var home = response.Home.Enter();
        var socket = new WebSocket(response.Connection);
        // Take ownership before the first write. Even a failed handshake
        // must never be followed by a second HTTP response or request.
        _context.Request.KeepAlive = false;
        response.StatusCode = 101;
        response.HasStarted = true;
        var stream = response.Connection.Stream;
        stream.Socket.NoDelay = true;
        stream.Write(headers);
        if (stream.Error != SocketError.Success) throw new IOException("WebSocket upgrade failed.");
        response.Connection.Upgrade = socket;
        socket.Start(keepAliveMilliseconds);
        if (response.Connection.Stopping) response.Connection.Upgrade.Stop();
        return Task.FromResult(socket);
    }

    // RFC 6455 section 4.2.2 requires SHA-1 over exactly 60 ASCII bytes.
    // This fixed input always occupies two padded blocks.
    static string AcceptKey(string key)
    {
        Span<byte> blocks = stackalloc byte[128];
        blocks.Clear();
        Encoding.ASCII.GetBytes(key.AsSpan(), blocks);
        "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"u8.CopyTo(blocks.Slice(24));
        blocks[60] = 0x80;
        BinaryPrimitives.WriteUInt64BigEndian(blocks.Slice(120), 60 * 8);
        Span<uint> w = stackalloc uint[80];
        uint h0 = 0x67452301, h1 = 0xefcdab89, h2 = 0x98badcfe, h3 = 0x10325476, h4 = 0xc3d2e1f0;
        for (int start = 0; start < 128; start += 64)
        {
            for (int i = 0; i < 16; i++)
                w[i] = BinaryPrimitives.ReadUInt32BigEndian(blocks.Slice(start + 4 * i));
            for (int i = 16; i < 80; i++)
                w[i] = BitOperations.RotateLeft(w[i - 3] ^ w[i - 8] ^ w[i - 14] ^ w[i - 16], 1);
            uint a = h0, b = h1, c = h2, d = h3, e = h4;
            unchecked
            {
                for (int i = 0; i < 80; i++)
                {
                    uint f = i < 20 ? ((b & c) | (~b & d)) + 0x5a827999u :
                        i < 40 ? (b ^ c ^ d) + 0x6ed9eba1u :
                        i < 60 ? ((b & c) | (b & d) | (c & d)) + 0x8f1bbcdcu :
                        (b ^ c ^ d) + 0xca62c1d6u;
                    uint next = BitOperations.RotateLeft(a, 5) + f + e + w[i];
                    e = d;
                    d = c;
                    c = BitOperations.RotateLeft(b, 30);
                    b = a;
                    a = next;
                }
                h0 += a;
                h1 += b;
                h2 += c;
                h3 += d;
                h4 += e;
            }
        }
        BinaryPrimitives.WriteUInt32BigEndian(blocks, h0);
        BinaryPrimitives.WriteUInt32BigEndian(blocks.Slice(4), h1);
        BinaryPrimitives.WriteUInt32BigEndian(blocks.Slice(8), h2);
        BinaryPrimitives.WriteUInt32BigEndian(blocks.Slice(12), h3);
        BinaryPrimitives.WriteUInt32BigEndian(blocks.Slice(16), h4);
        return Convert.ToBase64String(blocks.Slice(0, 20));
    }
}
