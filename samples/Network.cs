// Example: networking (lib/Net.cs, lib/Sockets.cs): addresses, and TCP and
// UDP sockets that work with fibers: a server fiber accepts connections and
// gives each a fiber of its own, all on one thread. Everything goes over
// loopback (127.0.0.1), so no network is needed.
// Exit code = number of failed checks.
// Build: ./build.sh Network

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace NetworkSample;

// docs:echo-state
public sealed class Echo
{
    public required TcpListener Listener;
    public int Port;
    public int Clients;     // how many connections the server takes
    public int Served;
    public int Correct;     // clients whose echo came back right
}
// docs:end

public sealed class Secure
{
    public required TcpListener Listener;
    public int Port;
    public int Received;
    public bool Correct;
}

public sealed class Bulk
{
    public NetworkStream? Stream;
    public int Size;
    public long Received;
    public bool Ordered = true;
}

public sealed class Failures
{
    public required TcpListener Listener;
    public int Port;
    public SocketError Reset, Closed;
    public TcpClient? Victim;    // the server's end of the connection closed from another fiber
    public bool Waiting;        // its reader is about to wait
    public bool EchoedAfter;
}

public sealed class Guarded
{
    public required TcpListener Listener;
    public int Port;
    public int Served;
    public int Failed;      // connections whose serving threw
    public int Echoed;      // clients that got their echo
    public bool Dropped;    // the client whose connection failed saw it close
}

public sealed class Datagrams
{
    public required UdpClient Server, Client;
    public int Port;
    public bool Echoed;
}

public sealed class Lookup
{
    public bool Found;
    public int OthersRan;
}

// Two async methods on one connection (see Main's "Async" section).
public sealed class AsyncPair
{
    public required NetworkStream Reader, Writer;
    public byte[] Buffer = new byte[16];
    public int Read;
    public bool WriterRan;
}

// The timeouts section: a fiber that times out while another runs.
public sealed class Patience
{
    public Socket? Socket;
    public SocketError Error;
    public int OthersRan;
}

// An async echo server and its clients (the "Async server" section).
public sealed class AsyncEcho
{
    public required TcpListener Listener;
    public int Port;
    public int Clients;
    public int Correct;
}

