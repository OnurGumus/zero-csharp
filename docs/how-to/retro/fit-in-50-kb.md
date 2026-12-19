---
title: Fit in 50 KB
index: 4
---

# Fit in 50 KB

Your program file is 48 KB. The Commodore 64 gives you about 50 KB,
from `$0801` to `$CFFF`. Will the program run?

The file leaves about 2 KB. The shadow stack alone needs 2 KB, and
you still need room for other fields, the heap and the stack used by
ordinary function calls. File size alone can make a program look as if
it fits when there's no space to run it.

We'll measure where the program actually ends in memory, then see which
features you can trade for more space. For the first build, follow
[Build for the Commodore 64](build-for-c64.html).

## See how big a program is

The `.prg` file that `dotnet build -c Release -p:ZeroTarget=c64` makes is the program's code and
the data it starts with. Hello world is 8 KB. In memory it takes about 2 KB more: fields that start
as zero aren't in the file, and the 2 KB shadow stack is one of them. What is left after that is
for the heap and the soft stack.

A program that doesn't fit stops the build, with how much too big it is:

```text
zero-bitcode: Strings doesn't fit in a C64's memory:
  too big by 99789 bytes
```

The build puts the linker's copy of the program, with its symbols, beside it
(`bin/Release/zero03/c64/Hello.prg.elf`): `llvm-nm -n` on it lists where each method starts. Its
`__heap_start` is where the program really ends in memory, and the heap begins: `$2F86` for
Hello world, 10 KB after the program's start at `$0801`.

Much of the space is the library code that each feature brings in: the runtime alone is 7.5 KB.
The next section has what each feature costs.

## What each feature costs

