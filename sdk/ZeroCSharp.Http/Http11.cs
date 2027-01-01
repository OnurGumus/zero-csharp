using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace System.Net.Http;

// The socket, TLS state and pipe segments live together. A streamed
// response holds an exclusive lease until the end of the body or disposal.
internal sealed class HttpConnection
{
    readonly Arena _arena;
    readonly byte[] _line = new byte[HttpInput.MaxLine];
    readonly string _host;
    readonly int _port;
    readonly bool _secure;
    TcpClient _client;
    Transport _network;
    PooledTls _tls;
    PipeWriter _output;
    PipeReader _input;

    internal readonly long Created = Clock.Monotonic / 100;
    internal long Returned;
    internal bool Healthy => _network.Error == SocketError.Success;
    internal bool Drained => !_input.TryRead(out _);
    internal void Abort() => _client?.Client?.Close();
    static readonly Action<object> s_abort = static state => ((HttpConnection)state).Abort();
    internal CancellationTokenRegistration AbortOnCancel(CancellationToken token) =>
        token.Register(s_abort, this);

    HttpConnection(Arena arena, Endpoint endpoint)
    {
        _arena = arena;
        _host = new string(endpoint.Host.AsSpan());
        _port = endpoint.Port;
        _secure = endpoint.Secure;
    }

    internal bool Matches(Endpoint endpoint) =>
        _secure == endpoint.Secure && _port == endpoint.Port &&
        _host.Equals(endpoint.Host, StringComparison.OrdinalIgnoreCase);

    internal static HttpConnection Open(Endpoint endpoint, CancellationToken token)
    {
        Arena arena = Arena.Create(16384);
        HttpConnection connection;
        Exception error;
        unsafe
        {
            // SAFETY: Close destroys the arena only after its exclusive
            // owner has detached the connection from the pool.
            using (arena.AllocateObjectsHere())
            {
                connection = new HttpConnection(arena, endpoint);
                var registration = connection.AbortOnCancel(token);
                error = Catch.Run(() => connection.Connect(token));
                registration.Dispose();
            }
        }
        if (error == null) return connection;
        var failure = new HttpRequestException(new string(error.Message.AsSpan()));
        connection.Close();
        throw failure;
    }

    void Connect(CancellationToken token)
    {
        var addresses = Dns.GetHostAddressesAsync(_host, token).GetAwaiter().GetResult();
        SocketError failure = SocketError.HostNotFound;
        foreach (var address in addresses)
        {
            token.ThrowIfCancellationRequested();
            // Publish the socket before TryConnect so a cancellation wakes its wait.
            // For both families: a mapped address (::ffff:127.0.0.1) is IPv4.
            _client = new TcpClient();
            if (_client.Client.TryConnect(new IPEndPoint(address, _port), out failure)) break;
            _client.Dispose();
        }
        token.ThrowIfCancellationRequested();
        if (failure != SocketError.Success) throw new SocketException((int)failure);
        _network = new Transport(_client.Client);
        if (_secure)
        {
            _tls = new PooledTls(_network);
            if (!_tls.TryAuthenticateAsClient(new SslClientAuthenticationOptions
                { TargetHost = _host, ApplicationProtocols = [SslApplicationProtocol.Http11] }, out string error))
                throw new HttpRequestException(error);
        }
        Stream stream = (Stream)_tls ?? _network;
        _output = PipeWriter.Create(stream, new StreamPipeWriterOptions(leaveOpen: true));
        _input = PipeReader.Create(stream, new StreamPipeReaderOptions(leaveOpen: true));
        // An unrelated later throw in the caller must not close a pooled socket.
        Catch.Keep(_client.Client);
    }

    // During an idle check the socket is already held. Neither a partial
    // record nor a KeyUpdate reply may make the next request wait.
    sealed class Transport(Socket socket) : NetworkStream(socket)
    {
        internal int ProbeFd = -1;

        public override int Read(Span<byte> buffer)
        {
            if (ProbeFd < 0) return base.Read(buffer);
            var status = SocketNative.ReceiveOnce(ProbeFd, buffer, SocketFlags.None, out int n, null);
            return status == SocketError.Success ? n : 0;
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (ProbeFd < 0) { base.Write(buffer); return; }
            int sent = 0;
            LastWriteError = SocketNative.SendSome(ProbeFd, buffer, SocketFlags.None, null, ref sent);
        }
    }

