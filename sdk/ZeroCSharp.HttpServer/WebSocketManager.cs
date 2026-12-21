using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Tasks;
using static System.Net.WebSockets.WebSocketHandshake;

namespace Microsoft.AspNetCore.Http;

/// <summary>Upgrade a bodyless HTTP/1.1 GET inside its request handler.</summary>
public readonly struct WebSocketManager
{
    readonly HttpContext _context;
    internal WebSocketManager(HttpContext context) => _context = context;

    /// <summary>The client's offers in preference order. The handler may
    /// select one of these names or accept without a subprotocol.</summary>
    public IList<string> WebSocketRequestedProtocols =>
        TryProtocols(out var offers) ? offers : Array.Empty<string>();

    bool TryProtocols(out string[] offers)
    {
        offers = Array.Empty<string>();
        if (!_context.Request.Headers.TryGetValue(ProtocolHeader, out string value)) return true;
        if (string.IsNullOrEmpty(value)) return false;
        offers = value.Split(',');
        var seen = offers.Length > 1 ? new HashSet<string>() : null;
        for (int i = 0; i < offers.Length; i++)
        {
            string token = offers[i].Trim(' ', '\t');
            if (!HttpHeaders.Token(token) || (seen != null && !seen.Add(token))) return false;
            offers[i] = token;
        }
        return true;
    }

    public bool IsWebSocketRequest => TryUpgrade(out _);

    bool TryUpgrade(out string[] protocols)
    {
        protocols = null;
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
            Convert.TryFromBase64String(key, nonce, out int count) && count == 16 &&
            TryProtocols(out protocols);
    }

    public Task<WebSocket> AcceptWebSocketAsync(int keepAliveMilliseconds = 0) =>
        AcceptWebSocketAsync(null, keepAliveMilliseconds);

    public Task<WebSocket> AcceptWebSocketAsync(string subProtocol, int keepAliveMilliseconds = 0)
    {
        var response = _context.Response;
        if (keepAliveMilliseconds < 0 || keepAliveMilliseconds >= response.Connection.Timeout)
            throw new ArgumentOutOfRangeException(nameof(keepAliveMilliseconds));
        if (response.Connection.Stopping) throw new InvalidOperationException("Server is stopping.");
        if (!response.CanStart) throw new InvalidOperationException("HTTP response already in use.");
        if (!TryUpgrade(out var offers)) throw new BadRequest(400);
        if (subProtocol != null)
        {
            if (!HttpHeaders.Token(subProtocol)) throw new ArgumentException("Invalid WebSocket subprotocol.");
            if (!((IList<string>)offers).Contains(subProtocol)) throw new BadRequest(400);
        }
        string key = _context.Request.Headers["Sec-WebSocket-Key"];
        var head = new StringBuilder("HTTP/1.1 101 Switching Protocols\r\n")
            .Append("Upgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ")
            .Append(AcceptKey(key)).Append("\r\n").Append(ProtocolLine(subProtocol));
        Http11.AppendFields(head, response, true);
        byte[] headers = Encoding.Latin1.GetBytes(head.Append("\r\n").ToString());
        // The server retains the upgrade until handler cleanup, even if
        // the call originated in a temporary application scope.
        using var home = response.Home.Enter();
        var socket = new WebSocket
        {
            SubProtocol = home.Changed && subProtocol != null ? new string(subProtocol.AsSpan()) : subProtocol
        };
        // Take ownership before the first write. Even a failed handshake
        // must never be followed by a second HTTP response or request.
        // Join any middleware's HTTP read before transferring the pipe.
        _context.EndWatch(upgrade: true);
        _context.Request.KeepAlive = false;
        response.StatusCode = 101;
        response.HasStarted = true;
        var stream = response.Connection.Stream;
        // A reset can fail TCP_NODELAY before Write reports an error.
        // The HTTP watch has ended and the WebSocket reader has not started.
        var error = Catch.Run(() =>
        {
            stream.Socket.NoDelay = true;
            stream.Write(headers);
        });
        if (error != null || stream.Error != SocketError.Success)
        {
            _context.Disconnected();
            throw error ?? new IOException("WebSocket upgrade failed.");
        }
        response.Connection.Upgrade = socket;
        socket.Start(stream, stream, response.Connection.Input, response.Connection, keepAliveMilliseconds);
        if (response.Connection.Stopping) response.Connection.Upgrade.Stop();
        return Task.FromResult(socket);
    }
}
