---
title: Port a .NET program
index: 3
---

# Port a .NET program

You want to move an existing C# or F# application to zero mode and keep its tests passing
while you do it. Start with one component you can run on both targets. A parser, for example,
should accept the same inputs and reject the same malformed ones.

Use [the compatibility check](check-compatibility.html) to find a starting point before
changing any projects. For a small console program, [Your first port](first-port.html)
shows how far the original source gets on its own.

For a larger application, publish the original with NativeAOT to find problems with reflection
and runtime code generation. Then extract one component at a time into libraries that build
for both .NET and zero mode. The application keeps running on .NET until you move its entry point.

```text
  .NET program            the program as it is
       |  PublishAot: replace reflection and run-time code
       v
  NativeAOT program       still uses .NET's library and GC
       |  move a component to a library that targets zero03 and net11.0
       |  the program references it and keeps running on .NET
       v
  NativeAOT program       + zero libraries, each also checked natively
  using zero libraries
       |  move the entry point to a zero project
       v
  zero program            native on your targets, also builds for .NET
```

Each step gives you a program you can test and commit. The tabs below show a C# application
with a C# library or an F# application with an F# library. You can mix languages too. A project
reference always names the project file of the **library**.

## Before you start

For this recipe, target .NET 11 or later. The application needs to load the `net11.0` half of
each library. Build both halves on macOS or Linux. Windows is a native target, but the SDK
cannot yet build the .NET half there (ZERO016).

| Check | C# | F# |
|---|---|---|
| Source files | The SDK includes `*.cs` by default. | List `.fs` files in dependency order. Put the entry point last. |
| Library surface | Compile against zerocore and `lib/`. | The compiler also uses zero's smaller FSharp.Core. |
| Reflection | Replace reflected members with explicit calls or generated code. | Match records and unions directly. Replace `%A` with explicit formats. |
| Expected errors | Return an error value or use a `Try…` method. | Return `Result` or `option`. |
| Unexpected I/O failures | Use `Catch.Run` in place of `catch`. | Use `Catch.Run` in place of synchronous `try/with`. |
| Repeated work | Open an object scope with `using`. | Bind the scope with `use`. |

