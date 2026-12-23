---
title: Design a library for zero programs
index: 9
---

# Design a library for zero programs

Code that is fine in a .NET library can be a problem in a zero program, for two reasons. There is no
garbage collector, so an object that your library makes and forgets stays in memory until the program
ends. And a `catch` block never runs, so an exception from your library ends the program that called it.

This page has four habits that avoid these problems. To make the project and the package, start with
[Create a library](create-a-library.html).

The examples are from one library, `Geometry`. It has these types:

<!-- sample: libs/Geometry/Shapes.cs types -->
```csharp
public interface IShape
{
    double Area { get; }
    double Perimeter { get; }
}

public record struct Point(double X, double Y);

public record struct Circle(double Radius) : IShape
{
    public double Area => Math.PI * Radius * Radius;
    public double Perimeter => 2 * Math.PI * Radius;
}

public record struct Rect(double Width, double Height) : IShape
{
    public double Area => Width * Height;
    public double Perimeter => 2 * (Width + Height);
}
```

They are structs, so making a `Circle` or a `Point` as a local variable takes no memory that must be
freed later.

## Let the caller choose where a result lives

Suppose a function returns a list. In .NET it makes a new `List<T>`, and the garbage collector frees it
some time after the caller has finished with it. In a zero program nobody does that. Your library can't
do it either, because it doesn't know when the caller has finished.

The caller does know. So let the caller pass in an [arena](../../concepts/glossary.html#arena), and make
the list in there. An arena is a block of memory from which objects are taken, and which is freed all at
once:

<!-- sample: libs/Geometry/Measure.cs arena -->
```csharp
// The corners of a rectangle with its lower left corner at the origin,
// counter-clockwise, in a list that lives in the caller's arena.
public static ArenaList<Point> Corners(Rect rect, Arena arena)
{
    ArenaList<Point> corners = ArenaList<Point>.Create(arena, 4);
    corners.Add(new Point(0, 0));
    corners.Add(new Point(rect.Width, 0));
    corners.Add(new Point(rect.Width, rect.Height));
    corners.Add(new Point(0, rect.Height));
    return corners;
}
```

`ArenaList<Point>` is a list whose items are in an arena. The program that calls `Corners` makes the
arena, uses the list, and frees both when it is done:

```csharp no-sample
Arena arena = Arena.Create(1024, "shapes");
ArenaList<Point> corners = Measure.Corners(new Rect(4, 3), arena);
for (int i = 0; i < corners.Count; i++)
{
    Point corner = corners.Get(i);
    Console.WriteLine($"{corner.X}, {corner.Y}");
}
unsafe { arena.Destroy(); } // SAFETY: corners isn't used after this.
```

```text
0, 0
4, 0
4, 3
0, 3
```

You can run this again and again: after 100 rounds the heap had grown 0 bytes. The list is gone with the arena, and
`Console.WriteLine($"...")` writes the numbers directly. `corner.ToString()` would make strings on the heap instead,
about 290 bytes for each corner.

A function that returns only a number or a struct doesn't need an arena.

## Return errors instead of throwing them

If your library throws an exception, the program that called it ends, unless the call was made inside
[`Catch.Run`](../errors/recover-from-errors.html). `Catch.Run` makes the program larger, and it skips the
`finally` blocks between the `throw` and itself. So for a mistake that callers should expect, return the
error as a value. The usual .NET form with `Try` and `out` works well:

```csharp no-sample
public static bool TryRadius(double area, out double radius)
{
    radius = area >= 0 ? Math.Sqrt(area / Math.PI) : 0;
    return area >= 0;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
let tryRadius (area: double) =
    if area >= 0.0 then ValueSome(Math.Sqrt(area / Math.PI))
    else ValueNone
```

The caller decides what to do about a negative area:

```csharp no-sample
if (Measure.TryRadius(-1, out double radius))
    Console.WriteLine($"Radius: {radius:F2}");
else
    Console.WriteLine("An area can't be negative.");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
match Measure.tryRadius -1.0 with
| ValueSome radius -> printfn "Radius: %.2f" radius
| ValueNone -> printfn "An area can't be negative."
```

If there are several kinds of error, return a [union](../../concepts/what-works.html#unions), a type that
holds either a result or one of the errors.

## Make generic functions for structs

Suppose a function should add up the areas of any kind of shape. If its parameter has the type
`ReadOnlySpan<IShape>`, every shape in it must be an object. A struct such as `Rect` is then copied into
a new object first, which is called **boxing**, and nothing frees those objects.

A generic function avoids this. The constraint `where T : struct, IShape` says that `T` is a struct with
the members of `IShape`:

<!-- sample: libs/Geometry/Measure.cs generic -->
```csharp
// Compiled again, for each T, into the program that calls it: no boxing,
// no interface calls.
public static double TotalArea<T>(ReadOnlySpan<T> shapes)
    where T : struct, IShape
{
    double total = 0;
    foreach (T shape in shapes)
        total += shape.Area;
    return total;
}
```

The compiler makes a separate copy of this function for each type that a program uses it with. In the
copy for `Rect`, `shape.Area` is a direct call to `Rect`'s own property, and nothing is boxed. The
caller names the type:

```csharp no-sample
Span<Rect> rooms = stackalloc Rect[]
{
    new Rect(4, 3), new Rect(2.5, 2), new Rect(5, 4),
};
Console.WriteLine($"Floor area: {Measure.TotalArea<Rect>(rooms):F2}");
```

```text
Floor area: 37.00
```

`stackalloc` puts the three rooms in the method's own memory, so this whole example makes no objects.

## Keep helpers internal

A program can call everything in your library that is `public`. If you change such a function later, you
may break someone's program. Mark a function that is only for your own use `internal`, and you can
change it whenever you like:

<!-- sample: libs/Geometry/Measure.cs internal -->
```csharp
// Whether two areas are equal to within rounding. internal: programs
// can't call it, so the library can change it freely.
internal static bool Near(double a, double b)
    => Math.Abs(a - b) < 1e-9 * (1 + Math.Abs(a));

public static bool SameArea<A, B>(in A a, in B b)
    where A : struct, IShape
    where B : struct, IShape
    => Near(a.Area, b.Area);
```

Programs can call `SameArea`. They can't see `Near`.

## In the zero-csharp repository

The library is `libs/Geometry`, and `samples/Shapes.cs` is the program that uses it.
