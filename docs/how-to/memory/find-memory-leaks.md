---
title: Find memory leaks
index: 11
---

# Find memory leaks

An [arena](../../concepts/glossary.html#arena) frees everything in it at once, so a forgotten
`free` can't leak one object. What can leak is the arena itself. A function that creates an
arena and returns without calling `Destroy` loses all of the arena's memory. In a loop, or in
a server's request handler, it loses that much again on every call:

```text
 request 1:  [arena "request": 4 KB]                      never destroyed
 request 2:  [arena "request": 4 KB] [4 KB]               never destroyed
 request 3:  [arena "request": 4 KB] [4 KB] [4 KB]        ... and so on
```

An [object scope](../../concepts/glossary.html#object-scope) that is never disposed, or a
`NativeMemory` block that is never freed, piles up the same way. Nothing goes wrong at once:
memory grows until the program ends or runs out. Two more kinds of growth look the same from
outside: objects made with `new` on the heap, which a zero program never frees, and an arena
that ends each pass a little fuller. [Memory without a GC](../../concepts/memory.html) explains
why.

**Try three identical requests and let the server exit normally.** If the
report names three leftover request arenas, look for the missing `Destroy`.
If the same arena stays open by design, compare how full it is after each
request. A steady arena and a rising heap count point you to ordinary
allocations outside the scope. The tools below separate those cases.

| What grows | What to run |
|---|---|
| Arenas, object scopes or `NativeMemory` blocks made over and over and never freed | [The exit report](#read-the-exit-report): `dotnet run -p:ZeroLeakReport=true` |
| One forgotten arena should fail a test | [`Arena.AssertNoLeaks()`](#find-a-missing-destroy), also on .NET |
| Ordinary objects on the heap | [The allocation report](#objects-that-pile-up-on-the-heap): `dotnet run -p:ZeroAllocationReport=true` |
| One arena, in a server or a game that never exits | [The growth warning](#an-arena-that-keeps-growing), on with `ZeroLeakReport` |

The reports print clues; they don't fail anything. To fail a test as soon as a repeated
operation grows, use the checks in [Test memory usage](test-memory-usage.html). None of the
tools here depends on the [arena checks](catch-arena-mistakes.html).

## Read the exit report

Build and run with the leak report on:

```bash
dotnet run -p:ZeroLeakReport=true
```

When `Main` returns, the program lists on standard error what was made and never freed. A
report from a server looks like this:

```text
leak: 3 arenas never destroyed ("request"), made at:
   at Server_Program__HandleRequest +0x24
   at Server_Program__Main +0xa4
leak: 4 NativeMemory blocks never freed (160 bytes), allocated at:
   at Server_Program__Parse +0x20
   at Server_Program__Main +0xd4
```

Read each entry from the top. The first line says what leaked, how many, and the arena's name.
The lines under it are the calls that made it, innermost first: here `HandleRequest` created
three arenas called `"request"` and never destroyed them. Call `Destroy` on each before the
handler returns, on every path out of it.

The program itself prints offsets (`at +0x24 +0xa4`), as a crash trace does. `dotnet run` adds
the method names: once the program has ended, it prints each trace again with names, in the
report's order. For a report you saved from another run, give the file to the `ZeroNameTrace`
target of the same build:

```bash
dotnet build -t:ZeroNameTrace -p:ZeroTrace=report.txt
```

### What the report leaves out

The report lists only places that made more than one of a thing that is still alive. The
system takes back all of a program's memory when it ends, so one of anything is no loss.

- **Things kept on purpose don't show,** such as one arena made in `Main` or a buffer a static
  field holds.
- **One arena lost by a function that runs once doesn't show** either, for the same reason.
  [`Arena.AssertNoLeaks()`](#find-a-missing-destroy) finds that one.
- **A place is where the library was called from.** A loop, or a helper called from several
  places, counts as one place.
- **Arenas the library makes for itself aren't listed,** such as each thread's
  [scratch memory](../../concepts/glossary.html#scratch-memory), nor the scopes that F#'s
  `arena { }` opens and closes.
- **`Environment.Exit` skips the report,** as a program that calls it means to leave what it
  holds. The report never changes the exit code.

### Where it is on

| Build | Leak report |
|---|---|
| Debug, for arm64 Linux, macOS, the iOS simulator or Android | on |
| x64 Linux, Windows (x64 and arm64) | off unless you ask for it |
| Release, any target | off unless you ask for it |
| a native library, `ZeroTarget=dotnet`, UEFI, WebAssembly, DOS, the C64, the X16, microcontrollers | not available |

Set `ZeroLeakReport` in the project file to choose:

```xml
<PropertyGroup>
  <!-- true on x64 Linux or Windows; false to turn it off in Debug -->
  <ZeroLeakReport>true</ZeroLeakReport>
</PropertyGroup>
```

UEFI and the small machines can't walk the stack to say where things were made. On x64 the report
costs more than on arm64, which is why it is off there; see
[What the reports cost](#what-the-reports-cost).

## Find a missing `Destroy`

The exit report ignores a single lost arena. A test can be stricter: turn on
`Arena.LeakChecks` before it creates any arena, and call `Arena.AssertNoLeaks()` when the work
is done. If any arena created since is still alive, the program prints each one and stops.

This test leaves one arena alive on purpose:

<!-- sample: samples/Guards.cs forgotten -->
```csharp
Arena.LeakChecks = true;
Arena forgotten = Arena.Create(256, "forgotten");
forgotten.Alloc<int>();
Arena.AssertNoLeaks();
```

```text
Arena "forgotten" created in ArenaLeak:<line>, used 4 of <capacity>
Arena.LeakChecks: an arena was left without Destroy
```

Each line before the message is one arena: its name, the method and line that created it, and
how many bytes it uses of its capacity. Here `ArenaLeak` is the test method, and the arena uses
the 4 bytes of its `int`.

- **Call it at a quiet moment.** Turn `LeakChecks` on before starting worker threads, and call
  `AssertNoLeaks` after they have finished.
- **`Reset` doesn't count as freeing.** A reset arena is still alive; only `Destroy` removes it.
- **Turning `LeakChecks` off** only stops new arenas from being tracked. `Destroy` still
  removes the ones already tracked.
- **What is tracked:** arenas from `Arena.Create`, and on .NET also `FromBuffer(byte[])`,
  because it pins the array. Each thread's scratch memory and arenas over memory you lend
  (a pointer or a span) aren't tracked.
- **On .NET, destroy borrowed-buffer arenas too,** before the buffer goes away, so they release
  the handles they hold for their name and references.

## Objects that pile up on the heap

Objects made with `new` outside an arena are a different question. They live until the
program ends, so none of them is a leak on its own, but a loop that keeps making them grows the
heap. That loop is where an [object scope](run-dotnet-code-in-an-arena.html) belongs, and the
**allocation report** finds such places. Write the program without scopes first, then measure
which places keep allocating:

```bash
dotnet run -c Release -p:ZeroAllocationReport=true
```

When the program ends, through `Main` returning or `Environment.Exit`, standard error shows the
total and up to 20 places, the biggest first:

```text
never freed: 64000 bytes in 1000 allocations
  64000 bytes in 1000 allocations
at +0x1234 +0x5678
```

The first line is the total. Each place then has a line with its bytes and count, and a line
with the calls that led to it, innermost first. `dotnet run` names these calls once the program
has ended, as for the leak report, and `ZeroNameTrace` names a saved report. The outer calls
tell apart two loops that use the same helper.

Before you put a scope around a place, check that nothing made there must outlive it. The
report can't tell you where a scope is safe.

What the numbers count:

- **Objects still on the heap at the end,** whether or not anything still points at them. That
  includes objects kept on purpose, and those made under `ObjectAllocator.Lasting()`.
- **Not** arena memory, collection arrays the library freed when it replaced them, memory from
  `NativeMemory`, or objects the compiler built ahead of time.
- **Bytes are the sizes asked for,** without what the allocator or the report adds.

When the list is longer than 20 places, a line says so, and the total still covers them all.
More lines can appear:

| Line | Meaning |
|---|---|
| `(other sites)` | places past the first 1,024, counted together |
| `(unknown call site)` | the program couldn't walk the stack there |
| `(site table unavailable)` | allocations the report couldn't get memory to record a place for |

The allocation report works on Linux, macOS, Windows, the iOS simulator and Android. It doesn't
run on WebAssembly, DOS, the C64, the X16 or microcontrollers, nor on .NET, and it prints
nothing when the program crashes or when a native library is unloaded.

Once a place is fixed, keep it fixed. If the method now works on fixed memory, mark it
`[NoAlloc]` and the build warns when a later change makes it allocate again
([Check that a method never allocates or waits](check-a-method-never-allocates.html)).
Otherwise put a run-time check around it ([Test memory usage](test-memory-usage.html)).

## An arena that keeps growing

A program whose `Main` never returns, such as a server or a game, never gets an exit report.
The leak it most often has is also a smaller one: a loop that frees its work with a scope, but
allocates a little outside the scope on every pass. Each pass leaves the arena a little fuller:

```text
pass 1:  [scope.......|kept]             Restore goes back to 0 bytes
pass 2:  [kept|scope.......|kept]        16 bytes
pass 3:  [kept|kept|scope.......|kept]   32 bytes, and so on for ever
```

The builds that have the leak report also watch for this while the program runs. Each time a
[scope](../../concepts/glossary.html#scope) ends, the arena goes back to some level of bytes in
use. When that level keeps rising, a line on standard error says so: the level at first and
now, and where the scope ended:

```text
growth: arena "frame" rose from 0 to 8192 bytes over 1024 Restores, restored at:
   at Game_Program__Update +0x110
   at Game_Program__Main +0x114
```

`Restore` is what ends a scope: `OpenScope` and object scopes both use it. Here the scope in
`Update` went back to 0 bytes at first, and to 8192 after 1024 passes. Look in `Update` for
what is allocated in the arena outside the scope.

The warning comes after 1024 Restores, then after 2048, 4096 and so on, so a long run prints a
few lines, not one per frame. It changes nothing else.

- **An arena that always goes back to the same level is never reported,** however big it is.
- **Neither is one that is `Reset`** at least once every 64 Restores.
- **It can't tell a leak from results kept on purpose.** A loop that reads a big file line by
  line, does each line's work in a scope, and adds each line's result to a list in the same
  arena rises the same way and gets a warning after 1024 lines. Keep such results in an arena
  of their own, and do each line's work in [scratch memory](use-scratch-memory.html). The
  results arena then grows without Restores, which the watch doesn't count, and the scratch
  arena goes back to the same level every time. (`Restore` gives the same advice for a
  collection that grows between `Save` and `Restore`.)

## What the reports cost

| | Leak report and growth warning | Allocation report |
|---|---|---|
| Turned on by | `ZeroLeakReport` (on in Debug on arm64) | `ZeroAllocationReport` (off by default) |
| Cost when off | nothing | nothing: no code or storage in the program |
| Cost when on | a stack walk for each arena, scope and block it tracks: about 20 ns on arm64, a microsecond or more on x64 | a stack walk on every allocation, which slows the program down, and a small header on each |
| Where | Debug on arm64 Linux, macOS, the iOS simulator, Android; on request on x64 Linux and Windows | Linux, macOS, Windows, the iOS simulator, Android |

On x64 a Debug program that makes millions of blocks a second would run noticeably slower with
the leak report, so it is off there unless asked for.

## How it works

- **Stack walks.** On arm64 (macOS, Linux, Android, the iOS simulator, Windows) a walk is a few
  loads, because the code keeps frame pointers. On x64, where C# code keeps none, it is a
  lookup in the unwind tables.
- **Places.** A place is identified by its return addresses. Two functions the linker folds
  into one, because their code is the same, count as one place. A loop the compiler unrolled,
  calling `Arena.Create` itself, counts as several. Inlining and tail calls can hide frames.
- **The allocation report's places** are the first 16 frames in the program, including the
  library's own way to the memory (`String.Concat`, a list growing). That is why two loops
  that concatenate strings stay two places. A fixed table holds up to 1,024 places.
- **The growth watch** counts Restores in rounds of 64 and compares the lowest level of each
  round, round after round. With nested scopes in the loop, each pass goes back to an inner
  level and then to the outer one, so the level falls on every pass even when it leaks; the
  lowest level of a round still rises. A `Reset` counts as a Restore to 0, which is why an
  arena reset every 64 Restores is never reported.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The `AssertNoLeaks` example is the `arena-leak` case of `samples/Guards.cs`: build the Guards
  sample, then `./run.sh Guards arena-leak`.
- `./run.sh` names the offsets of both reports in place, with the maps `build.sh` keeps.
  `zero-bitcode name-trace` with the program's `.map` names a report saved elsewhere.
- `ZERO_LEAK_REPORT=1 ./build.sh` turns the leak report on for every sample.
- `ZERO_ALLOCATION_REPORT=1 ./build.sh <Sample>`, then `./run.sh <Sample>`, gives a sample's
  allocation report.
- With bflat directly, pass `--feature Zero.Diagnostics.AllocationReport=true` and keep unwind
  tables.
