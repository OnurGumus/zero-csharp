---
title: Create a library
index: 1
---

# Create a library that several programs use

If two programs need the same code, put it in a library. A correction then reaches both, and they
can't start to give different answers. This page makes a small library called `Geometry`, uses it
from a program, and then puts it in a NuGet package for other people.

The library is for zero programs. If you want to call your code from a .NET application, or from C,
[build a native library](build-a-native-library.html) instead.

You need the .NET SDK and the project templates from
[Your first program](../../get-started/install-with-dotnet.html).

## Make the library

```bash
dotnet new zerolib -o Geometry              # C#
dotnet new zerolib -lang F# -o Geometry     # or F#
```

The new folder has a project file and an example, `Greeter.cs` or `Greeter.fs`. The project file is
almost the same as a program's. Only the `OutputType` is different: a library has no `Main`, so it can't
be started by itself.

```xml
<Project Sdk="ZeroCSharp.Sdk/0.29.0">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <Version>1.0.0</Version>
  </PropertyGroup>
</Project>
```

Delete the example and make a file `Circle.cs` or `Circle.fs`. In F#, also change the name in the
project file's `<Compile Include="Greeter.fs" />`.

```csharp no-sample
using System;

namespace Geometry;

public record struct Circle(double Radius)
{
    public double Area => Math.PI * Radius * Radius;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
namespace Geometry

open System

[<Struct>]
type Circle =
    { Radius: double }
    member this.Area = Math.PI * this.Radius * this.Radius
```

The namespace keeps your names apart from those of the programs that use the library. Everything a
program can use is available in a library too, and a library can use other libraries.

## Use it from a program

Make a program next to the library, and add a reference to the library's project:

```bash
dotnet new zero -o Drawing                  # add -lang F# for F#
cd Drawing
dotnet add reference ../Geometry/Geometry.csproj     # or Geometry.fsproj
```

The second command adds this to the program's project file:

```xml
<ItemGroup>
  <ProjectReference Include="..\Geometry\Geometry.csproj" />
</ItemGroup>
```

Now the program can import the namespace and use the type:

```csharp no-sample
using System;
using Geometry;

var table = new Circle(0.5);
Console.WriteLine($"Table: {table.Area:F2} square metres");
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open Geometry

let table = { Radius = 0.5 }
printfn "Table: %.2f square metres" table.Area
```

`dotnet run` builds the library first, then the program:

```text
Table: 0.79 square metres
```

When you change the library and build the program again, both are rebuilt.

