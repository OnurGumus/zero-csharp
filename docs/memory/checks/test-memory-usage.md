---
title: Test memory usage
index: 2
---

# Test memory usage

A loop that allocates a little memory on every pass and doesn't free it looks fine at first. The
answers are right and nothing fails. After some hours the program has used up a lot of memory. For
example, one forgotten 32-byte object per frame, at 60 frames a second:

```text
 after 1 minute        115 KB
 after 1 hour          6.9 MB
 after 1 day           166 MB, and still growing
```

You can find this in a test that takes less than a second. Run one pass of the loop inside a check, and
the check stops the program if that pass left any memory behind. This page shows two such checks.

## Test one pass of a loop

This is the work of one frame in a game. It needs space for 100 points, but only until the frame is
drawn. So it takes them from an [arena](../../reference/glossary.html#arena), inside a
[scope](../../reference/glossary.html#scope). When the scope ends, their memory is free again:

```csharp no-sample
struct Point { public int X, Y; }

static void DrawFrame(Arena frame)
{
    unsafe  // SAFETY: the points aren't used after the scope.
    {
        using (frame.OpenScope())
        {
            Span<Point> points = frame.AllocSpan<Point>(100);
            points[0].X = 1;    // ... compute and draw the points
        }
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Struct>]
type Point = { mutable X: int; mutable Y: int }

[<Safety "the points aren't used after the scope">]
let drawFrame (frame: Arena) =
    use _ = frame.OpenScope()
    let points = frame.AllocSpan<Point>(100)
    points[0].X <- 1            // ... compute and draw the points
```

The test runs it twice without a check, and then once inside `AssertNoGrowth`:

```csharp no-sample
Arena frame = Arena.Create(4096, "frame");
for (int i = 0; i < 2; i++)
    DrawFrame(frame);               // warm up
using (frame.AssertNoGrowth())
    DrawFrame(frame);               // checked
Console.WriteLine("no growth");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let checkFrame (frame: Arena) =
    use _ = frame.AssertNoGrowth()
    drawFrame frame                 // checked

let frame = Arena.Create(4096un, "frame")
for _ in 1 .. 2 do
    drawFrame frame                 // warm up
checkFrame frame
printfn "no growth"
```

It prints `no growth`. The frame does allocate, but it frees everything again, and that is what the
check asks for.

Why the first two frames? The first passes of a loop often allocate for good reasons, and only once: a
list grows to the size it needs, or a cache is filled. Those would fail the check. After one or two
passes everything has its final size, and from then on a pass should add nothing.

### What a failure looks like

Suppose somebody adds a line at the end of `DrawFrame`, after the scope:

```csharp no-sample
    frame.Alloc<Point>();   // a mistake: after the scope, kept
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
    frame.Alloc<Point>() |> ignore   // a mistake: after the scope, kept
```

Nothing frees this point, so the arena has 8 bytes more in use after every frame. The program stops
where the check ends:

```text
Arena "frame":
Arena.AssertNoGrowth: more arena bytes in use
```

The first line is the name you gave to `Arena.Create`.

<a id="check-a-repeated-operation"></a>

## What `AssertNoGrowth` compares

When the `using` block ends, the check compares the arena with how it was at the beginning. It stops
the program if one of these numbers went up:

| What went up | Message | What it usually means |
|---|---|---|
| the bytes in use in the arena | `Arena.AssertNoGrowth: more arena bytes in use` | something was allocated outside the scope |
| the size of the arena | `Arena.AssertNoGrowth: arena capacity grew` | one pass needed more memory than the passes before it |
| the number of allocations on the heap | `Arena.AssertNoGrowth: the object heap received allocations` | an ordinary `new`, or a string that was put together, outside an object scope |

The second one needs an example. An arena gets its memory from the system in blocks. If something
doesn't fit in the first block, the arena adds another one. A `Reset` can empty the arena and keep both
blocks. The bytes in use are then the same as before, but the arena is bigger:

<!-- sample: samples/Guards.cs capacity-growth -->
```csharp
Arena arena = Arena.Create(256, "loop");
using (arena.AssertNoGrowth())
{
    // Force a second block, then return Used to zero.
    arena.Alloc(arena.Capacity + 1);
    unsafe { arena.Reset(keepCapacity: true); } // SAFETY: no pointers retained.
}
```

```text
Arena "loop":
Arena.AssertNoGrowth: arena capacity grew
```

The third one also fails if the memory on the heap was freed again in the meantime, because it counts
allocations and not bytes.

Don't destroy the arena inside the block. The check reads it at the end.

When a check fails and you don't see why, [find where the allocation comes from](find-memory-leaks.html).

<a id="catch-an-accidental-heap-allocation"></a>

## Stop at the first heap allocation

`AssertNoGrowth` tells you that something was allocated on the heap, but only at the end of the block.
To see *where*, use `Arena.GuardHeapAllocations()`. It stops the program at the first object that
would go to the heap. It needs no arena.

`DrawScore` looks harmless, but the `+` makes new strings:

```csharp no-sample
static int DrawScore(int score)
{
    string label = "Score: " + score;
    return label.Length;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let drawScore (score: int) =
    let label = "Score: " + string score
    label.Length
```

```csharp no-sample
using (Arena.GuardHeapAllocations())
    DrawScore(5);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let guarded () =
    use _ = Arena.GuardHeapAllocations()
    drawScore 5 |> ignore
```

With `dotnet run`, the message is followed by the calls that led to the allocation, innermost first.
These are some of them:

```text
Arena.GuardHeapAllocations: an object would be allocated on the heap
   ...
   at Int32__ToString +0x24
   at zero_native_osx_arm64_Program__DrawScore +0x38
   at zero_native_osx_arm64_Program__Main +0x9c
```

So `DrawScore` made a string from an `int`. In a debugger, the program stops on that line.

The guard allows everything that doesn't use the heap:

- **Memory from an arena is allowed.** This includes objects made with `new` inside an
  [object scope](../../reference/glossary.html#object-scope), because they are in an arena.
- **F#'s `printf` is usually allowed.** The objects it makes go into a small buffer that belongs to
  the thread. Only an object too big for that buffer goes to the heap, and then the guard stops the
  program. (In C# you can use the same buffer with `Arena.OpenFormatScope()`.)

If you open one guard inside another, close the inner one first. A `using` block does that for you.

## Which check to use

| What must be true | Use |
|---|---|
| A pass leaves the arena as it found it, and puts nothing on the heap | `arena.AssertNoGrowth()` |
| A piece of code puts nothing on the heap, and the arena may grow | `Arena.GuardHeapAllocations()` |
| A test destroys every arena it creates | [`Arena.AssertNoLeaks()`](find-memory-leaks.html#find-a-missing-destroy) |
| An arena never gets bigger than a fixed size | [`maxCapacity`](../arenas/work-with-an-arena.html#limit-how-much-memory-an-arena-uses) |
| A method allocates nothing at all, not even in an arena | [`[NoAlloc]`](check-a-method-never-allocates.html), which the build checks |

If a [query](../collections/query-data.html) with a `static` lambda is in the loop, the warm-up passes are needed
too, because the lambda's object is made the first time it runs.

These checks work in every configuration, and also when the
[arena checks](catch-arena-mistakes.html) are off.

## What the checks don't see

- **Code that didn't run.** A check only sees what the pass inside it did. Test the passes that do
  different work.
- **Memory taken directly from the system,** for example with `NativeMemory.Alloc`. The checks look only
  at arenas and at the heap that `new` uses.
- **Other threads, with `GuardHeapAllocations`.** The guard belongs to the thread, or the
  [fiber](../../reference/glossary.html#fiber), that opened it. An allocation on another one isn't
  noticed.

`AssertNoGrowth` has the opposite property: it counts the heap allocations of the whole program. If
other threads allocate while the check runs, it fails because of them. Let them finish first.

## On .NET

If you build with [`ZeroTarget=dotnet`](../../platforms/build-for-dotnet.html), the program runs on .NET's
own runtime. The same calls work, but .NET's garbage collector owns the objects, so some things are
different:

| | Zero mode | .NET |
|---|---|---|
| `GuardHeapAllocations` stops | at the first allocation, on its line | when the block ends |
| its message | `...an object would be allocated on the heap` | `...an object was allocated on the heap` |
| objects made in an object scope | allowed | counted, like any other object |
| heap allocations that `AssertNoGrowth` counts | those of the whole program | those of the current thread |
| `AssertNoGrowth` also checks | | the .NET handles the arena holds: `Arena.AssertNoGrowth: more GC handles outstanding` |

<a id="throw-instead-of-checking-for-null"></a>
<a id="stop-at-a-budget"></a>
<a id="when-an-arena-runs-out-of-memory"></a>
<a id="see-where-the-memory-goes"></a>

## Limit the size, or see how full an arena is

A test tells you that memory doesn't grow. To stop an arena at a fixed size while the program runs, or
to print how full it is, see [Limit how much memory an arena uses](../arenas/work-with-an-arena.html#limit-how-much-memory-an-arena-uses).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

`samples/Guards.cs` has a case for each of these messages, and `tests/expected/Guards.fail` holds the
text each must print. Run one with `./run.sh Guards <case>`: `heap-allocation`, `format-overflow`,
`arena-growth`, `heap-growth` or `capacity-growth`.
