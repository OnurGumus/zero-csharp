---
title: Use libraries and C code in F#
index: 7
---

# Use libraries and C code in F#

An F# program can [use libraries](#use-libraries-in-f) written in C# or F#, and it can
[work with C code](#use-f-with-c-code) in both directions: call C, or be called from it.

## Use libraries in F#

An F# program can use code from other projects and from packages. This part shows which ones work in a
[zero project](../reference/glossary.html#zero-mode), how to refer to them, and what an F# type provider
needs.

<a id="use-libraries"></a>

### Use a library made for zero mode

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
[Create a library](../guides/libraries/create-a-library.html) shows how to make one and pack it. To start an F# library, use
`dotnet new zerolib -lang F# -o Shapes`.

### Ordinary NuGet packages

A package made for .NET doesn't work. It was compiled against .NET's own libraries and expects the .NET runtime, and a
zero program has neither. NuGet notices this when it restores the project, and stops with error NU1202.

For common tasks there are [optional libraries](../guides/packages/optional-libraries.html) made for zero mode, such as HTTP,
logging and databases. For JSON, [Thoth.Json](fsharp-json.html) comes with the SDK.

### Use a type provider

A type provider is a plug-in for the F# compiler. While your program compiles, it reads something, such as an HTML page or
a CSV file, and creates types for it.

The provider itself runs on .NET, inside the compiler, and that works here as in any F# project. The difficulty is
what comes after. The types it creates call a small runtime library of the provider, and that library becomes part of
your program, so it must work in zero mode. Most providers don't have such a library yet.

If the provider's package has one, name the package in a `<PackageReference>`, and there is nothing more to do. The rest
of this section is for people who want to change a provider so that it works.

#### What a provider's package needs

**A runtime library for zero03.** ([zero03](../reference/glossary.html#zero03) is the target framework of a zero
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

## Use F# with C code

This part covers both directions. First you build an F# library that a C program can call. Then you call a C
function from F#, in a way that still works on targets where the C file isn't there.

<a id="build-a-native-library"></a>

### Let other languages call your F#

A native library is a `.dll` file on Windows, a `.so` on Linux and a `.dylib` on macOS, with functions that any
language can call. Set two properties in the project file:

```xml
<PropertyGroup>
  <OutputType>Library</OutputType>
  <NativeLib>Shared</NativeLib>
</PropertyGroup>
```

Then mark each function that others may call with `[<UnmanagedCallersOnly>]`. `EntryPoint` is the name they call it by.
The function must be public and in a module:

<!-- sample: sdk/test/fixtures/fsnativelib/Exports.fs exports -->
```fsharp no-check reason="part of a module: the SDK tests build the library and call it"
[<UnmanagedCallersOnly(EntryPoint = "nl_add")>]
let add (a: int) (b: int) = a + b

[<UnmanagedCallersOnly(EntryPoint = "nl_mul_long")>]
let mulLong (a: int64) (b: int64) = a * b

[<UnmanagedCallersOnly(EntryPoint = "nl_scale")>]
let scale (x: float) (f: float) = x * f

[<UnmanagedCallersOnly(EntryPoint = "nl_sum")>]
let sum (values: nativeptr<int>) (count: int) : int64 =
    let mutable total = 0L
    for i in 0 .. count - 1 do
        total <- total + int64 (NativePtr.get values i)
    total
```

A C program can now call `nl_add(2, 3)` and get 5. The last function takes an array. C passes an array as a pointer to
its first item together with a count, so `sum` has two parameters. `nativeptr<int>` is F#'s type for such a pointer.

[Build a native library](../guides/libraries/build-a-native-library.html) shows the rest: where the file is, how to call it from
C and from .NET, and the differences between systems.

#### Which types you can use

C must know the exact layout of everything you pass. Numbers, pointers and structs of those are fine. In F#, such a
struct is a `[<Struct>]` type with `val mutable` fields:

<!-- sample: sdk/test/fixtures/fsnativelib/Exports.fs point -->
```fsharp
[<Struct>]
type Point =
    val mutable X: int
    val mutable Y: int
```

`bool` and `char` can't be used. Pass a flag as an `int`, and text as a pointer and a length.

If the build can't export a function, it stops with error ZERO005 and names the function. For a private one it says:

```text
error ZERO005: The export <entry point> (<function>) isn't public: exported
functions and the modules around them must be public.
```

You get ZERO005 for a generic function and for one with a `bool` too.

<a id="call-a-native-source"></a>

### Leave out a C file on some targets

A zero project can contain [C or assembly files](../guides/libraries/write-c-and-assembly.html), which F# calls through
`[<DllImport>]`. Suppose `answer.c` exists only for some of your targets. On the others the program should use an F#
fallback, and it must not contain the call at all, since there is nothing to link it to.

In the project file, give the C file a feature name:

```xml
<ItemGroup>
  <ZeroNativeSource Include="answer.c" Feature="Fixture.Answer"
                    Condition="'$(ZeroTarget)' == 'c64'" />
</ItemGroup>
```

In F#, declare a property with the same name. The build turns it into `true` when the C file is in the project, and it
stays `false` when it isn't:

<!-- sample: sdk/test/fixtures/fsnativefeature/Program.fs switch -->
```fsharp
open System.Diagnostics.CodeAnalysis

type Native =
    [<FeatureSwitchDefinition("Fixture.Answer")>]
    static member HasAnswer
        with [<NoCompilerInlining>] get () = false
```

Then check it before the call:

```fsharp no-sample no-check reason="part of the fsnativefeature test project"
[<DllImport("libc", EntryPoint = "zn_answer")>]
extern int answer()

let value = if Native.HasAnswer then answer() else 42
```

Where the C file is missing, the native compiler sees `if false`, and removes the call together with the import.

#### Why `NoCompilerInlining` is there

Your program is compiled twice: first by the F# compiler, then by the native compiler, which knows whether the C file
is there. The F# compiler likes to copy small functions into their callers. If it copied this one, it would see
`if false then answer() else 42`, reduce that to `42`, and the native compiler could no longer change it.
`[<NoCompilerInlining>]` on `get` stops the first compiler from doing this. If you forget it, the build says:

```text
warning ZERO031: F# can inline the getter for 'Fixture.Answer' before the
native compiler enables it, leaving the fallback in the program. Put
[<NoCompilerInlining>] on the getter.
```

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The example is the SDK test project `sdk/test/fixtures/fs-with-libs`.

The examples are the SDK test projects `fsnativelib` and `fsnativefeature` in `sdk/test/fixtures/`.
