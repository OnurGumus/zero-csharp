---
title: Catch arena mistakes
index: 3
---

# Catch arena mistakes

An [arena](../../reference/glossary.html#arena) is a block of memory that your program fills with
objects and lists, and then frees all at once. Nothing stops you from keeping a variable that
still refers to something in it. If you use that variable after the arena was freed, the program
reads memory that may already hold something else.

In a Debug build on Linux, macOS or Windows, the SDK checks for this. The program stops at the
mistake and prints a message. This page shows how to read the message. Then it goes through the
mistakes one at a time: the code, the message, and the fix.

## What a mistake looks like

This program makes two players. Each one is made in an
[object scope](../../reference/glossary.html#object-scope): a `using` block in which `new` takes
its memory from the arena, and at whose end that memory is free again.

```csharp no-sample
using System;

class Player
{
    public string Name = "";
    public int Score;
}

static class Program
{
    static Player MakePlayer(Arena round, string name, int score)
    {
        unsafe
        {
            using (round.OpenObjectScope())
                return new Player { Name = name, Score = score };
        }   // the scope ends here and frees the player
    }

    static void Main()
    {
        Arena round = Arena.Create(4096, "round");
        Player best = MakePlayer(round, "Ada", 90);
        Player next = MakePlayer(round, "Bob", 40);
        Console.WriteLine($"best: {best.Name}, {best.Score}");
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0: a mistake on purpose"
open System

type Player = { Name: string; Score: int }

[<Safety "wrong on purpose: the player is used after its scope">]
let makePlayer (round: Arena) name score =
    use _ = round.OpenObjectScope()
    { Name = name; Score = score }
    // the scope ends here and frees the player

let round = Arena.Create(4096un, "round")
let best = makePlayer round "Ada" 90
let next = makePlayer round "Bob" 40
printfn "best: %s, %d" best.Name best.Score
```

The best player is Ada, with 90 points. A Release build (`dotnet run -c Release`) has no checks,
and it prints this:

```text
best: Bob, 40
```

Nothing crashed, but the answer is wrong. Ada's memory was free after the first scope, so Bob was
written into the same place. The variable `best` still refers to that place:

```text
 after the first MakePlayer            after the second MakePlayer

 round: |  free (was Ada, 90) |        round: |  free (was Bob, 40) |
           ^                                     ^
           best                                  best and next
```

It could also have printed `Ada, 90`. The old values stay in memory until something overwrites
them, so such a program can look correct for a long time.

Now run the same program with plain `dotnet run`, which makes a Debug build. It stops when it
reads `best`:

```text
Arena "round":
Arena.PageProtection: memory was used after Arena.Restore, or the end of a scope, freed it
at +0xc6f8 +0x7da4 +0x8714 +0x5438 +0x5260 +0xecec +0xf338
   at BflatLib_Arena__FreedMemoryUsed +0x118
   at BflatLib_Arena__OnFault +0x140
   at zero_native_osx_arm64_Program__Main +0xbc
   at zero_native_osx_arm64__Module___StartupCodeMain +0x38
```

<a id="name-your-arenas"></a>

## Read the message

The message has three parts:

1. **The arena.** `Arena "round":` is the name given to `Arena.Create(4096, "round")`. Give every
   arena a name, because in a program with several arenas this is the first thing you need to
   know. The arena doesn't copy the name, so pass a string that lives at least as long as the
   arena. A literal always does.
2. **What happened.** `memory was used after ... the end of a scope, freed it`. The word before
   the colon, here `Arena.PageProtection`, is the check that found it.
3. **Where.** The lines that start with `at` are the calls the program was in, innermost first.
   Skip the ones that start with `BflatLib_`, which are the library's. The first one after them is
   your method. Here the mistake is in `Program.Main`.

The names of the methods come from `dotnet run`. If you start the program file directly, you get
only the line of numbers. [Find where a program stopped](../../errors/debug-a-program.html#find-where-a-program-stopped)
shows how to turn such a line into names, and [Debug a program](../../errors/debug-a-program.html) how to
stop in a debugger on the exact line.

Two messages have no arena line: `collection used after its arena was reset or restored`, and a
list index that is out of range.

The program then ends with a non-zero exit code. A `catch` block can't
[handle this error](../../errors/recover-from-errors.html), because it isn't an exception. After
such a mistake the program's memory can't be trusted, so there is nothing safe to go on with.

### Find your message

| The message contains | Go to |
|---|---|
| `memory was used after Arena.Restore, or the end of a scope, freed it` | [An object used after its scope ended](#use-after-free) |
| `memory was used after Arena.Reset freed it`, or `after Arena.Destroy freed it` | [A list](#a-collection-used-after-its-arena-was-reset) or [a pointer or span](#a-pointer-or-span-used-after-a-reset) used after a reset |
| `an arena was used after Arena.Destroy` | [A list used after its arena was reset](#a-collection-used-after-its-arena-was-reset) |
| `collection used after its arena was reset or restored` | [A list used after its arena was reset](#a-collection-used-after-its-arena-was-reset) |
| `collection's buffer was freed` | [A list that grew inside a scope](#a-collection-that-grew-inside-a-scope) |
| `memory just past the end of an allocation was used`, or `just before the start` | [Find writes outside an allocation](arena-check-settings.html#find-writes-outside-an-allocation), on another page |
| `used by two threads at once` | [Two threads using one arena or list](#two-threads-using-one-arena-or-collection) |
| `the mark was already freed by restoring an older one` | [Marks restored in the wrong order](#marks-restored-in-the-wrong-order) |
| `a static field points at an object it is about to free` | [Fix objects that outlive their scope](../arenas/fix-objects-that-outlive-a-scope.html), on another page |

<a id="the-two-checks"></a>
<a id="debug-builds-have-the-first-two-on"></a>
<a id="sdk-defaults"></a>

## Are they on already?

There are two checks. They find different mistakes, so a Debug build uses both where it can:

- **Page protection** asks the operating system to block all access to memory that was freed. Any
  read or write there stops the program, whatever kind of variable it goes through.
- **Debug checks** are tests inside the library. Each time you use an `ArenaList` or another arena
  collection, it first checks that its own memory is still allocated. Freed memory is also filled
  with the byte `0xDD`, so old values don't look valid.

| Build | Debug checks | Page protection |
|---|---|---|
| Debug, for Linux, macOS, Windows or the iOS simulator | on | on |
| Debug, for Android or .NET, or a native library | on | off |
| Debug, for WebAssembly, DOS, UEFI, the C64, the X16 or a microcontroller | off | off |
| Release (`-c Release`), any target | off | off |

So on a desktop you don't have to turn anything on. If your program is for a small machine and
misbehaves there, first run it as a Debug build on your own computer. The mistake will usually
show up there.

[Choose which arena checks run](arena-check-settings.html) explains the reasons behind this table,
and how to turn a check on or off yourself.

<a id="use-after-free"></a>
<a id="turn-on-arena.guardpages"></a>
<a id="a-pointer-span-or-object-used-after-its-memory-was-freed"></a>

## An object used after its scope ended

This is the mistake in the program at the top of this page. An object made in a scope was
returned from the scope, and used later.

```text
Arena "round":
Arena.PageProtection: memory was used after Arena.Restore, or the end of a scope, freed it
```

**Which check finds it:** page protection. Reading `best.Name` is an ordinary memory read, with no
library code in between that could look for the mistake. Only the system can stop it.

**Fix:** before the scope ends, copy out what you need later. If that is one number, assign it to
a variable declared outside the scope. A number is copied, so it doesn't depend on the arena:

```csharp no-sample
int bestScore;
unsafe
{
    using (round.OpenObjectScope())
    {
        var best = new Player { Name = "Ada", Score = 90 };
        bestScore = best.Score;     // copied: safe to use later
    }
}
Console.WriteLine(bestScore);       // 90
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "only the score leaves the scope">]
let bestScore (round: Arena) =
    use _ = round.OpenObjectScope()
    let best = { Name = "Ada"; Score = 90 }
    best.Score      // copied: safe to use later

printfn "%d" (bestScore round)      // 90
```

If you need the whole object, make a second arena that lives longer and copy the object into it.
`AllocateObjectsHere` says where new objects go from now on, and `CopyOut` makes the copy:

```csharp no-sample
static Player MakePlayer(Arena round, Arena kept, string name, int score)
{
    unsafe
    {
        using (round.OpenObjectScope())
        {
            var player = new Player { Name = name, Score = score };
            using (kept.AllocateObjectsHere())
                return round.CopyOut(player);   // the copy is in `kept`
        }
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "only the copy in `kept` leaves the scope">]
let makePlayer (round: Arena) (kept: Arena) name score =
    use _ = round.OpenObjectScope()
    let player = { Name = name; Score = score }
    use _ = kept.AllocateObjectsHere()
    round.CopyOut(player)                       // the copy is in `kept`
```

With this version the program prints `best: Ada, 90`.
[Keep a result with `CopyOut`](../arenas/run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout) says
what exactly is copied, and [Keep a string](../../guides/text/keep-a-string.html) covers text.

## A collection used after its arena was reset

`Reset` empties an arena so that you can use it again. It frees everything in the arena. For an
`ArenaList` that means the items and also the list itself, because the list's own data is in the
arena too. The variable `list` is still there, but what it refers to is gone:

<!-- sample: samples/Guards.cs list-after-reset -->
```csharp
Arena.DebugChecks = true;
Arena arena = Arena.Create(256);
ArenaList<int> list = ArenaList<int>.Create(arena);
list.Add(1);
unsafe { arena.Reset(); }
list.Add(2);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0: a mistake on purpose"
[<Safety "wrong on purpose: the list is used after the reset">]
let listAfterReset () =
    let arena = Arena.Create(256un)
    let list = ArenaList<int>.Create(arena)
    list.Add(1) |> ignore
    arena.Reset()
    list.Add(2) |> ignore       // stops here
```

With both checks on, as in a Debug build on a desktop, page protection notices it first:

```text
Arena.PageProtection: memory was used after Arena.Reset freed it
```

Where only the debug checks are on, for example on Android, the message is a different one for the
same mistake:

```text
Arena.DebugChecks: collection used after its arena was reset or restored
```

`Destroy` gives the arena's memory back to the system, and using a list after it is the same
mistake. The message then says `after Arena.Destroy`.

**Which check finds it:** either one. `ArenaList`, `Dict`, `StrBuilder`, `StrDict`, `RefList` and
`RefDict` all test on every call that their memory is still allocated. With no checks, the second
`Add` works as if nothing were wrong, and writes into memory that belongs to nobody.

**Fix:** create the list again after the reset.

```csharp no-sample
unsafe { arena.Reset(); }
list = ArenaList<int>.Create(arena);   // a new list, in the empty arena
list.Add(2);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let mutable list = ArenaList<int>.Create(arena)
// ...
arena.Reset()
list <- ArenaList<int>.Create(arena)   // a new list, in the empty arena
list.Add(2) |> ignore
```

If the list has to keep its items across the reset, create it in another arena that you don't
reset at that moment.

## A pointer or span used after a reset

`Alloc` gives you a pointer: the address of a value in the arena. A pointer knows nothing about
the arena, so it goes on pointing at the same address after a reset. A
[span](../../reference/glossary.html#span) from `AllocSpan` has the same problem.

<div class="lang-text" data-lang="fsharp">

F# reads and writes through a pointer with `NativePtr`, which is in
`Microsoft.FSharp.NativeInterop`. Put `#nowarn "9"` at the top of the file, because F# warns about
every use of it.

</div>

<!-- sample: samples/Guards.cs pages-pointer-after-reset -->
```csharp
Arena.PageProtection = PageProtection.UseAfterFree;
Arena frame = Arena.Create(4096, "frame");
unsafe
{
    int* count = frame.Alloc<int>();
    *count = 7;
    frame.Reset();
    Console.WriteLine(*count);   // stops here
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0: a mistake on purpose"
[<Safety "wrong on purpose: count is read after the reset">]
let pointerAfterReset () =
    let frame = Arena.Create(4096un, "frame")
    let count = frame.Alloc<int>()
    NativePtr.write count 7
    frame.Reset()
    printfn "%d" (NativePtr.read count)     // stops here
```

```text
Arena "frame":
Arena.PageProtection: memory was used after Arena.Reset freed it
```

**Which check finds it:** page protection. The same last line gives three different results,
depending on what is on:

| Checks | What the last line does |
|---|---|
| none | prints `7`, or something else once the arena has given that memory to another value |
| debug checks only | prints `-572662307` |
| page protection | stops the program with the message above |

The odd number in the middle row is what the four bytes `0xDDDDDDDD` give when they are read as an
`int`. If you see `-572662307` in your output, or `0xDDDDDDDD` in a debugger, the program probably
read freed memory. (Memory you allocated with `zero: false` and never wrote to holds the same
bytes.)

**Fix:** read the value before the reset, and keep the value, not the pointer.

```csharp no-sample
int value = *count;     // read it while the memory is still allocated
frame.Reset();
Console.WriteLine(value);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let value = NativePtr.read count    // read it while the memory is allocated
frame.Reset()
printfn "%d" value
```

## A collection that grew inside a scope

A [scope](../../reference/glossary.html#scope) from `OpenScope` frees everything that was allocated
in the arena after the scope began. A list that you made *before* the scope can still allocate
*inside* it, because a full list needs more memory for the next item. The end of the scope frees
that extra memory, but the list still counts on it:

```text
 before the scope     inside the scope            after the scope

 | list: 4 items |    | list: 10 items       |    | list: 4 |  freed  |
                 ^ scope opens here                         ^ the list still
                                                              thinks it has 10
```

<!-- sample: samples/Guards.cs grew-in-place -->
```csharp
Arena.DebugChecks = true;
Arena arena = Arena.Create(256, "in place");
ArenaList<int> list = ArenaList<int>.Create(arena, 4);

Arena.Scope temp;
unsafe { temp = arena.OpenScope(); }
using (temp)
{
    // The list is still the arena's newest allocation, so its buffer
    // is made longer where it is: it starts before the scope's mark
    // and now ends after it.
    for (int i = 0; i < 10; i++)
        list.Add(i);
}
list.Get(0);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0: a mistake on purpose"
[<Safety "wrong on purpose: the list grows inside the scope">]
let addTen (arena: Arena) (list: ArenaList<int>) =
    use _ = arena.OpenScope()
    for i in 0 .. 9 do
        list.Add(i) |> ignore

let arena = Arena.Create(256un, "in place")
let list = ArenaList<int>.Create(arena, 4)
addTen arena list
list.Get(0) |> ignore       // stops here
```

```text
Arena "in place":
Arena.DebugChecks: collection's buffer was freed (it grew after Save() and was used after Restore(), or its arena was reset)
```

The message says `Save()` and `Restore()` because a scope is made of these two calls: opening it
calls `Save`, and its end calls `Restore`.

**Which check finds it:** debug checks. On their own they can miss it, if something new was
allocated over the freed part before you use the list again. With page protection on too, as in a
Debug build on a desktop, freed memory is never given out again, so this can't happen.

**Fix:** create the list inside the scope that fills it, and take only the result out.

```csharp no-sample
int sum = 0;
using (temp)
{
    ArenaList<int> list = ArenaList<int>.Create(arena, 4);
    for (int i = 0; i < 10; i++)
        list.Add(i);
    for (int i = 0; i < list.Count; i++)
        sum += list.Get(i);
}
Console.WriteLine(sum);     // 45
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "the list is made and used inside the scope">]
let sumOfTen (arena: Arena) =
    use _ = arena.OpenScope()
    let list = ArenaList<int>.Create(arena, 4)
    for i in 0 .. 9 do
        list.Add(i) |> ignore
    let mutable sum = 0
    for i in 0 .. list.Count - 1 do
        sum <- sum + list.Get(i)
    sum

printfn "%d" (sumOfTen arena)       // 45
```

If the list has to live longer than the scope, do the temporary work in
[scratch memory](../arenas/use-scratch-memory.html) in place of the scope. Scratch memory is a separate
arena, so your list can grow in its own arena while the work goes on.

## Two threads using one arena or collection

Arenas, `ArenaList` and `Dict` may be used by only one thread at a time. When two threads add at
the same moment, items get lost, or both threads receive the same piece of memory.

<!-- sample: samples/Guards.cs threads-list -->
```csharp
Arena.DebugChecks = true;
Arena shared = Arena.Create(4096, "shared");
ArenaList<int> results = ArenaList<int>.Create(shared);
Parallel.For(0, 1_000_000, results, static (list, i) => list.Add(i));
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0: a mistake on purpose"
let shared = Arena.Create(4096un, "shared")
let results = ArenaList<int>.Create(shared)
Parallel.For(0, 1_000_000, fun i -> results.Add(i) |> ignore) |> ignore
```

With no checks, one run of this program on a 12-core Mac ended with about 256,000 items in place
of a million, and no error. With debug checks on, it stops almost at once:

```text
Arena "shared":
Arena.DebugChecks: an ArenaList was used by two threads at once. Give each thread its own, or take a lock around it.
```

**Which check finds it:** debug checks, on targets that have threads: Linux, macOS, Windows,
Android and iOS. They see it only when two operations really overlap in time. Passing a list from
one thread to another is fine, if the first has finished with it. `StrBuilder` and the other
collections aren't checked.

The build also looks for this mistake in the code, and gives warning ZERO028 for most cases before
you run anything
([Check memory shared by threads](../../errors/check-at-build-time.html#check-memory-shared-by-threads)).

**Fix:** let each step of the loop write to its own place in an array. No two threads then touch
the same element. After the loop, a single thread puts the results into the list:

```csharp no-sample
int[] squares = new int[1000];
Parallel.For(0, squares.Length, squares, static (all, i) => all[i] = i * i);

ArenaList<int> results = ArenaList<int>.Create(arena);
foreach (int square in squares)     // one thread again
    results.Add(square);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let squares: int[] = Array.zeroCreate 1000
Parallel.For(0, squares.Length, fun i -> squares[i] <- i * i) |> ignore

let results = ArenaList<int>.Create(arena)
for square in squares do            // one thread again
    results.Add(square) |> ignore
```

If the threads need arenas for their own work, give each thread one:
[Give each thread its own arena](../../guides/concurrency/protect-shared-data.html#give-each-thread-its-own-arena)
has an example. A `lock` around every `Add` is also correct, but then the threads wait for each
other.

<a id="use-openscope-instead-of-save-and-restore"></a>

## Marks restored in the wrong order

`Save()` returns a mark, which remembers how full the arena is. `Restore(mark)` frees everything
allocated since then. If you have two marks, restore the newer one first. Restoring the older one
frees more, including the place the newer mark stands for:

<!-- sample: samples/Guards.cs restore-order -->
```csharp
Arena arena = Arena.Create(256, "order");
Arena.Mark outer = arena.Save();
arena.AllocArray<byte>(64);
Arena.Mark inner = arena.Save();
arena.AllocArray<byte>(64);
unsafe
{
    arena.Restore(outer); // also ends `inner`
    arena.Restore(inner);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0: a mistake on purpose"
[<Safety "wrong on purpose: the marks are restored in the wrong order">]
let restoreOrder () =
    let arena = Arena.Create(256un, "order")
    let outer = arena.Save()
    arena.AllocArray<byte>(64) |> ignore
    let inner = arena.Save()
    arena.AllocArray<byte>(64) |> ignore
    arena.Restore(outer)    // also ends `inner`
    arena.Restore(inner)    // stops here
```

```text
Arena "order":
Arena.Restore: the mark was already freed by restoring an older one (restore marks newest first)
```

**Which check finds it:** neither of the two. `Restore` itself tests the mark, in every build,
Release included. It can miss the mistake if enough was allocated again in the meantime to reach
the mark's old position.

**Fix:** use `OpenScope()` in place of `Save()` and `Restore()`. It returns something you put in a
`using`, and the end of the `using` block does the restore. Blocks inside each other always end in
the right order, and also when you leave one early with `return`:

```csharp no-sample
unsafe
{
    using (arena.OpenScope())
    {
        arena.AllocArray<byte>(64);
        using (arena.OpenScope())
        {
            arena.AllocArray<byte>(64);
        }   // frees the inner 64 bytes
    }       // frees the outer 64 bytes
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "nothing from the scope is used after it">]
let inner (arena: Arena) =
    use _ = arena.OpenScope()
    arena.AllocArray<byte>(64) |> ignore    // freed when inner returns

[<Safety "nothing from the scope is used after it">]
let outer (arena: Arena) =
    use _ = arena.OpenScope()
    arena.AllocArray<byte>(64) |> ignore    // freed when outer returns
    inner arena
```

`OpenScope` needs `unsafe` in C# and `[<Safety>]` in F#, because the compiler can't check that you
don't keep something from inside the block.

<a id="what-the-checks-cant-catch"></a>

## What the checks miss

- **Code that didn't run.** Both checks look at what the program does, not at its text. Test the
  parts you care about.
- **Memory that doesn't belong to an arena.** Page protection doesn't cover an arena made with
  `Arena.FromBuffer`, which uses a buffer of yours. Objects made with `new` outside a scope aren't
  covered either, but they are never freed, so this mistake can't happen to them.
- **Pointers, spans, strings and objects, when only the debug checks are on.** Those need page
  protection.
- **Everything, where the checks are off.** That is every Release build, and also a Debug build for a
  small machine such as the C64 or a microcontroller. Look for the mistake in a Debug build on a
  desktop first.

Another tool can follow an object made in a scope through your methods without running the
program: [check row lifetimes with NoEscape](../../errors/prove/prove-more.html#check-row-lifetimes-with-noescape).

<a id="throw-instead-of-checking-for-null"></a>
<a id="stop-at-a-budget"></a>
<a id="see-where-the-memory-goes"></a>
<a id="check-for-leaks"></a>
<a id="find-leaks"></a>
<a id="objects-that-pile-up-on-the-heap"></a>
<a id="an-arena-that-keeps-growing"></a>
<a id="memory-growth-and-limits"></a>
<a id="other-checks"></a>

## Other memory problems

The checks on this page are about memory that is used after it was freed. These pages are about other
problems:

| The problem | Where to look |
|---|---|
| A loop with a pointer goes one step too far and overwrites another value | [Find writes outside an allocation](arena-check-settings.html#find-writes-outside-an-allocation) |
| Memory keeps growing, or an arena is never destroyed | [Find memory leaks](find-memory-leaks.html) |
| Many objects made with `new` stay on the heap | [Find what fills the heap](find-memory-leaks.html#find-what-fills-the-heap) |
| An arena must stay within a size | [Limit how much memory an arena uses](../arenas/work-with-an-arena.html#limit-how-much-memory-an-arena-uses) |
| A test should fail when a loop allocates | [Test memory usage](test-memory-usage.html) |
| A method must never allocate, checked when it is built | [Check that a method never allocates](check-a-method-never-allocates.html) |
| A static field is filled for the first time inside a scope (build warning ZERO025) | [Fix objects that outlive their scope](../arenas/fix-objects-that-outlive-a-scope.html) |
| A static field, or async work that hasn't finished, still refers to an object when its scope ends. With debug checks on, the program stops | [Fix objects that outlive their scope](../arenas/fix-objects-that-outlive-a-scope.html) |
| One fiber keeps all the others waiting | [Find a fiber that keeps the others waiting](../../guides/concurrency/use-fibers.html#find-a-fiber-that-keeps-the-others-waiting) |
| The stack runs out on a C64, DOS or a microcontroller | [Fit in 50 KB](../../platforms/c64/fit-in-50-kb.html) |

<a id="what-the-library-stops-the-program-for"></a>

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

Most of the failing C# examples on this page come from
[`samples/Guards.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Guards.cs),
which makes one mistake per run, well over a hundred in all.
[`tests/expected/Guards.fail`](https://github.com/OnurGumus/zero-csharp/blob/master/tests/expected/Guards.fail)
has one line per case with the message it must print, so that file is the full list of what
is caught. Run one with `./run.sh Guards <case>`.

For `lib/` and zerocore, CI also reads the compiled code with `scripts/static-stores/check.sh`
and reports every static field or instance field filled with a new object outside a static
constructor, its owner's allocator or `ObjectAllocator.Lasting()`.

See [Memory without a GC](../index.html) and the
[`Arena` reference](../../reference/library/arena.html).
