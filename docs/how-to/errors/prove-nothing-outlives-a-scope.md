---
title: Prove that nothing outlives its scope
index: 17
---

# Prove that nothing outlives its scope

Your program reads a million rows from a database. It frees the memory of each row before it reads the next.
If some code keeps a string of an earlier row, that string points at memory that was freed, and it may
suddenly contain part of another row.

The mark `[NoEscape]` says that this can't happen in a method. DotNetProve then checks it, without running the
program and without a database.

This page is about code that frees memory itself with `OpenObjectScope`. If you use
[`Temporary.Open`](../memory/temporary-scopes.html), the build already checks it, and you don't need a mark.

## The method that is checked

An [arena](../../concepts/glossary.html#arena) is a block of memory for many objects, and a
[scope](../../concepts/glossary.html#object-scope) is a part of the program between opening and closing. All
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

[Run DotNetProve](prove-with-contracts.html#check-with-one-command) on the program. The outputs on this page are
from version 0.1.13 and show only the lines for 64-bit computers.

```text
ok   Length (nint 64): proved [54 ms]
```

The length is a number. It is copied out, and nothing refers to the freed string.

## The mistake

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

## Keep a copy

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

## Check a method that reads database rows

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
[Read many database rows](../libraries/read-many-database-rows.html) shows the whole loop.

## What the results mean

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

So keep the [checks that work while the program runs](../memory/catch-arena-mistakes.html). A method that is proved
here is also not always accepted in a `Temporary.Open()` scope, because the SDK's build check knows other methods than
DotNetProve does.

To check that a method makes no objects at all, use
[NoAlloc](../memory/check-a-method-never-allocates.html).

## See also

- [Fix objects that outlive a scope](../memory/fix-objects-that-outlive-a-scope.html): what to change when you find this
  mistake.
- [Check ownership and borrowing](../memory/check-ownership.html): the related mistake where two parts of a program
  change one list.
