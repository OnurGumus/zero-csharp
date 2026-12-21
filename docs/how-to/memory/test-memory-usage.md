---
title: Test memory usage
index: 12
---

# Test memory usage

A native Zero program keeps default heap allocations until exit.
For a loop that needs short-lived objects, start with
[one temporary scope per iteration](temporary-scopes.html).
Then measure the whole loop. An allocation just before the scope opens
can still add up even when the scope works perfectly.

```text
 a game loop that makes one 32-byte object per frame, 60 frames a second

 after 1 minute        115 KB
 after 1 hour          6.9 MB
 after 1 day           166 MB, and still growing
```

Nothing fails and every frame looks the same, so nobody notices until the program has run
for a day. The same goes for an arena that ends each pass a little fuller than it began.

Which test would catch it? Picture a frame that borrows space for 100
points and gives it all back before drawing the next frame. That frame
can pass a **no growth** test even though it allocated memory. If it leaves
one point behind in the arena every frame, a test that watches only the
heap will miss it. Put the check around the entire frame, including cleanup.

| What must hold? | Use |
|---|---|
| Nothing in this block may go to the heap | [`Arena.GuardHeapAllocations()`](#catch-an-accidental-heap-allocation) |
| The arena must end the block no fuller and no bigger than it began, and nothing may go to the heap | [`arena.AssertNoGrowth()`](#check-a-repeated-operation) |
| Every arena created in this test must be destroyed | [`Arena.LeakChecks` and `Arena.AssertNoLeaks()`](find-memory-leaks.html#find-a-missing-destroy) |
| A request must fit a fixed budget | [`maxCapacity`](#stop-at-a-budget) |

These checks don't depend on the [arena checks](catch-arena-mistakes.html) and work with
them off.

Both checks see only the paths a test takes. The zero-mode build can also
[check an inner loop](check-a-method-never-allocates.html#arenas-scopes-and-collections)
before the program runs.

| The code | What to check |
|---|---|
| A loop that works on a span, a stack buffer or an array or `List<T>` by index | Mark the method `[NoAlloc]`. The SDK warns about possible allocations. |
| A frame that opens a scope or uses scratch memory | Check the warmed-up frame at run time. Put the guard outside the scope so the scope closes first. |
| A [query](query-data.html) with a `static` lambda | Measure after warm-up. The build can warn about the delegate created on the first call. |

## Warm up first

Run the operation once or twice before you check it. The first passes often allocate for
good reasons that don't repeat: a list grows to the size it needs, a cache is filled. A
check around the very first pass would report those. Put the check around a pass that
should allocate nothing new, once the operation is in its steady state.

## Catch an accidental heap allocation

Wrap the warmed-up code in `using (Arena.GuardHeapAllocations())`. The first object that
would go to the heap inside the block stops the program.

In this example the array is the mistake. `Opaque` and `Boxed` are small helpers of the
sample: `Opaque(4)` returns 4 in a way the compiler can't see through, and `Boxed` takes
the array as an object. Together they keep the compiler from removing the allocation.

<!-- sample: samples/Guards.cs heap-allocation -->
```csharp
using (Arena.GuardHeapAllocations())
    Boxed(new int[Opaque(4)]);
```

```text
Arena.GuardHeapAllocations: an object would be allocated on the heap
```

The program stops at the `new`, so a debugger shows the line that allocated.

What the guard allows and what it counts:

- **Allocations from an arena are allowed.** So are objects made inside an
  [object scope](../../concepts/glossary.html#object-scope), which take their memory from an
  arena.
- **What doesn't fit in F#'s `printf` buffer counts.** F#'s `printf` puts the objects it
  makes in a small buffer of the thread's (`Arena.OpenFormatScope()`). An object too big for
  that buffer goes to the heap, and the guard stops there.
- **Each thread and each [fiber](../../concepts/glossary.html#fiber) has its own guard.** A
  guard opened on one doesn't see allocations made on another.
- **Nested guards must close in order.** A `using` block does that for you.

## Check a repeated operation

Wrap one warmed-up pass in `using (arena.AssertNoGrowth())`. When the block ends, the check
compares the arena with how it was when the block began. It stops the program if any of these
grew:

| What grew | Message |
|---|---|
| bytes in use in the arena | `Arena.AssertNoGrowth: more arena bytes in use` |
| the arena's capacity, even if the bytes in use went back down | `Arena.AssertNoGrowth: arena capacity grew` |
| allocations on the heap, even if their memory has been freed since | `Arena.AssertNoGrowth: the object heap received allocations` |

A pass that frees what it allocated passes. Here the pass does its work in a
[scope](../../concepts/glossary.html#scope), and the scope frees the eight `int`s before the
check runs:

<!-- sample: samples/Arena.cs steady-loop -->
```csharp
using (frame.AssertNoGrowth())
{
    using var temp = frame.OpenScope();
    frame.AllocArray<int>(8);
}
```

`OpenScope` needs an `unsafe` block, because everything allocated in the scope is freed at its
end; the sample's loop is already inside one. Keep every pointer to that memory inside the
scope.

Now a pass that keeps something. With `heap` false it leaves an `int` in the arena; with
`heap` true it makes an array on the heap:

<!-- sample: samples/Guards.cs growth -->
```csharp
Arena arena = Arena.Create(256, "loop");
using (arena.AssertNoGrowth())
{
    if (heap)
        Boxed(new int[Opaque(4)]);
    else
        arena.Alloc<int>();
}
```

```text
Arena "loop":
Arena.AssertNoGrowth: more arena bytes in use
```

With `heap` true the second line is `Arena.AssertNoGrowth: the object heap received
allocations`. The first line names the arena, if it has a name.

A pass can also leave the bytes in use where they were and still grow the arena. Here one
allocation doesn't fit the first block, so the arena gets a second one. `Reset` empties the
arena but, with `keepCapacity: true`, keeps both blocks:

<!-- sample: samples/Guards.cs capacity-growth -->
```csharp
Arena arena = Arena.Create(256, "loop");
using (arena.AssertNoGrowth())
{
    // Force a second block, then return Used to zero.
    arena.Alloc(arena.Capacity + 1);
    unsafe { arena.Reset(keepCapacity: true); } // SAFETY: no pointers retained.
}
```

```text
Arena "loop":
Arena.AssertNoGrowth: arena capacity grew
```

Keep the arena alive until the block closes: the check reads it at the end.

When a check fails, [find where the allocation comes from](find-memory-leaks.html) before you
decide where to open a scope.

### Limits of both checks

- **`AssertNoGrowth` counts the heap of the whole program** in zero mode, not one thread.
  Keep other workers idle while the check runs, or their allocations count too.
  `GuardHeapAllocations` is the other way round: it sees only its own thread or fiber, so
  it doesn't catch what a worker thread allocates.
- **Memory taken directly from the system isn't counted,** such as `NativeMemory.Alloc`.
  The checks see only arenas and the heap that `new` uses.

### On .NET

Built with [`ZeroTarget=dotnet`](../platforms/build-for-dotnet.html), the same
calls work with .NET's runtime underneath, with these differences:

| | Zero mode | .NET |
|---|---|---|
| `GuardHeapAllocations` stops | at the first allocation, on its line | when the block ends |
| its message | `...an object would be allocated on the heap` | `...an object was allocated on the heap` |
| objects made in an object scope | allowed | counted, like any managed allocation |
| heap count of `AssertNoGrowth` | the whole program | the current thread |
| `AssertNoGrowth` also checks | | .NET handles the arena holds: `Arena.AssertNoGrowth: more GC handles outstanding` |

## When an arena runs out of memory

The checks above find memory that grows. This section is about what happens when there is
no more memory to give.

### Throw instead of checking for null

By default a failed allocation returns null, and `Add` or `Set` on a collection returns false.
An arena created with `throwOnOutOfMemory: true` throws an `OutOfMemoryException` instead, so
nothing built on it has to check. With no [`Catch.Run`](../errors/recover-from-errors.html#out-of-memory)
waiting to catch it, that ends the program with a message:

<!-- sample: samples/Guards.cs out-of-memory -->
```csharp
Arena arena = Arena.Create(256, "small", throwOnOutOfMemory: true);
// Half the address space: no system has that much to give.
arena.Alloc(~(nuint)0 / 2);
```

```text
Arena "small":
Arena: out of memory
```

Use it wherever the code couldn't carry on anyway. It matters most on DOS and WebAssembly,
where memory really does run out. Requests that are wrong in themselves, such as a bad
alignment or a negative count, still return null.

### Stop at a budget

On Linux and macOS, memory almost never runs out the way `throwOnOutOfMemory` can see: malloc
says yes, and a runaway loop grows the arena until the system kills the program, with no
message. Give the arena a `maxCapacity` and it stops there instead, saying which arena and
why:

<!-- sample: samples/Guards.cs arena-limit -->
```csharp
Arena arena = Arena.Create(256, "budget", throwOnOutOfMemory: true,
    maxCapacity: 1024);
arena.Alloc(600);  // fits
arena.Alloc(600);  // 1200 bytes in all: past the limit
```

```text
Arena "budget":
Arena: out of memory (it reached its maxCapacity)
```

Inside `Catch.Run` it throws an `OutOfMemoryException` instead, which you can
[recover from](../errors/recover-from-errors.html#out-of-memory). An arena from `FromBuffer`
stops the same way when its buffer is full, with `Arena: out of memory (its buffer is full)`.
See [Running out of memory](../../concepts/memory.html#running-out-of-memory).

[Scratch memory](../../concepts/glossary.html#scratch-memory) (`Arena.Scratch`) always throws
when it runs out, which ends the program unless a `Catch.Run` is waiting.
`Arena.ScratchMaxCapacity` gives it a budget too:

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

## See where the memory goes

`arena.Dump()` prints the arena's name, how full it is, and its blocks:

```text
Arena "frame": 920 of 1152 bytes used (peak 920 of 1152), 3 blocks
  block 1: 128 bytes
  block 2: 256 bytes
  block 3: 768 bytes, 88 free (current)
```

Many small blocks mean the first block is too small for the work. `arena.PeakUsed` is the
most the arena ever held at once: run the work, read it, and pass that as the first block's
size so the arena never has to grow.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The failing examples on this page are cases of `samples/Guards.cs`, and
`tests/expected/Guards.fail` holds the message each must print. Run one with
`./run.sh Guards <case>`: `heap-allocation`, `format-overflow`, `arena-growth`,
`heap-growth`, `capacity-growth`, `out-of-memory`, `arena-limit` or `scratch-limit`.
