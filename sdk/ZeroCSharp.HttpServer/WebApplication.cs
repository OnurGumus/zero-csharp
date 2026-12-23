using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http.Headers;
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

    internal RegistrationScope EnterHome() => new(_home);

    readonly List<Route> _routes = new();
    List<Func<HttpContext, RequestDelegate, Task>> _middleware;
    RequestDelegate _pipeline;

    public WebApplication Use(Func<HttpContext, RequestDelegate, Task> middleware)
    {
        Configuring();
        ArgumentNullException.ThrowIfNull(middleware);
        using var home = _home.Enter();
        (_middleware ??= new()).Add(middleware);
        return this;
    }

    static RequestDelegate Wrap(Func<HttpContext, RequestDelegate, Task> middleware, RequestDelegate next) =>
        context => middleware(context, next);

    void BuildPipeline()
    {
        if (_middleware == null) return;
        _pipeline = Execute;
        for (int i = _middleware.Count - 1; i >= 0; i--)
            _pipeline = Wrap(_middleware[i], _pipeline);
    }
    Socket _server;
    Http11.Connection[] _connections;
    Task[] _tasks;
    int _started, _connected, _idle;
    FiberChannel<bool> _permits;
    readonly FiberChannel<bool> _accept = new(1);
    bool _stopped;
    int _limit = 1024 * 1024;
    int _concurrent = 4;
    int _maxIdle = 16;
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
        get => _concurrent;
        set
        {
            Configuring();
            if (value < 1 || value > 4096) throw new ArgumentOutOfRangeException(nameof(value));
            _concurrent = value;
        }
    }

    /// <summary>How many HTTP/1.1 connections can wait between requests. Zero disables reuse.</summary>
    public int MaxIdleConnections
    {
        get => _maxIdle;
        set
        {
            Configuring();
            if (value < 0 || value > 4096) throw new ArgumentOutOfRangeException(nameof(value));
            _maxIdle = value;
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
        _ => Results.Text(NotNull(handler()));
    static Func<HttpContext, IResult> Adapt(Func<IResult> handler) =>
        _ => handler();
    static Func<HttpContext, IResult> Adapt(Func<HttpContext, string> handler) =>
        context => Results.Text(NotNull(handler(context)));
    // Status 500, as in ASP.NET Core. Results.Text(null) is an empty reply.
    static string NotNull(string text) => text ?? throw new InvalidOperationException("The handler returned null.");
    static Func<HttpContext, IResult> Adapt(Func<HttpContext, Task<IResult>> handler) =>
        context => handler(context).Result;

    public RouteHandlerBuilder MapGet(string pattern, Func<string> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        using var home = _home.Enter();
        return Map("GET", pattern, Adapt(handler));
    }

    public RouteHandlerBuilder MapGet(string pattern, Func<IResult> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        using var home = _home.Enter();
        return Map("GET", pattern, Adapt(handler));
    }

    public RouteHandlerBuilder MapGet(string pattern, Func<HttpContext, string> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        using var home = _home.Enter();
        return Map("GET", pattern, Adapt(handler));
    }

    public RouteHandlerBuilder MapGet(string pattern, Func<HttpContext, IResult> handler) =>
        Map("GET", pattern, handler);

    public RouteHandlerBuilder MapGet(string pattern, Func<HttpContext, Task<IResult>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        using var home = _home.Enter();
        return Map("GET", pattern, Adapt(handler));
    }

    public RouteHandlerBuilder MapPost(string pattern, Func<HttpContext, IResult> handler) =>
        Map("POST", pattern, handler);

    public RouteHandlerBuilder MapPost(string pattern, Func<HttpContext, Task<IResult>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        using var home = _home.Enter();
        return Map("POST", pattern, Adapt(handler));
    }

    public RouteHandlerBuilder MapPut(string pattern, Func<HttpContext, IResult> handler) =>
        Map("PUT", pattern, handler);

    public RouteHandlerBuilder MapPatch(string pattern, Func<HttpContext, IResult> handler) =>
        Map("PATCH", pattern, handler);

    public RouteHandlerBuilder MapDelete(string pattern, Func<HttpContext, IResult> handler) =>
        Map("DELETE", pattern, handler);

    public RouteHandlerBuilder Map(string method, string pattern, Func<HttpContext, IResult> handler)
    {
        Configuring();
        if (!HttpHeaders.Token(method)) throw new ArgumentException("Invalid HTTP method.");
        ArgumentNullException.ThrowIfNull(handler);
        using var home = _home.Enter();
        // Route retains the method and freshly split segments. The
        // caller owns the handler and any state it captures.
        if (home.Changed) method = new string(method.AsSpan());
        var route = new Route(method, pattern, handler);
        foreach (var other in _routes)
            if (route.ConflictsWith(other)) throw new ArgumentException("Duplicate route.");
        _routes.Add(route);
        return new RouteHandlerBuilder(route.Endpoint, Configuring);
    }

    // Bind synchronously, so port zero is usable immediately by callers.
    public Task RunAsync(int port = 5000) => RunAsync(IPAddress.Loopback, port);

    public Task RunAsync(IPAddress address, int port)
    {
        Configuring();
        using var home = _home.Enter();
        BuildPipeline();
        // Retain only the bound socket, never the caller's address.
        // IPv6Any takes IPv4 too, as ASP.NET Core's server does.
        var listener = address.Equals(IPAddress.IPv6Any) ? TcpListener.Create(port) : new TcpListener(address, port);
        listener.Start();
        _server = listener.Server;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        int capacity = RequestLimits.ConnectionCapacity(_concurrent, _maxIdle);
        _connections = new Http11.Connection[capacity];
        _tasks = new Task[capacity];
        _permits = new FiberChannel<bool>(_concurrent);
        for (int i = 0; i < _concurrent; i++) _permits.Send(true);
        _accept.Send(true);
        StartWorker();
        return JoinWorkers();
    }

    void StartWorker()
    {
        using var home = _home.Enter();
        int slot = _started++;
        _tasks[slot] = Task.Run(Worker(slot));
    }

    // Create the closure in the application's scope, even when another
    // worker grows the pool while accepting a connection.
    Action Worker(int slot) => () => Serve(slot);

    async Task JoinWorkers()
    {
        Exception failure = null;
        for (int i = 0; i < _started; i++)
        {
            var worker = _tasks[i];
            await worker.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            failure ??= worker.Exception;
        }
        if (failure != null) throw failure;
    }

    public void Run(int port = 5000) => RunAsync(port).Wait();
    public void Run(IPAddress address, int port) => RunAsync(address, port).Wait();

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        _accept.Close();
        _permits?.Close();
        _server?.Close();
        _server = null;
        // Event sources receive cancellation. Upgrades initiate their own closing
        // handshake, with a deadline so a silent peer cannot stall shutdown.
        if (_connections != null)
            foreach (var connection in _connections) connection?.Stop();
    }

    public void Dispose() => Stop();

    void Serve(int slot)
    {
        // Each worker reuses two arenas up to the application high-water mark.
        // A throw skips using disposals in zero mode. Keep both the scope
        // and the socket cleanup boundary outside the handler.
        // Construct the delegate here. A captured lambda cached on its
        // first invocation inside a scope would be freed with that request.
        // Separate allocators let a connection's pipe grow during a
        // request without losing new segments at request scope disposal.
        // Start with room for a small HTTP exchange or an upgrade with a
        // 4 KiB echo buffer. Both arenas grow on demand for larger requests.
        Arena requests = Arena.Create(10 * 1024);
        Func<SocketError> accept = () => Accept(slot, requests);
        Arena arena = Arena.Create(6 * 1024);
        SocketError failure = SocketError.Success;
        // Only one worker polls the listener. Otherwise every connection
        // wakes every idle worker, including at the configured limit.
        while (!_stopped && _accept.Receive(out _))
        {
            Arena.ObjectScope scope;
            unsafe { scope = arena.OpenObjectScope(); } // SAFETY: no server state retains a request.
            using (scope)
            {
                Exception error = Catch.Run(accept, out failure);
                if (_connections[slot] != null)
                {
                    _connections[slot] = null;
                    _connected--;
                }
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
        if (_stopped) return SocketError.Success;
        bool accepted = _server.TryAccept(out var peer, out var failure);
        if (!_stopped) _accept.Send(true);
        if (!accepted)
            return failure is SocketError.ConnectionAborted or SocketError.ConnectionReset
                ? SocketError.Success : failure;
        using var stream = new NetworkStream(peer, true);
        stream.WriteTimeout = _timeout;
        var connection = new Http11.Connection(stream, _timeout) { DisableReuse = _maxIdle == 0 };
        _connections[slot] = connection;
        _connected++;
        if (_connected == _started && _started < _connections.Length && !_stopped) StartWorker();
        bool reused = false;
        while (!_stopped)
        {
            Arena.ObjectScope request;
            unsafe { request = requests.OpenObjectScope(); } // SAFETY: only the connection retains bytes.
            using (request)
            {
                connection.ReadingHeaders = true;
                if (reused && !WaitForNext(connection)) break;
                // A waiting keep-alive socket owns its pipe, but no request
                // permit. A pipelined request queues behind existing waiters too.
                if (!_permits.Receive(out _) || _stopped) break;
                bool keep = Handle(connection, reused);
                if (!_stopped) _permits.Send(true);
                if (!keep) break;
            }
            reused = true;
        }
        connection.Input.Complete();
        return SocketError.Success;
    }

    bool WaitForNext(Http11.Connection connection)
    {
        if (_maxIdle == 0) return false;
        // Never park a connection that has a request ready in its pipe.
        if (connection.Input.TryRead(out var read))
        {
            connection.Input.AdvanceTo(read.Buffer.Start);
            return !read.Buffer.IsEmpty;
        }
        if (_idle == _maxIdle)
        {
            // Only scan on overflow. Never evict an active handler, an
            // upgrade, or a connection already queued for a permit.
            Http11.Connection oldest = null;
            foreach (var other in _connections)
                if (other != null && other.IdleSince >= 0 &&
                    (oldest == null || other.IdleSince < oldest.IdleSince)) oldest = other;
            oldest.IdleSince = -1;
            oldest.Stop();
            _idle--;
        }
        _idle++;
        connection.IdleSince = Clock.Monotonic;
        connection.Stream.ReadTimeout = _timeout;
        Span<byte> first = stackalloc byte[1];
        int count = connection.Stream.Socket.Receive(first, SocketFlags.Peek, out var error);
        if (connection.IdleSince >= 0)
        {
            connection.IdleSince = -1;
            _idle--;
        }
        return count == 1 && error == SocketError.Success && !connection.Stopping;
    }

    bool Handle(Http11.Connection connection, bool reused)
    {
        var stream = connection.Stream;
        HttpContext context = null;
        Exception error = Catch.Run(() =>
        {
            var request = Http11.ReadRequest(connection, _limit, _streamRequestBodies, reused);
            connection.ReadingHeaders = false;
            if (request == null || _stopped) return;
            context = new HttpContext(request, connection);
            SelectEndpoint(context);
            if (_pipeline == null) Execute(context);
            else
            {
                _pipeline(context).Wait();
                // A short circuit can set just StatusCode or write a body.
                if (!context.Responded)
                    Respond(context, Results.StatusCode(context.Response.StatusCode));
            }
        });
        // The server owns upgrade cleanup even if a throw skipped the
        // handler's using statement. Join pending I/O before closing its scope.
        connection.CancelStream = null;
        connection.Upgrade?.Dispose();
        connection.Upgrade = null;
        context?.EndWatch();
        if (error is OperationCanceledException && context?.Aborted == true) return false;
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

    Task Execute(HttpContext context)
    {
        if (context.Executed || context.Response.HasStarted) throw new InvalidOperationException("Response already started.");
        context.Executed = true;
        IResult result;
        // A missing authorization middleware must never expose a protected route.
        if (context.Selected != null && context.Selected.RequiresAuthorization && !context.Authorized)
            result = Results.StatusCode(403);
        else if (context.Selected != null) result = context.Selected.Handler(context);
        else if (context.AllowedMethods == null) result = Results.NotFound();
        else
        {
            context.Response.Headers["Allow"] = context.AllowedMethods;
            result = Results.StatusCode(405);
        }
        if (result == null) throw new InvalidOperationException("Handler returned no result.");
        Respond(context, result);
        return Task.CompletedTask;
    }

    void Respond(HttpContext context, IResult result)
    {
        var request = context.Request;
        // Never interpret an unread upload as a new request.
        request.KeepAlive = RequestLimits.CanReuse(request.KeepAlive, _stopped,
            request.Body is not Http11.RequestBody { Finished: false });
        if (result is IStreamingResult streaming) streaming.Execute(context);
        context.Response.Finish();
        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = result.StatusCode;
            Http11.Write(context.Response.Connection.Stream, context, result);
        }
        // Middleware can recover from a throwing endpoint. Entering it
        // prevents a second invocation, but only a finished reply counts.
        context.Responded = true;
    }

    void SelectEndpoint(HttpContext context)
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
        if (best != null) best.Select(context);
        else if (allow != null) context.AllowedMethods = string.Join(", ", allow.ToArray());
    }

    sealed class Route
    {
        internal readonly string Method;
        readonly string[] _parts;
        readonly string[] _names;
        internal readonly Endpoint Endpoint;

        internal Route(string method, string pattern, Func<HttpContext, IResult> handler)
        {
            if (string.IsNullOrEmpty(pattern) || !pattern.StartsWith('/') ||
                pattern.IndexOf('?') >= 0 || pattern.IndexOf('#') >= 0)
                throw new ArgumentException("Expected a route beginning with /.");
            Method = method;
            Endpoint = new Endpoint(handler);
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

        internal void Select(HttpContext context)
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
            context.Selected = Endpoint;
        }
    }
}
