---
title: Choose how much memory a fiber gets
index: 10
---

# Choose how much memory a fiber gets

A [fiber](use-fibers.html) is a function that takes turns with others on one thread. Each fiber
needs memory of its own for its local variables and for the calls it makes. That memory is its
**stack**. On a desktop you rarely have to think about it. You do if a fiber's stack is too small
and the program stops, if you start thousands of fibers, or if you write for a very small machine.

<a id="choose-a-stack-size"></a>

## Set the size

`Fiber.Spawn` takes the size of the stack in bytes as its last argument:

```csharp no-sample
Fiber.Spawn(("tea", 30), Cook, stackSize: 32 * 1024);
```

<div class="fs-alt"></div>

```fsharp no-check reason="a zero program, built and run by hand with SDK 0.27.0" no-sample
Fiber.Spawn(("tea", 30), cook, stackSize = 32 * 1024) |> ignore
```

Without it, a fiber gets `Fiber.DefaultStackSize`. If you ask for less than `Fiber.MinStackSize`,
it gets `MinStackSize`. Both depend on the machine:

| Machine | `DefaultStackSize` | `MinStackSize` | Kept free below each stack |
|---|---|---|---|
| Linux, macOS, Windows, UEFI | 256 KB | 16 KB | one page, 4 KB or more |
| DOS | 32 KB | 4 KB | 2 KB |
| Pico 2, Uno R4, RISC-V | 4 KB | 1 KB | 1 KB |
| Commodore 64, Commander X16 | 2 KB | 512 bytes | 256 bytes |

What uses the stack? Mostly deep calls, a function that calls itself many times, and `stackalloc`,
which takes memory for an array directly from the stack. A fiber that does one of these needs
more.

A fiber gives its memory back when it ends.

## When a stack is too small

What you see depends on the machine:

| Machine | What happens |
|---|---|
| Linux, macOS, Windows | The program stops at once with a segmentation fault. The memory below the stack is a **guard page**: the processor doesn't allow anyone to use it. |
| Pico 2 | The program stops at once with a fault. The processor knows the lowest address that the stack may reach. |
| UEFI, DOS, the other microcontrollers, the Commodore 64, the X16 | The program stops at the fiber's next pause, with the message below. |

```text
Fiber 1 overflowed its stack: give it a bigger one (Spawn's stackSize)
```

The machines in the last row can't protect memory. There, the library writes a pattern at the end
of each stack, and checks it each time the fiber pauses. If the pattern has changed, the fiber
used too much. But the check comes late: the fiber may already have overwritten something else. So
on these machines, give a fiber clearly more than you think it needs.

