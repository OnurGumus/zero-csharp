using System;

namespace ZeroScript;

public sealed partial class ScriptEngine
{
    sealed class Order
    {
        internal int Total, Reads;
        internal string Tier = "";
        internal bool Paid;
    }

    static void CheckInputs()
    {
        static void Check(bool valid, string name)
        {
            if (!valid) throw new Exception("Structured input: " + name);
        }

        const uint Billing = 1, Loyalty = 1u << 31, Pricing = 4;
        const uint All = Billing | Loyalty | Pricing;
        var fields = new ScriptInput<Order>("order");
        Check(!fields.TryAddInt("x", 0, x => 1) &&
              !fields.TryAddInt("x", 1, x => 1, 0) &&
              !fields.TryAddString("x", 1, null!) &&
              !fields.TryAddBool("x.y", 1, x => true), "invalid registration");
        Check(fields.TryAddInt("total", Billing, x => { x.Reads++; return x.Total; }, 3) &&
              !fields.TryAddString("total", Pricing, x => x.Tier) &&
              fields.TryAddString("tier", Loyalty, x => x.Tier) &&
              fields.TryAddBool("paid", Billing, x => x.Paid) &&
              fields.TryAddInt("unused", 8, x => throw new Exception("unused field")), "registration");
        var host = new ScriptHost();
        Check(host.TryAdd("twice", Pricing, 3, x => x * 2), "function");
        var vm = new ScriptEngine(fields, host);
        Check(!fields.TryAddInt("late", 1, x => 1) && !host.TryAdd("late", 1, 1, () => 1),
              "freeze");
        var row = new Order { Total = 20, Paid = true, Tier = "gold" };
        const string rule = """
            fn subtotal() -> int { return twice(order.total); }
            let item = { vip: order.tier == "gold", price: subtotal() };
            if (order.paid) {
                if (item.vip) { return item.price + order.total; }
            }
            return 0;
            """;
        Check(vm.Compile(rule) == ScriptStatus.Ready && vm.RequiredPermissions == All, "mask");
        foreach (uint grant in new[] { 0u, Billing | Loyalty, Loyalty | Pricing, Billing | Pricing })
            Check(vm.StartWith(row, permissions: grant) == ScriptStatus.PermissionDenied &&
                  vm.Run() == ScriptStatus.PermissionDenied && row.Reads == 0, "missing grant");
        Check(vm.Start(permissions: All) == ScriptStatus.InvalidInput &&
              vm.StartWith<object>(row, permissions: All) == ScriptStatus.InvalidInput &&
              vm.StartWith<Order>(null!, permissions: All) == ScriptStatus.InvalidInput &&
              vm.StartWith(row, permissions: All, stackSlots: -1) == ScriptStatus.InvalidLimits &&
              row.Reads == 0, "missing, mismatched or null object");
        Check(vm.StartWith(row, permissions: All) == ScriptStatus.Running && row.Reads == 1,
              "selected once");
        vm.Step(1);
        row.Total = 0;
        row.Paid = false;
        row.Tier = "basic";
        Check(vm.Run() == ScriptStatus.Completed && vm.Value == 60 && row.Reads == 1,
              "snapshot across slices and calls");
        Check(vm.StartWith(row) == ScriptStatus.PermissionDenied && row.Reads == 1 &&
              vm.StartWith(row, permissions: All) == ScriptStatus.Running &&
              vm.Run() == ScriptStatus.Completed && vm.Value == 0 && row.Reads == 2, "restart");

        Check(vm.Compile("if(false){return order.total;} return 1;") == ScriptStatus.Ready &&
              vm.StartWith(row) == ScriptStatus.PermissionDenied && row.Reads == 2, "dead branch");
        Check(vm.Compile("return order.total;") == ScriptStatus.Ready &&
              vm.RequiredPermissions == Billing &&
              vm.StartWith(row, fuel: 2, permissions: Billing) == ScriptStatus.FuelExhausted &&
              row.Reads == 2 &&
              vm.StartWith(row, fuel: 5, permissions: Billing) == ScriptStatus.Running &&
              vm.Run() == ScriptStatus.Completed && vm.FuelRemaining == 0 && row.Reads == 3,
              "exact fuel and no inherited fields");
        Check(vm.Compile("return order.tier;") == ScriptStatus.Ready &&
              vm.StartWith(row, permissions: Loyalty, heapWords: 5) == ScriptStatus.MemoryLimitExceeded &&
              vm.StartWith(row, permissions: Loyalty, fuel: 6) == ScriptStatus.FuelExhausted &&
              vm.HeapWordsUsed == 0, "input copy limits");
        row.Tier = new string('a', MaxStringLength + 1);
        Check(vm.StartWith(row, permissions: Loyalty) == ScriptStatus.MemoryLimitExceeded,
              "string cap");
        row.Tier = null!;
        Check(vm.StartWith(row, permissions: Loyalty) == ScriptStatus.InvalidInput &&
              vm.Step(1) == ScriptStatus.InvalidInput, "null field");

        foreach (var code in new[] {
            "return order;", "return order.Reads;", "return order.tier();",
            "return order.total.name;", "order.total=1;return 1;",
            "let order={a:1};return 1;", "fn order() -> int {return 1;} return 0;",
            "fn f(order:int)->int{return order;} return 1;",
            "return order.tier + order.total;", "return twice(order.paid);"
        })
        {
            Check(vm.Compile(code) is ScriptStatus.SyntaxError or ScriptStatus.TypeError, code);
            Check(vm.RequiredPermissions == 0 && vm.StartWith(row, permissions: All)
                  is ScriptStatus.SyntaxError or ScriptStatus.TypeError, "failed compile");
        }
        Check(vm.CompileExpression("order.total") == ScriptStatus.SyntaxError &&
              vm.CompileExpression("input*2") == ScriptStatus.Ready &&
              vm.Start(21) == ScriptStatus.Running && vm.Run() == ScriptStatus.Completed &&
              vm.Value == 42, "formula independence");

        var ret = (Op.Return, 0);
        new ScriptEngine().Expect(false, (Op.InputField, 0), ret);
        vm.Expect(false, (Op.InputField, -1), ret);
        vm.Expect(false, (Op.InputField, fields.Count), ret);
        vm.Expect(false, (Op.InputField, 1), ret);
        vm.Expect(false, (Op.InputField, 2), ret);
        vm.Expect(true, (Op.InputField, 0), ret);
        var clash = new ScriptHost();
        Check(clash.TryAdd("order", 1, 1, () => 1) &&
              new ScriptEngine(fields, clash).Compile("return 1;") == ScriptStatus.InvalidInput &&
              new ScriptEngine(new ScriptInput<Order>("input")).Compile("return 1;")
                  == ScriptStatus.InvalidInput, "conflicting record name");

        var full = new ScriptInput<int>("args");
        for (int i = 0; i < ScriptInput.MaxFields; i++)
            Check(full.TryAddInt("f" + i, Billing, n => n), "field capacity");
        Check(!full.TryAddInt("extra", Billing, n => n), "field limit");
        var compact = new ScriptEngine(full, compact: true);
        Check(compact.Compile("return args.f15;") == ScriptStatus.Ready &&
              compact.StartWith(42, permissions: Billing) == ScriptStatus.Running &&
              compact.Run() == ScriptStatus.Completed && compact.Value == 42, "last field");

        var readers = new ScriptInput<int>("row");
        Check(readers.TryAddInt("number", 1, n =>
        {
            Check(vm.StartWith(n) == ScriptStatus.InHostCall && vm.Start() == ScriptStatus.InHostCall &&
                  vm.Run() == ScriptStatus.InHostCall && vm.Compile("return 0;") == ScriptStatus.InHostCall,
                  "reentrant reader");
            if (n < 0) throw new InvalidOperationException();
            return n;
        }), "exception reader");
        vm = new ScriptEngine(readers);
        Check(vm.Compile("return row.number;") == ScriptStatus.Ready, "exception rule");
        try { vm.StartWith(-1, permissions: 1); throw new Exception("Expected exception"); }
        catch (InvalidOperationException) { }
        Check(vm.Run() == ScriptStatus.HostError &&
              vm.StartWith(42, permissions: 1) == ScriptStatus.Running &&
              vm.Run() == ScriptStatus.Completed && vm.Value == 42, "exception recovery");
    }

