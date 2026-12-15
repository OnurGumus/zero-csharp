using System;
using ZeroScript;

// One WASI invocation per rule. The browser supplies the rule on stdin.
// The CLI prefixes it with the text input and requests a structured result.
static class Program
{
    static int Main(string[] args)
    {
        int input = 0, fuel = 100000, textLength = 0;
        bool cli = args.Length != 0;
        if (cli && (args.Length != 4 || args[0] != "--cli" ||
            !int.TryParse(args[1], out input) || !int.TryParse(args[2], out fuel) ||
            !int.TryParse(args[3], out textLength) || fuel < 0 ||
            textLength < 0 || textLength > ScriptEngine.MaxStringLength + 1))
            return 2;

        var buffer = new char[ScriptEngine.MaxSourceLength + 1];
        for (int i = 0; i < textLength; i++)
        {
            int next = Console.Read();
            if (next < 0) return 2;
            buffer[i] = (char)next;
        }
        string text = new string(buffer, 0, textLength);
        int length = 0;
        while (length < buffer.Length)
        {
            int next = Console.Read();
            if (next < 0) break;
            buffer[length++] = (char)next;
        }

        var vm = new ScriptEngine();
        bool compiled = vm.Compile(new ReadOnlySpan<char>(buffer, 0, length)) == ScriptStatus.Ready;
        if (compiled && vm.Start(input, fuel, text: text) == ScriptStatus.Running)
            vm.Run();

        if (cli)
        {
            // Numeric header, then exactly the result text (including any newlines).
            // A negative error offset means compilation succeeded.
            Console.WriteLine((int)vm.Status);
            Console.WriteLine(compiled ? -1 : vm.ErrorOffset);
            Console.WriteLine(fuel - vm.FuelRemaining);
            Console.WriteLine(vm.HeapWordsUsed);
            Console.WriteLine(vm.Value);
            Console.WriteLine(vm.HasTextValue ? vm.TextValue.Length : -1);
            if (vm.HasTextValue) Console.Write(vm.TextValue);
            return 0;
        }
        if (vm.Status == ScriptStatus.Completed)
        {
            if (vm.HasTextValue) Console.WriteLine(vm.TextValue);
            else Console.WriteLine(vm.Value);
            return 0;
        }
        // Enum.ToString() in zero mode returns the underlying number.
        Console.WriteLine(vm.Status switch
        {
            ScriptStatus.SyntaxError => "SyntaxError",
            ScriptStatus.TypeError => "TypeError",
            ScriptStatus.CompileLimitExceeded => "CompileLimitExceeded",
            ScriptStatus.StackLimitExceeded => "StackLimitExceeded",
            ScriptStatus.MemoryLimitExceeded => "MemoryLimitExceeded",
            ScriptStatus.FuelExhausted => "FuelExhausted",
            ScriptStatus.IndexOutOfRange => "IndexOutOfRange",
            ScriptStatus.ArithmeticError => "ArithmeticError",
            ScriptStatus.CallDepthExceeded => "CallDepthExceeded",
            ScriptStatus.InvalidBytecode => "InvalidBytecode",
            _ => "InvalidLimits"
        });
        return 1;
    }
}
