using System;
using System.Threading;
using System.Threading.Tasks;

namespace ZeroScript;

public sealed partial class ScriptEngine
{
    static async Task CheckAsync()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("Async: " + message);
        }

        int calls = 0;
        const uint Read = 1, Write = 2, All = Read | Write;
        var host = new ScriptHost();
        var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken seen = default;
        Check(host.TryAddAsync("lookup", Read, 5, (id, token) =>
        {
            seen = token;
            calls++;
            return gate.Task;
        }), "register");
        Check(host.TryAddAsync("diff", Write, 3, (a, b, token) => Task.FromResult(a - b)) &&
              host.TryAddAsync("one", Read, 1, token => Task.FromResult(1)) &&
              host.TryAdd("sync", Write, 1, () => 1), "overloads");
        Check(!host.TryAdd("lookup", Write, 1, () => 1) &&
              !host.TryAddAsync("await", Write, 1, _ => Task.FromResult(1)) &&
              !host.TryAddAsync("bad", 0, 1, _ => Task.FromResult(1)) &&
              !host.TryAddAsync("bad", Write, 0, _ => Task.FromResult(1)), "registration rules");
        var vm = new ScriptEngine(host);
        var ret = (Op.Return, 0);
        var num = (Op.Constant, 1);
        vm.Expect(false, num, (Op.HostCall, 0), ret);
        vm.Expect(false, (Op.Await, 3), ret);
        vm.Expect(false, (Op.Await, -1), ret);
        vm.Expect(false, (Op.Await, 0), ret);
        vm.Expect(false, (Op.Boolean, 1), (Op.Await, 0), ret);
        vm.Expect(true, num, (Op.Await, 0), ret);

        foreach (string code in new[] {
            "return await 42;", "return await sync();", "return lookup(1);",
            "return await lookup(true);", "return await lookup();",
            "return await lookup(1,2);", "return await unknown();",
            "return await await one();", "let await=1; return await;",
            "fn f() -> int {return 1;} return await f();"
        })
            Check(vm.Compile(code) is ScriptStatus.TypeError or ScriptStatus.SyntaxError, code);
        Check(vm.CompileExpression("await one()") == ScriptStatus.SyntaxError, "formula");

        const string rule = """
            fn price(n: int) -> int {
                if (n == 0) { return await lookup(5); }
                return n + price(n - 1);
            }
            var a = array(1);
            a[0] = await diff(price(input), await one());
            return a[0] + sync();
            """;
        Check(vm.Compile(rule) == ScriptStatus.Ready && vm.RequiredPermissions == All, "compile");
        Check(vm.Start(3, permissions: Read) == ScriptStatus.PermissionDenied &&
              await vm.RunAsync() == ScriptStatus.PermissionDenied && calls == 0, "deny");
        vm.Start(3, permissions: All, heapWords: 2, callDepth: 4);
        Check(vm.Run() == ScriptStatus.AwaitingHost && calls == 0, "synchronous pause");
        int paid = vm.FuelRemaining;
        Check(vm.Step(1) == ScriptStatus.AwaitingHost && vm.FuelRemaining == paid, "no replay");
        var run = vm.RunAsync();
        Check(!run.IsCompleted && calls == 1 && seen.CanBeCanceled, "outstanding call");
        Check(vm.Start() == ScriptStatus.InHostCall && vm.StartWith(1) == ScriptStatus.InHostCall &&
              vm.Run() == ScriptStatus.InHostCall && vm.Step(1) == ScriptStatus.InHostCall &&
              await vm.RunAsync() == ScriptStatus.InHostCall &&
              vm.Compile("return 1;") == ScriptStatus.InHostCall &&
              vm.CompileExpression("1") == ScriptStatus.InHostCall, "reentry");
        gate.SetResult(36);
        Check(await run == ScriptStatus.Completed && vm.Value == 42 && vm.HeapWordsUsed == 2 &&
              calls == 1, "preserve frame, array, stack and argument order");
        int fuel = 100000 - vm.FuelRemaining;
        vm.Start(3, fuel: fuel, permissions: All);
        Check(await vm.RunAsync(maxAsyncCalls: 3) == ScriptStatus.Completed &&
              vm.Value == 42 && vm.FuelRemaining == 0, "exact budgets");
        vm.Start(3, fuel: fuel - 1, permissions: All);
        Check(await vm.RunAsync() == ScriptStatus.FuelExhausted, "short budget");
        vm.Start(3, permissions: All, callDepth: 3);
        Check(await vm.RunAsync() == ScriptStatus.CallDepthExceeded, "depth");
        vm.Start(3, permissions: All, stackSlots: 3);
        Check(await vm.RunAsync() == ScriptStatus.StackLimitExceeded, "stack");

        const string scoped = """
            let result = scope {
                let scratch = array(0);
                var data = array(1);
                data[0] = await one();
                yield data;
            };
            return result[0];
            """;
        Check(vm.Compile(scoped) == ScriptStatus.Ready &&
              vm.Start(permissions: Read, heapWords: 3) == ScriptStatus.Running &&
              vm.Run() == ScriptStatus.AwaitingHost && vm.HeapWordsUsed == 3 &&
              await vm.RunAsync() == ScriptStatus.Completed &&
              vm.HeapWordsUsed == 2 && vm.Value == 1, "scope survives await");
        Check(vm.Compile("return await lookup(input);") == ScriptStatus.Ready, "lookup rule");
        calls = 0;
        vm.Start(permissions: Read);
        Check(await vm.RunAsync(timeoutMilliseconds: -1) == ScriptStatus.InvalidLimits, "timeout");
        vm.Start(permissions: Read);
        Check(await vm.RunAsync(maxAsyncCalls: -1) == ScriptStatus.InvalidLimits, "call cap");
        vm.Start(permissions: Read);
        Check(await vm.RunAsync(maxAsyncCalls: 0) == ScriptStatus.AsyncCallLimitExceeded, "disabled");
        vm.Start(permissions: Read);
        Check(await vm.RunAsync(new CancellationToken(true)) == ScriptStatus.Canceled, "pre-cancel");
        vm.Start(permissions: Read);
        Check(await vm.RunAsync(timeoutMilliseconds: 0) == ScriptStatus.TimedOut, "zero timeout");
        Check(calls == 0, "invalid limits or pre-cancel dispatched");
        vm.Start(permissions: Read, fuel: 6);
        Check(await vm.RunAsync() == ScriptStatus.FuelExhausted && calls == 1, "last unit dispatch");

        // Do not rely on a callback honoring its token. Its late result must
        // never write into a new program running on this same engine.
        gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var source = new CancellationTokenSource();
        vm.Start(permissions: Read);
        run = vm.RunAsync(source.Token);
        source.Cancel();
        Check(await run == ScriptStatus.Canceled && seen.IsCancellationRequested, "cancel wait");
        vm.Start(permissions: Read);
        Check(await vm.RunAsync(timeoutMilliseconds: 50) == ScriptStatus.TimedOut &&
              seen.IsCancellationRequested, "deadline");
        Check(vm.Compile("return 17;") == ScriptStatus.Ready, "reuse");
        vm.Start();
        gate.SetResult(123);
        await Task.Yield();
        Check(vm.Run() == ScriptStatus.Completed && vm.Value == 17, "late completion");

        Check(vm.Compile("while(true){} return 0;") == ScriptStatus.Ready, "loop");
        vm.Start(fuel: int.MaxValue);
        Check(await vm.RunAsync(timeoutMilliseconds: 20) == ScriptStatus.TimedOut, "CPU deadline");
        vm.Start(fuel: 4097);
        Check(await vm.RunAsync() == ScriptStatus.FuelExhausted && vm.FuelRemaining == 0,
              "CPU slice accounting");

        var failures = new ScriptHost();
        failures.TryAddAsync("syncThrow", Read, 1, _ => throw new InvalidOperationException());
        failures.TryAddAsync("later", Read, 1, async _ =>
        {
            await Task.Yield();
            throw new InvalidOperationException();
        });
        failures.TryAddAsync("nullTask", Read, 1, _ => null!);
        failures.TryAddAsync("cancel", Read, 1, _ => Task.FromCanceled<int>(new CancellationToken(true)));
        vm = new ScriptEngine(failures);
        foreach (string target in new[] { "syncThrow", "later", "nullTask", "cancel" })
        {
            Check(vm.Compile($"return await {target}();") == ScriptStatus.Ready, target);
            vm.Start(permissions: Read);
            var expected = target == "cancel" ? ScriptStatus.Canceled : ScriptStatus.HostError;
            Check(await vm.RunAsync() == expected && vm.Run() == expected, target + " status");
        }

        var shared = new ScriptHost();
        shared.TryAddAsync("twice", Read, 2, async (n, ct) =>
        {
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            return n * 2;
        });
        var record = new ScriptInput<int>("order");
        record.TryAddInt("id", Write, n => n);
        async Task Worker(int index)
        {
            var engine = new ScriptEngine(record, shared);
            Check(engine.Compile("return input + await twice(order.id);") == ScriptStatus.Ready,
                  "parallel binding");
            for (int n = 0; n < 250; n++)
            {
                engine.StartWith(n, input: index, permissions: All, fuel: 7);
                Check(await engine.RunAsync() == ScriptStatus.Completed &&
                      engine.Value == index + n * 2 && engine.FuelRemaining == 0, "parallel");
            }
        }
        await Task.WhenAll(Worker(0), Worker(1), Worker(2), Worker(3));
    }
}
