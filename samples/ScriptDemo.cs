// ./build.sh ScriptDemo && ./run.sh ScriptDemo
// With --eval, read one program from stdin. No arguments runs the checks.
using System;
using ZeroScript;

namespace ScriptSample;

public static class Program
{
    static int s_failures;

    static void Check(string name, bool ok)
    {
        if (ok) return;
        Console.WriteLine($"FAIL {name}");
        s_failures++;
    }

    static int Evaluate(ScriptEngine vm)
    {
        var source = new char[ScriptEngine.MaxSourceLength];
        int length = 0;
        int c;
        while ((c = Console.Read()) >= 0)
        {
            if (length == source.Length)
            {
                Console.WriteLine("CompileLimitExceeded");
                return 1;
            }
            source[length++] = (char)c;
        }
        if (vm.Compile(new ReadOnlySpan<char>(source, 0, length)) == ScriptStatus.Ready)
        {
            vm.Start();
            if (vm.Run() == ScriptStatus.Completed)
            {
                if (vm.HasTextValue) Console.WriteLine(vm.TextValue);
                else Console.WriteLine(vm.Value);
                return 0;
            }
        }
        // Enum.ToString() in zero mode prints the underlying integer.
        Console.WriteLine(vm.Status switch
        {
            ScriptStatus.InvalidBytecode => "InvalidBytecode",
            ScriptStatus.CallDepthExceeded => "CallDepthExceeded",
            ScriptStatus.SyntaxError => "SyntaxError",
            ScriptStatus.TypeError => "TypeError",
            ScriptStatus.CompileLimitExceeded => "CompileLimitExceeded",
            ScriptStatus.StackLimitExceeded => "StackLimitExceeded",
            ScriptStatus.MemoryLimitExceeded => "MemoryLimitExceeded",
            ScriptStatus.FuelExhausted => "FuelExhausted",
            ScriptStatus.IndexOutOfRange => "IndexOutOfRange",
            ScriptStatus.ArithmeticError => "ArithmeticError",
            _ => "InvalidLimits"
        });
        return 1;
    }

