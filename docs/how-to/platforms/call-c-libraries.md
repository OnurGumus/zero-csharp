---
title: Call C libraries
index: 8
---

# Call C libraries

In .NET, `[DllImport]` and `[LibraryImport]` find a library when the program runs, and a marshaller
turns strings, `bool`s and arrays into what C expects. A program built with this SDK has neither.
It is a native program, like one written in C, and every C function it calls is bound when the
program is linked, at build time. The attributes are the same as in .NET. What crosses the call is
exactly what C sees.

## Call a function of the C library

Declare the C function with `[DllImport]`, then call it. This program prints with C's `puts`, which
takes the address of bytes that end in a zero:

<!-- sample: samples/Minimal.cs puts -->
```csharp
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
```

It prints:

```text
Hello from zero-mode!
```

Nothing else is needed: the imports of `libc` and `libm.so.6` (C's math functions) are always
bound. [Call C directly](../libraries/call-c-directly.html) goes through this program step by step,
with its F# twin.

<a id="link-a-library"></a>

## Link another library

A function of any other library needs the library named in the project file. A `ZeroLinkLibrary`
item does two things: it adds the library to the link, and it binds the `[DllImport]`s of that
name to it. The SDK's own test of it calls `nl_add` from a C library named `zlink`:

```csharp no-sample
[DllImport("zlink", EntryPoint = "nl_add")]
static safe extern int Add(int a, int b);

public static int Main()
{
    Console.WriteLine($"add {Add(2, 3)}");   // prints: add 5
    return 0;
}
```

```xml
<ItemGroup>
  <ZeroLinkLibrary Include="zlink" />
</ItemGroup>
```

The name `zlink` stands for the file the target uses: `libzlink.so` on Linux, `libzlink.tbd` or
`libzlink.dylib` on macOS, `zlink.lib` on Windows. The SDK's packages link this way too: the SQLite
package names `sqlite3`, and the SDL package `SDL3`.

- **A path instead of a name:** `<ZeroLinkLibrary Include="native/libzlink.so" DllImport="zlink" />`
  links that file, and `DllImport` says which imports it binds.
- **Passed on:** programs that use the project, through a `ProjectReference` or a package made with
  `dotnet pack`, link with the library too.
- **One target only:** `ZeroTarget="win-x64"` on the item makes it count for that target only.
  `RuntimeFile` names a file the program needs when it runs, such as the DLL beside a Windows
  `.lib`; the build copies it next to the program.
- **Bound but not linked:** the `ZeroDllImports` property (names separated by `;`) binds the
  imports of a library the system has, without a `ZeroLinkLibrary` item. An import of a library in
  neither fails the link with `undefined symbol`.

[Make a game window](make-a-game-window.html#bindings-for-another-c-library) builds a whole binding
this way, for SDL 3.

### When the program runs

A shared library (`.so`, `.dylib`, `.dll`) is loaded when the program starts, as for a program
written in C, so the system has to find it then. A library the system installed is found in the
system's folders. For one of your own, the SDK's tests set `LD_LIBRARY_PATH` (Linux) or
`DYLD_LIBRARY_PATH` (macOS) to its folder, and on Windows put the DLL next to the program, which
`RuntimeFile` does for you.

## Where the build looks for a library

The build looks for a name first in the folders of the `ZeroLibraryPath` property (separated by
`;`). When the program is for the machine that builds it, the system's usual folders follow. A
library that isn't found stops the build with error `ZERO010`, which lists the folders it looked in.

| Target | File it looks for | Folders, after `ZeroLibraryPath` |
|---|---|---|
| [Static Linux](build-for-another-target.html#build-a-static-linux-program) (`linux-musl-x64`, `linux-musl-arm64`) | `lib<name>.a` | only `ZeroLibraryPath` |
| Linux (`linux-x64`, `linux-arm64`), built on Linux | `lib<name>.so` | `/usr/local/lib`, `/usr/lib/<architecture>-linux-gnu`, `/usr/lib64`, `/usr/lib` |
| macOS (`osx-arm64`), built on a Mac | `lib<name>.tbd`, then `lib<name>.dylib` | `/opt/homebrew/lib`, `/usr/local/lib` |
| iOS simulator | `lib<name>.tbd`, then `lib<name>.dylib` | none |
| Windows (`win-x64`, `win-arm64`), UEFI | `<name>.lib` | none |
| Android, and Linux built on another system | `lib<name>.so` | none |

On WebAssembly, DOS, the C64 and the microcontrollers the build doesn't pass a `ZeroLinkLibrary`
to the linker: see [On the other targets](#on-the-other-targets).

<a id="dllimport-and-libraryimport"></a>

## What can cross the call

Both `[DllImport]` and `[LibraryImport]` work. A `[LibraryImport]` method is `static partial`, as in
.NET, and the SDK's source generator writes it as a `[DllImport]` of the same function:

<!-- sample: sdk/test/fixtures/libraryimport/Program.cs imports -->
```csharp
[LibraryImport("libc", EntryPoint = "abs")]
[UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
public static partial int Abs(int value);

[LibraryImport("libc")]
internal static safe partial nuint strlen(byte* s);
```

There is no marshalling: what the method takes and returns is what C sees. That allows:

- numbers other than `bool` and `char`;
- pointers and function pointers (`delegate* unmanaged` for a callback);
- enums, and structs of these.

So pass text as `byte*` instead of `string`, a C `bool` as `byte`, and an array as a pointer and a
length. The build refuses the rest:

| What | Error |
|---|---|
| a `string`, `bool` or `ref` parameter, `SetLastError`, `[MarshalAs]` | `ZERO013` |
| a generic method, or one in a type that isn't `partial` | `ZERO012` |

A `[LibraryImport]` method marked neither `safe` nor `unsafe` is safe to call, as in .NET. Under
the [memory safety rules](../../concepts/safety-rules.html), a `[DllImport]` says which it is:
`safe extern` when calling it can't break memory safety, `unsafe extern` when it can, such as a
function that writes through a pointer it's given.

## macOS's C library

A macOS program needs no Mac to build: the package's lld links it against a list of macOS's C
functions that the SDK carries (`libSystem.tbd`). The list has what the library itself uses and the
functions programs commonly import (stdio, stdlib, string, time, unistd, dlfcn, math, pthreads). A C
function it lacks fails the link with `undefined symbol: _name`. List it in a `.tbd` of your own, with
libSystem's name, and add that to the link with a `ZeroNativeInput` item:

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

Where there is no system C library, C# can call only the C functions the target's own runtime
defines: on UEFI, DOS, the C64 and the microcontrollers (where picolibc is there as well). C of your
own goes into the program with a `ZeroNativeSource` item:
[Write C and assembly](../libraries/write-c-and-assembly.html).

## Related pages

- [Call C directly](../libraries/call-c-directly.html): the `puts` program above, step by step.
- [Write C and assembly](../libraries/write-c-and-assembly.html): your own C or assembly in the
  program, for the targets that need it.
- [Build a native library](../libraries/build-a-native-library.html): the other direction, C
  calling C#, through `[UnmanagedCallersOnly]` methods.
- [SDK properties](../../concepts/sdk-properties.html#c-libraries): `ZeroDllImports` and
  `ZeroLibraryPath`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

The C functions each target's runtime defines are in `efi/` (UEFI), `dos/runtime.c` (DOS),
`c64/runtime.c` (the C64, as `cs_<name>`) and `arm/runtime.c` (the microcontrollers). The SDK's
tests of this page are the `libraryimport` and `linklib-app` fixtures in `sdk/test/fixtures/`.
