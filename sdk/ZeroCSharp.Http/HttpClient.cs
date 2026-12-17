using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace System.Net.Http;

public enum HttpCompletionOption { ResponseContentRead, ResponseHeadersRead }

public sealed class HttpClient : IDisposable
{
    readonly SocketsHttpHandler _handler;
    readonly bool _disposeHandler;
    bool _disposed;

    public HttpClient()
    {
        if (!OperatingSystem.IsWasi()) _handler = new SocketsHttpHandler();
        _disposeHandler = true;
    }

    public HttpClient(SocketsHttpHandler handler, bool disposeHandler = true)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        _disposeHandler = disposeHandler;
    }

    long _limit = 16 * 1024 * 1024;
    TimeSpan _timeout = TimeSpan.FromSeconds(100);

    public HttpHeaders DefaultRequestHeaders { get; } = new();
    public long MaxResponseContentBufferSize
    {
        get => _limit;
        set => _limit = value > 0 && value <= int.MaxValue ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    public TimeSpan Timeout
    {
        get => _timeout;
        set => _timeout = value.TotalMilliseconds >= 1 && value.TotalMilliseconds <= int.MaxValue
            ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    // Fetch reports timeouts, CORS failures and response size limits
    // through the same failure result.
    const string FetchError = "Fetch failed or exceeded the configured limit.";

    public bool TrySend(HttpRequestMessage request, out HttpResponseMessage response, out string error)
    {
        if (OperatingSystem.IsWasi())
        {
            response = SendCore(request, null);
            error = response == null ? FetchError : null;
            return response != null;
        }
        Exception failure = Catch.Run(() => Send(request), out response);
        error = failure?.Message;
        return failure == null;
    }

    public HttpResponseMessage Send(HttpRequestMessage request) =>
        SendCore(request, null) ?? throw new HttpRequestException(FetchError);

    public HttpResponseMessage Send(HttpRequestMessage request, HttpCompletionOption completionOption)
    {
        if (completionOption == HttpCompletionOption.ResponseContentRead) return Send(request);
        if (completionOption != HttpCompletionOption.ResponseHeadersRead)
            throw new ArgumentOutOfRangeException(nameof(completionOption));
        if (OperatingSystem.IsWasi()) return Send(request);
        return SendCore(request, new StreamingContent(_handler, (int)_limit));
    }

    HttpResponseMessage SendCore(HttpRequestMessage request, StreamLease lease)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(HttpClient));
        ArgumentNullException.ThrowIfNull(request);
        string url = request.RequestUri;
        Endpoint endpoint = null;
        if (OperatingSystem.IsWasi() && url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal))
            Endpoint.ValidateCharacters(url);
        else
            endpoint = new Endpoint(url);
        string method = request.Method.WireName;
        if ((method == "GET" || method == "HEAD") && request.Content != null)
            throw new InvalidOperationException("GET and HEAD cannot have a body.");
        var fields = new StringBuilder();
        DefaultRequestHeaders.AppendTo(fields, request.Headers);
        request.Headers.AppendTo(fields);
        request.Content?.Headers.AppendTo(fields);
        // Fetch owns cookies and accepts page-relative URLs without an endpoint.
        var cookies = OperatingSystem.IsWasi() ? null : _handler.Cookies;
        string site = request.TopLevelSite;
        if (cookies != null)
        {
            // Validate the site before opening a socket, even when an
            // explicit Cookie field takes precedence for this request.
            string value = cookies.Header(endpoint, site);
            if (value.Length != 0 && !request.Headers.Contains("Cookie") &&
                !DefaultRequestHeaders.Contains("Cookie") && request.Content?.Headers.Contains("Cookie") != true)
                fields.Append("Cookie: ").Append(value).Append("\r\n");
        }
        string headers = fields.ToString();
        byte[] body = request.Content?.Bytes;
        int limit = (int)_limit, timeout = (int)_timeout.TotalMilliseconds;

        // IsWasi is a build-time constant. Only one transport is linked.
        if (OperatingSystem.IsWasi())
            return Browser.Send(url, method, headers, body, limit, timeout);
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() ||
            OperatingSystem.IsWindows() || OperatingSystem.IsAndroid())
        {
            Exception failure = Catch.Run(() => _handler.Send(endpoint, method, headers, body, limit, timeout, lease),
                out HttpResponseMessage response);
            if (failure == null)
            {
                if (cookies != null && response.Headers.TryGetValues("Set-Cookie", out var values))
                    foreach (string value in values) cookies.Store(endpoint, value, site);
                return response;
            }
            if (failure is Sockets.SocketException or IOException)
                throw new HttpRequestException(failure.Message);
            throw failure;
        }
        throw new PlatformNotSupportedException("HTTP needs sockets or a WebAssembly Fetch host.");
    }

    public string GetString(string requestUri) =>
        Get(requestUri).EnsureSuccessStatusCode().Content.ReadAsString();

    public byte[] GetByteArray(string requestUri) =>
        Get(requestUri).EnsureSuccessStatusCode().Content.Bytes;

    public Stream GetStream(string requestUri)
    {
        var response = Get(requestUri, HttpCompletionOption.ResponseHeadersRead);
        if (!response.IsSuccessStatusCode)
        {
            response.Dispose();
            response.EnsureSuccessStatusCode();
        }
        return response.Content.ReadAsStream();
    }

    // A new fiber starts with its own allocator. Responses, stream leases
    // and buffered results belong to the request scope that awaits them.
    internal static Task<T> RunInCallerScope<T>(Func<T> work)
    {
        var home = CollectionHome.Here();
        return Task.Run(() =>
        {
            using var scope = home.Enter();
            return work();
        });
    }

    public Task<Stream> GetStreamAsync(string requestUri) =>
        OperatingSystem.IsWasi() ? Task.FromResult(GetStream(requestUri)) : RunInCallerScope(() => GetStream(requestUri));

    public HttpResponseMessage Get(string requestUri) => Send(new HttpRequestMessage(HttpMethod.Get, requestUri));

    public HttpResponseMessage Get(string requestUri, HttpCompletionOption completionOption) =>
        Send(new HttpRequestMessage(HttpMethod.Get, requestUri), completionOption);

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request) =>
        SendAsync(request, HttpCompletionOption.ResponseContentRead);

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, HttpCompletionOption completionOption) =>
        OperatingSystem.IsWasi() ? Task.FromResult(Send(request, completionOption)) :
            RunInCallerScope(() => Send(request, completionOption));

    public Task<HttpResponseMessage> GetAsync(string requestUri) => SendAsync(new HttpRequestMessage(HttpMethod.Get, requestUri));

    public Task<HttpResponseMessage> GetAsync(string requestUri, HttpCompletionOption completionOption) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, requestUri), completionOption);

    public Task<HttpResponseMessage> DeleteAsync(string requestUri) => SendAsync(new HttpRequestMessage(HttpMethod.Delete, requestUri));

    public Task<HttpResponseMessage> PostAsync(string requestUri, HttpContent content) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, requestUri) { Content = content });

    public Task<HttpResponseMessage> PutAsync(string requestUri, HttpContent content) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Put, requestUri) { Content = content });

    public Task<string> GetStringAsync(string requestUri) =>
        OperatingSystem.IsWasi() ? Task.FromResult(GetString(requestUri)) : RunInCallerScope(() => GetString(requestUri));

    public Task<byte[]> GetByteArrayAsync(string requestUri) =>
        OperatingSystem.IsWasi() ? Task.FromResult(GetByteArray(requestUri)) : RunInCallerScope(() => GetByteArray(requestUri));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!OperatingSystem.IsWasi() && _disposeHandler) _handler.Dispose();
    }
}

