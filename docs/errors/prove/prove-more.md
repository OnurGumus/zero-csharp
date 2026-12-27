---
title: Prove results, exceptions and lifetimes
index: 3
---

# Prove results, exceptions and lifetimes

[State and prove contracts](prove-with-contracts.html) shows how the prover DotNetProve looks for an input that breaks
a promise. It can check other statements too. This page shows three of them:

- [A fast method gives the same answers as a simple one](#prove-a-property).
- [A method throws only the exceptions you allow](#prove-which-exceptions-can-escape), or none.
- [No reference to freed memory is kept](#prove-that-nothing-outlives-its-scope) after a scope ends.

## Prove a property

You rewrote a simple method to make it faster. Do both versions give the same answer for every number, or
only for the numbers in your tests? This part shows how to ask DotNetProve that question.

A contract describes one method. A question about two methods needs another form: a small method that
returns `true` when your claim is right. You mark it `[Prove]`, and the tool searches for arguments that make
it return `false`. Such a method is called a **spec**, short for specification.

[State and prove contracts](prove-with-contracts.html) shows how to install the tool and run it. The outputs
below are from DotNetProve 0.1.13 and show only the lines for 64-bit computers.

### Compare a fast method with a simple one

A program sorts numbers into 8 slots. The simple version takes the remainder of a division by 8. The fast one
keeps the lowest three bits of the number, which avoids the division:

```csharp no-sample
static class Slots
{
    // Which of 8 slots a number belongs to.
    public static int Simple(int x) => x % 8;
    public static int Fast(int x) => x & 7;
}

static class SlotSpecs
{
    [Prove]
    static bool FastIsSimple(int x) => Slots.Fast(x) == Slots.Simple(x);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
// Which of 8 slots a number belongs to.
let simple (x: int) = x % 8
let fast (x: int) = x &&& 7

[<Prove>]
let fastIsSimple (x: int) = (fast x = simple x)
```

`[Prove]` isn't in the SDK. Add the
[file that declares it](write-contracts.html#declare-prove) to your project first. Then build and run
the tool as before:

```text
FAIL FastIsSimple (nint 64): returns false at SlotSpecs::FastIsSimple when x = -2147483641 (0x80000007)
```

The two are different for a negative number. The remainder is -1, and the lowest three bits give 7. A test
with 0, 5 and 21 would not have shown it.

The program never calls the spec. The tool only reads it, and it can be private.

### Limit the inputs with Assume

Perhaps your numbers are never negative. Say so with `Prove.Assume`. The tool then looks only at inputs for which
the condition is true:

```csharp no-sample
[Prove]
static bool FastIsSimpleFromZero(int x)
{
    Prove.Assume(x >= 0);
    return Slots.Fast(x) == Slots.Simple(x);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Prove>]
let fastIsSimpleFromZero (x: int) =
    Prove.Assume(x >= 0)
    fast x = simple x
```

```text
ok   FastIsSimpleFromZero (nint 64): proved [275 ms]
```

The proof now depends on that condition. Nothing checks that the rest of your program keeps to it. To have
the callers checked as well, put
[`Contract.Requires(x >= 0)`](write-contracts.html#requires-what-the-caller-must-make-true) in `Fast`.

### Keep a known mistake under test

You can also write down that something is wrong. A method marked `[ProveFails]` must fail, and the message must
contain the text you give:

```csharp no-sample
[ProveFails("returns false")]
static bool FastIsSimpleBelowZero(int x)
{
    Prove.Assume(x < 0);
    return Slots.Fast(x) == Slots.Simple(x);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<ProveFails("returns false")>]
let fastIsSimpleBelowZero (x: int) =
    Prove.Assume(x < 0)
    fast x = simple x
```

```text
ok   FastIsSimpleBelowZero (nint 64): fails, as it must: returns false at SlotSpecs::FastIsSimpleBelowZero when x = -2147483641 (0x80000007)
```

This documents the limit of the fast version. If somebody changes `Fast` so that negative numbers work, the
line becomes `should fail but proved`, and you know that the comment and the spec are out of date.

A text that starts with `skipped:` says that the tool can't check the method, and why.

### Limit the length of a list

This method adds up bytes. The spec says that the total lies between 0 and 255 times the number of bytes. A
`ReadOnlySpan<byte>` is a view of some bytes in a row, for example of an array:

```csharp no-sample
public static int Total(ReadOnlySpan<byte> values)
{
    int total = 0;
    for (int i = 0; i < values.Length; i++)
        total += values[i];
    return total;
}

[Prove]
static bool TotalIsInRange(ReadOnlySpan<byte> values)
{
    int total = Total(values);
    return total >= 0 && total <= values.Length * 255;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let total (values: ReadOnlySpan<byte>) =
    let mutable sum = 0
    for i in 0 .. values.Length - 1 do
        sum <- sum + int values[i]
    sum

[<Prove>]
let totalIsInRange (values: ReadOnlySpan<byte>) =
    let sum = total values
    sum >= 0 && sum <= values.Length * 255
```

```text
FAIL TotalIsInRange (nint 64): a loop still runs after 160 rounds at Sums::Total IL_0016 when values = 1073741824 items [00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 ...]
```

The tool follows a loop turn by turn and stops after 160 turns. The span can have a billion items. Add one line
at the start of the spec to look only at short spans:

```csharp no-sample
Prove.UpTo(values.Length, 4);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
Prove.UpTo(values.Length, 4)
```

```text
ok   TotalIsInRange (nint 64): proved for spans up to 4 items [277 ms]
```

Read this result carefully. It covers every span of up to 4 items with every possible content, and nothing
longer. This claim is in fact false for a very long span, because the total becomes too large for an `int`. For
a proof without a limit, use a
[loop invariant](write-contracts.html#loop-invariants-what-stays-true-on-every-turn).

### Objects that refer to each other

The tool also tries objects that point at each other in unusual ways. Tests rarely do that. A `Link` has a
value and a reference to the next link:

```csharp no-sample
sealed class Link
{
    public int Value;
    public Link Next;
}

[Prove]
static bool WriteThroughNext(Link a)
{
    if (a == null || a.Next == null)
        return true;
    a.Value = 1;
    a.Next.Value = 2;
    return a.Value == 1;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<AllowNullLiteral>]
type Link(value: int, next: Link) =
    member val Value = value with get, set
    member val Next = next with get, set

[<Prove>]
let writeThroughNext (a: Link) =
    if isNull a || isNull a.Next then
        true
    else
        a.Value <- 1
        a.Next.Value <- 2
        a.Value = 1
```

The spec claims that a change to the next link leaves the first one alone. The tool finds a case where it
doesn't:

```text
FAIL WriteThroughNext (nint 64): returns false at Links::WriteThroughNext when a = { Value = 0, Next = a }
```

`Next = a` means that the link points at itself. The second write then changes the same object as the first.

The tool imagines at most 4 objects of each type that your code didn't make. So it can't prove a method that
walks through a whole linked list, because the list can be longer or go round in a circle.

## Prove which exceptions can escape

An exception that [nobody handles](../recover-from-errors.html) stops the whole program. So it helps to know that a
method never throws, for any input. You mark the method, and DotNetProve searches for an input that makes it throw.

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

### Check that a method never throws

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

### Allow certain exceptions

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

### Require an exception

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

### Check a method that recovers

In a native Zero program you recover from an exception with
[`Catch.Run`](../recover-from-errors.html). It runs a function, and returns the exception or null. The tool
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

The first line says that no exception gets out. The second is a [spec](#prove-a-property) about the value
that you get after an error: it is 0.

<div class="lang-text" data-lang="fsharp">

The tool doesn't understand `Catch.result`. It says `skipped: functional collection element of type
System.Exception`. Use `Catch.Run` in the code that you want checked.

</div>

If the method throws the returned exception again, the exception does get out, and `[NoThrow]` fails with
`throws System.DivideByZeroException`.

#### Recovery in async code

[`Catch.RunAsync`](../catch-errors-in-async-code.html) works too, in a spec that returns a task. This one also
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

### Limits

- **`catch` blocks.** For a native Zero program the tool says `skipped: native Zero does not run catch handlers`.
  For a program that [runs on .NET](../../platforms/build-for-dotnet.html) it can check them. Such a proof says
  nothing about the native program.
- **`Catch.Run`.** The tool must be able to see the function you pass. The function must not be async, and what
  it uses and returns must be plain values such as numbers.
- **Cleanup that is delayed.** The tool leaves code with `Catch.Defer` undecided.
- **WebAssembly.** `Catch.Run` can recover there from SDK 0.26.0 on, if the browser or host supports WebAssembly
  exceptions. With SDK 0.25.0 and older, the program ends. The tool reads which one applies from the library that you
  pass with `--corelib`. A fault of the processor, called a trap, still ends the program. An async function that has to
  wait fails at the first wait.
- **UEFI.** The tool leaves faults of the processor undecided.

## Prove that nothing outlives its scope

Your program reads a million rows from a database. It frees the memory of each row before it reads the next.
If some code keeps a string of an earlier row, that string points at memory that was freed, and it may
suddenly contain part of another row.

The mark `[NoEscape]` says that this can't happen in a method. DotNetProve then checks it, without running the
program and without a database.

This part is about code that frees memory itself with `OpenObjectScope`. If you use
[`Temporary.Open`](../../memory/temporary/temporary-scopes.html), the build already checks it, and you don't need a mark.

### The method that is checked

An [arena](../../reference/glossary.html#arena) is a block of memory for many objects, and a
[scope](../../reference/glossary.html#object-scope) is a part of the program between opening and closing. All
objects made while the scope is open are freed together when it closes. This method makes a string in a scope,
and returns only its length:

```csharp no-sample
[NoEscape]
public static int Length(Arena arena, int stars)
{
    // SAFETY: only a number leaves the scope.
    unsafe
    {
        using var row = arena.OpenObjectScope();
        string text = new string('*', stars);
        return text.Length;
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<NoEscape; Safety "only a number leaves the scope">]
let length (arena: Arena) (stars: int) =
    use row = arena.OpenObjectScope()
    let text = System.String('*', stars)
    text.Length
```

`using`, or `use` in F#, closes the scope at the end of the method. C# asks for `unsafe` around
`OpenObjectScope`, because the compiler can't check what the scope frees. `NoEscape` is in the SDK, so you
don't declare it.

[Run DotNetProve](prove-with-contracts.html#check-with-one-command) on the program. The outputs in this part are
from version 0.1.13 and show only the lines for 64-bit computers.

```text
ok   Length (nint 64): proved [54 ms]
```

The length is a number. It is copied out, and nothing refers to the freed string.

### The mistake

Now the method also keeps the text in a static field, perhaps to show it later:

```csharp no-sample
static string s_last = "";

[NoEscape]
public static int Remember(Arena arena, int stars)
{
    unsafe
    {
        using var row = arena.OpenObjectScope();
        string text = new string('*', stars);
        s_last = text;
        return text.Length;
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
let mutable last = ""

[<NoEscape; Safety "wrong on purpose: last keeps the text">]
let remember (arena: Arena) (stars: int) =
    use row = arena.OpenObjectScope()
    let text = System.String('*', stars)
    last <- text
    text.Length
```

The static field lives as long as the program. The string is freed at the end of the method:

```text
FAIL Remember (nint 64): [NoEscape] possible arena escape through a static field at Rows::Remember IL_0011
```

Returning the string is the same mistake, and the tool says `possible arena escape through the return value`.

### Keep a copy

To keep a string, copy it out of the scope with `CopyOut` while the scope is still open:

```csharp no-sample
[NoEscape]
public static string Keep(Arena arena, int stars)
{
    // SAFETY: only the copy leaves the scope.
    unsafe
    {
        using var row = arena.OpenObjectScope();
        string text = new string('*', stars);
        return row.CopyOut(text);
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<NoEscape; Safety "only the copy leaves the scope">]
let keep (arena: Arena) (stars: int) =
    use row = arena.OpenObjectScope()
    let text = System.String('*', stars)
    row.CopyOut text
```

```text
ok   Keep (nint 64): proved [54 ms]
```

The copy is made in the memory that was in use before the scope was opened. That memory has to live at least as
long as you need the copy.

<a id="check-row-lifetimes-with-noescape"></a>

### Check a method that reads database rows

With the package `ZeroCSharp.Data` the method looks the same. `reader.GetString(0)` makes the string for the current
row in the open scope. In the C# version, `Name(reader)` is a small method that calls it, and the tool follows that
call:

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

Give the tool every library that your method calls, with one more `--ref` for each. For this one it is
`--ref bin/Proof/zero03/ZeroCSharp.Data.dll`. `--only ArenaRowCopy` checks this method alone.
[Read many database rows](../../guides/packages/databases.html#read-many-database-rows-without-using-more-and-more-memory) shows the whole loop.

### What the results mean

| Result | Meaning |
|---|---|
| `proved` | no reference that the tool knows of outlives the scope, when the method runs to its end. Making objects inside the scope is allowed. |
| `possible arena escape` | the method may return, store or use a reference for too long. Look at the method that the line names. |
| `skipped` | the method was not checked. This happens when the tool can't read a method that is called, when there is a scope inside a scope, and in `async` methods. |

The tool is strict. It refuses every store of such a reference into a field or an array, even if that object is
freed just as early.

A proof covers less than you may think:

- It doesn't cover what happens when an exception leaves the method early.
- It doesn't look at memory that a database library written in C manages itself.
- It trusts the description of the SDK's own methods that is built into the tool.

So keep the [checks that work while the program runs](../../memory/checks/catch-arena-mistakes.html). A method that is proved
here is also not always accepted in a `Temporary.Open()` scope, because the SDK's build check knows other methods than
DotNetProve does.

To check that a method makes no objects at all, use
[NoAlloc](../../memory/checks/check-a-method-never-allocates.html).

## See also

- [Write contracts](write-contracts.html): describe one method and check its callers.
- [Understand what the prover says](prover-messages.html): what makes a spec fail, and what the tool can't
  check.
- [What is proved about the SDK's libraries](library-proofs.html): larger specs, from the SDK itself.
- [Recover from errors](../recover-from-errors.html): how `Catch.Run` works.
- [Fix objects that outlive a scope](../../memory/arenas/fix-objects-that-outlive-a-scope.html): what to change when you find this
  mistake.
- [Check ownership and borrowing](check-ownership.html): the related mistake where two parts of a program
  change one list.
