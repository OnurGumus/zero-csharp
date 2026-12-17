using System;

namespace ZeroScript;

public sealed partial class ScriptEngine
{
    static void CheckScopes()
    {
        var vm = new ScriptEngine();
        static void Require(bool ok, string reason)
        {
            if (!ok) throw new Exception(reason);
        }

        void CompileRule(string rule)
        {
            if (vm.Compile(rule) != ScriptStatus.Ready)
                throw new Exception($"{vm.Status} at {vm.ErrorOffset}: {rule}");
        }

        CompileRule("""
            var i = 0;
            var total = 0;
            while (i < 1000) {
                scope {
                    var a = array(10);
                    total = total + a[1];
                    a[1] = 777;
                    i = i + 1;
                }
            }
            return i + total;
            """);
        vm.Start(heapWords: 11);
        Require(vm.Run() == ScriptStatus.Completed && vm.Value == 1000 &&
                vm.HeapWordsUsed == 0, "scratch rows must be cleared on reuse");
        vm.Start(heapWords: 10);
        Require(vm.Run() == ScriptStatus.MemoryLimitExceeded, "peak still counts");

        CompileRule("let a = scope { let t = array(0); yield array(input); }; return a.length;");
        // Eleven instructions including the move's header, then one clear
        // and one copy per element. No extra space for a second copy.
        foreach (int length in new[] { 0, 1, 2, 31, MaxHeapWords - 2 })
        {
            vm.Start(length, fuel: 11 + 2 * length, heapWords: length + 2);
            while (vm.Step(1) == ScriptStatus.Running) { }
            Require(vm.Status == ScriptStatus.Completed && vm.Value == length &&
                    vm.FuelRemaining == 0 && vm.HeapWordsUsed == length + 1,
                    "exact copy cost " + length);
        }
        vm.Start(8);
        Require(vm.Step(17) == ScriptStatus.Running && vm._position == 3,
                "pause during move");
        vm.Start(0, heapWords: 2);
        Require(vm.Run() == ScriptStatus.Completed && vm.Value == 0 &&
                vm.HeapWordsUsed == 1, "restart abandons partial move");

        // The first payload word overwrites the source header. A later
        // allocation fills the reclaimed suffix while the result is live.
        CompileRule("""
            var before = array(1);
            let data = scope {
                let tmp = array(0);
                var a = array(4);
                a[0] = 41;
                a[3] = 1;
                let alias = a;
                before[0] = 2;
                yield alias;
            };
            let tail = array(0);
            return before[0] + data[0] + data[3];
            """);
        vm.Start(heapWords: 8);
        Require(vm.Run() == ScriptStatus.Completed && vm.Value == 44 &&
                vm.HeapWordsUsed == 8, "overlapping array move");
        int cost = 100000 - vm.FuelRemaining;
        for (int stop = 1; stop < cost; stop++)
        {
            vm.Start(heapWords: 8, fuel: cost);
            Require(vm.Step(stop) == ScriptStatus.Running &&
                    vm.Run() == ScriptStatus.Completed && vm.FuelRemaining == 0 &&
                    vm.Value == 44, "resume at " + stop);
            vm.Start(heapWords: 8, fuel: stop);
            Require(vm.Run() == ScriptStatus.FuelExhausted, "short fuel " + stop);
        }

        CompileRule("""
            var a = array(1);
            var b = scope { let tmp = array(2); yield a; };
            b[0] = 42;
            return a[0];
            """);
        vm.Start(heapWords: 5);
        Require(vm.Run() == ScriptStatus.Completed && vm.Value == 42 &&
                vm.HeapWordsUsed == 2, "older array retains identity");

        CompileRule("""
            var label = text;
            label = scope {
                let x = array(0);
                let s = scope {
                    let rec = { name: text + "!" };
                    yield rec.name;
                };
                yield s;
            };
            return label;
            """);
        vm.Start(text: "a😀", heapWords: 12);
        while (vm.Step(1) == ScriptStatus.Running) { }
        Require(vm.Status == ScriptStatus.Completed && vm.TextValue.SequenceEqual("a😀!") &&
                vm.HeapWordsUsed == 9, "nested string promotion");

        // Sixteen checkpoints plus sixteen results fill all 32 local slots.
        string nested = "let a0 = scope { yield array(1); };";
        for (int i = 1; i < 16; i++)
            nested = $"let a{i} = scope {{ {nested} yield a{i - 1}; }};";
        CompileRule(nested + " return a15.length;");
        vm.Start(heapWords: 2);
        Require(vm.Run() == ScriptStatus.Completed && vm.Value == 1 &&
                vm.HeapWordsUsed == 2, "yield through sixteen scopes");
        Require(vm.Compile("scope { " + nested + " } return 0;") ==
                ScriptStatus.CompileLimitExceeded, "seventeenth block");

        CompileRule("""
            fn f(n: int) -> int {
                let sum = scope {
                    var a = array(1);
                    a[0] = n;
                    if (n > 0) { a[0] = a[0] + f(n - 1); }
                    yield a.Sum();
                };
                return sum;
            }
            let ok = scope { let tmp = "x"; yield f(4) == 10; };
            if (ok) { return 42; }
            return 0;
            """);
        vm.Start(heapWords: 12);
        Require(vm.Run() == ScriptStatus.Completed && vm.Value == 42 &&
                vm.HeapWordsUsed == 0, "per-frame checkpoints and scalar results");

        foreach (string rule in new[] {
            "var a = array(1); scope { a = array(2); } return 0;",
            "var s = text; scope { if (true) { s = text; } } return s;",
            "var s = text; scope { s = scope { yield text; }; } return s;",
            "var i = 0; i = scope { yield text; }; return i;"
        })
            Require(vm.Compile(rule) == ScriptStatus.TypeError, rule);
        foreach (string rule in new[] {
            "yield 1; return 0;", "scope { yield 1; } return 0;",
            "let a = scope { }; return a;", "scope { return 1; } return 0;",
            "scope { let a = 1; } return a;", "let scope = 1; return 0;",
            "let a = scope { yield a; }; return a;",
            "let a = scope { yield 1; yield 2; }; return a;",
            "let a = scope { if (true) { yield 2; } }; return a;"
        })
            Require(vm.Compile(rule) == ScriptStatus.SyntaxError, rule);

        vm = new ScriptEngine(compact: true);
        CompileRule("scope { scope { scope { scope {} } } } return 42;");
        vm.Start(heapWords: 0);
        Require(vm.Run() == ScriptStatus.Completed && vm.Value == 42, "four compact scopes");
        CompileRule("let a = scope { let b = array(1); yield b; }; return a.length;");
        vm.Start(heapWords: 2);
        Require(vm.Run() == ScriptStatus.Completed && vm.Value == 1 &&
                vm.HeapWordsUsed == 2, "already at checkpoint");
        Require(vm.Compile("scope { scope { scope { scope { scope {} } } } } return 0;")
                == ScriptStatus.CompileLimitExceeded, "compact depth limit");

        vm = new ScriptEngine();
        var enter = (Op.Scope, 0);
        var leave = (Op.Rewind, 0);
        var one = (Op.Constant, 1);
        var ret = (Op.Return, 0);
        var array = (Op.Array, 0);
        vm.Expect(true, enter, one, leave, ret);
        vm.Expect(false, enter, one, ret);
        vm.Expect(false, enter, one, (Op.Promote, 0), ret);
        vm.Expect(false, enter, one, array, leave, (Op.Length, 0), ret);
        vm.Expect(false, enter, one, (Op.Store, 0), leave, one, ret);
        vm.Expect(false, enter, (Op.Scope, 1), leave, (Op.Rewind, 1), one, ret);
        vm.Expect(false, enter, one, array, (Op.Store, 1), leave,
                  (Op.Load, 1), (Op.Length, 0), ret);
        vm.Expect(false, one, array, (Op.Store, 0), (Op.Scope, 1), one, array,
                  (Op.Store, 0), (Op.Rewind, 1), one, ret);
        vm.Expect(false, (Op.Jump, 2), enter, (Op.Label, 1), leave, one, ret);
        vm.Expect(false, enter, (Op.Jump, 3), leave, (Op.Label, 0), one, ret);
    }
}
