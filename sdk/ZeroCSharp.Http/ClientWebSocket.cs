using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static System.Net.WebSockets.WebSocketHandshake;

namespace System.Net.WebSockets;

public sealed class WebSocketException(string message) : IOException(message) { }

/// <summary>Configure protocol preferences before the handshake starts.</summary>
public sealed class ClientWebSocketOptions
{
    readonly ClientWebSocket _owner;
    readonly List<string> _protocols = new();

    internal ClientWebSocketOptions(ClientWebSocket owner) => _owner = owner;

    CookieContainer _cookies;
    string _site;

    public CookieContainer Cookies
    {
        get => _cookies;
        set { Configuring(); _cookies = value; }
    }

    public string TopLevelSite
    {
        get => _site;
        set
        {
            Configuring();
            using var home = _owner._home.Enter();
            _site = home.Changed && value != null ? new string(value.AsSpan()) : value;
        }
    }

    void Configuring()
    {
        if (_owner.State != WebSocketState.None)
            throw new InvalidOperationException("The WebSocket has already started.");
    }

    public void AddSubProtocol(string subProtocol)
    {
        Configuring();
        ArgumentNullException.ThrowIfNull(subProtocol);
        if (!HttpHeaders.Token(subProtocol) || Match(subProtocol) != null)
            throw new ArgumentException("Expected a unique WebSocket subprotocol token.");
        using var home = _owner._home.Enter();
        _protocols.Add(home.Changed ? new string(subProtocol.AsSpan()) : subProtocol);
    }

    internal string Offers => _protocols.Count == 0 ? null : string.Join(", ", _protocols);

    // Like ClientWebSocket on .NET, report the client's original spelling.
    internal string Match(string value)
    {
        foreach (string offered in _protocols)
            if (offered.Equals(value, StringComparison.OrdinalIgnoreCase)) return offered;
        return null;
    }
}

/// <summary>One HTTP/1.1 WebSocket connection on the cooperative scheduler.
/// Use an absolute escaped ws:// or wss:// URL. Dispose after use.</summary>
public sealed class ClientWebSocket : WebSocket
{
    readonly byte[] _send = new byte[WebSocketFrame.PacketSize];
    static readonly Action<object> s_cancel = static state => ((ClientWebSocket)state).Abort();
    TcpClient _tcp;
    SslStream _tls;
    PipeReader _input;
    Task _connecting;
    ClientWebSocketOptions _options;
    bool _disposed;

    public ClientWebSocket() : base(true) { }

    public ClientWebSocketOptions Options
    {
        get
        {
            if (_options != null) return _options;
            using var home = _home.Enter();
            return _options = new ClientWebSocketOptions(this);
        }
    }

