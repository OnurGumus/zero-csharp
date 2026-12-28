---
title: Call C functions and libraries
index: 3
---

# Call C functions and libraries

Your program is a native program, so it can call C without anything in between. This page goes from small to large:

1. [Call one function](#call-a-c-function) that every system has.
2. [Use a whole C library](#call-c-libraries), your own or one that is installed.
3. [Write bindings](#write-bindings-for-a-c-library): wrap a library in C# methods and share it as a package.

To add C source code to your project instead, see [Add C or assembly to a project](write-c-and-assembly.html).

## Call a C function

Every operating system comes with a C library: functions for printing, files, memory and so on. This
page shows how to call one of them from C# or F#. The example is `puts`, which prints a line of text.
You would normally use `Console.WriteLine` for that, but `puts` is short and shows everything you
need to call the others.

You need a project on Linux or macOS. If you have none, make one with
[Your first program](../../get-started/install-with-dotnet.html).

### Call puts

Replace `Program.cs` or `Program.fs` with this program:

<!-- sample: samples/Minimal.cs file -->
```csharp
// Example: Minimal zero-mode "Hello World" (~11 KB, no .NET runtime).
// Build: ./build.sh Minimal
//
// Under the updated memory safety rules, creating a pointer (stackalloc) is
// safe; only the call that reads through it needs an unsafe block.

using System.Runtime.InteropServices;

namespace MinimalSample;

public static class Program
{
    [DllImport("libc")]
    static unsafe extern int puts(byte* s);

    public static int Main()
    {
        byte* msg = stackalloc byte[] {
            (byte)'H', (byte)'e', (byte)'l', (byte)'l', (byte)'o',
            (byte)' ', (byte)'f', (byte)'r', (byte)'o', (byte)'m',
            (byte)' ', (byte)'z', (byte)'e', (byte)'r', (byte)'o',
            (byte)'-', (byte)'m', (byte)'o', (byte)'d', (byte)'e', (byte)'!', 0
        };
        unsafe { puts(msg); } // SAFETY: msg is NUL-terminated.
        return 0;
    }
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Minimal.fs file -->
```fsharp no-check reason="a zero program: the SDK tests build and run it"
// Example: Minimal zero-mode "Hello World" in F#: the C library's puts, called
// directly. Minimal.cs is the same program in C#. The SDK's tests
// (fsharp_doc_samples) build it as an F# zero project's Program.fs.
#nowarn "9" // a native pointer: the call below reads through it

open System.Runtime.InteropServices
open Microsoft.FSharp.NativeInterop

[<DllImport("libc")>]
extern int puts(nativeint s)

// puts reads up to the 0 that ends the text.
let say (text: byte[]) =
    use bytes = fixed text
    puts (NativePtr.toNativeInt bytes) |> ignore

// "..."B is the text's bytes.
say "Hello from zero-mode!\000"B
```

Run it with `dotnet run`. It prints:

```text
Hello from zero-mode!
```

### Declare the function

`puts` is written in C, so the compiler doesn't know what it looks like. You have to say it. In a C
manual the function is described like this:

```c
int puts(const char *s);
```

It takes the address of a text and returns an `int`. The declaration in the program says the same:

<div class="lang-text" data-lang="csharp">

- `[DllImport("libc")]` says that the function is in the C library.
- `extern` means that the body is somewhere else.
- `byte*` is a **pointer**: the address of a byte in memory. A `char` in C is one byte, so C's
  `char *` is `byte*` here. C#'s own `char` has two bytes and would not fit.
- `unsafe` says that a wrong argument can make this function read memory it shouldn't. The compiler
  can't check a pointer, so whoever calls the function has to.

</div>

<div class="lang-text" data-lang="fsharp">

- `[<DllImport("libc")>]` says that the function is in the C library.
- `extern` means that the body is somewhere else. After it, F# writes the return type first, as C does.
- `nativeint` is an integer large enough to hold an address in memory. C's `char *` is such an
  address.

</div>

The name must be exactly the C name. If you write `putz`, the C# or F# compiler accepts it, because
it can't look inside a C library. The build stops one step later, when the parts of the program are
put together:

```text
error : lld: error: undefined symbol: _putz
```

"Undefined symbol" means that no library in the build has a function with this name. (On macOS the
message adds an underscore in front, on Linux it doesn't.)

### Make a text that C understands

A C# or F# string knows its own length and has two bytes for each character. C knows neither. A C
function gets only the address of the first byte, and reads on until it finds a byte with the value
zero:

```text
 address passed to puts
 |
 v
 'H' 'e' 'l' 'l' 'o' ... 'm' 'o' 'd' 'e' '!'  0
                                              ^ puts stops here
```

The zero at the end is therefore your job. If you forget it, `puts` goes on and prints whatever comes
next in memory, until it finds a zero by chance or the program crashes.

<div class="lang-text" data-lang="csharp">

The program makes the bytes with `stackalloc`, which gives it a small piece of memory that belongs to
the method and is given back when the method returns. The last value in the list is the `0`.

There is a shorter way. A text with `u8` after it is made of bytes, and `fixed` gives you its
address. The `\0` is the zero:

```csharp no-sample
fixed (byte* msg = "Hello from zero-mode!\0"u8)
{
    unsafe { puts(msg); } // SAFETY: msg is NUL-terminated.
}
```

### Mark the call as unsafe

The call stands in an `unsafe` block, because `puts` was declared `unsafe`. Without the block the
compiler refuses it:

```text
error CS9362: 'Program.puts(byte*)' must be used in an unsafe context because
it is marked as 'unsafe'
```

The block changes nothing in how the program runs. It shows a reader where a mistake could damage
memory, and the comment that starts with `SAFETY:` says why this call is right. "NUL" is the name of
the zero byte. [The memory safety rules](../../memory/safety-rules.html) has more about this.

</div>

<div class="lang-text" data-lang="fsharp">

In F#, `"..."B` makes an array of bytes from the text, and `\000` is the zero. `fixed` gives the
address of the array's first byte. F# allows `use ... = fixed ...` only inside a function, which is
why the program has the function `say`.

F# has no `unsafe` block. Instead, the compiler warns when code reads through a pointer, and
`#nowarn "9"` at the top of the file says that you do it on purpose.

</div>

### Why this works without extra files

In .NET, `[DllImport]` looks for the library when the program calls the function for the first time,
and helper code converts the arguments. A zero program is a native program, like one written in C.
The function is connected at build time, and the arguments go to C exactly as you wrote them. That is
also why you can't pass a `string` here: nothing would convert it.

It keeps programs small, too. The smallest sample of the project calls `puts` to print `Hi`, and is
6 KB on Linux x64.

## Call C libraries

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

This part first calls a function of the standard C library, and then a library of your own.

### Call a function of the C library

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
write one of the two ([the memory safety rules](../../memory/safety-rules.html)).

</div>

<div class="lang-text" data-lang="fsharp">

`"..."B` gives you the bytes, and `\000` adds the 0. `fixed` gives their address, and works only
inside a function, which is why there is a function `say`. The compiler can't check what C does
with an address and warns about it. `#nowarn "9"` says that this file does it on purpose.

</div>

#### Pass a string that you have in a variable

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
with an [object scope](../../memory/arenas/run-dotnet-code-in-an-arena.html).

#### If the lines come in the wrong order

C collects its output in a buffer of its own. When the output goes to a file or another program
instead of a terminal, a line from `puts` can appear after lines that `Console.WriteLine` printed
later.

<a id="link-a-library"></a>

### Call a library of your own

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
<Project Sdk="ZeroCSharp.Sdk/0.29.0">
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

#### The library has to be there when the program starts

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
becomes part of your program ([Add C or assembly to a project](write-c-and-assembly.html)).

### Where the build looks for a library

The build looks first in the folders of `ZeroLibraryPath`, which you separate with `;`. If the
program is for the machine that you build on, it then looks in the usual folders of the system:

| Target | File, for `Include="adder"` | Folders after `ZeroLibraryPath` |
|---|---|---|
| Linux, built on Linux | `libadder.so` | `/usr/local/lib`, `/usr/lib/<architecture>-linux-gnu`, `/usr/lib64`, `/usr/lib` |
| macOS, built on a Mac | `libadder.tbd` or `libadder.dylib` | `/opt/homebrew/lib` (Homebrew's), `/usr/local/lib` |
| Windows, UEFI | `adder.lib` | none |
| [Static Linux](../../platforms/build-for-another-target.html#build-a-static-linux-program) | `libadder.a` | none |
| iOS simulator | `libadder.tbd` or `libadder.dylib` | none |
| Android | `libadder.so` | none |

A `.tbd` file is Apple's text file that lists the functions of a library. It is enough for
building.

#### Build for another machine

When you build on one system for another, only `ZeroLibraryPath` is searched, because your own
system's library is of no use there. Copy the library's file from the other system into a folder,
and name the folder:

```bash
dotnet build -p:ZeroTarget=linux-x64 -p:ZeroLibraryPath=libs/linux-x64
```

#### Name a file, or only one target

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

### Types that you can pass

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
| C's `long` | [`CLong`](../../from-dotnet/what-works.html#operatingsystem-and-clong), because its size differs between systems |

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

### Errors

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

### Differences between targets

#### A macOS function that the build doesn't know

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

#### Targets with no operating system

UEFI, DOS, the Commodore 64 and the microcontrollers have no C library of their own. There you
can call only the few C functions that this library brings for them, and on the microcontrollers
also those of picolibc, a small C library. `ZeroLinkLibrary` has no effect on WebAssembly, DOS,
the C64 and the microcontrollers. To use C code on any of these, add its source to the project
([Add C or assembly to a project](write-c-and-assembly.html)).

### More about C

- [Build a native library](build-a-native-library.html): the other direction, where
  C calls your C# code.
- [SDK properties](../../reference/sdk-properties.html#c-libraries): the properties for C
  libraries.

## Write bindings for a C library

A **binding** is a C# library that makes a C library easy to use. The people who call it write
ordinary C#, with `bool`, spans and methods, and the binding turns that into what C expects.

This part shows how to write one, with parts of a real binding as examples: the package
`ZeroCSharp.SDL3`, which opens windows and draws in them with the C library SDL 3 ([Make a game
window](make-a-game-window.html) uses it). At the end you will know how to declare the functions,
how to describe C's handles and structs, and how to put the binding in a NuGet package.

<a id="the-imports"></a>

### Wrap a function that takes numbers

In C, the function that starts SDL is `bool SDL_Init(SDL_InitFlags flags)`. A C `bool` is one
byte, and C# doesn't convert it, so the import returns a `byte`. `Lib` is a constant with the
name of the library, `"SDL3"`:

<!-- sample: sdk/ZeroCSharp.SDL3/SDL.cs imports -->
```csharp
[DllImport(Lib)] static safe extern byte SDL_Init(InitFlags flags);
```

The import is private. The public method next to it returns a real C# `bool`:

<!-- sample: sdk/ZeroCSharp.SDL3/SDL.cs wrappers -->
```csharp
public static bool Init(InitFlags flags) => SDL_Init(flags) != 0;
```

`safe extern` says that calling this function can't damage the program's memory, so the caller
needs no `unsafe`. That is right for a function that takes and returns only numbers.

### Wrap a function that takes a pointer

C functions often take the address of a struct. `SDL_RenderFillRect` reads the rectangle that it
should draw from such an address. The function reads memory, so it is `unsafe`:

<!-- sample: sdk/ZeroCSharp.SDL3/SDL.cs imports-pointer -->
```csharp
[DllImport(Lib)]
static unsafe extern byte SDL_RenderFillRect(Renderer renderer, FRect* rect);
```

The public method takes the rectangle as an ordinary value and passes its address:

<!-- sample: sdk/ZeroCSharp.SDL3/SDL.cs wrapper-pointer -->
```csharp
public static bool RenderFillRect(Renderer renderer, FRect rect)
{
    unsafe
    {
        // SAFETY: rect is a local; SDL reads it during the call.
        return SDL_RenderFillRect(renderer, &rect) != 0;
    }
}
```

This is right because SDL uses the address only during the call. `rect` is a local variable, and
it is gone when the method returns. If a C function keeps the address for later, you have to give
it memory that lives long enough, such as a block from
[`NativeMemory`](../../memory/collections/free-memory-yourself.html).

### Give each handle a type

Many C libraries give you a pointer to something that only they look into, such as `SDL_Window*`.
You keep it and give it back with each call. That is called a handle. Make a struct for it, with
the pointer as its only field:

```csharp no-sample
public readonly struct Window
{
    readonly nint _handle;
    public bool IsNull => _handle == 0;
}
```

C sees the same thing as before, because a struct with one pointer is passed like the pointer. In
C#, the compiler now stops you if you pass a window where a renderer is expected. `IsNull` lets
the caller see that creating the window failed.

### Describe a struct

For a C struct, declare a C# struct with the same fields in the same order. Use only numbers,
pointers, enums and other such structs. For a one-byte C `bool` use `byte`, and for a two-byte
character use `ushort`. A field of type `bool` or `char` can change the struct's layout when it
is passed to C.

#### A union

A C **union** keeps several values in the same place, and only one of them is used at a time.
`SDL_Event` is one: for a key press it holds a key code, and for a mouse click a button, at the
same position. In C#, give each field its position in bytes. Fields that share a position are
marked `safe`:

```csharp no-sample
[StructLayout(LayoutKind.Explicit, Size = 128)]
public struct Event
{
    [FieldOffset(0)] safe uint _type;       // which kind of event
    [FieldOffset(24)] safe uint _scancode;  // a key event's key
    [FieldOffset(24)] safe byte _button;    // a mouse event's button
    // ...
}
```

.NET 11 has a second way, which also works: `[ExtendedLayout(ExtendedLayoutKind.CStruct)]` for a
struct, and `CUnion` for a union. Then you don't write the positions. The struct can't be
generic, all its fields have to be in one declaration, and the rules for the field types above
hold. If the compiler for a target can't lay out such a struct, the build stops with error
`ZERO022`, which names it. A struct that the program doesn't use causes no error.

#### Check the size

A wrong field shifts all the fields after it, and the program then reads nonsense. So compare the
size and the positions with what C says (`sizeof` and `offsetof`):

```csharp no-sample
Console.WriteLine(Marshal.SizeOf<Event>());   // 128
```

`Marshal.OffsetOf<T>("Field")` gives the position of a field. Both are worked out when you build.
So put the check in the project that declares the struct, and write the type and the field's name
directly in the call, as here. The struct can't be generic. For a struct with a `bool` or `char`
field, or one with `[MarshalAs]`, the build stops with error `ZERO033`.

Some sizes depend on the target:

| Type | Size |
|---|---|
| A pointer, `nint` | 8 bytes on 64-bit targets, 4 on WebAssembly and other 32-bit ones |
| `CLong`, `CULong` (C's `long`) | 4 bytes on Windows and UEFI, 8 on 64-bit Linux and macOS |

`Marshal.SizeOf<bool>()` is 4 and `Marshal.SizeOf<char>()` is 1, as in .NET. These are the sizes
that .NET would convert them to. For the size that your program really uses, call
`Unsafe.SizeOf<T>()`.

<a id="linking-zerolinklibrary"></a>

### Name the C library in the project

The binding is a library project, with a `ZeroLinkLibrary` item for the C library:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.29.0">
  <PropertyGroup>
    <OutputType>Library</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <ZeroLinkLibrary Include="SDL3" />
  </ItemGroup>
</Project>
```

A program that uses the binding gets this item too, through a `ProjectReference` or a
`PackageReference`. So its author doesn't have to name SDL again. They do need SDL itself on the
machine. [Where the build looks for a
library](#where-the-build-looks-for-a-library) lists the folders.

### Put the C library's files in the package

On Linux and macOS people install SDL with a package manager. On Windows there is no such usual
place, so `ZeroCSharp.SDL3` brings the files itself:

```xml
<ZeroLinkLibrary Include="native/win-x64/SDL3.lib" DllImport="SDL3"
                 ZeroTarget="win-x64" RuntimeFile="native/win-x64/SDL3.dll" />
```

| Part | What it says |
|---|---|
| `Include` | The file to link with. A Windows `.lib` lists the functions of a DLL |
| `DllImport` | The name that the C# code uses for this library |
| `ZeroTarget` | Use this item only for `win-x64`. There it replaces the item with only the name |
| `RuntimeFile` | A file that the program needs when it runs. The build copies it next to the program, and `dotnet publish` does too |

`dotnet pack` puts both files in the package. They have to be inside the project's folder. For a
`.lib` outside it you get warning `ZERO011`, and programs that use the package then don't link
with the library. For a `RuntimeFile` outside it, `ZERO011` is an error.

**Choose another name for the binding than the C library's.** Windows doesn't tell `Sdl3.dll`
from `SDL3.dll`. If the binding were called `Sdl3`, one file would replace the other. That is why
it is called `ZeroCSharp.SDL3`.

[Create a library](create-a-library.html) shows how to pack and share the finished
binding.

## See also

- [Add C or assembly to a project](write-c-and-assembly.html) shows how to add a C file of your own to the
  project.
- [Build a native library](build-a-native-library.html) goes the other way: C programs call your C# or
  F# code.
- [`SDL.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/sdk/ZeroCSharp.SDL3/SDL.cs) is
  the whole binding, about 240 lines.
- [`SmallLayouts.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/SmallLayouts.cs)
  checks many kinds of struct layouts.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

This section is for people working on zero-csharp itself, with a clone of the repository.

The C functions that each target's runtime defines are in `efi/` (UEFI), `dos/runtime.c` (DOS),
`c64/runtime.c` (the C64, as `cs_<name>`) and `arm/runtime.c` (the microcontrollers). The SDK's
tests of this page are the `libraryimport` and `linklib-app` fixtures in `sdk/test/fixtures/`.
