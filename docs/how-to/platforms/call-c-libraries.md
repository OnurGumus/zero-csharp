---
title: Call C libraries
index: 14
---

# Call C libraries

Much useful code is written in C: the functions of the operating system, SQLite, image and sound
libraries. You can call it from C# and F# with `[DllImport]`, the same attribute as in .NET.

Two things differ from .NET, and both have the same cause: your program is a native program, like
one written in C.

- **The library is connected when you build**, not when the program runs. The step that joins
  your program with a library is called linking. So the project file has to name every library
  except C's own.
- **Nothing is converted on the way.** .NET turns a `string` into the bytes that C expects. That
  is called marshalling, and there is none here. You pass numbers and addresses, exactly as C
  sees them.

This page first calls a function of the standard C library, and then a library of your own.

## Call a function of the C library

This program prints a line with C's function `puts`:

```csharp no-sample
using System.Runtime.InteropServices;

static class Program
{
    [DllImport("libc")]
    static unsafe extern int puts(byte* text);

    static void Main()
    {
        unsafe
        {
            // SAFETY: a u8 literal has a zero byte after its text.
            fixed (byte* text = "Hello from C!"u8)
                puts(text);
        }
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program: built and run by hand"
#nowarn "9" // this file gives C the address of some bytes

open System.Runtime.InteropServices
open Microsoft.FSharp.NativeInterop

[<DllImport("libc")>]
extern int puts(nativeint text)

let say (text: byte[]) =
    use bytes = fixed text
    puts (NativePtr.toNativeInt bytes) |> ignore

// "..."B is the text as bytes, and \000 is the zero byte.
say "Hello from C!\000"B
```

```text
Hello from C!
```

`[DllImport("libc")]` says that the function is in the C library. `libc`, and `libm.so.6` with
C's math functions, are always connected, so you don't name them in the project file.

`puts` takes the address of some text. In C, text is a row of bytes that ends with a byte 0, and
`puts` reads until it finds that byte.

<div class="lang-text" data-lang="csharp">

`"..."u8` gives you such bytes, with the 0 after them. `fixed` gives their address, as a `byte*`.
The compiler can't check what C does with an address, so the call has to be inside `unsafe`. That
is also what `unsafe` in the declaration says. For a function that can't do any harm, such as one
that takes only numbers, write `safe extern` instead, and call it like any method. You have to
write one of the two ([the memory safety rules](../../concepts/safety-rules.html)).

</div>

<div class="lang-text" data-lang="fsharp">

`"..."B` gives you the bytes, and `\000` adds the 0. `fixed` gives their address, and works only
inside a function, which is why there is a function `say`. The compiler can't check what C does
with an address and warns about it. `#nowarn "9"` says that this file does it on purpose.

</div>

### Pass a string that you have in a variable

Turn the string into bytes yourself, and add the 0. This method goes into the program above. It also needs
`using System;` and `using System.Text;`:

```csharp no-sample
static void Say(string text)
{
    // Room for 255 bytes of text and the zero.
    Span<byte> bytes = stackalloc byte[256];
    int length = Encoding.UTF8.GetBytes(text, bytes[..255]);
    bytes[length] = 0;
    unsafe
    {
        // SAFETY: a zero byte ends the text, and puts only reads it.
        fixed (byte* start = bytes)
            puts(start);
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program: built and run by hand"
// Also needs: open System and open System.Text
let sayText (text: string) =
    // Room for 255 bytes of text and the zero.
    let start = NativePtr.stackalloc<byte> 256
    let bytes = Span<byte>(NativePtr.toVoidPtr start, 256)
    let length = Encoding.UTF8.GetBytes(text, bytes.Slice(0, 255))
    bytes[length] <- 0uy
    puts (NativePtr.toNativeInt start) |> ignore
```

`stackalloc` makes a small buffer that disappears when the method returns. So you can call the method as often as you like,
and 100 calls left 0 bytes behind. In .NET you might write `Encoding.UTF8.GetBytes(text + "\0")`. That creates a string and an
array on every call. A native Zero program has no garbage collector, so they would stay in memory until the program ends, 59
bytes for the text `Zoë`.

A text of more than 255 bytes stops the program with an `ArgumentException`. For texts of any length, use an array, and free it
with an [object scope](../memory/run-dotnet-code-in-an-arena.html).

### If the lines come in the wrong order

C collects its output in a buffer of its own. When the output goes to a file or another program
instead of a terminal, a line from `puts` can appear after lines that `Console.WriteLine` printed
later.

<a id="link-a-library"></a>

## Call a library of your own

For any library but C's own, name it in the project file. This example has a library with one
function. Put it in `native/adder.c`:

