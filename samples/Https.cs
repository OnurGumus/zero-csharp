// Example: HTTPS (lib/SslStream.cs): connects to a web server, runs the TLS
// 1.3 handshake, checks the server's certificate against the system's
// roots, and fetches a page with HTTP/1.1. Needs the network, so the tests
// don't run it.
//
//   ./run.sh Https                       https://example.com/
//   ./run.sh Https github.com /          another host and path
//   ./run.sh Https localhost:4433        another port (scripts/tls-interop.sh)
//   SSL_CERT_FILE=roots.pem ./run.sh Https example.com
//   ./run.sh Https localhost:4433 / write       writes to a server that stopped
//   ./run.sh Https localhost:4433 / keyupdate   reading (scripts/tls-interop.sh)
//
// Exit codes: 0 for a page, 1 for a connection, handshake or send failure,
// 2 for an invalid mode or a failed stall check.
// Build: ./build.sh Https

using System;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace HttpsSample;

public static class Program
{
    static string? s_stall;
    static string? s_step;

    public static int Main(string[] args)
    {
        string host = args.Length > 0 ? args[0] : "example.com";
        string path = args.Length > 1 ? args[1] : "/";
        s_stall = args.Length > 2 ? args[2] : null;
        if (args.Length > 3 || (s_stall != null && s_stall != "write" && s_stall != "keyupdate"))
        {
            Console.WriteLine("Usage: Https [host[:port] [path [write|keyupdate]]]");
            return 2;
        }
        int port = 443;
        int colon = host.LastIndexOf(':');
        if (colon > 0)
        {
            port = 0;
            foreach (char c in host.Substring(colon + 1))
                port = port * 10 + (c - '0');
            host = host.Substring(0, colon);
        }

        // There's no garbage collector: a connection's objects (the handshake's,
        // the certificates') are freed with an object scope around it. A program
        // that keeps connecting would otherwise lose about 40 KB each time.
        Arena.DebugChecks = true;
        Arena connection = Arena.Create(64 * 1024, "connection");
        int result;
        // docs:https-scope
        Arena.ObjectScope objects;
        // SAFETY: nothing made inside is kept after the block
        unsafe { objects = connection.OpenObjectScope(); }
        using (objects)
            result = Fetch(host, port, path);
        // docs:end
        return result;
    }

    static int Fetch(string host, int port, string path)
    {
        // docs:https
        using TcpClient tcp = new TcpClient();
        tcp.Connect(host, port);
        using SslStream tls = new SslStream(tcp.GetStream());
        var options = new SslClientAuthenticationOptions
        {
            TargetHost = host,
            ApplicationProtocols = new[] { SslApplicationProtocol.Http11 },
        };
        if (!tls.TryAuthenticateAsClient(options, out string? error))
        {
            Console.WriteLine(error);
            return 1;
        }
        // docs:end
        string suite = tls.NegotiatedCipherSuite switch
        {
            TlsCipherSuite.TLS_AES_128_GCM_SHA256 => "AES-128-GCM",
            TlsCipherSuite.TLS_AES_256_GCM_SHA384 => "AES-256-GCM",
            TlsCipherSuite.TLS_CHACHA20_POLY1305_SHA256 => "ChaCha20-Poly1305",
            _ => $"suite {(int)tls.NegotiatedCipherSuite}",
        };
        string protocol = tls.SslProtocol == System.Security.Authentication.SslProtocols.Tls12
            ? "TLS 1.2" : "TLS 1.3";
        Console.WriteLine($"{protocol}, {suite}, ALPN '{tls.NegotiatedApplicationProtocol.ToString()}'");
        Console.WriteLine($"certificate: {tls.RemoteCertificate!.Subject}");
        Console.WriteLine($"issued by:   {tls.RemoteCertificate!.Issuer}");
        if (s_stall != null)
            return Stall(tcp, tls);

        // docs:https-request
        // Write the HTTP/1.1 request directly to the TLS stream, then read
        // the response until the server closes the connection.
        string request = $"GET {path} HTTP/1.1\r\nHost: {host}\r\n"
            + "User-Agent: zero-csharp\r\nConnection: close\r\n\r\n";
        tls.Write(System.Text.Encoding.ASCII.GetBytes(request));
        byte[] buffer = new byte[16384];
        long total = 0;
        string? firstLine = null;
        int n;
        while ((n = tls.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (firstLine == null)
            {
                int end = 0;
                while (end < n && buffer[end] != (byte)'\r')
                    end++;
                firstLine = System.Text.Encoding.ASCII.GetString(buffer, 0, end);
            }
            total += n;
        }
        // docs:end
        Console.WriteLine($"{firstLine}: {total} bytes");
        return 0;
    }

    // Once the server stops reading (the test stops it after "ready", then
    // sends a line), a record that WriteTimeout cuts off must fail the stream
    // with an IOException, as in .NET, not pass as sent. write: records until
    // one can't go. keyupdate: the socket's buffer filled first, then the
    // server's KeyUpdate (sent before it stopped) wants an answer that can't
    // go: Read sends it here; .NET's (OpenSSL's) sends it with the next record.
    // "thrown by" says which, for the test to tell them apart.
    static int Stall(TcpClient tcp, SslStream tls)
    {
        Console.WriteLine("ready");
        Console.ReadLine();
        NetworkStream network = tcp.GetStream();
        network.WriteTimeout = 200;
        network.ReadTimeout = 2000;
        byte[] buffer = new byte[16384];
        bool keyUpdate = s_stall == "keyupdate";
        Exception? error = Catch.Run(() =>
        {
            if (!keyUpdate)
            {
                for (int i = 0; i < 4096; i++) // 64 MB, more than any socket buffers
                    tls.Write(buffer);
            }
            else
            {
                // Fill the socket's buffer to the last byte: macOS still takes
                // a small write after a 16 KB one times out.
                int size = buffer.Length;
                for (int i = 0; i < 1 << 16 && size > 0; i++)
                {
                    if (tcp.Client!.Send(buffer.AsSpan(0, size), SocketFlags.None, out _) == 0)
                        size /= 2;
                }
                s_step = "Read";
                while (tls.Read(buffer, 0, buffer.Length) > 0) { }
                s_step = "Write";
                tls.Write(buffer.AsSpan(0, 1));
            }
        });
        if (error == null)
        {
            Console.WriteLine(keyUpdate ? "the KeyUpdate's answer passed as sent" : "every record passed as sent");
            return 2;
        }
        if (s_step != null)
            Console.WriteLine("thrown by " + s_step);
        if (error is System.IO.IOException && error.InnerException is SocketException)
        {
            // A dropped record ends both directions, even for buffered I/O.
            var closing = tls.ShutdownAsync();
            if (tls.CanRead || tls.CanWrite ||
                Catch.Run(() => tls.Write(buffer, 0, 0)) is not System.IO.IOException ||
                Catch.Run(() => { _ = tls.Read(buffer, 0, 0); }) is not System.IO.IOException ||
                Catch.Run(() => tls.Flush()) is not System.IO.IOException ||
                Catch.Run(() => closing.Wait()) is not System.IO.IOException)
            {
                Console.WriteLine("the failed TLS stream still accepted I/O");
                return 2;
            }
            tls.Dispose();
            if (Catch.Run(() => tls.Write(buffer, 0, 0)) is not ObjectDisposedException ||
                Catch.Run(() => { _ = tls.Read(buffer, 0, 0); }) is not ObjectDisposedException)
            {
                Console.WriteLine("the transport error masked disposal");
                return 2;
            }
            Console.WriteLine("socket write failed");
        }
        Console.WriteLine(error.Message);
        return 1;
    }
}
