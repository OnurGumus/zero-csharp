---
title: Use library calls in a method that never allocates
index: 153
---

# Use library calls in a method that never allocates

You marked a method with `[NoAlloc]`, and the build warns about a library call that looks harmless, such
as reading an item of an `ArenaList`. This page explains why, shows how to write the method so that the
warning goes away, and lists common library calls with and without a warning.

If you haven't used the mark yet: `[NoAlloc]` on a method asks the build to warn (ZERO027) if the method,
or anything it calls, may allocate memory.
[Check that a method never allocates or waits](check-a-method-never-allocates.html) starts from the
beginning.

<a id="arenas-scopes-and-collections"></a>

## Work on an arena's data

An [arena](../../concepts/glossary.html#arena) is a block of memory that is freed all at once. Taking
memory from an arena counts as allocating, even if the arena is emptied after every frame. Even reading
from an arena's list can give the warning.

The solution is to split the work in two. One method gets the data out of the arena as a
[span](../../concepts/glossary.html#span), a view of the items that needs no memory of its own. A second
method does the work on the span, and that is the one you mark.

Here the particles of a game are in an `ArenaList<Particle>`. `Frame` gets the span, and `Step` moves
every particle. Because a span is a view, `Step` changes the items in the list itself:

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs frame -->
```csharp
struct Particle { public int X, Dx; }

// The SDK checks this loop at build time.
[NoAlloc]
static void Step(Span<Particle> particles)
{
    foreach (ref Particle p in particles) p.X += p.Dx;
}

// In a test, check a frame after warming up the list.
static void Frame(Arena arena, ref ArenaList<Particle> particles)
{
    using var check = arena.AssertNoGrowth();
    Span<Particle> all;
    // SAFETY: the list and its arena stay intact until Step returns.
    unsafe { all = particles.AsSpan(); }
    Step(all);
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fsnoalloc/Program.fs frame -->
```fsharp no-check reason="an SDK test fixture: the SDK tests build it"
[<Struct>]
type Particle = { mutable X: int; Dx: int }

// The SDK checks this loop at build time.
[<NoAlloc>]
let step (particles: Span<Particle>) =
    for i in 0 .. particles.Length - 1 do
        particles[i].X <- particles[i].X + particles[i].Dx

// In a test, check a frame after warming up the list.
[<Safety "the list and its arena stay intact until step returns">]
let frame (arena: Arena) (particles: byref<ArenaList<Particle>>) =
    use _ = arena.AssertNoGrowth()
    step (particles.AsSpan())
```

`Step` gives no warning. If somebody later adds a call to `ToString()` in its loop, the next build warns.

`Frame` isn't marked, because `AsSpan()` would give a warning there. It has a check of another kind:
`AssertNoGrowth` stops the program if the frame leaves the arena fuller than it was. It works while the
program runs, so use it in a test ([Test memory usage](test-memory-usage.html)). While `Step` works on the
span, nothing may add to the list or reset the arena, because then the span would refer to memory that
the list no longer uses.

If a frame opens a [scope](../../concepts/glossary.html#scope) for its temporary data, put `AssertNoGrowth`
outside the scope. The scope then ends first and frees the data, and the check comes after it.

### Why reading a list gives a warning

These three methods all get the warning in a program for a desktop. Each has a different reason:

<!-- sample: sdk/test/fixtures/csnoalloc/Program.cs arena-marked -->
```csharp
// Reading a list that was made beforehand is reported too.
[NoAlloc]
static void StepInList(ref ArenaList<Particle> particles)
{
    for (int i = 0; i < particles.Count; i++)
    {
        Particle p = particles.Get(i); // warns
        p.X += p.Dx;
        particles.Set(i, p);
    }
}

[NoAlloc]
static int Temporary(Arena frame)
{
    Span<int> work;
    // SAFETY: work isn't used after the arena is reset.
    unsafe { work = frame.AllocSpan<int>(16); } // warns
    return work.Length;
}

[NoAlloc]
static int InScratch() // the lambda's delegate is made on first use
    => Arena.Scratch(static (scoped ScratchScope scratch) // warns
        => scratch.AllocSpan<int>(32).Length);
```

- **`StepInList` reads an item of the list.** In a Debug build, `Get` can test whether another thread is
  using the list. For that it has to know which thread it is on, and the first time, it allocates a small
  record for the thread. `Set`, `AsSpan`, `Clear`, `OpenScope` and `OpenObjectScope` can do the same.
  Reading `arena.Used` doesn't.
- **`Temporary` takes memory from an arena.** If the arena is full, it asks the system for more. The check
  can't know how full the arena is, so it warns even if the arena has a fixed size.
- **`InScratch` uses [scratch memory](use-scratch-memory.html).** The lambda becomes an object the first
  time the line runs. `Arena.Scratch` itself may also have to create its arena. Mark the method that works
  on the span from the scratch memory, and not the one that calls `Arena.Scratch`.

The fix for all three is the same as above: give the marked method a span.

<a id="other-library-calls"></a>

## Common library calls

This table is for a program for a desktop. "Warns" doesn't always mean that the call allocates each time.
It can also mean that the call uses code that the check can't follow, such as a comparer or a culture that
is chosen while the program runs.

| You want to | No warning | Warning |
|---|---|---|
| read an item | an array, a span or a `List<T>` by index | `ScratchList<T>` by index, `Dict<int, T>.TryGet`, `Dictionary.TryGetValue` |
| work on a span of `int` | `CopyTo`, `Fill`, `Clear`, `BinarySearch(3)`, `IndexOf(3)`, `SequenceEqual` | `Sort()` |
| look into a string | `==`, `Length`, an index, `IndexOf('x')`, `Contains("ab")`, `switch`, `StartsWith("ab", StringComparison.Ordinal)` | `IndexOf("ab")` and `StartsWith("ab")`, which use the current culture, and `Trim` |
| look into a span of `char` | `StartsWith("ab")`, `IndexOf('x')`, `SequenceEqual`, `Trim` | `int.TryParse`, `int.TryFormat` |
| print a number | `Console.WriteLine($"n = {n}")` with an `int` | a `double`, or a `ulong` given directly to `Console.WriteLine` |
| put text together | | `Str.Format`, `StrBuilder.Append(int)`: their memory in the arena may have to grow |
| calculate | `Math.Sqrt`, `Math.Sin`, and `TensorPrimitives.Multiply`, `Sum`, `Dot` and `SoftMax` on spans | |
| run a [query](query-data.html) | | `Where` and `Select` with a `static` lambda: the lambda becomes an object the first time |

Some of these happen only once, at the first call. The warning then has the words `on first use`. If you
make sure that the first call happens before the marked method runs, you can
[accept it with `HandlerSafe`](check-a-method-never-allocates.html#accept-a-call-you-have-checked). For
`ArenaList.Get`, that first call is needed on every thread that will run the method.

If a call isn't in the table, try it: mark a small method that makes the call, and build.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The fixture `sdk/test/fixtures/csnoalloc` has a small method for the calls in the table, and
the SDK test `handlers_that_allocate` checks which of them get the warning.