```c
int adder_add(int a, int b) { return a + b; }
```

Compile it into a library file. The name of the file has to be `lib`, then the name of the
library, then the ending that your system uses:

```bash
cc -shared -fPIC -o native/libadder.so native/adder.c     # Linux
cc -shared -o native/libadder.dylib native/adder.c        # macOS
```

In the project file, `ZeroLinkLibrary` names the library, without `lib` and the ending.
`ZeroLibraryPath` says which folder it is in:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <ZeroLibraryPath>native</ZeroLibraryPath>
  </PropertyGroup>
  <ItemGroup>
    <ZeroLinkLibrary Include="adder" />
  </ItemGroup>
</Project>
```

(An F# project also has its `<Compile Include="Program.fs" />` line.) Now the program can use the
same name in `[DllImport]`. `EntryPoint` is the function's name in C, so that you can give it
another one here:

```csharp no-sample
using System;
using System.Runtime.InteropServices;

static class Program
{
    [DllImport("adder", EntryPoint = "adder_add")]
    static safe extern int Add(int a, int b);

    static void Main() => Console.WriteLine($"2 + 3 = {Add(2, 3)}");
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program: built and run by hand"
open System.Runtime.InteropServices

[<DllImport("adder", EntryPoint = "adder_add")>]
extern int add(int a, int b)

printfn "2 + 3 = %d" (add(2, 3))
```

```text
2 + 3 = 5
```

For a library that is installed on the system, leave out `ZeroLibraryPath`. On Linux and macOS
the build looks in the [usual folders](#where-the-build-looks-for-a-library) by itself.

### The library has to be there when the program starts

`libadder` is a shared library, a file of its own that the system loads when it starts your
program. If the system can't find it, the program doesn't start. On macOS the message is
`Library not loaded`.

| The library | What to do |
|---|---|
| Is installed on the system | Nothing, but it has to be installed on every machine that runs the program |
| Is your own, on Linux | Set the environment variable `LD_LIBRARY_PATH` to its folder |
| Is your own, on macOS | Set `DYLD_LIBRARY_PATH` to its folder |
| Is your own, on Windows | Put the `.dll` next to the program. `RuntimeFile` [does that for you](#name-a-file-or-only-one-target) |

If you have the C source code, you can avoid this. Add the source file to the project, and it
becomes part of your program ([Add C or assembly to a project](../libraries/write-c-and-assembly.html)).

## Where the build looks for a library

The build looks first in the folders of `ZeroLibraryPath`, which you separate with `;`. If the
program is for the machine that you build on, it then looks in the usual folders of the system:

| Target | File, for `Include="adder"` | Folders after `ZeroLibraryPath` |
|---|---|---|
| Linux, built on Linux | `libadder.so` | `/usr/local/lib`, `/usr/lib/<architecture>-linux-gnu`, `/usr/lib64`, `/usr/lib` |
| macOS, built on a Mac | `libadder.tbd` or `libadder.dylib` | `/opt/homebrew/lib` (Homebrew's), `/usr/local/lib` |
| Windows, UEFI | `adder.lib` | none |
| [Static Linux](build-a-static-linux-program.html) | `libadder.a` | none |
| iOS simulator | `libadder.tbd` or `libadder.dylib` | none |
| Android | `libadder.so` | none |

A `.tbd` file is Apple's text file that lists the functions of a library. It is enough for
building.

### Build for another machine

When you build on one system for another, only `ZeroLibraryPath` is searched, because your own
system's library is of no use there. Copy the library's file from the other system into a folder,
and name the folder:

```bash
dotnet build -p:ZeroTarget=linux-x64 -p:ZeroLibraryPath=libs/linux-x64
```

### Name a file, or only one target

`ZeroLinkLibrary` can take more information:

```xml
<ItemGroup>
  <!-- A file instead of a name. DllImport is the name that the C# code uses. -->
  <ZeroLinkLibrary Include="native/libadder.so" DllImport="adder" />

