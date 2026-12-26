---
title: Build for several targets
index: 2
---

# Build for several targets

`-p:ZeroTarget=win-x64` builds a program for one kind of machine, which is called a
[target](../../concepts/glossary.html#target). If you give your program to people on Linux,
Windows and macOS, you would have to run the build three times. This page shows how to list the
targets in the project file, so that one `dotnet build` makes all the programs.

The same list can include .NET itself, which makes an ordinary .NET program from the same code.
The second half of the page shows how to write code for both, and how to make one library package
for both.

## List the targets

Put the names in `ZeroTargets`, separated by semicolons:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.28.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTargets>linux-x64;win-x64;osx-arm64;dotnet</ZeroTargets>
  </PropertyGroup>
</Project>
```

In an F# project, keep the `ItemGroup` that lists your source files as well. Now build:

```bash
dotnet build
```

For a project named `MyApp`, this makes four programs:

```text
bin/Debug/zero03/linux-x64/MyApp
bin/Debug/zero03/win-x64/MyApp.exe
bin/Debug/zero03/osx-arm64/MyApp
bin/Debug/net11.0/MyApp.dll          the .NET program
```

Start the last one with `dotnet bin/Debug/net11.0/MyApp.dll`. The others start by themselves on
their own kind of machine.

Every [target](build-for-another-target.html#all-the-targets) that your machine can build is
allowed in the list. `dotnet` needs the .NET SDK 11 ([Build for .NET](build-for-dotnet.html)).

## One target at a time

To build only one of the targets, name it on the command line:

```bash
dotnet build -p:ZeroTarget=win-x64
```

`dotnet run` and `dotnet publish` work with one program, so with them you always have to name it:

```bash
dotnet run -p:ZeroTarget=osx-arm64
dotnet publish -p:ZeroTarget=win-x64 -o publish/win-x64
```

The `-o` gives each target a publish folder of its own. Without it they all go to the same
folder, `bin/Release/zero03/publish/`, and the newest one replaces the one before.

If you forget the target, the message depends on the list. Without `dotnet` in it, you get the
SDK's error:

```text
error ZERO018: This project builds several targets (linux-x64;win-x64;osx-arm64);
dotnet run and dotnet publish take one: add -p:ZeroTarget=<target>, one of those.
```

With `dotnet` in the list, .NET's own tools stop first. `dotnet run` says
`Your project targets multiple frameworks`, and `dotnet publish` gives error `NETSDK1129`. They
suggest `--framework`, but the answer is the same: add `-p:ZeroTarget=`.

`dotnet clean` removes the programs of every target.

## Write code for only some targets

### Different code for .NET

The symbol `ZERO_DOTNET` is defined when the code is compiled for .NET, and not when it is
compiled for a native target. So `#if` can choose between the two:

```csharp no-sample
#if ZERO_DOTNET
Console.WriteLine("Built for .NET");
#else
Console.WriteLine("Built without .NET");
#endif
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment: ZERO_DOTNET is defined by the SDK"
#if ZERO_DOTNET
printfn "Built for .NET"
#else
printfn "Built without .NET"
#endif
```

### Different code for one native target

`#if` can't tell Linux from Windows, because the native targets share one compile. The code is
compiled once into IL, an intermediate form that isn't tied to a machine. Then the build turns
that IL into a program for each target:

```text
                         dotnet build
                        /            \
          zero03 (compiled once)     net11.0 (ZERO_DOTNET)
           /        |        \              |
   linux-x64     win-x64    osx-arm64   .NET program
   native step   native step native step
```

Use an ordinary `if` with a property that is known for each target, such as
`OperatingSystem.IsWindows()`, or `Mos6502.IsSupported` for the Commodore 64. For properties
named `IsSupported`, the native step also leaves the code that can't run out of the program.

If the code for one target doesn't compile for another, build the targets one at a time, and give
each build its own symbol with `DefineConstants`.

## Share a source file with a project that doesn't use this SDK

A plain .NET project, with `Sdk="Microsoft.NET.Sdk"`, can compile the same source file. It may
not have this library's types, such as `Catch`, so the file has to know which project it is in.
Every project that uses the zero SDK defines `ZERO`, in C# and in F#:

| The project | Symbols it defines | To select it, write |
|---|---|---|
| `Microsoft.NET.Sdk` | none | `#if !ZERO` |
| `ZeroCSharp.Sdk`, for a native target | `ZERO` | `#if ZERO && !ZERO_DOTNET` |
| `ZeroCSharp.Sdk`, for .NET | `ZERO` and `ZERO_DOTNET` | `#if ZERO_DOTNET` |

A plain .NET project can also use this library's types, through a package that brings
`ZeroCSharp.Dotnet`. It still doesn't get the symbol `ZERO`. Define it in that project if the
shared file needs it.

<a id="a-library-for-zero-and.net"></a>

## Make a library for zero programs and .NET programs

A library doesn't have one file per target. Its package holds IL, and each program that uses the
library turns that into its own code. So one build of the library serves all native targets, and
only .NET needs a second one. You ask for both with `TargetFrameworks`, as in any .NET library:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.28.0">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <TargetFrameworks>$(ZeroFramework);net11.0</TargetFrameworks>
    <ZeroDotnetTypes>Net</ZeroDotnetTypes>
  </PropertyGroup>
</Project>
```

`$(ZeroFramework)` stands for the framework of zero programs, `zero03`. `ZeroDotnetTypes` set to
`Net` makes the .NET build use .NET's own `Task`, streams and sockets. A C# library needs that
line, and stops with error `ZERO016` without it. An F# library works with or without it ([Build
for .NET](build-for-dotnet.html#libraries) explains the difference).

`dotnet pack` then makes one package, which holds both builds:

```text
lib/zero03/Greetings.dll      for zero programs, on every native target
lib/net11.0/Greetings.dll     for .NET programs
```

NuGet gives each project the folder that fits it. So the package works in a zero program, in a
project with `ZeroTargets`, and in a plain .NET project without this SDK. For the .NET half, the
package also names the package with this library's types that it needs: `ZeroCSharp.Dotnet.Net`
here, or `ZeroCSharp.Dotnet` when `ZeroDotnetTypes` isn't `Net`.

## Rules for the project file

Use `ZeroTargets` for a program and `TargetFrameworks` for a library. Error `ZERO001` stops the
build in these cases:

- The project sets both `TargetFrameworks` and a `ZeroTargets` with `dotnet` in it.
- `TargetFrameworks` names something other than `zero03` and .NET 11 or newer. `net8.0` and
  `netstandard2.0`, for example, aren't possible, because this library's version for .NET needs
  .NET 11.

A `Directory.Build.props` file above your project may set `TargetFramework` for other .NET
projects in the same repository. A zero project ignores that and stays a zero project.
