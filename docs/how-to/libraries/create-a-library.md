---
title: Create a library
index: 8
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
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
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
stays until the program ends. [Design a library](design-a-library.html#let-the-caller-choose-where-a-result-lives)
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

`zero03` is the [target framework](../../concepts/glossary.html#zero03) of zero projects. It has the same
role as `net10.0` in a .NET project. For replacements, see the
[optional libraries](optional-libraries.html).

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
be a little more careful than in .NET. [Design a library for zero programs](design-a-library.html)
shows how, with examples.

If you want one package that also works in ordinary .NET programs, see
[A library for zero and .NET](../platforms/build-for-several-targets.html#a-library-for-zero-and.net).

## How a library is built

`dotnet build` on a library makes `Geometry.dll`. It doesn't contain machine code yet. It contains IL,
the in-between code that every C# and F# compiler produces. When you build a program,
[bflat](../../concepts/glossary.html#bflat), the compiler that the SDK brings, compiles this IL together
with the program's code, for the target of the program. It leaves out everything that the program
doesn't call. A program that uses one function of a large library gets that function and what
it needs.

This has two consequences:

- The library is never loaded while the program runs, and two programs never share it in memory. Each
  program has its own copy, with its own static fields.
- The IL of a library is always optimized, in a Debug build too. Whether the machine code is optimized
  depends on how you build the program: in Release yes, in Debug no.

<a id="in-this-repository"></a>

## In the zero-csharp repository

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