    public static int Main(string[] args)
    {
        var vm = new ScriptEngine();
        if (args.Length == 1 && args[0] == "--eval") return Evaluate(vm);

        const string sum = """
            var i = 0;
            var total = 0;
            while (i < input) {
                i = i + 1;
                total = total + i;
            }
            if (total > 10) { total = total * 2; }
            else { total = -1; }
            return total;
            """;
        Check("compile", vm.Compile(sum) == ScriptStatus.Ready);
        vm.Start(input: 5);
        Check("loop", vm.Run() == ScriptStatus.Completed && vm.Value == 30);
        vm.Start(input: 3);
        Check("reuse", vm.Run() == ScriptStatus.Completed && vm.Value == -1);
        vm.Compile("let b = !(2 + 3 * 4 != 14); if (b) { return 7; } return 0;");
        vm.Start();
        Check("precedence", vm.Run() == ScriptStatus.Completed && vm.Value == 7);
        Check("types", vm.Compile("return true + 1;") == ScriptStatus.TypeError);
        Check("failed compile invalidates", vm.Run() == ScriptStatus.TypeError);
        Check("immutable", vm.Compile("let a = 1; a = 2; return a;") == ScriptStatus.TypeError);
        Check("scope", vm.Compile("if (true) { let i = 7; } return i;") == ScriptStatus.SyntaxError);
        Check("unknown call", vm.Compile("return print(1);") == ScriptStatus.SyntaxError);
        Check("number", vm.Compile("return 2147483648;") == ScriptStatus.SyntaxError);
        Check("unclosed", vm.Compile("return (1 + 2;") == ScriptStatus.SyntaxError);
        Check("nesting", vm.Compile("return " + new string('(', 65) + "1;") ==
            ScriptStatus.CompileLimitExceeded);
        Check("source", vm.Compile(new string(' ', ScriptEngine.MaxSourceLength + 1)) ==
            ScriptStatus.CompileLimitExceeded);

        const string nested = "if(true){if(true){if(true){if(true){if(true){if(true){";
        Check("blocks", vm.Compile(nested + nested + nested) ==
            ScriptStatus.CompileLimitExceeded);
        const string adds = "1+1+1+1+1+1+1+1+1+1+1+1+1+1+1+1+";
        const string many = adds + adds + adds + adds;
        Check("code", vm.Compile("return " + many + many + many + many + "1;") ==
            ScriptStatus.CompileLimitExceeded);
        Check("no stale code", vm.Start() == ScriptStatus.CompileLimitExceeded);
        vm.Compile("while (true) {} return 1;");
        vm.Start(fuel: 7);
        Check("pause", vm.Step(3) == ScriptStatus.Running && vm.FuelRemaining == 4);
        Check("zero slice", vm.Step(0) == ScriptStatus.Running && vm.FuelRemaining == 4);
        Check("exhaust", vm.Step(int.MaxValue) == ScriptStatus.FuelExhausted &&
              vm.FuelRemaining == 0 && vm.Step(1) == ScriptStatus.FuelExhausted);
        vm.Compile("return 42;");
        vm.Start(fuel: 2);
        Check("last unit", vm.Run() == ScriptStatus.Completed && vm.Value == 42);
        Check("no fuel", vm.Start(fuel: 0) == ScriptStatus.FuelExhausted);
        Check("invalid", vm.Start(heapWords: -1) == ScriptStatus.InvalidLimits);
        vm.Compile("return 1 + (2 * 3);");
        vm.Start(stackSlots: 2);
        Check("operand stack", vm.Run() == ScriptStatus.StackLimitExceeded);
        vm.Start(stackSlots: 3);
        Check("exact stack", vm.Run() == ScriptStatus.Completed && vm.Value == 7);
        vm.Compile("return input / -1;");
        vm.Start(int.MinValue);
        Check("division overflow", vm.Run() == ScriptStatus.ArithmeticError);
        vm.Compile("return 1 % input;");
        vm.Start();
        Check("zero divisor", vm.Run() == ScriptStatus.ArithmeticError);

        vm.Compile("var a = array(3); if (input > 0) { a[2] = 9; } return a[2];");
        vm.Start(1, heapWords: 4);
        Check("array", vm.Run() == ScriptStatus.Completed && vm.Value == 9 &&
              vm.HeapWordsUsed == 4);
        vm.Start(heapWords: 4);
        Check("clear costs fuel", vm.Step(3) == ScriptStatus.Running &&
              vm.FuelRemaining == 99997 && vm.HeapWordsUsed == 4);
        Check("fresh array", vm.Run() == ScriptStatus.Completed && vm.Value == 0);
        vm.Compile("let a = array(3); return a[1];");
        vm.Start(fuel: 5);
        Check("pause during clear", vm.Step(4) == ScriptStatus.Running &&
              vm.Run() == ScriptStatus.FuelExhausted && vm.FuelRemaining == 0);
        vm.Start(heapWords: 3);
        Check("short heap", vm.Run() == ScriptStatus.MemoryLimitExceeded);
        vm.Compile("let a = array(input); return 0;");
        vm.Start(int.MaxValue);
        Check("huge", vm.Run() == ScriptStatus.MemoryLimitExceeded);
        vm.Start(-1);
        Check("negative", vm.Run() == ScriptStatus.MemoryLimitExceeded);
        vm.Compile("while (true) { let a = array(0); } return 1;");
        vm.Start(heapWords: 2);
        Check("cumulative", vm.Run() == ScriptStatus.MemoryLimitExceeded);
        const string scoped = """
            var i = 0;
            while (i < 100) {
                scope {
                    let data = scope {
                        let scratch = array(0);
                        var row = array(2);
                        row[1] = i + 1;
                        yield row;
                    };
                    i = data[1];
                }
            }
            return i;
            """;
        Check("compile scope", vm.Compile(scoped) == ScriptStatus.Ready);
        vm.Start(heapWords: 4);
        while (vm.Step(1) == ScriptStatus.Running) { }
        Check("scope", vm.Status == ScriptStatus.Completed && vm.Value == 100 &&
              vm.HeapWordsUsed == 0);
        vm.Compile("var a = array(2); a[input] = 5; return a[0];");
        vm.Start(2);
        Check("write bounds", vm.Run() == ScriptStatus.IndexOutOfRange);
        vm.Compile("return array(1)[-1];");
        vm.Start();
        Check("read bounds", vm.Run() == ScriptStatus.IndexOutOfRange);
        CheckFunctions(vm);
        CheckHost();
        CheckValues(vm);
        CheckInput();
        CheckQuery();
        Console.WriteLine(s_failures == 0 ? "PASS ZeroScript" : "FAIL ZeroScript");
        return s_failures;
    }

