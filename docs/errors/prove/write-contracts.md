---
title: Write contracts
index: 2
---

# Write contracts

A contract says what a method needs and what it promises. The tool DotNetProve then looks for an input
that breaks it. This page shows each kind of contract on a small bank account, and what the tool says when
something is wrong.

If you haven't used DotNetProve yet, start with [State and prove contracts](prove-with-contracts.html). It
installs the tool and explains `Requires`, `Ensures` and the commands. The outputs below come from
DotNetProve 0.1.13 and show only the lines for 64-bit computers. They are from the C# program. In F# the
names look a little different, for example `Program/Account::Deposit`, and the text of the broken condition
is missing.

| You want to say | Write |
|---|---|
| the caller must make sure of this | [`Contract.Requires`](#requires-what-the-caller-must-make-true) |
| this is true when the method returns | [`Contract.Ensures`](#ensures-what-the-method-promises) |
| this is always true of an object | [`Contract.Invariant`](#object-invariants-what-is-always-true-of-an-object) |
| this stays true on every turn of a loop | [`Prove.Invariant`](#loop-invariants-what-stays-true-on-every-turn) |
| this is true at this point in the code | [`Contract.Assert`](#assert-and-assume) |

## Object invariants: what is always true of an object

An account has a balance and a limit. The balance is never negative and never above the limit. This is a
promise of the whole class, not of one method. It is called an **invariant**: something that stays true.

Write it in a private method that is marked `ContractInvariantMethod`. Nobody calls this method. The tool
reads it.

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
        Limit = limit;
    }

    public void Deposit(int amount)
    {
        Contract.Requires(amount > 0);
        Balance += amount;
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System.Diagnostics.Contracts

type Account(limit: int) =
    do Contract.Requires(limit >= 0)
    let mutable balance = 0

    member _.Limit = limit
    member _.Balance = balance

    [<ContractInvariantMethod>]
    member private _.ObjectInvariant() =
        Contract.Invariant(balance >= 0)
        Contract.Invariant(balance <= limit)

    member _.Deposit(amount: int) =
        Contract.Requires(amount > 0)
        balance <- balance + amount
```

The tool now checks that the constructor makes both lines true, and that every method that isn't private
leaves them true. `Deposit` doesn't:

```text
ok   .ctor (nint 64): proved [307 ms]
FAIL Deposit (nint 64): breaks the invariant of Account (IL_000d) at Account::Deposit when amount = 2147483417 (0x7FFFFF19), this = { Balance = 519, Limit = 262144 }
       breaks the invariant of Account (IL_0024) at Account::Deposit when amount = 1073709052 (0x3FFF7FFC), this = { Balance = 65541, Limit = 1073774591 }
```

`.ctor` is the compiled name of a constructor. `Deposit` breaks the invariant in two ways, one for each
`Invariant` line:

- The first input makes the sum too large for an `int`. The sum continues from the smallest negative
  number, so the balance becomes negative.
- The second input brings the balance above the limit.

The caller must not deposit more than there is room for. Say that in the `Requires`, and also promise what
`Deposit` does:

```csharp no-sample
public void Deposit(int amount)
{
    Contract.Requires(amount > 0 && amount <= Limit - Balance);
    Contract.Ensures(Balance == Contract.OldValue(Balance) + amount);
    Balance += amount;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
member _.Deposit(amount: int) =
    Contract.Requires(amount > 0 && amount <= limit - balance)
    Contract.Ensures((balance = Contract.OldValue balance + amount))
    balance <- balance + amount
```

```text
ok   Deposit (nint 64): proved [445 ms]
```

`Contract.OldValue(Balance)` is the balance as it was when the method started.

<div class="lang-text" data-lang="fsharp">

In F#, put a second pair of parentheses around a condition that starts with `name =`. Without them F#
reads it as a named argument, and stops with error FS0495.

</div>

The condition compares the amount with the room that is left, `Limit - Balance`. The more obvious
`Balance + amount <= Limit` would be wrong, because that sum can itself become too large. Where you
can't write a condition without such a sum, calculate with `long`: `(long)Balance + amount <= Limit`.

A few rules about invariants:

- A private method may leave the invariant broken. The method that called it must repair it.
- A method may break the invariant for a moment. It must be true again before the method calls another
  method of the same object. A method that sets `Balance = -1` and then calls `Deposit` fails with
  `breaks the invariant of Account before calling Account::Deposit`.
- A class doesn't inherit the invariant of its base class. Write it again.
- Let only the class itself change its fields. The tool doesn't look for changes from outside.
- Code that receives an account may count on the invariant. It doesn't have to check the balance again.

## Requires: what the caller must make true

`Withdraw` needs an amount that the balance covers:

```csharp no-sample
public void Withdraw(int amount)
{
    Contract.Requires(amount > 0 && amount <= Balance);
    Contract.Ensures(Balance == Contract.OldValue(Balance) - amount);
    Balance -= amount;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
member _.Withdraw(amount: int) =
    Contract.Requires(amount > 0 && amount <= balance)
    Contract.Ensures((balance = Contract.OldValue balance - amount))
    balance <- balance - amount
```

Now somebody writes a method that calls it and forgets the balance:

```csharp no-sample
public void Pay(int amount)
{
    Contract.Requires(amount > 0);
    Withdraw(amount);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
member this.Pay(amount: int) =
    Contract.Requires(amount > 0)
    this.Withdraw amount
```

`Withdraw` itself is fine. The error is reported in `Pay`, at the call:

```text
FAIL Pay (nint 64): breaks the Requires of Account::Withdraw: amount > 0 && amount <= Balance at Account::Pay IL_001d when amount = 339956208 (0x144351F0), this = { Balance = 10286, Limit = 10286 }
```

There are two ways to correct `Pay`. It can pass the duty on to its own callers, with the same `Requires`
as `Withdraw`. Or it can look at the balance first:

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

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
member this.TryWithdraw(amount: int) =
    Contract.Requires(amount > 0)
    if amount > balance then
        false
    else
        this.Withdraw amount
        true
```

```text
ok   TryWithdraw (nint 64): proved (with the contracts of Account::Withdraw) [47 ms]
```

The tool follows the `if`: after it, the amount is covered. Do this where your program reads its input. A
person can type any number, and a contract doesn't stop them. The program has to check the number and say
what is wrong.

### Argument checks that you already have

A .NET argument check at the start of a method counts as a `Requires`. You don't have to write it twice:

```csharp no-sample
public static char Initial(string name)
{
    ArgumentException.ThrowIfNullOrEmpty(name);
    return name[0];
}

public static char Greeting(string name)
{
    Contract.Requires(name != null);
    return Initial(name);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let initial (name: string) =
    ArgumentException.ThrowIfNullOrEmpty name
    name[0]

let greeting (name: string) =
    Contract.Requires(not (isNull name))
    initial name
```

`Greeting` excludes null, but not the empty string:

<div class="lang-text" data-lang="csharp">

```text
FAIL Greeting (nint 64): breaks the Requires of Rates::Initial: System.ArgumentException::ThrowIfNullOrEmpty(name) at Rates::Greeting IL_001c when name = "" (0 chars)
```

Here both methods are in a class named `Rates`.

</div>

<div class="lang-text" data-lang="fsharp">

```text
FAIL greeting (nint 64): throws in System.ArgumentException::ThrowIfNullOrEmpty at Program::greeting IL_0026 when name = "" (0 chars)
```

</div>

## Ensures: what the method promises

An `Ensures` stands at the top of the method, but it is checked at every place where the method returns.
This method promises that two times its result is `x` again:

```csharp no-sample
public static int Half(int x)
{
    Contract.Requires(x >= 0);
    Contract.Ensures(Contract.Result<int>() * 2 == x);
    return x / 2;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let half (x: int) =
    Contract.Requires(x >= 0)
    Contract.Ensures(Contract.Result<int>() * 2 = x)
    x / 2
```

```text
FAIL Half (nint 64): breaks its Ensures (IL_0029) at Examples::Half when x = 1440954945 (0x55E33A41)
```

The number is odd, and half of an odd number is rounded down. Here the contract was wrong, and the method
was right. A failed check only tells you that the two don't agree.

### A caller knows only the contract

When a method calls another one that has a contract, the tool doesn't look into the called method. It uses
the contract in its place. So a contract that says too little makes proofs fail in the callers. `RateFor`
returns 30 for level 3, but it promises only something between 30 and 50:

```csharp no-sample
public static int RateFor(int level)
{
    Contract.Requires(level >= 3 && level <= 5);
    Contract.Ensures(Contract.Result<int>() >= 30
        && Contract.Result<int>() <= 50);
    return level * 10;
}

public static int Cheapest()
{
    Contract.Ensures(Contract.Result<int>() == 30);
    return RateFor(3);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let rateFor (level: int) =
    Contract.Requires(level >= 3 && level <= 5)
    Contract.Ensures(Contract.Result<int>() >= 30
                     && Contract.Result<int>() <= 50)
    level * 10

let cheapest () =
    Contract.Ensures((Contract.Result<int>() = 30))
    rateFor 3
```

```text
ok   RateFor (nint 64): proved [44 ms]
FAIL Cheapest (nint 64): breaks its Ensures (IL_000a) at Examples::Cheapest
```

There is no `when` part, because `Cheapest` has no inputs. The remedy is a stronger promise in `RateFor`:

```csharp no-sample
Contract.Ensures(Contract.Result<int>() == level * 10);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
Contract.Ensures((Contract.Result<int>() = level * 10))
```

```text
ok   Cheapest (nint 64): proved (with the contracts of Examples::RateFor) [5 ms]
```

The same rule holds for objects. After a call to a method that may change memory, the tool forgets what
it knew about the fields of objects, except for what the `Ensures` says.

A proof also depends on the contracts it used. If `Half` is not proved, neither is a method that calls it:

```text
FAIL UsesHalf (nint 64): relies on the contract of Examples::Half, which is not proved
```

Correct the called method first, and the second message goes away.

## Loop invariants: what stays true on every turn

This method counts up to `n`, and promises to return `n`:

```csharp no-sample
public static int CountTo(int n)
{
    Contract.Requires(n >= 0);
    Contract.Ensures(Contract.Result<int>() == n);
    int i = 0;
    while (i < n)
        i++;
    return i;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let countTo (n: int) =
    Contract.Requires(n >= 0)
    Contract.Ensures(Contract.Result<int>() = n)
    let mutable i = 0
    while i < n do
        i <- i + 1
    i
```

```text
FAIL CountTo (nint 64): a loop still runs after 160 rounds at Examples::CountTo IL_0034 when n = 1073741824 (0x40000000)
```

The tool follows a loop turn by turn, and gives up after 160 turns. This loop can take two billion.

You can help it with two calls at the start of the loop body:

- `Prove.Invariant` says what is true each time the loop starts another turn, and also when it ends.
- `Prove.Decreases` names a number that gets smaller on every turn and never goes below zero. It shows that the
  loop ends.

```csharp no-sample
while (i < n)
{
    Prove.Invariant(0 <= i && i <= n);
    Prove.Decreases((long)n - i);
    i++;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
while i < n do
    Prove.Invariant(0 <= i && i <= n)
    Prove.Decreases(int64 n - int64 i)
    i <- i + 1
```

```text
ok   CountTo (nint 64): proved [347 ms]
```

Now the tool needs to look at one turn only. The invariant is true before the first turn. If it is true
before some turn, it is true after it. So it is true at the end, where `i < n` is false. From `i <= n` and
"not `i < n`" follows `i == n`, which is what the method promises.

<a id="declare-prove"></a>

### Declare the Prove class

`Prove` is not in the SDK. Add this file to your project. The methods do nothing when the program runs.
The tool recognizes them by their names:

<div class="lang-text" data-lang="csharp">

Put it in `Prove.cs`, and don't add a namespace. In a namespace, the tool doesn't recognize the class, and
ignores what you say with it.

</div>

<div class="lang-text" data-lang="fsharp">

Put it in `Prove.fs`, and list that file first in the `.fsproj`. Keep `namespace global` and the
`NoInlining` attributes. Without them the F# compiler removes the calls, or the tool doesn't recognize
them. It doesn't warn you, and proofs fail that should hold.

</div>

```csharp no-sample
using System;

sealed class ProveAttribute : Attribute;

sealed class ProveFailsAttribute(string reason) : Attribute
{
    public string Reason => reason;
}

static class Prove
{
    public static void Assume(bool condition) { }
    public static void UpTo(int length, int most) { }
    public static void Invariant(bool condition) { }
    public static void Decreases(long measure) { }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
namespace global

open System
open System.Runtime.CompilerServices

type ProveAttribute() =
    inherit Attribute()

type ProveFailsAttribute(reason: string) =
    inherit Attribute()
    member _.Reason = reason

type Prove =
    [<MethodImpl(MethodImplOptions.NoInlining)>]
    static member Assume(condition: bool) = ()

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    static member UpTo(length: int, most: int) = ()

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    static member Invariant(condition: bool) = ()

    [<MethodImpl(MethodImplOptions.NoInlining)>]
    static member Decreases(measure: int64) = ()
```

The other names in this file belong to [Prove a property](prove-more.html#prove-a-property).

### When a loop invariant is wrong

| Message | Meaning |
|---|---|
| `loop invariant fails on entry` | it is false before the first turn |
| `loop invariant is not preserved` | it is true before some turn and false after it |
| `loop measure does not decrease` | the number in `Decreases` stays the same or grows on some turn |
| `negative loop measure` | the number in `Decreases` can be below zero |
| `skipped: a loop invariant without Prove.Decreases` | add `Prove.Decreases` |

A frequent mistake is `i < n` in place of `i <= n`. After the last turn `i` equals `n`, so the tool says
`loop invariant is not preserved`.

## Assert and Assume

`Contract.Assert` says that something is true at this point of the method. The tool checks it, and a
`Debug.Assert` too:

```csharp no-sample
static int Next(int x)
{
    Contract.Requires(x >= 0);
    int y = x + 1;
    Contract.Assert(y > 0);
    return y;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let next (x: int) =
    Contract.Requires(x >= 0)
    let y = x + 1
    Contract.Assert(y > 0)
    y
```

```text
FAIL Next (nint 64): fails a Contract.Assert: y > 0 at Examples::Next IL_0037 when x = 2147483647 (0x7FFFFFFF)
```

<div class="lang-text" data-lang="fsharp">

For F#, [`ZeroProve`](prove-with-contracts.html#prove-on-every-build) keeps
`Contract.Assert` and `Contract.Assume` in the proof assembly even in Release.
The [manual configuration](prove-with-contracts.html#keep-the-contracts-in-the-compiled-program)
uses `DEBUG` to retain those calls and therefore selects the debug branches.

</div>

`Contract.Assume` also says that something is true, but the tool believes it without a check. Use it
for facts that the tool can't know, and only when you are sure. A wrong `Assume` makes a wrong
proof.

At the very start of a method, among the `Requires` lines, `Assert` and `Assume` count as conditions for
the caller, as `Requires` does.

## What a contract does when the program runs

In a normal build, nothing. The compiler removes the calls and their arguments, in C# and in F#.

In a build with `CONTRACTS_FULL`, a false `Requires` stops the program. This is what
`dotnet run -c Proof` prints for a call with a wrong argument, and a second argument of `Requires` that
explains it:

```text
Contract.Requires failed: 0 <= low && low <= high: low must not be above high
  in Average at Program.cs:18
```

`Assert` and `Assume` are also checked in a Debug build. .NET treats some of these calls differently. The
table is for a build with `CONTRACTS_FULL`:

| Call | In a native Zero program | On .NET 11 |
|---|---|---|
| `Requires` | checks the condition; false stops the program | always ends the program, even if the condition is true |
| `Assert`, `Assume` | check the condition; false stops the program | check the condition |
| `Ensures`, `Invariant`, `EnsuresOnThrow` | do nothing; only the tool reads them | always end the program |
| `Result`, `OldValue`, `ValueAtReturn` | return `default` | return `default` |
| `Requires<TException>` | doesn't compile (`CS0619`) | ends the program in every build |
| `ForAll`, `Exists` | normal methods | normal methods |

.NET ends the program because it expects an old tool, the Code Contracts rewriter, to have changed the
compiled file. So on [.NET](../../platforms/build-for-dotnet.html), define `CONTRACTS_FULL` only for the
version that DotNetProve reads, and don't run that version.

Be careful with an `Ensures` that uses a part of the result, such as
`Contract.Result<string>().Length`. In a native program with `CONTRACTS_FULL`, `Result` returns null, and
reading its length fails. This doesn't matter to DotNetProve, which doesn't run the program.

The contracts inside the SDK's own library never run, because that library is compiled without
`CONTRACTS_FULL`. The library has its own checks, and they work in every build.

## The other Contract members

`Contract.ForAll` and `Contract.Exists` state a condition for every item, or for at least one item, of a
range or a collection. `EnsuresOnThrow`, `ValueAtReturn`, `EndContractBlock`, `[Pure]` and
`[ContractClass]` compile as they do on .NET. The event `ContractFailed`, `ContractFailedEventArgs` and
`ContractHelper` don't exist in a native Zero program. If DotNetProve doesn't support a member that you
use, it says `skipped:` and the reason.
