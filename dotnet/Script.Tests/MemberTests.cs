using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace ZeroScript;

public sealed partial class ScriptEngine
{
    sealed class Prices : HttpMessageHandler
    {
        internal int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
                                                               CancellationToken token)
        {
            if (request.RequestUri?.AbsoluteUri != "https://shop.invalid/price/7" ||
                request.Method != HttpMethod.Get || !token.CanBeCanceled)
                throw new Exception("Unexpected HTTP request");
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent("21")
            });
        }
    }

    static async Task CheckMembers()
    {
        static void Require(bool valid, string reason)
        {
            if (!valid) throw new Exception("Host binding: " + reason);
        }

        const uint Catalog = 1, Network = 2;
        var host = new ScriptHost();
        var row = new Order { Total = 7 };
        var catalog = host.Bind("catalog", row);
        var prices = new Prices();
        using var client = new HttpClient(prices) { BaseAddress = new Uri("https://shop.invalid/") };
        var api = host.Bind("api", client);
        Require(catalog.TryAdd("total", Catalog, 5, static r => r.Total) &&
                api.TryAddAsync("price", Network, 7, static async (http, id, ct) =>
                {
                    if (id != 7) return 0;
                    return int.Parse(await http.GetStringAsync($"price/{id}", ct));
                }) &&
                catalog.TryAdd("price", Catalog, 5, static (r, id) => r.Total * id) &&
                catalog.TryAdd("cost", Catalog, 5, static (r, x, y) => r.Total * x + y) &&
                catalog.TryAddPredicate("valid", Catalog, 3, static (r, id) =>
                {
                    r.Reads++;
                    return id == r.Total;
                }) &&
                catalog.TryAddAsync("basePrice", Catalog, 2, static (r, ct) => Task.FromResult(r.Total)) &&
                catalog.TryAddAsync("add", Catalog, 2, static (r, x, y, ct) => Task.FromResult(x + y)),
                "registration");
        Require(!catalog.TryAdd("price", Network, 1, static r => 0) &&
                !host.TryAdd("catalog", Catalog, 1, () => 0) &&
                !host.Bind("catalog", row).TryAdd("other", Catalog, 1, static r => 1) &&
                !host.Bind("let", row).TryAdd("x", Catalog, 1, static r => 1) &&
                !host.Bind<Order>("bad", null!).TryAdd("x", Catalog, 1, static r => 1) &&
                !catalog.TryAdd("nullCall", Catalog, 1, (Func<Order, int>)null!),
                "invalid or conflicting members");
        var vm = new ScriptEngine(host);
        Require(!catalog.TryAdd("late", Catalog, 1, static r => 0), "frozen table");
        var conflict = new ScriptEngine(new ScriptInput<int>("api"), host);
        Require(conflict.Compile("return 1;") == ScriptStatus.InvalidInput, "input collision");
        foreach (var rule in new[] {
            "return api.GetType();", "return api.GetStringAsync(7);", "return api;",
            "return catalog.price(true);", "return catalog.price();", "return catalog.Reads;",
            "return await catalog.price(1);", "return api.price(1);", "let api=1; return api;",
            "let x=1; return api.x;", "return price(1);", "return catalog.total().ToString();"
        })
            Require(vm.Compile(rule) is ScriptStatus.SyntaxError or ScriptStatus.TypeError, rule);

        Require(vm.Compile("return catalog.cost(catalog.price(2),catalog.total());") ==
                ScriptStatus.Ready && vm.RequiredPermissions == Catalog &&
                vm.Start(permissions: Catalog) == ScriptStatus.Running &&
                vm.Run() == ScriptStatus.Completed && vm.Value == 105, "nested members");
        Require(vm.Compile("return await catalog.add(await catalog.basePrice(), 2);") ==
                ScriptStatus.Ready && vm.Start(permissions: Catalog) == ScriptStatus.Running &&
                await vm.RunAsync() == ScriptStatus.Completed && vm.Value == 9, "async arities");

        const string a = "var a=array(3); a[0]=7; a[2]=7;";
        foreach (string terminal in new[] { "Any(x=>catalog.valid(x))", "All(x=>!catalog.valid(x))" })
        {
            row.Reads = 0;
            Require(vm.Compile(a + "if(a." + terminal + "){return 1;} return 0;") ==
                    ScriptStatus.Ready && vm.Start(permissions: Catalog) == ScriptStatus.Running,
                    terminal);
            while (vm.Step(1) == ScriptStatus.Running) { }
            Require(vm.Status == ScriptStatus.Completed && row.Reads == 1 &&
                    vm.Value == (terminal.StartsWith("Any") ? 1 : 0), "short circuit");
        }

        const string httpRule = a + "return a.Where(x=>catalog.valid(x)).Sum(x=>await api.price(x));";
        row.Reads = 0;
        Require(vm.Compile(httpRule) == ScriptStatus.Ready &&
                vm.RequiredPermissions == (Catalog | Network) &&
                vm.Start(permissions: Catalog) == ScriptStatus.PermissionDenied &&
                row.Reads == 0 && prices.Calls == 0, "deny before any effects");
        vm.Start(permissions: Catalog | Network);
        while (vm.Step(1) == ScriptStatus.Running) { }
        Require(vm.Status == ScriptStatus.AwaitingHost && prices.Calls == 0, "wait for driver");
        int cost = 100000 - vm.FuelRemaining;
        vm.Start(permissions: Catalog | Network, fuel: cost - 1);
        Require(await vm.RunAsync() == ScriptStatus.FuelExhausted && prices.Calls == 0, "partial cost");
        vm.Start(permissions: Catalog | Network);
        Require(await vm.RunAsync(maxAsyncCalls: 1) == ScriptStatus.AsyncCallLimitExceeded &&
                prices.Calls == 1, "async budget");
        vm.Start(permissions: Catalog | Network);
        Require(await vm.RunAsync(maxAsyncCalls: 2) == ScriptStatus.Completed &&
                prices.Calls == 3 && vm.Value == 42, "HTTP query");
    }
}