// A socket used on another thread while this one closes it.
public sealed class CrossThread
{
    public Socket? Socket;
    public SocketError Error;
    public int Received = -1;
    public bool Done;
}

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void Section(string section)
    {
        Out.Line($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Out.Line($"  failed: {name}");
        }
    }

    static void Same(string name, string actual, string expected)
    {
        Check(name, actual == expected);
        if (actual != expected)
            Out.Line($"    got \"{actual}\", expected \"{expected}\"");
    }

    static bool Same(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        if (a.Length != b.Length)
            return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i])
                return false;
        return true;
    }

    // Reads until the stream ends, and says why it did: Success if the
    // other end finished, or how the connection broke.
    static SocketError DrainUntilBroken(TcpClient client, Failures? waiting)
    {
        NetworkStream stream = client.GetStream();
        Span<byte> buffer = stackalloc byte[64];
        if (waiting != null)
            waiting.Waiting = true;
        while (stream.Read(buffer) > 0) { }
        return stream.Error;
    }

    // docs:serve
    // Each connection gets a fiber: it reads what the client sends and
    // writes it back, until the client shuts its sending down.
    static void Serve(TcpClient client)
    {
        Span<byte> buffer = stackalloc byte[512];
        using NetworkStream stream = client.GetStream();
        int n;
        while ((n = stream.Read(buffer)) > 0)
            stream.Write(buffer.Slice(0, n));
    }
    // docs:end

    // docs:encrypted-handshake
    // Both ends send a fresh X25519 public key and agree on a secret; the
    // stream then makes keys from it and random bytes each end adds.
    // Nothing here proves who is at the other end: that's what TLS's
    // certificates add.
    static EncryptedStream Encrypt(NetworkStream stream, bool isInitiator)
    {
        Span<byte> mine = stackalloc byte[32], myPublic = stackalloc byte[32];
        Span<byte> theirPublic = stackalloc byte[32], shared = stackalloc byte[32];
        X25519.GeneratePrivateKey(mine);
        X25519.GetPublicKey(mine, myPublic);
        stream.Write(myPublic);
        stream.ReadExactly(theirPublic);
        if (!X25519.TryGetSharedSecret(mine, theirPublic, shared))
            throw new IOException("the other end sent a bad key");
        EncryptedStream secure =
            EncryptedStream.FromSharedSecret(stream, shared, isInitiator);
        CryptographicOperations.ZeroMemory(mine);
        CryptographicOperations.ZeroMemory(shared);
        return secure;
    }
    // docs:end

    // docs:serve-catch
    // The same with a Catch.Run of its own, which every fiber that should
    // survive a throw needs: a throw while serving (here, for a message
    // that starts with '!') ends this connection, not the program.
    static bool ServeGuarded(TcpClient client)
    {
        Exception? error = Catch.Run(ref client, static (ref TcpClient c) =>
        {
            Span<byte> buffer = stackalloc byte[512];
            using NetworkStream stream = c.GetStream();
            int n;
            while ((n = stream.Read(buffer)) > 0)
            {
                if (buffer[0] == (byte)'!')
                    throw new IOException("a bad request");
                stream.Write(buffer.Slice(0, n));
            }
        });
        client.Dispose(); // runs either way: Catch.Run always returns
        return error == null;
    }
    // docs:end

    static async Task ReadAsync(AsyncPair p)
    {
        await Task.Yield(); // from here on, in the async methods' fiber
        p.Read = p.Reader.Read(p.Buffer);
    }

    static async Task WriteAsync(AsyncPair p)
    {
        await Task.Yield();
        p.WriterRan = true;
        p.Writer.Write("hello"u8);
    }

    // docs:async-serve
    // The async way: each connection is an async method rather than a
    // fiber. A wait costs no fiber, so thousands of connections can wait
    // at once.
    static async Task ServeAsync(TcpClient client)
    {
        using NetworkStream stream = client.GetStream();
        byte[] buffer = new byte[512];
        int n;
        while ((n = await stream.ReadAsync(buffer)) > 0)
            await stream.WriteAsync(buffer.AsMemory(0, n));
    }
    // docs:end

    static async Task AcceptAsync(AsyncEcho e)
    {
        for (int i = 0; i < e.Clients; i++)
        {
            TcpClient client = await e.Listener.AcceptTcpClientAsync();
            _ = ServeAsync(client);
        }
    }

    static async Task ClientAsync(AsyncEcho e, int id)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, e.Port);
        NetworkStream stream = client.GetStream();
        byte[] message = new byte[100];
        message.AsSpan().Fill((byte)id);
        await stream.WriteAsync(message);
        client.Client!.Shutdown(SocketShutdown.Send);
        byte[] back = new byte[100];
        await stream.ReadExactlyAsync(back);
        if (Same(back, message) && await stream.ReadAsync(back) == 0)
            e.Correct++;
    }

    // Round trips of one byte over a connection: what the loop allocates
    // once it's going.
    static async Task<long> PingPongAsync(NetworkStream a, NetworkStream b, int rounds)
    {
        byte[] ping = [1], pong = new byte[1];
        long before = 0;
        for (int i = 0; i < rounds + 10; i++)
        {
            if (i == 10)
                before = GC.GetTotalAllocatedBytes(); // after warming up
            ValueTask<int> reading = b.ReadAsync(pong); // waits
            await a.WriteAsync(ping);
            if (await reading != 1)
                return -1;
        }
        return GC.GetTotalAllocatedBytes() - before;
    }

    static async Task AsyncChecksAsync()
    {
        // An echo server and clients, all async methods.
        var echo = new AsyncEcho { Listener = new TcpListener(IPAddress.Loopback, 0), Clients = 50 };
        echo.Listener.Start();
        echo.Port = ((IPEndPoint)echo.Listener.LocalEndpoint).Port;
        Task server = AcceptAsync(echo);
        var clients = new Task[echo.Clients];
        for (int id = 0; id < clients.Length; id++)
            clients[id] = ClientAsync(echo, id);
        await Task.WhenAll(clients);
        await server;
        Check("every echo came back", echo.Correct == echo.Clients);

        var pair = new TcpListener(IPAddress.Loopback, 0);
        pair.Start();
        using var near = new TcpClient();
        Task connecting = near.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)pair.LocalEndpoint).Port);
        using TcpClient far = await pair.AcceptTcpClientAsync();
        await connecting;
        NetworkStream a = near.GetStream(), b = far.GetStream();
        long allocated = await PingPongAsync(a, b, 100);
        Check($"a round trip allocates nothing ({allocated} bytes)", allocated == 0);

        IPAddress[] local = await Dns.GetHostAddressesAsync("localhost");
        Check("name looked up", local.Length > 0);
        using (var named = new TcpClient())
        {
            await named.ConnectAsync("localhost", ((IPEndPoint)pair.LocalEndpoint).Port);
            Check("connected by name", named.Connected);
            using TcpClient answer = await pair.AcceptTcpClientAsync();
        }
        Section("Async server");

        // docs:cancel
        // Canceled or timed out, NetworkStream's ReadAsync returns 0, and
        // Error says why; the stream stays usable. So a timeout doesn't
        // need an await of a canceled task, which would end the program.
        byte[] buffer = new byte[16];
        using (var cts = new CancellationTokenSource(30))
        {
            int n = await a.ReadAsync(buffer, cts.Token);
            // n is 0, and a.Error is SocketError.OperationAborted
            Check("canceled read", n == 0 && a.Error == SocketError.OperationAborted);
        }
        a.ReadTimeout = 30; // milliseconds, for ReadAsync too
        int timedOut = await a.ReadAsync(buffer);
        // timedOut is 0, and a.Error is SocketError.TimedOut
        // docs:end
        Check("timed out read", timedOut == 0 && a.Error == SocketError.TimedOut);
        a.ReadTimeout = Timeout.Infinite;
        await b.WriteAsync("z"u8.ToArray());
        Check("read after", await a.ReadAsync(buffer) == 1 && buffer[0] == 'z' && a.Error == SocketError.Success);

        // Socket's own methods cancel their task, as in .NET.
        var source = new CancellationTokenSource();
        Task<int> receiving = near.Client!.ReceiveAsync(buffer, source.Token).AsTask();
        Task<Socket> accepting = pair.AcceptSocketAsync(source.Token).AsTask();
        source.Cancel();
        Check("receive canceled", receiving.IsCanceled);
        Check("accept canceled", accepting.IsCanceled);
        await b.WriteAsync("w"u8.ToArray());
        Check("socket receive after", await near.Client!.ReceiveAsync(buffer) == 1 && buffer[0] == 'w');

        // Closing the socket wakes a read waiting on it.
        ValueTask<int> orphan = b.ReadAsync(buffer);
        far.Client!.Close();
        Check("closed under a read", await orphan == 0 && b.Error == SocketError.OperationAborted);
        Check("stays closed", await b.ReadAsync(buffer) == 0 && b.Error == SocketError.OperationAborted);

        // UDP.
        using var udpServer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var udpClient = new UdpClient();
        var to = new IPEndPoint(IPAddress.Loopback, ((IPEndPoint)udpServer.Client!.LocalEndPoint!).Port);
        Task<UdpReceiveResult> datagram = udpServer.ReceiveAsync();
        await udpClient.SendAsync("ping"u8.ToArray(), to);
        UdpReceiveResult got = await datagram;
        Check("datagram", Same(got.Buffer, "ping"u8) && got.RemoteEndPoint.Port == ((IPEndPoint)udpClient.Client!.LocalEndPoint!).Port);
        echo.Listener.Stop();

        // docs:stop
        // Stopping the listener faults the accept that waits on it. Awaited
        // as a plain Task with SuppressThrowing, it doesn't throw: the loop
        // looks at IsCompletedSuccessfully instead.
        Task<TcpClient> next = pair.AcceptTcpClientAsync();
        pair.Stop();
        await ((Task)next).ConfigureAwait(
            ConfigureAwaitOptions.SuppressThrowing);
        bool stopped = !next.IsCompletedSuccessfully; // true
        // docs:end
        Check("accept loop stopped", stopped);
        Section("Async errors");
    }

    // A connected pair over loopback, with the listener that made it.
    static TcpClient Connected(TcpListener listener, out TcpClient other)
    {
        var client = new TcpClient();
        client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        other = listener.AcceptTcpClient();
        return client;
    }

    // A port nothing listens on.
    static int ClosedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    static void ConnectDeadline()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        EndPoint target = listener.LocalEndpoint;
        using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
        {
            Check("invalid limit", !socket.TryConnect(target, -2, out var error)
                && error == SocketError.InvalidArgument);
            Check("expired before connect", !socket.TryConnect(target, 0, out error)
                && error == SocketError.TimedOut && !socket.Connected);
            Check("connect with time left", socket.TryConnect(target, 5000, out error)
                && error == SocketError.Success && socket.Connected);
            listener.AcceptTcpClient().Dispose();
        }
        listener.Stop();
        using var refused = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        Check("refused before timeout", !refused.TryConnect(target, 5000, out var failure)
            && failure == SocketError.ConnectionRefused);
        Section("Connect deadline");
    }

    // A host name's addresses are tried in turn, each on a new socket: on
    // macOS a socket whose connect failed can't try again. "localhost" is
    // ::1 first there, which a listener on 127.0.0.1 refuses.
    static void ConnectByName()
    {
        var v4 = new TcpListener(IPAddress.Loopback, 0);
        v4.Start();
        int port = ((IPEndPoint)v4.LocalEndpoint).Port;
        using (var dual = new Socket(SocketType.Stream, ProtocolType.Tcp))
        {
            dual.NoDelay = true;
            bool connected = dual.TryConnect("localhost", port, out SocketError error);
            Check($"a dual-mode socket connects by name ({error})", connected);
            Check("its options stay", dual.NoDelay && dual.DualMode == (dual.AddressFamily == AddressFamily.InterNetworkV6));
            if (connected)
                v4.AcceptSocket().Dispose();
        }
        v4.Stop();
        Section("Connect by name");
    }

    // One TcpClient for both kinds of address, with the options set before
    // it connects. IPv4 comes and goes as ::ffff:127.0.0.1.
    static async Task ConnectEitherWay()
    {
        var v4 = new TcpListener(IPAddress.Loopback, 0);
        v4.Start();
        int port = ((IPEndPoint)v4.LocalEndpoint).Port;
        using (var client = new TcpClient { NoDelay = true, ReceiveTimeout = 1234 })
        {
            client.Connect(IPAddress.Loopback, port);
            bool v6 = client.Client!.AddressFamily == AddressFamily.InterNetworkV6;
            Same("remote", client.Client.RemoteEndPoint!.ToString(), (v6 ? "[::ffff:127.0.0.1]:" : "127.0.0.1:") + port);
            Check("options", client.NoDelay && client.ReceiveTimeout == 1234);
            v4.AcceptSocket().Dispose();
        }
        using (var client = new TcpClient("localhost", port))
        {
            Check("by name", client.Connected);
            v4.AcceptSocket().Dispose();
        }
        using (var client = new TcpClient(AddressFamily.InterNetwork))
        {
            Exception? error = Catch.Run(() => client.Connect(IPAddress.IPv6Loopback, port));
            Check($"an IPv4 client refuses IPv6 ({error?.Message})",
                error is SocketException { SocketErrorCode: SocketError.AddressFamilyNotSupported });
        }
        v4.Stop();

        // Create's listener takes both kinds, on every address.
        var both = TcpListener.Create(0);
        both.Start();
        using (var client = new TcpClient(AddressFamily.InterNetwork))
        {
            client.Connect(IPAddress.Loopback, ((IPEndPoint)both.LocalEndpoint).Port);
            using Socket other = both.AcceptSocket();
            Check("TcpListener.Create", client.Connected && other.DualMode == (other.AddressFamily == AddressFamily.InterNetworkV6));
        }
        both.Stop();
        Section("IPv4 by TcpClient");

        // A container may have no IPv6 address, not even ::1: then only the
        // reason is checked, as often, so that the output is the same.
        TcpListener? listener = null;
        Exception? none = Catch.Run(() => { listener = new TcpListener(IPAddress.IPv6Loopback, 0); listener.Start(); });
        if (none == null)
        {
            port = ((IPEndPoint)listener!.LocalEndpoint).Port;
            using (var client = new TcpClient())
            {
                client.Connect(IPAddress.IPv6Loopback, port);
                Same("remote", client.Client!.RemoteEndPoint!.ToString(), "[::1]:" + port);
                byte[] hello = [1, 2, 3], back = new byte[3];
                using TcpClient other = listener.AcceptTcpClient();
                client.GetStream().Write(hello);
                other.GetStream().ReadExactly(back);
                Check("sent", Same(back, hello));
            }
            using (var client = new TcpClient())
            {
                Task connecting = client.ConnectAsync(IPAddress.IPv6Loopback, port);
                using TcpClient other = await listener.AcceptTcpClientAsync();
                await connecting;
                Check("async", client.Connected);
            }
            using (var client = new TcpClient())
            {
                client.Connect("::1", port);
                Check("by its text", client.Connected);
            }
            using (var only6 = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp))
                Check("not dual-mode: refuses IPv4", !only6.TryConnect("127.0.0.1", port, out SocketError refused)
                    && refused == SocketError.AddressFamilyNotSupported
                    && Catch.Run(() => only6.Connect("127.0.0.1", port)) is NotSupportedException);
            using (var bound = new Socket(SocketType.Stream, ProtocolType.Tcp))
            {
                // Linux takes IPv4 from a socket bound to an IPv6 address.
                bound.Bind(new IPEndPoint(IPAddress.IPv6Loopback, 0));
                Exception? error = Catch.Run(() => bound.Connect(IPAddress.Loopback, port));
                Check($"DualMode after Bind ({bound.DualMode}, {error?.Message})", !(bound.DualMode && OperatingSystem.IsLinux())
                    && error is NotSupportedException == !bound.DualMode);
            }
            listener.Stop();
        }
        else
        {
            for (int i = 0; i < 6; i++)
                Check(none.Message, none is SocketException { SocketErrorCode: SocketError.AddressNotAvailable or SocketError.AddressFamilyNotSupported });
        }
        Section("IPv6 by TcpClient");
    }

    // An address of the family a socket isn't for: what throws, throws; what
    // reports failures another way does that.
    static async Task WrongFamily()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var six = new IPEndPoint(IPAddress.IPv6Loopback, 9);
        byte[] bytes = new byte[4];
        using (var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
        {
            Check("Bind", Unsupported(Catch.Run(() => tcp.Bind(six))));
            Check("Connect", Unsupported(Catch.Run(() => tcp.Connect(six))));
            Check("Connect, address", Catch.Run(() => tcp.Connect(six.Address, six.Port)) is NotSupportedException);
            Check("Connect, text", Catch.Run(() => tcp.Connect("::1", six.Port)) is NotSupportedException);
            Check("TryConnect", !tcp.TryConnect(six, out SocketError error) && error == SocketError.AddressFamilyNotSupported);
            Check("TryConnect, text", !tcp.TryConnect("::1", six.Port, out error) && error == SocketError.AddressFamilyNotSupported);
            Check("ConnectAsync", Catch.Run(() => { tcp.ConnectAsync(six); }) is NotSupportedException);
            Check("ConnectAsync, address", Catch.Run(() => { tcp.ConnectAsync(six.Address, six.Port); }) is NotSupportedException);
            Check("ConnectAsync, text", Catch.Run(() => { tcp.ConnectAsync("::1", six.Port); }) is NotSupportedException);
            Check("ConnectAsync, canceled", tcp.ConnectAsync(six, new CancellationToken(true)).IsCanceled);
            Check("ConnectAsync, text, canceled", tcp.ConnectAsync("::1", six.Port, new CancellationToken(true)).IsCanceled);
            Check("connects after that", tcp.TryConnect(listener.LocalEndpoint, out _));
            tcp.Close();
            Check("TryConnect, closed", !tcp.TryConnect(six, out error) && error == SocketError.OperationAborted);
            Check("TryConnect, text, closed", !tcp.TryConnect("::1", six.Port, out error) && error == SocketError.OperationAborted);
            Check("Connect, closed", Catch.Run(() => tcp.Connect(six.Address, six.Port)) is ObjectDisposedException);
            Check("ConnectAsync, closed", Catch.Run(() => { tcp.ConnectAsync("::1", six.Port); }) is ObjectDisposedException);
            // The same for addresses of its own family.
            foreach (string host in new[] { "127.0.0.1", "localhost" })
            {
                Check($"Connect, {host}, closed", Catch.Run(() => tcp.Connect(host, six.Port)) is ObjectDisposedException);
                Check($"ConnectAsync, {host}, closed", Catch.Run(() => { tcp.ConnectAsync(host, six.Port); }) is ObjectDisposedException);
                Check($"ConnectAsync, {host}, closed, canceled", tcp.ConnectAsync(host, six.Port, new CancellationToken(true)).IsCanceled);
            }
            Check("Connect, endpoint, closed", Catch.Run(() => tcp.Connect(listener.LocalEndpoint)) is ObjectDisposedException);
        }
        listener.Stop();
        using (var client = new TcpClient(AddressFamily.InterNetwork))
        {
            Check("TcpClient.Connect", Unsupported(Catch.Run(() => client.Connect(six))));
            Check("TcpClient.Connect, address", Unsupported(Catch.Run(() => client.Connect(six.Address, six.Port))));
            Check("TcpClient.Connect, text", Catch.Run(() => client.Connect("::1", six.Port)) is NotSupportedException);
            Check("TcpClient.ConnectAsync, text", Catch.Run(() => { client.ConnectAsync("::1", six.Port); }) is NotSupportedException);
            Check("TcpClient.ConnectAsync", Catch.Run(() => { client.ConnectAsync(six); }) is NotSupportedException);
            Check("TcpClient.ConnectAsync, address", Catch.Run(() => { client.ConnectAsync(six.Address, six.Port); }) is NotSupportedException);
        }
        using (var udp = new UdpClient())
        {
            Check("UdpClient.Connect, text", Catch.Run(() => udp.Connect("::1", six.Port))
                is SocketException { SocketErrorCode: SocketError.NotConnected });
            Check("Send", Unsupported(Catch.Run(() => udp.Send(bytes, six))));
            Task<int> sending = udp.SendAsync(bytes, 4, six);
            Check("SendAsync's task", sending.IsFaulted);
            Check("SendAsync", Unsupported(await Catch.RunAsync(async () => await sending)));
            sending = udp.Client!.SendToAsync(bytes, six).AsTask();
            Check("SendToAsync's task", sending.IsFaulted);
            Check("SendToAsync", Unsupported(await Catch.RunAsync(async () => await sending)));
            udp.Client.Close();
            Check("UdpClient.Connect, closed", Catch.Run(() => udp.Connect("127.0.0.1", six.Port)) is ObjectDisposedException);
        }
        Section("Wrong address family");
    }

    static bool Unsupported(Exception? error)
        => error is SocketException { SocketErrorCode: SocketError.AddressFamilyNotSupported };

    static async Task ConnectByNameAsync()
    {
        var v4 = new TcpListener(IPAddress.Loopback, 0);
        v4.Start();
        int port = ((IPEndPoint)v4.LocalEndpoint).Port;
        using (var dual = new Socket(SocketType.Stream, ProtocolType.Tcp))
        {
            Exception? error = await Catch.RunAsync(async () => await dual.ConnectAsync("localhost", port));
            Check($"a dual-mode socket connects by name, async ({error?.Message})", error == null && dual.Connected);
            if (dual.Connected)
                (await v4.AcceptSocketAsync()).Dispose();
        }
        v4.Stop();
        Section("Connect by name, async");
    }

    // As .NET 11 does: closing a socket faults the operations waiting on it
    // with OperationAborted; a failure found at once comes in the task too
    // (the call doesn't throw), but a call on a closed socket throws
    // ObjectDisposedException.
    static async Task ClosedAndFailedAsync()
    {
        bool windows = Path.Separator == '\\';
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        TcpClient near = Connected(listener, out TcpClient far);
        byte[] buffer = new byte[16];
        Task<int> waiting = near.Client!.ReceiveAsync(buffer).AsTask();
        near.Client!.Close();
        await ((Task)waiting).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Check($"closed under a receive: faulted ({waiting.Status})",
            waiting.Exception is SocketException { SocketErrorCode: SocketError.OperationAborted });
        Exception? thrown = Catch.Run(() => near.Client!.ReceiveAsync(buffer));
        Check($"a receive on a closed socket throws ObjectDisposedException ({thrown?.Message})",
            thrown is ObjectDisposedException);
        near.Dispose();
        far.Dispose();

        var stopping = new TcpListener(IPAddress.Loopback, 0);
        stopping.Start();
        Task<TcpClient> accepting = stopping.AcceptTcpClientAsync();
        stopping.Stop();
        await ((Task)accepting).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Check($"stopped under an accept: faulted ({accepting.Status})",
            accepting.Exception is SocketException { SocketErrorCode: SocketError.OperationAborted });

        // A reset that has already come: the receive's task faults, and
        // the call itself doesn't throw.
        near = Connected(listener, out far);
        far.Client!.LingerState = new LingerOption(true, 0);
        far.Dispose();
        Fiber.Sleep(50);
        Task<int>? receiving = null;
        thrown = Catch.Run(() => { receiving = near.Client!.ReceiveAsync(buffer).AsTask(); });
        if (receiving != null)
            await ((Task)receiving).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        // Wine closes in order (see the Errors section): the receive ends.
        bool wine = windows && receiving != null && receiving.Status == TaskStatus.RanToCompletion;
        Check($"a reset found at once faults the task ({thrown?.Message})",
            thrown == null && (wine || receiving?.Exception is SocketException { SocketErrorCode: SocketError.ConnectionReset }));
        near.Dispose();

        // Two refused connects: both tasks fault, WhenAll gets them.
        using var first = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        using var second = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var nowhere = new IPEndPoint(IPAddress.Loopback, ClosedPort());
        Task? both = null;
        thrown = Catch.Run(() => { both = Task.WhenAll(first.ConnectAsync(nowhere), second.ConnectAsync(nowhere)); });
        if (both != null)
            await both.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Check($"refused connects fault their tasks ({thrown?.Message})",
            thrown == null && both?.Exception is SocketException { SocketErrorCode: SocketError.ConnectionRefused });

        // The exception is made where the socket was, not in the object
        // scope that happens to be open where the operation fails.
        near = Connected(listener, out far);
        waiting = near.Client!.ReceiveAsync(buffer).AsTask();
        Arena arena = Arena.Create(16 * 1024);
        Arena.ObjectScope objects;
        unsafe { objects = arena.OpenObjectScope(); } // SAFETY: nothing made inside is kept
        using (objects)
            near.Client!.Close();
        unsafe { objects = arena.OpenObjectScope(); } // SAFETY: nothing made inside is kept
        using (objects)
            new byte[8 * 1024].AsSpan().Fill(0xFF);
        await ((Task)waiting).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Check("the failure outlives the scope it happened in",
            waiting.Exception is SocketException { SocketErrorCode: SocketError.OperationAborted });
        unsafe { arena.Destroy(); } // SAFETY: nothing from it is kept
        near.Dispose();
        far.Dispose();

        // Connecting by name inside a Catch.RunAsync gives the socket made
        // outside a new handle: a throw there mustn't close it.
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var v4 = new TcpListener(IPAddress.Loopback, 0);
        v4.Start();
        using (var dual = new Socket(SocketType.Stream, ProtocolType.Tcp))
        {
            Exception? error = await Catch.RunAsync(async () =>
            {
                await dual.ConnectAsync("localhost", ((IPEndPoint)v4.LocalEndpoint).Port);
                throw new IOException("after connecting");
            });
            Check($"a throw after connecting by name leaves the socket open ({error?.Message})",
                error is IOException && dual.Connected);
        }
        // Closing the middle record and keeping the newest must leave
        // the oldest tracked, even while the method has no stack frame.
        Socket[] sockets = new Socket[3];
        var pause = new TaskCompletionSource<int>();
        Task<Exception?> failing = Catch.RunAsync(async () =>
        {
            for (int i = 0; i < sockets.Length; i++)
                sockets[i] = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            await pause.Task;
            throw new IOException("after a wait");
        });
        sockets[1].Dispose();
        Catch.Keep(sockets[2]);
        pause.SetResult(0);
        Check("a throw after a wait closes only the remaining socket",
            await failing is IOException && sockets[0].Handle == -1
            && sockets[1].Handle == -1 && sockets[2].Handle != -1);
        sockets[2].Dispose();
        Check("another thread can close and keep sockets across two waits",
            await SuspendedSockets());
        v4.Stop();
        listener.Stop();
        Section("Closed and failed, async");
    }

    // A worker unlinks the middle and head, then a different head after
    // resumption. Repeating makes the same records serve different owners.
    static async Task<bool> SuspendedSockets()
    {
        for (int round = 0; round < 32; round++)
        {
            var first = new TaskCompletionSource<int>();
            var ready = new TaskCompletionSource<int>();
            var second = new TaskCompletionSource<int>();
            var sockets = new Socket[4];
            Catch.Deferred registration = default;
            bool canceled = false, ran = false;
            Task<Exception?> result = Catch.RunAsync(async () =>
            {
                for (int i = 0; i < 3; i++)
                    sockets[i] = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                registration = Catch.Defer(() => ran = true);
                await first.Task;
                sockets[3] = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                ready.SetResult(1);
                await second.Task;
                throw new IOException("after the second wait");
            });
            await Task.RunOnThread(() =>
            {
                canceled = registration.Cancel();
                sockets[1].Dispose();
                Catch.Keep(sockets[2]);
            });
            first.SetResult(1);
            await ready.Task;
            await Task.RunOnThread(() => sockets[3].Dispose());
            second.SetResult(1);
            Exception? error = await result;
            bool ok = canceled && !ran && error is IOException && sockets[0].Handle == -1
                && sockets[1].Handle == -1 && sockets[2].Handle != -1
                && sockets[3].Handle == -1;
            sockets[2].Dispose();
            if (!ok)
                return false;
        }
        return true;
    }

    // A Catch.Run that closes a socket after a throw wakes another
    // thread's wait on it, as Close does.
    static void ClosedByCatch()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var receive = new CrossThread();
        Task? receiving = null;
        Exception? error = Catch.Run(() =>
        {
            // Only this end inside: the other, accepted after, stays open.
            var near = new TcpClient();
            near.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            receive.Socket = near.Client;
            receiving = Task.RunOnThread(() =>
            {
                Span<byte> one = stackalloc byte[1];
                receive.Received = receive.Socket!.Receive(one, SocketFlags.None, out receive.Error);
            });
            Fiber.Sleep(100); // until it waits
            throw new IOException("closes near");
        });
        TcpClient far = listener.AcceptTcpClient();
        // A connection made now may get the closed one's number.
        using (TcpClient after = Connected(listener, out TcpClient peer))
        {
            peer.GetStream().Write("X"u8);
            receiving!.Wait();
            peer.Dispose();
        }
        Check($"a receive on another thread stops ({receive.Error}, {receive.Received})",
            error is IOException && receive.Error == SocketError.OperationAborted && receive.Received == 0);
        far.Dispose();

        // Connecting by name gives a socket made outside a new handle
        // (Socket.Renew): a throw in the Catch.Run around mustn't close it.
        using (var dual = new Socket(SocketType.Stream, ProtocolType.Tcp))
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            error = Catch.Run(() =>
            {
                dual.TryConnect("localhost", port, out _);
                throw new IOException("after connecting");
            });
            Check("a throw after connecting by name leaves the socket open", error is IOException && dual.Connected);
            if (dual.Connected)
                listener.AcceptSocket().Dispose();
        }
        listener.Stop();
        Section("Closed by a Catch.Run");
    }

    // The other end of a closed socket reads the end of the stream (0):
    // the socket really was closed, not left open on Fiber.Closing.
    static bool SeesClose(TcpClient far)
    {
        far.Client!.ReceiveTimeout = 5000;
        Span<byte> rest = stackalloc byte[16];
        int n;
        while ((n = far.Client!.Receive(rest, SocketFlags.None, out SocketError error)) > 0) { }
        return n == 0;
    }

    // Races, many times over, with the timing moved a little each round:
    // a thread waits on a socket while this one closes it (Close, a
    // listener's Stop, a Catch.Run's throw), sometimes as its call finishes
    // with a byte that comes at the same moment. Every wait must end, with
    // OperationAborted or the byte, and every socket must really close.
    static void CloseRaces()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        int wrong = 0, open = 0;
        const int Rounds = 40;
        for (int round = 0; round < Rounds; round++)
        {
            int pause = round % 4; // milliseconds: before, while or after the other thread starts waiting

            // Close.
            TcpClient near = Connected(listener, out TcpClient far);
            var waiter = new CrossThread { Socket = near.Client };
            Task waiting = Task.RunOnThread(() =>
            {
                Span<byte> one = stackalloc byte[1];
                waiter.Received = waiter.Socket!.Receive(one, SocketFlags.None, out waiter.Error);
            });
            Fiber.Sleep(pause);
            near.Dispose();
            waiting.Wait();
            if (waiter.Error != SocketError.OperationAborted)
                wrong++;
            if (!SeesClose(far))
                open++;
            far.Dispose();

            // A listener's Stop.
            var stopping = new TcpListener(IPAddress.Loopback, 0);
            stopping.Start();
            var accept = new CrossThread { Socket = stopping.Server };
            Task accepting = Task.RunOnThread(() => accept.Socket!.TryAccept(out _, out accept.Error));
            Fiber.Sleep(pause);
            stopping.Stop();
            accepting.Wait();
            if (accept.Error != SocketError.OperationAborted)
                wrong++;

            // A Catch.Run's throw, while a byte may be finishing the call.
            var caught = new CrossThread();
            Task? receiving = null;
            Exception? error = Catch.Run(() =>
            {
                var inside = new TcpClient();
                inside.Connect(IPAddress.Loopback, port);
                caught.Socket = inside.Client;
                receiving = Task.RunOnThread(() =>
                {
                    Span<byte> one = stackalloc byte[1];
                    caught.Received = caught.Socket!.Receive(one, SocketFlags.None, out caught.Error);
                });
                Fiber.Sleep(pause);
                throw new IOException("closes inside");
            });
            far = listener.AcceptTcpClient();
            if (round % 2 == 0)
                far.Client!.Send("y"u8, SocketFlags.None, out _);
            receiving!.Wait();
            bool ended = caught.Error == SocketError.OperationAborted || (caught.Error == SocketError.Success && caught.Received == 1);
            if (!(error is IOException) || !ended)
                wrong++;
            if (!SeesClose(far))
                open++;
            far.Dispose();
        }
        Check($"every wait ended as it should ({wrong} wrong of {Rounds * 3})", wrong == 0);
        Check($"every socket closed ({open} left open)", open == 0);
        listener.Stop();
        Section("Close races");
    }

    // A failure after an async operation waited faults its task, as in
    // .NET: the await throws it, where a Catch.RunAsync gets it.
    static async Task FailuresFaultTheTask()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using TcpClient near = Connected(listener, out TcpClient far);
        byte[] buffer = new byte[16];
        Task<Exception?> receiving = Catch.RunAsync(async () => await near.Client!.ReceiveAsync(buffer));
        far.Client!.LingerState = new LingerOption(true, 0);
        far.Dispose(); // resets the connection
        Exception? reset = await receiving;
        // Wine closes in order even with LingerOption(true, 0) (see the
        // Errors section): there the receive may simply end.
        bool wine = Path.Separator == '\\' && reset == null;
        Check($"a reset while receiving ({reset?.Message})",
            reset is SocketException { SocketErrorCode: SocketError.ConnectionReset } || wine);

        using var refused = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        Exception? error = await Catch.RunAsync(async () =>
            await refused.ConnectAsync(new IPEndPoint(IPAddress.Loopback, ClosedPort())));
        Check($"a refused connect ({error?.Message})",
            error is SocketException { SocketErrorCode: SocketError.ConnectionRefused });
        listener.Stop();
        Section("Async failures");
    }

    // Closing a socket that another thread waits on wakes the wait, which
    // fails with OperationAborted: outside a fiber, and in a fiber of that
    // thread's Fiber.Run.
    static void CloseFromAnotherThread()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var accept = new CrossThread { Socket = listener.Server };
        Task accepting = Task.RunOnThread(() => accept.Socket!.TryAccept(out _, out accept.Error));
        Fiber.Sleep(100); // until it waits
        listener.Stop();
        accepting.Wait();
        Check($"an accept on another thread stops ({accept.Error})", accept.Error == SocketError.OperationAborted);

        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        TcpClient near = Connected(listener, out TcpClient far);
        var receive = new CrossThread { Socket = near.Client };
        Task receiving = Task.RunOnThread(() =>
        {
            Span<byte> one = stackalloc byte[1];
            receive.Received = receive.Socket!.Receive(one, SocketFlags.None, out receive.Error);
        });
        Fiber.Sleep(100);
        near.Dispose();
        receiving!.Wait();
        Check($"a receive on another thread stops ({receive.Error})", receive.Error == SocketError.OperationAborted);
        far.Dispose();

        // In a fiber there, with another fiber that keeps that thread's
        // Fiber.Run polling. A connection made after the close may get the
        // same number: what comes on it mustn't reach the old one's reader.
        near = Connected(listener, out far);
        var fiber = new CrossThread { Socket = near.Client };
        Task running = Task.RunOnThread(() =>
        {
            Fiber.Spawn(fiber, static c =>
            {
                Span<byte> one = stackalloc byte[1];
                c.Received = c.Socket!.Receive(one, SocketFlags.None, out c.Error);
                c.Done = true;
            });
            Fiber.Spawn(fiber, static c =>
            {
                for (int i = 0; i < 300 && !c.Done; i++)
                    Fiber.Sleep(10);
            });
            Fiber.Run();
        });
        Fiber.Sleep(100);
        near.Dispose();
        using (TcpClient after = Connected(listener, out TcpClient peer))
        {
            peer.GetStream().Write("X"u8);
            running.Wait();
            peer.Dispose();
        }
        Check($"a fiber's receive on another thread stops ({fiber.Error}, {fiber.Received})",
            fiber.Error == SocketError.OperationAborted && fiber.Received == 0);
        far.Dispose();
        listener.Stop();
        Section("Closed from another thread");
    }

    // What a socket or client makes on first use (a stream, an async
    // operation, a buffer) lives as long as it does, even when that use is
    // inside an object scope that ends first.
    static void MadeOnFirstUse()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using TcpClient near = Connected(listener, out TcpClient far);
        using var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var sender = new UdpClient();
        var to = new IPEndPoint(IPAddress.Loopback, ((IPEndPoint)receiver.Client!.LocalEndPoint!).Port);
        byte[] buffer = new byte[16];
        Arena arena = Arena.Create(64 * 1024);
        Arena.ObjectScope objects;
        unsafe { objects = arena.OpenObjectScope(); } // SAFETY: what's made inside is the test
        using (objects)
        {
            near.GetStream().Write("a"u8);
            near.Client!.SendAsync(new byte[] { (byte)'b' }).AsTask().Wait();
            far.Client!.ReceiveAsync(buffer).AsTask().Wait();
            sender.Send("c"u8, to);
            receiver.ReceiveAsync().Wait();
        }
        // The arena's memory, used again, now holds something else.
        unsafe { objects = arena.OpenObjectScope(); } // SAFETY: nothing made inside is kept
        using (objects)
            new byte[16 * 1024].AsSpan().Fill(0xFF);
        near.GetStream().Write("d"u8);
        near.Client!.SendAsync(new byte[] { (byte)'e' }).AsTask().Wait();
        int n = 0;
        for (int i = 0; i < 5 && (n == 0 || buffer[n - 1] != (byte)'e'); i++)
            n = far.Client!.ReceiveAsync(buffer).AsTask().Result; // "b" may come first
        sender.Send("f"u8, to);
        UdpReceiveResult datagram = receiver.ReceiveAsync().Result;
        Check("a stream and async operations made inside a scope",
            n > 0 && buffer[n - 1] == (byte)'e' && Same(datagram.Buffer, "f"u8));
        far.Dispose();
        listener.Stop();
        unsafe { arena.Destroy(); } // SAFETY: nothing from it is kept
        Section("Made on first use");
    }

    // A write cut off by WriteTimeout leaves the stream unable to write:
    // a later write would follow the cut-off bytes, and the other end
    // couldn't tell where one ends.
    static void CutWrite()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using TcpClient near = Connected(listener, out TcpClient far);
        NetworkStream writing = near.GetStream();
        writing.WriteTimeout = 50;
        const int Chunk = 1_000_003;
        byte[] chunk = new byte[Chunk];
        for (int i = 0; i < 256 && writing.Error == SocketError.Success; i++)
            writing.Write(chunk);
        Check("timed out", writing.Error == SocketError.TimedOut && writing.LastWriteError == SocketError.TimedOut);
        // The other end reads some, so there's room for the next write.
        NetworkStream reading = far.GetStream();
        byte[] buffer = new byte[64 * 1024];
        long total = 0;
        byte last = 0;
        int n;
        while (total < 64 * 1024 && (n = reading.Read(buffer)) > 0)
            total += n;
        writing.WriteAsync("NEXT"u8.ToArray()).GetAwaiter().GetResult();
        bool reported = writing.LastWriteError == writing.Error;
        near.Client!.Shutdown(SocketShutdown.Send);
        while ((n = reading.Read(buffer)) > 0)
        {
            total += n;
            last = buffer[n - 1];
        }
        // Either "NEXT" didn't go, or it went after a whole chunk.
        bool clean = last == 0 || (total - 4) % Chunk == 0;
        Check($"nothing sent after a cut-off write ({total} bytes)", clean && reported);
        far.Dispose();
        listener.Stop();
        Section("Cut-off write");
    }

    // UdpClient.Receive reuses its 64 KB buffer: a receive allocates the
    // datagram, and where it came from.
    static void ReceiveDatagrams()
    {
        using var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var sender = new UdpClient();
        var to = new IPEndPoint(IPAddress.Loopback, ((IPEndPoint)receiver.Client!.LocalEndPoint!).Port);
        for (int i = 0; i < 10; i++)
            sender.Send("d"u8, to);
        Arena arena = Arena.Create(64 * 1024);
        Arena.ObjectScope objects;
        unsafe { objects = arena.AllocateObjectsHere(); } // SAFETY: nothing made inside is kept
        int received = 0;
        using (objects)
        {
            IPEndPoint? from = null;
            for (int i = 0; i < 10; i++)
                received += receiver.Receive(ref from).Length;
        }
        nuint used = arena.Used;
        Check($"ten datagrams received ({used} bytes)", received == 10 && used < 64 * 1024);
        unsafe { arena.Destroy(); } // SAFETY: nothing from it is kept
        Section("Datagram buffer");
    }

    static int Refused()
    {
        // docs:refused
        // Outside a fiber a call simply waits. TryConnect says why it
        // couldn't connect, rather than ending the program.
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int closedPort = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop(); // nothing listens there now
        using var socket = new Socket(AddressFamily.InterNetwork,
            SocketType.Stream, ProtocolType.Tcp);
        bool connected = socket.TryConnect(
            new IPEndPoint(IPAddress.Loopback, closedPort),
            out SocketError error);
        // connected is false, and error is SocketError.ConnectionRefused
        // docs:end
        Check("refused", !connected && error == SocketError.ConnectionRefused);
        Check("not connected", !socket.Connected);
        return closedPort;
    }

    static T Address<T>(ReadOnlySpan<byte> text) where T : IUtf8SpanParsable<T> => T.Parse(text, null);
    static T Address<T>(ReadOnlySpan<char> text) where T : ISpanParsable<T> => T.Parse(text, null);

    public static int Main()
    {
        if (!Address<IPAddress>("[::1]:80"u8).Equals(IPAddress.IPv6Loopback) ||
            Address<IPEndPoint>("127.0.0.1:0000080"u8).Port != 80 ||
            Address<IPEndPoint>("[::1]:65535").Port != 65535 ||
            IPEndPoint.TryParse("[10.0.0.1]:80"u8, out _) ||
            IPEndPoint.TryParse("127.0.0.1:65536"u8, out _) ||
            IPAddress.TryParse(new byte[] { 0xff }, out _)) return 1;
        bool small = Fiber.DefaultStackSize < 64 * 1024;

        var invalid = new byte[256];
        invalid.AsSpan().Fill((byte)'x');
        long startBytes = 0;
        for (int i = 0; i < 12; i++)
        {
            if (i == 3) startBytes = GC.GetTotalAllocatedBytes(); // after warming up
            invalid[0] = invalid[1] = i % 3 == 1 ? (byte)':' : (byte)'x';
            invalid[255] = i % 3 == 2 ? (byte)0xff : (byte)'x';
            if (IPAddress.TryParse(invalid, out _) || IPEndPoint.TryParse(invalid, out _)) return 1;
        }
#if !ZERO_DOTNET
        if (GC.GetTotalAllocatedBytes() != startBytes) return 1;
#endif
        // docs:addresses
        // Addresses parse and print as in .NET; IPv6 prints in its
        // shortest form.
        IPAddress v4 = IPAddress.Parse("192.168.1.10");
        IPAddress v6 = IPAddress.Parse("2001:0db8:0000:0000:0000:0000:0000:0001");
        var endpoint = new IPEndPoint(IPAddress.IPv6Loopback, 8080);
        // v6 prints as 2001:db8::1, endpoint as [::1]:8080
        // docs:end
        Same("v4", v4.ToString(), "192.168.1.10");
        Same("v6", v6.ToString(), "2001:db8::1");
        Same("endpoint", endpoint.ToString(), "[::1]:8080");
        Same("v4 endpoint", new IPEndPoint(IPAddress.Loopback, 80).ToString(), "127.0.0.1:80");
        Same("::", IPAddress.IPv6Any.ToString(), "::");
        Same("mapped", IPAddress.Loopback.MapToIPv6().ToString(), "::ffff:127.0.0.1");
        Same("embedded v4", IPAddress.Parse("::ffff:10.0.0.1").MapToIPv4().ToString(), "10.0.0.1");
        Same("longest zeros", IPAddress.Parse("1:0:0:2:0:0:0:3").ToString(), "1:0:0:2::3");
        Same("one zero isn't ::", IPAddress.Parse("1:2:3:4:5:6:0:8").ToString(), "1:2:3:4:5:6:0:8");
        Same("scope", IPAddress.Parse("fe80::1%3").ToString(), "fe80::1%3");
        Same("upper case", IPAddress.Parse("FE80::ABCD").ToString(), "fe80::abcd");
        Check("bytes", IPAddress.Parse("1.2.3.4").GetAddressBytes()[3] == 4);
        Check("equal", IPAddress.Parse("::1").Equals(IPAddress.IPv6Loopback));
        Check("loopback", IPAddress.IsLoopback(IPAddress.Parse("127.5.5.5")) && IPAddress.IsLoopback(IPAddress.IPv6Loopback));
        // As the C library reads them: octal, hexadecimal, and fewer numbers.
        Same("octal", IPAddress.Parse("010.0.0.1").ToString(), "8.0.0.1");
        Same("hexadecimal", IPAddress.Parse("0x7f.1").ToString(), "127.0.0.1");
        Same("three numbers", IPAddress.Parse("1.2.3").ToString(), "1.2.0.3");
        Same("empty scope", IPAddress.Parse("::1%").ToString(), "::1");
        Same("compatible", IPAddress.Parse("::1.2.3.4").ToString(), "::1.2.3.4");
        Check("mapped loopback", IPAddress.IsLoopback(IPAddress.Parse("::ffff:127.0.0.1"))
            && !IPAddress.IsLoopback(IPAddress.Parse("::ffff:127.0.0.2")));
        string[] wrong = ["", "2.08.4.7", "1.2.3.4.5", "256.1.1.1", "1.2.3.x", ":::", "1::2::3", "12345::", "1:2:3:4:5:6:7:8:9", "1:", "fe80::1%x"];
        int refused = 0;
        foreach (string text in wrong)
            if (!IPAddress.TryParse(text, out _))
                refused++;
        Check("bad addresses refused", refused == wrong.Length);
        Check("endpoint parse", IPEndPoint.TryParse("10.0.0.1:443", out IPEndPoint? parsed)
            && parsed.Port == 443 && parsed.Address.ToString() == "10.0.0.1");
        Check("v6 endpoint parse", IPEndPoint.TryParse("[::1]:80", out parsed) && parsed.Port == 80);
        Section("Addresses");

        // docs:echo
        // A server fiber accepts connections and gives each a fiber; client
        // fibers connect, send, and read the echo. Every call that waits
        // lets the other fibers run.
        var echo = new Echo
        {
            Listener = new TcpListener(IPAddress.Loopback, 0), // any free port
            Clients = small ? 3 : 20,
        };
        echo.Listener.Start();
        echo.Port = ((IPEndPoint)echo.Listener.LocalEndpoint).Port;
        Fiber.Spawn(echo, static e =>
        {
            while (e.Served < e.Clients)
            {
                // A failure (too many sockets open, say) waits and tries
                // again, rather than ending the program.
                if (!e.Listener.TryAcceptTcpClient(out TcpClient? client, out _))
                {
                    Fiber.Sleep(10);
                    continue;
                }
                e.Served++;
                Fiber.Spawn(client, static c => Serve(c));
            }
        });
        for (int id = 0; id < echo.Clients; id++)
            Fiber.Spawn((echo, id), static s =>
            {
                Span<byte> message = stackalloc byte[100];
                Span<byte> back = stackalloc byte[100];
                using var client = new TcpClient();
                client.Connect(IPAddress.Loopback, s.echo.Port);
                NetworkStream stream = client.GetStream();
                message.Fill((byte)s.id);
                stream.Write(message);
                client.Client!.Shutdown(SocketShutdown.Send);
                stream.ReadExactly(back);
                if (Same(back, message) && stream.Read(back) == 0)
                    s.echo.Correct++;
            });
        Fiber.Run();
        echo.Listener.Stop();
        // docs:end
        Check("all served", echo.Served == echo.Clients);
        Check("all echoed", echo.Correct == echo.Clients);
        Section("Echo");

        // Two fibers on one connection: one sends 2 MB (256 KB on a small
        // machine) and must wait whenever the system's buffers are full,
        // while the other reads the echo back.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Fiber.Spawn(listener, static l => Serve(l.AcceptTcpClient()));
        var bulk = new Bulk { Size = small ? 256 * 1024 : 2 * 1024 * 1024 };
        var connection = new TcpClient();
        connection.Connect(IPAddress.Loopback, port);
        bulk.Stream = connection.GetStream();
        Fiber.Spawn(bulk, static b =>
        {
            Span<byte> chunk = stackalloc byte[256];
            for (int sent = 0; sent < b.Size; sent += chunk.Length)
            {
                for (int i = 0; i < chunk.Length; i++)
                    chunk[i] = (byte)((sent + i) % 251);
                b.Stream!.Write(chunk);
            }
            b.Stream!.Socket.Shutdown(SocketShutdown.Send);
        });
        Fiber.Spawn(bulk, static b =>
        {
            Span<byte> chunk = stackalloc byte[256];
            int n;
            while ((n = b.Stream!.Read(chunk)) > 0)
            {
                for (int i = 0; i < n; i++)
                    if (chunk[i] != (byte)((b.Received + i) % 251))
                        b.Ordered = false;
                b.Received += n;
            }
        });
        Fiber.Run();
        connection.Dispose();
        listener.Stop();
        Check("every byte back", bulk.Received == bulk.Size);
        Check("in order", bulk.Ordered);
        Section("Backpressure");

        // An echo server again, through EncryptedStream: 20000 bytes go out
        // in two records and come back in records the server writes.
        var secure = new Secure { Listener = new TcpListener(IPAddress.Loopback, 0) };
        secure.Listener.Start();
        secure.Port = ((IPEndPoint)secure.Listener.LocalEndpoint).Port;
        Fiber.Spawn(secure, static s =>
        {
            Span<byte> buffer = stackalloc byte[512];
            using TcpClient client = s.Listener.AcceptTcpClient();
            using EncryptedStream stream = Encrypt(client.GetStream(), isInitiator: false);
            int n;
            while ((n = stream.Read(buffer)) > 0)   // 0 once the client closes
                stream.Write(buffer.Slice(0, n));
        });                                         // Dispose: the server closes too
        Fiber.Spawn(secure, static s =>
        {
            Span<byte> chunk = stackalloc byte[512];
            using var client = new TcpClient();
            client.Connect(IPAddress.Loopback, s.Port);
            using EncryptedStream stream = Encrypt(client.GetStream(), isInitiator: true);
            byte[] message = new byte[20000];
            for (int i = 0; i < message.Length; i++)
                message[i] = (byte)(i % 253);
            stream.Write(message);
            stream.Shutdown();
            s.Correct = true;
            int n;
            while ((n = stream.Read(chunk)) > 0)
            {
                for (int i = 0; i < n; i++)
                    if (chunk[i] != (byte)((s.Received + i) % 253))
                        s.Correct = false;
                s.Received += n;
            }
        });
        Fiber.Run();
        secure.Listener.Stop();
        Check("encrypted echo", secure.Received == 20000 && secure.Correct);
        Section("Encrypted");

        // A client that resets its connection, and a connection closed from
        // another fiber while its reader waits, end only their own streams:
        // the server goes on serving.
        var failures = new Failures { Listener = new TcpListener(IPAddress.Loopback, 0) };
        failures.Listener.Start();
        failures.Port = ((IPEndPoint)failures.Listener.LocalEndpoint).Port;
        Fiber.Spawn(failures, static f =>
        {
            for (int i = 0; i < 3; i++)
            {
                if (!f.Listener.TryAcceptTcpClient(out TcpClient? client, out _))
                    return;
                if (i == 0)
                    Fiber.Spawn((f, client), static s =>
                    {
                        s.client.GetStream().Write("hello"u8);
                        s.f.Reset = DrainUntilBroken(s.client, null);
                    });
                else if (i == 1)
                {
                    f.Victim = client;
                    Fiber.Spawn((f, client), static s => s.f.Closed = DrainUntilBroken(s.client, s.f));
                }
                else
                    Fiber.Spawn(client, static c => Serve(c));
            }
        });
        Fiber.Spawn(failures, static f =>
        {
            // docs:reset
            // Closing with LingerOption(true, 0), or with data still unread,
            // resets the connection: the other end's Read returns 0, with
            // Error ConnectionReset.
            var rude = new TcpClient();
            rude.Connect(IPAddress.Loopback, f.Port);
            rude.GetStream().Write("x"u8);
            Span<byte> peek = stackalloc byte[1];
            rude.Client!.Receive(peek, SocketFlags.Peek); // the greeting: left unread
            rude.Client!.LingerState = new LingerOption(true, 0);
            rude.Dispose();
            // docs:end

            var quiet = new TcpClient();
            quiet.Connect(IPAddress.Loopback, f.Port);
            while (!f.Waiting)
                Fiber.Yield();
            f.Victim!.Dispose(); // its reader, waiting in Read, wakes
            quiet.Dispose();

            Span<byte> back = stackalloc byte[5];
            using var polite = new TcpClient();
            polite.Connect(IPAddress.Loopback, f.Port);
            NetworkStream stream = polite.GetStream();
            stream.Write("after"u8);
            polite.Client!.Shutdown(SocketShutdown.Send);
            stream.ReadExactly(back);
            f.EchoedAfter = Same(back, "after"u8);
        });
        Fiber.Run();
        failures.Listener.Stop();
        // Wine, which runs this sample's Windows build in CI, closes in order
        // even then (real Windows resets): there the stream may simply end.
        bool wine = Path.Separator == '\\' && failures.Reset == SocketError.Success;
        Check("reset: ConnectionReset", failures.Reset == SocketError.ConnectionReset || wine);
        Check("closed under a reader: OperationAborted", failures.Closed == SocketError.OperationAborted);
        Check("served after both", failures.EchoedAfter);

        int closedPort = Refused();
        Section("Errors");

        // docs:catch
        // Connect throws a SocketException where TryConnect returns false.
        // Catch.Run gets it back, and closes the socket the callback opened
        // and left open.
        Socket? attempt = null;
        Exception? thrown = Catch.Run(() =>
        {
            attempt = new Socket(AddressFamily.InterNetwork,
                SocketType.Stream, ProtocolType.Tcp);
            attempt.Connect(new IPEndPoint(IPAddress.Loopback, closedPort));
        });
        // thrown is a SocketException, and attempt.Handle is -1
        // docs:end
        Check("Connect's throw comes back", thrown is SocketException refusal
            && refusal.SocketErrorCode == SocketError.ConnectionRefused);
        Check("and the socket it left open is closed", attempt?.Handle == -1);

        // Kept, a socket opened inside stays open: for a pool, say.
        Socket? pooled = null;
        thrown = Catch.Run(() =>
        {
            pooled = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Catch.Keep(pooled);
            throw new IOException("something else failed");
        });
        Check("a kept socket stays open after a throw", thrown is IOException && pooled?.Handle != -1);
        pooled!.Dispose();

        // A server whose connections each have a Catch.Run: one client sends
        // a request that makes its handler throw, and the others are served.
        var guarded = new Guarded { Listener = new TcpListener(IPAddress.Loopback, 0) };
        guarded.Listener.Start();
        guarded.Port = ((IPEndPoint)guarded.Listener.LocalEndpoint).Port;
        Fiber.Spawn(guarded, static g =>
        {
            while (g.Served < 3)
            {
                TcpClient client = g.Listener.AcceptTcpClient();
                g.Served++;
                Fiber.Spawn((g, client), static s =>
                {
                    if (!ServeGuarded(s.client))
                        s.g.Failed++;
                });
            }
        });
        for (int id = 0; id < 3; id++)
            Fiber.Spawn((guarded, id), static s =>
            {
                Span<byte> message = stackalloc byte[10];
                Span<byte> back = stackalloc byte[10];
                using var client = new TcpClient();
                client.Connect(IPAddress.Loopback, s.guarded.Port);
                NetworkStream stream = client.GetStream();
                message.Fill(s.id == 1 ? (byte)'!' : (byte)('a' + s.id));
                stream.Write(message);
                if (s.id == 1)
                {
                    s.guarded.Dropped = stream.Read(back) == 0; // closed, nothing echoed
                    return;
                }
                stream.ReadExactly(back);
                client.Client!.Shutdown(SocketShutdown.Send);
                if (Same(back, message) && stream.Read(back) == 0)
                    s.guarded.Echoed++;
            });
        Fiber.Run();
        guarded.Listener.Stop();
        Check("the connection whose serving threw is closed", guarded.Failed == 1 && guarded.Dropped);
        Check("and the others are served", guarded.Echoed == 2);
        Section("Catching");

        // docs:udp
        // UDP: a datagram there and back, between two fibers.
        var udp = new Datagrams
        {
            Server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)),
            Client = new UdpClient(),
        };
        udp.Port = ((IPEndPoint)udp.Server.Client!.LocalEndPoint!).Port;
        Fiber.Spawn(udp, static u =>
        {
            Span<byte> datagram = stackalloc byte[64];
            int n = u.Server.Receive(datagram, out IPEndPoint from);
            u.Server.Send(datagram.Slice(0, n), from);
        });
        Fiber.Spawn(udp, static u =>
        {
            u.Client.Send("ping"u8, new IPEndPoint(IPAddress.Loopback, u.Port));
            IPEndPoint? from = null;
            byte[] reply = u.Client.Receive(ref from);
            u.Echoed = Same(reply, "ping"u8) && from.Port == u.Port;
        });
        Fiber.Run();
        // docs:end
        udp.Server.Dispose();
        udp.Client.Dispose();
        Check("echoed", udp.Echoed);
        Section("UDP");

        // A name lookup in a fiber runs on a thread of its own, so the other
        // fibers run while it waits.
        var lookup = new Lookup();
        Fiber.Spawn(lookup, static l =>
        {
            if (Dns.TryGetHostAddresses("localhost", out IPAddress[]? found, out _))
                foreach (IPAddress address in found)
                    l.Found |= IPAddress.IsLoopback(address);
        });
        Fiber.Spawn(lookup, static l => { l.OthersRan++; Fiber.Yield(); l.OthersRan++; });
        Fiber.Run();
        Check("localhost, in a fiber", lookup.Found);
        Check("others ran", lookup.OthersRan == 2);
        Check("localhost, outside", Dns.TryGetHostAddresses("localhost", out IPAddress[]? direct, out _) && direct.Length > 0);
        Check("an address is its own answer", Dns.GetHostAddresses("10.1.2.3")[0].ToString() == "10.1.2.3");
        Check("host name", Dns.GetHostName().Length > 0);
        Section("Names");

        // Async methods: after an await they go on in a fiber shared by all
        // of them (lib/Tasks.cs). One that waits for a socket keeps that
        // fiber, and another takes over for the rest: here the writer, which
        // is queued behind the reader and is the only one that can wake it.
        var asyncListener = new TcpListener(IPAddress.Loopback, 0);
        asyncListener.Start();
        var dialer = new TcpClient();
        dialer.Connect(IPAddress.Loopback, ((IPEndPoint)asyncListener.LocalEndpoint).Port);
        TcpClient answered = asyncListener.AcceptTcpClient();
        var pair = new AsyncPair { Reader = answered.GetStream(), Writer = dialer.GetStream() };
        Task reading = ReadAsync(pair);
        Task writing = WriteAsync(pair);
        Fiber.Run();
        Check("both done", reading.IsCompleted && writing.IsCompleted);
        Check("the writer ran", pair.WriterRan);
        Check("read what was written", pair.Read == 5 && pair.Buffer[4] == (byte)'o');
        dialer.Dispose();
        answered.Dispose();
        asyncListener.Stop();
        Section("Async");

        // docs:timeouts
        // A read that waits longer than ReadTimeout returns 0, with Error
        // TimedOut. The connection stays open, and the next read goes on.
        var timed = new TcpListener(IPAddress.Loopback, 0);
        timed.Start();
        Span<byte> one = stackalloc byte[1];
        using var silent = new TcpClient();
        silent.Connect(IPAddress.Loopback, ((IPEndPoint)timed.LocalEndpoint).Port);
        using TcpClient other = timed.AcceptTcpClient();
        NetworkStream patient = silent.GetStream();
        patient.ReadTimeout = 50; // milliseconds
        int got = patient.Read(one);
        // got is 0, and patient.Error is SocketError.TimedOut
        // docs:end
        Check("timed out", got == 0 && patient.Error == SocketError.TimedOut);
        other.GetStream().Write("y"u8);
        Check("read after", patient.Read(one) == 1 && one[0] == 'y' && patient.Error == SocketError.Success);

        silent.Client!.ReceiveTimeout = 20;
        long start = Clock.Monotonic;
        silent.Client!.Receive(one, SocketFlags.None, out SocketError receiveError);
        long waited = (Clock.Monotonic - start) / 1_000_000;
        Check($"socket receive timed out ({waited} ms)", receiveError == SocketError.TimedOut && waited >= 19 && silent.Connected);

        // In a fiber, the others run while one waits for its timeout.
        var patience = new Patience { Socket = silent.Client };
        Fiber.Spawn(patience, static p =>
        {
            Span<byte> b = stackalloc byte[1];
            p.Socket!.Receive(b, SocketFlags.None, out p.Error);
        });
        Fiber.Spawn(patience, static p =>
        {
            for (int i = 0; i < 5; i++, p.OthersRan++)
                Fiber.Sleep(1);
        });
        Fiber.Run();
        Check("fiber timed out", patience.Error == SocketError.TimedOut && patience.OthersRan == 5);

        // A send into a full buffer gives up after SendTimeout, saying how
        // much went.
        other.Client!.SendTimeout = 50;
        byte[] chunk = new byte[1 << 20];
        long sent = 0;
        SocketError sendError = SocketError.Success;
        for (int i = 0; i < 256 && sendError == SocketError.Success; i++)
            sent += other.Client!.Send(chunk, SocketFlags.None, out sendError);
        Check("send timed out", sendError == SocketError.TimedOut && sent > 0 && other.Connected);
        timed.Stop();
        Section("Timeouts");

        AsyncChecksAsync().Wait();

        ConnectDeadline();
        ConnectByName();
        ConnectByNameAsync().Wait();
        ConnectEitherWay().Wait();
        WrongFamily().Wait();
        FailuresFaultTheTask().Wait();
        CloseFromAnotherThread();
        MadeOnFirstUse();
        CutWrite();
        ReceiveDatagrams();
        ClosedAndFailedAsync().Wait();
        ClosedByCatch();
        CloseRaces();

        return s_failures;
    }
}
