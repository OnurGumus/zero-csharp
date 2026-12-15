// Compile once per engine. Time the public host call including input and result.
using System.Diagnostics;
using System.Runtime.InteropServices;
using Jint;
using Jint.Native;
using MoonSharp.Interpreter;
using ZeroScript;

Console.WriteLine($"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.ProcessArchitecture}");
Compare("tier", "if (input >= 20) { return input * 2; } return input;",
    "if input >= 20 then return input * 2 end return input",
    x => x >= 20 ? x * 2 : x);
Compare("sum", """
    var i = 0;
    var total = 0;
    while (i < input) { i = i + 1; total = total + i; }
    return total;
    """, """
    local i = 0
    local total = 0
    while i < input do i = i + 1 total = total + i end
    return total
    """, x => x * (x + 1) / 2);

static void Compare(string name, string code, string luaCode, Func<int, int> expected)
{
    var vm = new ScriptEngine();
    if (vm.Compile(code) != ScriptStatus.Ready) throw new Exception(vm.Status.ToString());
    using var js = new Engine();
    var jsRule = js.Evaluate($"(function(input) {{ {code} }})");
    var jsArgs = new JsValue[1];
    var lua = new Script(CoreModules.None);
    var luaRule = lua.DoString($"return function(input) {luaCode} end");
    var luaArgs = new DynValue[1];

    Console.WriteLine(name);
    Measure("ZeroScript", x =>
    {
        if (vm.Start(x) != ScriptStatus.Running || vm.Run() != ScriptStatus.Completed)
            throw new Exception(vm.Status.ToString());
        return vm.Value;
    }, expected);
    Measure("Jint", x =>
    {
        jsArgs[0] = x;
        return (int)js.Call(jsRule, jsArgs).AsNumber();
    }, expected);
    Measure("MoonSharp", x =>
    {
        luaArgs[0] = DynValue.NewNumber(x);
        return (int)lua.Call(luaRule, luaArgs).Number;
    }, expected);
}

static void Measure(string engine, Func<int, int> run, Func<int, int> expected)
{
    const int count = 32768, rounds = 7;
    long checksum = 0;
    for (int i = 0; i < count; i++)
    {
        int input = i % 32;
        int value = run(input);
        if (value != expected(input)) throw new Exception($"{engine} failed on {input}");
        checksum += value;
    }
    var times = new double[rounds];
    var allocations = new double[rounds];
    for (int round = 0; round < rounds; round++)
    {
        long total = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++) total += run(i % 32);
        times[round] = Stopwatch.GetElapsedTime(started).TotalNanoseconds / count;
        allocations[round] = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)count;
        if (total != checksum) throw new Exception($"{engine} checksum mismatch");
    }
    Array.Sort(times);
    Array.Sort(allocations);
    Console.WriteLine($"{engine,-12} {times[rounds/2],8:F0} ns/run {allocations[rounds/2],8:F0} B/run");
}
