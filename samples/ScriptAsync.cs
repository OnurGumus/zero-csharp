// ./build.sh ScriptAsync && ./run.sh ScriptAsync
using System;
using System.Threading;
using System.Threading.Tasks;
using ZeroScript;

namespace ScriptAsyncSample;

public static class Program
{
    static int s_calls, s_failures;

    static void Check(string name, bool ok)
    {
        if (ok) return;
        Console.WriteLine($"FAIL {name}");
        s_failures++;
    }

    static async Task<int> Price(int id, CancellationToken token)
    {
        s_calls++;
        await Task.Yield();
        return token.IsCancellationRequested ? 0 : id * 2;
    }

    // docs:quote
    static async Task<int> Quote(int item)
    {
        static async Task<int> Lookup(int id, CancellationToken token)
        {
            await Task.Delay(10, token);
            return id * 2;
        }

        const uint readPrices = 1;
        var host = new ScriptHost();
        if (!host.TryAddAsync("price", readPrices, 5, Lookup)) return -1;
        var vm = new ScriptEngine(host);
        if (vm.Compile("return await price(input);") != ScriptStatus.Ready)
            return -1;
        if (vm.Start(input: item, fuel: 7, permissions: readPrices)
            != ScriptStatus.Running) return -1;

        var status = await vm.RunAsync(timeoutMilliseconds: 1000,
                                       maxAsyncCalls: 1);
        return status == ScriptStatus.Completed ? vm.Value : -1;
    }
    // docs:end

    static ScriptEngine RegisterInScope()
    {
        var host = new ScriptHost();
        var fields = new ScriptInput<int>("row");
        Func<int, int> number = static x => x;
        Func<int, bool> enabled = static x => x > 0;
        Func<int, string> label = static x => "ok";
        Func<int> one = static () => 1;
        Func<int, int, int> sum = static (a, b) => a + b;
        Func<CancellationToken, Task<int>> two = static _ => Task.FromResult(2);
        Func<int, CancellationToken, Task<int>> twice =
            static (x, _) => Task.FromResult(x * 2);
        ScriptHost.BinaryAsync add = static (x, y, _) => Task.FromResult(x + y);
        var catalog = host.Bind("catalog", new int[] { 21 });
        ScriptHost.Members<int[]>.UnaryAsync price =
            static (items, id, _) => Task.FromResult(id == 0 ? items[0] : 0);

        var temporary = Arena.Create(4096);
        Arena.ObjectScope scope;
        // SAFETY: names are literals and all delegates and tables predate the scope.
        unsafe { scope = temporary.OpenObjectScope(); }
        using (scope)
        {
            nuint before = temporary.Used;
            Check("scope fields", fields.TryAddInt("id", 1, number) &&
                  fields.TryAddBool("enabled", 1, enabled) &&
                  fields.TryAddString("label", 1, label));
            Check("scope sync", host.TryAdd("one", 1, 1, one) &&
                  host.TryAdd("number", 1, 1, number) &&
                  host.TryAdd("sum", 1, 1, sum) &&
                  host.TryAddPredicate("valid", 1, 1, enabled));
            Check("scope async", host.TryAddAsync("two", 1, 1, two) &&
                  host.TryAddAsync("twice", 1, 1, twice) &&
                  host.TryAddAsync("add", 1, 1, add));
            Check("scope member", catalog.TryAddAsync("price", 1, 1, price));
            Check("registration storage", temporary.Used == before);
        }
        unsafe { temporary.Destroy(); } // SAFETY: no temporary data was retained.
        return new ScriptEngine(fields, host);
    }

