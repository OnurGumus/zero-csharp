#nullable enable
using System;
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

#if REJECT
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
        listener.Stop();
        Ask(port);
        ShowAddresses("127.0.0.1");
        ShowAddresses("::1");
        long before = 0;
        for (int i = 0; i <= 32; i++)
        {
            if (ConnectOnce(port) != SocketError.ConnectionRefused || Connected(port))
                throw new Exception("expected refusal");
            if (CountAddresses("localhost") == 0) throw new Exception("resolve");
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) throw new Exception("heap grew");
    }
}
