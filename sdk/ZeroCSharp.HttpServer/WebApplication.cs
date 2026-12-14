using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.Builder;

/// <summary>Registers routes and serves HTTP requests in order per connection.
/// Handlers share one thread. Finish all work with request data before returning.</summary>
public sealed class WebApplication : IDisposable, IHasCollectionHome
{
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

    readonly List<Route> _routes = new();
    Socket _server;
    Socket[] _idle;
    bool _stopped;
    int _limit = 1024 * 1024;
    int _workers = 4;
    int _timeout = 15000;
    bool _streamRequestBodies;

    /// <summary>Dispatch after headers. The handler must finish reading the body before committing work.</summary>
    public bool StreamRequestBodies
    {
        get => _streamRequestBodies;
        set { Configuring(); _streamRequestBodies = value; }
    }

    WebApplication() { }
    public static WebApplication Create() => new WebApplication();
    public int Port { get; private set; }

    public int MaxRequestBodySize
    {
        get => _limit;
        set
        {
            Configuring();
            if (value < 0 || value > 16 * 1024 * 1024) throw new ArgumentOutOfRangeException(nameof(value));
            _limit = value;
        }
    }

    public int MaxConcurrentRequests
    {
        get => _workers;
        set
        {
            Configuring();
            if (value < 1 || value > 64) throw new ArgumentOutOfRangeException(nameof(value));
            _workers = value;
        }
    }

    public int IoTimeoutMilliseconds
    {
        get => _timeout;
        set
        {
            Configuring();
            if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            _timeout = value;
        }
    }

    void Configuring()
    {
        if (_stopped) throw new ObjectDisposedException(nameof(WebApplication));
        if (_server != null) throw new InvalidOperationException("The server has already started.");
    }

    // Construct the adapter in a separate method. Otherwise the compiler
    // can allocate the closure at method entry, before we enter _home.
    static Func<HttpContext, IResult> Adapt(Func<string> handler) =>
        _ => Results.Text(handler());
    static Func<HttpContext, IResult> Adapt(Func<IResult> handler) =>
        _ => handler();
    static Func<HttpContext, IResult> Adapt(Func<HttpContext, string> handler) =>
        context => Results.Text(handler(context));
    static Func<HttpContext, IResult> Adapt(Func<HttpContext, Task<IResult>> handler) =>
        context => handler(context).Result;

    public WebApplication MapGet(string pattern, Func<string> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        using var home = _home.Enter();
        return Map("GET", pattern, Adapt(handler));
    }

    public WebApplication MapGet(string pattern, Func<IResult> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        using var home = _home.Enter();
        return Map("GET", pattern, Adapt(handler));
    }

    public WebApplication MapGet(string pattern, Func<HttpContext, string> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        using var home = _home.Enter();
        return Map("GET", pattern, Adapt(handler));
    }

    public WebApplication MapGet(string pattern, Func<HttpContext, IResult> handler) =>
        Map("GET", pattern, handler);

    public WebApplication MapGet(string pattern, Func<HttpContext, Task<IResult>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        using var home = _home.Enter();
        return Map("GET", pattern, Adapt(handler));
    }

    public WebApplication MapPost(string pattern, Func<HttpContext, IResult> handler) =>
        Map("POST", pattern, handler);

    public WebApplication MapPost(string pattern, Func<HttpContext, Task<IResult>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        using var home = _home.Enter();
        return Map("POST", pattern, Adapt(handler));
    }

    public WebApplication MapPut(string pattern, Func<HttpContext, IResult> handler) =>
        Map("PUT", pattern, handler);

    public WebApplication MapPatch(string pattern, Func<HttpContext, IResult> handler) =>
        Map("PATCH", pattern, handler);

    public WebApplication MapDelete(string pattern, Func<HttpContext, IResult> handler) =>
        Map("DELETE", pattern, handler);

    public WebApplication Map(string method, string pattern, Func<HttpContext, IResult> handler)
    {
        Configuring();
        if (!Http11.Token(method)) throw new ArgumentException("Invalid HTTP method.");
        ArgumentNullException.ThrowIfNull(handler);
        using var home = _home.Enter();
        // Route retains the method and freshly split segments. The
        // caller owns the handler and any state it captures.
        if (home.Changed) method = new string(method.AsSpan());
        var route = new Route(method, pattern, handler);
        foreach (var other in _routes)
            if (route.ConflictsWith(other)) throw new ArgumentException("Duplicate route.");
        _routes.Add(route);
        return this;
    }

