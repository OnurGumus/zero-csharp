# F# on zerocore

What F# projects (`.fsproj` with `ZeroCSharp.Sdk`) compile against: a small FSharp.Core, printf, and the few .NET types the F# compiler needs that zerocore lacks. `fsharp/build-core.sh` builds them into the SDK payload's `ref/fsharp/` (`./build.sh --sdk-payload` runs it). It needs only a .NET SDK, 10 or newer (its C# and F# compilers), not bflat.

| Path | What |
|---|---|
| `core/` | FSharp.Core: the prelude and attributes (from dotnet/fsharp, MIT); `LanguagePrimitives` with structural equality, comparison and hashing through interfaces instead of reflection; `FSharpFunc` and closures; `Option`, `ValueOption`, `Result`, `Choice`, `Ref`, `list`; `MatchFailureException`, which an incomplete match raises (with .NET's message); `Operators`, with ranges of any numeric type and `char`, the math functions (`sqrt`, `round`, `sin`, `pown`, ...) and `decimal`; `seq { }`, list and array comprehensions (`seqcore.fs`: what the compiler calls for them); the collection modules, `dict`, `readOnlyDict`, `HashIdentity` and `ComparisonIdentity`; `Map` and `Set`; `lazy` (`lazy.fs`, over zerocore's `System.Lazy<T>`); the span helpers in `span.fs` and the format types printf uses |
| `core/map.fs`, `core/set.fs` | dotnet/fsharp's own, made by `core/adapt-mapset.py` (edit that, not them): the AVL trees and modules as they are, without serialization and debugger views. Map retains both dictionary views |
| `printf/` | `FSharp.Printf.dll`: `printf`, `printfn`, `eprintf`, `sprintf`, `Arena.Sprintf`, `failwithf`, `ksprintf` and the others |
| `control/` | `FSharp.Control.dll` (in `ref/`, next to `BflatLib.dll`): `task`, `async`, `MailboxProcessor` (on lib's tasks and fibers), `Event`, `Observable`, random sampling and `Array.Parallel`, `lock` (on lib's `Monitor`), [`temporary { }`](../docs/memory/temporary/temporary-scopes.md) for synchronous SDK scopes, `arena frame { }` for an explicit arena |
| `thoth/` | `Thoth.Json.dll` (in `ref/`): Thoth.Json.Core's decoders, encoders and codecs, made from its sources by `thoth/adapt-thoth.py` with the JSON type fixed (no generic virtual methods in zero mode), and `Thoth.Json.System.Text.Json`'s `Decode.fromString` and `Encode.toString` on lib's `JsonDocument` and `Utf8JsonWriter`. No `Uri`, `bigint` or enum decoders |
| `shim/` | `System.Runtime.Extensions.dll` supplies the other tuple arities, `KeyValuePair`, `IList<T>`, `IAsyncResult`, `AsyncCallback` and compiler attributes. Pairs and the structural comparison interfaces live in zerocore so C# and F# share the same types. |

`decimal` itself is zerocore's (`zerocore/System/Decimal.cs`), so C# zero programs have it too.

The span helpers are also available on .NET through the SDK's F# libraries.
Use `open Microsoft.FSharp.Core.ZeroSpanHelpers` on all targets. With
`ZeroDotnetTypes=Net` this is required so that installing a library in
an ordinary F# project doesn't bring another `Span` module into scope.

`Span.stackalloc<'T> count` allocates unmanaged elements on the caller's stack;
initialize them before reading, keep allocations small, don't call it in a
loop (each call grows the frame until the function returns), and never return
or otherwise use the span after the allocating function returns. F# cannot check
this stack lifetime. A negative count or a byte size that overflows an
`int` or an unsigned native integer raises `OverflowException`.

Bind the span with its own `let` before passing it to a function. F# 10
can leave earlier arguments on the evaluation stack. Keep the allocation
outside `with` and `finally` handlers. Inlining puts the `localloc`
instruction in the caller, where either situation produces invalid IL.
The SDK reports ZERO015 for a stack allocation inside a handler.