    // The first decrypted record and later TLS key changes can allocate
    // retained buffers long after the handshake, inside a request scope.
    sealed class PooledTls(NetworkStream inner) : SslStream(inner, true)
    {
        readonly CollectionHome _home = CollectionHome.Here();

        internal bool ReadControl()
        {
            Func<bool> receive = ReceiveRecord;
            using var home = _home.Enter();
            return Catch.Run(receive, out bool read) == null && read && !HasPendingData;
        }

        public override int Read(Span<byte> buffer)
        {
            using var home = _home.Enter();
            return base.Read(buffer);
        }
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            using var home = _home.Enter();
            base.Write(buffer);
        }
    }

    internal void Close()
    {
        _tls?.Dispose();
        _client?.Dispose();
        Arena arena = _arena;
        unsafe { arena.Destroy(); } // SAFETY: last access to this detached connection.
    }

    // A readable TLS socket may just have a ticket or a key update.
    // Bound the probe and retire the connection on EOF, an incomplete
    // record, unexpected plaintext or a reply that would block.
    internal bool Quiet()
    {
        if (_tls?.HasPendingData == true) return false;
        var socket = _client.Client;
        int fd = socket.Enter(out var used);
        if (fd < 0) return false;
        Span<byte> probe = stackalloc byte[1];
        bool quiet = false;
        _network.ProbeFd = fd;
        for (int i = 0; i <= 8; i++)
        {
            var status = SocketNative.ReceiveOnce(fd, probe, SocketFlags.Peek, out int n, null);
            if (status == SocketError.WouldBlock)
            {
                quiet = _tls == null || _tls.HandshakeBufferEmpty;
                break;
            }
            if (status != SocketError.Success || n == 0 || _tls == null || i == 8 || !_tls.ReadControl())
                break;
        }
        _network.ProbeFd = -1;
        socket.Leave(used);
        return quiet;
    }

    void Flush()
    {
        _output.FlushAsync().GetAwaiter().GetResult();
        if (_network.Error != SocketError.Success) throw new HttpRequestException("HTTP write failed.");
    }

    internal HttpResponseMessage Exchange(Endpoint endpoint, string method, string headers,
        byte[] body, int limit, StreamLease lease, int remaining,
        IDecompression decoding, CancellationToken token, out bool reusable)
    {
        string length = body != null || method == "POST" || method == "PUT" || method == "PATCH"
            ? "Content-Length: " + (body?.Length ?? 0) + "\r\n" : "";
        string head = method + " " + endpoint.Path + " HTTP/1.1\r\nHost: " + endpoint.Authority +
            "\r\n" + headers + length + "\r\n";
        var output = _output;
        // The writer retains free segments for the life of the connection.
        // Never request a differently sized segment for each header length.
        var text = head.AsSpan();
        while (!text.IsEmpty)
        {
            var block = output.GetSpan();
            int count = Math.Min(text.Length, block.Length);
            output.Advance(Encoding.Latin1.GetBytes(text.Slice(0, count), block));
            text = text.Slice(count);
            if (!text.IsEmpty || (count == block.Length && body?.Length > 0)) Flush();
        }
        int offset = 0;
        while (body != null && offset < body.Length)
        {
            var block = output.GetSpan();
            int count = Math.Min(body.Length - offset, block.Length);
            body.AsSpan(offset, count).CopyTo(block);
            output.Advance(count);
            offset += count;
            if (offset < body.Length) Flush();
        }
        Flush();
        var parser = new ResponseReader(_input, limit, _line);
        HttpResponseMessage response = parser.Read(method, lease, this, endpoint, remaining, decoding, token);
        if (_network.Error != SocketError.Success) throw new HttpRequestException("HTTP read failed.");
        reusable = parser.CanReuse;
        return response;
    }
}

// The request target is already escaped. Split off the fragment before
// sending, and never allow userinfo or control characters in the authority.
internal sealed partial class Endpoint
{
    internal readonly bool Secure;
    internal readonly string Authority, Host, Path;
    internal readonly int Port;

    internal static void ValidateCharacters(string url)
    {
        foreach (char c in url) if (c <= ' ' || c > '~' || c == '\\') throw Invalid();
    }

