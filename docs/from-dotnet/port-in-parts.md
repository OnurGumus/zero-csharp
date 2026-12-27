---
title: Move a large application in parts
index: 4
---

# Move a large application in parts

A large application can't stop working for weeks while you [port it](port-a-dotnet-program.html) to
[zero mode](../get-started/zero-mode.html). So move one part at a time. The application keeps running on .NET, and uses the parts that you
have already moved. Only at the end do you change the application itself.

This works because one library project can be built twice: once for zero mode and once for .NET.

```text
  1. your .NET application       remove reflection and code made at run time
             |
  2. .NET application            still runs on .NET
       + Engine (library)        built for .NET and for zero mode
       + EngineCheck (test)      runs the library in both
             |                   (repeat step 2 for each part)
  3. zero application            native, and can still be built for .NET
```

After each step you have an application that you can test, commit and ship.

You need the .NET SDK 11.0.100 or newer, and your application must target `net11.0`. On Windows you also need a Zero SDK newer than
0.27.0, because 0.27.0 can build the .NET version of a library only on Linux and macOS.

<a id="publish-with-nativeaot-first"></a>

## Step 1: publish with NativeAOT

Zero mode has almost no reflection, and it can't create code while the program runs. .NET has a way of building that has similar
limits. It is called NativeAOT, and it finds much of the code that you'll have to replace, while you are still on .NET. Add
this to the project file of your application:

```xml
<PropertyGroup>
  <PublishAot>true</PublishAot>
</PropertyGroup>
```

Then publish, and start the result:

```bash
dotnet publish -c Release
bin/Release/net11.0/osx-arm64/publish/App
```

`osx-arm64` is a Mac with Apple Silicon. On Linux it is `linux-x64` or `linux-arm64`, and on Windows `win-x64`.

Look at the warnings of the build:

- **IL2xxx** is about reflection on types or members that the build may have removed.
- **IL3xxx** can mean code that is created at run time.

Replace that code. For JSON, use a [generated context](../guides/formats/serialize-json.html). Then run your tests against the published
program, not with `dotnet run`, which uses the ordinary .NET build.

This doesn't find everything. NativeAOT still accepts simple reflection such as `typeof(Order).GetProperties()`, and zero mode
doesn't. You'll see those places as compile errors in step 2.

<a id="move-one-component-into-a-zero-library"></a>

## Step 2: move one part into a library

Choose a part that has clear input and output, and that doesn't use much of .NET. Something that reads or calculates is a good start. In
this example it turns the text of a price into a number of cents.

You'll have three folders next to each other:

```text
  App/           your application
  Engine/        the part that you move
  EngineCheck/   a small program that tests it
```

### Make the library

Move the source files of the part from `App` to `Engine`. This is the one file of the example:

```csharp no-sample
using System.Globalization;

namespace Shop;

public static class Prices
{
    // "4.50" is 450 cents. null means that the text isn't a price.
    public static int? ToCents(string text)
    {
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out decimal price))
            return null;
        if (price > int.MaxValue / 100m) return null;   // too large
        return (int)(price * 100);
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="built and run by hand with SDK 0.27.0"
module Shop.Prices

open System
open System.Globalization

// "4.50" is 450 cents. None means that the text isn't a price.
let toCents (text: string) =
    match Decimal.TryParse(text, NumberStyles.AllowDecimalPoint,
                           CultureInfo.InvariantCulture) with
    | true, price when price <= decimal Int32.MaxValue / 100m ->
        Some (int (price * 100m))
    | _ -> None
```

Next to it, create the project file, `Engine.csproj` or `Engine.fsproj`:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.28.0">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <TargetFrameworks>$(ZeroFramework);net11.0</TargetFrameworks>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
</Project>
```

<div class="fs-alt" data-format="xml"></div>

```xml
<Project Sdk="ZeroCSharp.Sdk/0.28.0">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <TargetFrameworks>$(ZeroFramework);net11.0</TargetFrameworks>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Prices.fs" />
  </ItemGroup>
</Project>
```

- **`TargetFrameworks`** has two entries, so the library is built twice. `$(ZeroFramework)` is the version for zero mode, and `net11.0`
  is the version for .NET.
- **`ZeroDotnetTypes`** with the value `Net` makes the .NET version use .NET's own `Task` and streams. Any .NET application can
  then call it. Use the same value in every project on this page. [Choose whose types you
  use](../platforms/build-for-dotnet.html#two-modes-whose-task) explains the other value.

In F#, remove the files from the `Compile` list of the application too. With `Net`, `temporary { }` and `Catch.result` don't exist
in the .NET version, so write `use scope = Temporary.Open()` and `Catch.Run`.

Build the library:

```bash
dotnet build Engine
```

This builds both versions. If the zero version has errors, go through steps 2 to 4 of [Port a .NET
program](port-a-dotnet-program.html#step-2-replace-what-doesnt-exist) for this part. It is much less code than the whole
application.

### Use it from the application

The application keeps its own SDK and stays on .NET. Add a reference to its project file:

```xml
<ItemGroup>
  <ProjectReference Include="../Engine/Engine.csproj" />
