---
title: Build a native library
index: 2
---

# Build a native library for .NET or C programs

A **native library** is a file of machine code that other programs load while they run: a `.dll` on
Windows, a `.so` on Linux, a `.dylib` on macOS. Most of them are written in C. With a zero project you can
write one in C# or F#. It has no .NET runtime in it, so a program in C, or in any language that can call
C functions, can use it.

This page makes a library with two functions and calls it from an ordinary .NET program. After that it
shows how to call the same library from C.

If only other zero programs will use your code, you don't need this. Make
[an ordinary library](create-a-library.html) instead.

You need the .NET SDK and the project templates from
[Your first program](../../get-started/install-with-dotnet.html).

## Make the library

```bash
dotnet new zerolib -o MathLib               # C#
dotnet new zerolib -lang F# -o MathLib      # or F#
```

In the project file, add the `NativeLib` line. It is the difference between a native library and an
ordinary one:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.29.1">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <NativeLib>Shared</NativeLib>
  </PropertyGroup>
</Project>
```

<a id="export-functions"></a>

Delete the `Greeter` file of the template, and make a file `Exports.cs` or `Exports.fs` with this code.
(In F#, keep the project's `<Compile Include="..." />` line, with the new name in it.)

```csharp no-sample
using System.Runtime.InteropServices;

public static class Exports
{
    static int s_calls;

    [UnmanagedCallersOnly(EntryPoint = "nl_add")]
    public static int Add(int a, int b) => a + b;

    [UnmanagedCallersOnly(EntryPoint = "nl_count_call")]
    public static int CountCall() => ++s_calls;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
module Exports

open System.Runtime.InteropServices

let mutable private calls = 0

[<UnmanagedCallersOnly(EntryPoint = "nl_add")>]
let add (a: int) (b: int) = a + b

[<UnmanagedCallersOnly(EntryPoint = "nl_count_call")>]
let countCall () =
    calls <- calls + 1
    calls
```

The attribute **exports** the function, which means that other programs can call it. `EntryPoint` is the
name they use. All functions in a C program share one set of names, so begin yours with a prefix, such as
`nl_` here. In C# an exported method must be `static`. In F# it must be a public function in a module.

The second function shows that the library can remember something. It keeps its count between calls, for
as long as the calling program runs.

## Build it

```bash
cd MathLib
dotnet build
```

The library is in `bin/Debug/zero03/native/`. Its name is `MathLib.so`, `MathLib.dylib` or `MathLib.dll`,
depending on your system. (On Windows you will see a second `MathLib.dll`, one folder up. That one is only
used by the build.)

You can also build it for another system, from any machine:

```bash
dotnet build -p:ZeroTarget=win-x64      # .../zero03/win-x64/native/MathLib.dll
dotnet build -p:ZeroTarget=osx-arm64    # .../zero03/osx-arm64/native/MathLib.dylib
dotnet publish                          # copies the library to the publish folder
```

`dotnet run` doesn't work here, because a library can't be started by itself.

<a id="call-it-from.net"></a>

## Call it from .NET

To call a native function, a .NET program needs a declaration of it. You don't have to write these. The
build of the library writes them to `bin/MathLib.Interop.cs`, and to `bin/MathLib.Interop.fs` for F#. Such
declarations are called **bindings**.

Make an ordinary .NET program beside the library, for example with `dotnet new console -o App`, and
change its project file:

<div class="lang-text" data-lang="csharp">

```xml
<PropertyGroup>
  <!-- The bindings need it. -->
  <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
</PropertyGroup>
<ItemGroup>
  <ProjectReference Include="../MathLib/MathLib.csproj"
                    ReferenceOutputAssembly="false"
                    SkipGetTargetFrameworkProperties="true"
                    Targets="ZeroNativeLibraryFiles"
                    OutputItemType="Content" />
  <Compile Include="../MathLib/bin/MathLib.Interop.cs" />
</ItemGroup>
```

</div>

<div class="lang-text" data-lang="fsharp">

```xml
<ItemGroup>
  <ProjectReference Include="../MathLib/MathLib.fsproj"
                    ReferenceOutputAssembly="false"
                    SkipGetTargetFrameworkProperties="true"
                    Targets="ZeroNativeLibraryFiles"
                    OutputItemType="Content" />
</ItemGroup>
<ItemGroup>
  <!-- Before the files that use it. -->
  <Compile Include="../MathLib/bin/MathLib.Interop.fs" />
  <Compile Include="Program.fs" />
</ItemGroup>
```

</div>

The `ProjectReference` builds the library first and copies it beside the program, where .NET looks for
it. The settings on it make that possible:

| Setting | Why it is there |
|---|---|
| `ReferenceOutputAssembly="false"` | The program calls the native library, and must not be compiled against its C# or F# code. |
| `SkipGetTargetFrameworkProperties="true"` | Allows a `net10.0` project to refer to a zero project. |
| `Targets` and `OutputItemType` | Ask the library's build for the native file, and copy that file. |

The bindings put all exported functions in one class, or in F# one module, with the name of the library:

```csharp no-sample
using System;

Console.WriteLine(MathLib.Add(2, 3));
Console.WriteLine(MathLib.CountCall());
Console.WriteLine(MathLib.CountCall());
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="uses the generated bindings"
printfn "%d" (MathLib.add (2, 3))
printfn "%d" (MathLib.countCall ())
printfn "%d" (MathLib.countCall ())
```

`dotnet run` prints:

```text
5
1
2
```

`dotnet publish` copies the library to the publish folder as well.

## What you can pass in a call

Only values that C also has can cross from one side to the other: numbers, pointers, and structs that
contain only those. Strings, arrays, objects and `bool` can't. Pass them like this:

| You want to pass | Use instead |
|---|---|
| a text or an array | a pointer to the first element, and the length as a second argument |
| a `bool` | an `int` or `byte` that is 0 or 1 |
| several values together | a struct |

This part of a larger library has one example of each. `Sum` takes an array, and `Offset` takes and
returns a struct:

<!-- sample: sdk/test/fixtures/nativelib/Exports.cs exports -->
```csharp
public static class Exports
{
    [UnmanagedCallersOnly(EntryPoint = "nl_add")]
    public static int Add(int a, int b) => a + b;

