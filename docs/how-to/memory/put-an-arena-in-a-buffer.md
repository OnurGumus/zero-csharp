---
title: Put an arena in your own buffer
index: 8
---

# Put an arena in your own buffer

An [arena](../../concepts/glossary.html#arena) normally asks the system for its memory, and asks for more
when it is full. On a machine with a few kilobytes you want to decide that yourself: how much memory it
gets, and where that memory is.

`Arena.FromBuffer` makes an arena out of memory that you give it. It never asks the system for more, so it
can't use more than you gave it. When it is full, allocations fail
[as they do for any arena](limit-an-arena.html#what-happens-when-the-memory-runs-out): `Alloc` returns
`null`, and `Add` on a collection returns `false`.

This page shows a buffer for a short task first, and then one that lasts as long as the program.

<a id="an-arena-in-a-buffer-of-your-own"></a>

## Use a buffer for a short task

<div class="lang-text" data-lang="csharp">

For a short task, the memory can be on the **stack**, the memory that holds the local variables of
the methods that are running. `stackalloc byte[1024]` takes 1,024 bytes of it, and they are gone
when the method returns:

</div>

<div class="lang-text" data-lang="fsharp">

Here the memory is an array of 1,024 bytes, made once when the program starts:

</div>

<!-- sample: samples/Arena.cs from-buffer -->
```csharp
// An arena in memory you provide: here 1 KB of stack. It never calls
// malloc and never grows; when the buffer is full, allocations fail.
Span<byte> memory = stackalloc byte[1024];
Arena local;
// SAFETY: local isn't used after this method returns.
unsafe { local = Arena.FromBuffer(memory, "local"); }
Point* p = local.Alloc<Point>();
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs from-buffer -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// An arena in memory you provide: here an array made once. It never calls
// malloc and never grows; when the buffer is full, allocations fail.
let memory: byte[] = Array.zeroCreate 1024

[<Safety "the arena is used only inside this function">]
let fitsInBuffer () =
    let local = Arena.FromBuffer(Span<byte>(memory), "local")
    let point = local.Alloc<Particle>()
    let tooBig = local.AllocArray<byte>(2048)
    not (NativePtr.isNullPtr point) && NativePtr.isNullPtr tooBig
```

`FromBuffer` is `unsafe`, because the arena can't check that your memory lives long enough. An
arena on the stack must not be used after its method returns, so never return it or store it in a
field.

What to expect from such an arena:

- It keeps its own notes at the start of the buffer, about 150 bytes on a 64-bit machine and less
  on a 32-bit one. The rest is yours.
- `Destroy()` ends the arena but leaves the memory alone, because the memory belongs to you.

## Use a buffer that lasts as long as the program

The stack is small, and it is only for short tasks. For an arena that lives as long as the
program, use a buffer in a static field.

<div class="lang-text" data-lang="csharp">

A struct can hold an array inside itself when the array is declared with `fixed`. A static field of
that struct is part of the program's own data, so it takes nothing from the heap or the stack:

<!-- sample: samples/SmallArena.cs static-buffer -->
```csharp
// 512 bytes in the program's data, like a global array in C: not on
// the heap, not on the stack.
struct Pool
{
    public fixed byte Bytes[512];
}

static Pool s_pool;
```

Then make the arena from it. The `fixed` statement in this code gives you the address of the
array:

<!-- sample: samples/SmallArena.cs from-static-buffer -->
```csharp
Arena arena;
unsafe
{
    // SAFETY: s_pool is static, so it outlives the arena, and
    // nothing else uses it.
    fixed (byte* memory = s_pool.Bytes)
        arena = Arena.FromBuffer(memory, 512, "pool");
}
```

You may expect a `static readonly byte[]` with `new byte[512]` to do the same. In a Release build
it usually does, if the array has at most 8,192 elements. A larger one, or any array in a Debug build, comes
from the heap when the program starts.
[Build tables at compile time](../libraries/build-tables-at-compile-time.html) explains
when an array becomes part of the program. The `fixed` array works in every build, and it can also
start with values in it, when a static constructor fills it in a loop.

</div>

<div class="lang-text" data-lang="fsharp">

F# has no structs with an array inside, so there is no F# version of C#'s static buffer. Use an
array that is made once, as above, or memory from `NativeMemory.Alloc`. Both take their memory
from the heap once, and never again. In a Release build, an F# array can also become part of the
program, but only under some conditions: it has at most 8,192 elements, and is in a file of its own.
[Build tables at compile time](../libraries/build-tables-at-compile-time.html) explains them.

</div>

## Where to go next

- [Limit how much memory an arena uses](limit-an-arena.html) sets a limit on an arena that takes its memory
  from the system, and shows how to measure how much it needs.
- [Set the size of scratch memory](set-scratch-memory-size.html) does the same for scratch memory.
- [Fit in 50 KB](../retro/fit-in-50-kb.html) uses such arenas on a Commodore 64.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples come from `samples/Arena.cs`, `samples/Memory.fs` and `samples/SmallArena.cs`.
