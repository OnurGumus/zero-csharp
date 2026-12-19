---
title: Catch arena mistakes
index: 9
---

# Catch arena mistakes

In .NET a reference keeps its object alive. An [arena](../../concepts/memory.html) doesn't work
that way: it frees everything in it at once, whether or not something still points there. What
is left is a stale pointer, and the trouble with a stale pointer is that it usually still works.

This program takes an `int` from an arena, frees the arena's memory with `Reset`, and reads the
`int` again:

```csharp no-sample
Arena frame = Arena.Create(4096, "frame");
unsafe
{
    int* count = frame.Alloc<int>();
    *count = 7;
    frame.Reset();
    Console.WriteLine(*count);   // invalid read, even if it prints 7
}
```

```text
 before Reset                       after Reset

 frame: | 7 |   free ...   |        frame: |   free ...        |
          ^                                  ^
          count                              count still points here,
                                             and the 7 is still in memory
```

With protection off it can print 7 and look right. That result tells you what
bytes happened to be there. It tells you nothing about whether the program
still has permission to read them. It goes wrong later, when the arena gives those
bytes to something else and `count` reads that instead. The wrong value then shows up far from
the line that caused it, and perhaps only on some runs.

Two checks turn such a mistake into a stop at the line that made it. This page says what they
are, when they are on, and then goes through the mistakes they catch, one at a time.

## The two checks

| | Debug checks | Page protection |
|---|---|---|
| Setting | `Arena.DebugChecks` | `Arena.PageProtection` |
| How it works | The library checks its own records every time you use a collection, and overwrites freed memory with the byte `0xDD`. | The operating system takes away access to freed memory, so any read or write there is a fault. |
| Catches | A list, dictionary or string builder used after its memory was freed, two threads using one arena, a static field left pointing into freed memory. | Anything that touches freed memory: a pointer, a span, an object, a field. With a stronger setting, also one step past either end of an allocation. |
| Where | Every target. | Linux, macOS, Windows, Android and iOS. |
| Cost | Small: a check on every collection call and a fill on every free. | Large: every block of memory takes at least a whole page. For testing only. |

When either one finds a mistake, the program prints a message and stops with a non-zero exit
code. Under a debugger it stops at the offending line. This is not an exception:
[`Catch.Run`](../errors/recover-from-errors.html) can't recover from it, because the program's
memory can no longer be trusted.

With page protection on, the program above no longer prints 7. The first line is the only
change:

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

```text
Arena "frame":
Arena.PageProtection: memory was used after Arena.Reset freed it
```

So the same last line does one of three things:

| Checks | `Console.WriteLine(*count)` |
|---|---|
| none | prints `7`, until a later allocation reuses the memory |
| debug checks only | prints `-572662307`: the freed memory was filled with `0xDD`, and that is `0xDDDDDDDD` read as an `int` |
| page protection | stops the program with the message above |

A value of `0xDDDDDDDD` in a debugger or in a program's output is therefore a clue in itself:
something read freed memory. (Memory allocated with `zero: false` and never written holds the
same bytes.)

<a id="debug-builds-have-the-first-two-on"></a>
<a id="sdk-defaults"></a>

## Are they on already?

Usually, yes. A Debug build (`dotnet build`, `dotnet run`) turns them on for you where the
target can afford them. A Release build (`-c Release`) has both off.

| Debug build for | Debug checks | Page protection |
|---|---|---|
| Linux, macOS, Windows, the iOS simulator | on | on |
| Android, .NET, a native library | on | off |
| WebAssembly, DOS, UEFI, C64, X16, microcontrollers | off | off |

So if a program misbehaves on a small machine, build it in Debug for your own computer and run
it there first. It is the same code with far more checking.

The second and third rows have reasons:

- Android has less address space to set aside for freed pages.
- A native library runs inside someone else's program and shares that program's fault handling.
- On small targets the debug checks alone add 2 to 3 KB, which a Commodore 64 can't spare.

You can still ask for a check that is off by default, as the next section shows. Page
protection is the exception: where the system can't protect pages (the last row, and .NET), the
setting does nothing and reads back as `PageProtection.None`.

<a id="standard-checks"></a>

## Turn them on yourself

Set a preset as the first thing in `Main`, before the program creates an arena or starts a
thread. An arena keeps the page layout and the fill of freed memory it was created with, so
for those a preset set later applies only to arenas made after it. The checks that
collections run on themselves follow the setting at once, for collections that already exist
too.

