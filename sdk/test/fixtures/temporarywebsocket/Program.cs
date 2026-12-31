#nullable enable
using System;
using System.Net.WebSockets;

static class Program
{
    // docs:ask
    static Exception? Talk(string url, string text, int timeout) => Catch.Run(() =>
    {
        string reply = ClientWebSocket.ExchangeText(url, text, 128, timeout);
        Console.WriteLine(reply);
    });

    static void Ask(string url, string text, int timeout)
    {
        using var scope = Temporary.Open();
        var error = Talk(url, text, timeout);
        if (error is OperationCanceledException)
            Console.WriteLine("No answer in time.");
        else if (error != null)
            Console.WriteLine("WebSocket exchange failed.");
    }
    // docs:end

#if REJECT
    static string BadReply(string url)
    {
        using var scope = Temporary.Open();
        return ClientWebSocket.ExchangeText(url, "hello", 128, 5000);
    }

    static void BadSocket(string url)
    {
        using var scope = Temporary.Open();
        new ClientWebSocket().ConnectAsync(url);
    }
#endif

    static void Main(string[] args)
    {
        string url = args[0];
        long before = 0;
        // Six replies, a reply timeout and an upgrade timeout, then repeat and recover.
        for (int i = 0; i < 17; i++)
        {
            Ask(url, "hello", i % 8 >= 6 ? 1000 : 5000);
            if (i == 7) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before)
            throw new Exception("Kept a WebSocket conversation.");
    }
}
