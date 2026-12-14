using System;
using System.Net.Http;
#if NET11_0_OR_GREATER
using System.Diagnostics;
#endif

static class Program
{
#if NET11_0_OR_GREATER
    static long Now() => Stopwatch.GetTimestamp();
    static long Frequency => Stopwatch.Frequency;
#else
    static long Now() => Clock.Monotonic;
    static long Frequency => 1_000_000_000;
#endif

    static void Get(HttpClient client, string url, byte[] buffer, byte[] expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = client.Send(request);
        if ((int)response.StatusCode != 200) throw new Exception("Bad status");
        using var body = response.Content.ReadAsStream();
        body.ReadExactly(buffer);
        if (body.ReadByte() != -1 || !buffer.AsSpan().SequenceEqual(expected))
            throw new Exception("Bad response body");
    }

    static long Percentile(long[] sorted, int percent) =>
        sorted[(int)(((long)sorted.Length * percent - 1) / 100)];

    static void Main(string[] args)
    {
        string url = args[0];
        int size = int.Parse(args[1]);
        int warmup = int.Parse(args[2]);
        int count = int.Parse(args[3]);
        var handler = new SocketsHttpHandler();
        if (args[4] == "fresh") handler.PooledConnectionLifetime = TimeSpan.Zero;
#if NET11_0_OR_GREATER
        handler.UseProxy = handler.AllowAutoRedirect = handler.UseCookies = false;
#else
        Arena arena = Arena.Create(512 * 1024);
#endif
        using var client = new HttpClient(handler);
        client.Timeout = TimeSpan.FromSeconds(10);
        var buffer = new byte[size];
        var expected = new byte[size];
        for (int i = 0; i < size; i++) expected[i] = (byte)i;
        var times = new long[count];
        long start = 0, heap = 0, requestBytes = 0;
        for (int i = -warmup; i < count; i++)
        {
            if (i == 0)
            {
                heap = GC.GetTotalAllocatedBytes(true);
                start = Now();
            }
            long before = Now();
#if NET11_0_OR_GREATER
            Get(client, url, buffer, expected);
#else
            unsafe
            {
                // SAFETY: the response is consumed and disposed in Get.
                // Idle connections belong to the handler's own arenas.
                using (arena.OpenObjectScope())
                {
                    Get(client, url, buffer, expected);
                    if (i >= 0) requestBytes += (long)arena.Used;
                }
            }
#endif
            long elapsed = Now() - before;
            if (i >= 0) times[i] = elapsed;
        }
        long total = Now() - start;
        heap = GC.GetTotalAllocatedBytes(true) - heap;
#if NET11_0_OR_GREATER
        Console.WriteLine(Environment.Version);
#else
        unsafe { arena.Destroy(); } // SAFETY: all request scopes have ended.
#endif
        times.AsSpan().Sort();
        Console.WriteLine(Frequency + " " + total + " " + Percentile(times, 50)
            + " " + Percentile(times, 95) + " " + Percentile(times, 99)
            + " " + heap + " " + requestBytes);
    }
}