To fix it, pass a larger `stackSize`, or move large arrays out of the stack, for example into
[scratch memory](#use-scratch-memory-and-arenas).

<a id="fibers-on-a-microcontroller"></a>

## Fibers on a microcontroller

The Pico 2 has 520 KB of memory and the Uno R4 has 32 KB, so count what your fibers need. Each one
takes its stack, the memory that is kept free below it, and about a hundred bytes more. With the
default size of 4 KB, six fibers take about 30 KB. That is more than an Uno R4 can spare. Use
smaller stacks there (`stackSize: 1024`), or fewer fibers at a time.

Two things take a part of each stack:

- A quarter of it is used for the [shadow stack](../../concepts/glossary.html#shadow-stack). On
  these machines, local variables that refer to objects are kept there, apart from the others.
  (DOS and the Commodore 64 have a shadow stack too, but not with a fixed size.)
- If an interrupt arrives while a fiber runs, its handler uses the fiber's stack. Leave room for
  that.

<a id="fibers-on-a-commodore-64"></a>

## Fibers on a Commodore 64

On this machine the program and all its data share 50 KB, and the code for fibers takes several KB
of that. A small test program with fibers has about 7 KB left. That is enough for seven fibers
with the smallest stack, because each one takes 900 bytes in all.

- Create them with `stackSize: Fiber.MinStackSize`.
- Create the objects that the fibers need **before** the first `Fiber.Spawn`. If you create an
  object between two fibers, it stays there in memory after the fibers have ended. The free memory
  is then cut into pieces that may be too small for the next fibers.
- Let a fiber wait near the top of its work, and not deep inside many calls. The processor of this
  machine keeps the open calls in one fixed place of 256 bytes, so every switch has to copy them
  out and in again. The deeper the calls, the slower the switch, and the more of the fiber's stack
  the copy takes.

<a id="use-scratch-memory-and-arenas"></a>

## Use scratch memory and arenas

[Scratch memory](../../concepts/glossary.html#scratch-memory) is memory for the length of one
call. `Arena.Scratch` gives your function a temporary [arena](../../concepts/glossary.html#arena),
a block of memory, and frees it when the function returns. It is a good place for a large array
that would not fit on a fiber's stack.

Each fiber has scratch memory of its own. So a fiber may wait inside `Arena.Scratch`, and another
fiber can't free or overwrite its memory in the meantime. In this example two fibers each fill 256
numbers, let the other one run, and then check that their numbers are still there:

<!-- sample: samples/Fibers.cs scratch -->
```csharp
// Each fiber has its own Arena.Scratch arena, so a fiber can wait
// inside Scratch: both fill a buffer, yield, and find their values
// still there after the other has opened and closed a scope.
var intact = new Log();
for (int id = 1; id <= 2; id++)
    Fiber.Spawn((intact, id),
        static s => Arena.Scratch(s, FillYieldCheck));
Fiber.Run();
```

<div class="fs-alt"></div>

<!-- sample: samples/Fibers.fs scratch -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Each fiber has its own Arena.Scratch arena, so a fiber can wait inside
// Scratch: both fill a buffer, yield, and find their values still there
// after the other has opened and closed a scope.
let intact = ref ([]: int list)
let clobber = ScratchAction(fun other -> other.AllocSpan<int>(256).Fill(-1))
let fillYieldCheck =
    ScratchActionIn<int>(fun scratch id ->
        let mine = scratch.AllocSpan<int>(256)
        mine.Fill(id)
        Fiber.Yield()
        Arena.Scratch(clobber)
        Fiber.Yield()
        let mutable ok = true
        for value in mine do
            ok <- ok && value = id
        if ok then intact.Value <- id :: intact.Value)
for id in 1 .. 2 do
    Fiber.Spawn(id, fun id -> Arena.Scratch(id, fillYieldCheck)) |> ignore
Fiber.Run()
```

<div class="lang-text" data-lang="csharp">

`FillYieldCheck` does the work. It even uses scratch memory a second time while its first piece is
still in use:

<!-- sample: samples/Fibers.cs scratch-body -->
```csharp
static void FillYieldCheck(
    scoped ScratchScope scratch, (Log log, int id) s)
{
    Span<int> mine = scratch.AllocSpan<int>(256);
    mine.Fill(s.id);
    Fiber.Yield();
    Arena.Scratch(static other => other.AllocSpan<int>(256).Fill(-1));
    Fiber.Yield();
    bool ok = true;
    foreach (int value in mine)
        ok &= value == s.id;
    if (ok)
        s.log.Add(s.id);
}
```

</div>

Both fibers find their numbers unchanged, and both add their id to the log.

- The scratch memory is created the first time a fiber uses it, and freed when the fiber ends.
- `Arena.ScratchOnStack` takes the memory from the fiber's stack, and another form of
  `Arena.Scratch` takes it from a buffer that you pass in. The fiber then needs no separate block
  of memory at all, which helps on small machines. See [Set how much scratch memory a call
  gets](../memory/set-scratch-memory-size.html).
- If you send `new` to an arena inside a fiber, with an [object
  scope](../../concepts/glossary.html#object-scope), this applies only to that fiber. A new fiber
  always starts without an arena, even if its creator uses one.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The sizes are in `lib/Fibers.cs`. The figure of about 7 KB for the Commodore 64 comes from
  `samples/SmallFibers.cs`. `samples/SmallScratch.cs` tests scratch memory in fibers on small
  machines.
