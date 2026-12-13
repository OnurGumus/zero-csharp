using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Microsoft.AspNetCore.Http;

/// <summary>Request data is valid until the handler returns.</summary>
public sealed class HttpContext
{
    internal HttpContext(HttpRequest request) => Request = request;
    public HttpRequest Request { get; }
    public HttpResponse Response { get; } = new();
}

public sealed class HttpRequest
{
    internal HttpRequest(string method, string target, string path)
    {
        Method = method;
        RawTarget = target;
        Path = path;
    }

    public string Method { get; }
    public string RawTarget { get; }
    public string Path { get; }
    public Dictionary<string, string> RouteValues { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Query { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal byte[] Bytes;
    public int ContentLength => Bytes.Length;
    public Stream Body { get; internal set; }
    public string ReadAsString() => Encoding.UTF8.GetString(Bytes);

    public T ReadFromJson<T>(JsonTypeInfo<T> typeInfo)
    {
        Exception error = Catch.Run(() => JsonSerializer.Deserialize(Bytes.AsSpan(), typeInfo), out T value);
        if (error is JsonException) throw new BadRequest(400);
        if (error != null) throw error;
        return value;
    }
}

public sealed class HttpResponse
{
    public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public interface IResult
{
    int StatusCode { get; }
    string ContentType { get; }
    byte[] Content { get; }
}

public static class Results
{
    sealed class Reply(int status, string type, byte[] content) : IResult
    {
        public int StatusCode => status;
        public string ContentType => type;
        public byte[] Content => content;
    }

    public static IResult Text(string content, string contentType = "text/plain; charset=utf-8",
        int statusCode = 200) => new Reply(statusCode, contentType, Encoding.UTF8.GetBytes(content));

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
