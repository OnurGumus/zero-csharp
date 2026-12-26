---
title: Limit how much memory an arena uses
index: 8
---

# Limit how much memory an arena uses

An [arena](../../concepts/glossary.html#arena) asks the system for more memory whenever it is full. If
your program reads a file or a request that is much bigger than you expected, the arena grows with it.
On Linux and macOS the system almost never refuses, so the program can use up the machine's memory
until the system kills it, without a message.

You can give an arena a largest size. This page shows how, what happens when the arena reaches it, and
how to see how much memory your program needs.

## Give an arena a largest size

Pass `maxCapacity` when you create the arena. This one starts with 256 bytes and may grow to 1,024:

```csharp no-sample
Arena arena = Arena.Create(256, "request", maxCapacity: 1024);
ArenaList<int> numbers = ArenaList<int>.Create(arena);
int added = 0;
while (numbers.Add(added))
    added++;
Console.WriteLine($"{added} numbers fit");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let arena = Arena.Create(256un, "request", maxCapacity = 1024un)
let numbers = ArenaList<int>.Create(arena)
let mutable added = 0
while numbers.Add(added) do
    added <- added + 1
printfn "%d numbers fit" added
```

```text
64 numbers fit
```

`Add` returns `true` while there is room. When the arena would have to grow past its limit, `Add`
returns `false` and changes nothing.

Why only 64, when 1,024 bytes have room for 256 numbers? A full list moves to a bigger place, and its
old place in the arena stays in use until the arena is reset. If you know how many items you need, say
so when you create the list. It then never has to move. This one has room for all 200 numbers at once:

```csharp no-sample
Arena arena = Arena.Create(1024, "request", maxCapacity: 1024);
ArenaList<int> numbers = ArenaList<int>.Create(arena, 200);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let arena = Arena.Create(1024un, "request", maxCapacity = 1024un)
let numbers = ArenaList<int>.Create(arena, 200)
```

Set a limit on every arena that holds something made from input you don't control, such as a request or a
file that somebody uploaded. The limit counts all the memory that the arena has taken from the system,
also the part that isn't filled yet.

<a id="running-out-of-memory"></a>

## What happens when the memory runs out

By default nothing stops the program. The call that asked for memory tells you that it failed, and you
have to look:

| Call | Result when there is no memory |
|---|---|
| `Add` or `Set` on a collection | `false` |
| `Alloc`, `AllocArray` | `null` |
| `AllocSpan` | an empty span |

This is the same whether the arena reached its `maxCapacity` or the system had no more to give.

<a id="throw-instead-of-checking-for-null"></a>

### Throw an exception instead

It is easy to forget one of these tests. If your code can't go on without the memory anyway, create
the arena with `throwOnOutOfMemory: true`. Every failed allocation then throws an
`OutOfMemoryException`, so you don't have to look at each result:

```csharp no-sample
Arena arena = Arena.Create(256, "request",
    throwOnOutOfMemory: true, maxCapacity: 1024);
ArenaList<int> numbers = ArenaList<int>.Create(arena);
for (int i = 0; i < 1000; i++)
    numbers.Add(i);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let arena =
    Arena.Create(256un, "request", throwOnOutOfMemory = true,
                 maxCapacity = 1024un)
let numbers = ArenaList<int>.Create(arena)
for i in 0 .. 999 do
    numbers.Add(i) |> ignore
```

If nothing catches the exception, the program ends with this message, which names the arena:

```text
Arena "request":
Arena: out of memory (it reached its maxCapacity)
```

### Refuse one request and go on

A server shouldn't end because one request is too big. Catch the exception, and go on with the next request:

```csharp no-sample
try
{
    ArenaList<int> numbers = ArenaList<int>.Create(arena);
    for (int i = 0; i < 1000; i++)
        numbers.Add(i);
}
catch (OutOfMemoryException)
{
    Console.WriteLine("the request is too big");
}
finally
{
    unsafe { arena.Reset(); }   // SAFETY: nothing from the request is kept
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
[<Safety "nothing from the request is kept">]
let serve (arena: Arena) =
    try
        try
            let numbers = ArenaList<int>.Create(arena)
            for i in 0 .. 999 do
                numbers.Add(i) |> ignore
        with :? OutOfMemoryException ->
            printfn "the request is too big"
    finally
        arena.Reset()
```

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../errors/without-catch-blocks.html).

This prints `the request is too big`, and the program continues. The arena is as full as it was when it
failed, so reset it before the next request. The code does that in `finally`, which also runs when nothing failed.
[Survive running out of memory](../errors/handle-out-of-memory.html) says more.

### Other messages

The text after `out of memory` says why the arena couldn't grow:

| Message | Reason |
|---|---|
| `Arena: out of memory (it reached its maxCapacity)` | the limit you set |
| `Arena: out of memory (its buffer is full)` | the arena was made with [`Arena.FromBuffer`](put-an-arena-in-a-buffer.html), which uses a buffer of yours and can't grow |
| `Arena: out of memory` | the system had no more memory. This really happens on DOS and WebAssembly |

Requests that are wrong in themselves, such as a negative count or a bad alignment, never throw. They
return `null` also with `throwOnOutOfMemory: true`.

## Limit scratch memory

[Scratch memory](../../concepts/glossary.html#scratch-memory) (`Arena.Scratch`) uses an arena that the
library makes for you, so you can't pass `maxCapacity`. Set the limit once, at the start of the program:

<!-- sample: samples/Guards.cs scratch-limit -->
```csharp
// First thing in Main, before anything calls Arena.Scratch:
Arena.ScratchSize = 1024;         // a scratch arena's first block,
Arena.ScratchMaxCapacity = 1024;  // and the most it may grow to

Arena.Scratch(static (scoped ScratchScope scratch) =>
{
    scratch.AllocSpan<byte>(600);  // fits
    scratch.AllocSpan<byte>(600);  // past the limit
});
```

```text
Arena "scratch":
Arena: out of memory (it reached its maxCapacity)
```

Scratch memory always throws when it runs out. A `catch` around the `Arena.Scratch` call handles that too.

<a id="see-where-the-memory-goes"></a>

## See how much memory an arena needs

To choose a good size, measure. Run the real work and then call `arena.Dump()`, which prints how full
the arena is:

```text
Arena "frame": 920 of 1536 bytes used (peak 920 of 1536), 5 blocks
  block 1: 128 bytes
  block 2: 128 bytes
  block 3: 256 bytes
  block 4: 384 bytes
  block 5: 640 bytes, 452 free (current)
```

This arena was created with 128 bytes, and it had to add four blocks. The "peak" is the most it ever
had in use at one time. You can also read it as a number, `arena.PeakUsed`. A `Reset` doesn't set it
back.

Use the peak, or a little more, as the first argument of `Arena.Create`. The arena then gets everything
in one block and never has to grow.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`samples/Guards.cs` has a case for each way to run out of memory, and `tests/expected/Guards.fail`
holds the message each must print. Run one with `./run.sh Guards <case>`: `out-of-memory`,
`arena-limit`, `buffer-full` or `scratch-limit`.
