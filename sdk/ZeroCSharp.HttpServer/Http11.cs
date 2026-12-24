using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;

namespace Microsoft.AspNetCore.Http;

// One reader per connection. Each parse consumes exactly one message.
internal static class Http11
{
    internal const int MaxHeaders = 16 * 1024;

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
        if (words.Length != 3 || !HttpHeaders.Token(words[0]) || !words[1].StartsWith('/'))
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
    internal static bool ValidHost(string host)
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

    // NetworkStream's synchronous Read yields the worker fiber. The pipe
    // owns the blocks across requests, including any bytes read ahead.
    internal sealed class Connection : BodyStream, IWebSocketDeadline
    {
        readonly CollectionHome _home = CollectionHome.Here();
        byte[] _chunkLine;
        long _started;
        public override bool CanRead => true;
        readonly int _timeout;
        internal readonly NetworkStream Stream;
        internal readonly StreamReaderPipe Input;
        internal bool ReadingHeaders, Stopping, DisableReuse;
        bool _timedOut;
        internal int Failed; // the status of a body read that failed
        internal long IdleSince = -1;
        internal IWebSocketUpgrade Upgrade;
        internal Action CancelStream;
        internal HttpContext Observed;
        public void Disconnected() => Observed?.Disconnected();
        internal int Timeout => _timeout;

        internal void Stop()
        {
            Stopping = true;
            if (ReadingHeaders) Stream.Socket.Close();
            else if (Upgrade != null) Upgrade.Stop();
            else
            {
                CancelStream?.Invoke();
                if (Observed?.Request.Body is RequestBody { Finished: false }) Stream.Socket.Close();
            }
            Disconnected();
        }

        internal Connection(NetworkStream stream, int timeout)
        {
            Stream = stream;
            _timeout = timeout;
            Input = new StreamReaderPipe(this, new StreamPipeReaderOptions());
        }

        // Fixed-length uploads never need a line buffer. The first chunked
        // request may run in a shorter-lived scope than the connection.
        internal byte[] ChunkLine()
        {
            if (_chunkLine != null) return _chunkLine;
            using var home = _home.Enter();
            return _chunkLine = new byte[HttpInput.MaxLine];
        }

        public void BeginRequest() => _started = Clock.Monotonic;
        public int Remaining() => HttpTimeout.RemainingMilliseconds(
            _timeout, (Clock.Monotonic - _started) / 1_000_000);

        public override int Read(Span<byte> buffer)
        {
            int remaining = Remaining();
            if (remaining == 0) throw Fail(408);
            Stream.ReadTimeout = remaining;
            int n = Stream.Read(buffer);
            if (n == 0)
            {
                // A client that stalls its upload is still there for a reply.
                _timedOut = Stream.Error == SocketError.TimedOut;
                if (_timedOut) Stream.Error = SocketError.Success;
                else Disconnected();
            }
            if (n != 0 && Remaining() == 0) throw Fail(408);
            return n;
        }

        // A handler can catch a failed read and go on. Nothing after it on
        // the connection can be read, but the client can still leave.
        internal BadRequest Fail(int status)
        {
            Failed = status;
            DisableReuse = true;
            Observed?.BodyRead();
            return new BadRequest(status);
        }

        internal BadRequest Incomplete() =>
            Fail(_timedOut ? 408 : 400);
    }

    internal sealed class Upload(Connection connection, int limit)
        : HttpInput(connection.Input, limit, connection.ChunkLine())
    {
        protected override Exception Invalid() => connection.Fail(400);
        protected override Exception Incomplete() => connection.Incomplete();
        protected override Exception TooLarge() => connection.Fail(413);
    }

    internal sealed class RequestBody(Connection connection, int length, Upload chunks) : BodyStream
    {
        public override bool CanRead => true;
        int _remaining = length;
        // The disconnect watcher leaves the pipe alone during a read.
        internal bool Reading;
        // Where the upload goes on after a failed read isn't known.
        void CheckFailed()
        {
            if (connection.Failed != 0 && !Finished) throw new BadRequest(connection.Failed);
        }

        internal bool Finished => chunks?.Finished ?? _remaining == 0;

