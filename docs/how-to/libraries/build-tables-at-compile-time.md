---
title: Build tables at compile time
index: 5
---

# Build tables at compile time

In .NET, `static readonly int[] Table = Make();` runs `Make` once, when the type is first used, and
the garbage collector owns the array. That works here too, but the array then comes from the heap
for good and the work is done on every start: on a Commodore 64 or a microcontroller, both count.

A lookup table (a gamma curve, squares, a font) is the same on every run. In C you'd write it as
`static const` data, part of the program file. C# has two ways to get the same result: bytes written
out in the source, and a table the compiler computes while it builds.

## Write the values out

Bytes written out in the source become part of the program file, and a `ReadOnlySpan<byte>` property
points straight at them. Other primitive types, such as `int` and `float`, work the same way.

<div class="lang-text" data-lang="csharp">

<!-- sample: samples/Tables.cs span-table -->
```csharp
// The bytes are in the program file and the span points at them: no
// copy, no heap, no code at startup. Read-only.
static ReadOnlySpan<byte> Gamma => [0, 1, 4, 9, 16, 25, 36, 49];
```

</div>

## Let the compiler compute it

A table that is easier to compute than to type can be computed by the compiler. When it optimizes (a
Release build), the native compiler runs a type's static constructor while compiling, if it can, and
stores the statics it filled in as data. Loops, calls, arrays of numbers and structs, lambdas and string
literals are fine. Some things stop it:

- the operators `^`, `>>`, `>>>` and `~`
- arrays of references, such as `string[]`
- formatting (`ToString`), native calls (`Math.Sqrt`) and pointers
- an array element's address: `ref t[i]`, `&t[i]` or `fixed` (index the array, or use a `Span<T>`
  over it, which works)
- an array another type's static constructor made: `Other.Table[i]`, `Other.Table.Length` or a span
  over it (make the other type's data a `ReadOnlySpan<T>` property, which it reads)
- `try`/`finally` (and so `using`, `lock`, `foreach` over a collection) and methods that call themselves
- more than 100,000 IL instructions, or an array of more than 8,192 elements. The count is per type
  and includes the static constructors of the types it reads: the compiler runs them again as part of
  this one, so two types that each fit can fail together. Each element read from a span is a call,
  about 35 instructions in a simple loop, so a few thousand reads of a `ReadOnlySpan<T>`, all passes
  together, run out. Reading an array a method returns new (`static int[] Ids() => [1, 2, 3];`,
  called once into a local) costs a few, up to the 8,192-element limit; split bigger input over
  several such methods. When the initializer runs at startup instead, as in a Debug build, that
  array is allocated then, where a span costs no memory

Then the compiler says nothing and compiles the static constructor, which runs the first time the type
is used. `[Comptime]` turns that silent fallback into a build error, ZERO017, at the type's first static
initializer. The error says what stopped the compiler and what to do, then quotes its own words:

```text
Program.cs(10,9): error ZERO017: Squares is marked [Comptime], but the native
compiler couldn't work out its statics while compiling, ... Its interpreter has
no ^, >>, >>> or ~; for an unsigned value, x >> n is x / 2^n, which it runs.
(ILC stopped at: Method 'Squares.Make()', opcode 'shr'.)
```

<div class="lang-text" data-lang="csharp">

<!-- sample: samples/Tables.cs comptime-table -->
```csharp
// Worked out while compiling: the program starts with the table already
// in its data. [Comptime] makes a Release build fail (ZERO017) if the
// compiler can't, instead of quietly running Make at startup.
[Comptime]
static class Squares
{
    public static readonly int[] Table = Make();

    static int[] Make()
    {
        var table = new int[256];
        for (int i = 0; i < table.Length; i++)
            table[i] = i * i;
        return table;
    }
}
```

</div>

Debug builds aren't checked, since the compiler runs nothing while compiling unoptimized code. The
C64 and the microcontrollers are the exception: NativeAOT-LLVM always optimizes for them, so their
Debug builds are checked as well. There the SDK looks for the static constructors in the linked
program's symbols, and takes the reason from NativeAOT-LLVM's output.

## In F#

Plain F# module array literals can fold in optimized builds: their fields are in the file's startup
class, whose constructor writes its own statics. A type's `static let` instead uses an `init@` guard
in another type, which ILC cannot write: `[<Comptime>]` reports ZERO017 ("Store into other static").
Other initialization in the same file can also prevent its module arrays from folding. ZERO024 warns
about constant module arrays of 64 or more elements in a startup constructor that did not fold.
Moving the table to a file of its own, with only constant numeric arrays, makes it fold whatever the
other files do. Or put the finished data in a C# library as a `ReadOnlySpan` literal property.
Wrapping an F# array in a span still allocates it.

## When the data comes from a file

The compiler can only run code that needs nothing from outside: it can't open a file or call a
parser. For data in a file (a level map, a puzzle's input, a table of measurements), a source
generator reads the file while the program builds and writes it out as constants: see
[Generate code at build time](generate-code-at-build-time.html).

See also: [an arena in a buffer of your own](../../concepts/memory.html#an-arena-in-a-buffer-of-your-own),
which keeps a fixed-size buffer in the program's data the same way.