    // Bind synchronously, so port zero is usable immediately by callers.
    public Task RunAsync(int port = 5000) => RunAsync(IPAddress.Loopback, port);

    public Task RunAsync(IPAddress address, int port)
    {
        Configuring();
        using var home = _home.Enter();
        // Retain only the bound socket, never the caller's address.
        var listener = new TcpListener(address, port);
        listener.Start();
        _server = listener.Server;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var workers = new Task[_workers];
        _idle = new Socket[_workers];
        for (int i = 0; i < workers.Length; i++)
        {
            int slot = i;
            workers[i] = Task.Run(() => Serve(slot));
        }
        return Task.WhenAll(workers);
    }

    public void Run(int port = 5000) => RunAsync(port).Wait();
    public void Run(IPAddress address, int port) => RunAsync(address, port).Wait();

    public void Stop()
    {
        _stopped = true;
        _server?.Close();
        _server = null;
        // Wake workers waiting for another request. Active handlers finish.
        if (_idle != null)
            foreach (var peer in _idle) peer?.Close();
    }

    public void Dispose() => Stop();

    void Serve(int slot)
    {
        // A fixed number of fibers and arenas, independent of request count.
        // A throw skips using disposals in zero mode. Keep both the scope
        // and the socket cleanup boundary outside the handler.
        // Construct the delegate here. A captured lambda cached on its
        // first invocation inside a scope would be freed with that request.
        // Separate allocators let a connection's pipe grow during a
        // request without losing new segments at request scope disposal.
        Arena requests = Arena.Create(32768);
        Func<SocketError> accept = () => Accept(slot, requests);
        Arena arena = Arena.Create(16384);
        SocketError failure = SocketError.Success;
        while (!_stopped)
        {
            Arena.ObjectScope scope;
            unsafe { scope = arena.OpenObjectScope(); } // SAFETY: no server state retains a request.
            using (scope)
            {
                Exception error = Catch.Run(accept, out failure);
                _idle[slot] = null;
                // A peer can disappear while its stream is being set up.
                if (error != null && error is not SocketException)
                    failure = SocketError.SocketError;
            }
            if (failure != SocketError.Success) break;
        }
        unsafe { requests.Destroy(); arena.Destroy(); } // SAFETY: all request scopes are closed.
        if (!_stopped && failure != SocketError.Success)
        {
            Stop();
            throw new SocketException((int)failure);
        }
    }

    SocketError Accept(int slot, Arena requests)
    {
        if (!_server.TryAccept(out var peer, out var failure))
            return failure is SocketError.ConnectionAborted or SocketError.ConnectionReset
                ? SocketError.Success : failure;
        using var stream = new NetworkStream(peer, true);
        stream.WriteTimeout = _timeout;
        var connection = new Http11.Connection(stream, _timeout);
        connection.Open();
        bool reused = false;
        while (!_stopped)
        {
            Arena.ObjectScope request;
            unsafe { request = requests.OpenObjectScope(); } // SAFETY: only the connection retains bytes.
            using (request)
            {
                if (!Handle(slot, stream, connection, reused)) break;
            }
            reused = true;
        }
        connection.Input.Complete();
        return SocketError.Success;
    }

    bool Handle(int slot, NetworkStream stream, Http11.Connection connection, bool reused)
    {
        HttpContext context = null;
        Exception error = Catch.Run(() =>
        {
            if (reused) _idle[slot] = stream.Socket;
            var request = Http11.ReadRequest(connection, _limit, _streamRequestBodies, reused);
            _idle[slot] = null;
            if (request == null || _stopped) return;
            context = new HttpContext(request, stream);
            IResult result = Dispatch(context);
            if (result == null) throw new InvalidOperationException("Handler returned no result.");
            // Never interpret an unread upload as a new request.
            request.KeepAlive = RequestLimits.CanReuse(request.KeepAlive, _stopped,
                request.Body is not Http11.RequestBody { Finished: false });
            context.Response.Finish();
            if (!context.Response.HasStarted) Http11.Write(stream, context, result);
        });
        _idle[slot] = null;
        // Once a streaming response has started, only close the connection.
        if (error != null && context?.Response.HasStarted != true)
        {
            int status = error is BadRequest bad ? bad.Status : 500;
            Http11.Write(stream, null, Results.StatusCode(status));
            if (status == 431 && stream.Error == SocketError.Success)
                FinishHeaderRejection(stream);
        }
        return error == null && context?.Request.KeepAlive == true && stream.Error == SocketError.Success;
    }