        internal byte[] ReadRemaining()
        {
            CheckFailed();
            if (chunks != null)
            {
                Reading = true;
                var result = chunks.ReadChunks();
                Reading = false;
                connection.Observed?.BodyRead();
                return result;
            }
            // ContentLength describes the original upload. Body may have
            // already delivered part or all of it to the handler.
            var bytes = new byte[_remaining];
            ReadExactly(bytes);
            return bytes;
        }

        public override int Read(Span<byte> destination)
        {
            CheckFailed();
            if (chunks != null)
            {
                Reading = true;
                int count = chunks.ReadChunk(destination);
                Reading = false;
                connection.Observed?.BodyRead();
                return count;
            }
            if (_remaining == 0 || destination.IsEmpty) return 0;
            var input = connection.Input;
            Reading = true;
            var data = input.ReadAsync().Result.Buffer;
            if (data.IsEmpty) throw connection.Incomplete();
            // Never consume or mark examined any byte of the next request.
            int take = RequestLimits.BufferedBody(checked((int)data.Length), 0,
                Math.Min(_remaining, destination.Length));
            var body = data.Slice(0, take);
            body.CopyTo(destination);
            input.AdvanceTo(body.End);
            _remaining -= take;
            Reading = false;
            connection.Observed?.BodyRead();
            return take;
        }
    }

    static string[] ReadHeaders(Connection connection, bool reused)
    {
        var input = connection.Input;
        int scanned = 0;
        while (true)
        {
            var read = input.ReadAsync().Result;
            var data = read.Buffer;
            if (read.IsCompleted && data.IsEmpty && reused)
            {
                input.AdvanceTo(data.End);
                return null; // peer closed or idle timeout between requests
            }
            var scan = new SequenceReader<byte>(data);
            scan.Advance(scanned);
            if (scan.TryReadTo(out ReadOnlySequence<byte> _, "\r\n\r\n"u8))
            {
                if (scan.Consumed > MaxHeaders) throw new BadRequest(431);
                var header = data.Slice(0, scan.Consumed - 4);
                string text = header.IsSingleSegment ? Encoding.Latin1.GetString(header.FirstSpan)
                    : Encoding.Latin1.GetString(header.ToArray());
                input.AdvanceTo(scan.Position);
                return text.Split("\r\n", 102);
            }
            if (data.Length >= MaxHeaders) throw new BadRequest(431);
            if (read.IsCompleted) throw connection.Incomplete();
            // Only the last three examined bytes could start a split CRLFCRLF.
            scanned = Math.Max(0, (int)data.Length - 3);
            input.AdvanceTo(data.Start, data.End);
        }
    }

