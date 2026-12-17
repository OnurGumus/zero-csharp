using System;

namespace ZeroScript;

public sealed partial class ScriptEngine
{
    // No bytecode loader in the public API. Test the verifier directly.
    void Expect(bool expected, params (Op Op, int Arg)[] instructions)
    {
        for (int i = 0; i < instructions.Length; i++)
            _code[i] = new Instruction { Op = instructions[i].Op, Arg = instructions[i].Arg };
        if (Verify(instructions.Length) != expected)
            throw new Exception($"Wrong verdict for {string.Join(", ", instructions)}");
    }

    static void CheckVerifier()
    {
        var vm = new ScriptEngine();
        var one = (Op.Constant, 1);
        var ret = (Op.Return, 0);
        var label = (Op.Label, 0);
        vm.Expect(true, one, ret);
        vm.Expect(false, one);
        vm.Expect(false, ret);
        vm.Expect(false, one, one, ret);
        vm.Expect(false, one, (Op.Add, 0), ret);
        vm.Expect(false, (Op.Input, 0), one, (Op.Read, 0), ret);
        vm.Expect(false, (Op.Load, 0), ret);
        vm.Expect(false, one, (Op.Store, 32), one, ret);
        vm.Expect(false, (Op.Jump, -1), one, ret);
        vm.Expect(false, (Op.Jump, 1), one, ret);
        vm.Expect(false, (Op.Jump, int.MaxValue), one, ret);
        vm.Expect(false, one, (Op.JumpFalse, 2), label, one, ret);
        vm.Expect(false, one, label, ret);
        vm.Expect(false, (Op.Call, 0), ret);
        vm.Expect(false, ((Op)255, 0), one, ret);
        vm.Expect(false, (Op.Boolean, 1), (Op.JumpFalse, 4), one,
                  (Op.Store, 0), label, (Op.Load, 0), ret);
        vm.Expect(true, one, (Op.Store, 0), label, (Op.Boolean, 0),
                  (Op.JumpFalse, 2), (Op.Load, 0), ret);
        vm._functionCount = 1;
        vm._functions[0] = new Function { Entry = 0, Arity = 1 };
        vm._main = 2;
        vm.Expect(true, (Op.Load, 0), ret, one, (Op.Call, 0), ret);
        vm.Expect(false, (Op.Load, 0), ret, (Op.Call, 0), ret);
        vm.Expect(false, (Op.Jump, 2), ret, label, one, ret);
        vm.Expect(false, (Op.Load, 0), ret, (Op.Load, 0), ret);
    }

    static void CheckFrameReuse()
    {
        const string fibonacci = """
            fn fib(n: int) -> int {
                if (n < 2) { return n; }
                let left = fib(n - 1);
                return left + fib(n - 2);
            }
            return fib(input);
            """;
        var vm = new ScriptEngine();
        if (vm.Compile(fibonacci) != ScriptStatus.Ready)
            throw new Exception("Could not compile Fibonacci");
        int a = 0, b = 1;
        for (int n = 0; n <= 15; n++)
        {
            vm.Start(n, callDepth: Math.Max(n, 1));
            if (vm.Run() != ScriptStatus.Completed || vm.Value != a)
                throw new Exception($"Fibonacci failed at {n}");
            (a, b) = (b, a + b);
        }

        const string arrays = """
            fn f(n: int) -> int {
                var a = array(1);
                a[0] = n;
                if (n == 0) { return 0; }
                let result = f(n - 1);
                return a[0] + result;
            }
            return f(input);
            """;
        if (vm.Compile(arrays) != ScriptStatus.Ready)
            throw new Exception("Could not compile local arrays");
        vm.Start(4, heapWords: 9);
        if (vm.Run() != ScriptStatus.MemoryLimitExceeded)
            throw new Exception("Recursive calls must share the heap limit");
        vm.Start(4, heapWords: 10);
        if (vm.Run() != ScriptStatus.Completed || vm.Value != 10 || vm.HeapWordsUsed != 10)
            throw new Exception("Caller array did not survive recursion");
    }

    // Compare a family of recursive programs against an iterative C#
    // calculation. Vary nesting, caller operands, base case and slice sizes.
    static async System.Threading.Tasks.Task Main()
    {
        CheckVerifier();
        CheckScopes();
        CheckHost();
        CheckQueries();
        await CheckMembers();
        await CheckAsync();
        CheckInputs();
        CheckInputSnapshots();
        CheckValues();
        CheckRandomStrings();
        CheckFrameReuse();
        var random = new Random(7319);
        var compact = new ScriptEngine(compact: true);
        if (compact.CompileExpression("input * 2") != ScriptStatus.Ready ||
            compact.Start(input: 21) != ScriptStatus.Running ||
            compact.Run() != ScriptStatus.Completed || compact.Value != 42 ||
            compact.CompileExpression("return 42;") != ScriptStatus.SyntaxError ||
            compact.CompileExpression("1+2", maxTokens: 2) != ScriptStatus.CompileLimitExceeded ||
            compact.Compile("var a=array(1); a[0]=1+(2+(3+(4+(5+(6+7))))); return 0;")
                != ScriptStatus.CompileLimitExceeded)
            throw new Exception("Compact expression checks failed");
        var vm = new ScriptEngine();
        for (int i = 0; i < 10000; i++)
        {
            int n = random.Next(0, 13), a = random.Next(1, 8);
            int b = random.Next(20), seed = random.Next(50);
            string code = $$"""
                fn sum(x: int, y: int) -> int { return x + y; }
                fn f(n: int) -> int {
                    if (n == 0) { return {{seed}}; }
                    let x = n * {{a}};
                    return sum(x, f(n - 1)) - {{b}};
                }
                return 1 + f(input);
                """;
            int expected = 1 + seed;
            for (int k = 1; k <= n; k++) expected += k * a - b;
            if (vm.Compile(code) != ScriptStatus.Ready)
                throw new Exception($"Case {i} failed to compile at {vm.ErrorOffset}");
            vm.Start(n, callDepth: n + 1);
            if (vm.Run() != ScriptStatus.Completed || vm.Value != expected)
                throw new Exception($"Case {i} expected {expected}, got {vm.Status} {vm.Value}");
            int cost = 100000 - vm.FuelRemaining;
            vm.Start(n, fuel: cost);
            while (vm.Step(random.Next(1, 19)) == ScriptStatus.Running) { }
            if (vm.Status != ScriptStatus.Completed || vm.Value != expected || vm.FuelRemaining != 0)
                throw new Exception($"Case {i} failed with exact fuel");
            vm.Start(n, fuel: cost - 1);
            if (vm.Run() != ScriptStatus.FuelExhausted)
                throw new Exception($"Case {i} exceeded fuel");
            vm.Start(n, callDepth: n);
            if (vm.Run() != ScriptStatus.CallDepthExceeded)
                throw new Exception($"Case {i} exceeded depth");
        }
        Console.WriteLine("PASS verifier, limits, member bindings, 300 LINQ comparisons, 1000 async runs, 1000 input snapshots, 3000 string rules, 1000 sliced calls and 10000 recursive programs");
    }
}
