// What reaches the system's C library through lib/ on .NET: the console, files,
// directories, a pipe to a child process, a socket and an import of the
// program's own (sdk/test/run.sh, dotnet_publish).
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

static class Program
{
    [DllImport("libc")] static unsafe extern nuint strlen(byte* text);

    static async Task Main()
    {
        Out.Line("caf\u00e9");
        Directory.CreateDirectory("caf\u00e9.dir");
        File.WriteAllText("caf\u00e9.dir/one.txt", "one\ntwo\n");
        Console.WriteLine(File.ReadAllText("caf\u00e9.dir/one.txt").Length + " characters");
        Console.WriteLine(Directory.GetFiles("caf\u00e9.dir").Length + " file");
        File.Delete("caf\u00e9.dir/one.txt");
        Directory.Delete("caf\u00e9.dir");

        var start = new ProcessStartInfo("dotnet", "--version") { RedirectStandardOutput = true };
        using (Process child = Process.Start(start)!)
        {
            string version = await child.StandardOutput.ReadToEndAsync();
            await child.WaitForExitAsync();
            Console.WriteLine($"child exit {child.ExitCode}, printed {version.StartsWith("11.")}");
        }

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Task<int> answer = Serve(listener);
        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            client.GetStream().Write("ping"u8);
            int count = await answer;
            Console.WriteLine($"socket got {count} bytes");
        }
        listener.Stop();

        nuint length;
        unsafe
        {
            // SAFETY: the literal ends in a zero byte.
            fixed (byte* text = "12345\0"u8)
                length = strlen(text);
        }
        Console.WriteLine($"strlen {length}");
    }

    static async Task<int> Serve(TcpListener listener)
    {
        using TcpClient peer = await listener.AcceptTcpClientAsync();
        var buffer = new byte[4];
        int count = 0;
        // A read returns what has arrived, which may be less than was sent.
        while (count < buffer.Length)
        {
            int read = await peer.GetStream().ReadAsync(buffer.AsMemory(count));
            if (read == 0)
                break;
            count += read;
        }
        return count;
    }
}
