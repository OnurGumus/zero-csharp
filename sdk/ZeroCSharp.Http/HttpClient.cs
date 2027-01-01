using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Http;

public enum HttpCompletionOption { ResponseContentRead, ResponseHeadersRead }

// Capture the budget before scheduling so time queued behind other work counts.
internal readonly struct RequestDeadline(int timeout)
{
    readonly long _start = OperatingSystem.IsWasi() ? 0 : Clock.Monotonic;
    internal int Remaining => OperatingSystem.IsWasi() ? timeout :
        HttpTimeout.RemainingMilliseconds(timeout, (Clock.Monotonic - _start) / 1_000_000);
}

public sealed class HttpClient : IDisposable, IHasCollectionHome
{
    readonly SocketsHttpHandler _handler;
    readonly bool _disposeHandler;
    bool _disposed, _started;
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
    Uri _baseAddress;

    public Uri BaseAddress
    {
        get => _baseAddress;
        set
        {
            if (value is not null && !value.IsAbsoluteUri)
                throw new ArgumentException("The base address must be an absolute URI.", nameof(value));
            if (_disposed) throw new ObjectDisposedException(nameof(HttpClient));
            if (_started) throw new InvalidOperationException(
                "This instance has already started one or more requests. Properties can only be modified before sending the first request.");
            using var home = _home.Enter();
            _baseAddress = home.Changed && value is not null
                ? new Uri(new string(value.OriginalString.AsSpan())) : value;
        }
    }

