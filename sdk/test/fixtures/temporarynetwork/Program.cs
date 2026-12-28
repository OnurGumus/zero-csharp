#nullable enable
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

static class Program
{
    // docs:ask
    static void Ask(int port)
    {
        Span<byte> reply = stackalloc byte[5];
        using var scope = Temporary.Open();
        using var client = new TcpClient();
        var server = new IPEndPoint(IPAddress.Loopback, port);
        if (!client.Client!.TryConnect(server, out _))
        {
            Console.WriteLine("no connection");
            return;
        }
        client.ReceiveTimeout = 5000;
        NetworkStream stream = client.GetStream();
        stream.Write("hello"u8);
        stream.ReadExactly(reply);
        Console.WriteLine(Encoding.UTF8.GetString(reply));
    }
    // docs:end

    // docs:connect
    static SocketError ConnectOnce(int port)
    {
        using var scope = Temporary.Open();
        using var socket = new Socket(AddressFamily.InterNetwork,
            SocketType.Stream, ProtocolType.Tcp);
        var server = new IPEndPoint(IPAddress.Loopback, port);
        socket.TryConnect(server, out SocketError error);
        return error;
    }
    // docs:end

    // docs:deadline
    static SocketError ConnectWithin(IPAddress address, int port, int milliseconds)
    {
        using var scope = Temporary.Open();
        using var socket = new Socket(address.AddressFamily,
            SocketType.Stream, ProtocolType.Tcp);
        var server = new IPEndPoint(address, port);
        socket.TryConnect(server, milliseconds, out SocketError error);
        return error;
    }
    // docs:end

    // docs:catch
    static Exception? Attempt(int port) => Catch.Run(() =>
    {
        using var socket = new Socket(AddressFamily.InterNetwork,
            SocketType.Stream, ProtocolType.Tcp);
        socket.Connect(new IPEndPoint(IPAddress.Loopback, port));
    });

    static bool Connected(int port)
    {
        using var scope = Temporary.Open();
        return Attempt(port) == null;
    }
    // docs:end

    // docs:serve
    static Exception? Serve(TcpListener listener) => Catch.Run(() =>
    {
        using var client = listener.AcceptTcpClient();
        var stream = client.GetStream();
        var buffer = new byte[512];
        int n;
        while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (buffer[0] == (byte)'!')
                throw new IOException("a bad request");
            stream.Write(buffer, 0, n);
        }
    });

    static bool ServeOne(TcpListener listener)
    {
        using var scope = Temporary.Open();
        return Serve(listener) == null;
    }
    // docs:end

    // docs:dns
    static void ShowAddresses(string host)
    {
        using var scope = Temporary.Open();
        foreach (var address in Dns.GetHostAddresses(host))
            Console.WriteLine(address.ToString());
    }
    // docs:end

    static int CountAddresses(string host)
    {
        using var scope = Temporary.Open();
        return Dns.GetHostAddresses(host).Length;
    }

    static void CheckServer(TcpListener listener, int port, bool bad)
    {
        Span<byte> reply = stackalloc byte[5];
        using var peer = new TcpClient();
        peer.Client!.Connect(new IPEndPoint(IPAddress.Loopback, port));
        peer.ReceiveTimeout = 5000;
        var stream = peer.GetStream();
        stream.Write(bad ? "!"u8 : "hello"u8);
        peer.Client!.Shutdown(SocketShutdown.Send);
        long before = GC.GetTotalAllocatedBytes();
        if (ServeOne(listener) == bad) throw new Exception("serve status");
        if (GC.GetTotalAllocatedBytes() != before) throw new Exception("server heap grew");
        if (!bad)
        {
            stream.ReadExactly(reply);
            if (Encoding.UTF8.GetString(reply) != "hello") throw new Exception("echo");
        }
        if (stream.Read(reply) != 0 || stream.Error != SocketError.Success)
            throw new Exception("server did not close");
    }

