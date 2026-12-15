// Compile and run a rule in the compact workspace on small machines.
using ZeroScript;

namespace SmallScriptSample;

public static class Program
{
    static bool s_never;

    public static int Main()
    {
        var vm = new ScriptEngine(compact: true);
        if (vm.CompileExpression("input * 2") != ScriptStatus.Ready)
            return 1;
        vm.Start(input: s_never ? 0 : 21, fuel: 100, heapWords: 0, stackSlots: 2);
        if (vm.Run() != ScriptStatus.Completed || vm.Value != 42)
            return 2;
        Out.Line("PASS");
        return 0;
    }
}