    void Prepare(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_disposed) throw new ObjectDisposedException(nameof(HttpClient));
        _started = true;
        request.Resolve(_baseAddress);
    }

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
            Prepare(request);
            response = SendCore(request, null, Deadline(), default);
            error = response == null ? FetchError : null;
            return response != null;
        }
        Exception failure = Catch.Run(() => Send(request), out response);
        error = failure?.Message;
        return failure == null;
    }

    RequestDeadline Deadline() => new((int)_timeout.TotalMilliseconds);

    // Keep the streaming implementation out of clients that only buffer.
    StreamLease Lease(HttpCompletionOption completionOption)
    {
        if (completionOption == HttpCompletionOption.ResponseContentRead) return null;
        if (completionOption != HttpCompletionOption.ResponseHeadersRead)
            throw new ArgumentOutOfRangeException(nameof(completionOption));
        return OperatingSystem.IsWasi() ? null : new StreamingContent(_handler, (int)_limit);
    }

    public HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken = default) =>
        Send(request, null, cancellationToken);

    public HttpResponseMessage Send(HttpRequestMessage request, HttpCompletionOption completionOption,
        CancellationToken cancellationToken = default) => Send(request, Lease(completionOption), cancellationToken);

    HttpResponseMessage Send(HttpRequestMessage request, StreamLease lease, CancellationToken token)
    {
        // Blocking the scheduler's own stack would also block the timer.
        if (!OperatingSystem.IsWasi() && Fiber.Id == 0)
        {
            token.ThrowIfCancellationRequested();
            return SendAsync(request, lease, token).GetAwaiter().GetResult();
        }
        Prepare(request);
        return SendCore(request, lease, Deadline(), token) ?? throw new HttpRequestException(FetchError);
    }

    HttpResponseMessage SendCore(HttpRequestMessage request, StreamLease lease,
        RequestDeadline deadline, CancellationToken token)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(HttpClient));
        ArgumentNullException.ThrowIfNull(request);
        token.ThrowIfCancellationRequested();
        string url = request.Address;
        Endpoint endpoint = null;
        if (OperatingSystem.IsWasi() && url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal))
            Endpoint.ValidateCharacters(url);
        else
            endpoint = new Endpoint(url);
        string method = request.Method.WireName;
        if ((method == "GET" || method == "HEAD") && request.Content != null)
            throw new InvalidOperationException("GET and HEAD cannot have a body.");
        int limit = (int)_limit, timeout = deadline.Remaining;
        // IsWasi is a build-time constant. Only one transport is linked.
        if (OperatingSystem.IsWasi())
        {
            var fields = HeadersFor(request, request.Content, default);
            return Browser.Send(url, method, fields.ToString(), request.Content?.Bytes, limit,
                timeout, _handler?.StartBrowserRequest() ?? true);
        }
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() ||
            OperatingSystem.IsWindows() || OperatingSystem.IsAndroid())
        {
            if (timeout == 0) throw new TaskCanceledException("HTTP request timed out.");
            // Allocate the callback before linking anything. A native throw
            // skips finally, including when allocating the deadline timer.
            CancellationTokenSource stop = null;
            Exception failure = Catch.Run(() =>
            {
                stop = token.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(token)
                    : new CancellationTokenSource();
                stop.CancelAfter(timeout);
                return SendNative(request, endpoint, method, limit, deadline, stop.Token, lease);
            }, out HttpResponseMessage response);
            stop?.Dispose();
            token.ThrowIfCancellationRequested();
            if (stop?.IsCancellationRequested == true || failure is OperationCanceledException)
                throw new TaskCanceledException("HTTP request timed out.");
            if (failure == null) return response;
            if (failure is Sockets.SocketException or IOException)
                throw new HttpRequestException(failure.Message);
            throw failure;
        }
        throw new PlatformNotSupportedException("HTTP needs sockets or a WebAssembly Fetch host.");
    }

    StringBuilder HeadersFor(HttpRequestMessage request, HttpContent content, RedirectHeaders redirect)
    {
        var fields = new StringBuilder();
        var decoding = OperatingSystem.IsWasi() ? null : _handler.Decoding;
        DefaultRequestHeaders.AppendTo(fields, redirect, decoding != null, request.Headers);
        request.Headers.AppendTo(fields, redirect, decoding != null);
        content?.Headers.AppendTo(fields, redirect, decoding != null);
        decoding?.Advertise(fields, request.Headers.Contains("Accept-Encoding") ?
            request.Headers : DefaultRequestHeaders, content?.Headers);
        return fields;
    }

    HttpResponseMessage SendNative(HttpRequestMessage request, Endpoint endpoint, string method,
        int limit, RequestDeadline deadline, CancellationToken token, StreamLease lease)
    {
        int remaining = _handler.AllowAutoRedirect ? _handler.MaxAutomaticRedirections : 0;
        HttpContent content = request.Content;
        var cookies = _handler.Cookies;
        string site = request.TopLevelSite;
        var redirect = new RedirectHeaders();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (deadline.Remaining == 0) throw new TaskCanceledException("HTTP request timed out.");
            var fields = HeadersFor(request, content, redirect);
            if (cookies != null)
            {
                // Validate the site even when a manual Cookie takes precedence.
                string value = cookies.Header(endpoint, site);
                if (value.Length != 0 && (redirect.CrossedOrigin ||
                    (!request.Headers.Contains("Cookie") && !DefaultRequestHeaders.Contains("Cookie") &&
                     content?.Headers.Contains("Cookie") != true)))
                    fields.Append("Cookie: ").Append(value).Append("\r\n");
            }
            var response = _handler.Send(endpoint, method, fields.ToString(), content?.RequestBytes(token),
                limit, deadline, token, lease, remaining);
            if (cookies != null && response.Headers.TryGetValues("Set-Cookie", out var values))
                foreach (string value in values) cookies.Store(endpoint, value, site);

            var next = response.Redirect;
            if (next == null) return response;
            remaining--;
            redirect.Redirected = true;
            redirect.CrossedOrigin |= !endpoint.SameOrigin(next);
            // The initiating site still governs SameSite and partitioned cookies.
            site ??= request.Address;
            if (RedirectPolicy.ChangeToGet((int)response.StatusCode, method == "POST",
                method == "GET" || method == "HEAD"))
            {
                method = "GET";
                content = null;
                redirect.DroppedBody = true;
            }
            endpoint = next;
        }
    }

    public string GetString(string requestUri) =>
        Get(requestUri).EnsureSuccessStatusCode().Content.ReadAsString();

    public byte[] GetByteArray(string requestUri) =>
        Get(requestUri).EnsureSuccessStatusCode().Content.Bytes;

    public Stream GetStream(string requestUri) =>
        OpenStream(Get(requestUri, HttpCompletionOption.ResponseHeadersRead));

    static Stream OpenStream(HttpResponseMessage response)
    {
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
        // The caller can fail to allocate its continuation after Task.Run.
        // Reserve the join before spawning, then publish without allocating.
        var join = Arena.ReserveRequestWork();
        var task = Task.Run(() =>
        {
            using var scope = home.Enter();
            return work();
        });
        join?.Publish(task);
        return task;
    }

    public async Task<Stream> GetStreamAsync(string requestUri, CancellationToken cancellationToken = default) =>
        OpenStream(await GetAsync(requestUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken));

    public HttpResponseMessage Get(string requestUri) => Send(new HttpRequestMessage(HttpMethod.Get, requestUri));

    public HttpResponseMessage Get(string requestUri, HttpCompletionOption completionOption) =>
        Send(new HttpRequestMessage(HttpMethod.Get, requestUri), completionOption);

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default) =>
        SendAsync(request, null, cancellationToken);

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, HttpCompletionOption completionOption,
        CancellationToken cancellationToken = default) => SendAsync(request, Lease(completionOption), cancellationToken);

    Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, StreamLease lease, CancellationToken cancellationToken)
    {
        Prepare(request);
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled<HttpResponseMessage>(cancellationToken);
        var deadline = Deadline();
        return OperatingSystem.IsWasi()
            ? Task.FromResult(SendCore(request, lease, deadline, cancellationToken) ?? throw new HttpRequestException(FetchError))
            : RunInCallerScope(() => SendCore(request, lease, deadline, cancellationToken));
    }

    public Task<HttpResponseMessage> GetAsync(string requestUri, CancellationToken cancellationToken = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, requestUri), cancellationToken);

    public Task<HttpResponseMessage> GetAsync(string requestUri, HttpCompletionOption completionOption,
        CancellationToken cancellationToken = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, requestUri), completionOption, cancellationToken);

    public Task<HttpResponseMessage> DeleteAsync(string requestUri, CancellationToken cancellationToken = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Delete, requestUri), cancellationToken);

    public Task<HttpResponseMessage> PostAsync(string requestUri, HttpContent content,
        CancellationToken cancellationToken = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, requestUri) { Content = content }, cancellationToken);

    public Task<HttpResponseMessage> PutAsync(string requestUri, HttpContent content,
        CancellationToken cancellationToken = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Put, requestUri) { Content = content }, cancellationToken);

    public async Task<string> GetStringAsync(string requestUri, CancellationToken cancellationToken = default) =>
        (await GetAsync(requestUri, cancellationToken)).EnsureSuccessStatusCode().Content.ReadAsString();

    public async Task<byte[]> GetByteArrayAsync(string requestUri, CancellationToken cancellationToken = default) =>
        (await GetAsync(requestUri, cancellationToken)).EnsureSuccessStatusCode().Content.Bytes;

    public string GetString(Uri requestUri) => Get(requestUri).EnsureSuccessStatusCode().Content.ReadAsString();
    public byte[] GetByteArray(Uri requestUri) => Get(requestUri).EnsureSuccessStatusCode().Content.Bytes;
    public Stream GetStream(Uri requestUri) => OpenStream(Get(requestUri, HttpCompletionOption.ResponseHeadersRead));
    public HttpResponseMessage Get(Uri requestUri) => Send(new HttpRequestMessage(HttpMethod.Get, requestUri));
    public HttpResponseMessage Get(Uri requestUri, HttpCompletionOption completionOption) =>
        Send(new HttpRequestMessage(HttpMethod.Get, requestUri), completionOption);

    public Task<HttpResponseMessage> GetAsync(Uri requestUri, CancellationToken cancellationToken = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, requestUri), cancellationToken);
    public Task<HttpResponseMessage> GetAsync(Uri requestUri, HttpCompletionOption completionOption,
        CancellationToken cancellationToken = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, requestUri), completionOption, cancellationToken);
    public Task<HttpResponseMessage> DeleteAsync(Uri requestUri, CancellationToken cancellationToken = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Delete, requestUri), cancellationToken);
    public Task<HttpResponseMessage> PostAsync(Uri requestUri, HttpContent content,
        CancellationToken cancellationToken = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, requestUri) { Content = content }, cancellationToken);
    public Task<HttpResponseMessage> PutAsync(Uri requestUri, HttpContent content,
        CancellationToken cancellationToken = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Put, requestUri) { Content = content }, cancellationToken);
    public async Task<Stream> GetStreamAsync(Uri requestUri, CancellationToken cancellationToken = default) =>
        OpenStream(await GetAsync(requestUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken));
    public async Task<string> GetStringAsync(Uri requestUri, CancellationToken cancellationToken = default) =>
        (await GetAsync(requestUri, cancellationToken)).EnsureSuccessStatusCode().Content.ReadAsString();
    public async Task<byte[]> GetByteArrayAsync(Uri requestUri, CancellationToken cancellationToken = default) =>
        (await GetAsync(requestUri, cancellationToken)).EnsureSuccessStatusCode().Content.Bytes;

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
        char* headers, int headerLength, byte* body, int bodyLength, int limit, int timeout, int follow);

    [DllImport("zero-http", EntryPoint = "copy"), WasmImportLinkage]
    static unsafe extern void Copy(byte* reply);

    internal static HttpResponseMessage Send(string url, string method, string headers, byte[] body, int limit, int timeout, bool follow)
    {
        byte[] reply;
        unsafe
        {
            // SAFETY: JS copies the request before awaiting, and writes exactly
            // the returned number of bytes into the pinned response array.
            int length;
            fixed (char* u = url, m = method, h = headers)
            fixed (byte* b = body)
                length = Fetch(u, url.Length, m, method.Length, h, headers.Length, b, body?.Length ?? -1, limit, timeout, follow ? 1 : 0);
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
