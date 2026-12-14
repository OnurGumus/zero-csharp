# ZeroScript

Evaluate a small integer program supplied at runtime. A host can compile a rule
once and run it with different values of the read-only integer `input`.

```csharp
using ZeroScript;

var vm = new ScriptEngine();
if (vm.Compile("return input * 2;") == ScriptStatus.Ready)
{
    vm.Start(input: 21, fuel: 100, heapWords: 0, stackSlots: 2);
    if (vm.Run() == ScriptStatus.Completed)
        Console.WriteLine(vm.Value);  // 42
}
```

Use one engine per active execution. Construction allocates all buffers. Reuse
the engine in zero mode or construct it within a suitable object scope.
Compilation replaces the previous program, even on failure. `ErrorOffset` is
a zero-based UTF-16 position for compile errors. `Start` starts over, while
`Step(n)` resumes for up to n units of the original fuel budget. A nonpositive
step does nothing. Only read `Value` after `Completed`.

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

Use ASCII identifiers, decimal integers, booleans, parentheses, comparisons,
`!`, unary minus and `+ - * / %`. Integer arithmetic wraps at 32 bits.
Division and remainder reject a zero divisor and the minimum integer with
divisor -1. Integer literals run from 0 through 2147483647. Conditions require
booleans. Blocks require braces and support `else`. End with a top-level
integer return. A `let` binding is read-only, a `var` binding allows assignment.
Arrays hold integers, start zeroed and share storage when assigned. Writes
require a mutable binding. Scripts cannot import modules. By default there
are no host functions or I/O operations.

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
table. In zero mode keep the table, callbacks and captured data alive for
all those engines.

Each `Start` defaults to zero permissions. The verifier collects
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

Callbacks run synchronously and are trusted code. Keep them bounded and
validate their inputs. VM fuel, heap and depth limits do not constrain work
inside a callback. Calls back into the same engine return `InHostCall`.
On .NET a callback exception propagates and leaves the engine in `HostError`
until restarted or recompiled. In zero mode callbacks must avoid throwing.
The command-line runner registers no host functions.

## Limits and isolation

Both compilation methods accept up to 4096 UTF-16 code units. Set
`maxTokens` (default 2048) and `maxInstructions` (default 512) to limit
scanning and code generation. The fixed instruction buffer holds at most
512 instructions. Budget exhaustion returns `CompileLimitExceeded` and
disables execution of the previous program.

The VM allows 16 functions and 16 active calls. Each body can declare 32
locals including parameters. Parsing supports 16 nested blocks, 64 pending
operators and 64 expression values. A separate verifier checks the emitted
instructions before execution. Jumps must target statement labels in the
same body, local loads require initialization on every path, and each body
must return exactly one integer. There is no external bytecode loader.

Parsing, verification and execution are iterative. The default fuel budget is 100000
units. Each ordinary instruction and each array element cleared costs one
unit. Host calls cost the registered amount instead.
Execution allows up to 64 operand slots and 1024 heap words. Arrays consume
one 32-bit word per element plus one header word until the next run.
The heap limit covers script arrays. Compiler buffers, the host's source
and the engine's fixed storage are separate. The host must limit the number
of engines, compilations and restarts.

For small machines, `new ScriptEngine(compact: true)` reduces the fixed
buffers to 32 instructions, 2 functions, 2 active calls, 4 locals per body,
4 blocks, 8 pending operators, 8
expression values, 8 operand slots and 16 heap words. The limits passed to
`Start` can lower these capacities. Ensure the engine itself fits before
using it on a memory-constrained target.

This preview runs in-process. Fuel bounds VM work and does not guarantee
a wall-clock deadline. For untrusted sources, isolate the compiler and VM
together. The repository includes a Wasmtime runner for Linux and macOS.
Its sandbox is a deployment option outside the library. It grants no WASI
directories and adds outer limits of 16 MiB linear memory, 100 million Wasm
fuel units and a two-second Wasm timeout. The timeout does not cover waiting
for input in a blocking host call. Supply complete input and close stdin.

```sh
./build.sh --wasm ScriptDemo
echo 'return 6 * 7;' | scripts/zero-script.sh --sandbox
```

The runner defaults to sandbox mode. Use `--native` for the local binary
after building with `./build.sh ScriptDemo` on Linux or
`./build.sh --mac ScriptDemo` on macOS. The runner uses input value zero.
No automatic fallback occurs if the sandbox is unavailable.

Build the preview package for zero03 and .NET 11 with
`dotnet pack dotnet/ZeroCSharp.Script -c Release`. See `samples/ScriptDemo.cs`
for the native checks. Run `dotnet run -c Release --project dotnet/Script.Tests`
for verifier checks and randomized comparisons against C#. See
`dotnet/Script.Proofs` for the arithmetic proofs.
