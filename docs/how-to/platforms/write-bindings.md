---
title: Write bindings for a C library
index: 16
---

# Write bindings for a C library

A **binding** is a C# library that makes a C library easy to use. The people who call it write
ordinary C#, with `bool`, spans and methods, and the binding turns that into what C expects.

This page shows how to write one, with parts of a real binding as examples: the package
`ZeroCSharp.SDL3`, which opens windows and draws in them with the C library SDL 3 ([Make a game
window](make-a-game-window.html) uses it). At the end you will know how to declare the functions,
how to describe C's handles and structs, and how to put the binding in a NuGet package.

You should know how to call one C function first. [Call C libraries](call-c-libraries.html) shows
that.

<a id="the-imports"></a>

## Wrap a function that takes numbers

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

## Wrap a function that takes a pointer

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
[`NativeMemory`](../memory/free-memory-yourself.html).

## Give each handle a type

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

## Describe a struct

For a C struct, declare a C# struct with the same fields in the same order. Use only numbers,
pointers, enums and other such structs. For a one-byte C `bool` use `byte`, and for a two-byte
character use `ushort`. A field of type `bool` or `char` can change the struct's layout when it
is passed to C.

### A union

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

### Check the size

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

## Name the C library in the project

The binding is a library project, with a `ZeroLinkLibrary` item for the C library:

```xml
<Project Sdk="ZeroCSharp.Sdk/0.27.0">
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
library](call-c-libraries.html#where-the-build-looks-for-a-library) lists the folders.

## Put the C library's files in the package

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

[Create a library](../libraries/create-a-library.html) shows how to pack and share the finished
binding.

## Related pages

- [`SDL.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/sdk/ZeroCSharp.SDL3/SDL.cs) is
  the whole binding, about 240 lines.
- [`SmallLayouts.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/SmallLayouts.cs)
  checks many kinds of struct layouts.
