#nullable enable
using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;

static class Program
{
    // docs:fetch
    static bool Fetch(IPAddress address, int port, string host, byte[] request)
    {
        using var scope = Temporary.Open();
        using var tcp = new TcpClient();
        var server = new IPEndPoint(address, port);
        if (!tcp.Client!.TryConnect(server, out _)) return false;

        using var tls = new SslStream(tcp.GetStream());
        var options = new SslClientAuthenticationOptions { TargetHost = host };
        if (!tls.TryAuthenticateAsClient(options, out string? error))
        {
            Console.WriteLine(error);
            return false;
        }

        tls.Write(request, 0, request.Length);
        using var reader = new StreamReader(tls);
        string? line = reader.ReadLine();
        if (line == null) return false;
        Console.WriteLine(line);
        return true;
    }
    // docs:end

#if REJECT
    static string? BadError()
    {
        using var scope = Temporary.Open();
        using var tcp = new TcpClient();
        using var tls = new SslStream(tcp.GetStream());
        tls.TryAuthenticateAsClient(new SslClientAuthenticationOptions(), out var error);
        return error;
    }

    static string? BadLine()
    {
        using var scope = Temporary.Open();
        using var tcp = new TcpClient();
        using var tls = new SslStream(tcp.GetStream());
        using var reader = new StreamReader(tls);
        return reader.ReadLine();
    }

    static void BadStream(Stream inner)
    {
        using var scope = Temporary.Open();
        using var tls = new SslStream(inner);
    }

    static bool BadOptions(SslClientAuthenticationOptions options)
    {
        using var scope = Temporary.Open();
        using var tcp = new TcpClient();
        using var tls = new SslStream(tcp.GetStream());
        return tls.TryAuthenticateAsClient(options, out _);
    }

    static void BadCallback(RemoteCertificateValidationCallback callback)
    {
        using var scope = Temporary.Open();
        var options = new SslClientAuthenticationOptions();
        options.RemoteCertificateValidationCallback = callback;
    }
#endif

    static void Main(string[] args)
    {
        int port = int.Parse(args[0]);
        var address = IPAddress.Loopback;
        byte[] request = "GET / HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"u8.ToArray();
        long before = 0;
        for (int i = 0; i <= 10; i++)
        {
            if (!Fetch(address, port, "127.0.0.1", request) ||
                Fetch(address, port, "wrong.invalid", request))
                throw new Exception("unexpected TLS result");
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) throw new Exception("heap grew");
    }
}