The [F# guide](../how-to/fsharp/write-fsharp.html) covers the available modules and the
[differences inside async and task](../how-to/fsharp/fsharp-async-and-agents.html).

## Publish with NativeAOT first

Set `PublishAot` in the application's `.csproj` or `.fsproj`. Publish and run the resulting
executable. The paths below assume Apple Silicon. On Linux substitute `linux-x64` or
`linux-arm64` for `osx-arm64`.

```xml
<PropertyGroup>
  <PublishAot>true</PublishAot>
</PropertyGroup>
```

```bash
dotnet publish -c Release
bin/Release/net11.0/osx-arm64/publish/MyApp
```

Use the trim warnings (IL2xxx) to find reflection that relies on members the build might
remove. AOT warnings (IL3xxx) can point to code generated at run time. For example, replace
dynamic code generation with explicit functions. For JSON, use a
[generated context](../how-to/text/serialize-json.html) or explicit F# encoders and decoders.

Exercise the published binary with your tests. `dotnet run` normally uses the managed build.
A clean NativeAOT publish can still leave reflection that NativeAOT can resolve, such as
`typeof(Order).GetProperties()` in C# or `typeof<Order>.GetProperties()` in F#. Zero mode
has no runtime member enumeration. The zero build will find those calls.

## Move one component into a zero library

Move the chosen files out of the application into a sibling directory called `Engine`.
Create `Engine.csproj` or `Engine.fsproj` there. In the F# example, `Parser.fs` uses types
from `Model.fs`. Adjust both names to the files you moved and remove their old `Compile`
entries from the application.

```xml
<Project Sdk="ZeroCSharp.Sdk/0.22.0">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <TargetFrameworks>$(ZeroFramework);net11.0</TargetFrameworks>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
</Project>
```

<div class="fs-alt" data-format="xml"></div>

```xml
<Project Sdk="ZeroCSharp.Sdk/0.22.0">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <TargetFrameworks>$(ZeroFramework);net11.0</TargetFrameworks>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Model.fs" />
    <Compile Include="Parser.fs" />
  </ItemGroup>
</Project>
```

Keep the application's SDK, `net11.0` and `PublishAot`. Add this reference to its project file.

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

`ZeroDotnetTypes=Net` makes the library's .NET half use .NET's own `Task`, streams and
sockets. Both C# and F# applications can consume it. On .NET, F# uses the standard
FSharp.Core builders. The zero-only `arena { }` builder and `Catch.result` helper are
unavailable in this configuration. Use `OpenObjectScope` and `Catch.Run` for shared code.
See [Build for .NET](../how-to/platforms/build-for-dotnet.html#libraries).

Building the application selects only `net11.0`. From the directory containing both projects,
build the library directly to check its `zero03` half too.

```bash
dotnet build Engine
```

| Diagnostic | What to check |
|---|---|
| Missing type or member | Look up [what to use instead](what-to-use-instead.html). Check each package and project dependency for a `zero03` build. |
| C# CS9360, CS9362 | Verify the lifetime or pointer invariant. Put the operation in an `unsafe` block with a safety comment. |
| C# CS9389 | Mark the external declaration `safe extern` or `unsafe extern` according to its contract. |
| F# ZERO007 | Explain the guarantee on the calling function with `[<Safety "why">]`, or pass the obligation to its caller with `[<RequiresUnsafe>]`. |

Now test failure cases and repeated calls. Both can compile and still behave differently.
[Your first port](first-port.html) shows the same missing file and growing loop in both languages.

## Check each component natively

Create a sibling project named `EngineCheck`. In `Program.cs` or `Program.fs`, call the
component with the same inputs as your application tests. Print the result and make the
program exit with a nonzero code when a check fails. Use the following project file.

```xml
<Project Sdk="ZeroCSharp.Sdk/0.22.0">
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
<Project Sdk="ZeroCSharp.Sdk/0.22.0">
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

From the `EngineCheck` directory, build once and run both outputs.

```bash
dotnet build
bin/Debug/zero03/osx-arm64/EngineCheck
dotnet bin/Debug/net11.0/EngineCheck.dll
```

The two should print the same. On Linux, use `linux-x64` or `linux-arm64` in place of
`osx-arm64`. With [`Arena.DebugChecks`](../how-to/memory/catch-arena-mistakes.html) on, which a Debug build turns on
for you, the native run also stops at an arena used after it was freed, or by two threads at once.
If the program has tests, they can call the component in this project the same way.

Then move the next component. A component that calls one already moved references its library,
and the program references both.

## Move the program itself

Once only the entry point and the code that ties the components together remain, switch
the application to the zero SDK. Remove `PublishAot` and the old `TargetFramework`.
List the native targets you want and keep `dotnet` for debugging and profiling.

```xml
<Project Sdk="ZeroCSharp.Sdk/0.22.0">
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
<Project Sdk="ZeroCSharp.Sdk/0.22.0">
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

Keep `ZeroDotnetTypes=Net` throughout the project graph. Mixing .NET modes gives ZERO016.
[Build for several targets](../how-to/platforms/build-for-several-targets.html) explains the list, and
[Targets](../concepts/targets.html) has the targets past the desktop ones.

## What NativeAOT doesn't check

Run the native program on the targets you plan to ship. Include a missing file, a loop that
runs for long enough to show growth and any calls across library boundaries.

- Ordinary C# `catch` and synchronous F# `with` handlers are skipped. An unhandled throw ends
  the program. During a jump to `Catch.Run`, intervening `finally` blocks and disposals are
  skipped too. F# `task` and `async` builders provide their own handlers.
- Heap objects outside a scope accumulate. Check the native
  [allocation report](../how-to/memory/catch-arena-mistakes.html#objects-that-pile-up-on-the-heap).
- Runtime casts that need generic variance can stop the program. An implicit conversion from
  `List<string>` to `IEnumerable<object>` works with [variant dispatch](../concepts/what-works.html#casts-and-variance).
- Use `typeof` and `GetType()` for identity. A `Type` has no printable name.
- In zero mode the fibers of a thread share its `[ThreadStatic]` fields. On .NET each fiber is a
  thread, and with `ZeroDotnetTypes=Net` only `lib/`'s own fields travel between them, not a
  component's. Test code that keeps per-thread state in both builds.

[Things that compile but behave differently](what-to-use-instead.html#things-that-compile-but-behave-differently)
has the whole list.

See also: [Your first port](first-port.html), [What to use instead](what-to-use-instead.html),
[Build for .NET](../how-to/platforms/build-for-dotnet.html), and [Create a reusable library](../how-to/libraries/create-a-library.html).
