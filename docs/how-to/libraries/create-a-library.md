---
title: Create a reusable library
index: 1
---

# Create a reusable library

A drawing program and a cost estimator both need the area of a circle.
Keep the formula in two projects and a correction in one can leave the
other reporting a different area. Put the formula in a third project
called `Geometry` and both programs can use the same implementation.

A **library** contains code for another program to call. We'll build
`Geometry` into a `.dll` and reference it from a program with
`<ProjectReference>`. For a project in another repository, you can
[pack the library](#share-it-as-a-package) and use `<PackageReference>`.

In a native zero build the compiler includes the parts each program
uses in its executable. You don't need to ship `Geometry.dll` beside it.
Start with the [SDK](../../get-started/install-with-dotnet.html) or see
[the examples in this repository](#in-this-repository).

## Make the library

```bash
dotnet new zerolib -o Geometry
```

(`dotnet new zerolib -lang F#` makes one in F#; see [Use libraries](../fsharp/write-fsharp.html#use-libraries).)

The project file names the SDK and says it's a library:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.26.0">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <Version>1.0.0</Version>
  </PropertyGroup>
</Project>
```

A library has no `Main`. Give it a namespace of its own, so its names don't collide with a program's.
These are the types of the example library, `libs/Geometry` in the repository:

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

A library can use everything a program can: zerocore, `lib/` (`Arena`, `ArenaList`, `Console` and the rest),
and other zero libraries it references. `dotnet build` checks it and makes `Geometry.dll`, optimized:
programs compile from its IL, so the SDK always optimizes a library, in Debug too. Whether the
native code made from it is optimized is up to the program's build: not in Debug, yes in Release.

## Use it from a program

Reference the library's project:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.26.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../Geometry/Geometry.csproj" />
  </ItemGroup>
</Project>
```

Then a `using` is all the code needs:

<!-- sample: samples/Shapes.cs use -->
```csharp
Span<Rect> rooms = stackalloc Rect[]
{
    new Rect(4, 3), new Rect(2.5, 2), new Rect(5, 4),
};
Console.WriteLine($"Floor area: {Measure.TotalArea<Rect>(rooms):F2}");

var table = new Circle(0.5);
Console.WriteLine($"Table: area {table.Area:F2}, "
    + $"perimeter {table.Perimeter:F2}");

Arena arena = Arena.Create(1024, "shapes");
ArenaList<Point> corners = Measure.Corners(rooms[0], arena);
for (int i = 0; i < corners.Count; i++)
    Console.WriteLine(corners.Get(i).ToString());
unsafe { arena.Destroy(); } // SAFETY: corners isn't used after this.
```

`dotnet build` builds the library first, then the program:

```text
Floor area: 37.00
Table: area 0.79, perimeter 3.14
Point { X = 0, Y = 0 }
Point { X = 4, Y = 0 }
Point { X = 4, Y = 3 }
Point { X = 0, Y = 3 }
```

Change the library and build the program again: bflat runs again, because the library's `.dll` is one
of the program's inputs. A library is compiled for no target in particular, so the same `.dll` serves
every `ZeroTarget`.

## Share it as a package

`dotnet pack` puts the `.dll` in a NuGet package. Package ids are shared by everyone on nuget.org
(there is already an unrelated `Geometry`), so give yours a prefix of your own in the project file,
`<PackageId>Acme.Geometry</PackageId>`, then:

```bash
dotnet pack Geometry -o feed
```

The package holds `lib/zero03/Geometry.dll`. Publish it to nuget.org, or to a folder that a
`nuget.config` lists, and programs reference it like any package:

```xml
<ItemGroup>
  <PackageReference Include="Acme.Geometry" Version="1.0.0" />
</ItemGroup>
```

`zero03` is the target framework of every project made with SDK 0.3 and later, until the library
format changes (what zerocore and `lib/` offer, and how programs call them). It does two things.
NuGet won't add an ordinary .NET package to a zero project, because such a package is built for
.NET's libraries, which a zero program doesn't have:

```text
error NU1202: Package Newtonsoft.Json 13.0.3 is not compatible with zero03 (zero03,Version=v0.0).
```

And a zero library built for another library format (whose zerocore may differ) is refused the same
way, naming both:

```text
error NU1202: Package Acme.Geometry 1.0.0 is not compatible with zero03 (zero03,Version=v0.0).
Package Acme.Geometry 1.0.0 supports: zero02 (zero02,Version=v0.0)
```

Libraries packed with 0.1 or 0.2 (`zero01`, `zero02`) need re-packing for 0.3.

Within one framework, a newer SDK may add to zerocore and `lib/`, so a library records the SDK version
that packed it, and a program built with an older SDK refuses it:

```text
error ZERO002: Acme.Geometry was built with ZeroCSharp.Sdk 0.25.1, newer than this project's 0.25.0:
update ZeroCSharp.Sdk in the project's Sdk attribute.
```

Libraries from the same SDK version or an older one are fine.

## How it's built

The library's build is the C# compiler's, against zerocore and `lib/` instead of .NET's libraries; its
output is IL, not machine code, and its metadata takes the place of a C header. The program's build
gives that `.dll` to bflat with `-r`. bflat compiles the library's code together with the program's
own, for the program's target and `-m` flags, and leaves out whatever the program doesn't call: a
program that uses one function of a large library gets that function and what it calls.

## Design the library for zero mode

A library runs inside programs with no garbage collector, where a `throw` ends the program unless
the caller wraps the call in `Catch.Run`, so a few habits make it easier to use.

**Make generic code take structs.** A generic method with a `struct` constraint is compiled again
for each type a program calls it with, so calls to the interface's members are direct calls, and
nothing is boxed:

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

**Let the caller say where memory comes from.** Nothing is freed unless an arena frees it, and only
the caller knows how long a result must live. So a function whose result outlives the call takes an
`Arena` and allocates there, instead of calling `new` or keeping an arena of its own:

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

**Return errors, don't throw them.** A `throw` in a library ends the program that called it, unless
the program runs the call in [`Catch.Run`](../errors/recover-from-errors.html), which costs it more code and
skips the `finally` blocks in between. Return a `bool` with an `out` value, or a
[union](../../concepts/what-works.html#unions) of a result and an error, and let the program decide.

**Keep helpers `internal`.** Programs can't see `internal` members, so the library can change them
without breaking anyone:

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

A library's static fields work as in a program: one copy per program, set up by static constructors
as usual. A program has no other copy of the library to share them with.

## Use one library from another

A library references another the same way a program does, with `<ProjectReference>` or
`<PackageReference>`. References can't go in a circle: if two libraries need each other, they are one
library.

## In this repository

Working in a clone of this repository, without the SDK, `build.sh` has its own convention: each folder
in `libs/` is a library. `build.sh` compiles each into `bin/libs/<folder>.dll`, in name order (so each
can use the ones before it), and every sample references all of them:

```bash
bflat build-il libs/Geometry/*.cs -O --target Shared --stdlib:none \
    -r bin/System.Private.CoreLib.dll -r bin/BflatLib.dll \
    --langversion preview --compiler-feature updated-memory-safety-rules \
    -o bin/libs/Geometry.dll
```

`-O` matters there: `build-il` doesn't optimize unless asked. `samples/Shapes.cs` uses
`libs/Geometry` this way, natively and on macOS, WebAssembly, DOS and the microcontrollers too:

```bash
./build.sh Shapes
./run.sh Shapes
```

## What a library isn't

A library is compiled into each program that uses it. It isn't loaded at run time: there's no runtime
to load it into. To make a native shared library (`.so`, `.dylib`, `.dll`) that C programs and .NET
call instead, see [Build a native library](build-a-native-library.html). A library meant for .NET
programs as well as zero ones is packed for both frameworks: see
[A library for zero and .NET](../platforms/build-for-several-targets.html#a-library-for-zero-and.net).
