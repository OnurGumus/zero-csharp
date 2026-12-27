---
title: Fit a program into a board's memory
index: 6
---

# Fit a program into a board's memory

A Pico 2 has 520 KB of RAM and an Uno R4 has 32 KB. A desktop program can waste that much
without anyone noticing. On a board, it is all there is, and a program that needs more stops.

This page says where the memory goes, how to limit what each part of a program may take, and
what to do about the message
`Stack overflow: the shadow stack (C# locals holding references) ran out`.

## Where the memory goes

A board has two kinds of memory. **Flash** keeps its contents without power. The program's code
is there, and so is data that the program only reads, such as text in quotes. **RAM** holds
what the program changes while it runs.

RAM is usually what you run out of. It is divided into three parts:

```text
 RAM   +---------------+--------------------+------------------------------+
       | static fields | the two stacks     | the heap                     |
       +---------------+--------------------+------------------------------+
         fixed when      fixed: local         what is left: objects,
         you build       variables            strings, lists, arenas
```

The **heap** is where `new` puts objects. The **stacks** hold the local variables of the
methods that are running. Only the heap can be larger or smaller, and it gets what the other
two leave:

| | Pico 2 | Uno R4 |
|---|---|---|
| RAM in all | 520 KB | 32 KB |
| Used before the heap starts | about 41 KB in a "Hello" program | 12 to 16 KB |
| Left for the heap | the rest | 16 to 20 KB |
| Each of the two stacks | 16 KB | 4 KB |

Most of what is used before the heap is the two stacks. Text in quotes costs no RAM, because it
stays in flash. When the heap is full, a program stops with the message `Out of memory`.

On a Pico 2 there is room for nearly every program that the other targets run. Even a small
[language model](../../guides/speed/run-a-language-model.html) works: its 1.1 MB of numbers stay in
flash, and while it writes 64 words or parts of words it keeps 82 KB in RAM. On an Uno R4,
programs that don't need a big heap fit.

## Give one part of the program a fixed amount

If one part of a program can grow, for example because it collects readings, it can use up the
memory that another part needs. You can prevent that by giving it memory of its own.

An [arena](../../reference/glossary.html#arena) is a block of memory from which a part of the
program takes what it needs, and which is freed all at once. Normally it grows when it is full.
On a board you can stop that in two ways.

**Set a limit.** With `maxCapacity`, the arena takes its memory from the heap, but never more
than the limit:

```csharp no-sample
// In bytes: it starts with 256 and never takes more than 1024.
Arena readings = Arena.Create(256, maxCapacity: 1024);
```

**Use a buffer that is there from the start.** `Arena.FromBuffer` makes an arena in memory that
you give it. If that memory is a static field, it isn't on the heap at all, so the program
can't fail to get it later. First declare the buffer. A `fixed` array inside a struct is the C#
way to say that the bytes themselves are in the field, not a reference to them:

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

Then make the arena in it:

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

When such an arena is full, `arena.Alloc` returns `null` instead of taking more memory. [An
arena in a buffer of your own](../../memory/arenas/work-with-an-arena.html#an-arena-in-a-buffer-of-your-own)
has more about both.

A static buffer costs the same amount in flash, because static fields are stored there and
copied to RAM when the program starts. So a 4 KB buffer takes 4 KB of each.

Temporary memory is already smaller here. `Arena.Scratch`, which gives a function some [memory
for one call](../../reference/glossary.html#scratch-memory), starts with 2 KB on a board instead
of 16 KB, in each fiber too. `Arena.ScratchSize` sets another size, and
`Arena.ScratchMaxCapacity` sets a limit.

<a id="the-two-stacks"></a>

## When the stack runs out

A desktop program has megabytes of stack. Here there are two small stacks, and each holds a
different kind of local variable:

| Stack | Holds | Size on Pico 2 | Size on Uno R4 |
|---|---|---|---|
| the processor's stack | return addresses, and local variables that are plain numbers | 16 KB | 4 KB |
| the [shadow stack](../../reference/glossary.html#shadow-stack) | local variables that are references, and structs that contain one | 16 KB | 4 KB |

The second one exists because compiled C# needs to find its references in memory, and it can't
look for them on the processor's own stack.

A method takes room for **all** of its local variables when it starts, not when it reaches
them. So a single long method can use up a stack without calling itself even once. The usual
example is a `Main` with many [queries](../../memory/collections/query-data.html). Each query is a struct, and
one that has a lambda goes on the shadow stack. With twenty queries in `Main`, room for all
twenty stays taken for as long as `Main` runs.

When the shadow stack is full, the program stops with this message:

```text
Stack overflow: the shadow stack (C# locals holding references) ran out
```

There are three ways to fix it:

- **Move the queries into methods of their own.** Their room is then taken only while that
  method runs. Mark the method so that the compiler doesn't copy it back into its caller:

  ```csharp no-sample
  // using System.Runtime.CompilerServices;
  [MethodImpl(MethodImplOptions.NoInlining)]
  static int CountLate(ReadOnlySpan<int> times) { ... }
  ```

- **Call yourself less deeply** if a method is recursive, or use a loop.
- **Make `stackalloc` buffers small.** On the Uno R4 the whole stack is 4 KB, so
  `stackalloc byte[2048]` takes as much as half of it.

**The processor's stack has no such check of its own.** When it runs out, the program may write
over other data without a message. If values change for no reason, or a program crashes in a
place that makes no sense, look for large `stackalloc` buffers and deep recursion first.

## Mistakes the hardware catches

The chip can forbid writing to parts of its memory, and programs here use that twice:

- **Flash is read-only.** A bug that writes to a text in quotes, or through a null pointer,
  stops the program at once instead of going unnoticed. The emulator does the same as the chip.
- **The shadow stack ends in a guard**, a small area that nobody may write to. Without it, a
  stack that is too full would write over the data after it. A sum would come out wrong, and
  the program would crash later somewhere else:

```text
  shadow stack, grows up ->           guard: 1 KB (Pico 2), 256 bytes (R4)
  +-------------------------------+---------+
  | Main's frame | a call's | ... | / / / / |  <- a write here stops it
  +-------------------------------+---------+
```

A frame is the room that one running method has taken.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

`./build.sh --pico2` and `./build.sh --r4` print how much flash and RAM each sample takes, and
`ZERO_STACK_CHECK=1 ./test.sh --r4` finds samples that come close to the end of a stack ([Build
and run](build-for-microcontrollers.html#build-and-run)). The guard is set up in
`arm/bare-metal.c`.
