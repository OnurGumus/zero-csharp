using System.Collections.Generic;
using System.Threading;

namespace System.Net.Http;

/// <summary>Owns idle native HTTP/1.1 connections. Configure before the first send.</summary>
public sealed class SocketsHttpHandler : IDisposable, IHasCollectionHome
{
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
    ICookieStore _cookies;
    bool _useCookies;

    /// <summary>Opt in before the first request. Assigning a container also enables cookies.</summary>
    public bool UseCookies
    {
        get => _useCookies;
        set
        {
            Configuring();
            if (value) _ = CookieContainer;
            _useCookies = value;
        }
    }

    public CookieContainer CookieContainer
    {
        get
        {
            if (_cookies == null)
            {
                using var home = _home.Enter();
                _cookies = new CookieContainer();
            }
            return (CookieContainer)_cookies;
        }
        set
        {
            Configuring();
            _cookies = value ?? throw new ArgumentNullException(nameof(value));
            _useCookies = true;
        }
    }

    internal ICookieStore Cookies => _useCookies ? _cookies : null;

    // Keep a bounded, most-recently-used list across origins. Busy sockets
    // belong to their exchange and are never visible to another caller.
    readonly HttpConnection[] _idle = new HttpConnection[4];
    readonly Lock _gate = new();
    int _count;
    bool _started, _disposed;
    bool _allowAutoRedirect = true;
    int _maxAutomaticRedirections = OperatingSystem.IsWasi() ? 20 : 50;

    /// <summary>Follow HTTP redirects. Enabled by default.</summary>
    public bool AllowAutoRedirect
    {
        get => _allowAutoRedirect;
        set { Configuring(); _allowAutoRedirect = value; }
    }

    /// <summary>Maximum native hops. Browser Fetch fixes its own limit at 20.</summary>
    public int MaxAutomaticRedirections
    {
        get => _maxAutomaticRedirections;
        set
        {
            if (value < 1) throw new ArgumentOutOfRangeException(nameof(value));
            Configuring();
            if (OperatingSystem.IsWasi() && value != 20)
                throw new PlatformNotSupportedException("Fetch controls the redirect limit.");
            _maxAutomaticRedirections = value;
        }
    }

    internal IDecompression Decoding { get; private set; }

    /// <summary>Decode the outermost supported response coding on native targets.</summary>
    public DecompressionMethods AutomaticDecompression
    {
        get => Decoding?.Methods ?? DecompressionMethods.None;
        set
        {
            Configuring();
            if (OperatingSystem.IsWasi() && value != DecompressionMethods.None)
                throw new PlatformNotSupportedException("Fetch controls decompression.");
            using var home = _home.Enter();
            Decoding = value == DecompressionMethods.None ? null : new Decompression(value);
        }
    }

    internal bool StartBrowserRequest()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(SocketsHttpHandler));
        _started = true;
        return _allowAutoRedirect;
    }

    TimeSpan _idleTimeout = TimeSpan.FromMinutes(1);
    TimeSpan _lifetime = Timeout.InfiniteTimeSpan;

    public TimeSpan PooledConnectionIdleTimeout
    {
        get => _idleTimeout;
        set { Configure(value); _idleTimeout = value; }
    }

    public TimeSpan PooledConnectionLifetime
    {
        get => _lifetime;
        set { Configure(value); _lifetime = value; }
    }

    void Configure(TimeSpan value)
    {
        if (value < TimeSpan.Zero && value != Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(nameof(value));
        Configuring();
    }

    void Configuring()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(SocketsHttpHandler));
        if (_started) throw new InvalidOperationException("The handler has already been used.");
    }

    static long Now => Clock.Monotonic / 100;

    bool Expired(HttpConnection connection, long now) =>
        PoolBounds.Expired(connection.Created, now, _lifetime.Ticks) ||
        PoolBounds.Expired(connection.Returned, now, _idleTimeout.Ticks);

    HttpConnection Remove(int index)
    {
        var connection = _idle[index];
        for (int i = index; i < _count - 1; i++) _idle[i] = _idle[i + 1];
        _idle[--_count] = null;
        return connection;
    }

    HttpConnection Rent(Endpoint endpoint)
    {
        while (true)
        {
            HttpConnection candidate = null;
            bool expired = false, closed;
            lock (_gate)
            {
                closed = _disposed;
                _started = true;
                long now = Now;
                int index = -1;
                for (int i = _count - 1; !closed && i >= 0; i--)
                {
                    if (Expired(_idle[i], now))
                    {
                        index = i;
                        expired = true;
                        break;
                    }
                    if (index < 0 && _idle[i].Matches(endpoint)) index = i;
                }
                if (index >= 0) candidate = Remove(index);
            }
            if (closed) throw new ObjectDisposedException(nameof(SocketsHttpHandler));
            if (candidate == null) return null;
            if (!expired && candidate.Quiet()) return candidate;
            candidate.Close();
        }
    }

    void Return(HttpConnection connection)
    {
        connection.Returned = Now;
        HttpConnection discard = null;
        lock (_gate)
        {
            bool drop = _disposed || Expired(connection, connection.Returned);
            int next = PoolBounds.AfterReturn(_count, _idle.Length, drop);
            if (drop) discard = connection;
            else
            {
                if (_count == _idle.Length) discard = Remove(0);
                _idle[_count] = connection;
                _count = next;
            }
        }
        discard?.Close();
    }

    internal HttpResponseMessage Send(Endpoint endpoint, string method, string headers,
        byte[] body, int limit, RequestDeadline deadline, CancellationToken token, StreamLease lease, int remaining)
    {
        var connection = Rent(endpoint) ?? HttpConnection.Open(endpoint, token);
        // zero mode skips finally on a throw. An exchange never gives a
        // partially written or partially parsed connection back to the pool.
        bool reusable = false;
        var registration = connection.AbortOnCancel(token);
        Exception error = Catch.Run(() => connection.Exchange(endpoint, method, headers,
            body, limit, lease, remaining, Decoding, token, out reusable), out HttpResponseMessage response);
        // No callback may reach a returned socket or a caller-owned response stream.
        registration.Dispose();
        if (token.IsCancellationRequested || deadline.Remaining == 0)
        {
            connection.Close();
            throw new OperationCanceledException(token);
        }
        if (error != null)
        {
            // A TLS error may have been allocated in the connection arena.
            var failure = new HttpRequestException(new string(error.Message.AsSpan()));
            connection.Close();
            throw failure;
        }
        if (lease == null || response.Content != lease) Release(connection, reusable);
        return response;
    }

    internal void Release(HttpConnection connection, bool reusable)
    {
        if (reusable && connection.Drained && connection.Quiet()) Return(connection);
        else connection.Close();
    }

    public void Dispose()
    {
        while (true)
        {
            HttpConnection connection;
            lock (_gate)
            {
                _disposed = true;
                if (_count == 0) return;
                connection = Remove(_count - 1);
            }
            connection.Close();
        }
    }
}
