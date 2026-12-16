using System;
using System.Linq;

namespace ZeroScript;

public sealed partial class ScriptEngine
{
    static void CheckQueries()
    {
        static void Require(bool valid, string rule)
        {
            if (!valid) throw new Exception("Query failed: " + rule);
        }

        int reads = 0;
        var fields = new ScriptInput<int[]>("order");
        Require(fields.TryAddArray("ids", 1, a => { reads++; return a; }, 3) &&
                fields.TryAddArray("unused", 2, a => throw new Exception()), "array registration");
        var vm = new ScriptEngine(fields);
        const string sum = "return order.ids.Sum();";
        int[] items = { 1, 2, 3 };
        Require(vm.Compile(sum) == ScriptStatus.Ready && vm.RequiredPermissions == 1 &&
                vm.StartWith(items) == ScriptStatus.PermissionDenied &&
                vm.StartWith(items, fuel: 2, permissions: 1) == ScriptStatus.FuelExhausted &&
                reads == 0, "permission and reader cost");
        Require(vm.StartWith(items, heapWords: 3, permissions: 1) == ScriptStatus.MemoryLimitExceeded &&
                vm.StartWith(items, fuel: 6, permissions: 1) == ScriptStatus.FuelExhausted &&
                vm.HeapWordsUsed == 0, "copy budget");
        Require(vm.StartWith(items, fuel: 8, permissions: 1) == ScriptStatus.Running &&
                vm.FuelRemaining == 1 && vm.HeapWordsUsed == 4 &&
                vm.Run() == ScriptStatus.FuelExhausted, "header and element cost");
        Require(vm.Compile("var a=order.ids; a[0]=4; return a.Sum();") == ScriptStatus.Ready &&
                vm.StartWith(items, permissions: 1) == ScriptStatus.Running, "array alias");
        items[1] = 99;
        Require(vm.Run() == ScriptStatus.Completed && vm.Value == 9 && items[0] == 1,
                "copy isolates both directions");
        const string mixed = """
            let n = order.ids.length;
            let total = order.ids.Where(x => x < 10).Sum();
            return text[0] + n + total;
            """;
        Require(vm.Compile(mixed) == ScriptStatus.Ready &&
                vm.StartWith(items, text: "A", permissions: 1, heapWords: 5) ==
                    ScriptStatus.MemoryLimitExceeded &&
                vm.StartWith(items, text: "A", permissions: 1, heapWords: 6) ==
                    ScriptStatus.Running &&
                vm.Run() == ScriptStatus.Completed && vm.HeapWordsUsed == 6 &&
                vm.Value == 'A' + 3 + 1 + 3, "shared text and array heap");
        var missing = new ScriptInput<int>("order");
        missing.TryAddArray("ids", 1, _ => null!);
        var invalid = new ScriptEngine(missing);
        Require(invalid.Compile(sum) == ScriptStatus.Ready &&
                invalid.StartWith(0, permissions: 1) == ScriptStatus.InvalidInput, "null array");

        const string query = """
            fn twice(x: int) -> int { return x * 2; }
            let a = order.ids;
            let floor = input;
            let s = a.Where(x => x > floor).Select((y) => twice(y)).Sum();
            var n = 0;
            n = order.ids.Count(x => x < floor);
            let b = a.Where(x => x > 0).Any();
            var result = s + n;
            if (b) { result = result + 1; }
            if (a.All(x => x >= floor)) { result = result + 2; }
            if (a.Any(x => x == floor)) { result = result + 4; }
            let m = a.Select(x => x * 2).Where(x => x < 0).Count();
            let t = a.Sum(x => x + 1);
            return result + m + t + a.length;
            """;
        Require(vm.Compile(query) == ScriptStatus.Ready, $"{vm.Status} at {vm.ErrorOffset}");
        var random = new Random(79);
        for (int i = 0; i < 300; i++)
        {
            int[] a = Enumerable.Range(0, i % 31).Select(_ => random.Next(-9, 10)).ToArray();
            int floor = random.Next(-9, 10);
            int expected = a.Where(x => x > floor).Select(x => x * 2).Sum() +
                           a.Count(x => x < floor) + (a.Any(x => x > 0) ? 1 : 0) +
                           (a.All(x => x >= floor) ? 2 : 0) + (a.Any(x => x == floor) ? 4 : 0) +
                           a.Select(x => x * 2).Count(x => x < 0) + a.Sum(x => x + 1) + a.Length;
            reads = 0;
            vm.StartWith(a, floor, permissions: 1, heapWords: a.Length + 1);
            Require(vm.Run() == ScriptStatus.Completed && vm.Value == expected && reads == 1,
                    "LINQ comparison " + i);
            int cost = 100000 - vm.FuelRemaining;
            vm.StartWith(a, floor, fuel: cost, permissions: 1);
            while (vm.Status == ScriptStatus.Running)
            {
                int before = vm.FuelRemaining;
                vm.Step(1);
                Require(vm.FuelRemaining == before - 1, "one unit");
            }
            Require(vm.Status == ScriptStatus.Completed && vm.Value == expected &&
                    vm.FuelRemaining == 0 && vm.HeapWordsUsed == a.Length + 1, "sliced " + i);
            vm.StartWith(a, floor, fuel: cost - 1, permissions: 1);
            Require(vm.Run() == ScriptStatus.FuelExhausted, "short fuel");
        }

        const string init = "var a=array(2); a[0]=1;";
        foreach (string rule in new[] {
            "return a.Where(x=>x).Sum();", "return a.Select(x=>true).Sum();",
            "return a.Count(x=>x);", "return a.Sum(x=>false);", "return a.All();",
            "return a.Where(x=>true);", "return a.ToArray();", "return a.Sum(a=>a);",
            "let b=a.Count(y=>true); return y;", "return a.Sum(x=>a.Sum());",
            "return a.Sum(x=>{return x;});", "return 1+a.Count();", "a[1]=a.Count(); return 0;"
        })
            Require(vm.Compile(init + rule) is ScriptStatus.TypeError or ScriptStatus.SyntaxError, rule);
        Require(vm.Compile(init + "return a.Sum();", maxInstructions: 16) ==
                ScriptStatus.CompileLimitExceeded &&
                vm.Compile(init + "return a.Sum(x => x);", maxTokens: 22) ==
                ScriptStatus.CompileLimitExceeded, "compile budgets");
        Require(vm.Compile(init + string.Concat(Enumerable.Range(0, 28).Select(i => $"let n{i}=0;")) +
                "let s=a.Sum(); return s;") == ScriptStatus.CompileLimitExceeded, "local slots");
        Require(vm.Compile(init + "while(a.Any(x=>x>0)){a[0]=0;} return a.Sum();") ==
                ScriptStatus.Ready && vm.Start() == ScriptStatus.Running &&
                vm.Run() == ScriptStatus.Completed && vm.Value == 0, "loop condition");
        Require(vm.Compile(init + "a[1]=2147483647; return a.Sum();") == ScriptStatus.Ready &&
                vm.Start() == ScriptStatus.Running && vm.Run() == ScriptStatus.Completed &&
                vm.Value == int.MinValue, "32-bit wrapping");
        vm.Expect(false, (Op.Constant, 0), (Op.Length, 0), (Op.Return, 0));
    }
}
