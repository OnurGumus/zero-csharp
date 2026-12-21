---
title: Choose which arena checks run
index: 150
---

# Choose which arena checks run

The library can check that your program doesn't use an
[arena](../../concepts/glossary.html#arena)'s memory after it was freed, or write outside an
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
| `Overruns` | on | `Overruns` | when a pointer or C code may write [past the end](find-writes-outside-an-allocation.html#past-the-end) of an allocation |
| `Underruns` | on | `Underruns` | when something may write [before the start](find-writes-outside-an-allocation.html#before-the-start) |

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
