---
title: Prove which exceptions can escape
index: 16
---

# Prove which exceptions can escape

In a native Zero program, an exception that nobody handles stops the whole program, and
[`catch` blocks don't run](recover-from-errors.html). So it helps to know that a method never throws, for
any input. You mark the method, and DotNetProve searches for an input that makes it throw.

| Mark | Claim |
|---|---|
| `[NoThrow]` | [the method never throws](#check-for-exceptions-with-nothrow) |
| `[Throws(typeof(X))]` | [the method returns normally, or throws exactly `X`](#limit-the-exceptions-that-can-escape) |
| `[MustThrow(typeof(X))]` | [the method always throws exactly `X`](#check-which-exception-an-invalid-input-triggers) |

The SDK contains these marks, so you don't declare anything. They do nothing by themselves: you need to run the
tool. [State and prove contracts](prove-with-contracts.html) shows how. The outputs below are from
DotNetProve 0.1.13 and show only the lines for 64-bit computers. The older version 0.1.3 ignores these
marks without a message.

<a id="check-for-exceptions-with-nothrow"></a>

## Check that a method never throws

This method divides a bill:

```csharp no-sample
[NoThrow]
public static int Share(int total, int people) => total / people;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<NoThrow>]
let share (total: int) (people: int) = total / people
```

```text
FAIL Share (nint 64): divides by zero at Bill::Share IL_0002 when total = 0 (0x0), people = 0 (0x0)
       divides MinValue by -1 at Bill::Share IL_0002 when total = -2147483648 (0x80000000), people = -1 (0xFFFFFFFF)
```

You probably expected the first problem. The second one is easy to miss: the smallest `int` divided by -1 is one
larger than the largest `int`, and .NET throws an `OverflowException` for it. A check for `people == 0` alone
would leave it in. This one excludes both:

```csharp no-sample
[NoThrow]
public static int Share(int total, int people)
    => people <= 0 ? 0 : total / people;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<NoThrow>]
let share (total: int) (people: int) =
    if people <= 0 then 0 else total / people
```

```text
ok   Share (nint 64): proved [236 ms]
```

You can also leave the check to the caller, with
[`Contract.Requires(people > 0)`](write-contracts.html#requires-what-the-caller-must-make-true). The tool
then proves `[NoThrow]` for the inputs that the `Requires` allows.

If the method calls another method that has a contract, mark that one `[NoThrow]` too. Otherwise you see:

```text
FAIL UsesHalf (nint 64): calls Bill::Half, whose contract doesn't say [NoThrow] at Bill::UsesHalf IL_0005 when x = 0 (0x0)
```

A proof doesn't cover a program that runs out of memory or of stack space.

<a id="limit-the-exceptions-that-can-escape"></a>

## Allow certain exceptions

A method that checks its arguments is meant to throw. List the exceptions that it may throw, one mark for
each:

```csharp no-sample
public static char Initial(string name)
{
    ArgumentException.ThrowIfNullOrEmpty(name);
    return name[0];
}

[Throws(typeof(ArgumentNullException))]
static char InitialNull(string name) => Initial(name);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let initial (name: string) =
    ArgumentException.ThrowIfNullOrEmpty name
    name[0]

[<Throws(typeof<ArgumentNullException>)>]
let initialNull (name: string) = initial name
```

One is missing. An empty string throws an `ArgumentException`:

```text
FAIL InitialNull (nint 64): throws System.ArgumentException outside the [Throws] list at Names::Initial IL_0006 when name = "" (0 chars)
```

`ArgumentNullException` is a kind of `ArgumentException`, but the list is exact, so you need both:

```csharp no-sample
[Throws(typeof(ArgumentNullException))]
[Throws(typeof(ArgumentException))]
static char InitialBoth(string name) => Initial(name);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Throws(typeof<ArgumentNullException>); Throws(typeof<ArgumentException>)>]
let initialBoth (name: string) = initial name
```

```text
ok   InitialBoth (nint 64): proved [11 ms]
```

The marks are on a second method that only calls `Initial`. This way every string is tried. In `Initial` itself,
the argument check at the top counts as a [`Requires`](write-contracts.html#argument-checks-that-you-already-have),
so the tool would look only at strings that pass it.

The tool can also write the list for you. Add `--suggest` and the name of a method:

```bash
dotnet prove --suggest --only Initial obj/Proof/zero03/Names.dll
```

```text
Program.cs(93) Suggestions for Names::Initial(String)Char (nint 64)
  Proved  [Pure]
  Proved  [NoAlloc]
  Proved  [Throws(typeof(global::System.ArgumentException)), Throws(typeof(global::System.ArgumentNullException))]
```

`[Pure]` means that the method changes nothing, and `[NoAlloc]` that it makes no objects. The DotNetProve
extension for VS Code offers the same with the command **DotNetProve: Discover Contracts**.

<a id="check-which-exception-an-invalid-input-triggers"></a>

## Require an exception

`[MustThrow]` is for the opposite claim: a wrong input is always refused, and with the right exception. This spec
says that `Array.Clear` refuses a null array, whatever the other two arguments are:

```csharp no-sample
[MustThrow(typeof(ArgumentNullException))]
static void ClearNull(int index, int length)
    => Array.Clear(null, index, length);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<MustThrow(typeof<ArgumentNullException>)>]
let clearNull (index: int) (length: int) = Array.Clear(null, index, length)
```

```text
ok   ClearNull (nint 64): proved [15 ms]
```

A normal return, another exception or a call to `FailFast` makes the check fail. The tool reads your compiled code.
In the finished native program such an exception can still end the program.

## Check a method that recovers

In a native Zero program you recover from an exception with
[`Catch.Run`](recover-from-errors.html). It runs a function, and returns the exception or null. The tool
understands it, if it can read the SDK's library. So use the
[command with `-t:Prove`](prove-with-contracts.html#check-with-one-command). With the short command you see
`skipped: a call to Catch::Run`.

```csharp no-sample
[NoThrow]
public static int ShareOrZero(int total, int people)
{
    Catch.Run(() => total / people, out int share);
    return share;
}

[Prove]
static bool NobodyMeansZero(int total) => ShareOrZero(total, 0) == 0;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<NoThrow>]
let shareOrZero (total: int) (people: int) =
    let mutable share = 0
    Catch.Run((fun () -> total / people), &share) |> ignore
    share

[<Prove>]
let nobodyMeansZero (total: int) = shareOrZero total 0 = 0
```

```text
ok   ShareOrZero (nint 64): proved [45 ms]
ok   NobodyMeansZero (nint 64): proved [19 ms]
```

The first line says that no exception gets out. The second is a [spec](prove-a-property.html) about the value
that you get after an error: it is 0.

<div class="lang-text" data-lang="fsharp">

The tool doesn't understand `Catch.result`. It says `skipped: functional collection element of type
System.Exception`. Use `Catch.Run` in the code that you want checked.

</div>

If the method throws the returned exception again, the exception does get out, and `[NoThrow]` fails with
`throws System.DivideByZeroException`.

### Recovery in async code

[`Catch.RunAsync`](catch-errors-in-async-code.html) works too, in a spec that returns a task. This one also
tries both values of `cancel`:

```csharp no-sample
[Prove]
static async Task<bool> Cancelled(bool cancel)
{
    var token = new CancellationToken(cancel);
    Exception error = await Catch.RunAsync(async () =>
    {
        await Task.Yield();
        token.ThrowIfCancellationRequested();
    });
    return cancel == (error is OperationCanceledException);
}
```

```text
ok   Cancelled (nint 64): proved [45 ms]
```

The tool follows one chain of tasks that it can see. It can't check timers, a `CancellationTokenSource` that is
cancelled while the program runs, or tasks that run at the same time.

## Limits

- **`catch` blocks.** For a native Zero program the tool says `skipped: native Zero does not run catch handlers`.
  For a program that [runs on .NET](../platforms/build-for-dotnet.html) it can check them. Such a proof says
  nothing about the native program.
- **`Catch.Run`.** The tool must be able to see the function you pass. The function must not be async, and what
  it uses and returns must be plain values such as numbers.
- **Cleanup that is delayed.** The tool leaves code with `Catch.Defer` undecided.
- **WebAssembly.** `Catch.Run` can recover there from SDK 0.26.0 on, if the browser or host supports WebAssembly
  exceptions. With SDK 0.25.0 and older, the program ends. The tool reads which one applies from the library that you
  pass with `--corelib`. A fault of the processor, called a trap, still ends the program. An async function that has to
  wait fails at the first wait.
- **UEFI.** The tool leaves faults of the processor undecided.

## See also

- [Recover from errors](recover-from-errors.html): how `Catch.Run` works.
- [Understand what the prover says](prover-messages.html): the other messages.
