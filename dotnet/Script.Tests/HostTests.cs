using System;

namespace ZeroScript;

public sealed partial class ScriptEngine
{
    static void CheckHost()
    {
        static void Require(bool ok, string reason)
        {
            if (!ok) throw new Exception(reason);
        }

        const uint high = 1u << 31, both = high | 1;
        var host = new ScriptHost();
        int effects = 0;
        foreach (string name in new[] { "", " ", "1a", "a+b", "é", "input", "fn", "array", "if" })
            Require(!host.TryAdd(name, 1, 1, () => 1), "Invalid host name: " + name);
        Require(!host.TryAdd("x", 0, 1, () => 1) &&
                !host.TryAdd("x", 1, 0, () => 1) &&
                !host.TryAdd("x", 1, int.MinValue, () => 1) &&
                !host.TryAdd("x", 1, 1, (Func<int>)null!), "Invalid registration");
        Require(host.TryAdd("next", high, 3, () => ++effects) &&
                host.TryAdd("inc", 1, 1, x => x + 1) &&
                host.TryAdd("diff", both, 4, (x, y) => x - y) &&
                host.TryAddPredicate("ok", 1, 1, x => x > 0) &&
                host.TryAdd("large", 1, int.MaxValue, () => ++effects), "Registration failed");
        Require(!host.TryAdd("next", 1, 1, x => x), "Duplicate name");
        var vm = new ScriptEngine(host);
        Require(!host.TryAdd("late", 1, 1, () => 0), "Table was mutable after binding");
        var bare = new ScriptEngine();
        bare.Expect(false, (Op.HostCall, 0), (Op.Return, 0));
        vm.Expect(false, (Op.HostCall, -1), (Op.Return, 0));
        vm.Expect(false, (Op.HostCall, host.Count), (Op.Return, 0));
        vm.Expect(false, (Op.HostCall, 1), (Op.Return, 0));
        vm.Expect(false, (Op.Boolean, 1), (Op.HostCall, 1), (Op.Return, 0));
        vm.Expect(false, (Op.Input, 0), (Op.HostCall, 3), (Op.Return, 0));
        vm.Expect(true, (Op.Input, 0), (Op.HostCall, 1), (Op.Return, 0));

        Require(vm.Compile("let next=1; return next;") == ScriptStatus.SyntaxError &&
                vm.Compile("fn next() -> int { return 1; } return 1;") == ScriptStatus.SyntaxError &&
                vm.Compile("return inc(array(1));") == ScriptStatus.TypeError &&
                vm.Compile("return diff(1, ok(0));") == ScriptStatus.TypeError &&
                vm.CompileExpression("next()") == ScriptStatus.SyntaxError &&
                bare.Compile("return next();") == ScriptStatus.SyntaxError, "Binding rules");

        Require(vm.Compile("fn unused() -> int { return inc(2); } return next();") ==
                ScriptStatus.Ready && vm.RequiredPermissions == both, "Whole-program permissions");
        Require(vm.Start(permissions: high) == ScriptStatus.PermissionDenied &&
                vm.Run() == ScriptStatus.PermissionDenied && effects == 0, "Denied before effects");
        Require(vm.Compile("return next();") == ScriptStatus.Ready &&
                vm.RequiredPermissions == high, "Stale permission bits");
        vm.Start(stackSlots: 0, permissions: high);
        Require(vm.Run() == ScriptStatus.StackLimitExceeded && effects == 0,
                "Dispatched without space for the result");
        vm.Start(permissions: high);
        vm.Step(2);
        Require(vm.Start() == ScriptStatus.PermissionDenied && effects == 0, "Restart leaked grant");
        vm.Start(fuel: 2, permissions: high);
        Require(vm.Run() == ScriptStatus.FuelExhausted && effects == 0, "Restart leaked payment");
        Require(vm.Compile("return large();") == ScriptStatus.Ready, "Large cost");
        vm.Start(fuel: int.MaxValue, permissions: 1);
        Require(vm.Step(int.MaxValue - 1) == ScriptStatus.Running && effects == 0 &&
                vm.FuelRemaining == 1 && vm.Step(0) == ScriptStatus.Running &&
                vm.Run() == ScriptStatus.FuelExhausted && effects == 1, "Final-unit dispatch");
        Require(vm.Compile("return inc();") == ScriptStatus.TypeError &&
                vm.RequiredPermissions == 0 && vm.Start(permissions: both) == ScriptStatus.TypeError,
                "Failed compilation kept previous code");
        Require(vm.CompileExpression("1") == ScriptStatus.Ready &&
                vm.Start() == ScriptStatus.Running && vm.Run() == ScriptStatus.Completed,
                "Formula retained host requirements");

        // The first call is paid after 3 units, the second after 7.
        // A zero-cost restart or a repeated invocation changes the observable count.
        Require(vm.Compile("return diff(inc(next()),next());") == ScriptStatus.Ready,
                "Nested calls");
        var random = new Random(711);
        for (int i = 0; i < 1000; i++)
        {
            effects = 0;
            int fuel = random.Next(1, 16);
            vm.Start(fuel: fuel, permissions: both);
            int spent = 0;
            while (vm.Status == ScriptStatus.Running)
            {
                Require(spent < Math.Min(fuel, 12), "Step failed to terminate");
                int units = random.Next(1, 6);
                spent = Math.Min(Math.Min(fuel, 12), spent + units);
                vm.Step(units);
                Require(vm.FuelRemaining == fuel - spent &&
                        effects == (spent < 3 ? 0 : spent < 7 ? 1 : 2), "Incorrect slice effects");
            }
            Require(fuel < 12 ? vm.Status == ScriptStatus.FuelExhausted :
                    vm.Status == ScriptStatus.Completed && vm.Value == 0, "Nested result");
        }
        Require(vm.Compile("return diff(20, inc(3));") == ScriptStatus.Ready &&
                vm.Start(permissions: 1) == ScriptStatus.PermissionDenied &&
                vm.Start(permissions: high) == ScriptStatus.PermissionDenied &&
                vm.Start(permissions: both) == ScriptStatus.Running &&
                vm.Run() == ScriptStatus.Completed && vm.Value == 16, "Required bits or order");

        const string recursive = """
            fn sum(n: int) -> int {
                if (n == 0) { return 0; }
                return next() + sum(n - 1);
            }
            var a = array(1);
            a[0] = sum(input);
            return a[0];
            """;
        var shared = new ScriptEngine(host);
        Require(shared.Compile(recursive) == ScriptStatus.Ready, "Recursive binding");
        effects = 0;
        shared.Start(input: 3, callDepth: 4, permissions: high);
        while (shared.Step(1) == ScriptStatus.Running) { }
        Require(shared.Status == ScriptStatus.Completed && shared.Value == 6 &&
                effects == 3 && shared.HeapWordsUsed == 2, "Recursive host calls");
        Require(vm.RequiredPermissions == both && vm.Start() == ScriptStatus.PermissionDenied,
                "Shared registry changed another engine's grants");

        var other = new ScriptHost();
        Require(other.TryAdd("reenter", 1, 1, () =>
        {
            Require(vm.Compile("return 0;") == ScriptStatus.InHostCall &&
                    vm.CompileExpression("0") == ScriptStatus.InHostCall &&
                    vm.Start() == ScriptStatus.InHostCall &&
                    vm.Step(1) == ScriptStatus.InHostCall && vm.Run() == ScriptStatus.InHostCall,
                    "Callback re-entered engine");
            return 21;
        }), "Reentry registration");
        Require(other.TryAdd("fail", 1, 1, () => throw new InvalidOperationException()),
                "Exception registration");
        vm = new ScriptEngine(other);
        Require(vm.Compile("return 2 * reenter();") == ScriptStatus.Ready &&
                vm.Start(permissions: 1) == ScriptStatus.Running &&
                vm.Run() == ScriptStatus.Completed && vm.Value == 42, "Reentry affected result");
        Require(vm.Compile("return fail();") == ScriptStatus.Ready, "Exception binding");
        vm.Start(permissions: 1);
        try { vm.Run(); throw new Exception("Host exception was swallowed"); }
        catch (InvalidOperationException) { }
        Require(vm.Run() == ScriptStatus.HostError && vm.Start() == ScriptStatus.PermissionDenied,
                "Failed callback was resumable");

        var full = new ScriptHost();
        for (int i = 0; i < ScriptHost.MaxFunctions; i++)
            Require(full.TryAdd("_f" + i, 1, 1, () => 0), "Premature table limit");
        Require(!full.TryAdd("extra", 1, 1, () => 0), "Table limit");
    }
}
