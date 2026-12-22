using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ZeroCSharp.Authentication")]

namespace Microsoft.AspNetCore.Http;

/// <summary>Request data is valid until the handler returns.</summary>
public sealed partial class HttpContext
{
    internal HttpContext(HttpRequest request, Http11.Connection connection)
    {
        Request = request;
        Response = new HttpResponse(this, connection);
    }
    internal Endpoint Selected;
    internal string AllowedMethods;
    internal bool Executed, Responded;
    internal bool Authorized, SessionChanged, BearerEnabled;
    internal object Sessions;
    ClaimsPrincipal _user;
    public ClaimsPrincipal User
    {
        get => _user ?? ClaimsPrincipal.Anonymous;
        internal set => _user = value;
    }
    public Endpoint GetEndpoint() => Selected;
    public HttpRequest Request { get; }
    public HttpResponse Response { get; }
    public WebSocketManager WebSockets => new(this);
}

/// <summary>Headers, query or route values by name, ignoring case. As in ASP.NET Core, a name
/// that isn't there reads as null, and setting null removes the name.</summary>
public sealed class HttpValues : Dictionary<string, string>
{
    internal HttpValues() : base(StringComparer.OrdinalIgnoreCase) { }

    public new string this[string name]
    {
        get => TryGetValue(name, out string value) ? value : null;
        set
        {
            if (value == null) Remove(name);
            else base[name] = value;
        }
    }
}

public sealed class HttpRequest : IHasCollectionHome
{
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

    internal HttpRequest(string method, string target, string path)
    {
        Method = method;
        RawTarget = target;
        Path = path;
    }

    public string Method { get; }
    public string RawTarget { get; }
    public string Path { get; }
    public HttpValues RouteValues { get; } = new();
    public HttpValues Query { get; } = new();
    public HttpValues Headers { get; } = new();
    RequestCookies _cookies;
    public RequestCookies Cookies
    {
        get
        {
            if (_cookies != null) return _cookies;
            using var home = _home.Enter();
            Headers.TryGetValue("Cookie", out string header);
            return _cookies = new RequestCookies(header);
        }
    }
    internal bool KeepAlive;
    internal byte[] Bytes;
    /// <summary>The declared byte length, or null when the field is absent.</summary>
    public long? ContentLength { get; internal set; }
    public Stream Body { get; internal set; }
    PipeReader _reader;
    // A handler may first ask for an adapter inside a temporary scope.
    // Keep it and its reusable segments in the request's own scope.
    public PipeReader BodyReader
    {
        get
        {
            if (_reader != null) return _reader;
            using var home = _home.Enter();
            return _reader = PipeReader.Create(Body, new StreamPipeReaderOptions(leaveOpen: true));
        }
    }

    internal byte[] Buffered()
    {
        if (Bytes != null) return Bytes;
        if (_reader != null) throw new InvalidOperationException("Already reading the request through BodyReader.");
        using (_home.Enter()) return Bytes = ((Http11.RequestBody)Body).ReadRemaining();
    }

    public string ReadAsString() => Encoding.UTF8.GetString(Buffered());

    public T ReadFromJson<T>(JsonTypeInfo<T> typeInfo)
    {
        Exception error = Catch.Run(() => JsonSerializer.Deserialize(Buffered().AsSpan(), typeInfo), out T value);
        if (error is JsonException) throw new BadRequest(400);
        if (error != null) throw error;
        return value;
    }
}

// HTTP request and response bodies are one-way, non-seekable streams.
internal abstract class BodyStream : Stream
{
    public override bool CanRead => false;
    public override bool CanWrite => false;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override int Read(Span<byte> buffer) => throw new NotSupportedException();
    public override void Write(ReadOnlySpan<byte> buffer) => throw new NotSupportedException();
}

public sealed class HttpResponse : IHasCollectionHome
{
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

    readonly HttpContext _context;
    internal readonly Http11.Connection Connection;
    PipeWriter _writer;
    internal HttpResponse(HttpContext context, Http11.Connection connection)
    {
        _context = context;
        Connection = connection;
    }

