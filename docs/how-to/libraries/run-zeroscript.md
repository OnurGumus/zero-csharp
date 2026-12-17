---
title: Run rules with ZeroScript
index: 8
---

# Run rules with ZeroScript

A shop wants to change a discount without rebuilding and shipping its application. If the
discount is C# code, every change is a new release. If it is a line in a settings file, it can
only be a number, not a rule such as "gold customers get a fifth off".

ZeroScript is a small programming language for such rules. The rule is text: it can come from a
file, a database or a form. Your program compiles it while it runs and gives it its inputs. The
rule computes an integer or a string and returns it. It sees only the values and functions your
program hands it, and it runs with a budget, so a rule that loops for ever is stopped.

```text
 your program                         the rule (text)
 ------------                         ---------------
 Compile(rule)          ------->      if (text == "gold") {
 Start(input: 2500,                       return input - input / 5;
       text: "gold")                  }
 Run()                                return input;
 Value == 2000          <-------
```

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
The interpreter comes in two NuGet packages. Both compile the same interpreter. Choose one of
the two script packages per application:

| Package | For | Version |
|---|---|---|
| `ZeroScript` | an ordinary .NET 8, 10 or 11 project | `0.1.0-preview.9` |
| [`ZeroCSharp.Script`](#call-a-function-from-a-rule) | a project that also targets [zero03](../../concepts/glossary.html#zero03), or .NET 11 | the same as `ZeroCSharp.Sdk` |

In an ordinary .NET project, install the standalone library:

```sh
dotnet add package ZeroScript --version 0.1.0-preview.9
```

Import `System` and `ZeroScript`. Compile once, then supply the order
amount and tier as data on each start. The rule reads the amount as `input` and the tier as
`text`. The example assumes nonnegative prices in cents and rounds the discount down to a whole
cent.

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

It prints `2000`. Each call returns a `ScriptStatus`:

| Call | Returns when it worked | What it does |
|---|---|---|
| `Compile(rule)` | `Ready` | Compiles and checks the rule. It replaces the previous program, even when it fails. |
| `Start(...)` | `Running` | Sets the inputs and the budget for one run. |
| `Run()` | `Completed` | Runs a rule that calls no async function to its end. Then read `Value`. |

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

A pricing rule may need a price from your catalog. The rule shouldn't get the catalog itself,
only one operation: "the price of item n". Your program registers that operation under a name,
and the rule calls it.

For an embedded rule, install [ZeroCSharp.Script](https://www.nuget.org/packages/ZeroCSharp.Script)
from NuGet in a zero03 or .NET 11 project. In [zero mode](../../concepts/glossary.html#zero-mode),
use the same version as `ZeroCSharp.Sdk`. Both targets ship in one package starting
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

What the pieces do:

- **`ScriptHost`** holds the functions a rule may call. `TryAddAsync` registers `price` with a
  permission bit (`readPrices`) and a cost of five fuel units.
- **`await`** in the rule goes before every call to a function registered with `TryAddAsync`.
- **`RunAsync`** runs the rule and starts the lookups it asks for. `Run` would stop at the
  lookup with `AwaitingHost` (see [Choose the limits](#choose-the-limits)).

Permissions:

- Attaching the host to the engine freezes its function table.
- Each `Start` needs a fresh permission grant. Omitting it here returns `PermissionDenied`
  before the lookup runs.
- The verifier includes calls in untaken branches and unused functions in
  `RequiredPermissions`. Check that mask against your own policy before deciding which bits to
  grant.

## Query data and call a named method

Arrays and bound methods are not in a release yet: neither `ZeroScript` preview.9 nor
`ZeroCSharp.Script` 0.25.0 has them. In a build from source, use
`ScriptInput<T>.TryAddArray` to expose an integer array. `StartWith` copies it into the script heap
once, charging one fuel unit per word including the length header, plus
the reader's cost. A script can query the copy in one pass.

```text
return order.ids.Where(id => id > 0).Sum(id => await api.price(id));
```

Use `host.Bind("api", client)` to bind an application-owned client and
`TryAddAsync` on that binding to register `price`. The rule can only call
the registered operations. See the [HttpClient example](https://github.com/OnurGumus/zero-csharp/blob/master/libs/Script/README.md#bind-a-typed-host-object)
and the [array query reference](../../zeroscript/language.html#query-integer-arrays).

## What the language has

A rule is a short program: optional functions, then statements, ending with a `return` of an
integer or a string. This one sums three numbers starting at `input`, and returns `15` when
`input` is 4:

```text
var values = array(3);
var total = 0;
var i = 0;
while (i < 3) {
    values[i] = input + i;
    total = total + values[i];
    i = i + 1;
}
return total;
```

| It has | It doesn't have |
|---|---|
| 32-bit integers, booleans, strings of up to 256 UTF-16 units | floating point, implicit conversions |
| `let` (read-only) and `var` bindings, `if`/`else`, `while` | imports, comments |
| arrays of integers, records of named fields | records passed to a function, returned or nested |
| functions with up to four integer arguments | lambdas outside an array query |
| `Where`, `Select`, `Sum`, `Count`, `Any`, `All` on integer arrays, in a build from source only (not in preview.9 or `ZeroCSharp.Script` 0.25.0) | host functions or I/O, unless your program registers functions |

Integer arithmetic wraps at 32 bits, and dividing by zero stops the rule with
`ArithmeticError`. The [language reference](../../zeroscript/language.html) has every rule.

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

What a rule can and can't do:

| A rule can | A rule can't |
|---|---|
| read `input`, `text` and the fields your program registers | read anything else of your program's |
| call the functions your program registers, if `Start` granted their permission bits | do I/O of its own, or create threads or tasks |
| allocate arrays and strings, up to `heapWords` | run past its fuel, stack, call depth or heap limit |

The engine does not limit what your own code does for the rule:

- **The package runs inside your process.** For untrusted input, isolate both compilation and
  execution. The Wasmtime runner above handles synchronous rules only. It cannot call the
  catalog in the example.
- **Fuel pays for a call, not for its work.** A function charged five units can still do
  arbitrary work. Keep host functions bounded.
- **A timeout stops the wait,** but a callback that ignores its cancellation token can continue
  running.
- **Host tasks, timers and callbacks** use resources outside the rule's heap budget. In zero
  mode keep their allocator alive until the work finishes.

An engine waits for one operation at a time. To run rules in parallel,
give each active run its own engine and cap the number of workers.

## Where to read more

- [Run ZeroScript on its own](../../zeroscript/index.html): the CLI, its JSON output and the
  sandbox.
- [Language reference](../../zeroscript/language.html): every operator, statement and limit.
- [Edit a rule in VS Code](../../zeroscript/vscode.html).
- The [language and API guide](https://github.com/OnurGumus/zero-csharp/blob/master/libs/Script/README.md)
  for records, strings, typed input fields, compilation limits and compact mode.