</ItemGroup>
```

<div class="fs-alt" data-format="xml"></div>

```xml
<ItemGroup>
  <ProjectReference Include="../Engine/Engine.fsproj" />
</ItemGroup>
```

Now the application uses the .NET version of the library. Nothing else changes, and your existing tests should pass.

<a id="check-each-component-natively"></a>

### Test it as a native program

Your tests run on .NET, so they don't show whether the part works in zero mode. For that you need a small zero program that calls it.
Create `EngineCheck` with this project file:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.28.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTargets>osx-arm64;dotnet</ZeroTargets>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../Engine/Engine.csproj" />
  </ItemGroup>
</Project>
```

<div class="fs-alt" data-format="xml"></div>

```xml
<Project Sdk="ZeroCSharp.Sdk/0.28.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTargets>osx-arm64;dotnet</ZeroTargets>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Program.fs" />
    <ProjectReference Include="../Engine/Engine.fsproj" />
  </ItemGroup>
</Project>
```

`ZeroTargets` lists what to build: a native program for a Mac with Apple Silicon, and a .NET program. Put your own system in place
of `osx-arm64`.

The program calls the library with the same input as your tests, including wrong input:

```csharp no-sample
using System;
using Shop;

int failed = 0;
Check("4.50", 450);
Check("12", 1200);
Check("tea", null);
Check("", null);
Check("99999999999", null);
Console.WriteLine(failed == 0 ? "all prices ok" : $"{failed} failed");
return failed == 0 ? 0 : 1;

void Check(string text, int? expected)
{
    if (Prices.ToCents(text) == expected) return;
    Console.WriteLine($"\"{text}\" gave another answer");
    failed++;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="built and run by hand with SDK 0.27.0"
open Shop

let checks =
    [ "4.50", Some 450
      "12", Some 1200
      "tea", None
      "", None
      "99999999999", None ]

[<EntryPoint>]
let main _ =
    let mutable failed = 0
    for text, expected in checks do
        if Prices.toCents text <> expected then
            printfn "\"%s\" gave another answer" text
            failed <- failed + 1
    if failed = 0 then printfn "all prices ok" else printfn "%d failed" failed
    if failed = 0 then 0 else 1
```

It returns 1 if something is wrong, so that a script or a build server notices it. Build once, and run both versions:

```bash
cd EngineCheck
dotnet build
bin/Debug/zero03/osx-arm64/EngineCheck
dotnet bin/Debug/net11.0/EngineCheck.dll
```

Both should print the same:

```text
all prices ok
```

If only the native one fails, the reason is usually one of the [differences between .NET and zero
mode](what-behaves-differently.html). The native program is also the one to [check for memory that
grows](port-a-dotnet-program.html#step-5-measure).

### Repeat

Move the next part in the same way. If it needs a part that you have already moved, add a reference from one library to the
other.

<a id="move-the-program-itself"></a>

## Step 3: move the application itself

At some point only the start of the program is left, with the code that connects the parts. Now change the project file of the
application to the zero SDK. Remove `PublishAot` and `TargetFramework`, and list the systems that you want:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.28.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTargets>linux-x64;win-x64;osx-arm64;dotnet</ZeroTargets>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../Engine/Engine.csproj" />
  </ItemGroup>
</Project>
```

<div class="fs-alt" data-format="xml"></div>

```xml
<Project Sdk="ZeroCSharp.Sdk/0.28.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTargets>linux-x64;win-x64;osx-arm64;dotnet</ZeroTargets>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Program.fs" />
    <ProjectReference Include="../Engine/Engine.fsproj" />
  </ItemGroup>
</Project>
```

Keep `dotnet` in the list, so that you can still use .NET's debugger and profilers. [Build for several
targets](../platforms/build-for-another-target.html#build-for-several-targets) explains the list, and [Targets](../platforms/targets.html) has all the
other systems.

<a id="what-nativeaot-doesnt-check"></a>

## Test these things on the native program

A program that works with NativeAOT can still fail in zero mode. Test these cases natively:

- **Errors.** `catch` and `finally` work, but a few forms are refused, and a throw out of a `Parallel.For` body ends the
  program ([Check the catch blocks](port-a-dotnet-program.html#step-3-handle-errors-without-catch)).
- **Memory.** Objects stay until the program ends, unless they are in a scope ([Free memory where it
  matters](port-a-dotnet-program.html#step-4-stop-the-leaks-where-they-matter)).
- **Some casts.** If the program finds out only while it runs that an object is a `List<string>`, casting it to
  `IEnumerable<object>`, or testing for that with `is`, stops the program. Use the exact type, `IEnumerable<string>`
  ([Casts](what-behaves-differently.html#casts)).
- **Names of types.** A `Type` has no name that you can print. You can only compare it with another one.
- **Fields with `[ThreadStatic]`.** In zero mode the [fibers](../reference/glossary.html#fiber) of a thread share such a field. In the
  .NET version, each fiber has its own.

[What behaves differently](what-behaves-differently.html) has the whole list.

See also: [Build for .NET](../platforms/build-for-dotnet.html) and [Create a
library](../guides/libraries/create-a-library.html).