    // The header limit can fall in the middle of a send. Closing with
    // bytes still in the socket can reset TCP before the peer sees the 431.
    // Send EOF first, then discard a bounded amount of pending input. Never
    // wait for a header terminator or for the client to finish its upload.
    static void FinishHeaderRejection(NetworkStream stream)
    {
        stream.Socket.Shutdown(SocketShutdown.Send);
        stream.ReadTimeout = 1;
        Span<byte> discard = stackalloc byte[4096];
        for (int i = 0; i < 4; i++)
            if (stream.Read(discard) == 0) break;
    }

    IResult Dispatch(HttpContext context)
    {
        var request = context.Request;
        Route best = null;
        List<string> allow = null;
        foreach (var route in _routes)
        {
            if (!route.Matches(request.Path)) continue;
            if (route.Method == request.Method)
            {
                if (best == null || route.MoreSpecificThan(best)) best = route;
            }
            else if (best == null)
            {
                allow ??= new List<string>();
                if (!allow.Contains(route.Method)) allow.Add(route.Method);
            }
        }
        if (best != null) return best.Invoke(context);
        if (allow == null) return Results.NotFound();
        context.Response.Headers["Allow"] = string.Join(", ", allow.ToArray());
        return Results.StatusCode(405);
    }

    sealed class Route
    {
        internal readonly string Method;
        readonly string[] _parts;
        readonly string[] _names;
        readonly Func<HttpContext, IResult> _handler;

        internal Route(string method, string pattern, Func<HttpContext, IResult> handler)
        {
            if (string.IsNullOrEmpty(pattern) || !pattern.StartsWith('/') ||
                pattern.IndexOf('?') >= 0 || pattern.IndexOf('#') >= 0)
                throw new ArgumentException("Expected a route beginning with /.");
            Method = method;
            _handler = handler;
            _parts = Segments(pattern);
            _names = new string[_parts.Length];
            for (int i = 0; i < _parts.Length; i++)
            {
                string part = _parts[i];
                if (part.IndexOf('{') < 0 && part.IndexOf('}') < 0) continue;
                if (part.Length < 3 || !part.StartsWith('{') || !part.EndsWith('}'))
                    throw new ArgumentException("Expected a whole {name} segment.");
                string name = part.Substring(1, part.Length - 2);
                foreach (char c in name)
                    if (!char.IsAsciiLetterOrDigit(c) && c != '_') throw new ArgumentException("Invalid route name.");
                for (int j = 0; j < i; j++)
                    if (name.Equals(_names[j], StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Repeated route name.");
                _names[i] = name;
            }
        }

        static string[] Segments(string path)
        {
            if (path == "/") return Array.Empty<string>();
            if (path.EndsWith('/')) path = path.Substring(0, path.Length - 1);
            return path.Substring(1).Split('/');
        }

        internal bool ConflictsWith(Route other)
        {
            if (Method != other.Method || _parts.Length != other._parts.Length) return false;
            for (int i = 0; i < _parts.Length; i++)
            {
                if ((_names[i] == null) != (other._names[i] == null)) return false;
                if (_names[i] == null && !_parts[i].Equals(other._parts[i], StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        // Scan in place. Only materialize parameters for the winning route.
        [NoAlloc, NoLock]
        static int SegmentEnd(string path, int start)
        {
            int end = path.IndexOf('/', start);
            return end < 0 ? path.Length : end;
        }

        internal bool Matches(string path)
        {
            int start = 1;
            for (int i = 0; i < _parts.Length; i++)
            {
                if (start >= path.Length) return false;
                int end = SegmentEnd(path, start);
                int length = end - start;
                if (_names[i] != null)
                {
                    if (length == 0) return false;
                }
                else if (length != _parts[i].Length ||
                    string.Compare(path, start, _parts[i], 0, length, StringComparison.OrdinalIgnoreCase) != 0)
                    return false;
                start = end + 1;
            }
            return start >= path.Length;
        }

        [NoAlloc, NoLock]
        internal bool MoreSpecificThan(Route other)
        {
            for (int i = 0; i < _parts.Length; i++)
                if ((_names[i] == null) != (other._names[i] == null)) return _names[i] == null;
            return false;
        }

        internal IResult Invoke(HttpContext context)
        {
            string path = context.Request.Path;
            int start = 1;
            for (int i = 0; i < _parts.Length; i++)
            {
                int end = SegmentEnd(path, start);
                if (_names[i] != null)
                    context.Request.RouteValues.Add(_names[i], path.Substring(start, end - start));
                start = end + 1;
            }
            return _handler(context);
        }
    }
}
