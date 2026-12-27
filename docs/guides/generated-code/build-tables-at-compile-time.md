---
title: Build tables at compile time
index: 3
---

# Build a table while the program is compiled

A lookup table holds answers that you worked out earlier, so that the program can read one instead of
computing it. Examples are the squares of the first 256 numbers, or the brightness steps of a lamp. The
values never change, so there is no reason to compute them again each time the program starts.

In .NET you would usually write:

```csharp no-sample
static readonly int[] Table = Make();
```

This works in a zero program too. It has three costs, though:

- `Make` runs when the program first uses the type, and takes time then.
- The array takes memory for as long as the program runs.
- The code of `Make` stays in the program file.

On a desktop you will not notice any of this. On a Commodore 64, where the program and all its data
share 50 KB, or on a small microcontroller, you will.

This page shows two ways to put the finished numbers into the program file instead. The program then
starts with the table already there:

```text
 computed at start-up                     computed while building

 program file: | code of Make |           program file: | table data |
 memory:       | table        |           extra memory: none
 at start:     Make runs                  at start:     nothing runs
```

For F#, read [In F#](#in-f): there you write a normal array, and the build does the rest.

<a id="write-the-values-out"></a>

## Write the values yourself

If you know the values, or the table is short, write them in a property like this:

<!-- sample: samples/Tables.cs span-table -->
```csharp
// The bytes are in the program file and the span points at them: no
// copy, no heap, no code at startup. Read-only.
static ReadOnlySpan<byte> Gamma => [0, 1, 4, 9, 16, 25, 36, 49];
```

A `ReadOnlySpan<byte>` is a read-only view of values that are stored somewhere else. Here they are
stored in the program file, and the span points at them. Nothing is copied and nothing runs at the
start, although it looks as if a new list is made each time. It works in the same way for other number
types, such as `int` and `float`.

## Let the compiler compute it

A longer table is easier to compute than to type. In a Release build, the compiler tries to run
the code that fills static fields while it compiles, and stores the result in the program file. You
write ordinary code. To be sure that it worked, put `[Comptime]` on the class:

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

You use both tables like any other field or property:

<!-- sample: samples/Tables.cs use-tables -->
```csharp
Console.WriteLine(Gamma[3]);
Console.WriteLine(Squares.Table[255]);
Console.WriteLine(Squares.Table.Length);
```

```text
9
65025
256
```

`[Comptime]` doesn't change how the table is made. It is a check. Without it, the compiler says nothing
when it can't compute the table, and `Make` then runs at the start as before. With it, the build stops.

Build for Release to try it:

```bash
dotnet build -c Release
```

