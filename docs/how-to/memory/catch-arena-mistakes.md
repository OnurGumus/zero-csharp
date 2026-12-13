---
title: Catch arena mistakes
index: 9
---

# Catch arena mistakes

After an arena frees memory, an old pointer into it still reads plausible old data, and an object
kept past its object scope still looks like an object, until something else is put there. This
guide turns on the checks that catch that, names arenas in their messages, and finds the memory a
program leaks.

When `lib/` catches such a mistake, it stops the program with a message. These are bugs, not
conditions to recover from, so they don't throw an exception a
[`Catch.Run`](../errors/recover-from-errors.html) could get back: the program ends where the mistake
is, and a debugger stops there.

For a growing process, start with [leak and allocation checks](#check-for-leaks).
For a stale pointer or an out-of-bounds access, choose a memory check below.
Use [GuardUnderruns](#turn-on-arena.guardunderruns) for writes before a buffer.

| | `Arena.DebugChecks` | `Arena.GuardPages` | `Arena.GuardOverruns` |
|---|---|---|---|
| Catches | collections used after their memory was freed | any use of freed memory | that, and reading or writing past the end of an allocation |
| How a mistake shows | reads `0xDD` bytes, unnoticed | stops the program at that access | stops the program at that access |
| After memory is handed out again | misses it | never handed out again | never handed out again |
| Where | every target | Linux, macOS, Windows, Android, iOS | the same |
| Cost | a fill on every free, a check per collection use | a system call per block and scope, a page per block | system calls and two pages per allocation |

## Debug builds have the first two on

Built with the SDK, a Debug build (`dotnet build`, `dotnet run`) turns `Arena.DebugChecks` and
`Arena.GuardPages` on before the program's first arena. A Release build (`dotnet publish`,
`-c Release`) has neither, and runs at full speed:

| Debug build for | `DebugChecks` | `GuardPages` |
|---|---|---|
| Linux, macOS, Windows, the iOS simulator | on | on |
| Android, .NET (`ZeroTarget=dotnet`) | on | off |
| A native library (`NativeLib=Shared`) | on | off |
| WebAssembly, DOS, UEFI | off | not there |
| The C64, the X16, the microcontrollers | off | not there |

Guard pages stay off where they would hurt. Freed memory's addresses are never handed out again, and
many Android phones give a process only 512 GB of them, which a busy program can use up. In a native
library, the guard pages' fault handler would replace the host process's own. On the small machines
`DebugChecks` costs 2 to 3 KB of a program that uses collections, and on WebAssembly, DOS and UEFI it
is off too: set it yourself (below) to have it there.

To choose for a project, set `ZeroDebugChecks` and `ZeroGuardPages`, in any configuration:

```xml
<PropertyGroup>
  <ZeroGuardPages>false</ZeroGuardPages>
</PropertyGroup>
```

A program can also set either check itself before its first arena, and keeps what it set. A Debug
program that runs for days and frees memory all the time should turn `GuardPages` off: the system
keeps every freed page's addresses taken, and a program that frees a 1 MB arena a thousand times a
second uses up a Linux process's 128 TB of them in about a day and a half.

## Turn on `Arena.DebugChecks`

Outside Debug builds, set it first thing in `Main`:

```csharp no-sample
Arena.DebugChecks = true;
```

While it is on:

- **Freed memory is poisoned.** Arenas created after this line fill memory with `0xDD` bytes when it
  is freed (`Restore`, `Reset`, `Destroy`) and when a block is first obtained. A stale pointer then
  reads `0xDDDDDDDD` instead of the old value, and so does memory allocated with `zero: false` and never
  written. Arenas created before the line aren't poisoned, which is why it goes first.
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

## Turn on `Arena.GuardPages`

`DebugChecks` makes a stale raw pointer read `0xDD` bytes, and nothing stops the program. And the
moment the freed memory is handed out again, the stale pointer reads someone else's live data, and
even that hint is gone. An object made in an object scope and kept in a variable after it is the
same problem: it reads like any other object until something overwrites it.

`Arena.GuardPages` takes freed memory away instead of filling it. Arenas created after it is set get
their blocks as whole pages straight from the system. When `Restore`, `Reset`, `Destroy` or the end of a
scope frees a block, its pages lose all access and their addresses are never handed out again:

```text
 while the scope is open           after the scope ends

 | older data | scope's objects |  | older data | no access, for good |
              ^ Save() starts a new block here
```

The next read or write through any stale reference stops the program there, whatever held on to it: a
pointer, a span, a collection, an object, a static field, or a copy of a destroyed arena's handle. Here an
object made in an object scope is used after it:

<!-- sample: samples/Guards.cs pages-object-after-scope -->
```csharp
Arena.GuardPages = true;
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
Arena.GuardPages: memory was used after Arena.Restore, or the end of a scope, freed it
```

Without guard pages this prints `90`, the old value, and the bug stays hidden until a later allocation
reuses the memory. Under a debugger the program stops at the line that touched it.

Set it first thing in `Main`, like `DebugChecks`; the two work together. Some things to know:

- **It finds only mistakes that run.** Test the paths you care about.
- **It is slow and wasteful.** Each block is at least a page (16 KB on Apple hardware), every `Save()`
  and scope starts a new block, and each one costs system calls. `Capacity`, `BlockCount` and `Dump()`
  show different numbers than without it. Leave it off in release builds.
- **Only on systems that protect pages, with a 64-bit address space:** Linux, macOS, Windows,
  Android and iOS. On WebAssembly, DOS, UEFI, microcontrollers and the Commodore 64, and on .NET
  (`ZeroTarget=dotnet`), whose runtime handles page faults itself, setting it does nothing and it
  reads back `false`.
- **Your own memory is left alone.** A `FromBuffer` arena isn't guarded, nor is memory from `new`
  outside object scopes, which is never freed.

In the repository, `ZERO_GUARD_PAGES=1 ./test.sh` builds every sample with it on from the start, and CI
runs the x64 Linux tests that way. `ZERO_GUARDS=1 ./test.sh` builds them as the SDK's Debug builds are:
both checks on from the first arena, unless a sample sets them first.

## Turn on `Arena.GuardOverruns`

Spans and collections check their indexes, but a raw pointer doesn't, and neither does C code given
one. A loop that runs one step too far writes into whatever comes next in the arena, usually the next
allocation, and the damage shows somewhere else, later. `Arena.GuardOverruns` puts a page without
access right after every allocation:

```text
 one allocation, with GuardOverruns:

 | bookkeeping | unused |   the allocation's bytes   | no access |
                                                     ^ page boundary
```

The first byte past the end is on that page, so writing or reading it stops the program there:

<!-- sample: samples/Guards.cs pages-overrun-pointer -->
```csharp
Arena.GuardOverruns = true;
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
Arena.GuardOverruns: memory just past the end of an allocation was used (an overrun)
```

It includes `GuardPages`, so freed memory loses all access too. Some things to know:

- **Every allocation gets pages of its own,** objects made in an object scope included: at least two
  pages and several system calls each. It is for testing, far slower than `GuardPages`. On Linux each
  allocation still in use takes two of the 65,530 mappings a process may have.
- **An allocation ends exactly at the guard page** when its size is a multiple of its alignment.
  `Alloc<T>`, `AllocArray<T>` and `AllocSpan<T>` use `T`'s own alignment instead of 16 while it's on, so
  that holds for them: a 10-byte buffer ends at the guard page. `Alloc(size, align)` with a size that
  isn't a multiple of `align` leaves up to `align - 1` bytes unguarded after it.
- **Only past the end.** Writing before the start of an allocation goes unnoticed.
- **Nothing grows in place.** `TryExtend` always says no, so collections copy when they grow, and an
  arena's `Used`, `Capacity` and `BlockCount` differ from a normal run.

`ZERO_GUARD_OVERRUNS=1 ./test.sh` builds every sample with it on, and CI runs the arm64 Linux tests that
way.

## Turn on `Arena.GuardUnderruns`

A negative index can overwrite a block header before a collection notices anything.
Set `Arena.GuardUnderruns = true` before creating the arena. The first byte of every
allocation follows an inaccessible page, even when the requested alignment is larger
than a page. Reading or writing the preceding byte stops the program at that access.

```text
 | header and padding | no access | allocation | unused |
                                  ^ first byte
```

This also enables `GuardPages`, with the same platform limits. Run underrun and
overrun tests separately. The last direction enabled applies to new arenas.
Existing arenas keep the mode they were created with.

## Check for leaks

When enabled, the [leak report](#find-leaks) runs at program exit in native builds. Use these
checks to test a particular operation or to check arena lifetimes on .NET.

**Find a missing `Destroy`.** Turn on `Arena.LeakChecks` before creating the arenas
under test. After the work finishes and the workers have joined, call
`Arena.AssertNoLeaks()`. It lists every tracked arena still alive, including its
name, the calling member and line number, used bytes and capacity, then stops if it found any.
A reset keeps an arena alive. Turning tracking off only stops new registrations.

Tracking covers `Arena.Create` and, on .NET, `FromBuffer(byte[])` because it pins
the array. Thread-owned scratch caches and borrowed pointers and spans are excluded.
On .NET, call `Destroy` on borrowed buffer arenas too, before the buffer expires,
to release any name or reference handles.

**Find an accidental heap allocation.** Warm up the code, then wrap the loop in
`using (Arena.GuardHeapAllocations())`. In zero mode the first object that would
go to the heap stops the program. This includes overflow from a formatting buffer.
An object scope can still send objects to an arena. Each native thread and fiber
has its own guard. On .NET, the check runs at disposal and counts all managed
allocations on the current thread, including objects made inside object scopes.

**Check a repeated operation.** Wrap the warmed-up loop in
`using (frame.AssertNoGrowth())`. Keep `frame` alive until the block closes.
The check reports an increase in used bytes, capacity, outstanding .NET handles,
or cumulative heap allocations. Arena allocations restored before the check can
pass. Heap allocations count even if their memory has since been freed. The heap
counter is process-wide in zero mode, so run the test with unrelated workers idle.
On .NET it measures only the current thread. Neither guard counts direct native
allocations made outside the arena and object allocators.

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

The excerpts on this page come from
[`samples/Guards.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Guards.cs), which
makes one mistake per run: well over a hundred of them, from a list used after its arena was reset
to a scratch scope used from a nested call, a stale pool handle, a span index out of range or an
overrun under `GuardOverruns`. The repository's `test.sh` checks each one's message against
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

## Find leaks

An arena frees everything at once, so a forgotten `free` can't leak one object. What can leak is the
arena itself: a function that creates one and returns without `Destroy` loses all of its blocks, and
in a loop or a server's request handler it loses them again on every call. An object scope never
disposed, or a `NativeMemory` block never freed, piles up the same way. Nothing goes wrong at once:
memory grows until the program ends or runs out.

A Debug build lists such things on standard error when `Main` returns. It lists what was made more than
once at the same place and is still alive, with where it was made:

```text
leak: 3 arenas never destroyed ("request"), made at:
   at Server_Program__HandleRequest +0x24
   at Server_Program__Main +0xa4
leak: 4 NativeMemory blocks never freed (160 bytes), allocated at:
   at Server_Program__Parse +0x20
   at Server_Program__Main +0xd4
```

The program itself prints offsets (`at +0x24 +0xa4`), as a crash trace does. `dotnet run` names
them: once the program has ended, it prints each trace again with method names, in the report's
order. `./run.sh` in the repository names them in place, and `zero-bitcode name-trace` with the
program's `.map` does it for a report saved elsewhere.

Things the program keeps on purpose don't show: one arena made in `Main`, a buffer a static holds.
The system takes all of a program's memory back when it ends, so only places that made more than one
are listed. The same rule means one arena lost by a function that runs once isn't listed either. The
places are where the library was called from: a loop, or a helper called from several places,
counts as one place. Two functions the linker folds into one, because their code is the same, count
as one too, and a loop the compiler unrolled, calling `Arena.Create` itself, as several. Arenas `lib/`
makes for itself, such as each thread's scratch arena, aren't listed, nor the scopes F#'s `arena { }`
opens and closes.

Each arena, scope and block it lists costs a walk up the stack when it is made. On arm64 (macOS, Linux,
Android, the iOS simulator, Windows) that is a few loads, about 20 ns. On x64, where C# code keeps
no frame pointer, it is a lookup in the unwind tables, a microsecond or more: a Debug program that
makes millions of blocks a second there would run noticeably slower, so there it is off unless asked
for.

The report doesn't change the exit code, and `Environment.Exit` skips it, as a program that calls it
means to leave what it holds. It is on in Debug builds of programs for arm64 Linux, macOS, the iOS
simulator and Android. On x64 Linux and on Windows (x64 and arm64) it is there when asked for. A
native library, `ZeroTarget=dotnet`, UEFI and the small machines don't have it: those last have no
stack walk to say where things were made. Set `ZeroLeakReport` to choose:

```xml
<PropertyGroup>
  <!-- true on x64 Linux or Windows; false to turn it off in Debug -->
  <ZeroLeakReport>true</ZeroLeakReport>
</PropertyGroup>
```

In the repository, `ZERO_LEAK_REPORT=1 ./build.sh` turns it on for every sample.

### Objects that pile up on the heap

Objects made with `new` outside an arena are a different question: they live until the program
ends, so none of them is a leak, but a loop that keeps making them grows the heap. That is where an
[object scope](run-dotnet-code-in-an-arena.html) belongs, and the **allocation report** finds those
places. Start without scopes, then measure which call sites keep allocating. Opt in when building:

```bash
dotnet run -c Release -p:ZeroAllocationReport=true
```

For the repository's samples, use `ZERO_ALLOCATION_REPORT=1 ./build.sh <Sample>`,
then `./run.sh <Sample>`. For bflat directly, pass
`--feature Zero.Diagnostics.AllocationReport=true` and keep unwind tables.

On normal return from `Main` or `Environment.Exit`, stderr reports the total
and up to 20 sites, largest first:

```text
never freed: 64000 bytes in 1000 allocations
  64000 bytes in 1000 allocations
at +0x1234 +0x5678
```

The offsets are return addresses, innermost first, as in crash traces.
`run.sh` names them using the build's link map; the SDK's `dotnet run`
names saved traces after the program exits. Caller frames help distinguish
one allocator used by several loops. Put a scope around a lifetime only
after checking that no result needs to survive it; the report cannot prove
where a scope is safe.

Counts are outstanding managed heap allocations, not reachable objects:
they include intentional long-lived objects and `ObjectAllocator.Lasting()`,
but exclude arena allocations and collection arrays explicitly freed when
replaced. Native allocations and objects precomputed by the compiler are
not counted. Bytes are requested object sizes, without allocator or profiler
overhead.

The switch is off by default, leaving no profiling code or storage in the
program. When enabled, each allocation walks the stack, which slows the
program down, and adds a small native header. A site is the first 16
frames in the program, zerocore's own way to the memory (`String.Concat`,
a list growing) included, so two loops that concatenate strings stay two
sites; a bounded table holds up to 1,024 sites. Further sites share an `other sites` bucket, still included
in the totals. Inlining and tail calls can hide frames. Names are supported
on Linux, macOS, Windows, iOS simulator and Android; a missing unwinder
produces an `unknown call site`. This diagnostic is disabled on the bitcode
targets (WebAssembly, DOS, C64, X16 and microcontrollers), and does not run
on .NET, abnormal termination, or native-library unload.

### An arena that keeps growing

A program whose `Main` never returns, such as a server or a game, never gets that report, and the
leak it most often has is a smaller one: a loop that frees its work with a scope, but allocates a
little outside the scope on every pass. Each pass leaves the arena a little fuller:

```text
pass 1:  [scope.......|kept]             Restore goes back to 0 bytes
pass 2:  [kept|scope.......|kept]        16 bytes
pass 3:  [kept|kept|scope.......|kept]   32 bytes, and so on for ever
```

While the program runs, the same Debug builds watch the level each listed arena goes back to when a
scope ends (`Restore`, which `OpenScope` and object scopes use). When that level keeps rising, they
say so on standard error: the bytes in use it went back to, at first and now, and where the
scope ended:

```text
growth: arena "frame" rose from 0 to 8192 bytes over 1024 Restores, restored at:
   at Game_Program__Update +0x110
   at Game_Program__Main +0x114
```

It speaks after 1024 Restores, then again after 2048, 4096 and so on, so a long run prints a few
lines, not one per frame. Restores are counted in rounds of 64, and it is the lowest level of each
round that must rise, round after round: with nested scopes in the loop, each pass goes back to an
inner level and then to the outer one, so the level falls on every pass even when it leaks. An
arena that always goes back to the same level never gets a line, however big it is, and neither does
one that is `Reset` at least once every 64 Restores (a `Reset` counts as a Restore to 0).

It can't tell a leak from results kept on purpose. A loop that reads a big file line by line, with
a scope for each line's work and each line's result added to a list in the same arena, rises the
same way, and after 1024 lines gets a line too. Keep such results in an arena of their own, and do
each line's work in a scratch scope: the results arena then grows without Restores, which the
watch doesn't count, and the scratch arena goes back to the same level every time. (It is the same
advice `Restore` gives for a collection that grows between `Save` and `Restore`.) The line is only
a warning: nothing else changes.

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

## What the checks can't catch

- **Memory handed out again,** under `DebugChecks`. Once freed memory has been allocated anew, a stale
  pointer into it looks valid. `GuardPages` never hands it out again.
- **Raw pointers and strings,** under `DebugChecks`. Only collections check themselves. A stale pointer
  or string reads `0xDD` bytes, which makes the bug visible, but nothing stops the program.
  `GuardPages` stops it.
- **Paths that don't run,** under both. Neither check looks at code, only at what it does when it runs.
- **Small targets,** for `GuardPages`. Run your tests on Linux, macOS or Windows with it on: a mistake
  that shows there is the same mistake on the C64.

See also: [Memory without a GC](../../concepts/memory.html), [Safety rules](../../concepts/safety-rules.html),
and the [`Arena` reference](../../reference/arena.html).
