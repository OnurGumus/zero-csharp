using ZeroScript;

// docs:discount
var vm = new ScriptEngine();
const string rule = """
    if (text == "gold") { return input - input / 5; }
    return input;
    """;
if (vm.Compile(rule) != ScriptStatus.Ready ||
    vm.Start(input: 2500, text: "gold", fuel: 100) != ScriptStatus.Running ||
    vm.Run() != ScriptStatus.Completed)
    throw new InvalidOperationException(vm.Status.ToString());

Console.WriteLine(vm.Value); // 2000
// docs:end
if (vm.Value != 2000 || vm.Start(input: 2500) != ScriptStatus.Running ||
    vm.Run() != ScriptStatus.Completed || vm.Value != 2500)
    throw new Exception("Unexpected price");

int calls = 0;
var host = new ScriptHost();
if (!host.TryAddAsync("twice", 1, 5, async (x, token) =>
    {
        calls++;
        await Task.Yield();
        token.ThrowIfCancellationRequested();
        return 2 * x;
    }))
    throw new Exception("Registration failed");
vm = new ScriptEngine(host);
if (vm.Compile("return await twice(input);") != ScriptStatus.Ready ||
    vm.RequiredPermissions != 1 || vm.Start(21) != ScriptStatus.PermissionDenied ||
    vm.Start(21, fuel: 5, permissions: 1) != ScriptStatus.Running ||
    await vm.RunAsync() != ScriptStatus.FuelExhausted || calls != 0 ||
    vm.Start(21, fuel: 7, permissions: 1) != ScriptStatus.Running ||
    vm.Step(6) != ScriptStatus.AwaitingHost || calls != 0 ||
    await vm.RunAsync() != ScriptStatus.Completed || vm.Value != 42 ||
    calls != 1 || vm.FuelRemaining != 0)
    throw new Exception("Unexpected async result");
