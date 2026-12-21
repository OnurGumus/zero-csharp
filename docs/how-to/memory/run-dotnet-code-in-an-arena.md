---
title: Run ordinary .NET code in an arena
index: 1
---

# Run ordinary .NET code in an arena

For a synchronous calculation, try a [checked temporary scope](temporary-scopes.html)
first. For example, the SDK can check a local list and its count.
The SDK can also [split a line into fields](../../concepts/strings.html#print-an-order-before-the-scope-closes).
The word counter below goes further. It loops over the words and
updates a dictionary, which the temporary checker can't verify.
Here you supply the arena and check
that nothing will read the words after the scope closes.

Imagine checking a large file for repeated words. On the line `a b a c`, you
want to report `a x2`. To find that one result, you split the line into words,
build a table of counts and make a list of the words that occurred twice or
more. On the next line you start over.

In [zero mode](../../concepts/glossary.html#zero-mode), reassigning the
variables leaves all those temporary objects on the heap. There is no garbage
collector to reclaim them. A file with a million lines could leave a million
tables behind.

An **arena** lets you reclaim a whole group of objects together. An **object
scope** tells ordinary code where to put the objects it creates on this thread.
Open one per line. The same `Split`, `Dictionary` and `List` calls work inside it.

```text
Read "a b a c"    [words] [counts a=2 b=1 c=1] [report a x2]
Print the report                              -> a x2
Close the scope   [space available for the next line       ]
```

If you can print the answer immediately, you're done. If another part of the
program needs the report later, [keep a copy](#a-round-with-dictionary-list-and-strings)
before closing the scope. First we'll measure whether a loop really does
reuse its memory.

## Wrap the code in an object scope

For this measurement a small array and a string stand in for the work per line.
The loop repeats 1,000 times. Watch the heap counter and the value `42` stored
before the loop. We want zero extra heap bytes and the original `42` intact.

The sample's `Echo` helper (`echo` in F#) returns its input text so the
compiler can't turn the concatenation into a single literal. Each round
adds 16 array elements and four characters to `frameTotal`. Expect
20,000 after the last round.

`Arena.Create(4096)` makes the arena. `OpenObjectScope()` opens the scope, and the closing brace
of the `using` block ends it. In F#, `arena scoped { ... }` opens the scope, runs its body and
closes it:

<!-- sample: samples/Arena.cs object-scope-free -->
```csharp
// OpenObjectScope also frees what the block created when it closes,
// so objects live exactly as long as the using block. The arena can
// hold longer-lived data too: only what came after the scope opened
// is freed.
Arena scoped = Arena.Create(4096);
int* kept = scoped.Alloc<int>();       // lives past every scope
unsafe { *kept = 42; } // SAFETY: kept points at an int in scoped.
nuint usedOutside = scoped.Used;
long heapBeforeFrames = System.GC.GetTotalAllocatedBytes();
int frameTotal = 0;
for (int round = 0; round < 1000; round++)
{
    Arena.ObjectScope objects;
    // SAFETY: nothing created inside is used after the block.
    unsafe { objects = scoped.OpenObjectScope(); }
    using (objects)
    {
        int[] cells = new int[16];
        string text = Echo("ab") + Echo("cd");
        frameTotal += cells.Length + text.Length;
    }   // cells and text are freed here
}
long frameHeapGrowth = System.GC.GetTotalAllocatedBytes() - heapBeforeFrames;
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs object-scope-free -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// arena frame { } frees what its body created when it ends, so objects
// live exactly as long as the body; only a number, a struct of numbers or
// a string (copied out) comes back. The arena can hold longer-lived data
// too: only what came after the scope opened is freed.
let scoped = Arena.Create(4096un)
let longLived = scoped.Alloc<int>()
NativePtr.write longLived 42

[<Safety "the body returns an int and stores nothing outside">]
let frameRound () =
    arena scoped {
        let cells: int[] = Array.zeroCreate 16
        let text = echo "ab" + echo "cd"
        return cells.Length + text.Length
    }

let usedOutside = scoped.Used
let mutable frameTotal = 0
for _ in 1 .. 1000 do
    frameTotal <- frameTotal + frameRound ()
```

The C# sample then prints:

```text
Objects freed with their scope, 1000 rounds: heap growth 0 bytes, arena blocks 1
Only the scopes' objects freed: True
```

A thousand rounds left nothing on the heap, and the arena never needed a second block. The `int`
made in the arena before the scopes still holds 42: a scope frees only what came after it opened.

`OpenObjectScope()` is `unsafe`, as `Arena.Reset` is. Everything made inside dies with the block,
and the compiler can't see a reference that outlives it. The `SAFETY` comment is your promise
that none does ([unsafe and SAFETY comments](../../concepts/glossary.html#unsafe-and-safety-comments)).
[What must not outlive the scope](#what-must-not-outlive-the-scope) lists the ways that promise
can break.

What a scope catches, and what it doesn't:

| Freed with the scope | Not affected |
|---|---|
| arrays, strings, `List<T>`, `Dictionary`, `HashSet<T>`, `Queue<T>`, `Stack<T>`, `StringBuilder` | arena collections (`ArenaList`, `Dict`, `StrBuilder`) |
| boxed values, closures and delegates | `NativeMemory` |
| objects of your own classes | memory from `Arena.Scratch` |
| what the library makes for you: `string.Split`'s array and strings, `ToString()` | |

The right column doesn't come from `new`, so it keeps its own lifetime.

A scope applies only to the thread that opens it, so each thread of a
[parallel loop](../concurrency/run-in-parallel.html) can send its objects to an arena of its own.

## A round with Dictionary, List and strings

Now try the word counter. It cycles through `a b a c`, `x y x x` and `b b c c`
for 300 rounds. Only the latest report must survive. On the final line both `b`
and `c` appear twice. Where should those two strings live?

The code uses two arenas. `requests` holds the work for one line. `keep` holds
the report until the next round replaces it. Follow `repeated` through the
code. The call to [`requests.CopyOut`](#keep-a-result-with-copyout) copies
the list and its strings while `keep` is accepting new objects. The table
of counts stays behind.

<!-- sample: samples/NetCollections.cs object-scope-dotnet -->
```csharp
Arena.ObjectScope objects;
// SAFETY: nothing made in the block is used after it; the
// result is copied out into `keep` first.
unsafe { objects = requests.OpenObjectScope(); }
using (objects)
{
    // Code written for .NET, as it is.
    var counts = new Dictionary<string, int>();
    foreach (string word in line.Split(' '))
    {
        counts.TryGetValue(word, out int n);
        counts[word] = n + 1;
    }
    var repeated = new List<string>();
    foreach (KeyValuePair<string, int> pair in counts)
        if (pair.Value > 1)
            repeated.Add($"{pair.Key} x{pair.Value}");

    // Keep the list: copy it, and its strings, into `keep`.
    Arena.ObjectScope into;
    // SAFETY: keep isn't reset while `kept` is in use.
    unsafe { into = keep.AllocateObjectsHere(); }
    using (into)
        kept = requests.CopyOut(repeated);
}   // counts, repeated and the strings are freed here
```

The sample checks that after every round the `requests` arena is back where it started, and
that `kept` still holds the last round's result (`b x2`, `c x2`), even after `requests` is
destroyed.

**Checking a round.** Marking the whole round `[NoAlloc]` gives warning ZERO027 even for
opening the scope. Pass a span to the part that should work without allocating and mark
that method. In a test, put `arena.AssertNoGrowth()` around a warmed-up round. Open the
scope inside that check so it closes first.
[Arenas, scopes and collections](check-a-method-never-allocates.html#arenas-scopes-and-collections)
shows both checks together.

## Or reset the arena yourself

`AllocateObjectsHere()` sends objects into the arena but frees nothing when it ends. Pair it
with `Reset` when a whole arena holds one round's objects and nothing else:

<!-- sample: samples/Arena.cs object-scope -->
```csharp
// Ordinary C# allocates with calloc and never frees. Inside
// AllocateObjectsHere the same code allocates in the arena, so
// resetting it frees everything the round created.
Arena rounds = Arena.Create(4096);
long heapBefore = System.GC.GetTotalAllocatedBytes();
int total = 0;
for (int round = 0; round < 1000; round++)
{
    Arena.ObjectScope objects;
    // SAFETY: nothing created in the round is kept past the Reset.
    unsafe { objects = rounds.AllocateObjectsHere(); }
    using (objects)
    {
        int[] cells = new int[16];            // an array
        int offset = round;
        System.Func<int, int> shift = x => x + offset; // closure, delegate
        string text = Echo("ab") + Echo("cd"); // a new string
        total += shift(cells.Length) + text.Length;
    }
    unsafe { rounds.Reset(); } // SAFETY: see above.
}
long heapGrowth = System.GC.GetTotalAllocatedBytes() - heapBefore;
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs object-scope -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Ordinary F# allocates with calloc and never frees. Inside an object
// scope the same code allocates in the arena, so resetting it frees
// everything the round created: the array, the closure, the string.
let rounds = Arena.Create(4096un)

[<Safety "nothing created in a round is kept past the Reset">]
let round (n: int) =
    let result =
        use _ = rounds.AllocateObjectsHere()
        let cells: int[] = Array.zeroCreate 16
        let shift = fun x -> x + n
        let text = echo "ab" + echo "cd"
        shift cells.Length + text.Length
    rounds.Reset()
    result

let heapBefore = GC.GetTotalAllocatedBytes()
let mutable rounded = 0
for i in 0 .. 999 do
    rounded <- rounded + round i
let heapGrowth = GC.GetTotalAllocatedBytes() - heapBefore
```

```text
Objects in an arena, 1000 rounds: heap growth 0 bytes, arena blocks 1
Every round ran: True
```

`GC.GetTotalAllocatedBytes()` is the way to check such a loop. In zero mode it counts every byte
allocated on the heap so far, outside arenas, so a loop that leaves it unchanged allocated nothing
there. (A count that rises is not always a leak: it also counts the few buffers the library frees,
such as the array a `List<T>` leaves behind when it grows.) On .NET (`ZeroTarget=dotnet`) it is
.NET's own count of everything ever allocated, so the same check would see each round.

## .NET collections grow where they were made

A collection made before the scope opened can still be used and grown inside it. Each of .NET's
collections (`List<T>`, `Dictionary`, `HashSet<T>`, `Queue<T>`, `Stack<T>`, `BitArray`) notes
where objects were going when it was made, its *home*. It takes every array it needs later from
there, whatever scope is open when it grows:

```text
  made on the heap, grows inside a scope   ->  the new array comes from the heap,
                                               and the scope's end doesn't touch it
  made in an arena, grows later            ->  the new array comes from that arena
```

So a `List<string>` of results kept for the whole run, made outside every scope, can collect
results inside one. The strings added to it are a different matter: made inside the scope, they
die with it, so copy them out as the next section shows.

One case still breaks: a collection made in an arena *before* a scope on that same arena opened.
Its home is that arena, so its new array lands after the scope's start, and the scope's end frees
it. That is [the Restore hazard](../../concepts/memory.html#the-restore-hazard). The arena
collections (`ArenaList`, `Dict`, `StrBuilder`) always grow in their own arena, so the same holds
for them. With debug checks on, using such an arena collection afterwards stops the program
([A collection that grew inside a scope](catch-arena-mistakes.html#a-collection-that-grew-inside-a-scope)).

## Keep a result with `CopyOut`

A round usually produces something to keep: a list of results, a parsed message, a model. Its
objects are in the arena the scope frees. `Arena.CopyOut(value)` copies the value, and every
object it reaches in that arena, to wherever objects are going now. In the
[Dictionary example](#a-round-with-dictionary-list-and-strings), `CopyOut` runs inside
`keep.AllocateObjectsHere()`, so the copy of `repeated` and its strings goes into `keep`.

### A value that changes for the whole run

An arena frees everything in it at once, which suits data that dies together. A value that changes
for as long as the program runs doesn't fit that. An immutable one (an F# record updated with
`with`, a list with an item added in front, a model in an Elmish-style update loop) makes a new
version on every change and leaves the old one behind. Nothing frees the old versions, so its arena
grows with every change, and it can't be reset while the newest version still lives in it.

`CopyOut` lets the arena be emptied anyway. Two arenas take turns: changes go into the live one.
When it has grown enough, the value moves to the other one, and the live one is reset, old
versions and all.

```text
live arena (before)                spare arena (after CopyOut)
[v1][v2][list][v3][old] ... [v9]   [v9][list]
                                        |
static data, other arenas: shared  -> ["title"]  (not copied)

live.Reset(): v1..v9 freed at once; the two arenas swap roles
```

<!-- sample: samples/ArenaCopies.cs copy-out-move -->
```csharp
// The value copied out of `from` into `to`, then `from` emptied,
// old versions and all.
[return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(value))]
static T? Move<T>(ref Arena from, ref Arena to, T? value) where T : class
{
    Arena.ObjectScope objects;
    // SAFETY: what is made here is the copy, which is kept; `to`
    // isn't emptied while the caller keeps it.
    unsafe { objects = to.AllocateObjectsHere(); }
    T? copy;
    using (objects)
        copy = from.CopyOut(value);
    // SAFETY: nothing from `from` is used after the copy.
    unsafe { from.Reset(); }
    return copy;
}
```

<!-- sample: samples/ArenaCopies.cs copy-out-loop -->
```csharp
// Every change makes a new board in the live arena, s_first.
// Past the limit, the board moves to s_second, and the two
// swap: the copy's arena is the live one now.
using (Into(s_first))
    board = board.Add(i % 7);
if (s_first.Used > Limit)
{
    board = Move(ref s_first, ref s_second, board);
    (s_first, s_second) = (s_second, s_first);
    moves++;
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs copy-out -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// An immutable value makes a new version on every change and leaves the
// old one behind, which nothing frees. Two arenas take turns: changes go
// into the live one; when it has grown enough, the value is copied into
// the other one, and the live one is emptied, old versions and all.
type Board = { Cards: int list; Moves: int }

let mutable live = Arena.Create(4096un, "live")
let mutable spare = Arena.Create(4096un, "spare")
let mutable board = { Cards = []; Moves = 0 }

[<Safety "only the copy is kept past the Reset">]
let compact () =
    board <-
        use _ = spare.AllocateObjectsHere()
        live.CopyOut board
    live.Reset()
    let emptied = live
    live <- spare
    spare <- emptied

[<Safety "compact copies the board out before each Reset">]
let play (card: int) =
    board <-
        use _ = live.AllocateObjectsHere()
        { Cards = card :: List.truncate 49 board.Cards
          Moves = board.Moves + 1 }
    if live.Used > 16384un then compact ()

for i in 1 .. 20000 do
    play (i % 7)
```

The C# sample makes 20,000 changes to a board of 50 cards with ten boards of undo. The live arena
moves on at 64 KB, and the memory stays under twice that, where one arena would hold every board
ever made:

```text
Model: 50 cards, sum 148, 10 boards of undo, undo sum 147
Memory stayed bounded: True
```

### What it copies

`CopyOut` needs no code for your types. The compiler writes down, for every type, where its
references are (the map .NET's collector uses), and `CopyOut` follows it.

- **Objects, arrays, strings, closures and boxed values** are copied.
- **An object reached twice is copied once,** so shared structure stays shared (ten undo boards
  that share most of their cards copy as one set of cards), and cycles are fine.
- **.NET's collections** (`List<T>`, `Dictionary`, `HashSet<T>`, `Queue<T>`, `Stack<T>`,
  `BitArray`) are copied too, and the copies grow in the arena they were copied to.

What it doesn't do:

- **Objects outside the arena are shared, not copied.** String literals, static data, objects in
  other arenas or on the heap outlive the arena anyway. But one that points back into the arena
  still points there after the copy, so make the value's objects in the arena, root included. A
  root made outside that reaches the arena's objects stops the program.
- **Only references are followed.** A pointer into the arena's memory (a field of pointer type,
  or the library's `ArenaList`, `Dict` and the like, which keep their items there) is copied as a
  number, and is stale once the arena is reset; `Arena.DebugChecks` catches a later use. Use
  .NET's collections in values you copy out.
- **Objects must go elsewhere.** Calling it while `AllocateObjectsHere` sends objects into the
  same arena stops the program.

On .NET (`ZeroTarget=dotnet`) objects aren't in arenas and the collector frees old versions, so
`CopyOut` returns the value itself and the same code runs there.

## What must not outlive the scope

Objects made inside a scope die with it, so nothing may keep a reference to one. For your own
code, the `SAFETY` comment is your promise. This section goes through the ways that promise
breaks: the plain mistake, two that the C# compiler makes for you, and async work that is still
waiting. [Caches filled on first use](#caches-filled-on-first-use) is one more.

Most of the checks below are [debug checks](../../concepts/glossary.html#debug-checks-and-page-protection):
they run when `Arena.DebugChecks` was on when the arena was created. A Debug build has it on for
Linux, macOS, Windows, iOS, Android and .NET ([Are they on already?](catch-arena-mistakes.html#are-they-on-already)).

### An object kept past the scope

Here `best` is assigned inside the scope and read after it. Its memory was freed at the closing
brace:

<!-- sample: samples/Guards.cs pages-object-after-scope -->
```csharp
Arena.Diagnostics = ArenaDiagnostics.Standard;
Arena frame = Arena.Create(4096, "frame");
Player best;
Arena.ObjectScope objects;
unsafe { objects = frame.OpenObjectScope(); }
using (objects)
{
    best = new Player { Name = "Ada", Score = Opaque(90) };
}   // best's memory is freed here
Console.WriteLine(ScoreOf(best));   // stops here
```

```text
Arena "frame":
Arena.PageProtection: memory was used after Arena.Restore, or the end of a scope, freed it
```

(`Opaque` only hides the value from the compiler:
[Opaque() and Check()](../../concepts/glossary.html#opaque-and-check).) Only page protection
catches this. The sample turns it on in its first line; a Debug build has it on for Linux,
macOS, Windows and the iOS simulator. Without it, the program may print `90` and hide the bug.
[Catch arena mistakes](catch-arena-mistakes.html#use-after-free) explains the check.

**Fix:** copy what must outlive the scope with [`CopyOut`](#keep-a-result-with-copyout) before
the scope ends, or [keep a string](keep-a-string.html) for text.

To find such a reference without running the program, mark the method that opens the scope with
`[NoEscape]` (F# `[<NoEscape>]`) and
[run DotNetProve](../errors/prove-with-contracts.html#check-row-lifetimes-with-noescape). It
follows supported helper calls and reports stores that could leave a reference to freed memory.
The SDK build alone does not run this check.

What if you hand the object to another method before the scope ends?
The object still dies with the scope. [Check ownership and borrowing](check-ownership.html)
shows how to check both sides of the handoff and when to copy the data out.

### A lambda that captures nothing, first run in the scope

<div class="lang-text" data-lang="csharp">

The C# compiler creates a lambda that captures nothing the first time it runs, and keeps it in a
hidden static field. If that first time is inside the scope, the static field ends up pointing
into the arena:

<!-- sample: samples/Guards.cs lambda-in-scope -->
```csharp
Arena.DebugChecks = true;
Arena frame = Arena.Create(1024, "frame");
Arena.ObjectScope objects;
unsafe { objects = frame.AllocateObjectsHere(); }
using (objects)
{
    // The first run of a lambda that captures nothing creates it and
    // caches it in a static field: here, inside the arena.
    System.Func<int, int> twice = static x => x * 2;
    twice(21);
}
// The check runs here, before the lambda's memory is freed.
unsafe { frame.Reset(); }
```

`Reset`, `Restore` and `Destroy` check every static field, and stop the program if one points
into the memory they are about to free:

```text
Arena "frame":
Arena.Reset: a static field points at an object it is about to free: a lambda that captures nothing first run in an object scope (run it once before), or a cache filled there (make it in ObjectAllocator.Lasting()).
```

**Fix:** run such code once before opening a scope. Code in a static constructor is safe too:
whatever one creates is allocated outside every scope, since it's kept for the rest of the
program.

</div>

<div class="lang-text" data-lang="fsharp">

F# has no trap of this kind. fsc keeps a lambda that captures nothing in a static field it fills when the module starts, outside any scope, and makes a closure for one that captures where it's called, which inside an object scope goes in the arena with the rest. `samples/Memory.fs` above checks that its thousand rounds leave nothing on the heap.

</div>

### A lambda that captures a variable from outside

<div class="lang-text" data-lang="csharp">

A lambda that captures a variable declared outside the scope is cached in the object that holds
that variable, which the check can't see. Nothing reports it.

**Fix:** declare what a lambda captures inside the scope, or in a method called from it.
`CountAbove` declares the variable its lambda captures, `limit`, as a parameter, so the closure
is made inside the scope on every call:

<!-- sample: samples/Queries.cs capture-method -->
```csharp
// The trap: the lambda captures `limit`, so every call of CountAbove
// allocates a closure to hold `limit`, and a delegate, never freed.
static int CountAbove(int[] numbers, int limit)
    => numbers.AsQuery().Where(x => x > limit).Count();
```

<!-- sample: samples/Queries.cs capture-in-scope -->
```csharp
// In an arena's object scope the closure and delegate go into the
// arena, and each Reset frees them. With DebugChecks on, each Reset
// also checks that no static field points into the arena: the
// lambdas the compiler caches in static fields all ran before, so
// none does.
Arena.DebugChecks = true;
Arena frame = Arena.Create(4096, "frame");
Arena.DebugChecks = false;
before = GC.GetTotalAllocatedBytes();
for (int i = 0; i < 1000; i++)
{
    Arena.ObjectScope objects;
    // SAFETY: nothing created inside is kept past the Reset.
    unsafe { objects = frame.AllocateObjectsHere(); }
    using (objects)
        checksum += CountAbove(numbers, threshold);
    unsafe { frame.Reset(); } // SAFETY: see above.
}
long scoped = GC.GetTotalAllocatedBytes() - before;
```

The sample checks that `scoped` is 0: the thousand calls leave nothing on the heap.

</div>

<div class="lang-text" data-lang="fsharp">

F# makes a closure for a lambda that captures where it's called, so inside an object scope it goes in the arena with the rest, as the section above says.

</div>

### Async work still waiting

Async work can outlive a scope without your code keeping a reference. An async method that
awaits, a `Task.Delay`, a `Task.Run`, a `Task.RunOnThread` call, an async file read, write or
flush: each is an object made in the scope. The library keeps it on a queue until it runs or
finishes, while a call on another thread, or a read into an arena's buffer, may still be using
that memory. If the scope ends first, the queue points at freed memory, and the program goes
wrong later, far from the cause:

```text
 scope opens ── Task.Delay(1000) made in the arena, put on the timer list
 scope ends  ── arena memory freed; the timer list still points at it
 1 s later   ── the timer fiber completes freed memory
```

With debug checks on, `Reset`, `Restore` and `Destroy` look at the thread's queues too, and stop
the program naming what is still waiting:

```text
Arena "frame":
Arena.Restore: a Task.Delay hasn't finished, and memory it uses is about to be freed. Await it first.
```

**Fix:** await what a scope starts before the scope ends.

The same check covers these cases:

- **A `Task.RunOnThread` call made outside the scope** counts too, when the method it calls is on
  an object in the arena.
- **An observer from the arena.** Suppose you create a `TaskCompletionSource` outside the scope
  and await its task inside it. Completing the source after the scope ends would resume the
  method in freed memory. The same goes for `WhenAll`, `WhenAny` and `WaitAsync`: finish the
  wait before freeing the arena. Once `WhenAny` has a winner, or a token cancels `WaitAsync`,
  the wait removes its other observers, and tasks that use no memory from the scope can then
  finish later.
- **An [async local](../concurrency/use-async-and-await.html#keep-a-value-across-awaits)** can
  point into an arena in a waiting child even after you clear the parent's value. Finish the
  child before freeing the arena. The check includes both keys and values in running and
  suspended operations, and its message names the value:

  ```text
  Arena "local":
  Arena.Reset: AsyncLocal.Value points at an object it is about to free. Restore the previous value and finish child work before the scope ends.
  ```

## Caches filled on first use

A static field that is filled the first time it's needed, such as a table or a lookup, is filled
by whichever code needs it first. If that code runs inside an object scope, the table goes into
the scope's arena. The arena frees it, and the static field is left pointing at freed memory:

```text
 scope opens ── Unit(1) finds s_units empty, makes the table in the arena
 Reset       ── arena memory freed; s_units still points at it
 Unit(2)     ── reads freed memory, or what the arena put there since
```

The mistake, in its smallest form:

<!-- sample: samples/Guards.cs cache-in-scope -->
```csharp
Arena.DebugChecks = true;
Arena frame = Arena.Create(1024, "frame");
Arena.ObjectScope objects;
unsafe { objects = frame.AllocateObjectsHere(); }
using (objects)
{
    // Filled on first use, inside the scope: the array is in the
    // arena (ObjectAllocator.Lasting() would put it outside).
    if (s_cache == null)
        s_cache = new string[] { "B", "KB" };
}
unsafe { frame.Reset(); }
```

With debug checks on, the `Reset` stops the program:

```text
Arena "frame":
Arena.Reset: a static field points at an object it is about to free: a lambda that captures nothing first run in an object scope (run it once before), or a cache filled there (make it in ObjectAllocator.Lasting()).
```

**Fix:** make the cache inside `using (ObjectAllocator.Lasting())` (in `System.Runtime`). Until
it ends, `new` on this thread allocates with `calloc`, as in a static constructor, so the cache
lasts for the whole program wherever its first use comes from. Outside every object scope it
changes nothing.

<!-- sample: samples/Arena.cs lasting -->
```csharp
// A cache a static fills the first time it's needed. That first time
// may be inside an object scope, whose arena frees what it made;
// Lasting() makes the cache with calloc instead, for the whole program.
static string[]? s_units;

static string Unit(int power)
{
    if (s_units == null)
        using (System.Runtime.ObjectAllocator.Lasting())
            s_units = new string[] { "B", "KB", "MB", "GB" };
    return s_units[power];
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs lasting -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// A cache a module fills the first time it's needed. That first time may
// be inside an object scope, whose arena frees what it made; Lasting()
// makes the cache with calloc instead, for the whole program.
let mutable units: string[] = null

let unitOf (power: int) =
    if isNull units then
        use _ = System.Runtime.ObjectAllocator.Lasting()
        units <- [| "B"; "KB"; "MB"; "GB" |]
    units[power]
```

The C# sample calls `Unit(1)` first inside an object scope, resets the arena with debug checks
on, and then calls `Unit(2)`:

```text
Cache made inside a scope outlives it: True
```

A static constructor needs none of this: what it makes is always kept outside every scope. Prefer
one when the cache can be made at startup. The library fills its own caches with `Lasting()`: the
invariant culture, time zones, number formats.

### The build warns about them

The SDK finds such caches when it builds. A method that fills a static outside a static
constructor (in F#, a module's `let mutable` outside its module's own code) gets warning ZERO025,
unless it uses `Lasting()`. Storing `null`, a string literal or another static's value is fine.

When what a method stores can't come from a scope, such as an object the program passed in, say
why on the field and name the methods whose stores that covers:

```csharp no-sample
[ScopeSafe("the program's own writer, passed in", nameof(SetLog))]
static TextWriter s_log;

public static void SetLog(TextWriter log) => s_log = log;
```

- A store in a lambda, an F# closure or a `task { }` counts as the function it's written in:
  name that one.
- A store from any other method still warns, and so does a method named that no longer stores to
  the field.
- `-p:ZeroStaticsCheck=false` turns the check off.
- The lambdas the compiler caches in statics aren't warned about, since you can't move them:
  `Arena.DebugChecks` finds those when the program runs.

[A static filled on first use (ZERO025)](../errors/check-at-build-time.html#a-static-filled-on-first-use-zero025)
shows the full warning and which SDK versions have it.

## See also

- [Memory without a GC](../../concepts/memory.html): arenas, and when to use which way of freeing.
- [Catch arena mistakes](catch-arena-mistakes.html): the checks a Debug build runs, including the
  ones for statics and queued work above.
- [Find memory leaks](find-memory-leaks.html) shows which sites keep allocating.
- [Keep a string](keep-a-string.html): copying text out of an arena that is about to go.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The examples on this page come from `samples/Arena.cs`, `samples/Memory.fs`,
`samples/NetCollections.cs`, `samples/ArenaCopies.cs`, `samples/Queries.cs` and
`samples/Guards.cs`; the output shown is in `tests/expected/`. The failing cases run with
`./run.sh Guards lambda-in-scope`, `cache-in-scope`, `async-local-in-scope` and
`pages-object-after-scope`. Their messages are in `tests/expected/Guards.fail`.

The library's own caches (in `lib/` and zerocore) use `Lasting()` too, and CI checks them with
`scripts/static-stores/check.sh`.
