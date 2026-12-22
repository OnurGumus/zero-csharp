---
title: Use F# with C code
index: 10
---

# Use F# with C code

This page covers both directions. First you build an F# library that a C program can call. Then you call a C
function from F#, in a way that still works on targets where the C file isn't there.

<a id="build-a-native-library"></a>

## Let other languages call your F#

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

[Build a native library](../libraries/build-a-native-library.html) shows the rest: where the file is, how to call it from
C and from .NET, and the differences between systems.

### Which types you can use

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

## Leave out a C file on some targets

A zero project can contain [C or assembly files](../libraries/write-c-and-assembly.html), which F# calls through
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

### Why `NoCompilerInlining` is there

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

The examples are the SDK test projects `fsnativelib` and `fsnativefeature` in `sdk/test/fixtures/`.
