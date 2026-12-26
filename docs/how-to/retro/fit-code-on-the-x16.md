---
title: Fit a large program on the X16
index: 15
---

# Fit a large program on the X16

A program for the Commander X16 runs in 38 KB of ordinary memory. When its code is bigger than that,
the build moves some of the methods into the machine's other memory, 8 KB pieces called **banks**
([The memory](build-for-cx16.html#the-memory)). You don't have to do anything for it, and your code
doesn't change.

You need this page in three cases: the build prints a line about a method that is too large, the
program has too little memory left when it runs, or you want to know why there is a second file.

## Keep the .BNK file with the program

A program with code in banks has two files. `Game.prg` is the program, and `GAME.BNK` holds the banks.
The second name is the program's name in capitals, at most 12 characters. When the program starts, it
loads the `.BNK` file from the disk it came from.

So the two files have to stay together, in the folder you give x16emu with `-fsroot`, or on the SD
card. A program that fits in the 38 KB has no `.BNK` file.

<a id="large-methods"></a>

## Split a large method

The build can only move a whole method, and only if it is at most 8 KB (8192 bytes). A larger one stays
in the 38 KB, however many banks are free. `Main` gets there easily: 50 lines of C# can become 13 KB,
because 6502 code is long, and because the compiler copies small methods, and methods that are called
only once, into the method that calls them.

When space is short, the build names such methods:

```text
[cx16]   Game: Game_Program__Main is 13168 bytes, too large for a bank (8192 at most): it stays in fixed
RAM. Split it, with [MethodImpl(MethodImplOptions.NoInlining)] on the parts, and they can move.
```

`Game_Program__Main` is the program, the class and the method. "Fixed RAM" is the 38 KB. The size was
measured before anything was moved. A program that fits as it is doesn't get this line.

Split the method, and **mark each part** with `NoInlining`, so that the compiler doesn't copy it back:

```csharp no-sample
using System.Runtime.CompilerServices;

static class Program
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void LoadLevel() { /* ... */ }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void DrawLevel() { /* ... */ }

    public static int Main()
    {
        LoadLevel();
        DrawLevel();
        return 0;
    }
}
```

The attribute is what makes it work. This was measured with a sample whose `Main` is 13 KB. The **heap**
is the memory that `new` takes objects from:

| `Main` | Largest method | Heap left |
|---|---|---|
| as it is | 13,168 bytes | 4,876 bytes |
| in three parts, not marked | 12,994 bytes | 548 bytes |
| in three parts, marked | 6,940 bytes, in a bank | 6,828 bytes |

- **Where to cut:** between things that happen one after another, such as setting up, one level and the
  end. Don't cut inside a loop that runs often, because a call into a bank takes about 33 cycles more.
  A part that is called once a frame doesn't notice that. One that is called for every pixel does.
- **Data between the parts** goes through parameters and return values, or through `static` fields.
- **If a part is still too large,** the build names it again. Split it further.

Marking the library's own methods in the same way was tried. It made one sample smaller and another
larger, so the library doesn't do it for you.

<a id="more-heap"></a>

## Ask for more heap

The memory left after the code and the data is the heap. When the build moves code into banks, it tries
to leave 4 KB of heap. If your program allocates more than that, ask for it in the project file, in
bytes:

```xml
<PropertyGroup>
  <ZeroCx16Heap>9000</ZeroCx16Heap>
</PropertyGroup>
```

The build then moves more methods into banks, as long as there are methods to move. If it gets less
than you asked for, or less than 3 KB, it says how much there is.

Only code moves by itself. Your data stays in the 38 KB, and so do the heap and the stack. To move a
large array out of the way, use a [`BankedArray<T>`](use-banked-ram-on-the-x16.html). To make the code
itself smaller, see [what each feature costs](fit-in-50-kb.html#what-each-feature-costs).

<a id="code-in-banks"></a>

## How the build moves code

1. The build links the program once with room to spare, to see how big each function is. It counts the
   program's own functions, those of the math library, and the code that calculates with floating point,
   which is about 25 KB in a program that uses `double`. (That code comes from the compiler's library,
   `libcrt.a`, in the form of LLVM IR, so it can be moved like the rest.)
2. It moves the largest functions, from 150 bytes up to 8 KB, until the program should fit with 4 KB to
   spare, and links again. A method that nearly fills a bank gets one to itself. If the final code
   is too large for that bank, the build keeps the method in fixed RAM and tries other methods.
   Once the program links, it goes on as
   long as less than 4 KB are left for the heap, and it keeps the result that left the most. So such a
   build takes a few links more.
3. Each moved function `f` gets a new name, `f__bank`, and its code is placed at `$A000`, the start of
   the window. A small function with the old name `f` stays behind and switches to the right bank:

```text
 fixed RAM                                 bank 3, at $A000
 +------------------------------+          +-------------------+
 | caller: f()                  |          | f__bank:          |
 | f:  save bank register ($00) |  calls   |   the real code   |
 |     select bank 3            | -------> |                   |
 |     call f__bank             | <------- |   return          |
 |     put the old bank back    |          +-------------------+
 +------------------------------+
```

Every call goes through the small function, also calls through a delegate, a function pointer or an
interface. That is why nothing else in the program has to change. Each small function takes 40 bytes of
the 38 KB.

A call into a bank costs about 33 cycles more. That was measured in x16emu with 60,000 calls of a small
function: one call took 407 cycles without a bank and 440 with one, so a method that does very little
gets 8% slower. The build moves the largest functions, and those are rarely the ones that are called
most often.

At the start, the program loads the `.BNK` file with a single call of the X16's system, which goes on
into the next bank when one is full. The banks for your own data come after the ones with code, so
`Banks` has that many fewer.

See also: [Build for the Commander X16](build-for-cx16.html) and [Keep data in banked
RAM](use-banked-ram-on-the-x16.html).