    static void CheckInputSnapshots()
    {
        var fields = new ScriptInput<(string A, string B)>("pair");
        fields.TryAddString("a", 1, p => p.A);
        fields.TryAddString("b", 2, p => p.B);
        var first = new ScriptEngine(fields);
        var second = new ScriptEngine(fields);
        if (first.Compile("return pair.a + text + pair.b;") != ScriptStatus.Ready ||
            second.Compile("return pair.b;") != ScriptStatus.Ready)
            throw new Exception("Pair binding");
        var rng = new Random(37129);
        for (int i = 0; i < 1000; i++)
        {
            string a = new string('a', rng.Next(80)), b = new string('b', rng.Next(80));
            // text, a, b, a+text, a+text+b each take one header word.
            int words = 8 + 3 * a.Length + 2 * b.Length;
            first.StartWith((a,b), text: "|", permissions: 3, heapWords: words);
            first.Step(rng.Next(1, 5));
            second.StartWith((b,a), permissions: 2);
            if (second.Run() != ScriptStatus.Completed || !second.TextValue.SequenceEqual(a) ||
                first.Run() != ScriptStatus.Completed || !first.TextValue.SequenceEqual(a + "|" + b) ||
                first.HeapWordsUsed != words)
                throw new Exception($"Shared schema or string offset in case {i}");
            first.StartWith((a,b), text: "|", permissions: 3, heapWords: words - 1);
            if (first.Run() != ScriptStatus.MemoryLimitExceeded)
                throw new Exception($"Exceeded shared string heap in case {i}");
        }
    }
}
