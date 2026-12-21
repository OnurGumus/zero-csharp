---
title: Understand what the prover says
index: 18
---

# Understand what the prover says

DotNetProve printed a line that you don't understand, or it refuses to check a method. Look up the message here. If
you haven't used the tool yet, start with [State and prove contracts](prove-with-contracts.html).

Every checked method gets one line for each kind of computer. The line starts with `ok` or `FAIL`:

```text
FAIL Half (nint 64): breaks its Ensures (IL_0029) at Examples::Half when x = 1440954945 (0x55E33A41) [25 ms]
```

The parts are the method, the kind of computer (`nint 64` is a 64-bit one), the problem, the place in the compiled code,
the inputs that cause it, and the time the check took. A method can have several problems, each on its own line.
[Read a counterexample](prove-with-contracts.html#read-a-counterexample) explains how the inputs are written.

## Results that are not problems

| Message | Meaning |
|---|---|
| `proved` | no allowed input breaks the claim |
| `proved (with the contracts of X)` | the same. The proof used the contract of `X` and not its code. `X` is checked too. |
| `proved for spans up to 4 items` | nothing is known about longer ones; see [Limit the length of a list](prove-a-property.html#limit-the-length-of-a-list) |
| `fails, as it must` | a `[ProveFails]` method failed for the expected reason |
| `note: ... proving against 10.0.13's CoreLib` | the tool used .NET's basic library. [Name the SDK's library](prove-with-contracts.html#check-with-one-command) for an exact result. |

If a method is missing from the output, it has no contract and no mark, and
[it was not checked](prove-with-contracts.html#which-methods-are-checked).

## Contracts and specs

| Message | What to do |
|---|---|
| `breaks its Ensures` | the method doesn't keep its promise. Correct the method or the promise. |
| `breaks the Requires of X` | this method calls `X` with an input that `X` doesn't allow. Check the input first, or ask your own caller for it with a `Requires`. |
| `breaks the invariant of X` | the method leaves an object in a state that its `Invariant` lines exclude |
| `breaks the invariant of X before calling Y` | the object isn't valid at the moment another of its methods is called |
| `relies on the contract of X, which is not proved` | correct `X` first |
| `relies on the object checks in X, which is not proved` | in a program with an invariant, the tool also checks other code that might change the object, and it couldn't follow `X`. Two things cause this often: an `async` method or lambda, also one that has nothing to do with the object, and in F# a `printfn` with a value of the object. Move the class to a library of its own, or print with `Console.WriteLine`. |
| `returns false` | the claim of a `[Prove]` method is wrong for this input |
| `fails a Contract.Assert` | the condition is false at that point |
| `should fail but proved`, `should fail but ...` | a `[ProveFails]` method didn't fail, or failed for another reason |

## Mistakes in the code

The tool looks for these in every method it checks, whatever the contract says:

| Message | Cause |
|---|---|
| `divides by zero` | |
| `divides MinValue by -1` | the result is one too large for the type |
| `reads the Length of null`, `reads an element of null`, `calls X of null` | an object or array can be null. Exclude it with a check, or with `Contract.Requires(x != null)`. |
| `reads an array out of range` | the index can be negative or too large |
| `reads outside its memory`, `writes outside its memory` | code that skips the range check, such as `Unsafe.Add`, can leave the array. The program itself wouldn't notice. |
| `makes an array of negative length`, `makes an array longer than Array.MaxLength` | `new T[n]` with a wrong `n` |
| `casts a Rect to Square` | the object can be of another class |
| `throws X`, `calls FailFast` | the method can end with an exception or stop the program |

A shift by as many bits as the type has, or more, is a failure too. So is an exception that the method throws on purpose;
[Prove which exceptions can escape](prove-which-exceptions-escape.html) shows how to allow it.

An argument in C# can be null, unless the code excludes it. In F# the tool takes arguments of F# types and arrays as not
null, because F# code can't pass null for them. The exceptions are a class with `[<AllowNullLiteral>]`, which can be
null, and `Unchecked.defaultof`, which the tool doesn't take into account.

## Loops

| Message | What to do |
|---|---|
| `a loop still runs after 160 rounds` | the tool follows only 160 turns. Limit the length with [`Prove.UpTo`](prove-a-property.html#limit-the-length-of-a-list), or add a [loop invariant](write-contracts.html#loop-invariants-what-stays-true-on-every-turn). |
| `loop invariant ...`, `loop measure ...` | see [When a loop invariant is wrong](write-contracts.html#when-a-loop-invariant-is-wrong) |
| `z3 says unknown` | the question was too hard, or the time was over. Make the condition simpler, or give more time with `--timeout`. |

The input shown for a loop that is too long is often strange. It is only an example of an input with many turns.

## Skipped methods

`skipped:` means that nothing was checked. The reason follows. It counts as a failure, so that you notice it. Frequent
reasons:

| What is in the method | What you can do |
|---|---|
| a call to code that isn't in the files you named: `not in the assemblies given` | add the library with [`--ref`](prove-with-contracts.html#change-what-the-tool-does) |
| `a loop invariant without Prove.Decreases` | add `Prove.Decreases` |
| a type it doesn't know, for example `a List<string> input` | move the calculation into a method that takes numbers, spans or arrays of numbers |
| a call to a class or interface that others can extend | see below |
| `native Zero does not run catch handlers` | see [Check a method that recovers](prove-which-exceptions-escape.html#check-a-method-that-recovers) |

DotNetProve's own page about
[supported code](https://onurgumus.github.io/DotNetProve/reference/support.html) has the full list for strings, arrays,
floating-point numbers and other types.

<a id="class-hierarchies"></a>

### Classes with several versions of a method

When a method calls `shape.Area()`, the code that runs depends on the class of the object. The tool can check this only
if it knows all the classes. That is so when no other program can add one: the base class isn't public, or has no public
or protected constructor, and every class derived from it is `sealed` or closed in the same way. It then tries every
class, and null.

A public interface can always get another implementation, so such a call is skipped. In a native Zero program the tool can
follow a call through an `internal` interface if it finds all the implementations. On .NET it doesn't, because
implementations can be added while the program runs.

## What a proof doesn't cover

- **Methods without a contract or a mark.** They aren't checked.
- **What you didn't write down.** A contract that says little proves little.
- **Long linked lists.** The tool imagines at most 4 objects of each type that your code didn't make. A method that needs
  more fails with `reaches more Link objects than the 4 modelled`. `--object-limit` changes the number.
- **Special processor instructions.** Many fast methods have a version for the special instructions of a processor and one
  without. The tool checks the one without. That is the version that 8-bit, 16-bit and 32-bit computers use, and perhaps
  not the one on your PC.
- **Memory and time.** A proved method can still run out of memory, or be slow.
- **Changes by a called method.** After a call to a method that may write to memory, the tool forgets what it knew about
  objects. If a proof fails because of that, promise in the `Ensures` of the called method what stays the same.
