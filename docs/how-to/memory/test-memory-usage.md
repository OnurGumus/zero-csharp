---
title: Test memory usage
index: 12
---

# Test memory usage

A frame can finish with the same number of live bytes and still allocate a new
array on every pass. Warm up the operation first, then decide what must stay
constant. These checks work independently of [arena diagnostics](catch-arena-mistakes.html).

| What must hold? | Use |
|---|---|
| No object should go to the heap during this operation | [`Arena.GuardHeapAllocations()`](#catch-an-accidental-heap-allocation) |
| The arena must finish at its baseline or below, with no heap allocations | [`frame.AssertNoGrowth()`](#check-a-repeated-operation) |
| Every arena created in this test must be destroyed | [`Arena.LeakChecks` and `Arena.AssertNoLeaks()`](find-memory-leaks.html#find-a-missing-destroy) |
| A request must fit a fixed budget | [`maxCapacity`](#stop-at-a-budget) |

## Catch an accidental heap allocation

Warm up the code, then wrap the loop in
`using (Arena.GuardHeapAllocations())`. In zero mode the first object that would
go to the heap stops the program. This includes overflow from a formatting buffer.
An object scope can still send objects to an arena. Each native thread and fiber
has its own guard. On .NET, the check runs at disposal and counts all managed
allocations on the current thread, including objects made inside object scopes.

Here the array length comes from a call the compiler cannot fold. The helper
`Boxed` consumes the array so the allocation remains in the test.

<!-- sample: samples/Guards.cs heap-allocation -->
```csharp
using (Arena.GuardHeapAllocations())
    Boxed(new int[Opaque(4)]);
```

## Check a repeated operation

Wrap the warmed-up loop in
`using (frame.AssertNoGrowth())`. Keep `frame` alive until the block closes.
The check reports an increase in used bytes, capacity, outstanding .NET handles,
or cumulative heap allocations. Arena allocations restored before the check can
pass. Heap allocations count even if their memory has since been freed. The heap
counter is process-wide in zero mode, so run the test with unrelated workers idle.
On .NET it measures only the current thread. Neither guard counts direct native
allocations made outside the arena and object allocators.

Here the temporary scope closes before the assertion runs, so the bytes
can be reused. Open the scope inside an `unsafe` block and keep every pointer
inside the scope. An allocation that forces a permanent increase in capacity
still fails the test.

<!-- sample: samples/Arena.cs steady-loop -->
```csharp
using (frame.AssertNoGrowth())
{
    using var temp = frame.OpenScope();
    frame.AllocArray<int>(8);
}
```

If a test fails, [find the allocation site](find-memory-leaks.html) before
deciding where to open a scope.

## Throw instead of checking for null

By default a failed allocation returns null, and `Add` or `Set` on a collection returns false. An arena
created with `throwOnOutOfMemory: true` throws an `OutOfMemoryException` instead, so nothing built on it
has to check. With no [`Catch.Run`](../errors/recover-from-errors.html#out-of-memory) waiting, that ends the
program with a message:

<!-- sample: samples/Guards.cs out-of-memory -->
```csharp
Arena arena = Arena.Create(256, "small", throwOnOutOfMemory: true);
// Half the address space: no system has that much to give.
arena.Alloc(~(nuint)0 / 2);
```

Use it wherever the code couldn't carry on anyway. It matters most on DOS and WebAssembly, where
memory really does run out. Requests that are wrong in themselves, such as a bad alignment or a
negative count, still return null.

## Stop at a budget

On Linux and macOS, memory almost never runs out the way `throwOnOutOfMemory` can see: malloc says yes,
and a runaway loop grows the arena until the system kills the program, with no message. Give the arena
a `maxCapacity` and it stops there instead, saying which arena and why (or, inside `Catch.Run`, throws
an `OutOfMemoryException` you can [recover from](../errors/recover-from-errors.html#out-of-memory)):

<!-- sample: samples/Guards.cs arena-limit -->
```csharp
Arena arena = Arena.Create(256, "budget", throwOnOutOfMemory: true,
    maxCapacity: 1024);
arena.Alloc(600);  // fits
arena.Alloc(600);  // 1200 bytes in all: past the limit
```

The message is `Arena: out of memory (it reached its maxCapacity)`. An arena from `FromBuffer` stops the
same way when its buffer is full, with `Arena: out of memory (its buffer is full)`. See
[Running out of memory](../../concepts/memory.html#running-out-of-memory).

`Arena.Scratch` arenas always throw when memory runs out, which ends the program unless a `Catch.Run`
is waiting. `Arena.ScratchMaxCapacity` gives
them a budget too, and the message names the arena `"scratch"`:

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

## See where the memory goes

`arena.Dump()` prints the arena's name, how full it is, and its blocks:

```text
Arena "frame": 920 of 1152 bytes used (peak 920 of 1152), 3 blocks
  block 1: 128 bytes
  block 2: 256 bytes
  block 3: 768 bytes, 88 free (current)
```

Many small blocks mean the first block is too small for the workload. `arena.PeakUsed` is the most the
arena ever held at once: run the workload, read it, and pass that as the first block's size so the
arena never has to grow.