If the build succeeds, the table is in the program file and `Make` is not. In a Debug build the compiler
doesn't do this work, so the table is computed at the start and nothing is checked. The table
[Which builds are checked](#which-builds-are-checked) has the exceptions.

<a id="what-the-compiler-can-compute"></a>

## When the compiler can't compute it

Loops, method calls, arrays of numbers, arrays of structs, lambdas and string literals all work. Some
other things don't. Suppose the loop above had `table[i] = i >> 3`. Then the Release build stops with
this error:

```text
Program.cs(8,5): error ZERO017: Eighths is marked [Comptime], but the native
compiler couldn't work out its statics while compiling, so its static
constructor runs when the program starts. Its interpreter has no ^, >>, >>>
or ~; for an unsigned value, x >> n is x / 2^n, which it runs.
(ILC stopped at: Method 'Eighths.Make()', opcode 'shr'.)
```

The message tells you what stopped it and what to write instead: here `i / 8`. The part in brackets is
the compiler's own description. ILC is the name of the part of the compiler that runs the code.

These are the things that stop it:

| What you wrote | What to write instead |
|---|---|
| The operators `^`, `>>`, `>>>` and `~` | For a number that is never negative, divide by a power of two: `x / 8` for `x >> 3`. |
| Turning a number into text with `ToString`, a function of the system such as `Math.Sqrt`, or pointers | Work the values out beforehand and [write them yourself](#write-the-values-out). |
| An array of references, such as `string[]`, or an object that has a reference field which isn't `readonly` | Store numbers or structs, or make those fields `readonly`. |
| The address of an array element: `ref t[i]`, `&t[i]` or `fixed` | Use `t[i]`, or make a `Span<T>` of the array. |
| A table from another class: `Other.Table[i]`, `Other.Table.Length`, or a span of it | In the other class, make the data a `ReadOnlySpan<T>` property, as in the first section. That can be read. |
| `try`/`finally`. `using`, `lock` and `foreach` over a list or other collection contain one too. | A `for` loop over an array. |
| A method that calls itself | A loop. |
| Very long work, or an array of more than 8,192 elements | See [Size limits](#size-limits). |

### Size limits

The compiler stops after 100,000 instructions, and doesn't make an array with more than 8,192 elements.
An instruction here is a step of the compiled C# code (IL), which is smaller than a C# statement.

- **Classes that read each other count together.** If your class reads a table of another class, that
  table is computed again as part of yours. Two classes that each stay under the limit can go over it
  together.
- **Reading a span is slow here.** Each element takes about 35 instructions in a simple loop, so a few
  thousand reads use up the whole limit.
- **Reading an array is cheap.** If your table is computed from a list of input values, return the list
  from a method and keep it in a local variable, as below. Such an array can also have at most 8,192
  elements, so split a longer input over several methods. In a Debug build this array is made at the
  start and takes memory, which a span would not.

```csharp no-sample
static int[] Ids() => [1, 2, 3];   // call it once: int[] ids = Ids();
```

### Which builds are checked

| Build | Does `[Comptime]` check it? |
|---|---|
| Release, for Linux, macOS, Windows, Android, iOS and UEFI | yes |
| Debug, for those targets | no, because the compiler doesn't compute tables in Debug |
| Debug and Release, for the C64 and the microcontrollers | yes, because these are always optimized |
| WebAssembly | not yet |
| [.NET](../../platforms/build-for-dotnet.html) | no, the attribute does nothing there |

## In F#

In F#, write the numbers as an array in a module:

```fsharp no-sample no-check reason="one line of a module"
let squares = [| 0; 1; 4; 9; 16; 25 |]
```

In an optimized build, the compiler stores such an array in the program file. There is one condition: it
depends on what else is in the same source file. F# runs all top-level code of a file together, and other
code in it can prevent this.

| Where the array is | Is it stored in the program file? |
|---|---|
| In a module, in a file that has only arrays of written-out numbers | Yes, always |
| In a module, in a file that also has other code that runs at the start | Sometimes |
| In a type, as `static let` | No. With `[<Comptime>]` on the type, the build stops with ZERO017 ("Store into other static"). |

So put your tables in a file of their own. If an array of 64 or more numbers could not be stored, the
build warns with `ZERO024`, and gives the reason if it knows it. To get this warning for the F#
libraries you use as well, set `<ZeroCheckReferencedTables>true</ZeroCheckReferencedTables>` in your
project.

A span around the array doesn't help. The array is still made at the start. If you can't use a file of
its own, put the numbers in a C# library, as a `ReadOnlySpan` property like the one in
[Write the values yourself](#write-the-values-out).

## When the data is in a file

The compiler can only run code that needs nothing from outside, so it can't open a file. For a level
map, or a table of measurements in a text file, use a source generator. It reads the file
during the build and writes the numbers as C# code. [Generate code from a file](generate-code-at-build-time.html)
shows how.

## See also

[An arena in a buffer of your own](../../memory/arenas/work-with-an-arena.html#an-arena-in-a-buffer-of-your-own) keeps a
fixed amount of working memory in the program's data, in the same way.

On the C64 and the microcontrollers, a different compiler does this work,
[NativeAOT-LLVM](../../reference/glossary.html#nativeaot-llvm-and-the-bitcode-targets). There the SDK
looks at the finished program to see whether the start-up code is still in it, and takes the reason from
the compiler's output.
