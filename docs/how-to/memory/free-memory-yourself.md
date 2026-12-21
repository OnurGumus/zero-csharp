---
title: Free memory yourself
index: 8
---

# Free memory yourself

Sometimes one block of memory has a life of its own. The usual case is a library written in C: you give it a block,
it goes on using the block after your method has returned, and you know exactly when it has finished. Then you want
to allocate that one block, and free it at that moment.

.NET has a class for this, `NativeMemory`, and it works in Zero too. `NativeMemory.Alloc` gives you a block, and
`NativeMemory.Free` gives it back. In between, nobody checks what you do with it, as in C.

So use it only when nothing else fits. If several blocks can go at the same time, put them in an
[arena](../../concepts/memory.html), which frees them all in one step. If you need the memory only during one
calculation, use [scratch memory](use-scratch-memory.html).

## Allocate and free a block

This program asks for room for three numbers, uses it, and frees it:

```csharp no-sample
using System;
using System.Runtime.InteropServices;

unsafe
{
    // SAFETY: scores is freed once, after its last use.
    int* scores = (int*)NativeMemory.Alloc(3, sizeof(int));
    scores[0] = 5;
    scores[1] = 3;
    scores[2] = 8;
    Console.WriteLine($"Sum {scores[0] + scores[1] + scores[2]}");
    NativeMemory.Free(scores);
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a zero program, built and run with the SDK by hand"
open System
open System.Runtime.InteropServices
open Microsoft.FSharp.NativeInterop
#nowarn "9"

[<Safety "scores is freed once, after its last use">]
let sumOfThree () =
    let scores: nativeptr<int> =
        NativePtr.ofVoidPtr (NativeMemory.Alloc(3un, unativeint sizeof<int>))
    NativePtr.set scores 0 5
    NativePtr.set scores 1 3
    NativePtr.set scores 2 8
    let sum =
        NativePtr.get scores 0 + NativePtr.get scores 1 + NativePtr.get scores 2
    NativeMemory.Free(NativePtr.toVoidPtr scores)
    sum

printfn "Sum %d" (sumOfThree ())
```

```text
Sum 16
```

`Alloc(3, sizeof(int))` asks for 3 items of 4 bytes each. It returns a **pointer**, the address of the first byte.
`scores[1]` is then the second number.

A pointer is only an address. It doesn't know how many items there are, or if the block still exists. That is why
code that uses one must be marked `unsafe` in C#: you promise that it is right, because the compiler can't check it
([The memory safety rules](../../concepts/safety-rules.html)). In F#, the `[<Safety>]` attribute says so, and
`#nowarn "9"` turns off F#'s own warning about pointers.

There are three rules:

- Free every block **once**. A block that you forget stays allocated until the program ends.
- Free it **after its last use**. If you gave the address to a C library, that includes the last use by the library.
- Decide **who frees it** before you pass the address on, so that not both sides do it, or neither.

## Put a block in a struct

With a bare pointer, you have to carry the length around and remember to call `Free`. It is easier to write a small
struct that does both. This one can also make the block larger:

<!-- sample: samples/Core.cs native-buffer -->
```csharp
// Owns one block from NativeMemory. Dispose frees it, so don't copy it:
// two copies would free the same block twice.
public struct NativeBuffer<T> : IDisposable where T : unmanaged
{
    T* _items;
    int _length;

    public NativeBuffer(int length)
    {
        _items = Allocate(length);
        _length = length;
    }

    public int Length => _length;

    /// <safety>The span is invalidated by Resize and Dispose.</safety>
    public unsafe Span<T> AsSpan()
    {
        unsafe { return new Span<T>(_items, _length); }
    }

    // Realloc keeps the items and may move them; what it adds
    // isn't zeroed, so Resize clears it.
    public void Resize(int length)
    {
        unsafe
        {
            // SAFETY: _items came from NativeMemory, and the new block
            // holds `length` items.
            _items = (T*)NativeMemory.Realloc(
                _items, (nuint)length * (nuint)sizeof(T));
            if (length > _length)
                new Span<T>(_items + _length, length - _length).Clear();
        }
        _length = length;
    }

    public void Dispose()
    {
        // SAFETY: _items is set to null, so a second Dispose frees nothing.
        unsafe { NativeMemory.Free(_items); }
        _items = null;
        _length = 0;
    }

    static T* Allocate(int length)
    {
        unsafe
        {
            return (T*)NativeMemory.AllocZeroed(
                (nuint)length, (nuint)sizeof(T));
        }
    }
}
```