    public HttpValues Headers { get; } = new();
    ResponseCookies _cookies;
    public ResponseCookies Cookies
    {
        get
        {
            if (_cookies != null) return _cookies;
            using var home = _home.Enter();
            return _cookies = new ResponseCookies(this);
        }
    }
    internal void WriteCookies(StringBuilder headers) => _cookies?.WriteTo(headers);
    public bool HasStarted { get; internal set; }
    public int StatusCode { get; set; } = 200;
    public string ContentType { get; set; }
    public PipeWriter BodyWriter
    {
        get
        {
            if (_writer != null) return _writer;
            if (HasStarted) throw new InvalidOperationException("Response already started.");
            using var home = _home.Enter();
            return _writer = PipeWriter.Create(new ResponseBody(_context, Connection.Stream));
        }
    }

    /// <summary>Write UTF-8 text, starting the response on the first flush.</summary>
    public async Task WriteAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        await BodyWriter.WriteAsync(Encoding.UTF8.GetBytes(text), cancellationToken);
    }

    // Send headers even when the event source has no first item yet.
    internal Stream StartStream()
    {
        if (!CanStart) throw new InvalidOperationException("Response already in use.");
        var body = new ResponseBody(_context, Connection.Stream);
        body.Write(ReadOnlySpan<byte>.Empty);
        return body;
    }

    internal CollectionHome Home => _home;
    internal bool CanStart => !HasStarted && _writer == null;
    internal bool Chunked;
    internal void Finish()
    {
        _writer?.Complete();
        if (Chunked) Connection.Stream.Write("0\r\n\r\n"u8);
    }

    sealed class ResponseBody(HttpContext context, NetworkStream stream) : BodyStream
    {
        bool _send;
        public override bool CanWrite => true;
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            var response = context.Response;
            if (!response.HasStarted)
                _send = Http11.WriteHeaders(stream, context, response.StatusCode, response.ContentType, -1);
            if (_send && stream.Error == SocketError.Success && !buffer.IsEmpty)
            {
                if (response.Chunked)
                {
                    Span<byte> header = stackalloc byte[10]; // eight hex digits and CRLF
                    header[8] = 13;
                    header[9] = 10;
                    int start = 8;
                    for (int n = buffer.Length; n != 0; n >>= 4)
                        header[--start] = "0123456789abcdef"u8[RequestLimits.ChunkDigit(n)];
                    stream.Write(header.Slice(start));
                }
                if (stream.Error == SocketError.Success) stream.Write(buffer);
                if (response.Chunked && stream.Error == SocketError.Success) stream.Write("\r\n"u8);
            }
            if (stream.Error != SocketError.Success)
            {
                context.Disconnected();
                throw new IOException("HTTP response write failed.");
            }
        }
    }
}

public interface IResult
{
    int StatusCode { get; }
    string ContentType { get; }
    byte[] Content { get; }
}

internal interface IStreamingResult : IResult
{
    void Execute(HttpContext context);
}

public static partial class Results
{
    sealed class Reply(int status, string type, byte[] content) : IResult
    {
        public int StatusCode => status;
        public string ContentType => type;
        public byte[] Content => content;
    }

    /// <summary>Sends text as UTF-8. Null sends an empty body, as in ASP.NET Core.</summary>
    public static IResult Text(string content, string contentType = "text/plain; charset=utf-8",
        int statusCode = 200) => new Reply(statusCode, contentType, Encoding.UTF8.GetBytes(content ?? ""));

    public static IResult Bytes(byte[] contents, string contentType = "application/octet-stream") =>
        new Reply(200, contentType, contents);

    public static IResult Json<T>(T value, JsonTypeInfo<T> jsonTypeInfo, int statusCode = 200) =>
        new Reply(statusCode, "application/json; charset=utf-8",
            JsonSerializer.SerializeToUtf8Bytes(value, jsonTypeInfo));

    public static IResult StatusCode(int statusCode) => new Reply(statusCode, null, Array.Empty<byte>());
    public static IResult Ok() => StatusCode(200);
    public static IResult NoContent() => StatusCode(204);
    public static IResult BadRequest() => StatusCode(400);
    public static IResult NotFound() => StatusCode(404);
}

internal sealed class BadRequest(int status) : Exception
{
    internal int Status => status;
}