    // HTTP and the WebSocket upgrade share the ASCII authority on the wire.
    // Keep all other components escaped and let the endpoint validate them.
    internal static string Address(Uri uri)
    {
        if (uri.UserInfo.Length != 0) return uri.AbsoluteUri;
        // AbsoluteUri drops the IPv6 zone. Keep it in the connection
        // address so sockets and the pool distinguish network interfaces.
        string host = uri.HostNameType switch
        {
            UriHostNameType.IPv6 => "[" + uri.DnsSafeHost + "]",
            UriHostNameType.Dns => uri.IdnHost,
            _ => uri.Host
        };
        if (host == uri.Host) return uri.AbsoluteUri;
        return uri.Scheme + "://" + host + (uri.IsDefaultPort ? "" : ":" + uri.Port.ToString()) +
            uri.PathAndQuery + uri.Fragment;
    }

    internal Endpoint(string url, bool redirect = false)
    {
        Secure = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (!Secure && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) throw Invalid();
        ValidateCharacters(url);
        int first = Secure ? 8 : 7, end = first;
        while (end < url.Length && url[end] != '/' && url[end] != '?' && url[end] != '#') end++;
        Authority = url.Substring(first, end - first);
        int hash = url.IndexOf('#', end);
        Path = url.Substring(end, (hash < 0 ? url.Length : hash) - end);
        if (!Path.StartsWith('/')) Path = "/" + Path;
        if (redirect) Path = RemoveDotSegments(EscapePercents(Path));
        int colon;
        if (Authority.StartsWith('['))
        {
            int close = Authority.IndexOf(']');
            if (close <= 1) throw Invalid();
            Host = Authority.Substring(1, close - 1);
            if (!IPAddress.TryParse(Host, out var ip) || ip.AddressFamily != AddressFamily.InterNetworkV6)
                throw Invalid();
            colon = close + 1;
        }
        else
        {
            colon = Authority.IndexOf(':');
            if (colon < 0) colon = Authority.Length;
            Host = Authority.Substring(0, colon);
            if (Host.Length == 0) throw Invalid();
            foreach (char c in Host)
                if (!char.IsAsciiLetterOrDigit(c) && c != '.' && c != '-') throw Invalid();
        }
        Port = Secure ? 443 : 80;
        if (colon < Authority.Length)
        {
            if (Authority[colon] != ':') throw Invalid();
            Port = 0;
            for (int i = colon + 1; i < Authority.Length; i++)
            {
                char c = Authority[i];
                if (!char.IsAsciiDigit(c)) throw Invalid();
                Port = Port * 10 + c - '0';
                if (Port > 65535) throw Invalid();
            }
            if (Port == 0) throw Invalid();
        }
    }

    static ArgumentException Invalid() => new ArgumentException("Expected an absolute, escaped HTTP or HTTPS URL.");
}

