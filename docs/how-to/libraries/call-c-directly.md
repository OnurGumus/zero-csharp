---
title: Call a C function
index: 11
---

# Call a C function

Every operating system comes with a C library: functions for printing, files, memory and so on. This
page shows how to call one of them from C# or F#. The example is `puts`, which prints a line of text.
You would normally use `Console.WriteLine` for that, but `puts` is short and shows everything you
need to call the others.

You need a project on Linux or macOS. If you have none, make one with
[Your first program](../../get-started/install-with-dotnet.html).

## Call puts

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

## Declare the function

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

## Make a text that C understands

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

## Mark the call as unsafe

The call stands in an `unsafe` block, because `puts` was declared `unsafe`. Without the block the
compiler refuses it:

```text
error CS9362: 'Program.puts(byte*)' must be used in an unsafe context because
it is marked as 'unsafe'
```

The block changes nothing in how the program runs. It shows a reader where a mistake could damage
memory, and the comment that starts with `SAFETY:` says why this call is right. "NUL" is the name of
the zero byte. [The memory safety rules](../../concepts/safety-rules.html) has more about this.

</div>

<div class="lang-text" data-lang="fsharp">

In F#, `"..."B` makes an array of bytes from the text, and `\000` is the zero. `fixed` gives the
address of the array's first byte. F# allows `use ... = fixed ...` only inside a function, which is
why the program has the function `say`.

F# has no `unsafe` block. Instead, the compiler warns when code reads through a pointer, and
`#nowarn "9"` at the top of the file says that you do it on purpose.

</div>

## Why this works without extra files

In .NET, `[DllImport]` looks for the library when the program calls the function for the first time,
and helper code converts the arguments. A zero program is a native program, like one written in C.
The function is connected at build time, and the arguments go to C exactly as you wrote them. That is
also why you can't pass a `string` here: nothing would convert it.

It keeps programs small, too. The smallest sample of the project calls `puts` to print `Hi`, and is
6 KB on Linux x64.

## Where to go next

- [Call C libraries](../platforms/call-c-libraries.html) shows how to use other libraries than the C
  library, and what you can pass to them.
- [Add C or assembly to a project](write-c-and-assembly.html) shows how to add a C file of your own to the
  project.
- [Build a native library](build-a-native-library.html) goes the other way: C programs call your C# or
  F# code.
