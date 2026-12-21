---
title: Prove a property
index: 15
---

# Prove a property

You rewrote a simple method to make it faster. Do both versions give the same answer for every number, or
only for the numbers in your tests? This page shows how to ask DotNetProve that question.

A contract describes one method. A question about two methods needs another form: a small method that
returns `true` when your claim is right. You mark it `[Prove]`, and the tool searches for arguments that make
it return `false`. Such a method is called a **spec**, short for specification.

[State and prove contracts](prove-with-contracts.html) shows how to install the tool and run it. The outputs
below are from DotNetProve 0.1.13 and show only the lines for 64-bit computers.

## Compare a fast method with a simple one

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

## Limit the inputs with Assume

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

## Keep a known mistake under test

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

## Limit the length of a list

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

## Objects that refer to each other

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

## See also

- [Write contracts](write-contracts.html): describe one method and check its callers.
- [Understand what the prover says](prover-messages.html): what makes a spec fail, and what the tool can't
  check.
- [What is proved about the SDK's libraries](library-proofs.html): larger specs, from the SDK itself.
