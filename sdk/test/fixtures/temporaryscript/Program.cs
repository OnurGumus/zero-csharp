using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using ZeroScript;

static class Program
{
    // docs:lookup
    static int Price(HttpClient client, string url, int id)
    {
        if (id <= 0) return -1;
        using var scope = Temporary.Open();
        using var request = new HttpRequestMessage(
            HttpMethod.Get, url + id.ToString());
        if (!client.TrySend(request, out var reply, out _) ||
            !reply.IsSuccessStatusCode) return -1;
        string text = reply.Content.ReadAsString();
        return int.TryParse(text, out int cents) && cents >= 0 ? cents : -1;
    }
    // docs:end

    // docs:bind
    static ScriptEngine Prepare(HttpClient client, string url)
    {
        var host = new ScriptHost();
        var api = host.Bind("api", client);
        if (!api.TryAdd("price", 1, 10, (http, id) => Price(http, url, id)))
            throw new Exception("Could not register price");
        var vm = new ScriptEngine(host);
        if (vm.Compile("return api.price(input);") != ScriptStatus.Ready)
            throw new Exception("Invalid rule");
        return vm;
    }

    static int Quote(ScriptEngine vm, int item)
    {
        if (vm.Start(item, fuel: 12, permissions: 1) != ScriptStatus.Running ||
            vm.Run() != ScriptStatus.Completed) return -1;
        return vm.Value;
    }
    // docs:end

    // docs:async-price
    const uint ReadPrices = 1;

    static async Task<int> Lookup(int id, CancellationToken token)
    {
        if (id < 0 || id > int.MaxValue / 2) return -1;
        await Task.Delay(10, token);
        return id * 2;
    }

    static ScriptEngine PreparePrices(
        Func<int, CancellationToken, Task<int>> lookup)
    {
        var host = new ScriptHost();
        if (!host.TryAddAsync("price", ReadPrices, 5, lookup))
            throw new Exception("Could not register price");
        var vm = new ScriptEngine(host);
        if (vm.Compile("return await price(input);") != ScriptStatus.Ready)
            throw new Exception("Invalid rule");
        return vm;
    }

    static async Task<int> QuoteAsync(ScriptEngine vm, int item)
    {
        if (vm.Start(item, fuel: 7, permissions: ReadPrices)
            != ScriptStatus.Running) return -1;
        var status = await vm.RunAsync(timeoutMilliseconds: 1000,
                                       maxAsyncCalls: 1);
        return status == ScriptStatus.Completed ? vm.Value : -1;
    }
    // docs:end

    static async Task CheckAsync()
    {
        long start = GC.GetTotalAllocatedBytes();
        var vm = PreparePrices(Lookup);
        long setup = GC.GetTotalAllocatedBytes() - start;
        if (await QuoteAsync(vm, 21) != 42 || await QuoteAsync(vm, -1) != -1 ||
            await QuoteAsync(vm, int.MaxValue / 2) != int.MaxValue - 1 ||
            await QuoteAsync(vm, int.MaxValue / 2 + 1) != -1)
            throw new Exception("price bounds");
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 1; i <= 20; i++)
            if (await QuoteAsync(vm, i) != 2 * i) throw new Exception("stale price");
        long perQuote = (GC.GetTotalAllocatedBytes() - before) / 20;
        if (perQuote >= setup) throw new Exception("price setup repeated");
        Console.WriteLine($"Setup {setup} bytes, average {perQuote} bytes per quote");

        // A host can ignore cancellation and finish during a later run.
        var first = new TaskCompletionSource<int>();
        var second = new TaskCompletionSource<int>();
        int calls = 0;
        var delayed = PreparePrices((id, token) => ++calls == 1 ? first.Task : second.Task);
        if (delayed.Start(1, fuel: 7, permissions: ReadPrices) != ScriptStatus.Running ||
            await delayed.RunAsync(timeoutMilliseconds: 50) != ScriptStatus.TimedOut ||
            calls != 1 || first.Task.IsCompleted) throw new Exception("expected pending lookup");
        var next = QuoteAsync(delayed, 2);
        if (calls != 2) throw new Exception("failed to restart");
        first.SetResult(11);
        await Task.Yield();
        if (next.IsCompleted) throw new Exception("late result reached next run");
        second.SetResult(22);
        if (await next != 22) throw new Exception("wrong result after timeout");
    }

#if REJECT
    static int saved;

    static bool BadOutput(string text)
    {
        using var scope = Temporary.Open();
        return int.TryParse(text, out saved);
    }

    static string BadText(string digits)
    {
        using var scope = Temporary.Open();
        string text = "1" + digits;
        return int.TryParse(text, out int _) ? text : null;
    }

    static void BadAsync(ScriptEngine vm, System.Threading.CancellationToken token)
    {
        using var scope = Temporary.Open();
        _ = vm.RunAsync(token);
    }
#endif

    static void Main()
    {
        using var app = WebApplication.Create();
        app.MapGet("/price/21", () => "42");
        app.MapGet("/price/22", () => "sold out");
        app.MapGet("/price/23", () => "-5");
        app.MapGet("/price/24", () => "2147483648");
        app.MapGet("/price/25", () => "0");
        var server = app.RunAsync(0);
        string url = "http://127.0.0.1:" + app.Port + "/price/";
        using var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(2),
            MaxResponseContentBufferSize = 32
        };
        var vm = Prepare(client, url);
        if (vm.Start(21) != ScriptStatus.PermissionDenied)
            throw new Exception("missing permission check");
        long before = 0;
        for (int i = 0; i <= 100; i++)
        {
            if (Quote(vm, 21) != 42 || Quote(vm, 22) != -1 ||
                Quote(vm, 23) != -1 || Quote(vm, 24) != -1 ||
                Quote(vm, 25) != 0 || Quote(vm, 26) != -1 || Quote(vm, 0) != -1)
                throw new Exception("wrong price");
            if (i == 0) before = GC.GetTotalAllocatedBytes();
        }
        if (GC.GetTotalAllocatedBytes() != before) throw new Exception("heap grew");
        app.Stop();
        server.Wait();
        CheckAsync().Wait();
        Console.WriteLine("prices passed");
    }
}
