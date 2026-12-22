---
title: Use libraries in F#
index: 9
---

# Use libraries in F#

An F# program can use code from other projects and from packages. This page shows which ones work in a
[zero project](../../concepts/glossary.html#zero-mode), how to refer to them, and what an F# type provider
needs.

<a id="use-libraries"></a>

## Use a library made for zero mode

A **zero library** is a library project built with ZeroCSharp.Sdk. It can be written in C# or in F#, and a program
in either language can use it. Refer to it as you would in .NET, with a `<ProjectReference>`:

```xml
<ItemGroup>
  <ProjectReference Include="../CsLib/CsLib.csproj" />
  <ProjectReference Include="../FsLib/FsLib.fsproj" />
</ItemGroup>
```

This program uses a stack from a C# library and a tree from an F# one:

<!-- sample: sdk/test/fixtures/fs-with-libs/App/Program.fs file -->
```fsharp no-check reason="uses zero libraries: the SDK tests build and run it"
// An F# program using a C# zero library and an F# one.
module Program

[<EntryPoint>]
let main _ =
    let stack = CsLib.IntStack(4)
    stack.Push 20
    stack.Push 22
    Out.Line("C# library: ", int64 (stack.Pop() + stack.Pop()))
    let tree = FsLib.Tree.ofList [ 5; 3; 8; 1 ]
    Out.Line("F# library: ", int64 (FsLib.Tree.sum tree))
    Out.Line(if FsLib.Tree.contains 8 tree then "found 8" else "no 8")
    0
```

```text
C# library: 42
F# library: 17
found 8
```

A zero library in a NuGet package works the same way, with a `<PackageReference>`.
[Create a library](../libraries/create-a-library.html) shows how to make one and pack it. To start an F# library, use
`dotnet new zerolib -lang F# -o Shapes`.

## Ordinary NuGet packages

A package made for .NET doesn't work. It was compiled against .NET's own libraries and expects the .NET runtime, and a
zero program has neither. NuGet notices this when it restores the project, and stops with error NU1202.

For common tasks there are [optional libraries](../libraries/optional-libraries.html) made for zero mode, such as HTTP,
logging and databases. For JSON, [Thoth.Json](fsharp-json.html) comes with the SDK.

## Use a type provider

A type provider is a plug-in for the F# compiler. While your program compiles, it reads something, such as an HTML page or
a CSV file, and creates types for it.

The provider itself runs on .NET, inside the compiler, and that works here as in any F# project. The difficulty is
what comes after. The types it creates call a small runtime library of the provider, and that library becomes part of
your program, so it must work in zero mode. Most providers don't have such a library yet.

If the provider's package has one, name the package in a `<PackageReference>`, and there is nothing more to do. The rest
of this section is for people who want to change a provider so that it works.

### What a provider's package needs

**A runtime library for zero03.** ([zero03](../../concepts/glossary.html#zero03) is the target framework of a zero
project.) Build it with ZeroCSharp.Sdk from the same source files, and put it in `lib/zero03/`, next to
`lib/net10.0/`. It can use only what zero mode has. The design-time assembly, which is the part that runs in the
compiler, stays in `typeproviders/fsharp41/netstandard2.0/`. The compiler finds it from either folder.

**Two changes in `ProvidedTypes.fs`.** Most providers are written with
[FSharp.TypeProviders.SDK](https://github.com/fsprojects/FSharp.TypeProviders.SDK) and contain a copy of this file. Two
things in it don't fit zero03:

- It finds assemblies by their file name. In zero mode the core library is in a file named `System.Runtime.dll`, but the
  assembly in that file is called `System.Private.CoreLib`. So the code must also look for the assembly's name.
- It looks up a fixed list of FSharp.Core operators. The FSharp.Core of zero mode doesn't have all of them. `GetArray2D`
  and the others for multidimensional arrays are missing. The code must skip the ones it can't find.

This was tried with HtmlTypeProvider. With both changes, its types built and ran on macOS and Linux. The SDK's own tests
don't build a type provider yet, so another provider may need something else that zero mode doesn't have.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The example is the SDK test project `sdk/test/fixtures/fs-with-libs`.
