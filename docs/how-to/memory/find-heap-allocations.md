---
title: Find what fills the heap
index: 151
---

# Find what fills the heap

In a zero program, an object made with `new`, or a string you put together, stays in memory until the
program ends. There is no garbage collector to remove it. That is fine for a few objects, but a loop
that makes one each time uses more and more memory.

The **allocation report** lists the places in your program that make such objects, with the biggest
first. This page shows how to get the report, how to read it, and how to fix what it finds.

## A program that fills the heap

This game draws the score 1,000 times, and makes a label for it each time:

```csharp no-sample
using System;

static class Program
{
    static void Main()
    {
        int total = 0;
        for (int frame = 0; frame < 1000; frame++)
            total += DrawScore(frame);
        Console.WriteLine($"drew {total} characters");
    }

    static int DrawScore(int score)
    {
        string label = "Score: " + score;
        return label.Length;
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let drawScore (score: int) =
    let label = "Score: " + string score
    label.Length

let mutable total = 0
for frame in 0 .. 999 do
    total <- total + drawScore frame
printfn "drew %d characters" total
```

## Get the report

Run the program once with the report turned on. Use a Release build, because a Debug build can
allocate a little more:

```bash
dotnet run -c Release -p:ZeroAllocationReport=true
```

When the program ends, it prints this:

```text
drew 9890 characters
never freed: 69560 bytes in 2000 allocations
  41780 bytes in 1000 allocations
at +0x1e08 +0x2ca0 +0x2c1c +0x2b18 +0x1c20 +0x3790 +0x371c +0x37e8
  27780 bytes in 1000 allocations
at +0x1e08 +0x2ca0 +0x2c1c +0x2b18 +0x1b8c +0x1b2c +0x3780 +0x371c +0x37e8
   at String__Concat_10 +0x50
   at zero_native_osx_arm64_Program__DrawScore +0x20
   at zero_native_osx_arm64_Program__Main +0x1c
   at zero_native_osx_arm64__Module___StartupCodeMain +0x38
   at S_P_CoreLib_System_Number__FromChars +0x2c
   at S_P_CoreLib_System_Number__FormatUInt64 +0x8c
   at zero_native_osx_arm64_Program__DrawScore +0x10
   at zero_native_osx_arm64_Program__Main +0x1c
   at zero_native_osx_arm64__Module___StartupCodeMain +0x38
```

## Read the report

The first line is the total: 69,560 bytes that were never freed.

After it come the places, the biggest first. Each place has its size, its number of allocations, and
a line of numbers that says where it is. There are two places here.

The method names are at the end, because `dotnet run` adds them when the program is over. They are in
the same order as the places, and each group ends with `StartupCodeMain`. Read a group from the top
until you find your own method:

| Group | What it says |
|---|---|
| the first | `DrawScore` calls `String.Concat`, which makes the label. That is the `+` in the code. |
| the second | `DrawScore` calls `Number.FormatUInt64`, which makes a string from the number. |

So one line of code, `"Score: " + score`, makes two strings each time. That is 2,000 strings for
1,000 frames.

If you saved a report from a program that wasn't started by `dotnet run`, the names are missing. Ask
the same build for them:

```bash
dotnet build -c Release -t:ZeroNameTrace -p:ZeroTrace=report.txt
```

## Fix what it finds

The usual fix is an [object scope](../../concepts/glossary.html#object-scope). Inside it, `new` takes
memory from an [arena](../../concepts/glossary.html#arena), and the end of the scope frees it all.
Here the scope is around one frame:

```csharp no-sample
static void Main()
{
    Arena arena = Arena.Create(4096, "frame");
    int total = 0;
    for (int frame = 0; frame < 1000; frame++)
    {
        unsafe  // SAFETY: DrawScore returns a number and keeps nothing.
        {
            using (arena.OpenObjectScope())
                total += DrawScore(frame);
        }
    }
    Console.WriteLine($"drew {total} characters");
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "drawScore returns a number and keeps nothing">]
let drawFrame (arena: Arena) score =
    use _ = arena.OpenObjectScope()
    drawScore score

let arena = Arena.Create(4096un, "frame")
let mutable total = 0
for frame in 0 .. 999 do
    total <- total + drawFrame arena frame
printfn "drew %d characters" total
```

<div class="lang-text" data-lang="csharp">

The report of the changed program says that nothing is left:

```text
never freed: 0 bytes in 0 allocations
```

</div>

<div class="lang-text" data-lang="fsharp">

The report of the changed program shows that the 2,000 strings are gone. Two small objects are left,
which F# makes once and keeps:

```text
never freed: 88 bytes in 2 allocations
```

</div>

Before you put a scope around some code, check that nothing made in it is used afterwards, because the
end of the scope frees it. `DrawScore` returns only a number, so it is safe here. The report can't tell
you this. [Run ordinary .NET code in an arena](run-dotnet-code-in-an-arena.html) explains what to look
for, and how to copy out a result that you want to keep.

## Keep it fixed

A later change can bring the allocations back, and nothing would tell you. There are two ways to
notice:

- If the method should allocate nothing at all, mark it `[NoAlloc]`. The build then warns when it
  allocates again ([Check that a method never allocates](check-a-method-never-allocates.html)).
- If it may allocate inside a scope, put a check around one pass of the loop in a test
  ([Test memory usage](test-memory-usage.html)).

## What the numbers count

The report counts every object that is still on the heap when the program ends, whether you still use
it or not. So it also lists objects you keep on purpose, and those made under
`ObjectAllocator.Lasting()`.

It doesn't count:

- memory in an arena;
- the old array of a `List<T>` or another collection, which the library frees when the collection
  grows;
- memory from `NativeMemory`;
- objects that the compiler made ahead of time, as part of the program file.

The sizes are the bytes the program asked for. The allocator uses a little more for each object.

The report shows at most 20 places. If there are more, a line says so, and the total still includes
them. Three other lines can appear:

| Line | Meaning |
|---|---|
| `(other sites)` | the report remembers 1,024 places; this line has everything from the places after that |
| `(unknown call site)` | the program couldn't find out which calls led there |
| `(site table unavailable)` | there was no memory left to remember the place |

A place is the last 16 calls before the allocation. This is why two loops that use the same helper are
listed separately.

## Where it works

The allocation report works on Linux, macOS, Windows, the iOS simulator and Android. It is off unless
you ask for it, and then it costs nothing. When it is on, the program is slower, because it looks up the
calls at every allocation, and each object takes a little more memory.

It isn't available on WebAssembly, DOS, the C64, the X16 or microcontrollers, or on .NET. It prints
nothing if the program crashes, or when a native library is unloaded. Unlike the
[leak report](find-memory-leaks.html#read-the-exit-report), it does print after `Environment.Exit`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `ZERO_ALLOCATION_REPORT=1 ./build.sh <Sample>`, then `./run.sh <Sample>`, gives a sample's
  allocation report, with the names in place.
- With bflat directly, pass `--feature Zero.Diagnostics.AllocationReport=true` and keep unwind
  tables.