    /// <summary>Connect, send one text message, read one complete text reply and close.
    /// Waits on the cooperative scheduler. The timeout covers the whole exchange.</summary>
    public static string ExchangeText(string uri, string message, int maxReplyBytes, int millisecondsTimeout)
    {
        if (maxReplyBytes < 0 || maxReplyBytes == int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(maxReplyBytes));
        if (millisecondsTimeout <= 0)
            throw new ArgumentOutOfRangeException(nameof(millisecondsTimeout));

        // A throw in native code skips finally. Catch before disposing either
        // resource, then join all socket work before reporting the failure.
        var limit = new CancellationTokenSource(millisecondsTimeout);
        var socket = new ClientWebSocket();
        string reply = null;
        var error = Catch.Run(() =>
        {
            var token = limit.Token;
            socket.ConnectAsync(uri, token).Wait();
            socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, token)
                .GetAwaiter().GetResult();
            // Allow a final empty fragment after exactly maxReplyBytes.
            var buffer = new byte[maxReplyBytes + 1];
            int count = 0;
            while (true)
            {
                var part = socket.ReceiveAsync(buffer.AsMemory(count), token).Result;
                if (part.MessageType == WebSocketMessageType.Close)
                {
                    socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, token).Wait();
                    throw new WebSocketException("The server closed the connection.");
                }
                if (part.MessageType != WebSocketMessageType.Text)
                    throw new WebSocketException("Expected a text reply.");
                count += part.Count;
                if (count == buffer.Length) throw new WebSocketException("Reply too long.");
                if (part.EndOfMessage) break;
            }
            reply = Encoding.UTF8.GetString(buffer, 0, count);
            socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", token).Wait();
        });
        socket.Dispose();
        limit.Dispose();
        if (error != null) throw error;
        return reply;
    }

    public Task ConnectAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri) throw new ArgumentException("An absolute URI is required.", nameof(uri));
        return ConnectAsync(Endpoint.Address(uri), cancellationToken);
    }

    public Task ConnectAsync(string uri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) &&
            !uri.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected an absolute ws:// or wss:// URL.");
        if (_disposed || State == WebSocketState.Closed) throw new ObjectDisposedException(nameof(ClientWebSocket));
        if (State != WebSocketState.None) throw new InvalidOperationException("Already started.");
        using var home = _home.Enter();
        // ws and wss use the same authority and default ports as HTTP and HTTPS.
        var endpoint = new Endpoint("http" + uri.Substring(2));
        if (cancellationToken.IsCancellationRequested)
        {
            Initial = WebSocketState.Closed;
            return Task.FromCanceled(cancellationToken);
        }
        Initial = WebSocketState.Connecting;
        return _connecting = Task.Run(Handshake(endpoint, cancellationToken));
    }

    // Allocate the closure in the client's home, even when called from a
    // shorter scope. Task.Run starts a fiber with its own allocator.
    Action Handshake(Endpoint endpoint, CancellationToken token) => () =>
    {
        using var home = _home.Enter();
        var registration = token.Register(s_cancel, this);
        var error = Catch.Run(() => Open(endpoint, token));
        registration.Dispose();
        if (error == null) return;
        Initial = WebSocketState.Closed;
        Release();
        token.ThrowIfCancellationRequested();
        throw new WebSocketException(error.Message);
    };

    void CheckConnecting()
    {
        if (State != WebSocketState.Connecting) throw new OperationCanceledException();
    }

    void Open(Endpoint endpoint, CancellationToken token)
    {
        CheckConnecting();
        var addresses = Dns.GetHostAddressesAsync(endpoint.Host, token).GetAwaiter().GetResult();
        SocketError failure = SocketError.HostNotFound;
        foreach (var address in addresses)
        {
            CheckConnecting();
            // For both families: a mapped address (::ffff:127.0.0.1) is IPv4.
            _tcp = new TcpClient();
            if (_tcp.Client.TryConnect(new IPEndPoint(address, endpoint.Port), out failure)) break;
            _tcp.Dispose();
        }
        CheckConnecting();
        if (failure != SocketError.Success) throw new SocketException((int)failure);
        _tcp.Client.NoDelay = true;
        _tcp.ReceiveTimeout = _tcp.SendTimeout = 15000;
        var network = _tcp.GetStream();
        Stream wire = network;
        if (endpoint.Secure)
        {
            _tls = new SslStream(network, true);
            _tls.AuthenticateAsClient(new SslClientAuthenticationOptions
            {
                TargetHost = endpoint.Host,
                ApplicationProtocols = [SslApplicationProtocol.Http11]
            });
            wire = _tls;
        }

        ICookieStore jar = _options?.Cookies;
        string cookies = jar?.Header(endpoint, _options.TopLevelSite);
        string cookieLine = string.IsNullOrEmpty(cookies) ? "" : "Cookie: " + cookies + "\r\n";
        string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        wire.Write(Encoding.ASCII.GetBytes("GET " + endpoint.Path + " HTTP/1.1\r\nHost: " +
            endpoint.Authority + "\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
            "Sec-WebSocket-Version: 13\r\nSec-WebSocket-Key: " + key + "\r\n" +
            ProtocolLine(_options?.Offers) + cookieLine + "\r\n"));
        if (network.Error != SocketError.Success) throw new IOException("Upgrade write failed.");
        _input = PipeReader.Create(wire, new StreamPipeReaderOptions(leaveOpen: true));
        var upgrade = new UpgradeReader(_input);
        string selected = upgrade.Validate(AcceptKey(key), _options);
        CheckConnecting();
        // Apply response cookies only after validating the entire upgrade.
        if (upgrade.Cookies != null)
            foreach (string field in upgrade.Cookies)
                jar.Store(endpoint, field, _options.TopLevelSite);
        // An idle socket stays open until the application cancels a read.
        _tcp.ReceiveTimeout = _tcp.SendTimeout = 0;
        Catch.Keep(_tcp.Client);
        SubProtocol = selected;
        Start(network, wire, _input, null, 0);
    }

    sealed class UpgradeReader(PipeReader reader) : HttpInput(reader, 0, new byte[HttpInput.MaxLine])
    {
        protected override Exception Invalid() => new WebSocketException("Invalid WebSocket upgrade response.");
        protected override Exception Incomplete() => Invalid();
        protected override Exception TooLarge() => Invalid();

        internal List<string> Cookies;

        internal string Validate(string expected, ClientWebSocketOptions options)
        {
            string selected = null;
            string status = Encoding.Latin1.GetString(Line());
            if (status != "HTTP/1.1 101" && !status.StartsWith("HTTP/1.1 101 ", StringComparison.Ordinal))
                throw Invalid();
            bool connection = false, upgrade = false, accepted = false;
            while (true)
            {
                string line = Encoding.Latin1.GetString(Line());
                if (line.Length == 0) break;
                int colon = line.IndexOf(':');
                if (colon <= 0) throw Invalid();
                string name = line.Substring(0, colon);
                if (!HttpHeaders.Token(name)) throw Invalid();
                string value = line.Substring(colon + 1).Trim(' ', '\t');
                if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase))
                {
                    if (ContainsToken(value, "close")) throw Invalid();
                    connection |= ContainsToken(value, "upgrade");
                }
                else if (name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase))
                {
                    if (upgrade || !value.Equals("websocket", StringComparison.OrdinalIgnoreCase)) throw Invalid();
                    upgrade = true;
                }
                else if (name.Equals("Sec-WebSocket-Accept", StringComparison.OrdinalIgnoreCase))
                {
                    if (accepted || value != expected) throw Invalid();
                    accepted = true;
                }
                else if (name.Equals(ProtocolHeader, StringComparison.OrdinalIgnoreCase))
                {
                    if (selected != null || !HttpHeaders.Token(value)) throw Invalid();
                    selected = options?.Match(value) ?? throw Invalid();
                }
                else if (name.Equals("Sec-WebSocket-Extensions", StringComparison.OrdinalIgnoreCase)) throw Invalid();
                else if (options?.Cookies != null && name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
                    (Cookies ??= new()).Add(value);
            }
            if (!connection || !upgrade || !accepted) throw Invalid();
            return selected;
        }
    }

    // Every frame, including a pong or close, gets its own random mask.
    // Keep the caller's memory immutable and carry the phase across writes.
    internal override Task WritePacket(byte[] header, int size, ReadOnlyMemory<byte> data,
        CancellationToken token) =>
        _tls == null ? WriteMasked(header, size, data, token) : WriteTls(header, size, data, token);

    // SslStream.WriteAsync calls synchronous Write. Run the entire frame
    // on one fiber so the caller can start receiving before the peer reads.
    // WriteFrame keeps the gate until this worker finishes.
    Task WriteTls(byte[] header, int size, ReadOnlyMemory<byte> data, CancellationToken token)
    {
        var home = CollectionHome.Here();
        return Task.Run(() =>
        {
            using var scope = home.Enter();
            return WriteMasked(header, size, data, token);
        }, token);
    }

    async Task WriteMasked(byte[] header, int size, ReadOnlyMemory<byte> data, CancellationToken token)
    {
        header[1] |= 128;
        RandomNumberGenerator.Fill(header.AsSpan(size, 4));
        header.AsSpan(0, size + 4).CopyTo(_send);
        int prefix = size + 4, offset = 0;
        do
        {
            int n = WebSocketFrame.SendChunk(data.Length, offset, prefix);
            var source = data.Span.Slice(offset, n);
            for (int i = 0; i < n; i++)
            {
                int phase = WebSocketFrame.MaskIndex(offset & 3, i);
                _send[prefix + i] = (byte)(source[i] ^ header[size + phase]);
            }
            await Wire.WriteAsync(_send.AsMemory(0, prefix + n), token);
            if (Network.Error != SocketError.Success) return;
            offset += n;
            prefix = 0;
        } while (offset < data.Length);
    }

    public override void Abort()
    {
        if (Initial != WebSocketState.Open)
        {
            Initial = WebSocketState.Closed;
            _tcp?.Client?.Close();
        }
        else base.Abort();
    }

    void Release()
    {
        _input?.Complete();
        _input = null;
        _tls?.Dispose();
        _tcp?.Dispose();
    }

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        base.Dispose();
        Join(_connecting);
        Release();
    }
}
