using System;

namespace ZeroScript;

public sealed partial class ScriptEngine
{
    // Generate records and compare ordinal equality, concatenation and
    // selected fields with C#. Run each case again on exact and short budgets.
    static void CheckRandomStrings()
    {
        var rng = new Random(65139);
        string Word()
        {
            const string alphabet = "Aa!{}åß中0";
            var chars = new char[rng.Next(33)];
            for (int i = 0; i < chars.Length; i++)
                chars[i] = alphabet[rng.Next(alphabet.Length)];
            return new string(chars);
        }

        var vm = new ScriptEngine();
        for (int n = 0; n < 3000; n++)
        {
            string prefix = Word(), input = Word();
            string target = n % 3 == 0 ? prefix + input : n % 3 == 1 ? prefix + Word() : Word();
            bool equal = n % 2 == 0;
            string op = equal ? "==" : "!=";
            string rule = $$"""
                let item = { name: "{{prefix}}" + text, active: input == 1 };
                if (item.active) {
                    if (item.name {{op}} "{{target}}") { return item.name + "!"; }
                }
                return text;
                """;
            int active = n % 5 == 0 ? 0 : 1;
            string name = prefix + input;
            string expected = active == 1 && (name == target) == equal ? name + "!" : input;
            if (vm.Compile(rule) != ScriptStatus.Ready ||
                vm.Start(active, text: input) != ScriptStatus.Running ||
                vm.Run() != ScriptStatus.Completed || !vm.HasTextValue ||
                !vm.TextValue.SequenceEqual(expected))
                throw new Exception($"String case {n} returned {vm.Status} {vm.TextValue}");

            int cost = 100000 - vm.FuelRemaining, words = vm.HeapWordsUsed;
            vm.Start(active, text: input, heapWords: words, fuel: cost);
            while (vm.Status == ScriptStatus.Running)
            {
                int slice = rng.Next(1, 12), before = vm.FuelRemaining;
                vm.Step(slice);
                if (before - vm.FuelRemaining != Math.Min(before, slice))
                    throw new Exception($"Wrong slice charge in string case {n}");
            }
            if (vm.Status != ScriptStatus.Completed || !vm.HasTextValue ||
                !vm.TextValue.SequenceEqual(expected) || vm.FuelRemaining != 0)
                throw new Exception($"String case {n} failed with exact budgets");
            vm.Start(active, text: input, fuel: cost - 1);
            if (vm.Run() != ScriptStatus.FuelExhausted || vm.HasTextValue)
                throw new Exception($"String case {n} exceeded fuel");
            vm.Start(active, text: input, heapWords: words - 1);
            if (vm.Run() != ScriptStatus.MemoryLimitExceeded || vm.HasTextValue)
                throw new Exception($"String case {n} exceeded heap");
        }
    }