    sealed class Order
    {
        public int Total;
        public string Tier = "";
        public bool Paid;
        public int Reads;
    }

    static void CheckQuery()
    {
        const uint Read = 1, Price = 2;
        var fields = new ScriptInput<int[]>("order");
        Check("array field", fields.TryAddArray("ids", Read, static ids => ids));
        var host = new ScriptHost();
        var catalog = host.Bind("catalog", new Order { Total = 14 });
        Check("member", catalog.TryAdd("price", Price, 5,
            static (row, id) => row.Total * id));
        var vm = new ScriptEngine(fields, host);
        const string rule = """
            return order.ids.Where(id => id > 0)
                            .Select(id => catalog.price(id)).Sum();
            """;
        var ids = new int[] { 1, -1, 2 };
        Check("query", vm.Compile(rule) == ScriptStatus.Ready);
        Check("member permission", vm.StartWith(ids, permissions: Read)
              == ScriptStatus.PermissionDenied);
        vm.StartWith(ids, permissions: Read | Price, heapWords: 4);
        ids[0] = 0;
        while (vm.Step(1) == ScriptStatus.Running) { }
        Check("sliced query", vm.Status == ScriptStatus.Completed &&
              vm.Value == 42 && vm.HeapWordsUsed == 4);
    }

    static void CheckInput()
    {
        const uint Billing = 1, Loyalty = 2;
        var fields = new ScriptInput<Order>("order");
        Check("total field", fields.TryAddInt("total", Billing, static o =>
        {
            o.Reads++;
            return o.Total;
        }, cost: 3));
        Check("paid field", fields.TryAddBool("paid", Billing, static o => o.Paid));
        Check("tier field", fields.TryAddString("tier", Loyalty, static o => o.Tier));
        var vm = new ScriptEngine(fields);
        const string rule = """
            if (order.paid) {
                if (order.tier == "gold") { return order.total + order.total; }
            }
            return order.total;
            """;
        var row = new Order { Total = 21, Tier = "gold", Paid = true };
        const uint both = Billing | Loyalty;
        Check("field permissions", vm.Compile(rule) == ScriptStatus.Ready &&
              vm.RequiredPermissions == both);
        Check("denied before read", vm.StartWith(row, permissions: Billing) ==
              ScriptStatus.PermissionDenied && row.Reads == 0);
        Check("reader fuel", vm.StartWith(row, permissions: both, fuel: 2) ==
              ScriptStatus.FuelExhausted && row.Reads == 0);
        Check("snapshot", vm.StartWith(row, permissions: both) == ScriptStatus.Running &&
              row.Reads == 1 && vm.HeapWordsUsed == 5 && vm.FuelRemaining == 99990);
        row.Total = 7;
        row.Paid = false;
        row.Tier = "basic";
        while (vm.Step(1) == ScriptStatus.Running) { }
        Check("stable fields", vm.Status == ScriptStatus.Completed &&
              vm.Value == 42 && row.Reads == 1);
        Check("missing input", vm.Start(permissions: both) == ScriptStatus.InvalidInput);
        Check("fresh input", vm.StartWith(row, permissions: both) == ScriptStatus.Running &&
              vm.Run() == ScriptStatus.Completed && vm.Value == 7 && row.Reads == 2);
        Check("unexposed field", vm.Compile("return order.Reads;") == ScriptStatus.SyntaxError);
        Check("string field", vm.Compile("return text + order.tier;") == ScriptStatus.Ready &&
              vm.RequiredPermissions == Loyalty);
        vm.StartWith(row, permissions: Loyalty, text: "tier:");
        Check("separate strings", vm.Run() == ScriptStatus.Completed &&
              vm.TextValue is "tier:basic" && row.Reads == 2);
    }

