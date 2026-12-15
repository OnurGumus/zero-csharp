---
title: Memory without a GC
index: 2
---

# Memory without a GC

In .NET, you allocate and the garbage collector frees: an object goes away some time after nothing
refers to it. Zero mode has no garbage collector. `new` calls `calloc`, and nothing ever frees the
result. This page explains what that means for the code you write, and the tool that replaces the
collector where it matters: the arena, a block of memory freed all at once.

**First time here?** Start with the quiz. A single answer, the list of mistakes
and the scores need to last for different amounts of time.

```text
                     first player                  second player
input buffer       [ 0 ] [ 5 ]                   [ 46 ] [ 5 ]
mistakes           [ list + string ] -> reset    [ empty list ]
scores             [             1             ,      2       ]
```

Each read overwrites the previous answer. Each report needs all the mistakes
from one round. The scores outlive both reports, so keep them outside the arena
you reset. [Try the two rounds yourself](../tutorial/another-round.html).

For a first pass, read through [three ways to free](#three-ways-to-free) and
[the Restore hazard](#the-restore-hazard). Come back to scratch memory and object
scopes when you need temporary collections or code that calls `new`.

## Plain code works, and leaks

Write the code as you would for .NET. Classes, virtual methods, interfaces, `List<T>`,
`Dictionary`, `string` with `+` and `$"..."`, lambdas: all of it compiles and runs with .NET's
results. Each allocation just stays for the rest of the run:

<!-- sample: samples/VirtualTest.cs new-leaks -->
```csharp
Console.WriteLine("--- 3. Virtual methods on classes (each `new` leaks) ---");
Animal dog = new Dog();
Animal cat = new Cat();
Console.WriteLine(dog.Sound());
Console.WriteLine(cat.Sound());
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs new-leaks -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
[<AbstractClass>]
type Animal() =
    abstract Sound: unit -> string

type Dog() =
    inherit Animal()
    override _.Sound() = "Woof"

type Cat() =
    inherit Animal()
    override _.Sound() = "Meow"

// Each object is on the heap for good: fine for the few that live as long
// as the program.
let dog: Animal = Dog()
let cat: Animal = Cat()
printfn "%s %s" (dog.Sound()) (cat.Sound())
```

Two objects allocated once are not a problem: they live as long as the program anyway. The same two
allocated per request, per frame or per line of input are: the program grows until memory runs
out. The same goes for a `List<T>` made in a loop, for boxing, and for `a + b` on strings.

So a program that runs and ends, a tool, a test, most of a tutorial, needs nothing more. A program
that runs for long needs memory with a lifetime, at the places where it keeps allocating. You don't
have to guess those places: the native [leak report and allocation
report](../how-to/memory/find-memory-leaks.html#read-the-exit-report) list them.

## Arenas free by lifetime

An arena, `lib/Arena.cs`, hands out memory by moving a pointer forward, and frees everything it handed
out at once. Freeing all at once is what makes it work without a GC: you don't track each object, you
track how long a group of objects lives.

So the rule is **one arena per lifetime**. A program typically has one arena that lives as long as the
program, one that is reset after every frame or request, and one for scratch work. You create each one
and pass it to whatever allocates; collections and strings live in the arena you give them. Arenas
are independent of each other:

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

Destroying `frame` later frees the list without touching any other arena.

A few properties follow from the design:

- **An `Arena` is a handle**, one pointer. Passing or storing it is free, and copies refer to the same
  arena. `default(Arena)` is "not created": every allocation from it returns null, and so does
  everything built on it.
- **Allocation returns null on failure**, and leaves the arena as it was. `ArenaList.Add` and the like
  return false.
- **Blocks grow as needed.** Normal blocks grow in a Fibonacci sequence from the first block's size (for
  `Create(128)`: 128, 128, 256, 384, 640 and so on), and an allocation too
  big for the next block gets a block of its own. Every allocation picks its alignment.
- **Not thread-safe.** Use one arena per thread. With `Arena.DebugChecks` on, an arena that two
  threads use at the same moment stops the program with a message
  ([Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html)).

## Three ways to free

**`Destroy()`** returns all of an arena's memory to the system. **`Reset()`** frees every allocation but
keeps the memory: it merges the blocks into one, so a loop that resets each round stops calling
`malloc` after the first.

**`Save()` and `Restore(mark)`** free only what was allocated since the mark. They are for temporary
work in an arena that also holds data to keep:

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

Marks must be restored newest first. Restoring a mark from another arena, or from before a `Reset()`,
ends the program with a message, and so does restoring a mark that an older one already ended, unless
enough has been allocated since to cover its position. That last case can slip through, which is why
**`OpenScope()`** is the preferred form. It is `Save()` and `Restore()` as a `using` block: leaving the
block, by any path including an early return, frees what was allocated inside it, and the pairs can't
get out of order.

```csharp no-sample
Arena.Scope temp;
// SAFETY: nothing allocated inside the block is used after it.
unsafe { temp = arena.OpenScope(); }
using (temp)
{
    // temporary allocations
}
```

`Destroy`, `Reset`, `Restore` and `OpenScope` are marked `unsafe`, because calling them is what turns
other pointers into dangling ones. [The memory safety rules](safety-rules.html) explains what that
marking means.

## The Restore hazard

One mistake none of the above prevents. An `ArenaList`, `Dict` or `StrBuilder` created before the mark may
grow after it. Its new buffer is then allocated after the mark, so `Restore` frees it while the
collection still points at it. Later allocations overwrite it, and nothing reports that:

```csharp no-sample
ArenaList<int> numbers = ArenaList<int>.Create(arena, 4); // before the mark
Arena.Mark mark = arena.Save();
for (int i = 0; i < 100; i++)
    numbers.Add(i);  // grows: the new buffer comes after the mark
unsafe { arena.Restore(mark); } // frees that buffer; numbers still uses it
```

The same goes for a .NET `List<T>` or `Dictionary` made in that arena before the mark. One made on
the heap, or in another arena, is safe: .NET's collections always grow where they were made.

The rule: between `Save()` and `Restore()`, only add to collections created after the mark. When
temporary work has to add to long-lived collections, do it in
[`Arena.Scratch`](../how-to/memory/use-scratch-memory.html) instead, whose memory is separate from
your arenas, or in a separate arena of your own, and copy the result out before that memory is
freed. With strings that copy is
`sb.ToArenaString(target)` or `Str.ToArenaString(target, s)`; with collections it is
`list.Clone(arena)` or `dict.Clone(arena)`. Copies are always explicit: `var b = a` on an `ArenaList`, `Dict`
or `StrBuilder` shares the contents, it doesn't copy them. [Keep a string](../how-to/memory/keep-a-string.html)
shows the pattern.

## Which to use

There are several ways to give memory a lifetime, from the one that changes nothing in your code to
the one that trusts you most. Pick per piece of code, not per program: one program often uses
several.

| | Use it for | Who makes sure nothing is used after it's freed |
|---|---|---|
| Plain `new`, `List<T>`, `string` + | Whatever lives as long as the program, and programs that run and end | Nothing is freed, so nothing to check |
| The same code in an [object scope](../how-to/memory/run-dotnet-code-in-an-arena.html), with `Arena.CopyOut` for what to keep | .NET code you don't want to rewrite, per request, frame or round: `List<T>`, `Dictionary`, strings, your classes | You: nothing made inside may outlive the scope. Debug builds catch statics and queued tasks that do, and guard pages catch the rest when it runs |
| [`Arena.Scratch`](../how-to/memory/use-scratch-memory.html) | Temporary work inside one call: buffers, lists, dictionaries, building a string | The compiler, plus a check when the program runs for one nesting case |
| An arena of yours with [arena collections](../how-to/memory/choose-a-collection.html) (`ArenaList`, `Dict`, `StrBuilder`, `Pool`) | Data that lives for a while, with memory you size and bound; small machines | You, when you call `Reset` or `Restore`, which are `unsafe`; `Arena.DebugChecks` catches mistakes while testing |
| [`NativeMemory`](../how-to/memory/free-memory-yourself.html) | One block with a lifetime of its own, or code shared with .NET that already uses it | You, entirely: nothing checks |

Interfaces alone don't need classes: a generic method constrained to the interface
(`where T : IShape`) calls a struct's methods directly, without boxing it. Classes are for when the
values really differ in type, like a list holding circles and squares, and for code you didn't
write.

## Coming from .NET

```text
  .NET                                  here
  ----                                  ----
  the GC frees an object later          nothing frees it; an arena frees a
                                        group of objects at once
  an object lives while referenced      an object lives as long as its arena
  IDisposable + using for a resource    using (arena.OpenScope()) frees what
                                        the block allocated
  a request's objects, collected later  using (arena.OpenObjectScope()) around
                                        the request's ordinary code
  ArrayPool<T>.Shared.Rent / Return     Arena.Scratch: scratch.AllocSpan<T>(n)
  string a + b, $"...", string.Format   the same (never freed), or
                                        Str.Format(arena, $"...") in a loop
  new StringBuilder() ... ToString()    StrBuilder.Create(arena), or
                                        scratch.Text() ... ToArenaString(arena)
  OutOfMemoryException                  null or false from an arena, or the
                                        exception with throwOnOutOfMemory
  GC.GetTotalAllocatedBytes()           the bytes never freed (in zero mode)
```

## Ordinary objects in an arena

Code you didn't write for arenas allocates the ordinary way: `new`, a lambda that captures a
variable, a boxed struct, `a + b` on strings. Inside an **object scope**, all of that goes into an
arena instead of to `calloc`, so freeing the arena frees it, .NET's collections and their arrays
included. A loop that would leak on every round then leaks nothing, with its code unchanged.
[Run ordinary .NET code in an arena](../how-to/memory/run-dotnet-code-in-an-arena.html) shows how,
how to keep a result with `Arena.CopyOut`, and what must not outlive the scope.

## Running out of memory

By default, out of memory is a value you check: null from an allocation, false from `Add`. Where the
code couldn't carry on anyway, create the arena with `throwOnOutOfMemory: true`. It then throws an
`OutOfMemoryException` instead, so nothing built on that arena has to check: a `Catch.Run` can get it
back ([Out of memory](../how-to/errors/recover-from-errors.html#out-of-memory)), and with none waiting the
program ends with a message. That matters most on DOS
and WebAssembly, where memory really does run out.

On Linux and macOS it rarely does: malloc promises memory the system doesn't have, and a runaway loop
eats RAM until the system kills the program. Give an arena a budget with `maxCapacity`, and it fails
at that size instead, the same way it fails when memory runs out:

<!-- sample: samples/Arena.cs max-capacity -->
```csharp
// A budget: past 64 KB of blocks, allocations fail as if memory had
// run out, even on systems where malloc never says no.
Arena request = Arena.Create(4096, "request", maxCapacity: 64 * 1024);
int* small = request.AllocArray<int>(1000);      // fine
int* huge = request.AllocArray<int>(100_000);    // null: over budget
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs max-capacity -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A budget: past 64 KB of blocks, allocations fail as if memory had run
// out, even on systems where malloc never says no.
let request = Arena.Create(4096un, "request", maxCapacity = 65536un)
let small = request.AllocArray<int>(1000)       // fine
let huge = request.AllocArray<int>(100_000)     // null: over budget
```

The cap counts the bytes of all blocks together. When the next block would cross it, the block shrinks
to what is left, so an allocation fails only when it can't fit at all. Use it for an arena that holds
what input you don't control turns into (a parsed request, a decoded file) and to give each part of a
small machine its share.

### An arena in a buffer of your own

`Arena.FromBuffer` puts the arena in memory you hand it. It never calls malloc or free, keeps its
bookkeeping at the start of the buffer (about 150 bytes on 64-bit targets, less on
32-bit ones), and can't
grow, so a full buffer fails like running out of memory. `Destroy()` only ends the handle, because the
memory is yours.

For a short-lived arena, the buffer can be on the stack:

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

For one that lives as long as the program, or one too big for the stack, use a static buffer: a struct
with a `fixed` array, kept in a static field. It is part of the program's data, like a global array in
C, so it costs neither heap nor stack, in every build. A `static readonly byte[]` made with
`new byte[512]` usually ends up there too, but only in an optimized build: in Debug it comes from the
heap when the program starts (see [Build tables at compile time](../how-to/libraries/build-tables-at-compile-time.html)). The struct's array can also start
filled in: a static constructor that writes it in a loop is worked out while compiling, like a table.

<div class="lang-text" data-lang="csharp">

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

</div>

<div class="lang-text" data-lang="csharp">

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

</div>

<div class="lang-text" data-lang="fsharp">

F# structs have no fixed-size buffers, so there is no F# version of this: an array made once, as above, or memory from `NativeMemory.Alloc` does the same job from the heap. (F# static values always come from the heap, even in Release: see [Build tables at compile time](../how-to/libraries/build-tables-at-compile-time.html).)

</div>

`FromBuffer` is unsafe because the arena can't check that the memory outlives it: an arena on the stack
must not be used after the method that made it returns.

## Checking and measuring

After `Reset()`, an old pointer into the arena still reads memory that looks valid, and an object
kept past its object scope still looks like an object. Debug builds made with the SDK turn on
the standard arena checks on Linux, macOS, Windows and the iOS simulator, which
catch most such mistakes where they happen. [Catch arena mistakes](../how-to/memory/catch-arena-mistakes.html)
covers those checks. See also [Find memory leaks](../how-to/memory/find-memory-leaks.html)
and [Test memory usage](../how-to/memory/test-memory-usage.html).

## Where to go next

- [Run ordinary .NET code in an arena](../how-to/memory/run-dotnet-code-in-an-arena.html): object
  scopes, `Arena.CopyOut`, and caches filled on first use.
- [Use scratch memory](../how-to/memory/use-scratch-memory.html): `Arena.Scratch`, the temporary
  memory the compiler checks.
- [Choose a collection](../how-to/memory/choose-a-collection.html): .NET's collections or the arena
  ones.
- [Keep a string](../how-to/memory/keep-a-string.html): copying text into an arena that lives long
  enough.
- [Strings without a GC](strings.html) and [the memory safety rules](safety-rules.html).
- The [Arena reference](../reference/arena.html) lists every member.