    [UnmanagedCallersOnly(EntryPoint = "nl_mul_long")]
    public static long MulLong(long a, long b) => a * b;

    [UnmanagedCallersOnly(EntryPoint = "nl_scale")]
    public static double Scale(double x, double f) => x * f;

    [UnmanagedCallersOnly(EntryPoint = "nl_sum")]
    public static unsafe long Sum(int* values, int count)
    {
        long sum = 0;
        for (int i = 0; i < count; i++)
        {
            // SAFETY: the caller passes count readable ints.
            unsafe { sum += values[i]; }
        }
        return sum;
    }

    [UnmanagedCallersOnly(EntryPoint = "nl_offset")]
    public static Point Offset(Point p, int d)
        => new Point { X = p.X + d, Y = p.Y + d };
```

<div class="fs-alt"></div>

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

The struct is an ordinary one with public fields:

<!-- sample: sdk/test/fixtures/nativelib/Exports.cs point -->
```csharp
public struct Point
{
    public int X;
    public int Y;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/fsnativelib/Exports.fs point -->
```fsharp
[<Struct>]
type Point =
    val mutable X: int
    val mutable Y: int
```

The bindings contain a copy of the struct, so a .NET program can use it straight away:

<!-- sample: sdk/test/fixtures/nativelib-app/App/Program.cs call -->
```csharp
public static void Main()
{
    Console.WriteLine($"add {MathLib.Add(2, 3)}");
    Point moved = MathLib.Offset(new Point { X = 1, Y = 12 }, 10);
    Console.WriteLine($"offset {moved.X},{moved.Y}");
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/nativelib-fsapp/App/Program.fs fsharp-call -->
```fsharp no-check reason="uses the generated bindings: the SDK tests build and run it"
let mutable point = Point()
point.X <- 1
point.Y <- 12
let moved = MathLib.Offset(point, 10)
printfn "add %d" (MathLib.Add(2, 3))
printfn "offset %d,%d" moved.X moved.Y
```

```text
add 5
offset 11,22
```

If you try to export a method with a `string` parameter, the C# compiler refuses it with `CS8894`. A
`bool` is accepted in C#, but the function is left out of the bindings, with the warning `ZERO008`,
because .NET and C don't agree on its size. In F# it stops the build with `ZERO005`.

## Call it from C

In C you write the declarations yourself. These are the matching types:

| C# | F# | C |
|---|---|---|
| `int`, `uint` | `int`, `uint32` | `int32_t`, `uint32_t` |
| `long`, `ulong` | `int64`, `uint64` | `int64_t`, `uint64_t` |
| `short`, `byte` | `int16`, `byte` | `int16_t`, `uint8_t` |
| `double`, `float` | `float`, `float32` | `double`, `float` |
| `nint` | `nativeint` | `intptr_t` |
| `T*` | `nativeptr<T>` | `T*` |
| a struct of these | a struct of these | a struct with the same fields in the same order |

The easiest way is to name the library when you compile the C program:

```c
#include <stdint.h>
#include <stdio.h>

int32_t nl_add(int32_t a, int32_t b);

int main(void)
{
    printf("%d\n", nl_add(2, 3));
    return 0;
}
```

```bash
cc main.c path/to/MathLib.so -Wl,-rpath,path/to         # Linux
cc main.c path/to/MathLib.dylib -Wl,-rpath,path/to      # macOS
```

`-Wl,-rpath,path/to` stores the folder of the library in the program, so that the system finds the
library when the program starts.

A program can also load the library itself while it runs, and ask for a function by name. Then it can
work without the library, or choose one of several:

```c
#include <dlfcn.h>      /* Windows: LoadLibraryA and GetProcAddress */
#include <stdint.h>
#include <stdio.h>

typedef int32_t (*add_function)(int32_t, int32_t);

int main(void)
{
    void *library = dlopen("./MathLib.so", RTLD_NOW);
    if (library == NULL) {
        printf("%s\n", dlerror());
        return 1;
    }
    add_function add = (add_function)dlsym(library, "nl_add");
    printf("%d\n", add(2, 3));
    return 0;
}
```

Both programs print `5`.

## Mistakes and limits to know about

**An error in the library ends the whole program that called it.** An unhandled exception, or an index
outside an array, stops the process, and the caller can't catch it. Check the arguments, and return an
error code instead of throwing. A `catch` block in the library doesn't help, because it never runs there. If you
call something that can throw, use `Catch.Run`, which returns the exception as a value:
[Handle errors without catch blocks](../../errors/without-catch-blocks.html) shows how.

**Objects that the library makes with `new` are not freed.** There is no garbage collector in the library.
Memory that each call leaves behind adds up in a program that runs for a long time. For work that needs
objects but returns only a number, open a [temporary scope](../../memory/temporary/temporary-scopes.html) in the
exported function, which frees them when the function returns. Never return a pointer to something in
such a scope. If the caller must get a block of memory, agree on who frees it, and how.

**Several threads may call the library at the same time.** Your static fields, collections and arenas
are not protected against that, so use a lock where two calls can meet. Static constructors are safe. The
first thread runs the constructor and the others wait for it, so keep constructors short.

**A native library doesn't share objects with zero programs or other zero libraries.** Each has its own
copy of the library code and its own memory, also when they run in the same process.

**Unloading doesn't give the memory back.** After `dlclose` or `FreeLibrary`, the memory that the library
allocated stays in use.

**Methods with `[ModuleInitializer]` don't run.** In a zero program they run before `Main`, but a library
has no `Main`. The names of enum values and events with several handlers are set up that way too. So in a
library, `Color.Green.ToString()` gives the number `1`, and adding a second handler to an event throws a
`NotSupportedException`.

**A zero program can't refer to a native library with a `ProjectReference`.** The build stops and tells
you to call its exports instead:

```text
error : This project references a native library (NativeLib=Shared): MathLib.
Call a native library through its exports ([DllImport]) from the program that
loads it; remove the ProjectReference.
```

**Only some targets can have one:** `linux-x64`, `linux-arm64`, `win-x64`, `win-arm64` and `osx-arm64`.
For the iOS simulator, Android, UEFI, the C64 and the microcontrollers the build stops with an error.
WebAssembly and DOS have no native libraries of this kind either.

**`dotnet pack` doesn't pack it.** To share a native library, send the file from the `native` folder.

## What is exported, and what isn't

Only methods in the project itself that have the attribute and an `EntryPoint` are exported. These are
not:

- a method with `[UnmanagedCallersOnly]` but no `EntryPoint`;
- a method in another zero library that your project uses, even if it has the attribute and a name. Put the
  exports in the project itself, and let them call the library;
- the functions of zero mode's own library.

## Change the bindings

**Choose the class name.** The class has the name of the library. A library called `My.Native` gives a
class `Native` in the namespace `My`. To choose another name, set `ZeroInteropClass` in the library's
project, for example to `Shapes.Native`. If two exports from different classes have the same name and
parameters, the bindings use their `EntryPoint` names.

**Use `[DllImport]` instead of `[LibraryImport]`.** On .NET 7 and later the C# bindings use
`[LibraryImport]`. .NET then writes the code of each call during the build, which suits
NativeAOT and trimming. It is also why the project needs `AllowUnsafeBlocks`. If you don't want that, define
`ZERO_INTEROP_DLLIMPORT` in the program that uses them. Then you need `AllowUnsafeBlocks` only when an
export takes a pointer:

```xml
<DefineConstants>$(DefineConstants);ZERO_INTEROP_DLLIMPORT</DefineConstants>
```

**Turn them off** with `<ZeroInterop>false</ZeroInterop>` in the library's project.

The bindings support structs with sequential or explicit layout, enums, fixed-size buffers, structs with
a pointer to themselves, and parameters that are function pointers (`delegate* unmanaged`). An export that
uses a struct from another library is left out, with the warning `ZERO008`. It is still exported, so you
can declare it yourself.

F# has no fixed-size buffers and no function-pointer types, so the F# bindings differ in two places:

- A fixed-size buffer becomes a struct of the same size, called for example `Name_BytesBuffer`. Its first
  element is `Element0`. Take the address of that to get a pointer to the elements.
- A function pointer becomes a `nativeint`. Pass the result of `Marshal.GetFunctionPointerForDelegate`, and
  keep the delegate in a variable for as long as the library may call it.

The bindings are written again only when they change, so building the library without changes doesn't
rebuild the program.

<a id="declare-the-exports-yourself"></a>

### Write the declarations yourself

If you have only the library file, and not its project, write the declarations in the .NET program. Use
the same types as in the library:

```csharp no-sample
using System;
using System.Runtime.InteropServices;

Console.WriteLine(Native.nl_add(2, 3));

public static class Native
{
    [DllImport("MathLib")]
    public static extern int nl_add(int a, int b);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="an ordinary .NET program beside the library"
open System.Runtime.InteropServices

[<DllImport("MathLib")>]
extern int nl_add(int a, int b)

printfn "%d" (nl_add (2, 3))
```

A struct needs a declaration too, with the same fields in the same order and
`[StructLayout(LayoutKind.Sequential)]` on it.

.NET looks beside the program for a file with this name: `MathLib.so` or `libMathLib.so`, and
`.dylib` or `.dll` on the other systems. If the library is somewhere else, give .NET the path with
`NativeLibrary.SetDllImportResolver`.
