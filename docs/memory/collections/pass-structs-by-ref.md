---
title: Pass structs by reference
index: 5
---

# Pass structs by reference

When you pass a struct to a method, the method gets a copy. If it changes the copy, your struct stays as it was. A copy
also takes time if the struct is large. With `ref` you pass the struct itself. This page shows how to use `ref` to
change a struct, to read it without a copy, and to work directly on items in an array or in an
[arena](../../reference/glossary.html#arena). At the end it shows two mistakes that the compiler doesn't find.

Zero programs use structs more than ordinary .NET programs do, because a struct needs no object on the heap. So you will
see `ref` often.

## Change a struct in a method

Both methods here add 10 to `X`. Only the second one has `ref`:

```csharp no-sample
using System;

struct Point { public int X, Y; }

static class Program
{
    static void MoveCopy(Point p, int dx) { p.X += dx; }
    static void Move(ref Point p, int dx) { p.X += dx; }

    static void Main()
    {
        Point point = new Point { X = 1, Y = 2 };
        MoveCopy(point, 10);
        Console.WriteLine($"({point.X}, {point.Y})");
        Move(ref point, 10);
        Console.WriteLine($"({point.X}, {point.Y})");
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Struct>]
type Point = { mutable X: int; mutable Y: int }

let moveCopy (p: Point) dx =
    let mutable copy = p        // F# makes the copy visible
    copy.X <- copy.X + dx

let move (p: byref<Point>) dx = p.X <- p.X + dx

let test () =
    let mutable point = { X = 1; Y = 2 }
    moveCopy point 10
    printfn "(%d, %d)" point.X point.Y
    move &point 10
    printfn "(%d, %d)" point.X point.Y
```

```text
(1, 2)
(11, 2)
```

The first call changed nothing, because `MoveCopy` worked on its own copy. The second call gave `Move` the address of
`point`, so both use the same struct:

```text
 without ref    caller: (1, 2)       method: a copy, (1, 2) -> (11, 2)
 with ref       caller and method share one point:   (1, 2) -> (11, 2)
```

You write `ref` in two places: in the method, and also at the call. So a reader of the call can see that `point` may
change.

<div class="lang-text" data-lang="fsharp">

In F# the parameter has the type `byref<Point>`, and the call has `&point`. The other examples on this page are in C#.

</div>

## Read a struct without a copy

Use `in` for a method that only reads. It passes the address too, but the method can't change the struct. The next
example has a `Move` for both coordinates, a method with `in`, and a third one, which returns a reference:

<!-- sample: samples/Refs.cs by-ref -->
```csharp
// Changes the caller's point in place.
static void Move(ref Point p, int dx, int dy)
{
    p.X += dx;
    p.Y += dy;
}

// Reads the caller's point without copying it, and can't change it.
static int LengthSquared(in Point p) => p.X * p.X + p.Y * p.Y;

// Returns one of the two refs it was given, not a copy.
static ref Point Farther(ref Point a, ref Point b)
{
    if (LengthSquared(in a) >= LengthSquared(in b))
        return ref a;
    return ref b;
}
```

`Farther` gives back one of the two points it received: not a copy, but the caller's own point. The compiler makes sure
that this is safe. For example, it refuses a method that returns a reference to one of its own local variables, because
that variable is gone when the method ends.

If you call a *method* on a struct that you received with `in`, the compiler may make a copy after all. It can't be sure
that the method leaves the struct unchanged, so it calls it on a hidden copy. Declare the type as `readonly struct` to
avoid that. Reading fields, as `LengthSquared` does, never makes a copy.

## Change the items of an array or a span

An item of an array or a [span](../../reference/glossary.html#span) can be passed with `ref` as well. `ref points[i]` is the
item itself, and `foreach (ref ...)` gives you each item in turn:

<!-- sample: samples/Refs.cs elements -->
```csharp
Span<Point> points;
// SAFETY: the span isn't used after the arena is reset.
unsafe { points = arena.AllocSpan<Point>(3); }
for (int i = 0; i < points.Length; i++)
{
    ref Point p = ref points[i];
    p.X = i;
    p.Y = i * i;
}
// `foreach (ref ...)` changes the elements in place too.
foreach (ref Point p in points)
    Move(ref p, 100, 0);
```

Here the span comes from an arena, but it works the same way with an array. Without `ref` in the `foreach`, `p` would be
a copy of each point, and `points` wouldn't change.

<a id="allocate-the-struct-and-return-a-ref-to-it"></a>

## Keep a struct in an arena

A method can also create a struct in an arena and return a reference to it. The struct lives in the arena, so it is still
there when the method has ended. `AllocSpan<Point>(1)` returns a span with room for one point, and `ref one[0]` is that
point:

<!-- sample: samples/Refs.cs new-point -->
```csharp
// Allocates a point in the arena and returns a ref to it, not a copy.
// `unsafe` because the ref dangles once the arena frees the memory,
// which the compiler can't see: callers opt in, as for AllocSpan.
static unsafe ref Point NewPoint(Arena arena, int x, int y)
{
    Span<Point> one;
    unsafe { one = arena.AllocSpan<Point>(1); }
    // An empty span if the arena is out of memory: [0] then throws
    // IndexOutOfRangeException, which ends the program unless a
    // Catch.Run is waiting.
    ref Point p = ref one[0];
    p.X = x;
    p.Y = y;
    return ref p;
}
```

Now make two points and use the methods from above:

<!-- sample: samples/Refs.cs use -->
```csharp
// SAFETY: the arena isn't reset or destroyed inside this block.
unsafe
{
    ref Point a = ref NewPoint(arena, 1, 2);
    ref Point b = ref NewPoint(arena, 5, 5);
    Move(ref a, 10, 0);                // a is (11, 2) now
    ref Point far = ref Farther(ref a, ref b);
    far.Y = 99;                        // writes to a, in the arena
    Console.WriteLine($"a = ({a.X}, {a.Y}), b = ({b.X}, {b.Y})");
    CheckRefs(ref a, ref b);
}
```

```text
a = (11, 99), b = (5, 5)
```

`Move` makes `a` (11, 2). Its squared distance from (0, 0) is then 11 × 11 + 2 × 2 = 125, and that of `b` is 50. So
`Farther` returns `a`, and `far` is another name for `a`. This is why `far.Y = 99` changes `a.Y`. If you write
`Point far = Farther(...)`, without `ref`, `far` is a copy, and the change doesn't reach `a`.

Why is `NewPoint` marked `unsafe`? The compiler doesn't know when the arena frees its memory. After a `Reset` the reference
would refer to memory that is no longer in use. So the caller has to promise that this doesn't happen. The `unsafe` block is
that promise, and the `// SAFETY:` comment gives the reason. `Move`, `LengthSquared` and `Farther` aren't `unsafe`, because
they use only references that their caller already has.

(You may also see `Arena.Alloc<Point>()`. It returns a pointer, `Point*`, to the same kind of memory.)

<a id="dont-keep-a-ref-past-the-memory-it-points-at"></a>

## Mistake: a reference to an item of a list that grew

A list has room for a certain number of items. When it is full and you add one more, it may move all its items to a bigger
place. A reference that you took before still refers to the old place:

<!-- sample: samples/Refs.cs stale-list -->
```csharp
ArenaList<Point> list = ArenaList<Point>.Create(arena, 4);
for (int i = 0; i < 4; i++)
    list.Add(new Point { X = i });
// WRONG, on purpose: the ref outlives the list's buffer.
unsafe
{
    ref Point first = ref list.AsSpan()[0];
    arena.Alloc<int>();     // the list's buffer isn't last any more,
    list.Add(new Point());  // so growing copies it somewhere new
    first.X = 42;           // and this writes to the old copy
    Console.WriteLine($"first.X = {first.X}, list[0].X = {list.Get(0).X}");
}
```

```text
first.X = 42, list[0].X = 0
```

The 42 went into the old memory. The list doesn't see it.

**Fix:** add first, and take the reference afterwards. Don't use a reference to a list item across an `Add`, a `RemoveAt`
or a `Clear`. Take a new one.

## Mistake: a reference to something from a scope that ended

A [scope](../../reference/glossary.html#scope) frees everything that was allocated in the arena since it began. Here `leaked`
is declared outside the scope, so the compiler lets you use it after the scope. But the point it refers to is gone:

<!-- sample: samples/Refs.cs stale-scope -->
```csharp
Point outside = default;
ref Point leaked = ref outside;
Arena.Scope temp;
// WRONG, on purpose: `leaked` is used after the scope frees it.
unsafe
{
    temp = arena.OpenScope();
    using (temp)
        leaked = ref NewPoint(arena, 7, 7);
    // The scope gave the memory back; the next point gets it.
    ref Point next = ref NewPoint(arena, 1, 1);
    Console.WriteLine($"leaked = ({leaked.X}, {leaked.Y})");
}
```

In a Release build it prints this:

```text
leaked = (1, 1)
```

The point (7, 7) was freed, the next point was put in the same place, and `leaked` now shows that one. A Debug build for
Linux, macOS, Windows or the iOS simulator finds this mistake: the program stops at the line that reads `leaked`.
[Catch arena mistakes](../checks/catch-arena-mistakes.html) shows the message. (The sample program switches this check off in its
first line, so that it can show the wrong result.)

**Fix:** copy the struct before the scope ends: `Point kept = NewPoint(arena, 7, 7);`, without `ref`. Or allocate it
before the scope begins.

The rule for both mistakes: a reference is good only as long as the memory it refers to. Use it in the block where you got
it, and don't store it for later.

## Return a reference to a field

The compiler doesn't let a method of a struct return a reference to one of the struct's own fields, because the struct
could be a local variable that is about to go away. If you need it, put `[UnscopedRef]` (from
`System.Diagnostics.CodeAnalysis`) on the member. The compiler then checks at each call that the struct lives longer than
the reference:

<!-- sample: samples/Core.cs unscoped-ref -->
```csharp
// [UnscopedRef] lets a struct hand out a ref to its own field.
public struct Counter
{
    int _value;
    [UnscopedRef] public ref int Value => ref _value;
}
```

<a id="why-ref-when-nothing-moves"></a>

## Why not use a pointer?

In .NET the garbage collector may move an object, and a `ref` follows it, while a pointer needs `fixed`. A zero program
has no garbage collector, so nothing moves by itself, and in the finished program a `ref` is just an address, like a
pointer. It is still the better choice in your code:

- It works for every type. A pointer `T*` needs an unmanaged `T`, so it can't refer to a struct with a string in it.
  (Such a struct can't be in arena memory either, but it can be in an array or a `List<T>`.)
- It is never null, and you can't calculate with it by mistake.
- You read and write through it without `*` and without an `unsafe` block.
- The compiler checks that it doesn't outlive a local variable.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

Most examples on this page come from
[`samples/Refs.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Refs.cs). Run it with `./build.sh Refs`
and `./run.sh Refs`. It also checks that a thousand calls of `Move` and `Farther` allocate nothing. It is a single file, so
you can also put it into the `Program.cs` of an SDK project.
