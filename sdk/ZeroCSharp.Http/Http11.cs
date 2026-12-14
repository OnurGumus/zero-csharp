using System;
using System.IO;
using System.IO.Pipelines;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace System.Net.Http;

// One request per connection. Never reuse the connection if the peer
// supplies conflicting framing or ends the response early.
internal static class Http11
{
    internal static HttpResponseMessage Send(Endpoint endpoint, string method, string headers,
        byte[] body, int limit, int timeout)
    {
        using var client = new TcpClient(endpoint.Host, endpoint.Port);
        client.SendTimeout = client.ReceiveTimeout = timeout;
        NetworkStream network = client.GetStream();
        if (!endpoint.Secure)
            return Exchange(network, null, endpoint, method, headers, body, limit);

        // A throw jumps past using disposals in zero mode. Catch it here
        // so Dispose clears TLS keys and buffers before the outer socket
        // boundary handles the failure.
        var tls = new SslStream(network, true);
        Exception failure = Catch.Run(() => Exchange(network, tls, endpoint, method, headers, body, limit),
            out HttpResponseMessage response);
        tls.Dispose();
        if (failure != null) throw failure;
        return response;
    }

    static HttpResponseMessage Exchange(NetworkStream network, SslStream tls, Endpoint endpoint,
        string method, string headers, byte[] body, int limit)
    {
        if (tls != null && !tls.TryAuthenticateAsClient(new SslClientAuthenticationOptions
            { TargetHost = endpoint.Host, ApplicationProtocols = [SslApplicationProtocol.Http11] }, out string error))
            throw new HttpRequestException(error);

        Stream stream = (Stream)tls ?? network;
        string length = body != null || method == "POST" || method == "PUT" || method == "PATCH"
            ? "Content-Length: " + (body?.Length ?? 0) + "\r\n" : "";
        string head = method + " " + endpoint.Path + " HTTP/1.1\r\nHost: " + endpoint.Authority +
            "\r\nConnection: close\r\n" + headers + length + "\r\n";
        var output = PipeWriter.Create(stream, new StreamPipeWriterOptions(leaveOpen: true));
        output.Advance(Encoding.Latin1.GetBytes(head.AsSpan(), output.GetSpan(head.Length)));
        // Bound the extra storage even for large, already buffered uploads.
        int offset = 0;
        while (body != null && offset < body.Length)
        {
            var block = output.GetSpan();
            int count = Math.Min(body.Length - offset, block.Length);
            body.AsSpan(offset, count).CopyTo(block);
            output.Advance(count);
            offset += count;
            if (offset < body.Length)
            {
                output.FlushAsync().GetAwaiter().GetResult();
                if (network.Error != SocketError.Success) throw new HttpRequestException("HTTP write failed.");
            }
        }
        output.Complete();
        if (network.Error != SocketError.Success) throw new HttpRequestException("HTTP write failed.");
        var input = PipeReader.Create(stream, new StreamPipeReaderOptions(leaveOpen: true));
        HttpResponseMessage response = new ResponseReader(input, limit).Read(method);
        input.Complete();
        if (network.Error != SocketError.Success) throw new HttpRequestException("HTTP read failed.");
        return response;
    }
}

// The request target is already escaped. Split off the fragment before
// sending, and never allow userinfo or control characters in the authority.
internal sealed class Endpoint
{
    internal readonly bool Secure;
    internal readonly string Authority, Host, Path;
    internal readonly int Port;

    internal static void ValidateCharacters(string url)
    {
        foreach (char c in url) if (c <= ' ' || c > '~' || c == '\\') throw Invalid();
    }

    internal Endpoint(string url)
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

internal sealed class ResponseReader(PipeReader input, int limit) : HttpInput(input, limit)
{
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

    internal HttpResponseMessage Read(string method)
    {
        for (;;)
        {
            string status = HeaderLine();
            if (status.Length < 12 || (!status.StartsWith("HTTP/1.1 ", StringComparison.Ordinal) &&
                !status.StartsWith("HTTP/1.0 ", StringComparison.Ordinal)) ||
                (status.Length > 12 && status[12] != ' ')) throw Invalid();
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
            byte[] body = method == "HEAD" || code == 204 || code == 304
                ? Array.Empty<byte>() : Body(length, chunked);
            result.Content = new ByteArrayContent(body) { Headers = contentHeaders };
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

        using var body = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            int n = chunked ? ReadChunk(buffer) : Data(buffer, allowEof: true);
            if (n == 0) break;
            if (!chunked && n > Budget - body.Length) throw TooLarge();
            body.Write(buffer, 0, n);
        }
        return body.ToArray();
    }
}
