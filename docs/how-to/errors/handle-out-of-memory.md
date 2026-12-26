---
title: Survive running out of memory
index: 5
---

# Survive running out of memory

A server builds a list from the data a client sends. One client sends enough for ten million
items. Without a limit, the program uses more and more memory until the system stops it, and all
the other clients lose their connection too.

This page shows how to give each request a limit. A request that needs more fails with an
`OutOfMemoryException`, and the server goes on with the next one.

## Give each request a limit

An [arena](../../concepts/glossary.html#arena) is a block of memory that you can empty in one
step, and it can have a maximum size. This program puts all the objects of a request in one arena
of at most 1 MB. A "request" here is only a number: how long a list to build.

<!-- sample: sdk/test/fixtures/temporarydocs/Requests.cs file -->
```csharp
using System;
using System.Collections.Generic;

// All the objects one request makes go here, up to 1 MB.
Arena memory = Arena.Create(1024, "request", maxCapacity: 1024 * 1024);

foreach (int count in new[] { 1000, 10_000_000, 2000 })
    Serve(memory, count);

static void Serve(Arena memory, int count)
{
    try
    {
        long sum = SumUpTo(memory, count);
        Console.WriteLine($"{count} numbers: {sum}");
    }
    catch (OutOfMemoryException)
    {
        Console.WriteLine($"{count} numbers: too many");
    }
}

// Makes a list of count numbers and adds them up.
static long SumUpTo(Arena memory, int count)
{
    using var scope = Temporary.Open(memory);
    var numbers = new List<int>();
    for (int i = 1; i <= count; i++)
        numbers.Add(i);
    long sum = 0;
    for (int i = 0; i < numbers.Count; i++)
        sum += numbers[i];
    return sum;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporarydocs/Requests.fs file -->
```fsharp no-check reason="The temporary_docs SDK test builds and runs both programs"
open System

// Makes a list of count numbers and adds them up.
let sumUpTo (memory: Arena) count =
    use scope = Temporary.Open(memory)
    let numbers = ResizeArray<int>()
    for i in 1 .. count do
        numbers.Add i
    let mutable sum = 0L
    for i in 0 .. numbers.Count - 1 do
        sum <- sum + int64 numbers[i]
    sum

let serve memory (count: int) =
    try
        let sum = sumUpTo memory count
        Console.Write count   // printfn would leave an object behind
        Console.Write " numbers: "
        Console.WriteLine sum
    with :? OutOfMemoryException ->
        Console.Write count
        Console.WriteLine " numbers: too many"

// All the objects one request makes go here, up to 1 MB.
let memory = Arena.Create(1024un, "request", maxCapacity = 1048576un)
for count in [ 1000; 10_000_000; 2000 ] do
    serve memory count
```

This needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](without-catch-blocks.html), and a
temporary scope can't use an arena of yours.

```text
1000 numbers: 500500
10000000 numbers: too many
2000 numbers: 2001000
```

The second request is refused, and the third one works again. This is what happens to the arena
during the second request:

```text
 the list grows      | numbers ... |      |    each larger array still fits
 the list grows      | numbers ... |######|    the next array doesn't fit:
                                               `new` throws
 the scope closes    |                    |    empty, ready for request 3
 catch               the OutOfMemoryException arrives
```

What each part does:

- **`maxCapacity`** is the limit, in bytes. The first number, 1024, is only the size the arena
  starts with.
- **`Temporary.Open(memory)`** opens a [temporary scope](../../concepts/glossary.html#temporary-scope) that uses the arena.
  Every object that `SumUpTo` makes from then on goes into it, so the list counts against the limit.
- **The scope closes when `SumUpTo` ends**, whether it returns or throws, and the arena is as empty as before. There is
  nothing to reset by hand. Only the sum leaves the function, and the build checks that.
- **The `try` is outside the scope**, so its handler can make objects again. It takes only `OutOfMemoryException`. Any
  other exception is copied out of the arena and goes on to the caller.

Neither a request that works nor one that is refused leaves an object outside the arena, so the server can handle
any number of them.

## If the build refuses the scope

The build checks every method that runs inside a temporary scope, and refuses what it can't check with
[`ZERO036`](../memory/fix-temporary-scope-errors.html). A `foreach` over a list is an example, which is why `SumUpTo` counts
with an index. For such code, open the scope with `OpenObjectScope()`. It frees the objects in the same way, but nobody
checks that none of them is used later, so it needs `unsafe`:

```csharp no-sample
long sum;
// SAFETY: only a number leaves the block
unsafe
{
    using (memory.OpenObjectScope())
        sum = SumWithAnyCode(count);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "only a number leaves the scope">]
let sumChecked (memory: Arena) count =
    use _ = memory.OpenObjectScope()
    sumWithAnyCode count
```

**Don't use `AllocateObjectsHere()` with a `Reset()` here.** After the `try`, an exception of another type skips the
`Reset`, and the arena stays full. A `Reset` in a `finally` runs before the caller's `catch`. The exception was made in
the arena too, so it is already freed when the caller reads it.

## Two rules

**Put the `try` around the scope, not inside it.** Inside the scope, new objects still go to the full arena. If the
handler stands there and makes an object, that `new` throws again.

**Throw away what the request was building.** Memory can run out in the middle of any method, so a half-built object
may be in any state. If everything the request makes is in its scope, it is gone when the scope closes. `finally`
blocks still run, and a `lock` is released.

In a native library, and in the other builds [where handlers don't run](without-catch-blocks.html), use `Catch.Run`
in place of the `try`, with the scope inside its callback. A `Temporary.Open` scope is freed there too. An
`OpenObjectScope()` isn't, because the exception skips the end of its `using`. Call `memory.Reset()` after `Catch.Run`,
when you have finished with the exception it returned.

<a id="what-throws-outofmemoryexception"></a>

## What throws OutOfMemoryException

| What the program does | When it throws |
|---|---|
| makes an object with `new` | the arena of the open scope has reached its `maxCapacity`, or the end of the buffer it was made from; or the system has no more memory |
| takes memory directly from an arena created with `throwOnOutOfMemory: true` | the arena is full. Without that setting the call returns null instead ([Throw instead of checking for null](../memory/limit-an-arena.html#throw-instead-of-checking-for-null)) |
| uses [scratch memory](../../concepts/glossary.html#scratch-memory) with `Arena.Scratch` | it needs more than `Arena.ScratchMaxCapacity`, or than its buffer holds |
| makes an array or string longer than any can be, such as `new byte[int.MaxValue]` or `"x".PadLeft(int.MaxValue)` | always, as .NET does on x64. (.NET 11 on arm64 throws `OverflowException` for the string.) A negative array length throws `OverflowException`, as in .NET. |
| calls `NativeMemory.Alloc` or `Realloc` | the size is too large to compute, or the system has no memory to give |

If no handler is waiting, each of these ends the program with a message.

The message of a caught `OutOfMemoryException` is always the one .NET has, "Insufficient memory to
continue the execution of the program." It doesn't name the arena. All of them are one and the same
object, made by the first `try` or `Catch.Run`, because there may be no memory left to make a new one. So a
program that runs out again and again doesn't grow because of it.

<a id="when-running-out-still-ends-the-program"></a>

## When it can't be caught

- **The limit counts for objects in the arena, not for the whole program.** On Linux and macOS the
  system usually promises memory even when it has none left, and stops the program later. So don't
  expect an `OutOfMemoryException` from a full computer. A limit on an arena is what makes running
  out something the program sees.
- **If the ordinary heap itself is full**, you get the exception, but no memory back: what `new`
  made outside an arena is never freed.
- **Some memory the program can't go on without.** If there is none for a new
  [fiber's](../../concepts/glossary.html#fiber) stack, for the record of a new thread, for the
  objects of a static constructor, for the table of locked objects, or for the list in which
  `Catch.Run` notes what it has to clean up, the program ends even inside a `try`.
- **On the [.NET target](../platforms/build-for-dotnet.html)** (`ZeroTarget=dotnet`), ordinary
  objects go to .NET's garbage collector and don't count against the limit. Only memory taken from
  the arena directly does.