`Circle` is a struct, so making one creates no object. A program can measure millions of circles, and its memory
doesn't grow. That matters here, because a zero program has no garbage collector: what a library creates with `new`
stays until the program ends. [Design a library](#let-the-caller-choose-where-a-result-lives)
shows how a library returns a list without a leak.

To give the program to someone, send only the program file. The compiler copies the parts of the
library that the program uses into it. You will also see a `Geometry.dll` in the program's `bin`
folder, but it was needed only for the build.

## Share it as a package

For a program in another repository, put the library in a NuGet package. On nuget.org every package
needs a name that nobody else has, and there is already a `Geometry`. So add a name with a prefix of
your own to the library's project file, in the `PropertyGroup`:

```xml
<PackageId>Acme.Geometry</PackageId>
```

Then make the package. This writes `Acme.Geometry.1.0.0.nupkg` to a folder called `feed`:

```bash
dotnet pack Geometry -o feed
```

You can publish that file on nuget.org. To try it first, or to keep it inside your company, let NuGet
look in the folder. Put a file `nuget.config` beside the program that will use the package:

```xml
<configuration>
  <packageSources>
    <add key="local" value="../feed" />
  </packageSources>
</configuration>
```

The program then refers to the package instead of the project:

```xml
<ItemGroup>
  <PackageReference Include="Acme.Geometry" Version="1.0.0" />
</ItemGroup>
```

The code in the program stays the same. One package is enough for all targets, from Linux to the
Commodore 64, because the library's code is turned into machine code only when a program is built.

## When a package is refused

NuGet and the SDK check that a library fits your project. You can meet three errors.

**The package was made for .NET.** Ordinary .NET packages need .NET's own library, which a zero program
doesn't have:

```text
error NU1202: Package Newtonsoft.Json 13.0.3 is not compatible with zero03
(zero03,Version=v0.0).
```

`zero03` is the [target framework](../../reference/glossary.html#zero03) of zero projects. It has the same
role as `net10.0` in a .NET project. For replacements, see the
[optional libraries](../packages/optional-libraries.html).

**The library was made for an older kind of zero project.** The number in `zero03` changes when old
libraries can no longer work. SDK 0.1 and 0.2 used `zero01` and `zero02`:

```text
error NU1202: Package Acme.Geometry 1.0.0 is not compatible with zero03
(zero03,Version=v0.0). Package Acme.Geometry 1.0.0 supports:
zero02 (zero02,Version=v0.0)
```

The author has to run `dotnet pack` again with SDK 0.3 or later.

**The library was made with a newer SDK than yours.** It may use something that your SDK doesn't have:

```text
error ZERO002: Acme.Geometry was built with ZeroCSharp.Sdk 0.25.1, newer than
this project's 0.25.0: update ZeroCSharp.Sdk in the project's Sdk attribute.
```

Change the version in the first line of your project file. Libraries made with the same SDK or an older
one are fine.

## Use a library from another library

A library refers to another one in the same way, with `ProjectReference` or `PackageReference`. Two
libraries can't refer to each other. If they need each other, make them one library.

## Before you publish

A zero program has no garbage collector, and an exception usually ends it. A library should therefore
be a little more careful than in .NET. [Design a library for zero programs](#design-a-library-for-zero-programs)
shows how, with examples.

If you want one package that also works in ordinary .NET programs, see
[A library for zero and .NET](../../platforms/build-for-another-target.html#a-library-for-zero-and.net).

## How a library is built

`dotnet build` on a library makes `Geometry.dll`. It doesn't contain machine code yet. It contains IL,
the in-between code that every C# and F# compiler produces. When you build a program,
[bflat](../../reference/glossary.html#bflat), the compiler that the SDK brings, compiles this IL together
with the program's code, for the target of the program. It leaves out everything that the program
doesn't call. A program that uses one function of a large library gets that function and what
it needs.

This has two consequences:

- The library is never loaded while the program runs, and two programs never share it in memory. Each
  program has its own copy, with its own static fields.
- The IL of a library is always optimized, in a Debug build too. Whether the machine code is optimized
  depends on how you build the program: in Release yes, in Debug no.

## Design a library for zero programs

Code that is fine in a .NET library can be a problem in a zero program, for two reasons. There is no
garbage collector, so an object that your library makes and forgets stays in memory until the program
ends. And an exception that your library throws is such an object too.

This part has four habits that avoid these problems. 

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

### Let the caller choose where a result lives

Suppose a function returns a list. In .NET it makes a new `List<T>`, and the garbage collector frees it
some time after the caller has finished with it. In a zero program nobody does that. Your library can't
do it either, because it doesn't know when the caller has finished.

The caller does know. So let the caller pass in an [arena](../../reference/glossary.html#arena), and make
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

### Return errors instead of throwing them

An exception that your library throws ends the program, unless the caller
[catches it](../../errors/recover-from-errors.html). The exception stays in memory after that, unless the caller
frees it. And in a [native library](build-a-native-library.html) a `catch` block never runs. So for a mistake
that callers should expect, return the error as a value. The usual .NET form with `Try` and `out` works well:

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

If there are several kinds of error, return a [union](../../from-dotnet/what-works.html#unions), a type that
holds either a result or one of the errors.

### Make generic functions for structs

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

### Keep helpers internal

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

This section is for people working on zero-csharp itself, not for SDK projects.

This section is for people with a clone of the repository.

`build.sh` doesn't use the SDK and has its own rule: each folder in `libs/` is a library. It compiles
each into `bin/libs/<folder>.dll`, in the order of their names, so each can use the ones before it.
Every sample refers to all of them. For `Geometry` it runs:

```bash
bflat build-il libs/Geometry/*.cs -O --target Shared --stdlib:none \
    -r bin/System.Private.CoreLib.dll -r bin/BflatLib.dll \
    --langversion preview --compiler-feature updated-memory-safety-rules \
    -o bin/libs/Geometry.dll
```

`-O` matters there, because `build-il` doesn't optimize unless asked. `samples/Shapes.cs` uses
`libs/Geometry` this way, natively and on macOS, WebAssembly, DOS and the microcontrollers too:

```bash
./build.sh Shapes
./run.sh Shapes
```

The library is `libs/Geometry`, and `samples/Shapes.cs` is the program that uses it.