Its method `Dispose` frees the block. So you can declare it with `using`, and the block is freed when the method
returns:

<!-- sample: samples/Core.cs native-buffer-use -->
```csharp
static bool GrowsAndFrees(int count)
{
    // Dispose runs when the method returns, by any path.
    using var squares = new NativeBuffer<int>(count);
    unsafe
    {
        // SAFETY: each span is used before the next Resize.
        Span<int> items = squares.AsSpan();
        for (int i = 0; i < items.Length; i++)
            items[i] = i * i;

        squares.Resize(count * 2);
        items = squares.AsSpan();
        return items[count - 1] == (count - 1) * (count - 1)
            && items[count] == 0;
    }
}
```

The method fills the buffer with squares and doubles its size. Then it checks that the last old value is still there,
and that the new part is zero.

Two mistakes are possible with such a struct:

- **Using an old span after `Resize`.** `Realloc` may move the block to another place and free the old one. A span
  from before still points to the old place. That is why `AsSpan` is marked `unsafe`, and why the code above calls it
  again after `Resize`.
- **Copying the struct.** When you assign it to another variable, or pass it to a method by value, two structs hold
  the same pointer. If both are disposed, the block is freed twice. Pass it with `ref` instead
  ([Pass structs by reference](pass-structs-by-ref.html)).

## The other methods

These work as in .NET:

| Method | What it does |
|---|---|
| `AllocZeroed` | gives a block in which every byte is 0 |
| `Realloc` | makes a block larger or smaller, and may move it |
| `Clear`, `Fill`, `Copy` | set bytes to 0, set them to a value, copy them |
| `AlignedAlloc(size, alignment)` | gives a block whose address is a multiple of `alignment`, which must be a power of two such as 64. Some hardware and libraries need that. |
| `AlignedRealloc`, `AlignedFree` | the same as `Realloc` and `Free`, for a block from `AlignedAlloc`. Don't mix the two kinds. |

They work on every target, even on the C64.

## Mistakes that nothing reports

Zero checks many things about [arenas](catch-arena-mistakes.html) while the program runs. It can't do that for these
blocks. The following mistakes give wrong values or a crash, perhaps much later, and no message:

- using a block after `Free`,
- freeing a block twice, or freeing a pointer that didn't come from `Alloc`,
- reading or writing past the end of a block.

A block that you **forgot to free** can be found. A Debug build on some targets prints a
[leak report](find-memory-leaks.html#read-the-exit-report) at the end, which lists blocks that the same line
allocated more than once and never freed.

## What differs from .NET

- **`Alloc` gives you zeroed memory, and so does `AlignedAlloc`.** On .NET, those bytes can have any value. If your code also runs on
  .NET, use `AllocZeroed` when you need zeros. `Realloc` doesn't zero the part it adds, here and on .NET.
- **When there is no memory left**, `Alloc` and `Realloc` throw an `OutOfMemoryException`, as on .NET. In a native Zero
  program, you can catch it only with [`Catch.Run`](../errors/recover-from-errors.html#out-of-memory). Otherwise the
  program ends with `NativeMemory: out of memory`.
- **There may be little memory.** On the C64, one block can't be larger than 65,520 bytes. An Arduino Uno R4 has 32 KB
  of RAM for everything ([Build for microcontrollers](../platforms/build-for-microcontrollers.html)).

These details are the same as on .NET:

- `Alloc(0)` returns a valid pointer, which you have to free too. `Free(null)` does nothing.
- If the size is too large to compute, `Alloc` throws an `OutOfMemoryException`. An alignment that isn't a power of two
  gives an `ArgumentException`.
- When `Realloc` fails, the old block still exists, and you still have to free it.

You can compile the same code for .NET. Attributes that .NET code puts on such methods, `[SupportedOSPlatform]`,
`[UnsupportedOSPlatform]` and `[ConstantExpected]`, are accepted in Zero and have no effect.

## See also

- [Memory without a GC](../../concepts/memory.html): the other ways to get and free memory.
- [Build a native library](../libraries/build-a-native-library.html): if your library gives a block to its caller, also
  give the caller a function that frees it. The block must go back to where it came from.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

The struct and its use are in `samples/Core.cs`. `NativeMemory` is in
`zerocore/System/Runtime/InteropServices/NativeMemory.cs`, built on `calloc`, which is why `Alloc` returns zeroed
memory.