<!-- sample: samples/BuildGuards.cs standard -->
```csharp
Arena.Diagnostics = ArenaDiagnostics.Standard;
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs standard -->
```fsharp no-check reason="the SDK tests build and run the Memory sample"
Arena.Diagnostics <- ArenaDiagnostics.Standard
```

A preset sets both checks at once:

| `ArenaDiagnostics` | Debug checks | Page protection | Use it |
|---|---|---|---|
| `Off` | off | `None` | to measure speed or memory use |
| `Standard` | on | `UseAfterFree` | day to day; it is what Debug builds use on a desktop |
| `Overruns` | on | `Overruns` | when a pointer or C code may [write past the end](#past-the-end) |
| `Underruns` | on | `Underruns` | when something may [write before the start](#before-the-start) |

`Overruns` and `Underruns` both include `UseAfterFree`. They can't be combined: run the program
once with each.

<a id="choose-individual-checks"></a>

### One check without the other

After a preset, each setting can be read or changed alone. A test that runs for hours may need
to reuse freed addresses, for example, which page protection never does:

```csharp no-sample
Arena.Diagnostics = ArenaDiagnostics.Standard;
Arena.PageProtection = PageProtection.None;   // debug checks stay on
```

| Setting | Values |
|---|---|
| `Arena.DebugChecks` | `true` or `false` |
| `Arena.PageProtection` | `None`, `UseAfterFree`, `Overruns` or `Underruns` |

Collections follow the current `DebugChecks` setting, so it can change while the program
runs. Page protection, and whether freed memory is filled with `0xDD`, are fixed for an arena
when it is created.

### For the whole project

Two properties in the project file set what the program starts with, in any configuration.
This keeps the debug checks a Debug build has and turns page protection off:

```xml
<PropertyGroup>
  <ZeroGuardPages>false</ZeroGuardPages>
</PropertyGroup>
```

`ZeroDebugChecks` does the same for debug checks. A setting the program makes itself, before
its first arena, wins over both.

## A collection used after its arena was reset

`Reset` frees everything in the arena, and that includes the list's own memory, not only its
items. The variable `list` is still there, pointing at memory the arena will hand out again.

<!-- sample: samples/Guards.cs list-after-reset -->
```csharp
Arena.DebugChecks = true;
Arena arena = Arena.Create(256);
ArenaList<int> list = ArenaList<int>.Create(arena);
list.Add(1);
unsafe { arena.Reset(); }
list.Add(2);
```

```text
Arena.DebugChecks: collection used after its arena was reset or restored
```

**Caught by:** debug checks. `ArenaList`, `Dict`, `StrBuilder`, `StrDict`, `RefList` and
`RefDict` all check, on every call, that their memory is still allocated.

**Fix:** create the list again after the reset. A list that must survive belongs in an arena
that isn't reset.

<a id="turn-on-arena.guardpages"></a>
<a id="use-after-free"></a>

## A pointer, span or object used after its memory was freed

A collection can check itself because every use goes through its methods. A raw pointer, a
span or an ordinary object has no method to put a check in: reading it is a single machine
instruction. Here `best` is an object made inside a scope, and the scope frees it at its
closing brace:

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

With both checks off, this can print `90` and hide the bug until another allocation reuses
the memory.

**Caught by:** page protection. It gives every block of the arena whole pages of its own. When
`Reset`, `Restore`, `Destroy` or the end of a scope frees a block, the system takes away all
access to those pages and never gives the addresses out again:

```text
 while the scope is open           after the scope ends

 | older data | scope's objects |  | older data | no access, for good |
              ^ the scope starts a new block here
```

It works for pointers, spans, collections, objects, static fields and copies of a destroyed
arena.

**Fix:** copy what must outlive the scope before the scope ends.
[Keep a result with `CopyOut`](run-dotnet-code-in-an-arena.html#keep-a-result-with-copyout)
does it for objects and [Keep a string](keep-a-string.html) for text.

Things to know about page protection:

- **It finds only mistakes that run.** Test the paths you care about.
- **It is slow and uses a lot of memory.** Each block is at least a page (16 KB on Apple
  hardware), and every scope starts a new block. `Capacity`, `BlockCount` and `Dump()` show
  different numbers than without it.
- **Freed addresses are never reused,** so a test that runs for a long time can use up its
  address space. Turn page protection off for such a test.
- **Memory you supply isn't protected.** That is an arena made with `FromBuffer`, and objects
  made with `new` outside an object scope, which are never freed anyway.

## A collection that grew inside a scope

A scope frees what was allocated after it opened. A list made *before* the scope can still
allocate *inside* it: when it runs out of room and grows, its new buffer is new memory.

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

```text
Arena "in place":
Arena.DebugChecks: collection's buffer was freed (it grew after Save() and was used after Restore(), or its arena was reset)
```

**Caught by:** debug checks. Without them nothing reports this, and the list keeps reading
memory that later allocations overwrite.

**Fix:** inside a scope, add only to collections created inside it. Or do the temporary work
in [scratch memory](use-scratch-memory.html), which is separate from your arenas, and copy the
result out. [The Restore hazard](../../concepts/memory.html#the-restore-hazard) has the longer
explanation.

<a id="turn-on-arena.guardoverruns"></a>
<a id="past-the-end"></a>

## One step past the end

Spans and collections check their indexes. A raw pointer doesn't, and neither does C code that
was given one. A loop that runs one step too far writes into whatever comes next in the arena,
usually the next allocation, and the damage shows up somewhere else, later.

The `Overruns` preset puts a page without access right after every allocation:

```text
 one allocation, with Overruns:

 | bookkeeping | unused |   the allocation's bytes   | no access |
                                                     ^ page boundary