// JS Promise Integration suspends the calling WASM stack during Fetch.
// Only one stack can enter a page module. The host releases the buffered
// reply as soon as Copy returns, before any user code can run again.
internal static class Browser
{
    [DllImport("zero-http", EntryPoint = "send"), WasmImportLinkage]
    static unsafe extern int Fetch(char* url, int urlLength, char* method, int methodLength,
        char* headers, int headerLength, byte* body, int bodyLength, int limit, int timeout);

    [DllImport("zero-http", EntryPoint = "copy"), WasmImportLinkage]
    static unsafe extern void Copy(byte* reply);

    internal static HttpResponseMessage Send(string url, string method, string headers, byte[] body, int limit, int timeout)
    {
        byte[] reply;
        unsafe
        {
            // SAFETY: JS copies the request before awaiting, and writes exactly
            // the returned number of bytes into the pinned response array.
            int length;
            fixed (char* u = url, m = method, h = headers)
            fixed (byte* b = body)
                length = Fetch(u, url.Length, m, method.Length, h, headers.Length, b, body?.Length ?? -1, limit, timeout);
            if (length < 0 || length > (long)limit + 65536) return null;
            reply = new byte[length];
            fixed (byte* p = reply) Copy(p);
        }
        var input = PipeReader.Create(new ReadOnlySequence<byte>(reply));
        var response = new ResponseReader(input, limit, new byte[HttpInput.MaxLine]).Read(method);
        input.Complete();
        return response;
    }
}
