using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Microsoft.AspNetCore.Http;

// One origin-form request per connection. Read in blocks and preserve any
// body bytes returned by the same read as the header terminator.
internal static class Http11
{
    const int MaxHeaders = 16 * 1024;

    [NoAlloc, NoLock]
    internal static bool Token(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        foreach (char c in name)
            if (!char.IsAsciiLetterOrDigit(c) && "!#$%&'*+-.^_`|~".IndexOf(c) < 0) return false;
        return true;
    }

    [NoAlloc, NoLock]
    static bool FieldValue(string value)
    {
        if (value == null) return false;
        foreach (char c in value)
            if ((c < 32 && c != '\t') || c == 127 || c > 255) return false;
        return true;
    }

    static int Hex(char c) =>
        char.IsAsciiDigit(c) ? c - '0' :
        (c | 32) >= 'a' && (c | 32) <= 'f' ? (c | 32) - 'a' + 10 : throw new BadRequest(400);

    static string Decode(string text, bool query)
    {
        if (text.IndexOf('%') < 0 && (!query || text.IndexOf('+') < 0)) return text;
        byte[] bytes = new byte[text.Length];
        int n = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '%')
            {
                if (i + 2 >= text.Length) throw new BadRequest(400);
                int b = Hex(text[i + 1]) * 16 + Hex(text[i + 2]);
                if (b == 0) throw new BadRequest(400);
                // Decoding %2F before routing would change the segment count.
                if (!query && b == '/') bytes[n++] = (byte)'%';
                else
                {
                    bytes[n++] = (byte)b;
                    i += 2;
                }
            }
            else bytes[n++] = query && c == '+' ? (byte)' ' : (byte)c;
        }
        return Encoding.UTF8.GetString(bytes, 0, n);
    }

    static HttpRequest RequestLine(string line, out bool requireHost)
    {
        string[] words = line.Split(' ', 3);
        if (words.Length != 3 || !Token(words[0]) || !words[1].StartsWith('/'))
            throw new BadRequest(400);
        requireHost = words[2] == "HTTP/1.1";
        if (!requireHost && words[2] != "HTTP/1.0") throw new BadRequest(400);
        string target = words[1];
        foreach (char c in target)
            if (c <= ' ' || c > '~' || c == '#' || c == '\\') throw new BadRequest(400);

        int q = target.IndexOf('?');
        var request = new HttpRequest(words[0], target, Decode(q < 0 ? target : target.Substring(0, q), false));
        if (q >= 0)
        {
            foreach (string pair in target.Substring(q + 1).Split('&'))
            {
                if (pair.Length == 0) continue;
                int eq = pair.IndexOf('=');
                string key = Decode(eq < 0 ? pair : pair.Substring(0, eq), true);
                request.Query[key] = eq < 0 ? "" : Decode(pair.Substring(eq + 1), true);
            }
        }
        return request;
    }

    // Accept an ASCII host name or a bracketed IPv6 address, optionally
    // followed by a decimal port. Never resolve a name while parsing it.
    static bool ValidHost(string host)
    {
        if (host.Length == 0) return false;
        int end = 0;
        if (host[0] == '[')
        {
            int close = host.IndexOf(']');
            if (close <= 1 || !IPAddress.TryParse(host.Substring(1, close - 1), out var address)
                || address.AddressFamily != AddressFamily.InterNetworkV6) return false;
            end = close + 1;
        }
        else
        {
            while (end < host.Length && host[end] != ':')
            {
                char c = host[end++];
                if (!char.IsAsciiLetterOrDigit(c) && c != '-' && c != '.' && c != '_') return false;
            }
            if (end == 0) return false;
        }
        if (end == host.Length) return true;
        if (host[end] != ':' || end + 1 == host.Length) return false;
        int port = 0;
        for (int i = end + 1; i < host.Length; i++)
        {
            port = RequestLimits.AppendPortDigit(port, host[i]);
            if (port < 0) return false;
        }
        return true;
    }

    // Headers and body share one deadline, even across partial reads.
    readonly struct RequestReader(NetworkStream stream, int timeout)
    {
        readonly long _started = Clock.Monotonic;

        int Remaining() => RequestLimits.RemainingMilliseconds(
            timeout, (Clock.Monotonic - _started) / 1_000_000);

        internal int Read(byte[] buffer, int offset)
        {
            int remaining = Remaining();
            if (remaining == 0) throw new BadRequest(408);
            stream.ReadTimeout = remaining;
            int n = stream.Read(buffer, offset, buffer.Length - offset);
            if (Remaining() == 0) throw new BadRequest(408);
            if (n == 0) throw new BadRequest(stream.Error == SocketError.TimedOut ? 408 : 400);
            return n;
        }
    }

    [NoAlloc, NoLock]
    static int HeaderEnd(byte[] buffer, int previous, int used)
    {
        // The terminator can straddle two reads.
        for (int i = Math.Max(previous, 3); i < used; i++)
            if (buffer[i - 3] == 13 && buffer[i - 2] == 10 && buffer[i - 1] == 13 && buffer[i] == 10)
                return i + 1;
        return 0;
    }

    internal static HttpRequest ReadRequest(NetworkStream stream, int limit, int timeout)
    {
        var reader = new RequestReader(stream, timeout);
        byte[] buffer = new byte[MaxHeaders];
        int used = 0, start = 0;
        while (start == 0)
        {
            if (used == buffer.Length) throw new BadRequest(431);
            int previous = used;
            used += reader.Read(buffer, used);
            start = HeaderEnd(buffer, previous, used);
        }
        string[] lines = Encoding.Latin1.GetString(buffer, 0, start - 4).Split("\r\n", 102);
        if (lines.Length > 101) throw new BadRequest(431);
        var request = RequestLine(lines[0], out bool requireHost);
        var fields = request.Headers;
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0) throw new BadRequest(400);
            string name = lines[i].Substring(0, colon);
            string value = lines[i].Substring(colon + 1).Trim(' ', '\t');
            if (!Token(name) || !FieldValue(value) || !fields.TryAdd(name, value))
                throw new BadRequest(400);
        }
        if (fields.TryGetValue("Host", out string host) ? !ValidHost(host) : requireHost)
            throw new BadRequest(400);
        if (fields.ContainsKey("Transfer-Encoding")) throw new BadRequest(400);
        if (fields.ContainsKey("Expect")) throw new BadRequest(417);

        int length = 0;
        if (fields.TryGetValue("Content-Length", out string size))
        {
            if (size.Length == 0) throw new BadRequest(400);
            foreach (char c in size)
            {
                if (!char.IsAsciiDigit(c)) throw new BadRequest(400);
                length = RequestLimits.AppendDecimal(length, c - '0', limit);
                if (length < 0) throw new BadRequest(413);
            }
        }

        byte[] bytes = length == 0 ? Array.Empty<byte>() : new byte[length];
        int buffered = RequestLimits.BufferedBody(used, start, length);
        buffer.AsSpan(start, buffered).CopyTo(bytes);
        while (buffered < length) buffered += reader.Read(bytes, buffered);
        request.Bytes = bytes;
        request.Body = new MemoryStream(bytes, false);
        return request;
    }

    [NoAlloc, NoLock]
    static string Reason(int code) => code switch
    {
        200 => "OK", 201 => "Created", 202 => "Accepted", 204 => "No Content",
        304 => "Not Modified", 400 => "Bad Request", 401 => "Unauthorized",
        403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed",
        408 => "Request Timeout", 413 => "Content Too Large", 417 => "Expectation Failed",
        431 => "Request Header Fields Too Large", 500 => "Internal Server Error", _ => ""
    };

    static bool Reserved(string name) =>
        name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Connection", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase);

    internal static void Write(NetworkStream stream, HttpContext context, IResult result)
    {
        // Validate everything before writing the status line, so a bad
        // handler result can be replaced by one complete 500 response.
        int code = result.StatusCode;
        string type = result.ContentType;
        byte[] body = result.Content;
        if (code < 200 || code > 599 || body == null || (type != null && !FieldValue(type)))
            throw new InvalidOperationException("Invalid HTTP response.");
        var head = new StringBuilder();
        head.Append("HTTP/1.1 ").Append(code).Append(' ').Append(Reason(code))
            .Append("\r\nConnection: close\r\n");
        if (context != null)
            foreach (var field in context.Response.Headers)
            {
                if (!Token(field.Key) || !FieldValue(field.Value) || Reserved(field.Key))
                    throw new InvalidOperationException("Invalid HTTP response header.");
                head.Append(field.Key).Append(": ").Append(field.Value).Append("\r\n");
            }
        bool content = code != 204 && code != 304 && code != 205;
        if (content)
        {
            if (type != null) head.Append("Content-Type: ").Append(type).Append("\r\n");
            head.Append("Content-Length: ").Append(body.Length).Append("\r\n");
        }
        stream.Write(Encoding.Latin1.GetBytes(head.Append("\r\n").ToString()));
        if (content && context?.Request.Method != "HEAD" && stream.Error == SocketError.Success)
            stream.Write(body);
    }
}
