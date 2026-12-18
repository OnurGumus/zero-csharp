---
title: Call C directly
index: 8
---

# Call C directly

You can call a function from the C library in a zero-mode program. Here we'll replace the
[hello program's](../../get-started/install-with-dotnet.html) usual output call with C's `puts`.
It takes the address of a sequence of bytes ending in zero and adds a newline itself.

Use a Linux or macOS project from [Your first program](../../get-started/install-with-dotnet.html).
Replace its `Program.cs` or `Program.fs` with the following program.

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

<div class="lang-text" data-lang="csharp">

That's possible because a zero-mode program is a native program: `[DllImport("libc")]` binds to the C
function when the program is linked, with no marshalling layer in between. The message is a
`stackalloc` byte array, which is safe to create; only the call that reads through the pointer needs
an `unsafe` block, with a comment saying why it's safe. That is C# 15's
[updated memory safety rules](../../concepts/safety-rules.html) at work. `Tiny`, which prints `Hi` the
same way, is the smallest sample: 6 KB on Linux x64.

</div>

<div class="lang-text" data-lang="fsharp">

That's possible because a zero-mode program is a native program: `[<DllImport("libc")>]` binds to
the C function when the program is linked, with no marshalling layer in between. `"..."B` is the
text's bytes, and `use bytes = fixed text` pins them and gives their address, inside a function as
F# requires. F# has no `unsafe` block: `#nowarn "9"` at the top says the file reads through a native
pointer on purpose, which is what the C# version's comment says.

</div>

## Check the result

Run `dotnet run`. You should still see `Hello from zero-mode!` on a line of its own.
The last zero in the message tells `puts` where to stop reading. A missing zero would let it
read past the end of the buffer.

For another library, see [Call C functions](../platforms/call-c-libraries.html).
To go in the other direction, [build a library C can call](build-a-native-library.html).