  <!-- Only for Windows, with a file to copy next to the program. -->
  <ZeroLinkLibrary Include="native/win-x64/adder.lib" DllImport="adder"
                   ZeroTarget="win-x64" RuntimeFile="native/win-x64/adder.dll" />
</ItemGroup>
```

A project or a NuGet package that uses your project gets these items too, so its programs link
with the library as well.

<a id="dllimport-and-libraryimport"></a>

## Types that you can pass

What the method takes and returns is what C sees. These types work:

- numbers, such as `int`, `nuint` and `double`, but not `bool` and `char`;
- enums;
- pointers, such as `byte*`;
- function pointers, `delegate* unmanaged<...>`, for a function that C calls back;
- structs made of these.

For the others, pass one of these instead:

| Instead of | Pass |
|---|---|
| `string` | `byte*`, the address of the text's bytes, with a 0 at the end |
| `bool` | `byte`, which is 0 or 1, for a C `bool` |
| an array or a span | its address, and its length as a number |
| `ref int` | `int*` |
| C's `long` | [`CLong`](../../concepts/what-works.html#operatingsystem-and-clong), because its size differs between systems |

.NET's newer attribute `[LibraryImport]` works too. As in .NET, the method is `static partial`,
in a type that is `partial`:

<!-- sample: sdk/test/fixtures/libraryimport/Program.cs imports -->
```csharp
[LibraryImport("libc", EntryPoint = "abs")]
[UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
public static partial int Abs(int value);

[LibraryImport("libc")]
internal static safe partial nuint strlen(byte* s);
```

A `[LibraryImport]` method marked neither `safe` nor `unsafe` is safe to call, as in .NET. The
reason to prefer it is its errors: they say which parameter can't be passed. `[DllImport]` with a
wrong type fails later, with the message in the next section.

## Errors

**`Expected type 'Internal.Runtime.CompilerHelpers.InteropHelpers' not found in module 'System.Private.CoreLib'`.**
This message comes from the compiler and doesn't name the cause. There are two:

- A `[DllImport]` names a library that isn't in the project file. Add a `ZeroLinkLibrary` item
  with exactly the same name.
- A `[DllImport]` method takes or returns a type that would need a conversion, such as `string`.
  Use the types above. To find the method, change `[DllImport]` to `[LibraryImport]`, which names
  it.

**`undefined symbol: _adder_add`.** The library was found, but it has no function with that name.
Look for a spelling mistake in the method's name or its `EntryPoint`. (On macOS the message puts
a `_` before the name.)

**`error ZERO010: The C library 'adder' (ZeroLinkLibrary) wasn't found`.** The file isn't in the
folders that the message lists. Install the library, or add its folder to `ZeroLibraryPath`.

**`error ZERO013`** is about a `[LibraryImport]` method, and says what to pass instead:

```text
error ZERO013: 'Program.Add(string, int)': parameter 'a' is string:
pass a byte* (UTF-8) or ushort* (UTF-16)
```

You get it for `string`, `bool` and `ref`, for `[MarshalAs]`, and for `SetLastError`.

**`error ZERO012`** is about the method itself. It is generic, or the type around it isn't
`partial`.

**`error CS9389: 'extern' member must be marked 'unsafe' or 'safe'`.** Write one of the two words
before `extern`.

## Differences between targets

### A macOS function that the build doesn't know

A macOS program can be built on any machine, because the SDK brings a list of macOS's C functions
(`libSystem.tbd`). The list has the functions that programs commonly use, but not all. For one
that is missing, the build stops with `undefined symbol: _name`. Write a small list of your own,
`more-libc.tbd`, with the missing functions after `symbols:`. Each name starts with an extra `_`:

```yaml
--- !tapi-tbd
tbd-version:     4
targets:         [ arm64-macos ]
install-name:    '/usr/lib/libSystem.B.dylib'
exports:
  - targets:     [ arm64-macos ]
    symbols:     [ _getline, _wcslen ]
...
```

Then add the file to the project:

```xml
<ItemGroup>
  <ZeroNativeInput Include="more-libc.tbd" />
</ItemGroup>
```

<a id="on-the-other-targets"></a>

### Targets with no operating system

UEFI, DOS, the Commodore 64 and the microcontrollers have no C library of their own. There you
can call only the few C functions that this library brings for them, and on the microcontrollers
also those of picolibc, a small C library. `ZeroLinkLibrary` has no effect on WebAssembly, DOS,
the C64 and the microcontrollers. To use C code on any of these, add its source to the project
([Add C or assembly to a project](../libraries/write-c-and-assembly.html)).

## More about C

- [Write bindings for a C library](write-bindings.html): wrap a whole library, with its structs
  and handles, in C# classes, and share it as a package.
- [Build a native library](../libraries/build-a-native-library.html): the other direction, where
  C calls your C# code.
- [SDK properties](../../concepts/sdk-properties.html#c-libraries): the properties for C
  libraries.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

The C functions that each target's runtime defines are in `efi/` (UEFI), `dos/runtime.c` (DOS),
`c64/runtime.c` (the C64, as `cs_<name>`) and `arm/runtime.c` (the microcontrollers). The SDK's
tests of this page are the `libraryimport` and `linklib-app` fixtures in `sdk/test/fixtures/`.
