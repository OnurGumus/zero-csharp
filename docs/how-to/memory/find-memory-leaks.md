---
title: Find memory leaks
index: 11
---

# Find memory leaks

A process can grow even when it destroys every arena. Choose a report by what
you expect to be freed.

| Symptom | What to run |
|---|---|
| Requests leave whole arenas, object scopes or native buffers behind | [Read the exit report](#read-the-exit-report) with `dotnet run -p:ZeroLeakReport=true`. |
| Even one forgotten arena should fail a test | [Check for a missing Destroy](#find-a-missing-destroy), including on .NET. |
| Ordinary objects accumulate on the heap | [Rank allocation sites](#objects-that-pile-up-on-the-heap) with `dotnet run -p:ZeroAllocationReport=true`. |
| A server or game rarely exits | [Watch the level after each restore](#an-arena-that-keeps-growing) with `ZeroLeakReport`. |

The two reports are independent of [arena diagnostics](catch-arena-mistakes.html).
They print clues. An explicit [memory assertion](test-memory-usage.html) can fail
a test as soon as a repeated operation grows.

## Find a missing `Destroy`

Turn on `Arena.LeakChecks` before creating the arenas
under test. After the work finishes and the workers have joined, call
`Arena.AssertNoLeaks()`. It lists every tracked arena still alive, including its
name, the calling member and line number, used bytes and capacity, then stops if it found any.
A reset keeps an arena alive. Turning tracking off only stops new registrations.

Tracking covers `Arena.Create` and, on .NET, `FromBuffer(byte[])` because it pins
the array. Thread-owned scratch caches and borrowed pointers and spans are excluded.
On .NET, call `Destroy` on borrowed buffer arenas too, before the buffer expires,
to release any name or reference handles.

This test deliberately leaves one arena alive. Run `./run.sh Guards arena-leak`
after building the Guards sample.

<!-- sample: samples/Guards.cs forgotten -->
```csharp
Arena.LeakChecks = true;
Arena forgotten = Arena.Create(256, "forgotten");
forgotten.Alloc<int>();
Arena.AssertNoLeaks();
```

The checkpoint prints the arena's name and creation site and stops the program.
The exit report below would omit a single allocation from this site.

## Read the exit report

An arena frees everything at once, so a forgotten `free` can't leak one object. What can leak is the
arena itself: a function that creates one and returns without `Destroy` loses all of its blocks, and
in a loop or a server's request handler it loses them again on every call. An object scope never
disposed, or a `NativeMemory` block never freed, piles up the same way. Nothing goes wrong at once:
memory grows until the program ends or runs out.

With `ZeroLeakReport` enabled, a normal return from `Main` prints the outstanding
allocations to standard error. A site appears when it has more than one live
allocation. A typical report looks like this.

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

## Objects that pile up on the heap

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

## An arena that keeps growing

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
