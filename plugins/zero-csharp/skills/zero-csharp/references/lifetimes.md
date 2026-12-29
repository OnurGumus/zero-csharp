# Lifetimes in native Zero

Trace each reference to its last reader before choosing where to allocate.
An allocation made while building a result may be retained by a collection,
closure or task. Closing a scope frees its objects even if a reader remains.

## One synchronous round

The native SDK checks temporary scopes from 0.27.0. For a loop that builds
a list, count its items inside the scope and return the count. Keep the
accumulator outside. The lexical C# `using` and F# `use` forms never
copy the result out. F# `temporary { ... }` copies a returned string,
and C# `Temporary.Run` can copy out supported primitive arrays. Repeated
copies into the ordinary heap still accumulate.

With builds newer than SDK 0.28.0, pass `scope.Arena` to synchronous
helpers that need the round's arena. Never retain, reset or destroy the
borrowed handle. To reuse caller-owned storage, use `Temporary.Open(arena)`
or `Temporary.Run(arena, body)`. The latter copies out a string or supported
array created in the round and preserves the identity of existing inputs.

Native SDK builds after 0.27.0 can check common string operations
inside a synchronous scope, including `Trim()`, `ToUpper()`, `Substring`,
`Replace` and `Split`. Keep the split array and its elements local.
`Console.Write` and `WriteLine` can consume strings and scalar values
directly. C# console interpolation can also write string and built-in
numeric values. Keep custom formatters, object overloads and composite
formatting outside the scope because they can call user code.

SDK 0.29.0 also checks `Console.ReadLine()`, new strings added to a list of
the same scope, `foreach` over a list, a scope inside such a loop, and
`try`, `catch` and `finally` beside the scope. In F#, `printf`, `printfn`
and `sprintf` work with numbers, strings, `bool`, `char` and `decimal`, but
not with records or options. SDK 0.28.0 can accept a `finally` that stores
temporary data in an older object after a throw, so prefer 0.29.0 or later.

- **ZERO035** indicates a possible escape or use after disposal. Look for
  stores in outer objects, callbacks, static fields and returned values.
- **ZERO036** means the checker couldn't verify the operation. Move opaque
  calls outside. `LogInformation` and the like of ZeroCSharp.Extensions.Logging
  may stay, with up to six values that are text, numbers, dates or enums. With F# optimization off, a retained builder
  closure may allocate before the scope opens. Use lexical `use`.
- Start tasks and fibers outside. Pass a scalar or data live for the whole
  job. A worker can open a scope in a synchronous helper and close it
  before waiting. Disposal doesn't join workers.

Read `docs/memory/temporary/temporary-scopes.md` and the C# and F# fixtures
in `sdk/test/fixtures/cstemporary/` and `sdk/test/fixtures/fstemporary/`.
Direct bflat builds and `ZeroTarget=dotnet` omit the native SDK lifetime check.

## A request that suspends

On a native target with fibers, SDK 0.27.0 offers experimental
`Temporary.AsyncHandler`. Prepare a handler per concurrent slot outside
the loop. Use a static C# method or a noncapturing F# task function
with integer input and result. Consume `handler.RunAsync(id)` exactly
once with `await` or `let!` on the owning thread before reusing that slot.

The checked subset includes local integer lists, `Task.Yield()` and
static read-only `TaskCompletionSource<int>` gates. For a finite timer
in a handler or registered child, check that the SDK includes
`Temporary.Delay` (added after 0.27.0). Use `await Temporary.Delay(10);`
or `do! Temporary.Delay(10)` for ten milliseconds. Each await starts a
timer. Request cancellation waits for it to finish. The checker rejects
`Task.Delay`, manual callback registration, detached tasks, threads and fibers.

On native SDK builds with checked async file support (after 0.27.0),
handlers can use the string and console operations above across waits.
Directly await `File.ReadAllTextAsync`, `ReadAllBytesAsync`, `WriteAllTextAsync`,
`AppendAllTextAsync` and the byte-array overload of `WriteAllBytesAsync`.
Use `let!` for F# reads and `do!` for writes. Keep the strings and arrays in
the handler. Saving a task for later or dropping it fails with ZERO036.

For registered children prepare
parent and child functions together and call `group.Run(id)`. Children
have separate arenas on the same scheduler thread. Keep child tasks
inside the group. A fault or cancellation still waits for every child.
A stuck child holds the group open.

In F#, check the caller too. Verified integer `for` and `while` loops
in the native entry assembly with reflection off can reclaim the caller's
`let!` continuations per iteration. ZERO037 flags recognized loops using
ordinary caller storage. Indirect calls can hide a request. Use
`dotnet build -warnaserror:ZERO037` when bounded caller storage matters.
See `lib/TemporaryAsync.cs` and `sdk/test/run.sh temporary_async temporary_vector`.

## Explicit arenas and ownership

Use an explicit arena for a custom lifetime or capacity. Review every
store and the order of resets. `OpenObjectScope()` requires manual review.
F# uses `arena frame { ... }` and `unativeint` capacities such as `4096un`.
For arena collections call `Create(arena)`. A default `ArenaList<T>`
has no backing storage. Check `Add` for failure.

With SDK 0.27.0, `[Owned]` transfers access, `[Borrowed]` lends read access
and `[BorrowedMut]` lends exclusive write access. A move leaves the object
in its original storage. Use `[CheckOwnership]` on unmarked callers and
`[NoEscape]` for lifetimes. Verify with a matching DotNetProve build.
See `docs/errors/prove/check-ownership.md` and
`python3 scripts/prove/ownership/check.py`. Inspect individual verdicts
for both widths and both F# optimization modes. Report skips as unresolved.

## Measure reuse

Compare two equal batches after warm-up with normal pooling. Measure
`GC.GetTotalAllocatedBytes()` for heap growth and peak process memory
with `/usr/bin/time -l` on macOS or `/usr/bin/time -v` on Linux.
For async work, track `Temporary.AsyncHandler.ArenasCreated` and idle
`RetainedCapacity`. Once drained, each handler should have zero
`Outstanding` and `LiveCapacity`. Use debug checks and guard pages
in a separate run because they disable reuse. See
`docs/memory/checks/test-memory-usage.md` and `docs/memory/checks/catch-arena-mistakes.md`.
