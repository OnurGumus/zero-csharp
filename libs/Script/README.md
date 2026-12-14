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
require a mutable binding. Functions, host calls, imports and I/O are absent.

## Limits and isolation

The compiler accepts up to 4096 UTF-16 code units and emits at most 512
instructions. It has space for 32 live locals, 16 blocks, 64 pending operators
and 64 expression values. Parsing and execution use iterative loops. Only
compiler-produced instructions run. The default execution budget is 100000
units. Each instruction and each array element cleared costs one unit.
Execution allows up to 64 operand slots and 1024 heap words. Arrays consume
one 32-bit word per element plus one header word until the next run.
The heap limit covers script arrays. Compiler buffers, the host's source
and the engine's fixed storage are separate. The host must limit the number
of engines, compilations and restarts.

For small machines, `new ScriptEngine(compact: true)` reduces the fixed
buffers to 32 instructions, 4 locals, 4 blocks, 8 pending operators, 8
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
for tests and `dotnet/Script.Proofs` for the arithmetic proofs.
