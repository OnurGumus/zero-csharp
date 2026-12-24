// One dependency injection scope for each request: every service is disposed,
// also when the handler throws or waits, and no memory stays behind.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Runtime;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

sealed class Counter { public int Opened, Closed; }

interface IStore { int Count { get; } }
sealed class Store : IStore, IDisposable
{
    readonly Counter _counter;
    readonly List<string> _rows = new();
    public Store(Counter counter)
    {
        _counter = counter;
        counter.Opened++;
        for (int i = 0; i < 20; i++) _rows.Add("row " + i);
    }
    public int Count => _rows.Count;
    public void Dispose() => _counter.Closed++;
}
// docs:history
sealed class History
{
    readonly List<string> _lines = new();
    public int Count => _lines.Count;
    public string Join() => string.Join(",", _lines);

    public void Add(string line)
    {
        using (ObjectAllocator.Lasting())
            _lines.Add(new string(line.AsSpan()));
    }
}
// docs:end
sealed class Orders(IStore store) { public string Describe() => store.Count + " rows"; }

static class Program
{
    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception(what);
    }

    static async Task Requests(HttpClient client, string url, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Check(await client.GetStringAsync(url + "/orders") == "20 rows", "orders");
            Check(await client.GetStringAsync(url + "/slow") == "20 rows", "slow");
            using var failed = await client.GetAsync(url + "/fail");
            Check(failed.StatusCode == HttpStatusCode.InternalServerError, "fail");
        }
    }

    static int Main()
    {
        var services = new ServiceCollection();
        services.AddSingleton<Counter>();
        services.AddSingleton<History>();
        services.AddScoped<IStore, Store>();
        services.AddScoped<Orders>();
        using var provider = services.BuildServiceProvider();
        var counter = provider.GetRequiredService<Counter>();
        var history = provider.GetRequiredService<History>();

        using var app = WebApplication.Create();
        // docs:handler
        app.MapGet("/orders", context =>
        {
            using var scope = provider.CreateScope();
            var orders = scope.ServiceProvider.GetRequiredService<Orders>();
            return orders.Describe();
        });
        // docs:end
        app.MapGet("/slow", async (HttpContext context) =>
        {
            using var scope = provider.CreateScope();
            var orders = scope.ServiceProvider.GetRequiredService<Orders>();
            if (history.Count < 3) history.Add(orders.Describe());
            await Task.Delay(1);
            return Results.Text(orders.Describe());
        });
        app.MapGet("/fail", string (context) =>
        {
            using var scope = provider.CreateScope();
            throw new InvalidOperationException(
                scope.ServiceProvider.GetRequiredService<Orders>().Describe());
        });

        Task running = app.RunAsync(IPAddress.Parse("127.0.0.1"), 0);
        string url = "http://127.0.0.1:" + app.Port;
        using (var client = new HttpClient())
        {
            var arena = Arena.Create();
            long after = 0;
            foreach (int count in new[] { 20, 20, 200 })
            {
                long before = GC.GetTotalAllocatedBytes();
                Arena.ObjectScope objects;
                unsafe { objects = arena.AllocateObjectsHere(); } // SAFETY: nothing of the requests is kept
                using (objects) Requests(client, url, count).GetAwaiter().GetResult();
                after = GC.GetTotalAllocatedBytes() - before;
                Console.WriteLine(count + " rounds, heap grew " + after);
            }
            Check(after == 0, "the requests left " + after + " bytes");
            unsafe { arena.Destroy(); } // SAFETY: nothing uses it any more
        }
        app.Stop();
        running.Wait();
        Check(counter.Opened == 720 && counter.Closed == 720, "opened " + counter.Opened + ", closed " + counter.Closed);
        history.Add("last");
        Check(history.Count == 4 && history.Join() == "20 rows,20 rows,20 rows,last", "the history: " + history.Join());
        Console.WriteLine("injection http passed");
        return 0;
    }
}
