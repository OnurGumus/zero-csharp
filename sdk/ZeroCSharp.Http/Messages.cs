using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net
{
    [Flags]
    public enum DecompressionMethods { None = 0, GZip = 1, Deflate = 2, All = -1 }

    public enum HttpStatusCode
    {
        Continue = 100, SwitchingProtocols = 101, OK = 200, Created = 201, Accepted = 202,
        NoContent = 204, PartialContent = 206, MultipleChoices = 300, MovedPermanently = 301, Found = 302,
        SeeOther = 303, NotModified = 304, TemporaryRedirect = 307, PermanentRedirect = 308,
        BadRequest = 400, Unauthorized = 401, Forbidden = 403, NotFound = 404,
        MethodNotAllowed = 405, RequestTimeout = 408, Conflict = 409, Gone = 410,
        LengthRequired = 411, PreconditionFailed = 412, RequestEntityTooLarge = 413,
        UnsupportedMediaType = 415, UnprocessableEntity = 422, TooManyRequests = 429,
        InternalServerError = 500, NotImplemented = 501, BadGateway = 502,
        ServiceUnavailable = 503, GatewayTimeout = 504
    }
}

namespace System.Net.Http.Headers
{
    public sealed class HttpHeaders : IHasCollectionHome
    {
        CollectionHome _home = CollectionHome.Here();
        void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

        readonly Dictionary<string, List<string>> _fields = new(StringComparer.OrdinalIgnoreCase);

        [NoAlloc, NoLock]
        internal static bool Token(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (char c in text)
                if (!HttpToken.Allowed(c)) return false;
            return true;
        }

        public void Add(string name, string value)
        {
            if (!Token(name)) throw new FormatException("Invalid header name.");
            ArgumentNullException.ThrowIfNull(value);
            foreach (char c in value)
                if ((c < 32 && c != '\t') || c == 127 || c > 255) throw new FormatException("Invalid header value.");
            // Default headers can outlive the scope that supplied them.
            using var home = _home.Enter();
            if (!_fields.TryGetValue(name, out var values))
            {
                if (home.Changed) name = new string(name.AsSpan());
                _fields.Add(name, values = new List<string>());
            }
            values.Add(home.Changed ? new string(value.AsSpan()) : value);
        }

        public bool Contains(string name) => _fields.ContainsKey(name);
        public bool Remove(string name) => _fields.Remove(name);
        public void Clear() => _fields.Clear();
        // Don't expose the mutable list. A caller could otherwise bypass
        // validation by modifying a value between Add and Send.
        public IEnumerable<string> GetValues(string name) => _fields[name].ToArray();
        public bool TryGetValues(string name, out IEnumerable<string> values)
        {
            bool found = _fields.TryGetValue(name, out var list);
            values = found ? list.ToArray() : null;
            return found;
        }

        internal void AppendTo(StringBuilder output, RedirectHeaders redirect,
            bool negotiate, HttpHeaders overrides = null)
        {
            foreach (var pair in _fields)
            {
                string name = pair.Key;
                if (negotiate && name.Equals("Accept-Encoding", StringComparison.OrdinalIgnoreCase)) continue;
                if (overrides?.Contains(name) == true || redirect.Skip(name)) continue;
                if (name.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Connection", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("HttpClient owns the Host and message framing headers.");
                foreach (string value in pair.Value)
                    output.Append(name).Append(": ").Append(value).Append("\r\n");
            }
        }
    }
}

namespace System.Net.Http
{
    using Headers;

    public class HttpRequestException : Exception
    {
        public HttpStatusCode? StatusCode { get; }
        public HttpRequestException(string message, HttpStatusCode? statusCode = null) : base(message)
            => StatusCode = statusCode;
    }

    public sealed class HttpMethod
    {
        public static HttpMethod Get { get; } = new("GET");
        public static HttpMethod Head { get; } = new("HEAD");
        public static HttpMethod Post { get; } = new("POST");
        public static HttpMethod Put { get; } = new("PUT");
        public static HttpMethod Delete { get; } = new("DELETE");
        public static HttpMethod Patch { get; } = new("PATCH");
        public static HttpMethod Options { get; } = new("OPTIONS");
        public string Method { get; }

        // .NET keeps the original spelling in Method but sends standard
        // methods in uppercase. Use that spelling for response framing too.
        internal string WireName =>
            Method.Equals("GET", StringComparison.OrdinalIgnoreCase) ? "GET" :
            Method.Equals("HEAD", StringComparison.OrdinalIgnoreCase) ? "HEAD" :
            Method.Equals("POST", StringComparison.OrdinalIgnoreCase) ? "POST" :
            Method.Equals("PUT", StringComparison.OrdinalIgnoreCase) ? "PUT" :
            Method.Equals("DELETE", StringComparison.OrdinalIgnoreCase) ? "DELETE" :
            Method.Equals("PATCH", StringComparison.OrdinalIgnoreCase) ? "PATCH" :
            Method.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase) ? "OPTIONS" :
            Method.Equals("TRACE", StringComparison.OrdinalIgnoreCase) ? "TRACE" :
            Method.Equals("CONNECT", StringComparison.OrdinalIgnoreCase) ? "CONNECT" : Method;