    static void CheckValues(ScriptEngine vm)
    {
        const string rule = """
            let order = { tier: text, total: input, paid: input > 0 };
            if (order.paid) {
                if (order.tier == "gold") { return "vip:" + order.tier; }
                return order.total;
            }
            return "unpaid";
            """;
        Check("record", vm.Compile(rule) == ScriptStatus.Ready);
        vm.Start(42, text: "gold");
        while (vm.Step(1) == ScriptStatus.Running) { }
        Check("text result", vm.HasTextValue && vm.TextValue is "vip:gold");
        vm.Start(42, text: "basic");
        Check("integer field", vm.Run() == ScriptStatus.Completed &&
              !vm.HasTextValue && vm.Value == 42);
        vm.Start(0, text: "gold");
        Check("boolean field", vm.Run() == ScriptStatus.Completed && vm.TextValue is "unpaid");
        Check("unknown field", vm.Compile("let r={x:1}; return r.y;") == ScriptStatus.SyntaxError);
        Check("duplicate field", vm.Compile("let r={x:1,x:2}; return 0;") == ScriptStatus.SyntaxError);
        Check("field type", vm.Compile("let r={x:text}; return r.x+1;") == ScriptStatus.TypeError);
        Check("string length", vm.Compile("return (text + \"!\").length;") == ScriptStatus.Ready);
        vm.Start(text: "abc", heapWords: 10);
        Check("shared heap", vm.Run() == ScriptStatus.MemoryLimitExceeded);
        vm.Start(text: "abc", heapWords: 11);
        Check("exact string heap", vm.Run() == ScriptStatus.Completed &&
              vm.Value == 4 && vm.HeapWordsUsed == 11);
        vm.Compile("return text[1];");
        vm.Start(text: "ab");
        Check("string index", vm.Run() == ScriptStatus.Completed && vm.Value == 98);
        vm.Start(text: "a");
        Check("string bounds", vm.Run() == ScriptStatus.IndexOutOfRange);
        vm.Compile("return \"abc\";");
        vm.Start(fuel: 7);
        Check("partial result", vm.Run() == ScriptStatus.FuelExhausted && !vm.HasTextValue);
        vm.Start(fuel: 8);
        Check("return cost", vm.Run() == ScriptStatus.Completed &&
              vm.TextValue is "abc" && vm.FuelRemaining == 0);
        vm.Compile("return text + text;");
        vm.Start(text: new string('x', 129));
        Check("concat cap", vm.Run() == ScriptStatus.MemoryLimitExceeded);
    }

    static int s_calls;
    static int Price(int item, int count)
    {
        s_calls++;
        return item * count;
    }

    static void CheckHost()
    {
        const uint ReadPrice = 1, CheckStock = 2;
        var host = new ScriptHost();
        Check("register price", host.TryAdd("price", ReadPrice, 5, Price));
        Check("register stock", host.TryAddPredicate("inStock", CheckStock, 2,
              static item => item > 0));
        var vm = new ScriptEngine(host: host);
        const string rule = """
            fn total(item: int) -> int {
                if (inStock(item)) { return price(item, 3); }
                return 0;
            }
            return total(input);
            """;
        const uint both = ReadPrice | CheckStock;
        Check("host compile", vm.Compile(rule) == ScriptStatus.Ready &&
              vm.RequiredPermissions == both);
        Check("default deny", vm.Start(14) == ScriptStatus.PermissionDenied);
        Check("partial grant", vm.Start(14, permissions: CheckStock) ==
              ScriptStatus.PermissionDenied && s_calls == 0);
        vm.Start(14, permissions: both);
        Check("host result", vm.Run() == ScriptStatus.Completed &&
              vm.Value == 42 && s_calls == 1);
        Check("grant reset", vm.Start(14) == ScriptStatus.PermissionDenied);
        Check("host arity", vm.Compile("return price(1);") == ScriptStatus.TypeError);
        Check("host type", vm.Compile("return price(1, true);") == ScriptStatus.TypeError);
        Check("host predicate", vm.Compile("return inStock(1);") == ScriptStatus.TypeError);
        Check("host budget", vm.Compile("return price(14, 3);") == ScriptStatus.Ready);
        vm.Start(fuel: 6, permissions: ReadPrice);
        Check("unpaid", vm.Run() == ScriptStatus.FuelExhausted && s_calls == 1);
        vm.Start(fuel: 8, permissions: ReadPrice);
        Check("partial payment", vm.Step(6) == ScriptStatus.Running && s_calls == 1);
        Check("paid", vm.Step(1) == ScriptStatus.Running && s_calls == 2);
        Check("return", vm.Step(1) == ScriptStatus.Completed && vm.Value == 42 &&
              vm.FuelRemaining == 0 && s_calls == 2);
    }

