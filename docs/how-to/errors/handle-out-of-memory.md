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

```csharp no-sample
using System;
using System.Collections.Generic;

// All the objects one request makes go here, up to 1 MB.
Arena memory = Arena.Create(1024, "request", maxCapacity: 1024 * 1024);

foreach (int count in new[] { 1000, 10_000_000, 2000 })
{
    var request = new Request { Memory = memory, Count = count };
    Exception error = Catch.Run(ref request, static (ref Request r) =>
    {
        // SAFETY: nothing made here is used after the Reset
        unsafe
        {
            using (r.Memory.AllocateObjectsHere())
                r.Sum = SumUpTo(r.Count);
        }
    });
    if (error == null)
        Console.WriteLine($"{count} numbers: {request.Sum}");
    else if (error is OutOfMemoryException)
        Console.WriteLine($"{count} numbers: too many");
    else
        throw error;
    unsafe { memory.Reset(); } // SAFETY: nothing from it is kept
}

// Makes a list of count numbers and adds them up.
static long SumUpTo(int count)
{
    var numbers = new List<int>();
    for (int i = 1; i <= count; i++)
        numbers.Add(i);
    long sum = 0;
    foreach (int number in numbers)
        sum += number;
    return sum;
}

struct Request
{
    public Arena Memory;
    public int Count;
    public long Sum;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System

// Makes a list of count numbers and adds them up.
let sumUpTo count =
    let numbers = ResizeArray<int>()
    for i in 1 .. count do
        numbers.Add i
    let mutable sum = 0L
    for number in numbers do
        sum <- sum + int64 number
    sum

[<Safety "nothing made in the scope is used after the Reset">]
let serve (memory: Arena) count =
    let result =
        Catch.result (fun () ->
            use _ = memory.AllocateObjectsHere()
            sumUpTo count)
    match result with
    | Ok sum -> printfn "%d numbers: %d" count sum
    | Error (:? OutOfMemoryException) -> printfn "%d numbers: too many" count
    | Error e -> raise e
    memory.Reset()

// All the objects one request makes go here, up to 1 MB.
let memory = Arena.Create(1024un, "request", maxCapacity = 1048576un)
for count in [ 1000; 10_000_000; 2000 ] do
    serve memory count
```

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
 Catch.Run returns   the OutOfMemoryException
 Reset               |                    |    empty, ready for request 3
```

What each part does:

- **`maxCapacity`** is the limit, in bytes. The first number, 1024, is only the size the arena
  starts with.
- **`AllocateObjectsHere()`** sends every object made in its block to the arena, so the list
  counts against the limit.
- **[`Catch.Run`](recover-from-errors.html)** returns the exception as a value. Without it, the
  exception ends the program.
- **`Reset()`** empties the arena after every request, whether it worked or not.

<div class="lang-text" data-lang="csharp">

The lambda is `static` and gets the request as a `ref` parameter. That way the call to `Catch.Run`
makes no object outside the arena. An object there would never be freed, and a server handles many
requests ([more about this form](free-memory-after-an-error.html#call-catch.run-without-making-objects)).

</div>

<div class="lang-text" data-lang="fsharp">

The function passed to `Catch.result` is itself a small object, made outside the arena for each
request, and it is never freed. For a server that handles very many requests, make that object in
an arena too
([how](free-memory-after-an-error.html#call-catch.run-without-making-objects)).

</div>

## Two rules

**Open the block inside the callback.** After a throw, `Catch.Run` sends new objects back to where
they went before it was called. If `AllocateObjectsHere()` is around `Catch.Run`, that is still the
full arena, and the first `new` after the failure throws again.

**Throw away what the request was building.** Memory can run out in the middle of any method, so a
half-built object may be in any state. If everything the request makes is in its arena, the
`Reset` takes care of that. The native SDK runs supported `finally` blocks.
With handlers disabled, a throw skips them, but `Catch.Run` still
[releases locks](clean-up-after-an-error.html#locks) taken inside.

<a id="what-throws-outofmemoryexception"></a>

## What throws OutOfMemoryException

| What the program does | When it throws |
|---|---|
| makes an object with `new` | the arena of the open `AllocateObjectsHere` block has reached its `maxCapacity`, or the end of the buffer it was made from; or the system has no more memory |
| takes memory directly from an arena created with `throwOnOutOfMemory: true` | the arena is full. Without that setting the call returns null instead ([Throw instead of checking for null](../memory/limit-an-arena.html#throw-instead-of-checking-for-null)) |
| uses [scratch memory](../../concepts/glossary.html#scratch-memory) with `Arena.Scratch` | it needs more than `Arena.ScratchMaxCapacity`, or than its buffer holds |
| makes an array or string longer than any can be, such as `new byte[int.MaxValue]` or `"x".PadLeft(int.MaxValue)` | always, as .NET does on x64. (.NET 11 on arm64 throws `OverflowException` for the string.) A negative array length throws `OverflowException`, as in .NET. |
| calls `NativeMemory.Alloc` or `Realloc` | the size is too large to compute, or the system has no memory to give |

If no `Catch.Run` is waiting, each of these ends the program with a message.

The message of a caught `OutOfMemoryException` is always the one .NET has, "Insufficient memory to
continue the execution of the program." It doesn't name the arena. All of them are one and the same
object, made by the first `Catch.Run`, because there may be no memory left to make a new one. So a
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
  `Catch.Run` notes what it has to clean up, the program ends even inside `Catch.Run`.
- **On the [.NET target](../platforms/build-for-dotnet.html)** (`ZeroTarget=dotnet`), ordinary
  objects go to .NET's garbage collector and don't count against the limit. Only memory taken from
  the arena directly does.