    static bool Persistent(bool http11, HttpRequest request)
    {
        if (!http11) return false;
        if (!request.Headers.TryGetValue("Connection", out string value)) return true;
        foreach (string option in value.Split(','))
        {
            string name = option.Trim(' ', '\t');
            if (!HttpHeaders.Token(name) || name.Equals("close", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    internal static HttpRequest ReadRequest(Connection connection, int limit, bool streaming, bool reused)
    {
        connection.BeginRequest();
        string[] lines = ReadHeaders(connection, reused);
        if (lines == null) return null;
        if (lines.Length > 101) throw new BadRequest(431);
        var request = RequestLine(lines[0], out bool requireHost);
        var fields = request.Headers;
        Dictionary<string, StringBuilder> repeated = null;
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0) throw new BadRequest(400);
            string name = lines[i].Substring(0, colon);
            string value = lines[i].Substring(colon + 1).Trim(' ', '\t');
            if (!HttpHeaders.Token(name) || !FieldValue(value)) throw new BadRequest(400);
            if (fields.TryAdd(name, value)) continue;
            // A proxy that reads these differently would disagree about where
            // the request ends, or which site it's for.
            if (name.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                throw new BadRequest(400);
            // Joined in order, without the empty ones, as in ASP.NET Core.
            repeated ??= new(StringComparer.OrdinalIgnoreCase);
            if (!repeated.TryGetValue(name, out var values))
                repeated.Add(name, values = new StringBuilder().Append(fields[name]));
            if (value.Length == 0) continue;
            // RequestCookies splits at semicolons (RFC 9113 section 8.2.3).
            if (values.Length != 0)
                values.Append(name.Equals("Cookie", StringComparison.OrdinalIgnoreCase) ? "; " : ",");
            values.Append(value);
        }
        if (repeated != null)
            foreach (var field in repeated) fields[field.Key] = field.Value.ToString();
        if (fields.TryGetValue("Host", out string host) ? !ValidHost(host) : requireHost)
            throw new BadRequest(400);
        bool chunked = fields.TryGetValue("Transfer-Encoding", out string coding);
        if (chunked && (!requireHost || fields.ContainsKey("Content-Length") ||
            !coding.Equals("chunked", StringComparison.OrdinalIgnoreCase))) throw new BadRequest(400);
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

        request.KeepAlive = Persistent(requireHost, request);
        if (size != null) request.ContentLength = length;
        if (chunked || length != 0)
        {
            request.Body = new RequestBody(connection, length, chunked ? new Upload(connection, limit) : null);
            if (streaming) return request;
            request.Buffered();
        }
        else request.Bytes = Array.Empty<byte>();
        request.Body = new MemoryStream(request.Bytes, false);
        return request;
    }

    [NoAlloc, NoLock]
    static string Reason(int code) => code switch
    {
        200 => "OK", 201 => "Created", 202 => "Accepted", 204 => "No Content",
        304 => "Not Modified", 400 => "Bad Request", 401 => "Unauthorized",
        403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed",
        408 => "Request Timeout", 413 => "Content Too Large", 417 => "Expectation Failed",
        431 => "Request Header Fields Too Large", 500 => "Internal Server Error",
        503 => "Service Unavailable", _ => ""
    };

    static bool Reserved(string name) =>
        name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Connection", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase);

    internal static void AppendFields(StringBuilder head, HttpResponse response, bool upgrade)
    {
        foreach (var field in response.Headers)
        {
            string name = field.Key;
            if (!HttpHeaders.Token(name) || !FieldValue(field.Value) || Reserved(name) ||
                upgrade && (name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Sec-WebSocket-", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Invalid HTTP response header.");
            head.Append(name).Append(": ").Append(field.Value).Append("\r\n");
        }
        response.WriteCookies(head);
    }

    internal static void Write(NetworkStream stream, HttpContext context, IResult result)
    {
        byte[] body = result.Content ?? throw new InvalidOperationException("Invalid HTTP response.");
        if (WriteHeaders(stream, context, result.StatusCode, result.ContentType, body.Length))
            stream.Write(body);
        if (stream.Error != SocketError.Success) context?.Disconnected();
    }

    // A persistent response needs its own boundary. Fixed replies have
    // Content-Length, and streaming replies end with a zero chunk.
    internal static bool WriteHeaders(NetworkStream stream, HttpContext context, int code, string type, int length)
    {
        if (code < 200 || code > 599 || (type != null && !FieldValue(type)))
            throw new InvalidOperationException("Invalid HTTP response.");
        var head = new StringBuilder();
        bool keep = context?.Request.KeepAlive == true && !context.Response.Connection.DisableReuse;
        head.Append("HTTP/1.1 ").Append(code).Append(' ').Append(Reason(code))
            .Append(keep ? "\r\nConnection: keep-alive\r\n" : "\r\nConnection: close\r\n");
        if (context != null) AppendFields(head, context.Response, false);
        bool content = code != 204 && code != 304 && code != 205;
        if (content)
        {
            if (type != null) head.Append("Content-Type: ").Append(type).Append("\r\n");
            if (length >= 0) head.Append("Content-Length: ").Append(length).Append("\r\n");
            else if (keep && context.Request.Method != "HEAD")
            {
                head.Append("Transfer-Encoding: chunked\r\n");
                context.Response.Chunked = true;
            }
        }
        else if (code == 205) head.Append("Content-Length: 0\r\n");
        byte[] headers = Encoding.Latin1.GetBytes(head.Append("\r\n").ToString());
        if (context != null) context.Response.HasStarted = true;
        stream.Write(headers);
        return content && context?.Request.Method != "HEAD" && stream.Error == SocketError.Success;
    }
}
