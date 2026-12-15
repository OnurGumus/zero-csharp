using System;
using System.Threading.Tasks;
using ZeroScript;

static class Program
{
    static async Task<int> Main()
    {
        var host = new ScriptHost();
        if (!host.TryAddAsync("price", 1, 5,
              static (id, token) => Task.FromResult(id * 2))) return 1;
        var vm = new ScriptEngine(host);
        if (vm.Compile("return await price(input);") != ScriptStatus.Ready) return 2;
        if (vm.Start(21) != ScriptStatus.PermissionDenied) return 3;
        if (vm.Start(21, fuel: 7, permissions: 1) != ScriptStatus.Running) return 4;
        if (await vm.RunAsync(maxAsyncCalls: 1) != ScriptStatus.Completed ||
            vm.Value != 42 || vm.FuelRemaining != 0) return 5;
        Console.WriteLine("ZeroScript passed");
        return 0;
    }
}