internal sealed class ResponseReader(PipeReader input, int limit, byte[] lineBuffer)
    : HttpInput(input, limit, lineBuffer)
{
    internal bool CanReuse { get; private set; }

    static bool Persistent(string value)
    {
        foreach (string part in value.Split(','))
        {
            string option = part.Trim(' ', '\t');
            if (!Headers.HttpHeaders.Token(option) ||
                option.Equals("close", StringComparison.OrdinalIgnoreCase) ||
                option.Equals("upgrade", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    protected override Exception Invalid() => new HttpRequestException("Invalid or incomplete HTTP response.");
    protected override Exception Incomplete() => Invalid();
    protected override Exception TooLarge() => new HttpRequestException("HTTP response exceeds the configured limit.");

    string HeaderLine() => Encoding.Latin1.GetString(Line());

    long Decimal(string value)
    {
        if (value.Length == 0) throw Invalid();
        long n = 0;
        foreach (char c in value)
        {
            if (!char.IsAsciiDigit(c) || n > (long.MaxValue - (c - '0')) / 10) throw Invalid();
            n = n * 10 + (c - '0');
        }
        return n;
    }

    long _remaining;
    bool _chunked;
    IDecodedBody _decoder;
    bool WireComplete => _chunked ? Finished : _remaining == 0;
    internal bool Complete => _decoder?.Finished ?? WireComplete;

    internal int ReadBody(Span<byte> destination, CancellationToken token) =>
        _decoder == null ? ReadWire(destination) : _decoder.Decode(destination, token);

    internal int ReadWire(Span<byte> destination)
    {
        if (WireComplete) return 0;
        if (_chunked) return ReadChunk(destination);
        int size = ChunkSize.ReadSize(_remaining, destination.Length);
        int count = Data(destination.Slice(0, size), allowEof: _remaining < 0);
        if (_remaining >= 0) _remaining -= count;
        else if (count == 0) _remaining = 0;
        return count;
    }

    internal HttpResponseMessage Read(string method, StreamLease lease = null,
        HttpConnection connection = null, Endpoint origin = null, int remaining = 0,
        IDecompression decoding = null, CancellationToken token = default)
    {
        bool keep = method != "CONNECT";
        for (;;)
        {
            string status = HeaderLine();
            if (status.Length < 12 || (!status.StartsWith("HTTP/1.1 ", StringComparison.Ordinal) &&
                !status.StartsWith("HTTP/1.0 ", StringComparison.Ordinal)) ||
                (status.Length > 12 && status[12] != ' ')) throw Invalid();
            keep &= status.StartsWith("HTTP/1.1 ", StringComparison.Ordinal);
            int code = (int)Decimal(status.Substring(9, 3));
            if (code < 100 || code == 101) throw Invalid();
            var result = new HttpResponseMessage
            {
                StatusCode = (HttpStatusCode)code,
                ReasonPhrase = status.Length > 12 ? status.Substring(13) : ""
            };
            var contentHeaders = new Headers.HttpHeaders();
            long length = -1;
            bool chunked = false;
            for (;;)
            {
                string line = HeaderLine();
                if (line.Length == 0) break;
                int colon = line.IndexOf(':');
                if (colon <= 0) throw Invalid();
                string name = line.Substring(0, colon);
                if (!Headers.HttpHeaders.Token(name)) throw Invalid();
                string value = line.Substring(colon + 1).Trim(' ', '\t');
                if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase))
                    keep &= Persistent(value);
                if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    if (length >= 0 || chunked) throw Invalid();
                    length = Decimal(value);
                }
                if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                {
                    if (length >= 0 || chunked || !value.Equals("chunked", StringComparison.OrdinalIgnoreCase))
                        throw Invalid();
                    chunked = true;
                }
                if (name.StartsWith("Content-", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Last-Modified", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Expires", StringComparison.OrdinalIgnoreCase))
                    contentHeaders.Add(name, value);
                else
                    result.Headers.Add(name, value);
            }
            if (code < 200) continue;
            bool noBody = method == "HEAD" || code == 204 || code == 304;
            CanReuse = PoolBounds.Reusable(keep, noBody, length >= 0, chunked,
                code != 204 || (length < 0 && !chunked));
            // Only the final response gets a stream lease or consumes the
            // buffer budget. Close a socket with an unread redirect body.
            if (origin != null && RedirectPolicy.Follow(code, remaining) &&
                origin.RedirectTo(result.Headers) is { } next)
            {
                result.Redirect = next;
                CanReuse &= noBody || length == 0;
                return result;
            }

            bool empty = noBody || length == 0;
            _remaining = length;
            _chunked = chunked;
            _decoder = decoding?.Open(this, contentHeaders, empty);
            Decoding = _decoder != null;
            if (lease != null && !empty)
            {
                Streaming = true;
                lease.Attach(connection, this);
                lease.Headers = contentHeaders;
                result.Content = lease;
            }
            else
            {
                byte[] body = empty ? Array.Empty<byte>() :
                    _decoder != null ? _decoder.Buffer(Budget, token) : Body(length, chunked);
                result.Content = new ByteArrayContent(body) { Headers = contentHeaders };
            }
            return result;
        }
    }

    byte[] Body(long length, bool chunked)
    {
        if (length > Budget) throw TooLarge();
        if (length >= 0)
        {
            byte[] bytes = new byte[(int)length];
            int n = 0;
            while (n < bytes.Length) n += Data(bytes.AsSpan(n));
            return bytes;
        }

        if (chunked) return ReadChunks();

        var body = new BodyBlocks();
        while (true)
        {
            int n = Data(body.ReadSpan(Budget), allowEof: true);
            if (n == 0) break;
            if (n > Budget - body.Length) throw TooLarge();
            body.Advance(n);
        }
        return body.ToArray();
    }
}
