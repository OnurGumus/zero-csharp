---
title: Build tables at compile time
index: 5
---

# Build tables at compile time

A lookup table (a gamma curve, squares, a font) is the same on every run. In .NET you would
fill it in a static field:

```csharp no-sample
static readonly int[] Table = Make();
```

`Make` runs once, when the type is first used, and the garbage collector owns the array. That
works here too, but it costs three things on every start:

- the time `Make` takes,
- the array's memory, taken from the heap for good,
- the code of `Make` itself, which stays in the program file.

On a desktop none of this matters. On a Commodore 64, with 50 KB for program, heap and stack, or
on a microcontroller, each one counts.

In C you would write such a table as `static const` data, part of the program file. C# has two
ways to get the same result: bytes written out in the source, and a table the compiler computes
while it builds.

```text
 computed at start-up                     computed while building

 program file: | code of Make |           program file: | table data |
 heap:         | table        |           heap:         (nothing)
 at start:     Make runs                  at start:     nothing runs
```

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

A table that is easier to compute than to type can be computed by the compiler. When it
optimizes (a Release build), the native compiler runs a type's static constructor while
compiling, if it can, and stores the statics it filled in as data. The program then starts with
the table already in place.

Put `[Comptime]` on the type to be sure that happened:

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

The table is used like any other static field:

<div class="lang-text" data-lang="csharp">

<!-- sample: samples/Tables.cs use-tables -->
```csharp
Console.WriteLine(Gamma[3]);
Console.WriteLine(Squares.Table[255]);
Console.WriteLine(Squares.Table.Length);
```

</div>

```text
9
65025
256
```

### See that it worked

Build for Release:

```bash
dotnet build -c Release
```

If the build succeeds, every type marked `[Comptime]` is in the program's data and has no code
left to run at start-up. (Not every build is checked: see
[Which builds are checked](#which-builds-are-checked).) If the compiler couldn't compute one,
the build fails with [error ZERO017](../../concepts/glossary.html#zero-warnings) at the type's first static
initializer. Without `[Comptime]` the compiler says nothing in that case: it compiles the static
constructor, which then runs the first time the type is used.

## What the compiler can compute

Loops, calls, arrays of numbers and structs, lambdas and string literals are fine. These stop
it:

| What | What to do instead |
|---|---|
| the operators `^`, `>>`, `>>>` and `~` | for an unsigned value, divide by a power of two instead of shifting: `x / 8` for `x >> 3` |
| arrays of references, such as `string[]`, or an object with a reference field that isn't `readonly` | store numbers or structs, or make the reference fields `readonly` |
| formatting (`ToString`), native calls (`Math.Sqrt`) and pointers | work the values out beforehand and [write them out](#write-the-values-out) |
| an array element's address: `ref t[i]`, `&t[i]` or `fixed` | index the array, or use a `Span<T>` over it, which works |
| an array another type's static constructor made: `Other.Table[i]`, `Other.Table.Length` or a span over it | make the other type's data a `ReadOnlySpan<T>` property, which it reads |
| `try`/`finally` (and so `using`, `lock`, `foreach` over a collection) | leave them out of the initializer; a `for` loop over an array works |
| methods that call themselves | a loop |
| more than 100,000 IL instructions, or an array of more than 8,192 elements | see [Size limits](#size-limits) |

The error says what stopped the compiler and what to do, then quotes the compiler's own words
(ILC is the part of the native compiler that runs static constructors):

```text
Program.cs(10,9): error ZERO017: Squares is marked [Comptime], but the native
compiler couldn't work out its statics while compiling, so its static
constructor runs when the program starts. Its interpreter has no ^, >>, >>>
or ~; for an unsigned value, x >> n is x / 2^n, which it runs.
(ILC stopped at: Method 'Squares.Make()', opcode 'shr'.)
```

### Which builds are checked

| Build | Checked |
|---|---|
| Release, on the targets [bflat](../../concepts/glossary.html#bflat) compiles (Linux, macOS, Windows, Android, iOS, UEFI) | yes |
| Debug, on those targets | no: the compiler runs nothing while compiling unoptimized code |
| Debug and Release, on the C64 and the microcontrollers | yes: NativeAOT-LLVM always optimizes for them |
| WebAssembly | not yet |
| [.NET](../platforms/build-for-dotnet.html) | no: the attribute does nothing there |

On the C64 and the microcontrollers the SDK looks for the static constructors in the linked
program's symbols, and takes the reason from [NativeAOT-LLVM](../../concepts/glossary.html#nativeaot-llvm-and-the-bitcode-targets)'s
output.

### Size limits

The compiler runs at most 100,000 IL instructions, and makes no array of more than 8,192
elements.

- **The count is per type** and includes the static constructors of the types it reads: the
  compiler runs them again as part of this one, so two types that each fit can fail together.
- **Reading a span is expensive.** Each element read from a span is a call, about 35
  instructions in a simple loop, so a few thousand reads of a `ReadOnlySpan<T>`, all passes
  together, run out.
- **Reading an array is cheap.** Reading an array a method returns new
  (`static int[] Ids() => [1, 2, 3];`, called once into a local) costs a few, up to the
  8,192-element limit; split bigger input over several such methods.
- **In a Debug build** the initializer runs at startup instead, and that array is allocated
  then, where a span costs no memory.

## In F#

In F#, write the table as an array of numbers in a module, such as
`let squares = [| 0; 1; 4; 9; 16; 25 |]`. In an optimized build the compiler stores such an
array as data, as it does in C#. Where the array is decides whether it can:

| Where the array is | Stored as data? |
|---|---|
| a module, in a file that holds only arrays of numbers written out | yes, whatever the other files do |
| a module, in a file that also has other code that runs at start-up | sometimes: that code can keep the file's arrays from being stored |
| a type's `static let` | no: with `[<Comptime>]` on the type the build reports ZERO017 ("Store into other static") |

- The build warns with ZERO024 when a module's array of 64 or more constant elements wasn't
  stored as data. The warning includes the compiler's reason when available.
  Move the array to a file of its own. To check tables in referenced F# libraries
  as well, set `ZeroCheckReferencedTables=true` in the consuming project.
- Or put the finished data in a C# library as a `ReadOnlySpan` property, as
  [above](#write-the-values-out).
- Wrapping an F# array in a span doesn't help: the array is still allocated at start-up.

## When the data comes from a file

The compiler can only run code that needs nothing from outside: it can't open a file or call a
parser. For data in a file (a level map, a puzzle's input, a table of measurements), a source
generator reads the file while the program builds and writes it out as constants: see
[Generate code at build time](generate-code-at-build-time.html).

See also: [an arena in a buffer of your own](../../concepts/memory.html#an-arena-in-a-buffer-of-your-own),
which keeps a fixed-size buffer in the program's data the same way.