    static void CheckValues()
    {
        static void Require(bool ok, string why)
        {
            if (!ok) throw new Exception(why);
        }

        var vm = new ScriptEngine();
        void CompileRule(string source)
        {
            Require(vm.Compile(source) == ScriptStatus.Ready,
                    $"{vm.Status} at {vm.ErrorOffset} in {source}");
        }

        // Literal offsets and lengths must refer to this compilation. No
        // other opcode may turn an integer or array address into a string.
        var lit = (Op.Literal, 1);
        var num = (Op.Constant, 1);
        var ret = (Op.ReturnText, 0);
        CompileRule("return \"a\";");
        vm.Expect(true, lit, ret);
        vm.Expect(false, (Op.Literal, -65536), ret);
        vm.Expect(false, (Op.Literal, 65537), ret);
        vm.Expect(false, (Op.Literal, 2), ret);
        vm.Expect(false, num, ret);
        vm.Expect(false, num, (Op.Array, 0), ret);
        vm.Expect(false, lit, num, (Op.Concat, 0), ret);
        vm.Expect(false, lit, num, num, (Op.Write, 0), num, (Op.Return, 0));
        vm.Expect(false, lit, lit, (Op.Equal, 0), (Op.Store, 0), num, (Op.Return, 0));
        vm.Expect(false, lit, (Op.Return, 0));
        CompileRule("fn f() -> int { return 1; } return \"a\";");
        vm.Expect(false, lit, ret, lit, ret);

        string[] invalid = {
            "let x = {}; return 1;", "let x = { a: 1, }; return 1;",
            "let x = { a: 1 }; return a;", "let r={x:1}; return r;",
            "let r={x:1}; r.x=2; return 0;", "let r={x:1}; let r=0; return 0;",
            "let r={x:1, y:r.x}; return 0;", "var r={x:1}; return 0;",
            "let x={a:array(2)}; return 0;", "return text == 1;",
            "let a = text; return a + 1;", "return text[false];",
            "var x=text; x[0]=2; return 0;", "return text.foo;",
            "return \"unterminated;", "return \"\\q\";", "return \"a\nb\";",
            "fn f() -> int {return text;} return 1;",
            "fn f(n:int) -> int {return n;} return f(text);"
        };
        foreach (string source in invalid)
        {
            Require(vm.Compile(source) is ScriptStatus.SyntaxError or ScriptStatus.TypeError,
                    $"Unexpected verdict {vm.Status} for {source}");
            Require(vm.Start() is ScriptStatus.SyntaxError or ScriptStatus.TypeError &&
                    !vm.HasTextValue && !vm._compiled,
                    "Failed compilation kept a program");
        }
        Require(vm.CompileExpression("text.length") == ScriptStatus.SyntaxError,
                "Formula allowed a text input");

        CompileRule("""return "quote:\" slash:\\ tab:\t line:\n\r";""");
        vm.Start();
        Require(vm.Run() == ScriptStatus.Completed &&
                vm.TextValue is "quote:\" slash:\\ tab:\t line:\n\r", "Escapes");
        char[] sourceBuffer = "return \"kept\";".ToCharArray();
        Require(vm.Compile(sourceBuffer) == ScriptStatus.Ready, "Compile span");
        Array.Fill(sourceBuffer, 'x');
        vm.Start();
        Require(vm.Run() == ScriptStatus.Completed && vm.TextValue is "kept", "Source snapshot");

        string max = new string('x', MaxStringLength);
        CompileRule($"return \"{max}\";");
        vm.Start(heapWords: MaxStringLength + 1);
        Require(vm.Run() == ScriptStatus.Completed && vm.TextValue.SequenceEqual(max), "Max literal");
        Require(vm.Compile($"return \"{max}x\";") == ScriptStatus.CompileLimitExceeded, "Long literal");
        string full = $"let a=\"{max}\";let b=\"{max}\";let c=\"{max}\";let d=\"{max}\";";
        CompileRule(full + "return 1;");
        Require(vm.Compile(full + "return \"x\";") == ScriptStatus.CompileLimitExceeded, "Literal pool");

        CompileRule("return text;");
        Require(vm.Start(text: max + "x") == ScriptStatus.MemoryLimitExceeded, "Long input");
        Require(vm.Start(text: max, fuel: 256) == ScriptStatus.FuelExhausted &&
                vm.HeapWordsUsed == 0 && vm.FuelRemaining == 0, "Input charge");
        Require(vm.Start(text: max, fuel: 515) == ScriptStatus.Running &&
                vm.Run() == ScriptStatus.Completed && vm.TextValue.SequenceEqual(max) &&
                vm.FuelRemaining == 0, "Exact input charge");
        vm.Start(text: "", heapWords: 1);
        Require(!vm.HasTextValue && vm.Run() == ScriptStatus.Completed &&
                vm.HasTextValue && vm.TextValue.IsEmpty, "Empty result");
        CompileRule("return text.length + text[1];");
        vm.Start(text: "😀", heapWords: 3);
        Require(vm.Run() == ScriptStatus.Completed && vm.Value == 2 + "😀"[1], "UTF-16 indexing");
        CompileRule("return text[-1];");
        vm.Start(text: "a");
        Require(vm.Run() == ScriptStatus.IndexOutOfRange, "Negative index");

        CompileRule("return \"a\"+\"b\";");
        for (int i = 1; i <= 9; i++)
        {
            vm.Start(fuel: 10, heapWords: 7);
            Require(vm.Step(i) == ScriptStatus.Running && !vm.HasTextValue, "Early result");
            vm.Start(fuel: 9, heapWords: 7);
            Require(vm.Run() == ScriptStatus.FuelExhausted && !vm.HasTextValue, "Short fuel");
            vm.Start(fuel: 10, heapWords: 7);
            Require(vm.Run() == ScriptStatus.Completed && vm.TextValue is "ab" &&
                    vm.FuelRemaining == 0, "Restart after partial copy");
        }
        vm.Start(stackSlots: 1);
        Require(vm.Run() == ScriptStatus.StackLimitExceeded, "String stack");
        CompileRule("var s=\"\"; while(true){s=s+\"x\";} return s;");
        vm.Start(heapWords: 20);
        Require(vm.Run() == ScriptStatus.MemoryLimitExceeded, "Cumulative string budget");

        const string record = """
            fn score(n: int) -> int {
                let row = { id: n, vip: text == "gold", label: text + "!" };
                if (n == 0) { return row.label.length; }
                let tail = score(n - 1);
                if (row.vip) { return row.id + tail; }
                return tail;
            }
            var counts = array(1);
            counts[0] = score(input);
            return counts[0];
            """;
        CompileRule(record);
        vm.Start(4, text: "gold", heapWords: 71);
        while (vm.Step(1) == ScriptStatus.Running) { }
        Require(vm.Status == ScriptStatus.MemoryLimitExceeded, "Mixed heap");
        vm.Start(4, text: "gold", heapWords: 72);
        while (vm.Step(1) == ScriptStatus.Running) { }
        Require(vm.Status == ScriptStatus.Completed && vm.Value == 15 &&
                vm.HeapWordsUsed == 72, "Recursive fields and array storage");

        var small = new ScriptEngine(compact: true);
        Require(small.Compile("let r={a:text,b:1,c:true}; return r.a;") == ScriptStatus.Ready &&
                small.Start(text: "123456789012345") == ScriptStatus.Running &&
                small.Run() == ScriptStatus.Completed && small.TextValue.Length == 15 &&
                small.Compile("let r={a:1,b:2,c:3,d:4}; return 1;") == ScriptStatus.CompileLimitExceeded &&
                small.Compile("let r={a:1,b:2,c:3}; let x=1; return 1;") == ScriptStatus.CompileLimitExceeded,
                "Compact buffers");

        var host = new ScriptHost();
        Require(host.TryAdd("price", 1, 3, n => n * 2), "Register");
        var bound = new ScriptEngine(host);
        Require(bound.Compile("let r={name:text, id:input}; return price(r.name);") == ScriptStatus.TypeError &&
                bound.Compile("let r={name:text, id:input}; return price(r.id);") == ScriptStatus.Ready &&
                bound.Start(21, text: "abc") == ScriptStatus.PermissionDenied &&
                bound.HeapWordsUsed == 0 && bound.Start(21, text: "abc", permissions: 1) == ScriptStatus.Running &&
                bound.Run() == ScriptStatus.Completed && bound.Value == 42, "Typed host boundary");
    }
}
