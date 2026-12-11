---
title: Build for several targets
index: 1
---

# Build for several targets

One project can build for Linux, Windows, the Commodore 64 and .NET, but `-p:ZeroTarget` picks one
target per `dotnet build`. Building them all means one command per target, and a library meant for
both zero programs and .NET programs needs two packages, or a package put together by hand.

`ZeroTargets` lists the targets in the project, and one `dotnet build` makes them all:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.21.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroTargets>linux-x64;win-x64;c64;dotnet</ZeroTargets>
  </PropertyGroup>
</Project>
```

```bash
dotnet build
bin/Debug/zero03/linux-x64/MyApp
bin/Debug/zero03/win-x64/MyApp.exe
bin/Debug/zero03/c64/MyApp.prg
dotnet bin/Debug/net11.0/MyApp.dll
```

Any [target](../../concepts/targets.html) the host builds can be in the list, and `dotnet` is
[the .NET target](build-for-dotnet.html).

## One compile for the native targets

The native targets differ only in the last step, where IL becomes a program for one machine. The
code before it is the same IL for all of them, so the build compiles it once and runs only the
native step for each target. `dotnet` is different: it compiles against .NET's libraries, as a
framework of its own (`net11.0`), next to zero's (`zero03`):

```text
                         dotnet build
                        /            \
          zero03 (compiled once)     net11.0 (ZERO_DOTNET)
           /        |        \              |
   linux-x64     win-x64     c64        .NET program
   native step   native step native step
```

So a native target has no `#if` of its own: every native target gets the same code. Code only one
of them should run goes behind a check the native step decides for its target, such as the SIMD
classes' [`IsSupported`](../speed/use-simd.html) or `Mos6502.IsSupported` on the C64, and the code a target
doesn't use isn't in its program. `#if ZERO_DOTNET` works, because the .NET build is a compile of
its own. A project that needs `#if` per native target builds them one at a time, each with its own
`DefineConstants`.

## Sharing code with a plain .NET project

A file can also be compiled by a project that doesn't use this SDK, such as a .NET library on
`Microsoft.NET.Sdk`. Code written for zero mode may not compile there: arenas and `Catch.Run` are
lib's, not .NET's. Every build with this SDK defines `ZERO`, and the .NET target adds
`ZERO_DOTNET`, so each build can be told apart:

```text
  build                              defines            test
  ---------------------------------  -----------------  ------------------------
  Microsoft.NET.Sdk, no zero SDK     (nothing)          #if !ZERO
  ZeroCSharp.Sdk, a native target    ZERO               #if ZERO && !ZERO_DOTNET
  ZeroCSharp.Sdk, ZeroTarget=dotnet  ZERO, ZERO_DOTNET  #if ZERO_DOTNET
```

`ZERO` says the file is built with this SDK, which always brings lib. A plain .NET project can
get lib too, through a package that depends on `ZeroCSharp.Dotnet` (a zero library's `net11.0`
build does), but it doesn't get `ZERO`: it defines it itself if its code needs lib. C# and F#
both get the symbols.

## One target at a time

A `ZeroTarget` given on the command line, or in a `Directory.Build.props`, builds that one target
from the list. `dotnet run` and `dotnet publish` take one target, so they need it (error ZERO018
otherwise):

```bash
dotnet build -p:ZeroTarget=c64
dotnet run -p:ZeroTarget=linux-x64
dotnet run -p:ZeroTarget=dotnet
dotnet publish -p:ZeroTarget=win-x64
```

`dotnet clean` removes every target's program.

## A library for zero and .NET

A library has no native step: its package holds IL, which each program compiles into itself. What
matters for a library is whether it's for zero programs, .NET programs, or both. Both is
`TargetFrameworks`, as in any .NET project, with zero's framework and .NET's:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.21.0">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <TargetFrameworks>$(ZeroFramework);net11.0</TargetFrameworks>
  </PropertyGroup>
</Project>
```

(A project sets `ZeroTargets` or `TargetFrameworks`, not both.) `dotnet pack` then makes one
package with `lib/zero03/` for zero programs, on every target, and `lib/net11.0/` for .NET
programs, which lists the package of `lib/` for .NET it needs (`ZeroCSharp.Dotnet`, or
`ZeroCSharp.Dotnet.Net` with `ZeroDotnetTypes=Net`). NuGet gives each project
the folder for its framework: a zero program, a program built with `ZeroTargets` (each half its
own), and a plain .NET project that doesn't use the zero SDK can all install it.

The .NET half follows [the .NET target's rules for libraries](build-for-dotnet.html#libraries):
an F# library works in both modes, and a C# library needs `ZeroDotnetTypes=Net`.

## Frameworks the SDK takes

`TargetFrameworks` in a zero project may name `zero03` and .NET 11 or newer. Anything else, such
as `net8.0` (`lib/` for .NET needs .NET 11) or `netstandard2.0`, stops the build with ZERO001. A
`TargetFramework` or `TargetFrameworks` in a repository's `Directory.Build.props`, meant for its
other .NET projects, doesn't change a zero project: it stays a zero project, as before.
