# ZeroScript

Install `ZeroCSharp.Script` in a .NET 11 or zero03 project. In zero mode,
match the package version to `ZeroCSharp.Sdk`. The
[getting started guide](https://onurgumus.github.io/zero-csharp/guides/zeroscript/run-zeroscript.html)
includes C# and F# examples.

Compile a rule once and run it with different values of the read-only
integer `input`, string `text` and selected fields of a typed object. A rule
can return an integer or a string.

```csharp
using ZeroScript;

var vm = new ScriptEngine();
if (vm.Compile("return input * 2;") == ScriptStatus.Ready)
{
    if (vm.Start(input: 21, fuel: 100, heapWords: 0, stackSlots: 2)
        == ScriptStatus.Running && vm.Run() == ScriptStatus.Completed)
        Console.WriteLine(vm.Value);  // 42
}
```

Use one engine per active execution. Construction allocates all buffers. Reuse
the engine in zero mode or construct it within a suitable object scope.
Compilation replaces the previous program, even on failure. `ErrorOffset` is
a zero-based UTF-16 position for compile errors. `Start` starts over, while
`Step(n)` resumes for up to n units of the original fuel budget. A nonpositive
step does nothing. After `Completed`, read `TextValue` if `HasTextValue` is
true and `Value` otherwise.

For standalone .NET applications, see the [ZeroScript package and CLI](https://onurgumus.github.io/zero-csharp/guides/zeroscript/command-line.html).
Use only one script package in a project.

## Language

```text
var a = array(3);
var i = 0;
while (i < 3) {
    a[i] = input + i;
    i = i + 1;
}
let last = a[2];
if (last > 10) { return 10; }
return last;
```

Use ASCII identifiers, decimal integers, strings, booleans, parentheses,
comparisons, `!`, unary minus and `+ - * / %`. Integer arithmetic wraps at
32 bits.
Division and remainder reject a zero divisor and the minimum integer with
divisor -1. Integer literals run from 0 through 2147483647. Conditions require
booleans. Blocks require braces and support `else`. End with a top-level
return. A `let` binding is read-only, a `var` binding allows assignment.
Arrays hold integers, start zeroed and share storage when assigned. Writes
require a mutable binding. Scripts cannot import modules. By default there
are no host functions or I/O operations.

## Temporary storage

A loop can exhaust the heap even when each iteration needs very little
storage. Use `scope { ... }` to release temporary allocations when the
block ends. To keep one value, use a scope as a complete initializer or
assignment to a variable and finish with a single top-level `yield`.

```text
let summary = scope {
    var sales = array(3);
    sales[0] = 10;
    sales[1] = 12;
    sales[2] = 20;
    let total = sales.Sum();
    var row = array(2);
    row[0] = sales.length;
    row[1] = total;
    yield row;
};
return summary[1];
```

This returns 42, needs seven heap words at peak and leaves three. `HeapWordsUsed` reports
the current cursor. Entering a scope costs one instruction and uses one
hidden local slot in the current frame. Exiting costs one instruction.
For a new array or string that needs moving, that instruction copies the
header and each payload word costs one more fuel unit. `Step` can pause
during the move. Older references keep their identity. Integers and
booleans need no heap storage. Scopes can nest.

The compiler rejects `return` inside a scope and assignments to outer
array or string bindings, including assignments through another scope.
Writes to integer array elements and outer scalar bindings persist.
Ordinary blocks and function returns do not reclaim storage. Replacing
a variable with a new result also leaves its old allocation in place.

## Bounded array queries

```text
var ids = array(3);
ids[0] = 7;
ids[2] = 14;
return ids.Where(id => id > 0).Select(id => id * 2).Sum();
```

The result is 42. Use `Where` and `Select` on a named integer array or
a registered array field. Finish with `Sum`, `Count`, `Any` or `All`.
Each terminal operation accepts a lambda. Only `All` requires one.
Predicates return booleans and selectors return integers. `Any` and
`All` short-circuit. `Sum` uses ZeroScript's wrapping 32-bit arithmetic.
Read the original length with `ids.length`.

Use a query as a complete variable initializer, variable assignment value,
integer return value or boolean condition. Lambdas can read outer values
and call functions. Nested queries and passing lambdas as values are
unsupported. Each query uses three local slots and ordinary verified loop
instructions, including when every item fails the filter. `Step` can pause
inside the loop. No host iterator or intermediate collection is created.

## Records and strings

A rule can combine a customer's tier and an order total and return a label.
Supply the tier as data through `text` so it never becomes part of the source.

```csharp
using System;
using ZeroScript;

const string rule = """
    let order = { tier: text, total: input, paid: input > 0 };
    if (order.paid) {
        if (order.tier == "gold") { return "vip:" + order.tier; }
        return order.total;
    }
    return "unpaid";
    """;

var vm = new ScriptEngine();
if (vm.Compile(rule) == ScriptStatus.Ready &&
    vm.Start(input: 42, text: "gold") == ScriptStatus.Running &&
    vm.Run() == ScriptStatus.Completed)
{
    if (vm.HasTextValue) Console.WriteLine(vm.TextValue);  // vip:gold
    else Console.WriteLine(vm.Value);
}
```

Records use `let` and have at least one uniquely named field. Each field
holds an integer, boolean or string. Initializers run in order and can
refer to earlier bindings. The record becomes visible after the final
initializer. Read fields with `order.total`. Fields are immutable. A record
is a group of local bindings, so it cannot be passed, returned or nested.
The record name and each field count toward the active name limit. Each
field takes one local slot. The record itself uses no script heap space.

The read-only `text` input defaults to the empty string. The name `text`
is reserved for this input. Use double quotes for literals.
Supported escapes are `\"`, `\\`, `\n`, `\r` and `\t`.
Use `+` to concatenate strings and `==` or `!=` for ordinal comparison.
`text.length` counts UTF-16 code units. `text[i]` returns the numeric value
of the zero-based code unit or stops with `IndexOutOfRange`. There are
no implicit conversions. Functions and host callbacks retain their existing
signatures. Only the main program can return a string.

Read `HasTextValue` after `Completed` to distinguish an empty string from
an integer. The engine owns the `ReadOnlySpan<char>` returned by
`TextValue`. Copy it if you need it after the next start or compilation.

### String budgets

- A string holds at most 256 UTF-16 code units. The compiler stores up to
  1024 decoded literal units in total (32 in compact mode). Exceeding either
  limit while compiling returns `CompileLimitExceeded`.
- The input, each execution of a literal, and each concatenation consume one
  header word plus one word per code unit from the same heap as arrays.
  Space is reclaimed on scope exit or the next start. A runtime string over the length
  limit or an allocation over the heap budget returns `MemoryLimitExceeded`.
- If the program references `text`, even in an untaken branch, `Start` copies
  it once after checking permissions. It charges one fuel unit per word,
  including the header. Further reads reuse this copy.
- Literal creation, concatenation, comparison and text return each cost one
  instruction plus one unit per code unit copied or compared. Comparison
  stops on the first difference and skips the contents for unequal lengths.
  `Step` can pause during these operations. Partial results stay private.

## Functions

Declare functions before the main body. Each takes zero to four read-only
integer parameters and returns an integer. A function can call itself and
earlier declarations. Each function has its own locals and must finish with
a return outside any conditional or loop.

```text
fn factorial(n: int) -> int {
    if (n <= 1) { return 1; }
    return n * factorial(n - 1);
}
return factorial(5);
```

This returns 120 and needs five active calls. Use `vm.Start(callDepth: 5)`
to allow that many. With four it stops with `CallDepthExceeded`. The main
body counts as depth zero. Nested calls share the operand stack, heap and
fuel. Pausing preserves return addresses, parameters and caller operands.
A fresh start resets the frame and budget counters.

For a single integer formula use `vm.CompileExpression("input * 2")`.
Omit the return keyword and semicolon. This entry point needs no statement
or function parser, which lets the compact formula sample fit on the C64.
Use `Compile` for strings and records.

## Passing a typed object

Use `ScriptInput<T>` to make selected values from a C# or F# object visible
to a rule. The example exposes two fields. The script cannot read `Note`
or call methods on the order. No reflection or source interpolation is used.

```csharp
using System;
using ZeroScript;

const uint Billing = 1, Loyalty = 2;
var fields = new ScriptInput<Order>("order");
if (!fields.TryAddInt("total", Billing, static o => o.Total) ||
    !fields.TryAddString("tier", Loyalty, static o => o.Tier))
    return;

var vm = new ScriptEngine(fields);
const string rule = """
    if (order.tier == "gold") { return order.total * 2; }
    return order.total;
    """;
var order = new Order(21, "gold", "private");
if (vm.Compile(rule) == ScriptStatus.Ready &&
    vm.StartWith(order, permissions: Billing | Loyalty) == ScriptStatus.Running &&
    vm.Run() == ScriptStatus.Completed)
    Console.WriteLine(vm.Value);  // 42

public sealed record Order(int Total, string Tier, string Note);
```

The same API accepts an F# record.

```fsharp
open System
open ZeroScript

type Order = { Total: int; Tier: string; Note: string }

let fields = ScriptInput<Order>("order")
let billing, loyalty = 1u, 2u
let registered =
    fields.TryAddInt("total", billing, Func<Order,int>(fun o -> o.Total)) &&
    fields.TryAddString("tier", loyalty, Func<Order,string>(fun o -> o.Tier))
let vm = ScriptEngine(fields)
let rule = """if (order.tier == "gold") { return order.total * 2; } return order.total;"""
let order = { Total = 21; Tier = "gold"; Note = "private" }
if registered && vm.Compile(rule.AsSpan()) = ScriptStatus.Ready &&
   vm.StartWith(order, permissions = (billing ||| loyalty)) = ScriptStatus.Running &&
   vm.Run() = ScriptStatus.Completed then
    printfn "%d" vm.Value
```

- Register up to 16 fields with `TryAddInt`, `TryAddBool`, `TryAddString`
  or `TryAddArray` (an `int[]` reader).
  Each takes a nonzero permission mask and a trusted reader. Its optional
  `cost` must be positive and defaults to one fuel unit. Check each return
  value. Names must be valid, nonreserved identifiers and fields must be
  unique. Attaching a schema freezes it. Multiple engines can share it.
- One engine accepts one named record. To include functions, use
  `new ScriptEngine(fields, host)`. The record name must be distinct from
  functions and local bindings. `Compile` rejects unknown fields, writes and
  type mismatches. Use the same type `T` for registration and `StartWith`.
  Missing, mismatched or null objects and null string or array fields give
  `InvalidInput`. Plain `Start` works for rules that use no structured fields.
- `RequiredPermissions` includes every field and function mentioned in the
  program. Both start methods default to zero grants. They check the full
  mask before reading any input. Even a field used only in an untaken
  branch requires permission and is read at startup.
- `StartWith` copies the ordinary `text` input first if used. It then reads
  each referenced field once in registration order. Each reader's cost is
  deducted before invocation. String and array copies consume one
  heap word and one fuel unit per element or code unit plus the header.
  A mutable array alias can only change the copy. Subsequent field loads cost
  one instruction each. The source object is never stored in the VM.
- Keep readers fast, bounded and free of side effects. A later failure
  cannot undo an earlier read. The callback rules below also apply to
  readers. Avoid changing the source while `StartWith` is reading it. Once
  it returns, later changes cannot affect the running script.

## Calling trusted host functions

A pricing rule can ask for a price without receiving a catalog object.
Give each operation a name, a permission mask and a positive fuel cost.
Register functions before constructing the engine.

```csharp
using ZeroScript;

const uint ReadPrices = 1;
var host = new ScriptHost();
if (!host.TryAdd("price", ReadPrices, 5, static id => id == 7 ? 14 : 0))
    return;

var vm = new ScriptEngine(host);
if (vm.Compile("return price(input) * 3;") == ScriptStatus.Ready &&
    vm.Start(input: 7, fuel: 9, permissions: ReadPrices) == ScriptStatus.Running &&
    vm.Run() == ScriptStatus.Completed)
    Console.WriteLine(vm.Value);  // 42
```

`TryAdd` takes a function with zero, one or two integer arguments and an
integer result. `TryAddPredicate` takes one integer and returns a boolean.
Only scalar values cross the boundary. The compiler and verifier check
argument counts, types and results. `CompileExpression` stays host-free.

Registration returns false for duplicate, invalid or reserved names, a null
callback, zero permissions, nonpositive cost or a full table (16 entries).
Attaching the table to an engine freezes it. Engines can share the frozen
table. Hosts and input schemas allocate their registration slots when
constructed. Registering a function or field fills a slot without allocating
a wrapper. In zero mode keep the host, schema, names, delegates and their
captured data alive for all attached engines. If registering inside a
temporary object scope, create the names and delegates before opening it.

Each `Start` or `StartWith` defaults to zero permissions. The verifier collects
`RequiredPermissions` from every call in the program, including calls in
unused functions and untaken branches. Compare this mask with your own
policy. Passing it straight back as a grant would let the script choose its
own permissions. If any required bit is missing, `Start` returns
`PermissionDenied` before any code runs.

The example spends one unit loading the input, five calling `price`, and
one each for the constant, multiplication and return. `Step` can pause
partway through payment. The callback runs once the full cost is paid and
its result fits on the operand stack. Later failures do not undo side effects.
Starting over discards partial payment and can repeat completed calls.

Callbacks registered with `TryAdd` and `TryAddPredicate` run synchronously
and are trusted code. Keep them bounded and
validate their inputs. VM fuel, heap and depth limits do not constrain work
inside a callback. Calls back into the same engine return `InHostCall`.
On .NET a callback exception propagates and leaves the engine in `HostError`
until restarted or recompiled. In zero mode callbacks must avoid throwing.
The command-line runner registers no host functions or object fields.

## Bind a typed host object

A host can keep a configured `HttpClient` and let rules ask for a price by
item ID. In this .NET example the host sets the base address, disables
redirects and limits the buffered response. Replace the example address
with your service. Reuse the client across calls.

```csharp
using System;
using System.Net.Http;
using ZeroScript;

using var client = new HttpClient(
    new HttpClientHandler { AllowAutoRedirect = false })
{
    BaseAddress = new Uri("https://shop.example/"),
    MaxResponseContentBufferSize = 64
};
const uint ReadOrder = 1, ReadPrice = 2;
var fields = new ScriptInput<int[]>("order");
var host = new ScriptHost();
var api = host.Bind("api", client);
if (!fields.TryAddArray("ids", ReadOrder, static ids => ids) ||
    !api.TryAddAsync("price", ReadPrice, 10, static async (http, id, ct) =>
    {
        if (id < 1 || id > 1000) throw new ArgumentOutOfRangeException();
        return int.Parse(await http.GetStringAsync($"price/{id}", ct));
    })) return;

var vm = new ScriptEngine(fields, host);
const string rule = """
    return order.ids.Where(id => id > 0).Sum(id => await api.price(id));
    """;
if (vm.Compile(rule) == ScriptStatus.Ready &&
    vm.StartWith(new[] { 7, 0, 8 }, permissions: ReadOrder | ReadPrice)
        == ScriptStatus.Running &&
    await vm.RunAsync(timeoutMilliseconds: 1500, maxAsyncCalls: 2)
        == ScriptStatus.Completed)
    Console.WriteLine(vm.Value);
```

`Bind<T>` creates a binding for one object. Its `TryAdd`,
`TryAddPredicate` and `TryAddAsync` delegates receive the typed target
first, followed by the usual arguments. A value-type target is copied.
Only registered names compile. The rule cannot inspect the target, change
client settings or choose a URL. Each operation uses one of the host's
16 entries, with the same permission and fuel checks as a plain function.
Keep the binding and target alive alongside the host in zero mode.

The application owns the client, endpoint policy, request validation and
response limits. VM fuel pays the declared call cost. The work performed
by the callback is outside the VM budget. The standalone CLI and browser
playground have no registered objects.

## Waiting for host work

A pricing rule can wait for a lookup without occupying a dedicated thread.
Register the operation with `TryAddAsync`, grant its permission at startup
and drive the program with `RunAsync`.

```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using ZeroScript;

static async Task<int> Price(int id, CancellationToken token)
{
    await Task.Delay(10, token);
    return id * 2;
}

const uint ReadPrices = 1;
var host = new ScriptHost();
if (!host.TryAddAsync("price", ReadPrices, 5, Price)) return;

var vm = new ScriptEngine(host);
if (vm.Compile("return await price(input);") != ScriptStatus.Ready) return;
if (vm.Start(input: 21, fuel: 7, permissions: ReadPrices)
    != ScriptStatus.Running) return;

var status = await vm.RunAsync(timeoutMilliseconds: 1000, maxAsyncCalls: 1);
if (status == ScriptStatus.Completed)
    Console.WriteLine(vm.Value);  // 42
```

An async function accepts zero, one or two integer arguments followed by
a `CancellationToken` and returns `Task<int>`. Use `await` directly before
each async host call. The compiler rejects `await` on synchronous functions
and calls to async functions without `await`. The keyword is reserved.
A script function can wait inside its body without any special declaration.

```text
fn quote(id: int) -> int {
    let basePrice = await price(id);
    return basePrice + 1;
}
return quote(input);
```

### Scheduling and limits

- `RunAsync` resumes a program started with `Start` or `StartWith`. It
  preserves the operand stack, frames, heap, field snapshots and remaining
  fuel. The example spends one unit on input, five on the call and one on
  return. A call is charged before dispatch. Waiting consumes no VM fuel.
- `Run` and `Step` pause at a fully paid async call with `AwaitingHost`.
  At this point no async callback has started. Invoke `RunAsync` to dispatch
  it once and continue. Calling `Start` instead abandons the paused run.
- Pass a caller token via `RunAsync(cancellationToken: token)`. The default
  timeout is 5000 ms for the entire invocation, including all waits. The
  default call limit is 16 async dispatches. Zero timeout expires immediately,
  zero calls disables dispatch, and negative limits return `InvalidLimits`.
  Cancellation and timeout return `Canceled` and `TimedOut`. An exhausted
  call allowance returns `AsyncCallLimitExceeded`. A faulted async operation
  returns `HostError`. Start over before reusing a stopped engine.
- One engine waits for at most one operation at a time. CPU work yields at
  1024-unit intervals. While suspended, the driver owns the engine and
  re-entry returns `InHostCall`. Await its completion before starting another
  run. For parallelism use a bounded number of independent engines with
  thread-safe readers and callbacks. Scripts cannot create threads or tasks.
- The timeout stops the VM from waiting. A late result cannot change a new
  run. Host code must return promptly, honor cancellation and enforce its
  own resource limits. The VM cannot interrupt a blocking callback, recall
  side effects or stop an operation that ignores its token. Compilation and
  the input snapshot happen before the timeout starts.

Async work allocates host tasks and timers outside the script heap. In zero
mode, keep their allocator alive until all outstanding work has finished,
including any canceled work still running. This repository's WebAssembly
runtime supports completed tasks only. Use the synchronous runner there.
See `samples/ScriptAsync.cs` for pause, cancellation and restart checks.

## Guarantees and trust boundaries

The same compiler, verifier and execution loop enforce these limits on
.NET and in zero mode. Treat the host, its registrations, field readers,
callbacks and permission policy as trusted. Give one caller exclusive
ownership of an engine until execution and any awaited dispatch finish.

| What the engine checks | What the host must limit |
|---|---|
| Source length, tokens, instructions and nesting per compilation | Input buffering, compilation rate and number of engines |
| Script fuel, operand slots, call depth and heap words per start | Restarts, total memory, threads, CPU time and wall-clock time |
| Registered fields and functions, signatures and permission masks | Which callbacks exist, what they do and which grants each caller gets |
| Async dispatch count and cooperative timeout per `RunAsync` | Backend deadlines, cancellation, late work and side effects |

For example, a script loop spends fuel until it returns or reaches
`FuelExhausted`. A registered function charged five units can still do
arbitrary work in the host. Use bounded callbacks. No grant is inferred
from a script's request. Denial precedes field reads and host calls.
A later script failure does not roll back actions already taken.

.NET can collect objects during a run. Zero mode requires explicit
lifetime management. Neither runtime promises real-time deadlines.
For hostile input, put compilation and execution together in a separate
isolation boundary with its own resource limits. The .NET library and
default CLI run in process. The CLI offers an explicit `--sandbox` option
for standalone rules.

## Limits and isolation

Both compilation methods accept up to 4096 UTF-16 code units. Set
`maxTokens` (default 2048) and `maxInstructions` (default 512) to limit
scanning and code generation. The fixed instruction buffer holds at most
512 instructions. Budget exhaustion returns `CompileLimitExceeded` and
disables execution of the previous program.

The VM allows 16 functions and 16 active calls. Each body can declare 32
local slots and 32 active names including parameters. Parsing supports 16
nested blocks, 64 pending operators and 64 expression values. A separate
verifier checks the emitted instructions before execution.
Jumps must target statement labels in the
same body, local loads require initialization on every path, and each body
must return exactly one value. There is no external bytecode loader.

Parsing, verification and execution are iterative. The default fuel budget is 100000
units. Each ordinary instruction and each array element cleared costs one
unit. Host calls cost the registered amount instead.
Execution allows up to 64 operand slots and 1024 heap words. Arrays consume
one 32-bit word per element plus one header word until reclaimed.
The heap limit covers arrays and strings. Compiler buffers, the host's source
and the engine's fixed storage are separate. The host must limit the number
of engines, compilations and restarts.

For small machines, `new ScriptEngine(compact: true)` reduces the fixed
buffers to 32 instructions, 2 functions, 2 active calls, 4 locals per body,
4 blocks, 8 pending operators, 8 expression values, 8 operand slots and
16 heap words. A string can therefore fit up to 15 code units. The limits
passed to `Start` can lower these capacities. Ensure the engine itself fits
before using it on a memory-constrained target.

The interpreter runs in-process. Fuel bounds VM work and does not guarantee
a wall-clock deadline. For untrusted sources, isolate the compiler and VM
together. The standalone CLI ships a WASI runner and downloads a pinned,
SHA-256-checked Wasmtime on first use. The sandbox grants the guest no
directories, environment variables or sockets. The outer limits are 16 MiB
of linear memory, 100 million Wasm fuel units and two seconds of Wasm
execution. They exclude reading the source in the CLI and getting Wasmtime.

```sh
echo 'return 6 * 7;' | zeroscript run - --sandbox
```

The CLI never falls back to managed execution on sandbox failure.
`scripts/zero-script.sh --sandbox` delegates to the installed CLI.
Build the playground and sandbox module from the repository root with
`dotnet build dotnet/ZeroScript.Wasm -c Release`. It is also built by
`dotnet pack dotnet/ZeroScript.Cli -c Release`. On a Mac, building the
module needs Docker. Running the packaged sandbox does not.

Build the package for zero03 and .NET 11 with
`dotnet pack dotnet/ZeroCSharp.Script -c Release`. See `samples/ScriptDemo.cs`
for the native checks. Run `dotnet run -c Release --project dotnet/Script.Tests`
for verifier checks and randomized comparisons against C#. See
`dotnet/Script.Proofs` for the arithmetic proofs.

## Check the standalone packages

Run `python3 scripts/check-zeroscript.py` with .NET 8, 10 and 11 installed
to test package consumption, the CLI and randomized comparisons against
C#. Add `--output bin/packages` to keep both standalone packages. The
release version lives in `dotnet/ZeroScript/Package.props` and advances
independently of the Zero C# SDK. A `zeroscript-v<version>` tag on a merged
commit runs the checks and publishes only `ZeroScript` and `ZeroScript.Cli`
to NuGet. The VSIX has its own manual release.
The native checks live in `samples/ScriptDemo.cs`,
`samples/SmallScript.cs` and `samples/ScriptAsync.cs`.
The [proof checks](https://github.com/OnurGumus/zero-csharp/blob/master/dotnet/Script.Proofs/Checks.cs)
cover selected arithmetic, indexing, fuel and permission helpers on
32-bit and 64-bit widths. The rest of the interpreter relies on tests.
See [the benchmark methodology](https://github.com/OnurGumus/zero-csharp/blob/master/dotnet/Script.Benchmarks/README.md)
for two compile-once workloads compared with Jint and MoonSharp.