    public static async Task<int> Main()
    {
        Check("quote", await Quote(21) == 42);
        var scoped = RegisterInScope();
        const string lookup = """
            if (row.enabled) {
                if (valid(row.id)) {
                    if (row.label == "ok") {
                        let n = sum(number(row.id), one());
                        return await add(await twice(n), await two());
                    }
                }
            }
            return 0;
            """;
        Check("scope compile", scoped.Compile(lookup) == ScriptStatus.Ready);
        Check("scope snapshot", scoped.StartWith(19, permissions: 1) == ScriptStatus.Running);
        Check("scope dispatch", await scoped.RunAsync() == ScriptStatus.Completed &&
              scoped.Value == 42);
        Check("member compile", scoped.Compile(
            "let ids=array(2); return ids.Sum(i=>await catalog.price(i));")
              == ScriptStatus.Ready);
        scoped.Start(permissions: 1);
        Check("member dispatch", await scoped.RunAsync() == ScriptStatus.Completed &&
              scoped.Value == 42);

        // Two immediately completed calls share one 1024-unit slice.
        var cached = new ScriptHost();
        Check("cached lookup", cached.TryAddAsync("cached", 1, 512,
              static _ => Task.FromResult(21)));
        var fast = new ScriptEngine(cached);
        Check("cached compile", fast.Compile("return await cached() + await cached();")
              == ScriptStatus.Ready);
        fast.Start(fuel: 1026, permissions: 1);
        var pending = fast.RunAsync(maxAsyncCalls: 2);
#if !ZERO_DOTNET
        // Cooperative fibers cannot resume before this method yields.
        Check("yield across calls", !pending.IsCompleted && fast.FuelRemaining == 2 &&
              fast.Status == ScriptStatus.InHostCall);
#endif
        Check("resume after yield", await pending == ScriptStatus.Completed &&
              fast.Value == 42 && fast.FuelRemaining == 0);

        const uint ReadPrice = 1;
        var host = new ScriptHost();
        var gate = new TaskCompletionSource<int>();
        Check("register", host.TryAddAsync("price", ReadPrice, 5, Price));
        Check("wait", host.TryAddAsync("pending", ReadPrice, 1, _ => gate.Task));
        var failed = new TaskCompletionSource<int>();
        failed.SetException(new InvalidOperationException("expected"));
        Check("fault", host.TryAddAsync("fault", ReadPrice, 1,
              _ => failed.Task));
        var vm = new ScriptEngine(host);
        Check("compile", vm.Compile("return await price(input);") == ScriptStatus.Ready);
        Check("deny", vm.Start(21) == ScriptStatus.PermissionDenied && s_calls == 0);
        vm.Start(21, fuel: 5, permissions: ReadPrice);
        Check("short fuel", await vm.RunAsync() == ScriptStatus.FuelExhausted && s_calls == 0);
        vm.Start(21, fuel: 7, permissions: ReadPrice);
        Check("partial", vm.Step(5) == ScriptStatus.Running && s_calls == 0);
        Check("paid", vm.Step(1) == ScriptStatus.AwaitingHost && s_calls == 0);
        Check("resume", await vm.RunAsync() == ScriptStatus.Completed &&
              vm.Value == 42 && vm.FuelRemaining == 0 && s_calls == 1);
        Check("await required", vm.Compile("return price(1);") == ScriptStatus.TypeError);

        const string rule = """
            fn quote(n: int) -> int { return 1 + await price(n); }
            var a = array(1);
            a[0] = quote(input);
            return a[0] + await price(1);
            """;
        Check("nested", vm.Compile(rule) == ScriptStatus.Ready);
        vm.Start(20, permissions: ReadPrice);
        Check("operands", await vm.RunAsync() == ScriptStatus.Completed && vm.Value == 43);
        vm.Start(20, permissions: ReadPrice);
        Check("call count", await vm.RunAsync(maxAsyncCalls: 1) == ScriptStatus.AsyncCallLimitExceeded &&
              s_calls == 4);

        Check("compile wait", vm.Compile("return await pending();") == ScriptStatus.Ready);
        using var source = new CancellationTokenSource();
        vm.Start(permissions: ReadPrice);
        var run = vm.RunAsync(source.Token);
        Check("suspended", !run.IsCompleted && vm.Start() == ScriptStatus.InHostCall &&
              vm.Compile("return 1;") == ScriptStatus.InHostCall);
        source.Cancel();
        Check("canceled", await run == ScriptStatus.Canceled);
        vm.Start(permissions: ReadPrice);
        Check("timeout", await vm.RunAsync(timeoutMilliseconds: 20) == ScriptStatus.TimedOut);
        gate.SetResult(123);
        await Task.Yield();
        Check("late result", vm.Run() == ScriptStatus.TimedOut);
        vm.Start(permissions: ReadPrice);
        Check("restart", await vm.RunAsync() == ScriptStatus.Completed && vm.Value == 123);
        Check("compile fault", vm.Compile("return await fault();") == ScriptStatus.Ready);
        vm.Start(permissions: ReadPrice);
        Check("faulted task", await vm.RunAsync() == ScriptStatus.HostError);
        Console.WriteLine(s_failures == 0 ? "PASS ZeroScript async" : "FAIL ZeroScript async");
        return s_failures;
    }
}
