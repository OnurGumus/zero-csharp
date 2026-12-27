---
title: Choose which arena checks run
index: 4
---

# Choose which arena checks run

The library can check that your program doesn't use an
[arena](../../reference/glossary.html#arena)'s memory after it was freed, or write outside an
allocation. [Catch arena mistakes](catch-arena-mistakes.html) shows the mistakes and the messages.
This page is about the settings: how to turn the checks on in a build that has them off, how to turn
them off, and what they cost.

There are two checks, and each one has its own setting:

| Setting | What it does |
|---|---|
| `Arena.DebugChecks` | The library tests, on every use of an arena collection, that the collection's memory is still allocated and that no other thread is using it. It also fills freed memory with the byte `0xDD`. |
| `Arena.PageProtection` | The operating system blocks access to freed memory, so any read or write there stops the program. In two stricter modes it also blocks the memory next to each allocation. |

## Turn both on

A Debug build (`dotnet run`) on Linux, macOS or Windows has both on already. To have them in a
Release build too, add one line at the start of the program:

<!-- sample: samples/BuildGuards.cs standard -->
```csharp
Arena.Diagnostics = ArenaDiagnostics.Standard;
```

<div class="fs-alt"></div>

<!-- sample: samples/Memory.fs standard -->
```fsharp no-check reason="the SDK tests build and run the Memory sample"
Arena.Diagnostics <- ArenaDiagnostics.Standard
```

Put it before the program creates its first arena or starts a thread. An arena decides how to lay
out its memory when it is created, so an arena that already exists doesn't get page protection
later.

<a id="standard-checks"></a>

## Pick a preset

`Standard` is one of four presets. Each one sets both checks at once:

| `ArenaDiagnostics` | Debug checks | Page protection | Use it |
|---|---|---|---|
| `Off` | off | `None` | to measure speed or memory use |
| `Standard` | on | `UseAfterFree` | every day; a Debug build on a desktop has the same settings |
| `Overruns` | on | `Overruns` | when a pointer or C code may write [past the end](#past-the-end) of an allocation |
| `Underruns` | on | `Underruns` | when something may write [before the start](#before-the-start) |

`Overruns` and `Underruns` also find everything that `Standard` finds. You can't have both at once:
an allocation can have a blocked page at one end only. Run the program once with each.

<a id="choose-individual-checks"></a>

## Turn one check off

After a preset, you can still change each setting by itself. For example, page protection never
uses a freed address again, so a test that runs for hours can run out of addresses. For such a test,
keep the debug checks and turn page protection off:

```csharp no-sample
Arena.Diagnostics = ArenaDiagnostics.Standard;
Arena.PageProtection = PageProtection.None;   // debug checks stay on
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
Arena.Diagnostics <- ArenaDiagnostics.Standard
Arena.PageProtection <- PageProtection.None   // debug checks stay on
```

| Setting | Values |
|---|---|
| `Arena.DebugChecks` | `true` or `false` |
| `Arena.PageProtection` | `None`, `UseAfterFree`, `Overruns` or `Underruns` |

You can change `DebugChecks` while the program runs, and collections follow it at once, also those
that already exist. Two things stay as they were when an arena was created: its page protection, and
whether its freed memory is filled with `0xDD`.

## Set it in the project file

You can also choose in the project file, without changing the program. This keeps the debug checks
that a Debug build has, and turns page protection off:

```xml
<PropertyGroup>
  <ZeroGuardPages>false</ZeroGuardPages>
</PropertyGroup>
```

| Property | What it controls |
|---|---|
| `ZeroDebugChecks` | `Arena.DebugChecks` |
| `ZeroGuardPages` | `Arena.PageProtection`: `true` means `UseAfterFree`, `false` means `None` |

Both can be `true` or `false`, and both count in every configuration, Release included. For one run
only, give the property on the command line, for example
`dotnet run -c Release -p:ZeroDebugChecks=true`. If the program itself sets a check before its first
arena, the program's setting wins.

## What each build has on

If you set nothing, you get this:

| Build | Debug checks | Page protection |
|---|---|---|
| Debug, for Linux, macOS, Windows or the iOS simulator | on | on |
| Debug, for Android or .NET, or a native library | on | off |
| Debug, for WebAssembly, DOS, UEFI, the C64, the X16 or a microcontroller | off | off |
| Release, any target | off | off |

There are reasons for the rows with `off`:

- **Android** has fewer addresses to give away, and page protection uses up addresses.
- **A native library** runs inside someone else's program. Page protection works by handling memory
  faults, and those belong to that program.
- **On small targets** the debug checks alone make a program 2 to 3 KB bigger. A Commodore 64 can't
  spare that.
- **WebAssembly, DOS, UEFI, the C64, the X16, microcontrollers and .NET** have no page protection
  at all. There you can set `Arena.PageProtection`, but nothing happens, and it still reads as
  `PageProtection.None`.

<a id="what-page-protection-costs"></a>

## What page protection costs

Debug checks cost a small test on each collection call, and the time to fill freed memory. Page
protection costs much more, because the system can only protect whole pages, which are 4 KB on most
systems and 16 KB on Apple hardware:

- **Each block of an arena takes at least one page,** and every scope starts a new block. The numbers
  from `Capacity`, `BlockCount` and `Dump()` are therefore different from a run without it.
- **Freed addresses are never used again.** A test that runs for a long time can use up the addresses
  the system gives a program.

`Overruns` and `Underruns` cost more again, so use them for one test run and not every day:

- **Every single allocation gets its own pages,** at least two, and needs several system calls. This
  includes each object made in an object scope. On Linux, a program with very many live allocations
  can reach the system's limit on memory mappings.
- **A collection can't grow in place.** It copies its items each time it grows, so `Used` is also
  different from a normal run.

## Find writes outside an allocation

A pointer from an [arena](../../reference/glossary.html#arena) is only an address. If a loop goes one step
too far with it, nothing stops the program. It overwrites a value that belongs to something else, and
that value is suddenly wrong, perhaps much later and in another method.

The library can stop the program at the exact write. This check is slow, so it is off even in a Debug
build. When you see a value change for no reason, turn the check on with one line, and run the program
once. This part shows how. It works on Linux, macOS, Windows, Android and iOS.

Spans, arrays and collections don't have this problem, because they refuse a wrong index themselves. So
you need this only if your program uses pointers, or gives memory to C code.

<a id="turn-on-arena.guardoverruns"></a>
<a id="past-the-end"></a>

### One step past the end

`AllocArray` returns a pointer to the first element. The pointer doesn't know how many elements there
are. This loop uses `<=` where it should use `<`, so it writes one element too many. Without the
check, that write goes into whatever comes next in the arena, usually the next allocation.

To find such a write, set `Arena.Diagnostics` to `Overruns` in the first line of the program, before
any arena is created:

<div class="lang-text" data-lang="fsharp">

(F# writes through a pointer with `NativePtr`, which is in `Microsoft.FSharp.NativeInterop`. Put
`#nowarn "9"` at the top of the file, because F# warns about every use of it.)

</div>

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

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0: a mistake on purpose"
let fillTotals count =
    Arena.Diagnostics <- ArenaDiagnostics.Overruns
    let frame = Arena.Create(4096un, "frame")
    let totals = frame.AllocArray<int>(count)
    for i in 0 .. count do          // one too many
        NativePtr.set totals i i    // stops at i = count
```

```text
Arena "frame":
Arena.PageProtection: memory just past the end of an allocation was used (an overrun)
```

**How it works:** the check is called page protection. A page is the smallest piece of memory whose
access the operating system can block, 4 KB on most systems and 16 KB on Apple hardware. With
`Overruns`, the library puts each allocation at the end of a page of its own, and asks the system to
block the page after it. The first byte past the end is then already forbidden:

```text
 one allocation, with Overruns:

 | bookkeeping | unused |   the allocation's bytes   | no access |
                                                     ^ page boundary
```

There can be a small gap. `Alloc<T>`, `AllocArray<T>` and `AllocSpan<T>` end exactly at the
blocked page. `Alloc(size, align)` with a size that isn't a multiple of `align` leaves up to
`align - 1` bytes in between that aren't checked.

**Fix:** stop the loop one step earlier: `i < count` in C#, `0 .. count - 1` in F#. Or use
`AllocSpan<int>(count)` in place of `AllocArray<int>(count)`. A span knows its length and refuses a
wrong index in every build, with an `IndexOutOfRangeException`.

<a id="turn-on-arena.guardunderruns"></a>
<a id="before-the-start"></a>

### One step before the start

The same mistake can happen at the other end. This loop counts down and goes one step too far, to
index -1:

```csharp no-sample
Arena.Diagnostics = ArenaDiagnostics.Underruns;
Arena frame = Arena.Create(4096, "frame");
int* totals = frame.AllocArray<int>(count);
unsafe
{
    for (int i = count - 1; i >= -1; i--)   // >= -1 : one too many
        totals[i] = i;                      // stops at i == -1
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0: a mistake on purpose"
let fillBackwards count =
    Arena.Diagnostics <- ArenaDiagnostics.Underruns
    let frame = Arena.Create(4096un, "frame")
    let totals = frame.AllocArray<int>(count)
    for i in count - 1 .. -1 .. -1 do   // one too many
        NativePtr.set totals i i        // stops at i = -1
```

```text
Arena "frame":
Arena.PageProtection: memory just before the start of an allocation was used (an underrun)
```

**How it works:** the setting is `Underruns` this time. It puts the blocked page in front of each
allocation:

```text
 one allocation, with Underruns:

 | bookkeeping | no access |   the allocation's bytes   | unused |
                           ^ first byte
```

An allocation can have its blocked page at one end only. To look for both mistakes, run the
program twice, once with each setting.

**Fix:** stop at 0: `i >= 0` in C#, `count - 1 .. -1 .. 0` in F#.

### What it costs

With `Overruns` or `Underruns`, every allocation takes at least two pages of memory, and the program
runs much slower. So use one of them for a test run, and remove the line again. They also find
everything that a Debug build finds, such as [memory used after it was freed](catch-arena-mistakes.html).

[Choose which arena checks run](#what-page-protection-costs) has the details
about the cost, and the other settings.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`test.sh` can run every sample with a check turned on from the start:

| Variable | What it turns on | CI runs it on |
|---|---|---|
| `ZERO_GUARDS=1` | what an SDK Debug build has: both checks from the first arena | |
| `ZERO_GUARD_PAGES=1` | page protection, `UseAfterFree` | x64 Linux |
| `ZERO_GUARD_OVERRUNS=1` | page protection, `Overruns` | arm64 Linux |
| `ZERO_FIBER_WATCHDOG=1` | the fiber watchdog at 200 ms | |
| `ZERO_STACK_CHECK=1` | stack checks, with `--c64`, `--dos`, `--pico2` or `--r4`; `2` also prints how much each run used | |

The cases `pages-overrun-pointer`, `pages-overrun-span`, `pages-overrun-copy` and `pages-underrun` of
`samples/Guards.cs` make these mistakes. Run one with `./run.sh Guards <case>`.