```

The first byte past the end is on that page, so touching it stops the program there:

<!-- sample: samples/Guards.cs pages-overrun-pointer -->
```csharp
Arena.Diagnostics = ArenaDiagnostics.Overruns;
Arena frame = Arena.Create(4096, "frame");
int* totals = frame.AllocArray<int>(count);
unsafe
{
    for (int i = 0; i <= count; i++)   // <= : one too many
        totals[i] = i;                 // stops at i == count
}
```

```text
Arena "frame":
Arena.PageProtection: memory just past the end of an allocation was used (an overrun)
```

**Caught by:** page protection set to `Overruns`. It is much slower than `UseAfterFree`, so use
it for one test run, not all the time:

- **Every allocation gets pages of its own,** at least two, and several system calls. Objects
  made in an object scope count too. On Linux a program with very many live allocations can
  reach the system's limit on memory mappings.
- **Nothing grows in place,** so collections copy when they grow, and `Used`, `Capacity` and
  `BlockCount` differ from a normal run.
- **Only past the end.** A write before the start goes unnoticed; that is the next section.
- **Odd sizes leave a small gap.** `Alloc<T>`, `AllocArray<T>` and `AllocSpan<T>` end exactly
  at the protected page. `Alloc(size, align)` with a size that isn't a multiple of `align`
  leaves up to `align - 1` unprotected bytes after it.

<a id="turn-on-arena.guardunderruns"></a>
<a id="before-the-start"></a>

## One step before the start

A negative index writes over whatever sits just before the allocation, often the arena's own
bookkeeping. The `Underruns` preset puts the page without access in front instead:

```text
 one allocation, with Underruns:

 | bookkeeping | no access |   the allocation's bytes   | unused |
                           ^ first byte
