---
title: State and prove contracts
index: 5
---

# State and prove contracts

An account has a limit of 100. Depositing 50 into an empty account works.
Now try the same deposit when the balance is 80. The amount is still
positive, but the new balance would be 130. Testing only an empty account misses this case.

How many more balances should you test? Instead of guessing, write down
the rules the code must obey. A **contract** is a rule like one of these.

| When | Rule | How to express it |
|---|---|---|
| Before a deposit | The amount must be positive and fit in the remaining room. | `Contract.Requires` |
| After a successful deposit | The new balance equals the old balance plus the amount. | `Contract.Ensures` |
| Whenever the account is ready for use | The balance stays between zero and the limit. | `Contract.Invariant` |

[DotNetProve](../../concepts/glossary.html#dotnetprove) reads the compiled
code and looks for **any allowed input that breaks a rule**. A single
example is enough to explain a failure. A proof covers the allowed inputs
under the tool's assumptions. An unsupported or timed-out check leaves
the question open.

The SDK includes `System.Diagnostics.Contracts` from version 0.22.0.
The prover runs separately. We'll start with a rule that's too weak,
read the failure and fix the rule.

## Find a bug a test misses

An account holds a balance that must stay between zero and the account's limit. The two
`Contract.Invariant` lines say so; the method marked `[ContractInvariantMethod]` only holds
them and is never called. `DepositUnchecked` only asks for a positive amount:

```csharp no-sample
using System.Diagnostics.Contracts;

public sealed class Account
{
    public int Balance { get; private set; }
    public int Limit { get; }

    [ContractInvariantMethod]
    void ObjectInvariant()
    {
        Contract.Invariant(Balance >= 0);
        Contract.Invariant(Balance <= Limit);
    }

    public Account(int limit)
    {
        Contract.Requires(limit >= 0);
        Contract.Ensures(Balance == 0 && Limit == limit);
        Limit = limit;
    }

    public void DepositUnchecked(int amount)
    {
        Contract.Requires(amount > 0);
        Balance += amount;
    }
}
```

Look at `DepositUnchecked`. Its only requirement is `amount > 0`, so our
second deposit is allowed. The account breaks its own limit. Let's see
whether the prover can find a failing case on its own.
For a project called `Bank`, install the tool, build the project with the contracts kept
in, then run the tool on the DLL ([Set up a project](#set-up-a-project) says what each part
does):

```bash
dotnet new tool-manifest
dotnet tool install DotNetProve --version 0.1.3
ref=$(dotnet build -c Proof -t:Build -v:q -p:OutputType=Library \
    -p:Optimize=true -p:DefineConstants=CONTRACTS_FULL -getProperty:ZeroRefDir)
dotnet tool run dotnet-prove -- --no-neighbours --widths 32,64 \
    --corelib "$ref/System.Private.CoreLib.dll" --ref "$ref/BflatLib.dll" \
    bin/Proof/zero03/Bank.dll
```

With `Deposit`, the fixed method shown below, also in the class, it prints:

```text
ok   .ctor (nint 32): proved [99 ms]
ok   .ctor (nint 64): proved [24 ms]
FAIL DepositUnchecked (nint 32): breaks the invariant of Account (IL_000d) at Account::DepositUnchecked when amount = 2147483417 (0x7FFFFF19), this = { Balance = 519, Limit = 262144 }
       breaks the invariant of Account (IL_0024) at Account::DepositUnchecked when amount = 1073709052 (0x3FFF7FFC), this = { Balance = 65541, Limit = 1073774591 } [33 ms]
FAIL DepositUnchecked (nint 64): breaks the invariant of Account (IL_000d) at Account::DepositUnchecked when amount = 2147483417 (0x7FFFFF19), this = { Balance = 519, Limit = 262144 }
       breaks the invariant of Account (IL_0024) at Account::DepositUnchecked when amount = 1073709052 (0x3FFF7FFC), this = { Balance = 65541, Limit = 1073774591 } [26 ms]
ok   Deposit (nint 32): proved [76 ms]
ok   Deposit (nint 64): proved [71 ms]
```

Every method is checked twice, once with 32-bit native integers (`nint 32`) and once with
64-bit ones, because `--widths 32,64` asked for both. The tool exits with code 1 when anything
fails.

Each problem reads as: which rule broke, where, and the inputs that break it.

| Part | Means |
|---|---|
| `FAIL DepositUnchecked (nint 64)` | the method, checked with 64-bit native integers |
| `breaks the invariant of Account` | after the method, one of the `Invariant` lines is false |
| `(IL_000d)`, `(IL_0024)` | which of the two lines: the first is `Balance >= 0`, the second `Balance <= Limit` |
| `when amount = ..., this = { ... }` | the counterexample: the argument and the object's fields |

There are two ways to break the rule. Our example, 80 + 50, exceeds
the limit. The second input the tool found does that too. The first
input reveals a different problem. Adding 2,147,483,417 to 519 exceeds
`int.MaxValue`. The unchecked sum wraps around to a negative balance.

How can you check the amount without overflowing in the check itself?
If the limit is 100 and the balance is 80, you have room for 20. Compare
the amount with that room **before** adding anything.

The fix is a `Requires` that states what the method really needs:

```csharp no-sample
public void Deposit(int amount)
{
    Contract.Requires(amount > 0 && amount <= Limit - Balance);
    Contract.Ensures(Balance == Contract.OldValue(Balance) + amount);
    Balance += amount;
}
```

`Limit - Balance` can't overflow, because the invariant keeps the balance between 0 and the
limit. That is why the run above says `proved` for `Deposit`. Remove `DepositUnchecked`, and
the tool reports no failure and exits with code 0.

The new rule puts an obligation on callers. A checked caller must establish
that the deposit fits. If a user can type 50 when only 20 fits, the program
still needs to reject the input before calling `Deposit`. Writing a contract
alone doesn't decide what to tell the user.

## The kinds of contract

### Requires: what the caller must make true

A `Requires` sits at the top of a method. The method is proved as if it were true, and every
call to the method must make it true. `Withdraw` needs an amount the balance covers:

```csharp no-sample
public void Withdraw(int amount)
{
    Contract.Requires(amount > 0 && amount <= Balance);
    Contract.Ensures(Balance == Contract.OldValue(Balance) - amount);
    Balance -= amount;
}
```

A caller that deposits `a` and withdraws `b`, with no check that `b <= a`, fails at the
call. The prover's own test reports it like this (`IL_0022` is the call):

```text
breaks the Requires of Account::Withdraw at Account::Overdraw IL_0022 when a = 2 (0x2), b = 3 (0x3)
```

A requirement moves up the calls until it reaches the code that reads the input. A method
with no `Requires` of its own can check instead, and the path after the check knows the
result. `TryWithdraw` has no `Requires` about the balance and is proved:

```csharp no-sample
public bool TryWithdraw(int amount)
{
    Contract.Requires(amount > 0);
    if (amount > Balance)
        return false;
    Withdraw(amount);
    return true;
}
```

```text
ok   TryWithdraw (nint 64): proved (with the contracts of Account::Withdraw)
```

A .NET argument check at the start of a method counts as a `Requires` too. `Initial` has
no contract, only `ThrowIfNullOrEmpty`:

<!-- sample: scripts/prove/specs/Contracts.cs guard-initial -->
```csharp
static char Initial(string? name)
{
    ArgumentException.ThrowIfNullOrEmpty(name);
    return name[0];
}
```

A call `Initial("")` fails with "breaks the Requires of GuardedNames::Initial", and a caller
that checks first is proved:

<!-- sample: scripts/prove/specs/Contracts.cs guard-checked -->
```csharp
// The branch establishes both conditions needed to read name[0].
[Prove]
static void CheckedName(string? name)
{
    if (!string.IsNullOrEmpty(name))
        Initial(name);
}
```

Write a bound so that it can't overflow itself. `amount <= Limit - Balance` is safe in
`Deposit` because of the invariant; `Balance + amount <= Limit` is not. Where no safe form
exists, widen to `long`: `amount <= (long)Balance + Limit`. An earlier version of this page
had the `int` sum in a `Requires`, and the prover found an account near `int.MaxValue` for
which a caller that checked the balance still broke it.

### Ensures: what the method promises

An `Ensures` also sits at the top, but it is checked at every `return`. Two helpers can
appear in it:

- `Contract.Result<T>()` is the value the method returns.
- `Contract.OldValue(x)` is `x` as it was when the method started, as in `Deposit` above.

A promise the body doesn't keep fails with "breaks its Ensures". This `Half` promises that
twice its result is `x` again:

```csharp no-sample
public static int Half(int x)
{
    Contract.Requires(x >= 0);
    Contract.Ensures(Contract.Result<int>() * 2 == x);
    return x / 2;
}
```

```text
FAIL Half (nint 64): breaks its Ensures (IL_0016) at D::Half when x = 1440954945 (0x55E33A41)
```

Any odd `x` breaks it; the prover names one.

A caller never sees a method's body, only its contract. After a call, the method's
`Ensures` are all the caller knows of the result. So give a method the `Ensures` its
callers need, often the exact result (`Contract.Result<int>() == ...`).
[Contracts across calls](#contracts-across-calls) shows what happens when it says too
little.

### Object invariants: what is always true of an object

The `Contract.Invariant` lines in a `[ContractInvariantMethod]` hold of every object of the
class between calls from outside, as in the [first example](#find-a-bug-a-test-misses):

- A public constructor must make them true. Each method that isn't private and changes the
  object must leave them true, or it fails with "breaks the invariant of Account".
  A private method may run while they are broken.
- A method may break them for a moment, but not when it calls another method of the object.
  This one sets the balance to -1 and then calls `Deposit`:

  ```text
  breaks the invariant of Account before calling Account::Deposit (IL_000c) at Account::Refill IL_0021 when amount = 1 (0x1), this = { Balance = 0, Limit = 2147483391 }
  ```

- Code that receives an `Account` may take the invariants as true. A check that any account
  passed in keeps its balance in range after `TryWithdraw` is proved without any `Requires`
  on the balance.
- A base class's invariant isn't inherited, and fields must be changed only by the class's
  own methods.

### Loop invariants: what each turn of a loop keeps

Without help the prover unrolls a loop, which only works for short loops (see
[What it can and can't prove](#what-it-can-and-cant-prove)). A loop invariant lets it check
the loop once for any number of turns. Put two calls first in the loop body:

- `Prove.Invariant(c)`: `c` is true before every test of the loop condition, the last one
  included.
- `Prove.Decreases(m)`: a value that is never negative and gets smaller on every turn, so
  the loop ends.

```csharp no-sample
public static int CountTo(int n)
{
    Contract.Requires(n >= 0);
    Contract.Ensures(Contract.Result<int>() == n);
    int i = 0;
    while (i < n)
    {
        Prove.Invariant(0 <= i && i <= n);
        Prove.Decreases((long)n - i);
        i++;
    }
    return i;
}
```

```text
ok   CountTo (nint 64): proved
```

`Prove` is a class you declare yourself (see [Specs](#specs-prove-a-property-for-every-input)).
What the prover says when a loop annotation is wrong:

| Message | Means |
|---|---|
| `loop invariant fails on entry` | the invariant is false before the first turn |
| `loop invariant is not preserved` | one turn starts with the invariant true and ends with it false |
| `loop measure does not decrease` | a turn leaves the `Decreases` value where it was |
| `negative loop measure` | the `Decreases` value can be below zero |
| `skipped: a loop invariant without Prove.Decreases` | an invariant needs a measure |

### Assert and Assume

`Contract.Assert(c)` says `c` is true at that point; the prover checks it. `Contract.Assume(c)`
says to take `c` as true without proof. In a contract block, the calls at the start of a
method, both apply on entry as `Requires` does. A failed `Debug.Assert` counts as a failure
too.

### Specs: prove a property for every input

A contract describes one method. A spec is a property you want to check that involves
several: a static method marked `[Prove]`. It fails if, for some arguments, it returns
`false`, fails an assert, or does anything else in the
[table below](#what-it-can-and-cant-prove). `Prove.Assume(c)` limits the arguments, as a
`Requires` would.

This one says that `BinaryPrimitives.WriteInt32BigEndian` writes exactly four bytes, for
every span long enough and every value, and nothing outside the span:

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

`BigEndian32` is the reference, written the plain way, a byte at a time. That is the pattern:
the plain version is the specification, and the clever one is what gets proved against it.
A run prints one line per native integer width, with the time it took:

```text
ok   WriteInt32BigEndian (nint 32): proved [458 ms]
ok   WriteInt32BigEndian (nint 64): proved [41 ms]
```

A method marked `[ProveFails("reason")]` must fail instead, with a message that contains the
reason. It keeps a known mistake under test:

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

When it fails as it should, the line starts with `ok` and says "fails, as it must:" before
the problem. Had it been marked `[Prove]`, the line would be:

```text
FAIL WriteInt32BigEndianTooShort (nint 32): calls FailFast at System.Buffers.Binary.BinaryPrimitives::TooShort IL_0005 when v = 0 (0x0), s = 0 items [] [3426 ms]
```

A reason that starts with `skipped:`, such as `[ProveFails("skipped: a type test (Car)")]`,
marks something the prover can't decide: the spec must be skipped for that reason.

`[Prove]`, `[ProveFails]` and `Prove` are not in the SDK. Declare them in your own project;
the prover knows them by name. The repository's
[specs file](https://github.com/OnurGumus/zero-csharp/blob/master/scripts/prove/specs/Specs.cs)
has the full declarations, with `Prove.UpTo`. The ones this page uses:

```csharp no-sample
sealed class ProveAttribute : Attribute;

static class Prove
{
    public static void Assume(bool c) { }
    public static void Invariant(bool condition) { }
    public static void Decreases(long measure) { }
}
```

### Reading a counterexample

The inputs at the end of a message are written by their type:

| Input | Shown as |
|---|---|
| a number | `v = 2147483648 (0x80000000)` |
| a span or array | its length and first bytes, `s = 3 items [00 7F 00]` |
| an object | its fields, `this = { Balance = 519, Limit = 262144 }` |
| an enum | its name |
| an object met in a field | its type and a number, `Link#1 = { Value = 0, Next = null }` |

The problem is named in words ("returns false", "writes outside its memory", "breaks the
Requires of Rates::RateFor"), with the method and IL offset where it happens.

## Contracts across calls

A method with `Requires` or `Ensures` is proved on its own, the way .NET's old Code Contracts
checker did. Its callers never see its body. At a call:

- its `Requires` must follow from what the caller knows, or the caller fails with "breaks the
  Requires of X";
- after the call, its `Ensures` are all the caller learns. Memory the method could write is
  forgotten, unless the method and everything it calls write none.

This chain is from the prover's own specs. A rate exists for levels 3 to 5, and every caller
must make sure it passes one:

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

`Parse` checks the range before it calls `RateFor`, and is proved. A version that forgets
the check fails, and so does one that checks one too far (`input <= 6`):

<!-- sample: scripts/prove/specs/Contracts.cs rates-unchecked -->
```csharp
// Forgets the check: input 6 reaches RateFor.
[ProveFails("breaks the Requires of Rates::RateFor")]
static int ParseUnchecked(int input)
{
    Contract.Ensures(Contract.Result<int>() >= 0);
    return RateFor(input);
}
```

A caller can't promise more than the contracts it calls give it, even when the body would
allow it:

<!-- sample: scripts/prove/specs/Contracts.cs rates-discounted -->
```csharp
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

Because a contract stands in for the body, a caller's proof is only as good as the contract.
The prover proves every contract a proof relied on. A proof that relied on one that fails is
reported as "relies on the contract of X", not as proved. A proof that relied on contracts
that hold says so: "proved (with the contracts of Account::Withdraw)".

## Objects, arrays, records and null

- **Arrays of numbers** are proved as spans are. `new T[n]` fails for a negative `n` ("makes
  an array of negative length") and for one longer than `Array.MaxLength`.
- **A struct** is its bytes. **An object** is memory of its own with its fields in order, so
  records work, C#'s and F#'s.
- **An instance call** is followed when nothing can override the method (it is not virtual,
  or it is sealed).
- **Null.** An array or object argument can be null. Using one (a field, its length, an
  element, a call on it) fails with "... of null" unless the code or a `Requires` rules null
  out (`o != null`, `o is null`); the path that checked goes on knowing it. `this` is never
  null, so a call on an argument that may be null fails at the call ("calls Add of null"). A
  null array turned into a span is an empty span.
- **Memory after a call.** A caller that uses a method's contract keeps what it knew of
  memory only when nothing the method runs writes memory. A virtual call counts as a write,
  unless nothing can override it or every override of a closed hierarchy (below) only reads.
  A record's `o != null` is a null test, and doesn't count as a write when the record's
  fields are numbers, enums or strings.

### Objects that hold objects

A field can hold another object: a list's `Next`, an order's customer. Reading one gives
null, an object the proof already knows (an input, one it read before, one the code made and
stored), or one it hasn't seen yet. Code that needs to know which (a field read, a type test,
a virtual call) is proved for each. So the prover finds the case a test rarely builds, a link
that points back at its own node:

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

The counterexample names the objects: `a = { Value = 0, Next = a }`.

At most 4 objects of a type that the code didn't make are modelled. A path that needs a 5th
fails with "reaches more Link objects than the 4 modelled". Nothing passes because of the
limit, but a proof that walks a list it was given fails, because the list can be longer than
that, or go round in a circle.

### Class hierarchies

A hierarchy is closed when only its own assembly can derive from it: the type isn't visible
outside it, or it has no public or protected constructor, and every class in it is sealed or
closed too. An argument or a field of a closed type is one of its classes that aren't
abstract, or null. Type tests (`is`, `as`, casts, F#'s `:?` and `:?>`) and virtual calls are
then answered for each: the override of the object's own class runs, and a cast that can fail
fails ("casts a Rect to Square"). A method with a contract can return an object; its callers
learn what its `Ensures` say about it, not which object it is.

An open hierarchy can have classes in assemblies the proof doesn't read. A type test or a
virtual call that depends on the object's real class is skipped there.

The prover can also follow a call through an internal interface when it knows all the
implementations, in a program built for the SDK's own runtime. Public interfaces stay open.
On .NET, dynamic casts and COM can supply implementations at run time, so even internal
interfaces stay open.

## In F#

The same contracts work from F#: `[Conditional]` applies to F# calls too, so they are dropped
from builds without `CONTRACTS_FULL` (see [below](#what-a-contract-does-when-the-program-runs)).
The prover's F# specs define small inline wrappers, such as
`let inline requires c = Contract.Requires c`, to keep the code short. Being inline, they put
the `Contract` call itself in the caller, so it is still dropped.

The prover reads F#'s compiled code as it reads C#'s. In an F# assembly, arguments of F#
types and arrays are taken as not null, since F# can't make them null (except with
`Unchecked.defaultof`); a class marked `[<AllowNullLiteral>]` can be null. A record field of
an F# type isn't null either.

## Check for exceptions with `NoThrow`

Mark a C# method or constructor `[NoThrow]`, or an F# function `[<NoThrow>]`, and DotNetProve
checks that no exception it models escapes, for any input the method's `Requires` allow. The
SDK supplies the attribute. For example, `100 / n` fails at `n = 0`. Returning zero when `n`
is zero makes the division safe for every `int`.

- When the proof relies on a helper's contract, mark the helper too. The prover checks its
  promise separately.
- The proof doesn't cover running out of resources, and leaves exception handlers it can't
  model unresolved.
- The pinned DotNetProve 0.1.3 ignores `NoThrow`, `Throws` and `MustThrow`. Run a build of
  the prover that supports them (see [Set up a project](#set-up-a-project)).

On the `dotnet` target the prover can prove that a C# `catch` or F# `with` handler handles
an exception. Programs built for the SDK's own runtime
[don't run ordinary catch handlers](recover-from-errors.html), so DotNetProve skips these
checks there. A proof on `dotnet` alone leaves native recovery unverified.

### Check recovery with `Catch.Run`

[`Catch.Run`](../../concepts/glossary.html#catch.run) is how a program built for the SDK's
runtime [recovers from a throw](recover-from-errors.html). With a prover build that
understands it, you can check code that catches an exception and returns a fallback.
`Catch.Run(() => 100 / divisor, out int result)` returns null on success. On a target that
supports recovery, a zero divisor gives a `DivideByZeroException` and sets `result` to zero.
With the `ref` overload, changes made before a throw survive.

Use `NoThrow` to check whether an exception escapes. Check the fallback value separately in a
[Boolean spec](https://github.com/OnurGumus/DotNetProve/blob/main/docs/specs.md#recovering-with-zero-catchrun).
Throwing the returned error again makes it visible to the caller.

Run the proof for each target. What it covers:

- On WebAssembly, SDK 0.25.0 and earlier end the program when the callback throws. From
  SDK 0.26.0, `Catch.Run` supports recovery on hosts with WebAssembly exception handling, and the
  prover reads this from the target's core library. Raw WebAssembly traps still escape.
- On UEFI, possible processor faults are left unresolved.
- The callback must be known and synchronous, and its state and result plain values.
- Deferred cleanup is left unresolved.

### Check recovery with `Catch.RunAsync`

Use a
[Boolean task spec](https://github.com/OnurGumus/DotNetProve/blob/main/docs/specs.md#awaiting-zero-catchrunasync)
and await `Catch.RunAsync` directly. Check both a callback that throws before returning a
task and one that throws after `Task.Yield()`. The prover follows a single chain of known
tasks in C# or F#. A synchronous wrapper that reads the result at once can also check whether
throwing the returned error again breaks `NoThrow`.

For [cancellation](https://github.com/OnurGumus/DotNetProve/blob/main/docs/specs.md#checking-cancellation),
pass a Boolean input to `new CancellationToken(cancel)` and check both outcomes of
`ThrowIfCancellationRequested()`. A requested token throws `OperationCanceledException`.

- On WebAssembly a completed task can succeed. A callback that needs to suspend fails at the
  first suspension, even if its next step would return normally.
- Returning `Task.FromCanceled(new CancellationToken(true))` from the callback lets
  `Catch.RunAsync` read a `TaskCanceledException`, even on WebAssembly. Awaiting that task
  inside the callback throws, so that needs a runtime with recovery.
- Use the exact exception type if a wrapper throws the error again.
- Live cancellation sources, timers, registrations, overlapping tasks and scheduling are left
  unresolved.

## Limit the exceptions that can escape

`[Throws(typeof(ArgumentNullException))]` in C#, or
`[<Throws(typeof<ArgumentNullException>)>]` in F#, allows normal returns and that one exact
exception type. Repeat the attribute for each other type. The prover runs the method's own
argument checks when it checks the list.

`Initial` above throws `ArgumentNullException` for null and `ArgumentException` for an empty
name, and returns the first character otherwise. This spec calls it with any string, null
included:

<!-- sample: scripts/prove/specs/Contracts.cs guard-throws -->
```csharp
[Throws(typeof(ArgumentNullException)), Throws(typeof(ArgumentException))]
static char InitialExceptions(string? name) => Initial(name);
```

Removing `ArgumentException` from the list gives the empty string as a counterexample.

The DotNetProve extension for VS Code can suggest the list: run **DotNetProve: Discover
Contracts** with a prover build that supports exception discovery. For a method with no such
attribute it can offer `NoThrow` or a `Throws` list when the selected targets agree. Review
all the types together. Signed integer division, for example, can fail on a zero divisor or
when dividing the smallest integer by -1. Select the complete list to check the edit across
the project's targets.

## Check which exception an invalid input triggers

`[MustThrow(typeof(ArgumentNullException))]` in C#, or
`[<MustThrow(typeof<ArgumentNullException>)>]` in F#, checks that every allowed input throws
exactly that type. A normal return, a different exception or a call to `FailFast` fails the
check. The prover checks the compiled code; a native program may end on a throw instead.

The prover's `ClearRejectsNull` spec calls `Array.Clear(null!, index, length)` with every pair
of `int` values. Even a negative index must give `ArgumentNullException`, because the null
check comes first.

## Check ownership and borrowing

A till counts the dishes correctly, then clears the list the kitchen is
about to read. A test that checks only the count will pass.
[Check ownership and borrowing](../memory/check-ownership.html) shows how to
catch the unwanted change and how to keep a count after freeing the list.
The examples use DotNetProve 0.1.8. The older 0.1.3 contract tool lacks
these checks.

<a id="check-row-lifetimes"></a>

## Check row lifetimes with `NoEscape`

A database reader can allocate a string for each row in an
[object scope](../../concepts/glossary.html#object-scope), and free it when the scope closes.
If a helper saves the string in a static field, the field points to freed memory after that.
Mark the method that opens the scope **`[NoEscape]`** and run DotNetProve on the compiled
assembly. It follows supported helper calls without needing a database. The attribute comes
with the arena library. For this explicit row scope you run the prover
separately. The native SDK automatically checks [temporary scopes](../memory/temporary-scopes.html).
Its supported calls differ from DotNetProve's. A proof of this reader loop does
not guarantee the SDK can check the same loop inside `Temporary.Open()`.

A length can leave the scope directly. To keep a string, call `CopyOut` while the scope is
live. Here `Name(reader)` calls `reader.GetString(0)`. The copy belongs to the previous
allocator, which must outlive the row and use storage outside the region being freed.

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

Run it as in [Set up a project](#set-up-a-project), with `--only ArenaRowCopy`, and `--ref`
for each library that holds a helper. The results:

| Result | Means |
|---|---|
| **Proved** | no modelled reference outlives the scope on normal paths. Allocations inside the scope are allowed; [NoAlloc](check-at-build-time.html) checks that instead. |
| **Possible escape or use after disposal** | a path may return, store or use a reference beyond its lifetime. Look at the named method. The check rejects every field and array store, even when the destination is short-lived too. |
| **Skipped** | the method is not checked. Missing helper bodies, nested scopes and async state machines can prevent it. |

Keep the `unsafe` block and the [run-time checks](../memory/catch-arena-mistakes.html). The
proof relies on the
[modelled APIs](https://github.com/OnurGumus/DotNetProve/blob/main/docs/specs.md#checking-arena-lifetimes)
and leaves out exception paths and native buffering.

## What it can and can't prove

What a contract or a spec fails on, for some input:

| Fails when the code can | Message, in part |
|---|---|
| break a `Requires`, `Ensures` or invariant | "breaks the Requires of X", "breaks its Ensures", "breaks the invariant of X" |
| return `false` from a spec | "returns false" |
| fail a `Debug.Assert` or `Contract.Assert`, in the spec or in anything it calls | "fails a Contract.Assert" |
| throw, or call `Environment.FailFast` | "calls FailFast" |
| divide by zero, or divide `MinValue` by -1 | |
| shift by the width of the type or more | |
| index or slice a span or an array out of range | "reads an array out of range" |
| read or write outside the memory a ref points into, also through `Unsafe.Add`, `Unsafe.ReadUnaligned` and `MemoryMarshal.GetReference`, which nothing checks at run time | "reads outside its memory", "writes outside its memory" |
| use null | "calls Add of null" |
| make an array of negative length | "makes an array of negative length" |

What it can't prove:

| Limit | What happens |
|---|---|
| Unsupported operations, such as arrays of objects and virtual calls that need an unknown implementation | the method is skipped with the reason. [DotNetProve's support guide](https://github.com/OnurGumus/DotNetProve/blob/main/docs/support.md) lists the limits on strings, arrays, floating point and other types. |
| Linked data passed in | at most 4 objects of a type are modelled, so walking a list the proof is given fails |
| Long loops without an invariant | a loop is unrolled; each instruction can run 160 times at most, and a loop that runs past that is reported. A loop over a span needs `Prove.UpTo(span.Length, n)`, and the result then says "proved for spans up to n items": nothing longer is proved. |
| Hardware paths | `IsSupported` of every hardware intrinsic is taken as false, so what is proved is the software path (the one 8-, 16- and 32-bit targets run), not the `popcnt` the host uses |
| Open class hierarchies, public interfaces | a type test or virtual call that depends on the real class is skipped |
| The rest of the program | only what a spec or a contract reaches is proved, and only against what it says. A contract that says too little proves too little. |

## Set up a project

The prover is the NuGet tool
[DotNetProve 0.1.3](https://www.nuget.org/packages/DotNetProve/0.1.3); its packages for
Windows, macOS and Linux, on x64 and Arm64, include the Z3 solver it asks. You need no global
install. A tool manifest in `.config/dotnet-tools.json` pins it, as the TodoMvc template's
does:

```json
{
  "version": 1,
  "isRoot": true,
  "tools": {
    "dotnetprove": {
      "version": "0.1.3",
      "commands": ["dotnet-prove"],
      "rollForward": false
    }
  }
}
```

`dotnet tool restore` installs it.

**Build what the prover reads.** Contracts are dropped unless `CONTRACTS_FULL` is defined, so
build a separate configuration with it, as a library:

```bash
ref=$(dotnet build MyApp.csproj -c Proof -t:Build -v:q -p:OutputType=Library \
    -p:Optimize=true -p:DefineConstants=CONTRACTS_FULL -getProperty:ZeroRefDir)
```

A program written with top-level statements can't be built as a library (error CS8805).
The `dotnet new zero` template is one. Move the statements into a `static void Main` in a
class first.

The DLL lands in `bin/Proof/zero03/`. `-getProperty:ZeroRefDir` prints the folder of the
SDK's reference libraries, which the prover needs.

**Run the prover** on the DLL:

```bash
dotnet tool run dotnet-prove -- --no-neighbours --widths 32,64 \
    --corelib "$ref/System.Private.CoreLib.dll" --ref "$ref/BflatLib.dll" \
    bin/Proof/zero03/MyApp.dll
```

| Option | Does |
|---|---|
| `--corelib` | the core library the program is built against |
| `--ref a.dll` | another assembly to read: the SDK library (`BflatLib.dll`), and each optional package the code calls, such as `bin/Proof/zero03/ZeroCSharp.Http.dll` |
| `--no-neighbours` | read only what you name, not every DLL beside the input |
| `--widths 32,64` | check with 32-bit and 64-bit native integers; the default is the host's only |
| `--only Name` | check one method and the contracts it relies on |
| `--timeout s` | seconds Z3 gets per question, 300 by default |
| `--report msbuild` | print each problem as a compiler error at its source line |

For F#, pass `--corelib "$ref/fsharp/System.Runtime.dll"` and add
`--ref "$ref/fsharp/FSharp.Core.dll"` before the `BflatLib.dll` reference.

With `--report msbuild` a problem shows in the editor at its line: a broken invariant or
`Ensures` at its own line, a broken `Requires` at the call. From the prover's tests:

```text
tests/diagnostics/Failures.cs(51,38): error PROVE001: CallsBadly (nint 64): breaks the Requires of D::Half at D::CallsBadly IL_0003 when x = 0 (0x0)
```

To try another build of the prover, run its DLL in place of the pinned tool: write
`dotnet path/to/DotNetProve.dll` where the command above has
`dotnet tool run dotnet-prove --`, with the same options. For a build without a bundled
solver, put `z3` on `PATH` or set `Z3` to its path. `Z3` also overrides the bundled solver.

The `prove.sh` of a project made from the TodoMvc template runs these steps for its
client and server; see [TodoMvc](../web/todomvc.html).

## The Contract calls

The calls are .NET's, with .NET's meaning:

| Call | Says |
|---|---|
| `Contract.Requires(c)` | the caller must make `c` true before the call |
| `Contract.Ensures(c)` | the method makes `c` true when it returns |
| `Contract.Result<T>()` | in an `Ensures`, the value the method returns |
| `Contract.OldValue(x)` | in an `Ensures`, `x` as it was when the method started |
| `Contract.Invariant(c)` | in a `[ContractInvariantMethod]`, `c` is true of the object between calls |
| `Contract.Assert(c)` | `c` is true here |
| `Contract.Assume(c)` | take `c` as true here (the checker doesn't try to prove it) |
| `Contract.ForAll`, `Exists` | a condition over a range or a collection |
| `EnsuresOnThrow`, `ValueAtReturn`, `EndContractBlock`, `[Pure]`, `[ContractClass]` | there, as in .NET |

`ContractFailureKind` and the contract attributes are there too. The `ContractFailed` event,
`ContractFailedEventArgs` and `ContractHelper` aren't: only code the old rewriter wrote called
them. A proof that reaches a contract member the prover doesn't support reports why it was
skipped.

## What a contract does when the program runs

Every check is `[Conditional("CONTRACTS_FULL")]`, as in .NET, and `Assert` and `Assume` are
also `[Conditional("DEBUG")]`. Where the symbol isn't defined, the compiler drops the calls
with their arguments, so a contract costs the program nothing. C# and F# both honour this.
Define `CONTRACTS_FULL` in the build the prover reads, not in the program you ship.

Where it is defined, .NET and the SDK differ:

| | .NET 11 | the SDK |
|---|---|---|
| `Requires`, `Assert`, `Assume` | `Requires` ends the process, true or not, unless the old Code Contracts rewriter ran; `Assert` and `Assume` check the condition | check the condition; false stops the program, as `Debug.Assert` does |
| `Ensures`, `Invariant`, `EnsuresOnThrow` | end the process, true or not, without the rewriter | check nothing at run time; only the prover reads them |
| `Result`, `OldValue`, `ValueAtReturn` | `default(T)` | `default(T)` |
| `Requires<TException>` | not conditional: ends the process in every build | a compile error (`CS0619`) |
| `ForAll`, `Exists` | ordinary methods | the same, with .NET's exceptions and messages |

A false `Requires` stops the program with the expression, your message and where it was:

```text
Contract.Requires failed: count > 0: the queue is empty
  in ContractRequires at Guards.cs:967
```

Two things follow from the table:

- An `Ensures` that dereferences the result, such as `Contract.Result<string>().Length`,
  fails on null at run time where `CONTRACTS_FULL` is defined, since `Result` is `default`.
  Keep such an `Ensures` to values, or define the symbol only for the prover.
- `Contract.Requires<ArgumentException>(...)`, which would end every .NET run, doesn't build.
  Use `Contract.Requires`, or check and throw yourself.

A program built for .NET ([`ZeroTarget=dotnet`](../../concepts/glossary.html#zerotargetdotnet))
compiles against .NET's own `Contract` and gets .NET's behaviour; see
[Build for .NET](../platforms/build-for-dotnet.html).

The SDK's own library is compiled once, without `CONTRACTS_FULL`, so a contract inside it
never runs, not even in your program's Debug build. The library keeps its own checks, which
stop the program whatever the build; a `Requires` there only adds something to prove.

<a id="prove-the-optional-libraries-size-checks"></a>

## What the library's proofs cover

The library's size and overflow checks are proved with contracts in the repository. A ZIP
writer, for example, can start at a position supplied by a stream. Adding the next write's
byte count to a position near `long.MaxValue` can wrap to a negative number and pass a naive
upper-bound check. The writer instead compares the position with the space left before the
ZIP64 marker, and the proof checks that.

The [optional packages](../libraries/optional-libraries.html) keep their size checks in
`*.Contracts.cs` files. The proof compiles those same files with `CONTRACTS_FULL`; a normal
package build drops the contract calls and keeps the run-time guards.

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
| `SessionActive` | A session expires exactly at its deadline. Earlier clock readings fail closed and the deadline comparison cannot overflow. |
| `SessionOrigin` | Cookie requests that change state or upgrade the connection require a matching origin. |
| `AuthorizationDecision` | Only an authenticated user who passes the policy can proceed. Missing credentials give 401 and insufficient permissions give 403. |
| `CookieValueSlice` | Splitting a cookie at the first equals sign leaves a nonempty name and a value within the field, or rejects the split. |
| `CookieSlotBounds` | The host, path, partition key and name-value pair fit together in one slot without integer overflow, or the jar rejects them. |
| `CookieRequirements` | The server and client enforce Secure for Partitioned and SameSite=None, and the required flags for each recognized prefix. |
| `CookieIsolation` | The send decision rejects an unmatched partition and insecure transport for secure cookies. Cross-site subrequests require SameSite=None. |
| `PoolEligibility` | Reuse requires persistence, valid framing and a known response boundary. |
| `PoolAccounting` | Returning a connection keeps the idle count within capacity. A full pool replaces one entry and a rejected return leaves the count unchanged. |
| `ChunkProgress` | Reading chunk data reduces the bytes remaining or requires a separator. Neither case completes the message. |
| `ChunkBudget` | Two chunks fit exactly when their combined length fits the body budget. Accepted lengths and remaining space sum to the original limit. |
| `ChunkReuse` | A payload read alone cannot enable reuse. A completed upload permits reuse only if the connection is persistent and the server is running. |
| `ChunkRoundTrip` | Decoding one emitted hexadecimal digit recovers the chunk size or rejects it above the remaining budget. Each nonzero size shrinks as digits are emitted. |
| `EventTextFits` | Each UTF-16 slice advances and fits the UTF-8 buffer, including when a trailing high surrogate is held back. |
| `EventLineAdvance` | Skipping a CR, LF or CRLF always advances without stepping past the end of the data. |
| `AllowedOpcode` | Continuations require an open message. Control frames must be final and carry at most 125 bytes. |
| `WebSocketClientWrite` | Each masked write fits the staging buffer and advances through the payload. An empty message still sends its header and mask. |
| `WebSocketReadAhead` | Both masked and unmasked headers and every complete control frame fit in the read buffer. A partial prefix leaves room for more bytes. |
| `WebSocketReadFits` | Frame lengths use the shortest encoding. Each positive read fits the caller's buffer and reduces the remaining length. |
| `WebSocketDuplex` | Starting a read or write excludes a second in that direction while leaving the opposite direction available if idle. |
| `WebSocketCloseOrder` | Sending and receiving close frames in either order reaches closed. Closed and aborted states are terminal. |
| `WebSocketFragments` | A fragmented message keeps its original type until the last continuation. A control frame may intervene. |
| `WebSocketMaskSplit` | Splitting a payload across reads preserves the four-byte mask position. |
| `BufferedRequestFits` | The first body copy uses exactly the smaller of the available bytes and the declared length. Its end fits in the input buffer. |
| `PathJoinFits` | `Path.Join`'s length calculation, which allocates one string for up to three parts, counts the separators it inserts and rejects lengths that would overflow. Checked against a 64-bit sum for every nonnegative combination of three `int` lengths and both separator decisions, and it allocates nothing. |

These proofs check arithmetic and ownership flags in the run-time helpers. The SDK's tests
exercise the real buffer lifetimes, pool returns and request boundaries on a TCP connection,
and [transactions](../libraries/databases.html) on separate connections against the native
database engines.

The [HTTP server](../network/serve-http.html) marks its numeric checks
`[Pure, NoAlloc, NoLock]`. DotNetProve checks purity and that they allocate nothing, along
with the contracts. The SDK also [checks for allocations and waits](check-at-build-time.html)
when the library is packed.

For the checks that run in every build, without Z3, see
[Let the build check your code](check-at-build-time.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

<a id="run-it"></a>

### Run the repository's proofs

```bash
scripts/prove/check.sh                       # every spec, every build
PROVE_VARIANTS=host scripts/prove/check.sh WriteInt32BigEndian
PROVE_VARIANTS=host scripts/prove/check.sh ChunkLengthFits
PROVE_VARIANTS=host scripts/prove/check.sh CookieIsolation
PROVE_VARIANTS=host scripts/prove/check.sh SessionActive
PROVE_VARIANTS=host scripts/prove/check.sh SessionOrigin
PROVE_VARIANTS=host scripts/prove/check.sh AuthorizationDecision
PROVE_VARIANTS=host scripts/prove/check.sh BufferedRequestFits
PROVE_VARIANTS=host scripts/prove/check.sh PipeRetainedBytes
```

Use the .NET 11 SDK. The script restores DotNetProve 0.1.3 from NuGet using
`scripts/prove/.config/dotnet-tools.json`; local runs and CI use the same version, and need no
global install or DotNetProve checkout. Set `DOTNET_PROVE_DLL` to the path of a
`DotNetProve.dll` and the script runs that build instead; `Z3` works as in
[Set up a project](#set-up-a-project).

zerocore is built once per way `build.sh` builds it, because the fallbacks live under
`#if WASM`, `C64` and the rest: `host` (with 32- and 64-bit native integers), `llp64`, `wasm`,
`dos`, `c64`, `arm`, `cx16`, and `fsharp` for the F# specs.

| Setting | Does |
|---|---|
| `PROVE_VARIANTS` | picks some of those builds |
| a spec name as the argument | picks one spec, and the contracts it relies on |
| `PROVE_TIMEOUT` | seconds Z3 gets per question, 300 by default; out of time counts as a failure |

An unexpected failure or skip exits with code 1. CI runs the same script for each variant.

Add specs to `scripts/prove/specs/` (C#) or `scripts/prove/specs-fs/` (F#). The script builds
them against zerocore with `CONTRACTS_FULL` defined. It selects the target's zerocore with
`--corelib`, supplies the F# dependencies with `--ref` and uses `--no-neighbours` to keep
unrelated assemblies out of the proof. `[ProveFails]` specs keep the prover honest: a mistake
planted on purpose that the prover stops finding means the prover broke.

### The specs this page names

| Command | Checks |
|---|---|
| `scripts/prove/check.sh InitialExceptions` | the `Throws` list of `Initial`; removing `ArgumentException` gives the empty string |
| `scripts/prove/check.sh ClearRejectsNull` | `Array.Clear(null!, ...)` throws `ArgumentNullException` for every index and length |
| `scripts/prove/check.sh PathJoinFits` | `PathBounds.JoinedLength` (nonnegative lengths in, the exact length or `-1` out), over two calls; both carry `[NoThrow]` so exceptions are checked across the calls |

`ZipUncheckedEnd` keeps the ZIP writer's old overflow as a counterexample, and
`RequestLengthUnchecked` requires one for the version that multiplies first and checks the
result afterwards.

### Row lifetime examples

Run the [row examples](https://github.com/OnurGumus/zero-csharp/blob/master/scripts/prove/rows/Rows.cs)
from the repository root with the .NET 11 SDK. Each command checks both 32-bit and 64-bit
native integers.

```bash
PROVE_VARIANTS=host scripts/prove/check.sh ArenaRowLengths
PROVE_VARIANTS=host scripts/prove/check.sh ArenaRowCopy
PROVE_VARIANTS=host scripts/prove/check.sh ArenaRowEscape
PROVE_VARIANTS=fsharp scripts/prove/check.sh keepCopy
```

The length and copy examples must be proved. `ArenaRowEscape` passes the row string to
`Retain`, which saves it in a static field, on purpose. The script succeeds only if the
checker finds that store on both widths.

To check another assembly with the repository's pinned tool, run this from `scripts/prove`,
with your paths and method name. Supply implementation assemblies from the same build, adding
`--ref` for each library that holds a helper.

```bash
dotnet tool restore
dotnet tool run dotnet-prove -- --corelib /path/to/System.Private.CoreLib.dll \
    --ref /path/to/BflatLib.dll --only ArenaRowCopy /path/to/YourLibrary.dll
```

### Where the examples come from

The `Rates` and `GuardedNames` examples are in `scripts/prove/specs/Contracts.cs`. The
`Account`, `Half`, `CountTo` examples and their messages come from DotNetProve's own tests
(`tests/csharp/Account.cs`, `Loops.cs`, `tests/diagnostics/Failures.cs`), where the failing
methods carry `[ProveFails]`.
