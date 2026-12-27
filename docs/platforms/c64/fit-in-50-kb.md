---
title: Fit in 50 KB
index: 4
---

# Fit in 50 KB

A Commodore 64 gives your program about 50 KB of memory, from the address `$0801` to `$CFFF`. The
code, the data and everything the program allocates while it runs share that space. So a program can
fail in two ways: it is too big to build, or it builds and then runs out of memory.

This page shows how to see how big your program is, which C# features are expensive, and how to make
the program smaller. [Build for the Commodore 64](build-for-c64.html) shows how to make the first
build.

## See how big your program is

The build makes `Hello.prg`, which holds the program's code and the data it starts with. Its size on
disk is the first number to look at. Hello world is 8 KB.

In memory the program takes about 2 KB more than its file. Fields that start as zero aren't stored in
the file, but they need room when the program runs. The largest of them is the
[shadow stack](#the-stacks), 2 KB in which the compiled code keeps references to your objects.

What is left after that is for the **heap**, the memory that `new` takes objects from, and for local
variables:

```text
 $0801                                                         $CFFF
 +--------------------+-----------------+--------------------------+
 | the .prg file:     | fields that     | what is left: the heap   |
 | code and data      | start as zero,  | and local variables      |
 |                    | 2 KB or more    |                          |
 +--------------------+-----------------+--------------------------+
```

So a file of 48 KB leaves almost nothing to run in, although it is smaller than 50 KB.

To see exactly where your program ends, look for `__heap_start` in the file `Hello.prg.elf`, which the
build puts beside `Hello.prg`:

```bash
llvm-nm -n bin/Release/zero03/c64/Hello.prg.elf
```

`__heap_start` is the address where the heap begins. For hello world it is `$2F86`, 10 KB after the
start of the program. The other lines are your methods and where each one starts, so the distance to
the next line is a method's size. `llvm-nm` came with the build's tools: it is in the `bin` folder of
`llvm-mos-...` in the [tools cache](../build-for-another-target.html#targets-that-download-tools).

If the program is too big to build at all, the build stops and says by how much:

```text
zero-bitcode: Strings doesn't fit in a C64's memory:
  too big by 99789 bytes
```

## What each feature costs

On a PC, .NET's library is already installed, and nobody asks how big `ToString` is. Here every
library function your program calls is copied into it. A function you don't call costs nothing.

The table says how much a feature adds. Each number is the difference between two small programs, one
with the feature and one without it. The collections and strings were measured in a program that
already had an [arena](../../reference/glossary.html#arena), a block of memory that is freed all at
once.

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

Each kind of collection counts separately. `ArenaList<int>` and `ArenaList<byte>` are two pieces of
code, so using both costs more than using one of them twice.

## Make it smaller

The build already optimizes for size everywhere, so what remains is what your program asks for. These
are the changes that help, the biggest savings first.

### 1. Use whole numbers, or float

The 6502 can't calculate with fractions. Software does it instead, and the software for `double` is
much larger than the one for `float`:

| What you use | What it takes |
|---|---|
| Arithmetic on `double` | 22 KB |
| Arithmetic on `float` | 4.5 KB |
| Printing either | 24.5 KB more, for the code that finds the exact digits |
| `double.Parse` | 42 KB, which leaves room for little else |

A program that calculates with `double` and prints the result doesn't fit. With `float` it fits, with
about 6 KB left. So use whole numbers where you can. For example, count cents and not euros.

### 2. Call few Math functions

Each function of `Math` brings its own code, 6.5 to 16.5 KB. The `float` versions in `MathF` calculate
in `double` inside, so they are no way around it. Two or three of these functions fill the machine. If
you need sines for a game, a table of numbers calculated in advance is far smaller.

The results are the same bits as on a PC, with two exceptions that make the functions fit:

- `Math.Pow` can differ in the last digit: it is within 1 unit in the last place of the exact answer.
- `Math.Sin`, `Cos` and `Tan` of a number above about 1.6 million give a value between the right
  limits, but not the true one.

### 3. Use the ASCII methods of char

`char.IsLetter`, `IsDigit`, `IsUpper`, `IsLower` and `GetUnicodeCategory` know every character in
Unicode, and the table they need is 16.5 KB. For text typed on a C64 you don't need it.
`char.IsAsciiDigit`, `IsAsciiLetter`, `IsAsciiLetterUpper` and the others with `Ascii` in the name are
plain comparisons and need no table. `IsWhiteSpace` and `IsControl` don't need it either.

### 4. Parse numbers with TryParse(s, out v)

`int.TryParse(s, out v)` costs 4 KB, for a string or a span. Two similar calls cost much more, because
they bring a general parser that understands every number format:

- A call with a `NumberStyles` argument adds 10 KB.
- `int.Parse(span)` has a `NumberStyles` argument too, an optional one that you don't see. Use
  `TryParse(span, out v)` instead.

A program that makes both kinds of call has both parsers, about 3.5 KB more than the general one alone.

### 5. Use the same collection types everywhere

`Dict<int, int>` costs 7.5 KB, and a `Dict` with other types costs its own. If two parts of the program
can share one type, the second one is free.

### 6. Write bytes instead of strings

A C# string holds 16-bit characters. `Console.Write` translates them to UTF-8 on the way out, which
takes about 1 KB of code. A program that prints only ASCII can avoid that and write bytes:

```csharp no-sample
Out.WriteUtf8("Ready\n"u8);
Out.Flush();
```

`Out` is [the library's own class for output](../../reference/glossary.html#out-and-in). It collects
the text first, and `Out.Flush()` makes it appear at once.

### 7. Give arenas small blocks

This saves heap, not code. An arena takes memory from the heap in blocks of 4 KB unless you say
otherwise. On this machine ask for 1 KB:

```csharp no-sample
Arena arena = Arena.Create(1024);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="a fragment"
let arena = Arena.Create 1024un
```

Memory really does run out here, so decide what should happen then:

- `Arena.Create(..., throwOnOutOfMemory: true)` makes the arena throw an exception that says so
  ([Catch arena mistakes](../../memory/checks/catch-arena-mistakes.html)).
- `maxCapacity` sets the most an arena may take, so that it leaves some of the heap to the others.
- `Arena.FromBuffer` over a static buffer puts the arena's memory among the program's own data. If the
  program loads, the arena has its memory
  ([An arena in a buffer of your own](../../memory/arenas/work-with-an-arena.html#put-an-arena-in-your-own-buffer)).

### 8. Take memory back from the stacks

The program reserves 2 KB for the shadow stack and 1 KB between the heap and the other stack. Many
programs need less. [The stacks](#the-stacks) shows how to give the rest to the heap.

### 9. Move data out of the 50 KB

8,065 bytes of data fit in the RAM under the operating system's ROM, and hundreds of KB fit in a memory
expansion. [Use memory beyond the C64's 50 KB](use-more-c64-memory.html#use-memory-beyond-the-c64s-50-kb) shows both.

## The stacks

A **stack** is where a program keeps the local variables of the methods that are running, and where it
finds its way back when a method returns. On a PC there is one, of a megabyte or more, and you rarely
think about it. A C64 program has three small ones:

| Stack | What is on it | Size |
|---|---|---|
| The processor's own stack | the address to return to, for every call | 256 bytes at `$0100`, of which about 245 are usable |
| The soft stack | the local variables that the compiler couldn't give a fixed address | what the heap leaves free, at the top of memory |
| The [shadow stack](../../reference/glossary.html#shadow-stack) | references to objects in local variables | 2 KB, part of the program's size |

The heap grows up from the end of the program, and the soft stack grows down from the top. The heap
stops 1 KB below where the stack was at the first allocation, and that 1 KB is the reserve:

```text
$0801                                                             $CFFF
+-------+--------------------------+----------->   <1 KB>  <-------------+
| code  | fields, with the 2 KB    | heap, grows    reserve   soft stack, |
|       | shadow stack among them  | up                       grows down  |
+-------+--------------------------+----------->           <-------------+
```

A program that keeps few objects in local variables, and whose methods don't call each other deeply,
can make both sizes smaller. The heap gets what they give back. The numbers are bytes, in the project
file:

```xml
<PropertyGroup>
  <ZeroC64ShadowStack>384</ZeroC64ShadowStack>
  <ZeroC64StackReserve>512</ZeroC64StackReserve>
</PropertyGroup>
```

A program with very deep calls can make them bigger instead.

**Nothing stops a stack that grows too far.** It runs into the memory beside it, and the program may
crash, hang or calculate nonsense. So leave a margin. These measurements of the test program
`SmallStack` give an idea of what is used:

| What it does | Soft stack | Processor's stack | Shadow stack |
|---|---|---|---|
| calls itself until 256 bytes of data are on the stack | 447 of 1,180 bytes | 104 of 245 | 60 bytes |
| the same with 700 bytes | | 225 of 245 | |

When a method calls itself many times, the processor's stack is the first to run out, and its size is
fixed. Use a loop for anything that goes deep.

If the program's code and fields end too close to the top, there is no room for the reserve, and the
build stops. The message says the program "doesn't fit in a C64's memory with room for its soft stack:
its code and statics end less than the stack reserve (1024 bytes, or --stack-reserve) below the
stack". Make the program smaller, or the reserve.

## What fits: the sizes of real programs

These are the project's own C64 programs. The ones that start with `Small` are tests, each for one part
of the library. The size includes the 2 KB shadow stack.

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

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

`./test.sh --c64` builds the samples in the table above. It checks each against the same program on
master, and fails when one grows by more than 256 bytes (`scripts/sizes.sh`). The Small samples each
cover a piece of what `Strings`, `Casts`, `Collections` and the other large samples check.
`tests/c64-libm` checks on llvm-mos's 6502 simulator that `Math`'s functions give the same bits as on
a PC. They come from musl's math library, the one UEFI programs use; `Math.Pow` is fdlibm's, without
tables. The samples `SmallMath` and `SmallTrig` show how many of the functions fit together.

To favor size, the C# compiler runs with `--Os`, every function is marked to be compiled for size, and
llvm-mos optimizes the whole program at link time, which makes it a fifth smaller again.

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

See also: [Build for the Commodore 64](build-for-c64.html), [Use memory beyond the C64's 50
KB](use-more-c64-memory.html#use-memory-beyond-the-c64s-50-kb) and [Memory without a GC](../../memory/index.html).