        public HttpMethod(string method)
        {
            if (!HttpHeaders.Token(method)) throw new FormatException("Invalid HTTP method.");
            Method = method;
        }

        public override string ToString() => Method;
    }

    public abstract class HttpContent : IDisposable
    {
        internal virtual byte[] Bytes { get; }
        internal virtual byte[] RequestBytes(CancellationToken token) => Bytes;
        public HttpHeaders Headers { get; internal set; } = new();
        internal HttpContent() { }
        internal HttpContent(byte[] bytes) => Bytes = bytes ?? throw new ArgumentNullException(nameof(bytes));
        public string ReadAsString() => Encoding.UTF8.GetString(Bytes);
        public byte[] ReadAsByteArray() => Bytes.AsSpan().ToArray();
        public virtual Stream ReadAsStream() => new MemoryStream(Bytes, false);
        public virtual Task<string> ReadAsStringAsync() => Task.FromResult(ReadAsString());
        public virtual Task<byte[]> ReadAsByteArrayAsync() => Task.FromResult(ReadAsByteArray());
        public Task<Stream> ReadAsStreamAsync() => Task.FromResult(ReadAsStream());
        public virtual void Dispose() { }
    }

    public class ByteArrayContent(byte[] content) : HttpContent(content);

    public sealed class StringContent : ByteArrayContent
    {
        public StringContent(string content, Encoding encoding = null, string mediaType = "text/plain")
            : base((encoding ?? Encoding.UTF8).GetBytes(content))
        {
            Headers.Add("Content-Type", mediaType + "; charset=" + (encoding ?? Encoding.UTF8).WebName);
        }
    }

    public sealed class HttpRequestMessage : IDisposable, IHasCollectionHome
    {
        CollectionHome _home = CollectionHome.Here();
        void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

        public HttpRequestMessage(HttpMethod method, string requestUri)
            : this(method, Parse(requestUri)) { }

        static Uri Parse(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            foreach (char c in text)
                if (c < ' ' || c == 127 || c == '\\') throw new ArgumentException("Invalid HTTP URL.");
            return new Uri(text, UriKind.RelativeOrAbsolute);
        }

        public HttpRequestMessage(HttpMethod method, Uri requestUri)
        {
            Method = method ?? throw new ArgumentNullException(nameof(method));
            RequestUri = requestUri;
        }

        public HttpMethod Method { get; }
        Uri _requestUri;
        public Uri RequestUri
        {
            get => _requestUri;
            set
            {
                using var home = _home.Enter();
                _requestUri = home.Changed && value is not null
                    ? new Uri(new string(value.OriginalString.AsSpan()),
                        value.IsAbsoluteUri ? UriKind.Absolute : UriKind.Relative)
                    : value;
            }
        }

        internal void Resolve(Uri root)
        {
            if (RequestUri?.IsAbsoluteUri == true) return;
            if (root is null)
            {
                if (OperatingSystem.IsWasi() && RequestUri?.OriginalString.StartsWith('/') == true) return;
                throw new InvalidOperationException("An invalid request URI was provided. Either the request URI must be an absolute URI or BaseAddress must be set.");
            }
            // The request can outlive the client or the caller's current scope.
            using var home = _home.Enter();
            _requestUri = _requestUri is null || _requestUri.OriginalString.Length == 0
                ? new Uri(new string(root.OriginalString.AsSpan()), UriKind.Absolute)
                : new Uri(root, _requestUri.OriginalString);
        }

        internal string Address => RequestUri.IsAbsoluteUri ? Endpoint.Address(RequestUri) : RequestUri.OriginalString;
        /// <summary>Absolute HTTP(S) top-level site for native cookies. Defaults to the request site.</summary>
        public string TopLevelSite { get; set; }
        public HttpHeaders Headers { get; } = new();
        public HttpContent Content { get; set; }
        public void Dispose() => Content?.Dispose();
    }

    public sealed class HttpResponseMessage : IDisposable
    {
        // Populated only on intermediate native responses, never exposed to callers.
        internal Endpoint Redirect;
        public HttpStatusCode StatusCode { get; internal set; }
        public string ReasonPhrase { get; internal set; }
        public HttpHeaders Headers { get; } = new();
        public HttpContent Content { get; internal set; }
        public bool IsSuccessStatusCode => (uint)((int)StatusCode - 200) < 100;

        public HttpResponseMessage EnsureSuccessStatusCode()
        {
            if (!IsSuccessStatusCode)
                throw new HttpRequestException("Response status code does not indicate success: " +
                    (int)StatusCode + " (" + ReasonPhrase + ").", StatusCode);
            return this;
        }

        public void Dispose() => Content?.Dispose();
    }
}