    static void CheckFunctions(ScriptEngine vm)
    {
        const string factorial = """
            fn fact(n: int) -> int {
                let saved = n;
                if (n <= 1) { return 1; }
                let rest = fact(n - 1);
                return saved * rest;
            }
            return 1 + fact(input);
            """;
        Check("function", vm.Compile(factorial) == ScriptStatus.Ready);
        vm.Start(5, callDepth: 5);
        Check("recursive result", vm.Run() == ScriptStatus.Completed && vm.Value == 121);
        int remaining = vm.FuelRemaining;
        vm.Start(5, callDepth: 5);
        while (vm.Step(1) == ScriptStatus.Running) { }
        Check("resume in function", vm.Status == ScriptStatus.Completed &&
              vm.Value == 121 && vm.FuelRemaining == remaining);
        vm.Start(5, callDepth: 4);
        Check("depth", vm.Run() == ScriptStatus.CallDepthExceeded);
        vm.Start(1, callDepth: 0);
        Check("disabled calls", vm.Run() == ScriptStatus.CallDepthExceeded);
        Check("bad depth", vm.Start(callDepth: -1) == ScriptStatus.InvalidLimits);
        vm.Start(1);
        Check("fresh frames", vm.Run() == ScriptStatus.Completed && vm.Value == 2);
        vm.Compile("fn loop() -> int { return loop(); } return loop();");
        vm.Start(fuel: 3);
        Check("recursive fuel", vm.Run() == ScriptStatus.FuelExhausted);
        vm.Start();
        Check("recursive depth", vm.Run() == ScriptStatus.CallDepthExceeded);
        const string add = "fn add(x: int, y: int) -> int { return x + y; } ";
        vm.Compile(add + "fn twice(a: int) -> int { return add(a,a); } " +
                   "return add(twice(10), add(20, 2));");
        vm.Start();
        Check("nested arguments", vm.Run() == ScriptStatus.Completed && vm.Value == 42);
        vm.Start(stackSlots: 2);
        Check("shared operand budget", vm.Run() == ScriptStatus.StackLimitExceeded);
        Check("arity", vm.Compile(add + "return add(1);") == ScriptStatus.TypeError);
        Check("argument type", vm.Compile(add + "return add(0,true);") == ScriptStatus.TypeError);
        Check("duplicate", vm.Compile(add + add + "return 1;") == ScriptStatus.SyntaxError);
        Check("missing return", vm.Compile("fn f() -> int {} return 1;") == ScriptStatus.SyntaxError);
        Check("parameter scope", vm.Compile(add + "return x;") == ScriptStatus.SyntaxError);
        Check("unresolved", vm.Compile("return fact(1);") == ScriptStatus.SyntaxError);
        Check("tokens", vm.Compile("return 1;", maxTokens: 2) == ScriptStatus.CompileLimitExceeded);
        Check("code budget", vm.Compile("return 1;", maxInstructions: 1) ==
              ScriptStatus.CompileLimitExceeded);
        Check("exact budgets", vm.Compile("return 1;", 3, 2) == ScriptStatus.Ready);
        Check("invalid budget", vm.Compile("return 1;", -1) == ScriptStatus.InvalidLimits);
        Check("invalidated", vm.Start() == ScriptStatus.InvalidLimits);
    }
}