#if REJECT
    static TcpClient BadClient(TcpListener listener)
    {
        using var scope = Temporary.Open();
        return listener.AcceptTcpClient();
    }

    static Exception? BadError(TcpListener listener)
    {
        using var scope = Temporary.Open();
        return Serve(listener);
    }

    // Only the runtime's own exceptions are copied out of the scope.
    sealed class Refused(string host) : Exception { public readonly string Host = host; }

    static void BadThrow(string host)
    {
        using var scope = Temporary.Open();
        if (host.Length > 5) throw new Refused(host.Trim());
    }

    static IPAddress BadAddress(string host)
    {
        using var scope = Temporary.Open();
        return Dns.GetHostAddresses(host)[0];
    }

    static string BadText(string host)
    {
        using var scope = Temporary.Open();
        return Dns.GetHostAddresses(host)[0].ToString();
    }

    static void BadAlias(string host, IPAddress other)
    {
        using var scope = Temporary.Open();
        var addresses = Dns.GetHostAddresses(host);
        object[] alias = addresses;
        alias[0] = other;
        Console.WriteLine(addresses[0].ToString());
    }

    static Socket BadSocket()
    {
        using var scope = Temporary.Open();
        using var client = new TcpClient();
        return client.Client!;
    }

    static NetworkStream BadStream()
    {
        using var scope = Temporary.Open();
        using var client = new TcpClient();
        return client.GetStream();
    }

    static bool BadEndpoint(EndPoint endpoint)
    {
        using var scope = Temporary.Open();
        using var client = new TcpClient();
        return client.Client!.TryConnect(endpoint, out _);
    }

    static bool BadTimedEndpoint(EndPoint endpoint)
    {
        using var scope = Temporary.Open();
        using var client = new TcpClient();
        return client.Client!.TryConnect(endpoint, 200, out _);
    }

    static bool BadTimedSocket(Socket socket)
    {
        using var scope = Temporary.Open();
        var server = new IPEndPoint(IPAddress.Loopback, 80);
        return socket.TryConnect(server, 200, out _);
    }

    static void BadOuter(TcpClient client)
    {
        using var scope = Temporary.Open();
        client.GetStream().Write("hello"u8);
    }

    static void BadAsync(int port)
    {
        using var scope = Temporary.Open();
        using var local = new TcpClient();
        _ = local.ConnectAsync(IPAddress.Loopback, port);
    }
#endif

    static void Main()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        if (ConnectOnce(port) != SocketError.Success) throw new Exception("connect");
        listener.AcceptTcpClient().Dispose();
        if (ConnectWithin(IPAddress.Loopback, port, 5000) != SocketError.Success)
            throw new Exception("timed connect");
        listener.AcceptTcpClient().Dispose();
        if (!Connected(port)) throw new Exception("callback");
        listener.AcceptTcpClient().Dispose();
        Fiber.Spawn(listener, static server =>
        {
            Span<byte> bytes = stackalloc byte[5];
            using var peer = server.AcceptTcpClient();
            var stream = peer.GetStream();
            stream.ReadExactly(bytes);
            stream.Write(bytes);
        });
        Fiber.Spawn(port, static p =>
        {
            if (CountAddresses("localhost") == 0) throw new Exception("resolve");
            Ask(p);
        });
        Fiber.Run();
        for (int i = 0; i < 32; i++)
        {
            CheckServer(listener, port, true);
            CheckServer(listener, port, false);
        }
        listener.Stop();
        if (ServeOne(listener)) throw new Exception("stopped listener");
        Ask(port);
        ShowAddresses("127.0.0.1");
        ShowAddresses("::1");
        // Windows retries refused loopback connections. Keep a warm-up and
        // two measured rounds of all three refusals within the 45 s limit.
        int refusalRounds = OperatingSystem.IsWindows() ? 2 : 32;
        long before = 0;
        for (int i = 0; i <= 32; i++)
        {
            if (ConnectWithin(IPAddress.Loopback, port, 0) != SocketError.TimedOut)
                throw new Exception("connect deadline");
            if (i <= refusalRounds)
            {
                if (ConnectWithin(IPAddress.Loopback, port, 5000) != SocketError.ConnectionRefused)
                    throw new Exception("timed refusal");
                if (ConnectOnce(port) != SocketError.ConnectionRefused || Connected(port))
                    throw new Exception("expected refusal");
            }
            if (CountAddresses("localhost") == 0) throw new Exception("resolve");
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) throw new Exception("heap grew");
    }
}