```

```text
Arena "prefix":
Arena.PageProtection: memory just before the start of an allocation was used (an underrun)
```

**Caught by:** page protection set to `Underruns`, with the same costs as `Overruns`. An
allocation can have its protected page at one end only, which is why the two are separate
runs.

## Two threads using one arena or collection

Arenas, `ArenaList` and `Dict` aren't thread-safe. Two threads adding at the same moment lose
items or receive the same memory twice, and nothing says so.

<!-- sample: samples/Guards.cs threads-list -->
```csharp
Arena.DebugChecks = true;
Arena shared = Arena.Create(4096, "shared");
ArenaList<int> results = ArenaList<int>.Create(shared);
Parallel.For(0, 1_000_000, results, static (list, i) => list.Add(i));
```

```text
Arena "shared":
Arena.DebugChecks: an ArenaList was used by two threads at once. Give each thread its own, or take a lock around it.
```

**Caught by:** debug checks, on targets that have threads (Linux, macOS, Windows, Android,
iOS). They see two operations that overlap in time, which a shared list in a `Parallel.For`
does almost at once. Handing a list from one thread to another, one after the other, is fine.
`StrBuilder` and the other collections aren't checked.

**Fix:** give each thread its own arena and list, and gather the results after the loop.
[Give each thread its own arena](../concurrency/run-in-parallel.html#give-each-thread-its-own-arena)
shows how.

The build finds most of these before the program runs, as warning ZERO028. See
[An arena or list shared between threads](../errors/check-at-build-time.html#an-arena-or-list-shared-between-threads-zero028).

<a id="use-openscope-instead-of-save-and-restore"></a>

## Marks restored in the wrong order

`Save()` returns a mark, and `Restore(mark)` frees everything allocated since. Marks must be
restored newest first. Restoring an older mark also ends every mark saved after it, and
restoring one of those stops the program:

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

```text
Arena "order":
Arena.Restore: the mark was already freed by restoring an older one
```

**Caught by:** the arena itself, in every build, with neither check on. The check can miss an ended mark once enough
has been allocated again to cover its position.

**Fix:** use `OpenScope()` in place of `Save()` and `Restore()`. It is the same thing as a
`using` block, and leaving the block by any path, an early `return` included, restores the
mark in the right order. The example under
[A collection that grew inside a scope](#a-collection-that-grew-inside-a-scope) uses it.
`OpenScope` is `unsafe` because everything allocated inside the block is freed when it ends.

<a id="name-your-arenas"></a>

## Read the message

Give each arena a name: `Arena.Create(size, "frame")`. Most messages then start with a line
saying which arena it was, as in the examples above. In a program with several arenas that
is the first thing you need to know. The arena keeps a reference to the name and doesn't copy
it, so pass a string that outlives the arena, such as a literal.

The arena's name goes to standard output and the message to standard error. The program then
aborts with a non-zero exit code. To see the line, run the program under a debugger:
[Debug a program](../errors/debug-a-program.html#when-a-program-stops) shows how, and what the
crash trace of a program run without one means.

Two messages have no name line: a collection whose own header was freed, and a list index out
of range.

<a id="what-the-checks-cant-catch"></a>

## What the checks miss

- **Debug checks alone** miss stale pointers, spans, strings and objects. Those need page
  protection.
- **Page protection** sees only the accesses that happen in the runs you make, and only to
  memory an arena owns. A buffer you lent to an arena and objects on the ordinary heap are
  outside it.
- **Neither** runs on a C64 or a microcontroller in a Release build. Find the mistake on a
  desktop first.

For objects made in a scope, the [NoEscape](../errors/prove-with-contracts.html#check-row-lifetimes-with-noescape)
check can also follow an object through helper methods without running the program.

<a id="throw-instead-of-checking-for-null"></a>
<a id="stop-at-a-budget"></a>
<a id="see-where-the-memory-goes"></a>
<a id="check-for-leaks"></a>
<a id="find-leaks"></a>
<a id="objects-that-pile-up-on-the-heap"></a>
<a id="an-arena-that-keeps-growing"></a>
<a id="memory-growth-and-limits"></a>
<a id="other-checks"></a>

## Related checks

These find other kinds of mistake. Only the check on static fields and queued async work
depends on the settings above: it needs debug checks on in the scope's arena. The others
work with every setting.

| The problem | Where to look |
|---|---|
| Memory keeps growing, or an arena is never destroyed | [Find memory leaks](find-memory-leaks.html) |
| A loop must allocate nothing, or stay within a budget | [Test memory usage](test-memory-usage.html) |
| A method must use no allocator at all, an arena included, checked when it is built | [Check that a method never allocates or waits](check-a-method-never-allocates.html) |
| A static field filled the first time it is used, inside a scope (build warning ZERO025) | [Caches filled on first use](run-dotnet-code-in-an-arena.html#caches-filled-on-first-use) |
| A static field or queued async work still pointing into a scope when it ends (with debug checks on, the program stops) | [What must not outlive the scope](run-dotnet-code-in-an-arena.html#what-must-not-outlive-the-scope) |
| A fiber that never yields and keeps the others waiting | [Find a fiber that keeps the others waiting](../concurrency/use-fibers.html#find-a-fiber-that-keeps-the-others-waiting) |
| A stack that runs out on a C64, DOS or a microcontroller | [Fit in 50 KB](../retro/fit-in-50-kb.html) |

<a id="what-the-library-stops-the-program-for"></a>

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The failing examples on this page come from
[`samples/Guards.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Guards.cs),
which makes one mistake per run, well over a hundred in all.
[`tests/expected/Guards.fail`](https://github.com/OnurGumus/zero-csharp/blob/master/tests/expected/Guards.fail)
has one line per case with the message it must print, so that file is the full list of what
is caught. Run one with `./run.sh Guards <case>`.

`test.sh` can run every sample with a check turned on from the start:

| Variable | What it turns on | CI runs it on |
|---|---|---|
| `ZERO_GUARDS=1` | what an SDK Debug build has: both checks from the first arena | |
| `ZERO_GUARD_PAGES=1` | page protection, `UseAfterFree` | x64 Linux |
| `ZERO_GUARD_OVERRUNS=1` | page protection, `Overruns` | arm64 Linux |
| `ZERO_FIBER_WATCHDOG=1` | the fiber watchdog at 200 ms | |
| `ZERO_STACK_CHECK=1` | stack checks, with `--c64`, `--dos`, `--pico2` or `--r4`; `2` also prints how much each run used | |

For `lib/` and zerocore, CI also reads the compiled code with `scripts/static-stores/check.sh`
and reports every static field or instance field filled with a new object outside a static
constructor, its owner's allocator or `ObjectAllocator.Lasting()`.

See [Memory without a GC](../../concepts/memory.html) and the
[`Arena` reference](../../reference/arena.html).
