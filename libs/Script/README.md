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
require a mutable binding. Scripts cannot import modules, call the host or
perform I/O.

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
units. Each instruction and each array element cleared costs one unit.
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
