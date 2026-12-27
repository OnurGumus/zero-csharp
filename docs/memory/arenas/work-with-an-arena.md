---
title: Work with an arena
index: 3
---

# Work with an arena

An **arena** is a piece of memory that you create, fill with data and then empty with one call.
You use it for data that ends together, such as everything that belongs to one level of a game or
one request to a server. In [zero mode](../../reference/glossary.html#zero-mode), where no garbage collector
frees anything, it is the main way to give memory back.

This page shows how to put data in an arena, how to free all of it or only the newest part, and the one mistake that is easy to make. Then it shows how to [limit an arena's memory](#limit-how-much-memory-an-arena-uses), and how to [put an arena in a buffer of your own](#put-an-arena-in-your-own-buffer). If you aren't sure that you need an arena, read
[Memory without a GC](../index.html) first. For a loop with ordinary lists and strings, a
[temporary scope](../index.html#a-temporary-scope) is simpler, and the SDK checks it for you.

## Create one and put data in it

`Arena.Create(256)` makes an arena that starts with 256 bytes. When that isn't enough, the arena
takes more memory from the system by itself. The easiest way to use it is with one of the
library's **arena collections**, which keep everything they hold in the arena you give them.
`ArenaList<int>` is a list of numbers:

<!-- sample: samples/Arena.cs second-arena -->
```csharp
// Arenas are independent: one per lifetime. Here a second arena holds a
// list for a while and is dropped without touching the first.
Arena frame = Arena.Create(256);
ArenaList<int> numbers = ArenaList<int>.Create(frame);
for (int i = 0; i < 100; i++)
    numbers.Add(i);
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs second-arena -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Arenas are independent: one per lifetime. Here a second arena holds a
// list for a while and is dropped without touching the first.
let frame = Arena.Create(256un)
let numbers = ArenaList<int>.Create(frame)
for i in 0 .. 99 do
    numbers.Add(i) |> ignore
```

The other collections are `Dict` (a dictionary), `StrBuilder` (for building text), `Pool` (items
you remove one by one) and a few more.
[Choose a collection](../collections/choose-a-collection.html) compares them. To put ordinary
objects such as a `List<string>` in an arena, use an
[object scope](../index.html#an-object-scope).

The program that this example comes from has another arena too. It prints how full `frame` is,
destroys it, and checks that the other arena is as it was:

```text
Second arena: list of 100 ints, 928 bytes used
First arena untouched: True
```

100 numbers of 4 bytes need only 400 bytes. Most of the rest is space the list no longer uses.
The list starts small, and when it is full it needs more room. If there is no room left behind it,
it moves to a bigger place, and the arena can't reuse the old one yet. If you know the size, give
it at the start, and the list never has to move: `ArenaList<int>.Create(frame, 100)`.

### One arena for each lifetime

The **lifetime** of data is the time from its creation to its last use. An arena frees everything
in it at once, so put only things in it that end at the same time. A typical program has two or
three arenas: one that lives as long as the program, one that is emptied after every frame or
request, and perhaps one for a bigger step such as a level.

You create each arena and pass it to the functions that need it. An `Arena` is a small struct
that holds only a pointer to the real arena, which these pages call a
[handle](../../reference/glossary.html#handle). Passing it to a function or storing it in a field is cheap, and
all copies mean the same arena.

## Empty it: Reset and Destroy

There are two ways to free everything in an arena:

| Call | What happens to the data | What happens to the memory |
|---|---|---|
| `Reset()` | It is gone | The arena keeps it, for the next frame or request |
| `Destroy()` | It is gone | It goes back to the system, and the arena can't be used again |

In a loop, use `Reset()`. If the arena had to grow during the first round, `Reset()` joins its
pieces into one, so later rounds of the same size don't have to ask the system for memory at all.

Both calls are `unsafe`, because nothing tells you about a variable that still points at the old
data. In C# you write them in an `unsafe` block, with a comment saying why nothing uses the data
any more. In F# you mark the function with `[<Safety "...">]` and the reason:

```csharp no-sample
unsafe { frame.Reset(); } // SAFETY: numbers isn't used after this.
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
[<Safety "numbers isn't used after this">]
let endFrame () = frame.Reset()
```

After this, `numbers` is no longer a valid list. Create a new one for the next frame.

## Take memory directly

You can also ask the arena for memory yourself. `Alloc<T>()` gives you room for one struct and
`AllocArray<T>(n)` for `n` of them. All of it starts as zeros. What you get is a **pointer**, the
address of the memory, as in C:

```csharp no-sample
int* squares = arena.AllocArray<int>(10);
unsafe
{
    // SAFETY: squares has room for 10 numbers, and the arena still has them.
    for (int i = 0; i < 10; i++)
        squares[i] = i * i;
    Console.WriteLine($"squares[5] = {squares[5]}");
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
#nowarn "9"
open Microsoft.FSharp.NativeInterop

let squares = arena.AllocArray<int>(10)
for i in 0 .. 9 do
    NativePtr.set squares i (i * i)
printfn "squares[5] = %d" (NativePtr.get squares 5)
```

```text
squares[5] = 25
```

A pointer doesn't know how long the array is, so nothing stops you from writing past its end.
`arena.AllocSpan<int>(10)` gives you a [span](../../reference/glossary.html#span) of the same memory instead,
which does check every index.

This works only for types that hold no references to objects: numbers, and structs made of
numbers. C# calls them **unmanaged** types.

<a id="free-part-of-an-arena-save-restore-and-openscope"></a>

## Free only the newest part: OpenScope

Sometimes an arena holds data you want to keep, and you need some space for a moment as well.
`OpenScope()` remembers how full the arena is. At the end of the `using` block (`use` in F#), the
arena goes back to that point, and everything newer is freed:

```csharp no-sample
Arena.Scope temp;
// SAFETY: nothing allocated inside the block is used after it.
unsafe { temp = arena.OpenScope(); }
using (temp)
{
    var draft = ArenaList<int>.Create(arena);
    for (int i = 0; i < 100; i++)
        draft.Add(i);
}   // draft is freed here; older data in the arena stays
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
[<Safety "nothing allocated inside the scope is used after it">]
let sumDraft () =
    use _ = arena.OpenScope()
    let draft = ArenaList<int>.Create(arena)
    for i in 0 .. 99 do
        draft.Add(i) |> ignore
    draft.Count   // draft is freed here; older data in the arena stays
```

The part is freed however the code leaves the block, for example with an early `return`.

Such a scope covers memory you take from the arena yourself. Ordinary objects from `new` still go
to the heap inside it. For those, use `OpenObjectScope()`, the
[object scope](../index.html#an-object-scope).

### The same with Save and Restore

`OpenScope()` is built from two calls that you can also make yourself. `Save()` returns a
**mark**, which says how full the arena is now. `Restore(mark)` goes back to it:

<!-- sample: samples/Strings.cs restore -->
```csharp
// Temporary strings: free them with Restore and keep the rest.
nuint usedBefore = s_arena.Used;
Arena.Mark mark = s_arena.Save();
bool temporaryOk;
{   // temporary can't be named after this block, so not after the Restore
    var temporary = Str.Format(s_arena, $"{name} has {name.Length} letters");
    temporaryOk = temporary?.EndsWith("3 letters") == true;
}
unsafe { s_arena.Restore(mark); } // SAFETY: nothing from the block was kept.
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs restore -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Temporary strings: free them with Restore and keep the rest.
[<Safety "nothing made after the mark is kept: only a bool leaves">]
let endsRight (arena: Arena) =
    let mark = arena.Save()
    let temporary = arena.Sprintf "%s has %d letters" name name.Length
    let ok = temporary.EndsWith("3 letters")
    arena.Restore(mark)
    ok
```

This is useful when the two points aren't at the start and end of one block. If there are several
marks, restore the newest one first. `OpenScope()` keeps that order for you, so prefer it when you
can.

<a id="the-restore-hazard"></a>

## The mistake to avoid: an older list that grows inside a scope

A scope frees everything that was allocated after it opened. That includes something you may not
expect: the new, bigger memory of a list that you created *before* the scope.

```csharp no-sample
ArenaList<int> numbers = ArenaList<int>.Create(arena, 4); // before the mark
Arena.Mark mark = arena.Save();
for (int i = 0; i < 100; i++)
    numbers.Add(i);  // grows: the new memory comes after the mark
unsafe { arena.Restore(mark); } // frees it; numbers still uses it
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment, not a whole program"
let numbers = ArenaList<int>.Create(arena, 4)   // before the mark
let mark = arena.Save()
for i in 0 .. 99 do
    numbers.Add(i) |> ignore   // grows: the new memory comes after the mark
arena.Restore(mark)            // frees it; numbers still uses it
```

Look at where the memory of `numbers` ends, compared with the mark:

```text
 after Save()         | numbers: 4 places |  free ...
                                          ^ mark

 after 100 Adds       | numbers ...  its memory now goes past the mark |
                                          ^ mark

 after Restore(mark)  |                   |  free: whatever is allocated
                                          ^  next is written over numbers
```

With debug checks on, as they are in Debug builds on a desktop, the next use of `numbers` stops
the program with `Arena.DebugChecks: collection's buffer was freed`. Without them nothing reports
the mistake, and the list later holds wrong values.

**The rule:** while a scope is open, add only to collections you created inside it.

The rule is about the arena the scope is on. It holds for `ArenaList`, `Dict` and `StrBuilder`,
for a .NET `List<T>` or `Dictionary` that was made in this arena, and for object scopes too. A
collection that lives on the heap or in a different arena is safe, because it grows where it was
made.

When temporary work has to add something to a collection that lives longer, do the work in
[scratch memory](use-scratch-memory.html) or in another arena, and copy only the
result:

| What you have | How to copy it into the arena `target` |
|---|---|
| a `StrBuilder` | `sb.ToArenaString(target)` |
| a string | `Str.ToArenaString(target, s)` |
| an `ArenaList` or a `Dict` | `list.Clone(target)`, `dict.Clone(target)` |

[Keep a string](../../guides/text/keep-a-string.html) shows this with a complete program.

## Other mistakes and their messages

**Restoring a wrong mark** stops the program in every build:

| Message | What happened |
|---|---|
| `Arena.Restore: the mark doesn't belong to this arena's current contents` | The mark is from another arena, or from before a `Reset()`. |
| `Arena.Restore: the mark was already freed by restoring an older one (restore marks newest first)` | The marks were restored in the wrong order. This check can miss the mistake when much was allocated since, which is one more reason to use `OpenScope()`. |

**Copying a list with `=`** doesn't copy its items. After `var b = a`, both names mean the same
`ArenaList`, `Dict` or `StrBuilder`. Call `a.Clone(arena)` for a real copy.

**Using one arena from two threads** isn't allowed. Give each thread its own. With debug checks
on, two threads that use an arena at the same moment stop the program with
`Arena.DebugChecks: the arena was used by two threads at once`.

**Using data after it was freed** is the mistake behind every `unsafe` call on this page.
[Catch arena mistakes](../checks/catch-arena-mistakes.html) explains the checks that find
it and how to turn them on in any build.

**Forgetting to check for failure.** When there is no memory left, `Alloc` returns null and
`Add` returns `false`. An `Arena` variable that was never set (`default(Arena)`) behaves the same
way. [Limit how much memory an arena uses](#what-happens-when-the-memory-runs-out) shows how to get an
exception instead.

<a id="details"></a>

## How it works

An arena keeps its memory in **blocks**. Inside a block it only remembers where the free part
starts. To allocate, it moves that point forward, which is why allocating is fast. To free, it
moves the point back, however many things there were.

```text
 | first | second | third |            free             |
                          ^ the next allocation starts here
```

- When a block is full, the arena takes a new one. Each new block has the size of the two before
  it together. For `Arena.Create(128)` the sizes are 128, 128, 256, 384, 640 and so on. Something
  too big for the next block gets a block of its own.
- Each allocation can choose its **alignment**, the number its address must be a multiple of. The
  default is 16. Pass another as `align`, for example 64.

The [Arena reference](../../reference/library/arena.html) lists every member.

## Limit how much memory an arena uses

An [arena](../../reference/glossary.html#arena) asks the system for more memory whenever it is full. If
your program reads a file or a request that is much bigger than you expected, the arena grows with it.
On Linux and macOS the system almost never refuses, so the program can use up the machine's memory
until the system kills it, without a message.

You can give an arena a largest size. This part shows how, what happens when the arena reaches it, and
how to see how much memory your program needs.

### Give an arena a largest size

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

### What happens when the memory runs out

By default nothing stops the program. The call that asked for memory tells you that it failed, and you
have to look:

| Call | Result when there is no memory |
|---|---|
| `Add` or `Set` on a collection | `false` |
| `Alloc`, `AllocArray` | `null` |
| `AllocSpan` | an empty span |

This is the same whether the arena reached its `maxCapacity` or the system had no more to give.

<a id="throw-instead-of-checking-for-null"></a>

#### Throw an exception instead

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

#### Refuse one request and go on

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

The handler needs an SDK newer than 0.27.0. In older ones, [`catch` and `finally` never run](../../errors/without-catch-blocks.html).

This prints `the request is too big`, and the program continues. The arena is as full as it was when it
failed, so reset it before the next request. The code does that in `finally`, which also runs when nothing failed.
[Survive running out of memory](../../errors/catch-null-references.html#survive-running-out-of-memory) says more.

#### Other messages

The text after `out of memory` says why the arena couldn't grow:

| Message | Reason |
|---|---|
| `Arena: out of memory (it reached its maxCapacity)` | the limit you set |
| `Arena: out of memory (its buffer is full)` | the arena was made with [`Arena.FromBuffer`](#put-an-arena-in-your-own-buffer), which uses a buffer of yours and can't grow |
| `Arena: out of memory` | the system had no more memory. This really happens on DOS and WebAssembly |

Requests that are wrong in themselves, such as a negative count or a bad alignment, never throw. They
return `null` also with `throwOnOutOfMemory: true`.

### Limit scratch memory

[Scratch memory](../../reference/glossary.html#scratch-memory) (`Arena.Scratch`) uses an arena that the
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

### See how much memory an arena needs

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

## Put an arena in your own buffer

An [arena](../../reference/glossary.html#arena) normally asks the system for its memory, and asks for more
when it is full. On a machine with a few kilobytes you want to decide that yourself: how much memory it
gets, and where that memory is.

`Arena.FromBuffer` makes an arena out of memory that you give it. It never asks the system for more, so it
can't use more than you gave it. When it is full, allocations fail
[as they do for any arena](#what-happens-when-the-memory-runs-out): `Alloc` returns
`null`, and `Add` on a collection returns `false`.

This part shows a buffer for a short task first, and then one that lasts as long as the program.

<a id="an-arena-in-a-buffer-of-your-own"></a>

### Use a buffer for a short task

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

### Use a buffer that lasts as long as the program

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
[Build tables at compile time](../../guides/generated-code/build-tables-at-compile-time.html) explains
when an array becomes part of the program. The `fixed` array works in every build, and it can also
start with values in it, when a static constructor fills it in a loop.

</div>

<div class="lang-text" data-lang="fsharp">

F# has no structs with an array inside, so there is no F# version of C#'s static buffer. Use an
array that is made once, as above, or memory from `NativeMemory.Alloc`. Both take their memory
from the heap once, and never again. In a Release build, an F# array can also become part of the
program, but only under some conditions: it has at most 8,192 elements, and is in a file of its own.
[Build tables at compile time](../../guides/generated-code/build-tables-at-compile-time.html) explains them.

</div>

## See also

- [Set the size of scratch memory](use-scratch-memory.html#set-the-size-of-scratch-memory) does the same for scratch memory.
- [Fit in 50 KB](../../platforms/c64/fit-in-50-kb.html) uses such arenas on a Commodore 64.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`Arena` is in `lib/Arena.cs`. The examples come from `samples/Arena.cs`, `samples/Memory.fs` and
`samples/Strings.cs`; the output shown is in `tests/expected/`. `samples/Guards.cs` makes each
mistake on purpose, and `tests/expected/Guards.fail` holds the messages.

`samples/Guards.cs` has a case for each way to run out of memory, and `tests/expected/Guards.fail`
holds the message each must print. Run one with `./run.sh Guards <case>`: `out-of-memory`,
`arena-limit`, `buffer-full` or `scratch-limit`.

The examples come from `samples/Arena.cs`, `samples/Memory.fs` and `samples/SmallArena.cs`.
