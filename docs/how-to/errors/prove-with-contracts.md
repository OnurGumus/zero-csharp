---
title: State and prove contracts
index: 5
---

# State and prove contracts

Tests and fuzzing try a sample of inputs. A bit trick, an overflow check or a bounds check that is
wrong for one input in four billion passes them all, and the code paths that only the C64, DOS or
WebAssembly take are never tried on the machine you test on. What you want to know is whether there
is *any* input that breaks the code.

.NET had an answer once. Code Contracts let a method say what it needs (`Contract.Requires`) and what
it promises (`Contract.Ensures`), and its static checker, `cccheck`, tried to prove those for every
input. The tools stopped with .NET Framework; the `System.Diagnostics.Contracts` API is still in
.NET 11. Here the same API is in zerocore. The repository uses
[DotNetProve](https://github.com/OnurGumus/DotNetProve) to read the compiled IL, turn it into
a formula and ask Z3 for an input that breaks the contract. When there is one, it names it.

```text
  tests and fuzzing                     scripts/prove
  -----------------                     -------------
  run the code on inputs   ---------->  turn the IL into a formula over
  someone picked: a sample              all inputs at once, and ask Z3:
                                        "is there an input where this fails?"
  passes, or names a                    "proved", or names the input,
  failing input it tried                e.g. v = 2147483648 (0x80000000)
```

The `Contract` API comes with SDK 0.22.0. The repository's
[`check.sh` script](#run-it) builds the prover separately.

## Write a contract

A contract sits at the top of a method, before the code it describes. This chain is from the
prover's own specs: a rate exists for levels 3 to 5, and every caller must make sure it passes one.

```csharp no-sample
using System.Diagnostics.Contracts;

static class Rates
{
    // Levels 3, 4 and 5 have a rate.
    static int RateFor(int level)
    {
        Contract.Requires(level >= 3 && level <= 5);
        Contract.Ensures(Contract.Result<int>() >= 30
            && Contract.Result<int>() <= 50);
        return level * 10;
    }

    // Reads the input: checks it before it reaches RateFor.
    static int Parse(int input)
    {
        Contract.Ensures(Contract.Result<int>() == 0
            || Contract.Result<int>() >= 30);
        if (input < 3 || input > 5)
            return 0;
        return RateFor(input);
    }
}
```

The calls are .NET's, with .NET's meaning:

| Call | Says |
|---|---|
| `Contract.Requires(c)` | the caller must make `c` true before the call |
| `Contract.Ensures(c)` | the method makes `c` true when it returns |
| `Contract.Result<T>()` | in an `Ensures`, the value the method returns |
| `Contract.OldValue(x)` | in an `Ensures`, `x` as it was when the method started |
| `Contract.Assert(c)` | `c` is true here |
| `Contract.Assume(c)` | take `c` as true here (the checker doesn't try to prove it) |
| `Contract.ForAll`, `Exists` | a condition over a range or a collection |
| `Invariant`, `EnsuresOnThrow`, `ValueAtReturn`, `EndContractBlock`, `[Pure]`, `[ContractClass]` | there, as in .NET |

`ContractFailureKind` and the contract attributes are there too. The `ContractFailed` event,
`ContractFailedEventArgs` and `ContractHelper` aren't: only code the old rewriter wrote called them.

## What a contract does when the program runs

Every check is `[Conditional("CONTRACTS_FULL")]`, as in .NET, and `Assert` and `Assume` also
`[Conditional("DEBUG")]`. Where the symbol isn't defined, the compiler drops the calls with their
arguments, so a contract costs the program nothing. C# and F# both honour this. Define
`CONTRACTS_FULL` in the build the prover reads, not in the program you ship.

Where it is defined, the two differ:

| | .NET 11 | here |
|---|---|---|
| `Requires`, `Assert`, `Assume` | `Requires` ends the process, true or not, unless the old Code Contracts rewriter ran; `Assert` and `Assume` check the condition | check the condition; false stops the program, as `Debug.Assert` does |
| `Ensures`, `Invariant`, `EnsuresOnThrow` | end the process, true or not, without the rewriter | check nothing at run time; only the prover reads them |
| `Result`, `OldValue`, `ValueAtReturn` | `default(T)` | `default(T)` |
| `Requires<TException>` | not conditional: ends the process in every build | a compile error (`CS0619`) |
| `ForAll`, `Exists` | ordinary methods | the same, with .NET's exceptions and messages |

A false `Requires` stops the program with the expression, your message and where it was, as
`samples/Guards.cs` checks:

```text
Contract.Requires failed: count > 0: the queue is empty
  in ContractRequires at Guards.cs:877
```

Two things follow from the table. An `Ensures` that dereferences the result, such as
`Contract.Result<string>().Length`, fails on null at run time where `CONTRACTS_FULL` is defined,
since `Result` is `default`: keep such an `Ensures` to values, or define the symbol only for the
prover. And `Contract.Requires<ArgumentException>(...)`, which would end every .NET run, doesn't
build: use `Contract.Requires`, or check and throw yourself. A program built for .NET
(`ZeroTarget=dotnet`) compiles against .NET's own `Contract` and gets .NET's behaviour; see
[Build for .NET](../platforms/build-for-dotnet.html).

`lib/` and zerocore are compiled once, without `CONTRACTS_FULL`, so a contract inside them never
runs, not even in your program's Debug build. They keep their own checks, which stop the program
whatever the build; a `Requires` there only adds something to prove.

## Prove a property for every input

The prover's unit is a spec: a static method marked `[Prove]` that returns `bool`. The prover runs
the method's IL, and the IL of everything it calls, on symbolic arguments that stand for every
value at once, and asks Z3 for arguments that make it:

- return `false`;
- fail a `Debug.Assert` or a `Contract.Assert`, in the spec or in anything it calls;
- throw, or call `Environment.FailFast`;
- divide by zero, or divide `MinValue` by -1;
- shift by the width of the type or more;
- index or slice a span or an array out of range;
- read or write outside the memory a ref points into, including through `Unsafe.Add`,
  `Unsafe.ReadUnaligned` and `MemoryMarshal.GetReference`, which nothing checks at run time.

This one says that `BinaryPrimitives.WriteInt32BigEndian` writes exactly four bytes, for every span
long enough and every value, and nothing outside the span:

<!-- sample: scripts/prove/specs/Specs.cs prove-write -->
```csharp
// Writes exactly the four bytes, for every span that has room: no write
// outside the span (Store is an unchecked Unsafe.WriteUnaligned).
[Prove]
static bool WriteInt32BigEndian(Span<byte> s, int v)
{
    Prove.Assume(s.Length >= 4);
    BinaryPrimitives.WriteInt32BigEndian(s, v);
    return BigEndian32(s) == v;
}
```

`BigEndian32` is the reference, written the plain way, a byte at a time. That is the pattern: the
plain version is the specification, and the clever one is what gets proved against it.

`Prove.Assume(c)` limits the inputs, as a precondition: here, spans of four bytes or more. A span
argument is any length and any contents, in memory of its own. A loop is unrolled, so a spec with a
loop over a span bounds the length with `Prove.UpTo(span.Length, n)`, and the result then says
"proved for spans up to n items": nothing longer is proved. Each instruction of a spec can run
160 times at most; a loop that runs on past that is reported.

A method marked `[ProveFails]` must fail instead, and with a reason, for that reason. These keep the
prover honest: a mistake planted on purpose that the prover stops finding means the prover broke.
A reason that starts with `skipped:`, such as `[ProveFails("skipped: a type test (Car)")]`, marks
something the prover can't decide: the spec must be skipped for it, and is never proved.

<!-- sample: scripts/prove/specs/Specs.cs prove-fails -->
```csharp
[ProveFails("calls FailFast")]
static bool WriteInt32BigEndianTooShort(Span<byte> s, int v)
{
    Prove.Assume(s.Length < 4);
    BinaryPrimitives.WriteInt32BigEndian(s, v);
    return true;
}
```

`[Prove]`, `[ProveFails]` and `Prove` are declared in the specs file itself; the prover knows them
by name.

### What a result looks like

Each spec gets one line per native integer width it is proved for, 32 and 64 bits on the host:

```text
ok   WriteInt32BigEndian (nint 32): proved [458 ms]
ok   WriteInt32BigEndian (nint 64): proved [41 ms]
```

Had the second spec above been marked `[Prove]` instead of `[ProveFails]`, its lines would name
the failure and the inputs that cause it:

```text
FAIL WriteInt32BigEndianTooShort (nint 32): calls FailFast at System.Buffers.Binary.BinaryPrimitives::TooShort IL_0005 when v = 0 (0x0), s = 0 items [] [3426 ms]
```

The problem is one of the list above in words ("returns false", "writes outside its memory",
"breaks the Requires of Rates::RateFor"), at the method and IL offset where it happens. The inputs
are the counterexample: a number as `v = 2147483648 (0x80000000)`, a span as its length and first
bytes, `s = 3 items [00 7F 00]`, an object as its fields, an enum by its name. A `[ProveFails]` spec
that fails as it should prints `ok` and "fails, as it must:" before the problem.

## Contracts across calls

A method with `Requires` or `Ensures` is proved on its own, the way Code Contracts' checker did:
its `Requires` are assumed at the start, and each return must make its `Ensures` true. Its callers
never see its body. At a call:

- its `Requires` must follow from what the caller knows, or the caller fails with "breaks the
  Requires of X";
- after the call, its `Ensures` are all the caller learns. Memory the method could write is
  forgotten, unless the method and everything it calls write none.

So a requirement moves up the calls until it reaches the code that reads the input. In the chain
above, `Parse` checks the range before it calls `RateFor`, and is proved. A version that forgets
the check fails, and so does one that checks one too far:

```csharp no-sample
// Forgets the check: input 6 reaches RateFor.
[ProveFails("breaks the Requires of Rates::RateFor")]
static int ParseUnchecked(int input)
{
    Contract.Ensures(Contract.Result<int>() >= 0);
    return RateFor(input);
}

// Promises more than RateFor does: RateFor(5) is 50. Only RateFor's
// contract is known here, not its body.
[ProveFails("breaks its Ensures")]
static int Discounted(int level)
{
    Contract.Requires(level >= 3 && level <= 5);
    Contract.Ensures(Contract.Result<int>() <= 40);
    return RateFor(level);
}
```

Because a contract stands in for the body, a caller's proof is only as good as the contract. The
prover proves every contract a proof relied on, and a proof that relied on one that fails is
reported as "relies on the contract of X", not as proved. Give a method the `Ensures` its callers
need, often the exact result (`Contract.Result<int>() == ...`).

The prover checks `Contract.Assert` and assumes `Contract.Assume`. In a contract block both
apply on entry, as `Requires` does. A proof that reaches an unsupported contract member
reports the reason it was skipped.

## Objects, arrays, records and null

Arrays of numbers are proved as spans are, and `new T[n]` is checked against a negative `n`. A
struct is its bytes, and an object is memory of its own with its fields in order, so records work,
C#'s and F#'s. An instance call is followed when nothing can override the method (not virtual, or
sealed).

A caller that uses a method's contract keeps what it knew of memory only when nothing the method
runs writes memory. A virtual call counts as a write, unless nothing can override it or every
override of a closed hierarchy (see below) reads only. A record's `o != null` is a null test,
and doesn't count as a write when the record's fields are numbers, enums or strings.

`Contract.OldValue` lets an `Ensures` speak of a field before and after:

```csharp no-sample
sealed class Account
{
    public int Balance;
    public int Limit;  // how far below zero it may go

    public void Withdraw(int amount)
    {
        Contract.Requires(amount > 0);
        Contract.Requires(Limit >= 0 && Balance >= -Limit);
        Contract.Requires(amount <= (long)Balance + Limit);
        Contract.Ensures(Balance == Contract.OldValue(Balance) - amount);
        Contract.Ensures(Limit == Contract.OldValue(Limit));
        Contract.Ensures(Balance >= -Limit);
        Balance -= amount;
    }
}
```

The `(long)` is there because the first version didn't have it: with `amount <= Balance + Limit` in
`int`, the sum overflows for an account near `int.MaxValue`, and a caller that checks
`rent <= a.Balance` before withdrawing still breaks the `Requires`. The prover found that with a
concrete account; the fixed version is proved.

An array or object argument can be null, so using one (a field, its length, an element, a call on
it) fails with "... of null" unless the code or a `Requires` rules null out (`o != null`,
`o is null`); the path that checked goes on knowing it. `this` is never null, so a call on an
argument that may be null fails at the call ("calls Add of null"). A null array turned into a span
is an empty span.

### Objects that hold objects

A field can hold another object: a list's `Next`, an order's customer. Reading one gives null, an
object the proof already knows (an input, one it read before, one the code made and stored), or one
it hasn't seen yet. Code that needs to know which (a field read, a type test, a virtual call) is
proved for each. So the prover finds the case a test rarely builds, a link that points back at its
own node:

```csharp no-sample
sealed class Link { public int Value; public Link Next; }

[ProveFails("returns false")]   // when a.Next is a itself
static bool WriteThroughNext(Link a)
{
    if (a == null || a.Next == null)
        return true;
    a.Value = 1;
    a.Next.Value = 2;
    return a.Value == 1;
}
```

The counterexample names the objects: `a = { Value = 0, Next = a }`. One the proof met in a field is
shown by its type and a number, `Link#1 = { Value = 0, Next = null }`.

At most 4 objects of a type that the code didn't make are modelled. A path that needs a 5th fails
with "reaches more Link objects than the 4 modelled". Nothing passes because of the limit, but a
proof that walks a list it was given fails, because the list can be longer than that, or go round
in a circle.

A hierarchy is closed when only its own assembly can derive from it: the type isn't visible
outside it, or it has no public or protected constructor, and every class in it is sealed or
closed too. An argument or a field of a closed type is one of its classes that aren't abstract, or
null. Type tests (`is`, `as`, casts, F#'s `:?` and `:?>`) and virtual calls are then answered for
each: the override of the object's own class runs, and a cast that can fail fails ("casts a Rect
to Square"). A method with a contract can return an object; its callers learn what its `Ensures`
say about it, not which object it is.

An open hierarchy can have classes in assemblies the proof doesn't read. A type test or a virtual
call that depends on the object's real class is skipped there.

With zerocore, the prover can also follow a call through an internal interface when it knows
all the implementations. Public interfaces stay open. On .NET, dynamic casts and COM can
supply implementations at runtime, so even internal interfaces stay open.

## In F#

The same contracts work from F#: `[Conditional]` applies to F# calls too. The prover's F# specs
define small inline wrappers, such as `let inline requires c = Contract.Requires c`, to keep the
code short; being inline, they put the `Contract` call itself in the caller, so it is still dropped
without `CONTRACTS_FULL`.

The prover reads F#'s IL as it reads C#'s. In an F# assembly, arguments of F# types and arrays are
taken as not null, since F# can't make them null (but with `Unchecked.defaultof`); a class marked
`[<AllowNullLiteral>]` can be. A record field of an F# type isn't null either.

## What it can't prove

- **Unsupported operations.** These include arrays of objects and virtual calls that need an
  unknown implementation. See [DotNetProve's support guide](https://github.com/OnurGumus/DotNetProve/blob/main/docs/support.md)
  for the limits on strings, arrays, floating point and other types.
- **Linked data passed in.** At most 4 objects of a type are modelled (above), so walking a list a
  proof is given fails.
- **Long loops.** Loops are unrolled up to 160 visits of each instruction, and loops over a span
  need `Prove.UpTo`: what is proved for spans up to 9 items says nothing about longer ones.
- **Hardware paths.** `IsSupported` of every hardware intrinsic is taken as false: what is proved is
  the software path, the one the 8-, 16- and 32-bit targets run, not the `popcnt` the host uses.
- **The rest of the program.** Only what a spec or a contract reaches is proved, and only against
  what it says. A contract that says too little proves too little.

## Check for exceptions with `NoThrow`

The Zero SDK supplies `[NoThrow]` for C# methods and constructors and
`[<NoThrow>]` for F# functions. Run DotNetProve separately to check that no
modeled exception escapes on inputs allowed by the method's preconditions.
For example, `100 / n` fails at `n = 0`. Returning zero when `n` is zero
makes the division safe for every `int`.

When the prover relies on a helper's contract, mark the helper too. The
prover checks its promise separately. The proof excludes resource exhaustion
and leaves unsupported exception handlers unresolved.

The `dotnet` target can prove that a C# `catch` or F# `with` handler
handles a modeled exception. Native Zero [does not run ordinary catch
handlers](recover-from-errors.html), so DotNetProve skips these checks
on ZeroCore. A proof on `dotnet` alone leaves native recovery unverified.

The pinned DotNetProve 0.1.3 tool ignores `NoThrow`, `Throws` and `MustThrow`.
Set `DOTNET_PROVE_DLL` to a build that supports them before running the
examples below.

### Check recovery with `Catch.Run`

With a prover build that understands [synchronous recovery](recover-from-errors.html),
you can check code that catches an exception and returns a fallback. For
example, `Catch.Run(() => 100 / divisor, out int result)` returns null on
success. On a target that supports recovery, a zero divisor gives a
`DivideByZeroException` and sets `result` to zero. If you use the `ref`
overload, changes made before a throw survive.

Use `NoThrow` to check whether an exception escapes. Check the fallback
value separately in a [Boolean spec](https://github.com/OnurGumus/DotNetProve/blob/main/docs/specs.md#recovering-with-zero-catchrun).
Throwing the returned error again makes it visible to the caller.

Run the proof on each target. On WebAssembly, SDK 0.25.0 and earlier
end the program when the callback throws. The repository build supports
[recovery](recover-from-errors.html) on hosts with WebAssembly exception
handling. The prover reads this capability from the selected core library.
Raw WebAssembly traps still escape.
The prover leaves potential processor faults on UEFI unresolved. It
requires a known synchronous callback and scalar state or results.
The check leaves deferred cleanup unresolved.

### Check recovery with `Catch.RunAsync`

Use a [Boolean task spec](https://github.com/OnurGumus/DotNetProve/blob/main/docs/specs.md#awaiting-zero-catchrunasync)
and await `Catch.RunAsync` directly. Check both a callback that throws
before returning a task and one that throws after `Task.Yield()`.
The prover follows a single chain of known tasks in C# or Zero F#.
A synchronous wrapper that reads the result immediately can also check
whether throwing the returned error again violates `NoThrow`.

A completed task can succeed on WebAssembly. A callback that needs to
suspend fails at the first suspension, even if its next step would return
normally.

For [cancellation](https://github.com/OnurGumus/DotNetProve/blob/main/docs/specs.md#checking-cancellation),
pass a Boolean input to `new CancellationToken(cancel)` and check both
outcomes of `ThrowIfCancellationRequested()`. A requested token throws
`OperationCanceledException`.

Returning `Task.FromCanceled(new CancellationToken(true))` from the
callback lets `Catch.RunAsync` read a `TaskCanceledException` even on
WebAssembly. Awaiting that task inside the callback throws, so recovery
requires a runtime that supports it. Use the exact exception type if a wrapper
rethrows the error. The proof leaves live cancellation sources, timers,
registrations, overlapping tasks and scheduling unresolved.

## Limit the exceptions that can escape

Use `[Throws(typeof(ArgumentNullException))]` in C# or
`[<Throws(typeof<ArgumentNullException>)>]` in F# to permit normal returns and
one exact exception type. Repeat the attribute for each additional type.
DotNetProve executes the guard when checking the list.

Run **DotNetProve: Discover Contracts** in VS Code with a build that supports
exception discovery. For an unannotated method the extension can offer
`NoThrow` or a `Throws` list when the selected targets agree. Review all
the types together. For example, signed integer division can fail on a zero
divisor or when dividing the minimum integer by −1. Select the complete
list to check the edit across the project's targets.

The `InitialExceptions` spec calls `GuardedNames.Initial` with any string,
including null. It permits `ArgumentNullException` for null and
`ArgumentException` for an empty name. The helper returns the first
character for a nonempty name. Removing `ArgumentException` from the list
gives the empty string as a counterexample.

```bash
scripts/prove/check.sh InitialExceptions
```

## Check which exception an invalid input triggers

Use `[MustThrow(typeof(ArgumentNullException))]` in C# or
`[<MustThrow(typeof<ArgumentNullException>)>]` in F# to check that every
allowed input throws exactly that type. A normal return, a different
exception or a call to `FailFast` fails the check. DotNetProve checks
the compiled IL. A native Zero program may terminate on a throw.

The `ClearRejectsNull` spec calls `Array.Clear(null!, index, length)`
with every pair of `int` values. Even a negative index must produce
`ArgumentNullException` because the null check comes first.

```bash
scripts/prove/check.sh ClearRejectsNull
```

## Check the size of a joined path

`Path.Join` allocates one string for up to three parts. The length calculation
must include the separators it inserts and reject lengths that would overflow.
`PathBounds.JoinedLength` requires nonnegative lengths and promises the exact
length or `-1` if the string would be too long. `PathJoinFits` checks two
successive calls against a 64-bit sum for every nonnegative combination of
three `int` lengths and both separator decisions. It also verifies that the
calculation allocates nothing. Both methods carry `[NoThrow]` so the prover
can check for exceptions across the calls.

```bash
scripts/prove/check.sh PathJoinFits
```

## Prove the optional libraries' size checks

A ZIP writer can start at a position supplied by a stream. Adding the next
write's byte count to a position near `long.MaxValue` can wrap to a negative
number and pass a naive upper-bound check. `ZipUncheckedEnd` keeps that
mistake as a counterexample. The writer now compares the position with the
space left before the ZIP64 marker.

The [optional packages](../libraries/optional-libraries.html) keep their size
checks in `*.Contracts.cs`. The proof project compiles those same files with
`CONTRACTS_FULL`. A normal package build drops the contract calls and keeps
the runtime guards.

| Spec | What follows from the contract |
|---|---|
| `ZipPositionFits` | An accepted write ends at a position representable in ZIP32, below the reserved marker. |
| `ConfigurationChildOrder` | Comparing signed numeric section keys gives the correct order, including at the limits of a 32-bit integer. |
| `ConfigurationArgumentSlices` | Given a valid prefix and separator position, the key and value slices stay inside the argument. |
| `LogRecordFits` | Every accepted append leaves room for the closing brace and newline without overflowing the cursor. |
| `LogEscapeRoundTrip` | The encoder rejects invalid offsets or insufficient space for the escape and line ending. Each accepted escape decodes to the original UTF-16 code unit. |
| `CacheAdditionFits` | Admitting a nonnegative entry size cannot overflow the total or exceed the configured limit. |
| `ChunkLengthFits` | Appending two hexadecimal digits to a nonnegative HTTP chunk length gives the exact value or rejects it if it exceeds the remaining budget. |
| `DatabaseTerminatorFits` | A UTF-8 buffer has room for the final zero byte or its size is rejected. |
| `DatabaseColumnFits` | Every accepted ordinal fits the row and advancing it cannot overflow. |
| `DatabaseIsolation` | Every integer isolation value maps to the promised level or a rejection in each provider. |
| `RequestLengthFits` | Appending a decimal digit to a request's Content-Length gives the exact value or rejects it above the configured limit. |
| `HostPortFits` | Each port digit keeps the result in 0–65535 or rejects the input. A non-digit is always rejected. |
| `RequestDeadlineShrinks` | Later reads have no more time left than earlier ones. Once the timeout elapses the remaining time stays at zero. |
| `PipePublicationFits` | A writer advance fits in its segment or is rejected before the addition can wrap. |
| `PipeRetainedBytes` | Advancing a reader retains all bytes published since the read and keeps the examined position within the remaining buffer. |
| `PipeSegmentRecycling` | A recyclable segment is fully consumed and has no reader. A reserved tail stays in the pipe. |
| `PipeOwnership` | Returning the read lease preserves the writer's reservation. Releasing both allows a fully consumed tail to be recycled. |
| `RequestBoundary` | Two reads, the first limited by destination space, leave every buffered byte beyond Content-Length for the next request. |
| `PoolExpiration` | Once a connection expires it stays expired at later timestamps. A zero timeout always expires and an infinite timeout never does. |
| `PoolEligibility` | Reuse requires persistence, valid framing and a known response boundary. |
| `PoolAccounting` | Returning a connection keeps the idle count within capacity. A full pool replaces one entry and a rejected return leaves the count unchanged. |
| `ChunkProgress` | Reading chunk data reduces the bytes remaining or requires a separator. Neither case completes the message. |
| `ChunkBudget` | Two chunks fit exactly when their combined length fits the body budget. Accepted lengths and remaining space sum to the original limit. |
| `ChunkReuse` | A payload read alone cannot enable reuse. A completed upload permits reuse only if the connection is persistent and the server is running. |
| `ChunkRoundTrip` | Decoding one emitted hexadecimal digit recovers the chunk size or rejects it above the remaining budget. Each nonzero size shrinks as digits are emitted. |
| `BufferedRequestFits` | The first body copy uses exactly the smaller of the available bytes and the declared length. Its end fits in the input buffer. |

These proofs check arithmetic and ownership flags in the runtime helpers.
The SDK tests exercise actual buffer lifetimes, pool returns and request
boundaries on a TCP connection.

The [HTTP server](../network/serve-http.html) marks its numeric checks
`[Pure, NoAlloc, NoLock]`. DotNetProve verifies purity and allocation freedom
along with the contracts. The SDK [checks for allocations and waits](check-at-build-time.html)
when packing the library. `RequestLengthUnchecked` requires a counterexample
to the version that multiplies first and checks the result afterwards.

The database specs cover the managed checks. The SDK tests exercise
[transactions](../libraries/databases.html) on separate connections to
verify the behavior of the native engines.

<a id="check-row-lifetimes"></a>

## Check row lifetimes with `NoEscape`

A database reader can allocate a string for each row. If a helper saves the
string in a static field, the field points to freed memory after the row's
object scope closes. Mark the method that opens the scope with **`[NoEscape]`**
and run DotNetProve on the compiled assembly. It follows supported helper calls
without needing a database. The attribute comes with the arena library.
An ordinary SDK build leaves the check to you.

A length can leave the scope directly. To keep a string, call `CopyOut` while
the scope is live. Here `Name(reader)` calls `reader.GetString(0)`. The copy
belongs to the previous allocator, which must outlive the row and use storage
outside the region being freed.

<!-- sample: scripts/prove/rows/Rows.cs row-copy -->
```csharp
[NoEscape]
static string ArenaRowCopy(Arena arena, DbDataReader reader)
{
    // SAFETY: the previous allocator outlives this row.
    unsafe
    {
        using var row = arena.OpenObjectScope();
        return row.CopyOut(Name(reader));
    }
}
```

<div class="fs-alt"></div>

<!-- sample: scripts/prove/rows/Rows.fs row-copy -->
```fsharp no-check reason="compiled against ZeroCSharp.Data and checked with DotNetProve"
[<NoEscape; Safety "Only the copy leaves the row scope">]
let keepCopy (arena: Arena) (reader: DbDataReader) =
    use row = arena.OpenObjectScope()
    row.CopyOut(reader.GetString(0))
```

Run the [row examples](https://github.com/OnurGumus/zero-csharp/blob/master/scripts/prove/rows/Rows.cs)
from the repository root with the .NET 11 SDK. Each command checks both 32-bit and
64-bit native integers.

```bash
PROVE_VARIANTS=host scripts/prove/check.sh ArenaRowLengths
PROVE_VARIANTS=host scripts/prove/check.sh ArenaRowCopy
PROVE_VARIANTS=host scripts/prove/check.sh ArenaRowEscape
PROVE_VARIANTS=fsharp scripts/prove/check.sh keepCopy
```

The length and copy examples must be proved. `ArenaRowEscape` deliberately
passes the row string to `Retain`, which saves it in a static field. The script succeeds only if the
checker identifies that store on both widths.

For your own assembly, run the following from `scripts/prove`. Replace the paths
and method name with yours. Supply implementation assemblies from the same
build, adding `--ref` for each library containing a helper.

```bash
dotnet tool restore
dotnet tool run dotnet-prove -- --corelib /path/to/System.Private.CoreLib.dll \
    --ref /path/to/BflatLib.dll --only ArenaRowCopy /path/to/YourLibrary.dll
```

- **Proved** covers modeled references on normal paths. It allows allocations
  inside the scope. [NoAlloc](check-at-build-time.html) checks a different
  requirement.
- **Possible escape or use after disposal** means a path may return, store or
  use a reference beyond its lifetime. Inspect the named method. The check
  conservatively rejects field and array stores even when the destination
  is also short-lived.
- **Skipped** leaves the method unverified. Missing helper bodies, nested
  scopes and async state machines can prevent analysis.

Keep the unsafe block and [runtime checks](../memory/catch-arena-mistakes.html).
The proof relies on the [modeled APIs](https://github.com/OnurGumus/DotNetProve/blob/main/docs/specs.md#checking-arena-lifetimes)
and excludes exception paths and native buffering.

## Run it

```bash
scripts/prove/check.sh                       # every spec, every build
PROVE_VARIANTS=host scripts/prove/check.sh WriteInt32BigEndian
PROVE_VARIANTS=host scripts/prove/check.sh ChunkLengthFits
PROVE_VARIANTS=host scripts/prove/check.sh BufferedRequestFits
PROVE_VARIANTS=host scripts/prove/check.sh PipeRetainedBytes
```

Use the .NET 11 SDK. The script restores [DotNetProve 0.1.3](https://www.nuget.org/packages/DotNetProve/0.1.3)
from NuGet using `scripts/prove/.config/dotnet-tools.json`. Local runs and CI use the
same version. The Windows, macOS and Linux packages for x64 and Arm64 include Z3.
You can run the checks without a global tool installation or a DotNetProve checkout.

To try a local build, set `DOTNET_PROVE_DLL` to the path of its `DotNetProve.dll`.
This skips the tool restore. For a build without a bundled solver, put `z3` on
`PATH` or set `Z3` to its path. `Z3` also overrides the bundled solver.

zerocore is built once per way
`build.sh` builds it, because the fallbacks live under `#if WASM`, `C64` and the rest: `host` (with
32- and 64-bit native integers), `llp64`, `wasm`, `dos`, `c64`, `arm`, `cx16`, and `fsharp` for the
F# specs. `PROVE_VARIANTS` picks some of them, a spec name as the argument picks one spec (and the
contracts it relies on), and `PROVE_TIMEOUT` sets the seconds Z3 gets per question (300 by default;
out of time counts as a failure). An unexpected failure or skip exits with code 1.

CI runs the same script for each variant. Add your own specs to `scripts/prove/specs/` (C#)
or `scripts/prove/specs-fs/` (F#). The script builds them against zerocore with
`CONTRACTS_FULL` defined. It selects the target's zerocore with `--corelib`, supplies
the F# dependencies with `--ref` and uses `--no-neighbours` to keep unrelated assemblies
out of the proof.

For the checks that run in every build, without Z3, see
[Let the build check your code](check-at-build-time.html).
