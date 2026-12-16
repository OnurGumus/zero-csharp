---
title: Run rules with ZeroScript
index: 8
---

# Run rules with ZeroScript

An order costs 2,500 cents. Gold customers get a fifth off. Change the
tier below to `"silver"` and run the rule again. The result changes from
2,000 to 2,500. Your browser runs the ZeroScript compiler and interpreter
locally in WebAssembly.

<div class="wasm-runner not-prose" data-wasm-runner="../../wasm/" data-exercise="ZeroScriptRunner" data-stdin="let tier = &quot;gold&quot;;&#10;let cents = 2500;&#10;if (tier == &quot;gold&quot;) { return cents - cents / 5; }&#10;return cents;">Use the CLI below if JavaScript is unavailable.</div>

Try `while (true) {} return 0;` to see the interpreter stop at
`FuelExhausted`. This playground gives the rule 100,000 fuel units,
no host functions, an `input` of zero and empty `text`.

## Use a rule in a .NET application

For a command line tool, see [Run ZeroScript on its own](../../zeroscript/index.html).
In an ordinary .NET 8, 10 or 11 project, install the standalone library
from NuGet. Choose one of the two script packages per application.
The [Zero C# SDK package](#call-a-function-from-a-rule) is for projects
that also target zero03.

```sh
dotnet add package ZeroScript --version 0.1.0-preview.9
```

Import `System` and `ZeroScript`. Compile once, then supply the order
amount and tier as data on each start. The example assumes nonnegative
prices in cents and rounds the discount down to a whole cent.

<!-- sample: dotnet/Script.Consumer/Program.cs discount -->
```csharp no-check reason="Compiled and run against the NuGet package on .NET 8, 10 and 11"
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
```

## Try a rule in the sandbox

Install the [standalone CLI](../../zeroscript/index.html) and pipe a rule
to it. This prints `42`.

```sh
echo 'let count = 3; return count * 14;' | zeroscript run - --sandbox
```

The CLI ships the same SDK-built WebAssembly module as the playground.
The browser runs it locally. The CLI runs it in a separate Wasmtime
process with [additional limits](../../zeroscript/index.html#run-in-the-sandbox).
Both modes expose only `input` and `text` to the rule.

## Call a function from a rule

For an embedded rule, install [ZeroCSharp.Script](https://www.nuget.org/packages/ZeroCSharp.Script)
from NuGet in a zero03 or .NET 11 project. In zero mode, use the same
version as `ZeroCSharp.Sdk`. Both targets ship in one package starting
with 0.25.0.

```xml
<ItemGroup>
  <PackageReference Include="ZeroCSharp.Script" Version="0.25.0" />
</ItemGroup>
```

Import `System`, `System.Threading`, `System.Threading.Tasks` and `ZeroScript`.
Here a short delay stands in for a catalog lookup. The rule only sees
`price` and the integer `input`. Pass 21 to the example and await the result
to get 42. The example reserves −1 for failure. In an application, keep the
returned `ScriptStatus` to distinguish a missing permission from a timeout.

<!-- sample: samples/ScriptAsync.cs quote -->
```csharp no-check reason="Run by the ScriptAsync sample on native targets and .NET"
static async Task<int> Quote(int item)
{
    static async Task<int> Lookup(int id, CancellationToken token)
    {
        await Task.Delay(10, token);
        return id * 2;
    }

    const uint readPrices = 1;
    var host = new ScriptHost();
    if (!host.TryAddAsync("price", readPrices, 5, Lookup)) return -1;
    var vm = new ScriptEngine(host);
    if (vm.Compile("return await price(input);") != ScriptStatus.Ready)
        return -1;
    if (vm.Start(input: item, fuel: 7, permissions: readPrices)
        != ScriptStatus.Running) return -1;

    var status = await vm.RunAsync(timeoutMilliseconds: 1000,
                                   maxAsyncCalls: 1);
    return status == ScriptStatus.Completed ? vm.Value : -1;
}
```

<div class="fs-alt"></div>

<!-- sample: dotnet/ZeroCSharp.Script/Price.fsx quote -->
```fsharp no-check reason="Run with dotnet fsi against the .NET 11 library"
let quote (item: int) = task {
    let lookup = Func<int, CancellationToken, Task<int>>(fun id token -> task {
        do! Task.Delay(10, token)
        return id * 2
    })

    let readPrices = 1u
    let host = ScriptHost()
    if not (host.TryAddAsync("price", readPrices, 5, lookup)) then return -1
    else
        let vm = ScriptEngine(host)
        let rule = "return await price(input);"
        if vm.Compile(rule.AsSpan()) <> ScriptStatus.Ready then return -1
        elif vm.Start(input = item, fuel = 7, permissions = readPrices)
             <> ScriptStatus.Running then return -1
        else
            let! status = vm.RunAsync(timeoutMilliseconds = 1000,
                                      maxAsyncCalls = 1)
            return if status = ScriptStatus.Completed then vm.Value else -1
}
```

The host assigns a permission bit and a cost of five units to `price`.
Attaching the host to the engine freezes its function table. Each `Start`
needs a fresh permission grant. Omitting it here returns `PermissionDenied`
before the lookup runs. The verifier includes calls in untaken branches
and unused functions in `RequiredPermissions`. Check that mask against your
own policy before deciding which bits to grant.

## Query data and call a named method

With a source build newer than preview.9, use `ScriptInput<T>.TryAddArray`
to expose an integer array. `StartWith` copies it into the script heap
once, charging one fuel unit per word including the length header, plus
the reader's cost. A script can query the copy in one pass.

```text
return order.ids.Where(id => id > 0).Sum(id => await api.price(id));
```

Use `host.Bind("api", client)` to bind an application-owned client and
`TryAddAsync` on that binding to register `price`. The rule can only call
the registered operations. See the [HttpClient example](https://github.com/OnurGumus/zero-csharp/blob/master/libs/Script/README.md#bind-a-typed-host-object)
and the [array query reference](../../zeroscript/language.html#query-integer-arrays).

## Choose the limits

The earlier `price(input)` example spends one unit loading `input`, five on the lookup and one
returning the result. With six units the lookup can still run, but the
return fails with `FuelExhausted`. A failed rule cannot undo a host action.

| Limit | Default | What it covers |
|---|---|---|
| `fuel` | 100,000 | Instructions, clearing arrays, copying inputs and host call costs |
| `heapWords` | 1,024 | Array and string storage in 32-bit words, including headers |
| `stackSlots` | 64 | Intermediate values shared by all active calls |
| `callDepth` | 16 | Active script function calls. Set it to zero to disable them |
| `timeoutMilliseconds` | 5,000 | The entire `RunAsync` invocation, including waits |
| `maxAsyncCalls` | 16 | Async calls dispatched by `RunAsync`. Zero disables them |

Compile once and call `Start` for each new input. Use `Run` for synchronous
rules or `Step(n)` to spend at most another n units. Both pause at a paid
async call with `AwaitingHost`. Only `RunAsync` dispatches it. Read `Value`
after `Completed`, or `TextValue` if `HasTextValue` is true. Copy a text
result before starting another run.

## Decide where the rule runs

The package runs inside your process. For untrusted input, isolate both
compilation and execution. The Wasmtime runner above handles synchronous
rules only. It cannot call the catalog in the example.

An engine waits for one operation at a time. To run rules in parallel,
give each active run its own engine and cap the number of workers. A
timeout stops the wait, but a callback that ignores its cancellation token
can continue running. Host tasks, timers and callbacks use resources outside
the rule's heap budget. In zero mode keep their allocator alive until the
work finishes.

See the [language and API guide](https://github.com/OnurGumus/zero-csharp/blob/master/libs/Script/README.md)
for records, strings, typed input fields, compilation limits and compact mode.
