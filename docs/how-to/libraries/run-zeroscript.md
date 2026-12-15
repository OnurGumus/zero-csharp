---
title: Run rules with ZeroScript
index: 8
---

# Run rules with ZeroScript

Suppose a customer can change a pricing rule and your application owns the
catalog. Give the rule an item number and permission to call one lookup.
ZeroScript compiles the rule into instructions, checks their types and runs
them with the limits you set. The rule has no access to files, threads or
the rest of your application by default.

## Try a rule in the sandbox

From a checkout on Linux or macOS, build the synchronous runner once.
The last command passes a complete program on standard input and prints `42`.

```sh
./setup.sh --wasm
./build.sh --wasm ScriptDemo
echo 'let count = 3; return count * 14;' | scripts/zero-script.sh --sandbox
```

The runner uses Wasmtime and exposes no host functions. It limits linear
memory to 16 MiB, Wasm fuel to 100 million units and Wasm execution time to
two seconds. Close standard input after the program. The timeout cannot
interrupt a blocking input read. The runner fails if Wasmtime is unavailable.
`--native` explicitly selects the local binary without Wasmtime.

## Call a function from a rule

For an embedded rule, build the preview package from the repository root.
Add the resulting `bin/packages` directory as a local NuGet source and
reference `ZeroCSharp.Script` in a zero03 or .NET 11 project.

```sh
dotnet pack dotnet/ZeroCSharp.Script -c Release -o bin/packages
```

```xml
<ItemGroup>
  <PackageReference Include="ZeroCSharp.Script" Version="0.1.0-preview.6" />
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
```fsharp no-check reason="Run with dotnet fsi against the .NET 11 preview library"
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

## Choose the limits

The example spends one unit loading `input`, five on the lookup and one
returning the result. With six units the lookup can still run, but the
return fails with `FuelExhausted`. A failed rule cannot undo a host action.

| Limit | Default | What it covers |
|---|---|---|
| `fuel` | 100,000 | Instructions, clearing arrays, copying text and host call costs |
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
