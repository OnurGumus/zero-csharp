---
title: Call C libraries
index: 8
---

# Call C libraries

In .NET, `[DllImport]` and `[LibraryImport]` find a library when the program runs, and a marshaller
turns strings, `bool`s and arrays into what C expects. A zero program has neither: it is a native
program, and every C function it calls is bound when it's linked, as in a C program. The attributes
are the same; what crosses the call is what C sees.

## [DllImport] and [LibraryImport]

Both work. A `[LibraryImport]` method is `static partial`, as in .NET, and the SDK's source generator
writes it as a `[DllImport]` of the same function:

<!-- sample: sdk/test/fixtures/libraryimport/Program.cs imports -->
```csharp
[LibraryImport("libc", EntryPoint = "abs")]
[UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
public static partial int Abs(int value);

[LibraryImport("libc")]
internal static safe partial nuint strlen(byte* s);
```

There is no marshalling: what the method takes and returns is what C sees. That's numbers other than
`bool` and `char`, pointers, function pointers, enums, and structs of these. A `string`, `bool` or
`ref` parameter, `SetLastError` or `[MarshalAs]` is an error, `ZERO013`; a generic method, or one in
a type that isn't `partial`, is `ZERO012`. A method marked neither `safe` nor `unsafe` is safe to
call, as in .NET. Under the [memory safety rules](../../concepts/safety-rules.html), a `[DllImport]`
says which it is: `safe extern` when calling it can't break memory safety, `unsafe extern` when it
can, such as a function that writes through a pointer it's given.

`libc` and `libm.so.6` are always bound. A function of another library needs the library named:
`ZeroDllImports` for a library the system has, or a `ZeroLinkLibrary` item, which also links it (see
below).

## Link a library

A `ZeroLinkLibrary` item names a C library the program links with, by name (`SDL3`: `libSDL3.so`,
`libSDL3.dylib` or `SDL3.lib`, with its `[DllImport("SDL3")]`s bound) or by path. Programs that use
the project inherit it, packed or not; `ZeroLibraryPath` adds folders to look in.
[Make a game window](make-a-game-window.html#bindings-for-another-c-library) shows a whole binding,
SDL 3, made that way.

## macOS's C library

A macOS program needs no Mac to build: the package's lld links it against a list of macOS's C
functions that the SDK carries (`libSystem.tbd`). The list has what zerocore and `lib/` use and the
functions programs commonly import (stdio, stdlib, string, time, unistd, dlfcn, math, pthreads). A C
function it lacks fails the link with `undefined symbol: _name`. List it in a `.tbd` of your own, with
libSystem's name, and add that to the link with `ZeroNativeInput`:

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

```xml
<ItemGroup>
  <ZeroNativeInput Include="more-libc.tbd" />
</ItemGroup>
```

Other libraries work the same way, with their own `.tbd` or `.dylib`.

## On the other targets

Where there is no system C library, C# can call only what the target's runtime file defines:
`efi/` on UEFI, `dos/runtime.c` on DOS, `c64/runtime.c` on the C64 (as `cs_<name>`), and the
microcontrollers' `arm/runtime.c` with picolibc. C of your own goes in with `ZeroNativeSource`:
[Write C and assembly](../libraries/write-c-and-assembly.html).

The other direction, C calling C#, is an `[UnmanagedCallersOnly]` method:
[Build a native library](../libraries/build-a-native-library.html).
