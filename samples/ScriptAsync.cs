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

    public static async Task<int> Main()
    {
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