`Span.asReadOnly span` keeps the same storage, and
`Span.cast<'From, 'To> span` and `Span.castReadOnly<'From, 'To> span` use
`MemoryMarshal.Cast`: they discard incomplete trailing elements and reject
types containing references. The address must be aligned for the destination
type on targets that require alignment.

## FSharp.Core coverage and compiler dependencies

The [#641](https://github.com/OnurGumus/zero-csharp/issues/641) comparison
program is [fscoreapis](../sdk/test/fixtures/fscoreapis/Program.fs). Run
`sdk/test/run.sh fsharp_core_apis` for both optimization levels and, with
SDK 11 installed, the two .NET library choices. The report below also covers
members outside this program.

`Random` and `Parallel` live in BflatLib. The compiler treats FSharp.Core
as a framework assembly and cannot resolve a reference to BflatLib there.
So FSharp.Control adds the random operations to `Array`, `List` and `Seq`,
and provides `Array.Parallel`. On .NET with ZeroLib's types the random
functions take ZeroLib's `Random`. The Net option uses the SDK modules.

The remaining compiler and runtime work has separate costs.

- The SDK 11 comparison still finds six missing names on `Async`.
  `AwaitWaitHandle` and `AwaitIAsyncResult` need wait handles, which
  zerocore lacks. `AsBeginEnd` and `FromBeginEnd` need a way to dispatch
  external callbacks to the owning fiber scheduler. `SwitchToContext`
  needs a synchronization context, and `SwitchToNewThread` would have to
  move a running workflow between threads. See [Async and agents](../docs/fsharp/fsharp-async-and-agents.md)
  for the supported operations.
- With `--reflectionfree`, fsc rejects even `sprintf "%A" 1` with FS0741
  before the formatter runs. Supporting this syntax needs a compiler change
  or a build step that supplies printers for statically known types. The
  existing generated shapes can provide record fields and union cases.
- The compiler accepts the type `int[,]` but indexing requires
  `OperatorIntrinsics.GetArray2D` (FS0039). Rectangular arrays need runtime
  support for rank, bounds, allocation and indexed access before exposing
  `Array2D`, `Array3D` and `Array4D`. Use jagged arrays in the meantime.
- `<@ 1 + 2 @>` needs `Quotations.Expr` (FS0193) and `FSharpType` is
  missing (FS0039). A first AOT subset could translate constants, parameters,
  lambdas and calls to statically named methods at build time. Reject dynamic
  quotation construction and evaluation. For reflection, generate field and
  case names, tags and readers only for types named at build time, using the
  SDK's [existing metadata generator](../sdk/test/fixtures/fsreflect/Program.fs).
- `bigint` and `I` literals are covered by `fsharp_bigint`. The SDK checks
  enum and delegate support with `fsharp_enum_events` and URIs with
  `network_uris`. Shared BCL work is tracked in
  [#640](https://github.com/OnurGumus/zero-csharp/issues/640).
- For [#368](https://github.com/OnurGumus/zero-csharp/issues/368), keep the
  distinction between SDK exception rewriting and a direct bflat build.
  The SDK test `fsharp_catch` exercises the exception path.
  Put handlers outside sequence expressions. A `finally` in a sequence
  runs on disposal, including when a consumer stops early.

`try ... with` and `try ... finally` work, with typed cases, `when` and `Failure`, in executables built with the SDK and in the Zero libraries they use ([Recover from errors](../docs/errors/recover-from-errors.md)). A program built with bflat directly skips them on a throw, except inside `async` and `task`, whose builders use `Catch.Run`. `Catch.result` returns an error as a value everywhere.

## Arbitrary-precision integers

Use `bigint` for integers beyond the range of `int64`. The type is an alias
for `System.Numerics.BigInteger`. Write a literal such as
`123456789012345678901234567890I`, convert a number with `bigint value`,
or parse decimal text with `bigint.Parse(text)`.

By default, `value.ToByteArray()` and `bigint bytes` use signed little-endian
two’s complement. For example, `128I` needs a zero sign byte after `0x80`.
The [F# example](../sdk/test/fixtures/fsbigint/Program.fs) shows how to
select unsigned big-endian bytes in both directions. Negative values
cannot be written unsigned. `TryWriteBytes` leaves a short destination
unchanged and reports zero bytes written.

Arithmetic allocates digit arrays. Use `use round = Temporary.Open()` or
`use round = Temporary.Open(arena)` for [local calculations](../docs/memory/temporary/temporary-scopes-newer.md#count-the-digits-of-a-large-number).
Keep the `bigint` results inside the round. A comparison or a digit count
can leave it. Create long-lived integers before opening the scope.

## Enums and multicast delegates

Use `Enum.Parse<Access>("Read")`, `Enum.GetNames<Access>()`, `string value`
or `value.ToString()` with a concrete enum. To run two handlers in order,
use `Delegate.Combine(first, last) :?> Action<int>` and invoke the result.
`Delegate.Remove` removes the last matching handler or group of handlers.
The [F# example](../sdk/test/fixtures/fsenumevents/Program.fs) also checks
flags and unsigned ordering of signed constants.

Handlers can take `byref<'T>`, `outref<'T>` and `inref<'T>` parameters.
Each handler receives the same storage. A change made through `byref` is
visible to the next handler, even through an `inref` to the same variable.
The last handler supplies the return value and the final `outref` value.

The native SDK reads the compiled F# entry assembly and registers enum
names and typed invokers at module initialization. Keep the concrete
delegate type visible in the method that combines or removes handlers,
for example by casting the result. Calls only in a referenced library,
open generic types, by-reference returns and pointer signatures are outside
this pass. The C64, Commander X16 and microcontroller builds omit module
initializers. On .NET the same source uses the runtime's own APIs.

## Build-time quotations

Set `ZeroQuotations="true"` on a trusted F# `Compile` item to enable
[typed quotations and splices](../docs/fsharp/fsharp-features.md#compile-quotations-at-build-time).
Before shape generation, `ZeroQuotations.targets` runs the SDK's F# compiler
service tool on the file. It evaluates marked expressions with the host's
FSharp.Core, then passes the generated source to fsc in the original order.
The target's FSharp.Core needs no quotation types.

Run `sdk/test/run.sh fsharp_quotations fsharp_quotations_c64` to check the
generated functions. In the resulting `sdk/test/work/fsquotations-c64` project,
`dotnet build -c Release -p:ZeroProve=true -p:ZeroTarget=c64` checks the
arithmetic and scope contracts for the generated code.

## How a program is built

1. fsc compiles the project against `ref/fsharp/` (zerocore as `System.Runtime.dll`, the shim, FSharp.Core) and `ref/` (`lib/`, with FSharp.Printf and FSharp.Control next to it), as C# projects compile against zerocore.
2. The SDK reads the entry point from the IL (an `[<EntryPoint>]` function, or the `main@` fsc makes for top-level code) and writes a C# `Main` that calls it through `[UnsafeAccessor]`. For a native library it writes a C# export for each `[<UnmanagedCallersOnly(EntryPoint = ...)>]` F# function instead.
3. bflat compiles that C# with the F# IL, FSharp.Core and the libraries as references, into one native program, as for C#.

WebAssembly (`ZeroTarget=wasm`) skips steps 2 and 3. NativeAOT-LLVM takes the executable
assembly from fsc directly. For a page module (`ZeroWasmModule=page`), it looks in that
assembly for `[<UnmanagedCallersOnly(EntryPoint = ...)>]` exports. A C# entry wrapper
would put the F# callbacks in a referenced assembly and leave them out of the module.
`sdk/test/run.sh fsharp_wasm` runs both F# entry point forms under wasmtime and checks
`samples/ZeroCounter.fs` with the same DOM tests as the C# counter when Node is available.

A C# zero project can reference an F# zero library through a project or a NuGet
package. When a resolved library references FSharp.Core, the SDK supplies zero's
F# assemblies to the C# compiler, bflat and NativeAOT-LLVM. This also lets C#
call functions that return F# types such as `option<int>`.

## Find missing FSharp.Core APIs

The SDK workflow uploads `fsharp-api.txt` as the `fsharp-api` artifact.
To compare a local payload with the SDK that runs F# Interactive, run

```bash
./build.sh --sdk-payload sdk/ZeroCSharp.Sdk/payload
ref=sdk/ZeroCSharp.Sdk/payload/ref
dotnet fsi fsharp/check/ApiReport.fsx "$ref/fsharp" "$ref" > fsharp-api.txt
```

[ApiReport.fsx](check/ApiReport.fsx) reads public F# names from FSharp.Core,
FSharp.Control and FSharp.Printf. It skips compiler-generated members and
helpers hidden by `CompilerMessage`. Each section lists missing names once
in the count and shows every missing overload. For an existing name, compare
the unmatched `SDK` signatures with the available `zero` signatures. For
example, a missing optional timeout shows up even if the method exists.

The comparison checks parameter and return types, currying, instance versus
static members, and optional argument names. It ignores generic parameter
names, constraints, nullability and required argument names.
[TyparOrder.fsx](check/TyparOrder.fsx) checks explicit type argument order
during the build. Gaps in the report do not fail CI. Compile and run the
same example against both libraries to check whether a difference affects
callers or changes the result.

## Module tables and build-time initialization

F# module arrays do **not** universally run at startup. In an optimized
build, a plain `let table = [| ... |]` of bytes or integers can fold: fsc
stores the array in `<StartupCode$assembly>.$File`, whose constructor writes
its own field, and ILC can store that array as frozen data. The SDK's
`fstables` test checks this case. There is no IL rewrite here.

What prevents folding is the rest of the initialization:

- A type's `static let` uses a constructor that writes the file startup
  class's `init@` guard. ILC rejects that with **Store into other static**.
- All a file's module initializers share its startup constructor. A native
  call (such as printing), a computed value ILC cannot interpret, or an array
  of references can prevent that constructor from folding, including the
  constant tables in it.
- Unoptimized native builds do not preinitialize statics. NativeAOT-LLVM
  always optimizes the C64 and microcontroller builds, including Debug.

**ZERO017** is an error only for types explicitly marked `[<Comptime>]`.
It already covers F# type statics and reports the `init@` barrier with
ILC's reason; it does not automatically report unannotated module arrays.
Marking the public module is not a way to check its table: the field is in
the generated startup class, not the public module.

**ZERO024** warns about constant module array literals of **64 elements or
more** when compiler output or the linked program shows their startup
constructor could not fold. It names the binding and its source location.
A constant array in a class's `static let` gets its own message: it can't
fold in any file, so the fix is a module-level `let` or a C# span.
Folded tables, smaller arrays, function-local arrays, and computed arrays
are not reported. The check recognizes RVA literals and direct constant
element stores, not arbitrary initializer code. It runs with the native
build's ZERO017 check, not on .NET or unoptimized native builds.
`WarningsAsErrors=ZERO024` makes it an error; `NoWarn=ZERO024` suppresses it.
It is checked again on incremental builds, without recompiling the program.
By default it reports only tables in the project being compiled. To inspect
linked F# libraries too, set `ZeroCheckReferencedTables=true` in the consuming
project. This also works for a C# program. On bflat targets the SDK saves the
compiler log alongside the map so incremental warnings retain ILC's reason.

The simplest fix is to move the table to a file of its own that holds only
constant numeric arrays: that file's startup constructor then folds, whatever
the other files do at startup (the module keeps a constructor that only sets
the file's `init@` guard; the array is frozen data). `fstables` checks this
too.

Or, for a read-only numeric table, put the finished data in a C# zero library as
a literal property, for example
`static ReadOnlySpan<byte> Table => [1, 2, 3];`, and index `Tables.Table.[i]`
from F#. That has no static constructor or array allocation. Merely wrapping
an F# array in `ReadOnlySpan<byte>` does not remove its initialization.
For strings, generate UTF-8 data and numeric offsets instead; a
`ReadOnlySpan<string>` literal still needs an array of references.

### C64 comparison

`sdk/test/fixtures/fstables/` contains the same 256-byte table in F#, in an
F# file of its own (`TableFile=true`), and as a C# span property. Each
version sums every element; the lookup is marked `NoInlining` so it remains
in the native program. `TableEffect=true` adds the same startup write to
each, which keeps the F# array in `Program.fs` from folding.

Run `sdk/test/run.sh fsharp_tables_c64` to build the C64 versions. The test
prints their `.prg` sizes, requires the other two to be smaller than the
array that doesn't fold, and checks the ELF symbol tables for the lookup.
Measured on 2026-12-08: the F# array that doesn't fold makes a 19,933-byte
program, the C# span 13,473 bytes, and the F# array in a file of its own
13,773 bytes. The warning itself changes no program size: the saving comes
from moving the data.

## Why it's done this way

- fsc takes framework types only from assemblies on its list of system assembly names. The shim is named `System.Runtime.Extensions` for that reason. The build also compiles a C# caller of an F# function returning a pair with both framework references present.
- With `--targetprofile:netcore`, fsc finds its primary assembly by the file name `System.Runtime.dll`, and the IL it writes refers to that assembly's own name, `System.Private.CoreLib`, which bflat finds. Without it fsc silently uses the machine's .NET.
- zerocore's metadata version string is empty. fsc copies it and then writes ECMA-335 1.x metadata tables, which bflat misreads ("Failed to load type ... FSharpList`1<!0>"). `--metadataversion:v4.0.30319` fixes it.
- `--reflectionfree`: records and unions get no `ToString` through `sprintf`.
- bflat names the assembly it compiles after its output file, so the C# `Main` is compiled to a file in `obj/` and the program is copied out: under the program's name it would clash with the F# assembly.
- fsc takes a type as supporting comparison (`'T: comparison`) when it implements the non-generic `IComparable`, so zerocore's numbers and strings implement it.
- `Seq` functions take arrays and strings as `seq<'T>`, so zerocore's arrays (through `Array<T>`) and strings implement `IEnumerable<T>`.
- printf is a library of its own: with its overloads inside FSharp.Core, fsc 10 crashes on a user's `let inline log fmt = printfn fmt`. Each argument count has its own overload, chosen by the format's argument types, so the compiler builds a printf call's curried function at compile time without reflection.
- fsc treats `abs` (and the other operators it knows) on `decimal` as built in, and expects FSharp.Core's definition to have a `when ^T : decimal` case: without one, compiling `abs 1.5M` never finishes.
- The core has no signature files, so each public function declares its type parameters (`let zeroCreate<'T> (count: int)`), in the standard FSharp.Core's order: otherwise a call with type arguments (`Array.zeroCreate<int> 3`) warns FS0686, which the standard one, whose `.fsi` files declare them, doesn't. `fsc --allsigs` can't make the signature files instead: what it writes doesn't compile back. `build-core.sh` checks the calls in `check/TypeArgs.fs` and the order (`check/TyparOrder.fsx`).
- Functions that order by `compare` (`sort`, `sortBy`, `sortInPlace`, ...) are inline, so `compare` is the type's own at the call site: out of line it is F#'s structural comparison for every type, 22 KB on the C64.
- Inside FSharp.Core, an inline function's `:?>` and a `seq { }` make fsc fail with "Undefined value" (FS0971); the core uses `castclass` and the `Seq` functions there. User code isn't affected.
- F# compilers after SDK 10.0.402 generate a `ToString` for every record and union under `--reflectionfree`, built from `Operators.box` and `Operators.string`. `core.fs` comes before `ops.fs` defines `Operators`, so its records and unions (`Choice`, `Ref`, `Option`, `Result`, `ValueOption`, `list`) write their own; otherwise those compilers fail with "did not contain ... 'Operators'". Any F# compiler from SDK 10 on builds this FSharp.Core.