What a feature adds to a program, measured as the difference between small programs with and without
it (the collections and strings on top of an [arena](../../concepts/glossary.html#arena)):

| Feature | Cost |
|---|---|
| The runtime, with nothing else | 7.5 KB |
| `Console.WriteLine` with `$"..."` formatting of whole numbers | 4 KB |
| An arena | 9 KB |
| `ArenaList<T>`, for two element types | 5.5 KB |
| `Dict<int, int>` | 7.5 KB |
| `StrDict<int>` | 10 KB |
| `StrBuilder`, `Str.Format` and `Str.Concat` | 10 KB |
| Arithmetic on `float` | 4.5 KB |
| Arithmetic on `double` | 22 KB |
| Printing a `float` or a `double` (`ToString`) | 24.5 KB |
| `char.IsLetter`, `IsDigit`, `IsUpper`, `IsLower`, `GetUnicodeCategory` (their Unicode table) | 16.5 KB |
| `char.ToUpper`, `ToLower` above ASCII (their table) | 2 KB |
| `int.TryParse(s, out v)` (`int.Parse(s)`, with its exceptions) | 4 KB (7 KB) |
| `int.TryParse` from UTF-8 bytes (`ReadOnlySpan<byte>`) | 4 KB |
| `ushort.TryParse(s, out v)`, or another 8- or 16-bit type | 2 KB |
| Parsing an integer with a `NumberStyles` (on top) | 10 KB |
| `double.Parse` | 42 KB |
| `Math.Round` (on top of arithmetic on `double`) | 2 KB |
| `Math.Exp`, `Math.Atan2` | 6.5 KB each |
| `Math.Log` | 11.5 KB |
| `Math.Sin`, `Cos` or `Tan`, or `Math.Pow` | 16.5 KB |
| `MathF.Pow`, `MathF.Sin` (on top of arithmetic on `float`) | 13 KB, 16 KB |

Every kind of collection (each set of type arguments) is compiled separately and costs again.

## Make it smaller

In order of what they save. The build already favors size everywhere
([What the build already does](#what-the-build-already-does)), so these are changes to the program.

### 1. Keep to whole numbers, or to float

Floating point is the expensive one: the 6502 has none, and the software that stands in for it is
far larger for `double` than for `float`.

| Use | What it takes |
|---|---|
| Arithmetic on `double` | 22 KB |
| Arithmetic on `float` | 4.5 KB |
| Printing either | 24.5 KB more: the code that prints a value exactly, with big-number arithmetic |
| `double.Parse` | 42 KB: it divides big numbers exactly, and leaves room for little else |

A program that computes with `double` and prints the result doesn't fit. With `float` it does, with
about 6 KB to spare. So keep to whole numbers where you can, and to `float` where you can't.

### 2. Use few Math functions

`Math`'s functions cost 6.5 to 16.5 KB each, and each function costs its own code. The float
versions in `MathF` compute in `double` inside, so a program with several of them runs out of room
quickly. The samples `SmallMath` and `SmallTrig` show how many fit together.

They come from musl's math library, the one UEFI programs use, and give the same bits as on a PC,
with two exceptions that make them fit:

- `Math.Pow` is fdlibm's, without tables, within 1 unit in the last place of the exact answer.
- `Math.Sin`, `Cos` and `Tan` of arguments past about 1.6 million are reduced by the double nearest
  2π instead of exactly: the result is in range, but not the true one.

### 3. Use the ASCII char methods

`char.IsLetter`, `IsDigit`, `IsUpper`, `IsLower` and `GetUnicodeCategory` know every Unicode
character, so they bring a 16.5 KB table. For text typed on a C64, the ASCII ones do the same job
for free: `char.IsAsciiDigit`, `IsAsciiLetter`, `IsAsciiLetterUpper` and the rest are plain
comparisons, and so are `IsWhiteSpace` and `IsControl`.

### 4. Parse integers the cheap way

`int.TryParse` is cheap. The integer costs in the table are for the default style:
`TryParse(s, out v)` and `Parse(s)`, from a string or a span.

- A `NumberStyles` argument brings the general parser, 10 KB more.
- So does `int.Parse(span)`, whose style is an optional argument: prefer `TryParse(span, out v)`.
- A program that makes both kinds of call carries both parsers, about 3.5 KB more than the general
  one alone.

### 5. Share collection types

Every kind of collection, each set of type arguments, is compiled separately: `ArenaList<T>` for two
element types is 5.5 KB, `Dict<int, int>` 7.5 KB, `StrDict<int>` 10 KB. Use the same types across
the program.

### 6. Write bytes instead of strings

`Console.Write` of a string or a `char` converts UTF-16 to UTF-8 on the way, about 1 KB of code. A
program that prints only ASCII and is short of room can write bytes with `Out.WriteUtf8` instead
([Out](../../concepts/glossary.html#out-and-in)), and call `Out.Flush()` where the text must show at
once (the [language model](build-for-c64.html#a-language-model) does).

### 7. Keep arenas small

This saves heap, not code. Use 1 KB blocks instead of the default 4 KB. Memory really does run out
here:

- `Arena.Create(..., throwOnOutOfMemory: true)` says so when it does (see
  [Catch arena mistakes](../memory/catch-arena-mistakes.html)).
- `maxCapacity` caps an arena so it leaves the rest of the heap alone.
- `Arena.FromBuffer` over a static buffer takes its memory out of the program's data instead, so the
  arena is sure to have it once the program has loaded (see
  [An arena in a buffer of your own](../../concepts/memory.html#an-arena-in-a-buffer-of-your-own)).

### 8. Give the heap stack space it doesn't need

The shadow stack takes 2 KB, and llvm-mos keeps 1 KB between the heap and the soft stack. A
program that needs less can give some of it back to the heap: [The stacks](#the-stacks).

### 9. Use the 8 KB under the KERNAL, or an REU

The RAM under the KERNAL ROM adds 8,065 bytes for data:
[8 KB more](#kb-more-the-ram-under-the-kernal). For more than that, a RAM Expansion Unit keeps data
outside the 64 KB and copies it in a piece at a time
([Memory beyond 64 KB](build-for-c64.html#memory-beyond-64-kb-an-reu)).

## The stacks

A program on a C64 has three stacks, and they share the 50 KB with everything else:

```text
$0100-$01FF  page 1: the processor's own stack, every call's return address

$0801                                                             $CFFF
+-------+--------------------------+----------->   <1 KB>  <-------------+
| code  | statics, with the 2 KB   | heap, grows    reserve   soft stack, |
|       | shadow stack among them  | up                       grows down  |
+-------+--------------------------+----------->           <-------------+
```

| Stack | What is on it | Size |
|---|---|---|
| The [shadow stack](../../concepts/glossary.html#shadow-stack) | The object references in local variables of compiled C# | 2 KB, part of the program's size |
| The soft stack | What llvm-mos's code can't keep at fixed addresses | Above the heap. The soft stack ends where the heap does: 1 KB below where the stack was at the first allocation |
| The processor's stack | Every call's return address | Page 1; the stack check counts 245 bytes |

A program that keeps few objects in local variables can take some of the shadow stack's 2 KB back,
and a program whose calls go deep can have more. llvm-mos also keeps 1 KB between the heap and the
stack. A project sets both, in bytes, and the heap gets what they give back:

```xml
<ZeroC64ShadowStack>384</ZeroC64ShadowStack>
<ZeroC64StackReserve>512</ZeroC64StackReserve>
```

The link fails when a program's code and statics end closer to the stack than that reserve. The
build then says the program "doesn't fit in a C64's memory with room for its soft stack: its code
and statics end less than the stack reserve (1024 bytes, or --stack-reserve) below the stack".

Past it, nothing stops a stack running into the memory below it, so measure first: fill the stacks
with a pattern, run the program, and see how much of the pattern is left. The project's own stack
check does that; it is in the repository's scripts only
([In the zero-csharp repository](#in-the-zero-csharp-repository)). What it found:

- `SmallStack`, recursing 256 bytes deep, used 447 of 1,180 bytes of soft stack, 104 of 245 of the
  processor's stack and 60 bytes of shadow stack (of the 1,024 it has in a build with the check,
  whose code takes the rest of the 2 KB).
- In deep recursion the processor's stack runs out first: 700 bytes deep takes 225 of its 245.

A program that does run off a stack corrupts memory, and may crash or hang.

## 8 KB more: the RAM under the KERNAL

Under the KERNAL ROM (the C64's operating system), at `$E000`, there is 8 KB of RAM that a program
can't normally see. `C64.KernalRom = false` switches the ROM out, and `C64.RamUnderKernal` is that
RAM, 8,065 bytes, to read and write like any other memory:

<!-- sample: samples/C64RomOut.cs rom-out -->
```csharp
C64.KernalRom = false;
// Now the RAM is there, to read and write like any other memory.
bool same = true;
for (int i = 0; i < ram.Length; i++)
    same &= ram[i] == Pattern(i);
Console.WriteLine("Printed with the KERNAL ROM out.");
```

The KERNAL goes on working: printing, `In.ReadLine`, its interrupt (the keyboard, `C64.Ticks`) and
anything else that calls it. The program's end switches the ROM back in.

- **Writing to that RAM works with the ROM in too.** Reading then gives the ROM's bytes.
- **Each KERNAL call costs about 100 cycles more** while the ROM is out.
- **Code of your own that switches memory** with the processor port at `$01` should put back what it
  found there.

How it works: the RAM at the KERNAL's own jump table and interrupt vectors, which the 6502 reads
while the ROM is out, sends each call and each interrupt to a few lines in the program that switch
the ROM in for it and out again. That costs the cycles above, and the RAM above `$FF80`, which is
why the program gets 8,065 bytes rather than 8,192.

## Faster multiplication

The 6502 can't multiply: each multiplication of two `int`s is a loop of shifts and adds, about 1,100
processor cycles for two 16-bit numbers. A program that multiplies a lot can trade 1 KB of RAM for a
table of quarter squares, which takes about 700 (`a * b = f(a + b) - f(a - b)`, with `f(m)` the
table's `m * m / 4`):

```xml
<ZeroC64FastMultiply>true</ZeroC64FastMultiply>
```

It changes every multiplication of 32-bit numbers in the program (C#, F# and the program's own C),
and gives the same results. A language model in F#, which scales every row of its weights and
multiplies in its attention, runs 11% faster with it.

## What the samples take

These are the project's own C64 programs and what they leave for heap and stack. The Small samples
are tests written to fit: each covers a piece of what the larger samples check. They give an idea
of what fits:

| Sample | Size | What is left for heap and stack |
|---|---|---|
| `Tiny`, `Minimal` | 6 KB | 44 KB |
| `Hello` | 8 KB | 42 KB |
| `QuizStep1`, `SmallNativeSource` | 12 KB | 38 KB |
| `VirtualTest` | 14 KB | 36 KB |
| `SmallLayouts`, `SmallDot`, `SmallStack`, `QuizStep2`, `SmallNative` | 16 to 18 KB | 32 to 34 KB |
| `SmallKeys`, `SmallUnaligned` | 20.5 to 22 KB | 28 to 29.5 KB |
| `C64Reu`, `C64RomOut`, `SmallEncoding`, `SmallParsing` | 23 to 25.5 KB | 24.5 to 27 KB |
| `SmallVectors`, `SmallDicts`, `SmallExceptionTrace`, `Refs`, `SmallOutOfMemory` | 28 to 31 KB | 19 to 22 KB |
| `Paddles`, `SmallScratchBuffer`, `SmallStrings` | 32 to 33.5 KB | 16.5 to 18 KB |
| `SmallGuids`, `SmallIntegers`, `SmallStrDicts`, `SmallFormatScope`, `SmallDecimalFormats`, `SmallText`, `C64Demo`, `SmallArena`, `SmallUnicode`, `SmallObjects` | 34 to 37 KB | 13 to 16 KB |
| `SmallEquality`, `SmallBuilders`, `SmallFibers` | 39 to 40 KB | 10 to 11 KB |
| `SmallLists`, `SmallDoubleFormats`, `SmallChannels` | 41 to 42 KB | 8 to 9 KB |
| `SmallOrdering`, `SmallUtf8Parsing` | 43 KB | 7 KB |
| `SmallFloats`, `SmallScratch`, `SmallTrig`, `SmallCatches` | 44 to 44.5 KB | 5.5 to 6 KB |
| `SmallGuidParsing`, `SmallMath`, `SmallFormats` | 46 to 46.5 KB | 3.5 to 4 KB |
| `SmallConsoleError`, `SmallDoubles` | 47.3 to 47.4 KB | 2.6 to 2.7 KB |

The size includes the 2 KB shadow stack.

## What the build already does

The build already favors size everywhere: the C# compiler runs with `--Os`, every function is marked
to be compiled for size, and llvm-mos optimizes the whole program at link time, which makes it a fifth
smaller again.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

`./test.sh --c64` builds the samples in the table above. It checks each against the same program on
master, and fails when one grows by more than 256 bytes (`scripts/sizes.sh`). The Small samples each
cover a piece of what `Strings`, `Casts`, `Collections` and the other large samples check.
`tests/c64-libm` checks on llvm-mos's 6502 simulator that `Math`'s functions give the same bits as on
a PC.

### Measure the stacks

`ZERO_STACK_CHECK=2 ./build.sh --c64 <Sample>` builds a program that fills its stacks with a pattern,
and `./run.sh --c64 <Sample>` then says at exit how much of each stack the run used:

```text
Stack check: soft stack used 447 of 1180 bytes
Stack check: processor stack used 104 of 245 bytes
Stack check: shadow stack used 60 of 1024 bytes
```

That is `SmallStack` recursing 256 bytes deep. Level 2 adds the code that prints numbers, so the
biggest samples may not fit with it.

`ZERO_STACK_CHECK=1 ./test.sh --c64` builds every sample with the check and stops any whose run left
less than an eighth of a stack (exit code 134), on DOS and the microcontrollers too
(`zerocore/native/stack-check.h`). On the C64 the check's code, about 800 bytes, comes out of the
shadow stack, which has 1,024 in those builds, or the biggest samples would have no heap left.

It finds a near miss on the inputs the tests give. A program that does run off a stack corrupts
memory and may crash or hang before it reaches its exit, where the check is made, and a program
stopped by `Environment.FailFast` isn't checked.

See also: [Build for the Commodore 64](build-for-c64.html) and [Memory without a GC](../../concepts/memory.html).
