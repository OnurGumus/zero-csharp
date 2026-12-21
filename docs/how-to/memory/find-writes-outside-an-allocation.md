---
title: Find writes outside an allocation
index: 154
---

# Find writes outside an allocation

A pointer from an [arena](../../concepts/glossary.html#arena) is only an address. If a loop goes one step
too far with it, nothing stops the program. It overwrites a value that belongs to something else, and
that value is suddenly wrong, perhaps much later and in another method.

The library can stop the program at the exact write. This check is slow, so it is off even in a Debug
build. When you see a value change for no reason, turn the check on with one line, and run the program
once. This page shows how. It works on Linux, macOS, Windows, Android and iOS.

Spans, arrays and collections don't have this problem, because they refuse a wrong index themselves. So
you need this only if your program uses pointers, or gives memory to C code.

<a id="turn-on-arena.guardoverruns"></a>
<a id="past-the-end"></a>

## One step past the end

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

## One step before the start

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

## What it costs

With `Overruns` or `Underruns`, every allocation takes at least two pages of memory, and the program
runs much slower. So use one of them for a test run, and remove the line again. They also find
everything that a Debug build finds, such as [memory used after it was freed](catch-arena-mistakes.html).

[Choose which arena checks run](arena-check-settings.html#what-page-protection-costs) has the details
about the cost, and the other settings.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The cases `pages-overrun-pointer`, `pages-overrun-span`, `pages-overrun-copy` and `pages-underrun` of
`samples/Guards.cs` make these mistakes. Run one with `./run.sh Guards <case>`.
