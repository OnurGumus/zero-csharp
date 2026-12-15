---
title: Catch arena mistakes
index: 9
---

# Catch arena mistakes

An old pointer may still read the right value after a reset. **Start with a Debug run.**
On Linux, macOS, Windows and the iOS simulator, the SDK already checks collections and
stops a program when it touches freed arena pages. Reproduce the failure there, even
if the program usually runs on a small machine.

| What went wrong? | Start here |
|---|---|
| A list, pointer or object outlived its scope | Use the [standard checks](#standard-checks). |
| A pointer or native call may have gone one item too far | Try [Overruns](#past-the-end) or [Underruns](#before-the-start) in separate runs. |
| A helper might keep an object past disposal | [Check the method with NoEscape](../errors/prove-with-contracts.html#check-row-lifetimes-with-noescape). |
| Memory keeps climbing | [Find memory leaks](find-memory-leaks.html) to locate the source. |
| A loop should stay within a budget or allocate nothing | [Test memory usage](test-memory-usage.html) around that operation. |

## Standard checks

To request the standard checks explicitly, set the preset at the start of the program,
before creating arenas or starting workers.

<!-- sample: samples/BuildGuards.cs standard -->
```csharp
Arena.Diagnostics = ArenaDiagnostics.Standard;
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs standard -->
```fsharp no-check reason="the SDK tests build and run the Memory sample"
Arena.Diagnostics <- ArenaDiagnostics.Standard
```

| `ArenaDiagnostics` preset | What it enables |
|---|---|
| `Off` | Turns off optional debug checks and page protection for new arenas. |
| `Standard` | Checks collections, object scopes and overlapping writes. Protects freed pages where supported. |
| `Overruns` | Standard checks plus a protected page after each allocation. |
| `Underruns` | Standard checks plus a protected page before each allocation. |

When a check finds a mistake, the program stops with a message. A debugger can show
the offending line. [Catch.Run](../errors/recover-from-errors.html) cannot recover
from these failures. The presets leave leak tracking, reports and explicit test
assertions alone.

<a id="debug-builds-have-the-first-two-on"></a>

## SDK defaults

The SDK applies the following defaults at the first arena unless the program has already
chosen a setting. Release builds start with both off.

| Debug build for | Debug checks | Page protection |
|---|---|---|
| Linux, macOS, Windows, the iOS simulator | on | `UseAfterFree` |
| Android, .NET, native libraries on supported hosts | on | `None` |
| WebAssembly, DOS, UEFI, C64, X16, microcontrollers | off | `None` |

Android has less address space to reserve. A native library shares its host's fault
handler. Leave page protection off in those cases unless you control the process.
On small targets the collection checks alone can add 2 to 3 KB. Choosing a preset
explicitly requests its checks even on platforms where the SDK leaves them off by
default.

## Choose individual checks

After setting `Arena.Diagnostics`, you can read or override each setting separately.
For example, if a long-running test needs to reuse addresses, choose `Standard`
and then set `Arena.PageProtection = PageProtection.None`. Collection checks
stay on.

| Control | Choices |
|---|---|
| `Arena.DebugChecks` | `true` or `false` |
| `Arena.PageProtection` | `None`, `UseAfterFree`, `Overruns` or `Underruns` |

Arenas keep the page layout and memory fill policy they were created with. Collection
checks follow the current `DebugChecks` setting. On .NET and targets without page
protection, the page mode reads back `None` even after requesting a stronger preset.
Use a supported native target to test those accesses.

For project-wide defaults, set `ZeroDebugChecks` and `ZeroGuardPages` in any
configuration. This example turns off page protection while keeping the project's
usual collection checks.

```xml
<PropertyGroup>
  <ZeroGuardPages>false</ZeroGuardPages>
</PropertyGroup>
```

<a id="turn-on-arena.guardpages"></a>

## Use after free

`DebugChecks` alone fills freed memory with `0xDD` bytes. A stale raw pointer can
still read those bytes. Once the arena reuses that address, the pointer reads
someone else's data.

`PageProtection.UseAfterFree` gives each arena block whole system pages. When
`Restore`, `Reset`, `Destroy` or the end of a scope frees a block, the system
denies access to its pages and keeps the addresses reserved.

```text
 while the scope is open           after the scope ends

 | older data | scope's objects |  | older data | no access, for good |
              ^ Save() starts a new block here
```

The next read or write stops the program at the offending line. This works for
pointers, spans, collections, objects, static fields and copies of a destroyed
arena's handle. Here `best` survives the scope that owned the player.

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

With both checks off, this can print `90` and hide the bug until another allocation
reuses the memory. Keeping freed addresses reserved for the life of the process
can exhaust address space in a long-running test.

- **It finds only mistakes that run.** Test the paths you care about.
- **It is slow and wasteful.** Each block is at least a page (16 KB on Apple hardware), every `Save()`
  and scope starts a new block, and each one costs system calls. `Capacity`, `BlockCount` and `Dump()`
  show different numbers than without it. Leave it off in release builds.
- **Only on systems that protect pages, with a 64-bit address space:** Linux, macOS, Windows,
  Android and iOS. On WebAssembly, DOS, UEFI, microcontrollers and the Commodore 64, and on .NET
  (`ZeroTarget=dotnet`), whose runtime handles page faults itself, setting it does nothing and it
  reads back `PageProtection.None`.
- **Your own memory is left alone.** A `FromBuffer` arena isn't guarded, nor is memory from `new`
  outside object scopes, which is never freed.

In the repository, `ZERO_GUARD_PAGES=1 ./test.sh` builds every sample with it on from the start, and CI
runs the x64 Linux tests that way. `ZERO_GUARDS=1 ./test.sh` builds them as the SDK's Debug builds are:
both checks on from the first arena, unless a sample sets them first.

<a id="turn-on-arena.guardoverruns"></a>

## Past the end

Spans and collections check their indexes, but a raw pointer doesn't, and neither does C code given
one. A loop that runs one step too far writes into whatever comes next in the arena, usually the next
allocation, and the damage shows somewhere else, later. `ArenaDiagnostics.Overruns` puts a page without
access right after every allocation:

```text
 one allocation, with Overruns:

 | bookkeeping | unused |   the allocation's bytes   | no access |
                                                     ^ page boundary
```

The first byte past the end is on that page, so writing or reading it stops the program there:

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

It includes `UseAfterFree`, so freed memory loses all access too. Some things to know:

- **Every allocation gets pages of its own,** objects made in an object scope included: at least two
  pages and several system calls each. It is for testing, far slower than `UseAfterFree`. On Linux each
  live allocation uses two mappings and can exhaust the process limit.
- **An allocation ends exactly at the guard page** when its size is a multiple of its alignment.
  `Alloc<T>`, `AllocArray<T>` and `AllocSpan<T>` use `T`'s own alignment instead of 16 while it's on, so
  that holds for them: a 10-byte buffer ends at the guard page. `Alloc(size, align)` with a size that
  isn't a multiple of `align` leaves up to `align - 1` bytes unguarded after it.
- **Only past the end.** Writing before the start of an allocation goes unnoticed.
- **Nothing grows in place.** `TryExtend` always says no, so collections copy when they grow, and an
  arena's `Used`, `Capacity` and `BlockCount` differ from a normal run.

`ZERO_GUARD_OVERRUNS=1 ./test.sh` builds every sample with it on, and CI runs the arm64 Linux tests that
way.

<a id="turn-on-arena.guardunderruns"></a>

## Before the start

A negative index can overwrite a block header before a collection notices anything.
Set `Arena.Diagnostics = ArenaDiagnostics.Underruns` before creating the arena. The first byte of every
allocation follows an inaccessible page, even when the requested alignment is larger
than a page. Reading or writing the preceding byte stops the program at that access.

```text
 | header and padding | no access | allocation | unused |
                                  ^ first byte
```

This also enables `UseAfterFree`, with the same platform limits. Run underrun and
overrun tests separately. Each new arena gets the selected mode.
Existing arenas keep the mode they were created with.

## Turn on `Arena.DebugChecks`

Set `Arena.DebugChecks = true` before creating arenas to enable these checks.

- **Freed memory is poisoned.** Arenas created with the setting on fill memory with
  `0xDD` when they obtain a block and when they free memory with `Restore`, `Reset`
  or `Destroy`. A value of `0xDDDDDDDD` can indicate a stale pointer or memory
  allocated with `zero: false` and never written.
- **Collections check themselves.** `ArenaList`, `Dict`, `StrBuilder`, `StrDict`, and `RefList` and
  `RefDict` through the collections under them, check on every use that their memory is still
  allocated, and stop the program if it isn't. `ArenaList`, `Dict` and `StrBuilder` check their whole
  buffer; `StrDict` checks only that its table's start is still allocated.
- **Statics and queued work are checked before memory is freed.** For an arena an object scope has
  used, `Reset`, `Restore` and `Destroy` first stop the program if a static field points into what
  they free (a lambda cached the first time it ran inside the scope, say, or a cache a static filled
  there without `ObjectAllocator.Lasting()`), or if async work made in
  it is still queued: an async method waiting to resume, a `Task.Delay` still pending. See
  [What must not outlive the scope](run-dotnet-code-in-an-arena.html#what-must-not-outlive-the-scope).
- **Two threads at once are caught.** Arenas, `ArenaList` and `Dict` aren't thread-safe: two threads
  adding at once lose items or hand out the same memory twice, silently. With `DebugChecks` on, an
  arena, `ArenaList` or `Dict` that two threads change at the same moment stops the program, on targets
  with threads (Linux, macOS, Windows, Android, iOS). It sees only operations that overlap, which a
  loop sharing one between the threads of a `Parallel.For` does almost at once; handing one from a
  thread to another, one after the other, is fine. `StrBuilder` and the other collections aren't
  checked.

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

Give each thread its own arena and list instead (a `Parallel.For` iteration can use `Arena.Scratch`,
which is per thread), and gather the results after the loop.

The build sees most of these before the program runs. Warning ZERO028 reports, in C# and F#, an
arena, `ArenaList` or `Dict` that a `Parallel.For`, `ForEach`, `Invoke` or parallel query
(`Where`, `Select`) body adds
to, grows, removes from or allocates in, when every thread reaches the same one (through the state,
a captured variable or a static field), outside a `lock`; and one that a lambda given to `Task.RunOnThread`
captures, which the method uses again before it waits for that thread:

```text
Program.cs(25,9): warning ZERO028: Program.UsedBeforeWait uses list after giving
  it to a thread (Task.RunOnThread), before waiting for that thread. ...
Program.cs(79,9): warning ZERO028: Program.AddsThroughStrDict the body given to
  Parallel.For changes state (StrDict`1::Set -> StrDict`1::Grow ->
  Arena::AllocArray), on every thread at once. ...
```

It follows the body into what it calls, `lib/`'s code included (above, a `StrDict` growing into its
arena), but not through a delegate or an interface. Static fields count in the body's own code,
not in code it calls; a `[ThreadStatic]` one is each thread's own and isn't reported. A
`Monitor.TryEnter` doesn't count as a lock, since the check doesn't see which branch has it, and
neither does `SemaphoreSlim`, which in zero mode is for one thread's fibers. A use after
`Task.RunOnThread` under a `lock` isn't reported when the thread's lambda takes a lock too: the check
takes it to be the same one, and doesn't follow which lock it is. Reading from every thread, and each thread writing its own
item in place (`list.Set(i, x)`, a span's `[i]`), is fine and isn't reported. Not on .NET.
`<ZeroThreadCaptureCheck>false</ZeroThreadCaptureCheck>` turns the check off,
`<NoWarn>$(NoWarn);ZERO028</NoWarn>` only the warning.

Here a list is used after its arena was reset:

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

The checks cost time: a fill on every free and a check on every collection operation. Leave them off
in release builds.

## Name your arenas

`Arena.Create(size, name)` gives an arena a name, and the messages from `Restore`, from running out of
memory and from the freed-buffer checks start with that name. (Two don't: a collection whose own header
was freed, and a list index out of range.)
In a program with several arenas, that tells you which one to look at. The arena keeps a reference to
the name, so pass a string that outlives it, such as a literal.

Here the checks catch the `Restore` hazard: an older collection grows inside a scope, its new memory
is freed when the scope ends, and the collection still points at it. The list is the arena's newest
allocation, so it grows in place, past the scope's mark:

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

Without `DebugChecks`, nothing reports this. The list keeps reading memory that later allocations
overwrite. The fix is to add only to collections created after the mark, or to do the temporary work
in [`Arena.Scratch`](use-scratch-memory.html), whose memory is separate from your arenas, and copy
the result out.

## What the library stops the program for

The failing examples on this page come from
[`samples/Guards.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Guards.cs), which
makes one mistake per run: well over a hundred of them, from a list used after its arena was reset
to a scratch scope used from a nested call, a stale pool handle, a span index out of range or an
overrun under `Overruns`. The repository's `test.sh` checks each one's message against
[`tests/expected/Guards.fail`](https://github.com/OnurGumus/zero-csharp/blob/master/tests/expected/Guards.fail),
one line per case, so that file is the list of what is caught and what it says. Run one with the
case as its argument: `bin/Debug/zero03/Guards <case>` in a zero project, or `./run.sh Guards <case>`
in the repository. A named arena's name goes to standard output, the message to standard error (both
to standard output on DOS), and the program aborts with a non-zero exit code.

## Use `OpenScope` instead of `Save` and `Restore`

Marks must be restored newest first. Restoring an older mark ends every mark saved after it, and
restoring such an ended mark stops the program:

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

That check can miss an ended mark once enough has been allocated again to cover its position.
`OpenScope()` rules the mistake out: it is `Save()` and `Restore()` as a `using` block, and leaving the
block by any path, early returns included, restores the mark. The `grew-in-place` excerpt above shows
the pattern. `OpenScope` is `unsafe` because everything allocated inside the block dangles after it.

<a id="throw-instead-of-checking-for-null"></a>
<a id="stop-at-a-budget"></a>
<a id="see-where-the-memory-goes"></a>
<a id="check-for-leaks"></a>
<a id="find-leaks"></a>
<a id="objects-that-pile-up-on-the-heap"></a>
<a id="an-arena-that-keeps-growing"></a>

## Memory growth and limits

[Find memory leaks](find-memory-leaks.html) explains exit reports, allocation sites
and live growth warnings. [Test memory usage](test-memory-usage.html) covers assertions,
allocation failures and budgets.

## Other checks

Three more find mistakes that aren't about arena memory:

- **A fiber that keeps the others waiting.** `Fiber.WatchdogMilliseconds` stops a program whose
  fiber, or async method between two awaits, keeps its thread longer than that without yielding. See
  [Find a fiber that keeps the others waiting](../concurrency/use-fibers.html#find-a-fiber-that-keeps-the-others-waiting).
  `ZERO_FIBER_WATCHDOG=1 ./test.sh` runs every sample with it at 200 ms.
- **A stack about to run out.** On the Commodore 64, DOS and the microcontrollers, running off a stack
  corrupts memory without a word. In the repository, `ZERO_STACK_CHECK=1 ./test.sh --c64` (or `--dos`,
  `--pico2`, `--r4`) fills the stacks with a pattern and stops a program that left less than an
  eighth of one; `ZERO_STACK_CHECK=2` also says how much each run used. See
  [Fit in 50 KB](../retro/fit-in-50-kb.html).
- **Statics filled on first use.** A cache filled the first time it is used, inside an object scope,
  would point into memory the scope frees. In your own code the SDK warns at build time, ZERO025,
  for a method that fills a static outside a static constructor and `ObjectAllocator.Lasting()`
  ([Caches filled on first use](run-dotnet-code-in-an-arena.html#caches-filled-on-first-use)), and
  `DebugChecks` catches the mistake when it happens. For `lib/` and zerocore, the repository's CI
  reads their IL with `scripts/static-stores/check.sh` and reports every such store, and instance
  fields an object fills with something new after it was made (a cache, a regrown array) outside
  its home allocator.

<a id="what-the-checks-cant-catch"></a>

## What the checks miss

Debug checks alone can miss stale pointers, strings and reused addresses.
Page protection covers accesses to protected pages in the paths you exercise.
Borrowed buffers and ordinary heap objects stay outside that protection.

For object scopes, [NoEscape](../errors/prove-with-contracts.html#check-row-lifetimes-with-noescape)
can also check paths through helpers without running them.

See [Memory without a GC](../../concepts/memory.html) and the
[`Arena` reference](../../reference/arena.html).
