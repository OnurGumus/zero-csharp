---
title: Fit big data and big programs on the X16
index: 6
---

# Fit big data and big programs on the X16

The X16 has 38 KB of ordinary memory for your program and its data, and 512 KB or more that it reaches a piece, called
a **bank**, at a time. You can put [your data](#keep-data-in-the-x16s-banked-ram) there yourself. The build puts
[code](#fit-a-large-program-on-the-x16) there by itself when the program is too big, and you can help it.

## Keep data in the X16's banked RAM

A program for the Commander X16 has 38 KB for its code and all its ordinary objects. The machine has
much more memory, 512 KB to 2 MB, but the processor can see only 8 KB of it at a time. Such a piece of
8 KB is called a **bank** ([The memory](build-for-cx16.html#the-memory)). An ordinary array can't be
there, because its elements would disappear whenever another bank is switched in.

The library has two collections that keep their elements in the banks: `BankedArray<T>` and
`BankedList<T>`. Under them is `Banks`, which copies bytes.

### A large array

This counts the prime numbers below `n`. It needs one flag for each number, and for 60,000 numbers
that is more than the 38 KB:

<!-- sample: samples/BankedDemo.cs sieve -->
```csharp
// Primes below n, with the flags in banked RAM: flag[i] is 1 for a composite.
static int CountPrimes(int n)
{
    BankedArray<byte> composite = BankedArray<byte>.Create(n);
    int count = 0;
    for (int i = 2; i < n; i++)
    {
        if (composite[i] != 0)
            continue;
        count++;
        for (int j = i * 2; j < n; j += i)
            composite[j] = 1;
    }
    return count;
}
```

`BankedArray<byte>.Create(n)` reserves the room and fills it with zeros. After that you use it with
`[i]`, like an array. An index out of range stops the program, as it does for a `List<T>`.

Each access switches the bank, copies one element and switches back. That takes a few hundred cycles
of the processor, against a few for an ordinary array. When you need many elements, copy them all at
once:

```csharp no-sample
BankedArray<int> counts = BankedArray<int>.Create(100000);   // 400 KB, zeroed
counts[5]++;

Span<int> part = stackalloc int[50];
counts.Read(0, part);       // elements 0 to 49, in one copy
part[0] = 7;
counts.Write(0, part);      // and back
```

- **The element type** can be a number or a struct, but it must not contain a reference to an object
  or a string. C# calls such a type unmanaged. An element may lie across the border between two banks.
- **If the banks are full,** `Create` returns an array that isn't there. Check `counts.IsCreated`.

### A list that grows

`BankedList<T>` has `Add`, `AddRange`, `[i]`, `Read`, `RemoveAt` and `Clear`:

```csharp no-sample
BankedList<int> scores = BankedList<int>.Create();
for (int i = 0; i < 5000; i++)
    scores.Add(i * 10);
int last = scores[scores.Count - 1];      // 49990
```

The variable `scores` is a **handle**, a small value that points to the list. If you copy it, both
copies are the same list, as with a `List<T>`.

When the list is full, it doubles its size. If it was the last thing that took room in the banks, it
grows where it is. Otherwise it moves to a new place, and the old place stays reserved until you free
it as the next section shows. So create the list that will grow most last.

### Free the room again

There is no garbage collector for the banks. Room is handed out from front to back, and you take it
back in the opposite order. Remember the position with `Banks.Mark()`, and go back to it later:

```csharp no-sample
int mark = Banks.Mark();
BankedArray<int> level = BankedArray<int>.Create(20000);
// ... play the level ...
Banks.Release(mark);        // level must not be used after this
```

`Banks.Reset()` takes back everything. `Banks.Available` says how many bytes are left. `Banks.Alloc(count)`
reserves bytes for your own use and returns their address.

<a id="banked-ram"></a>

### Copy bytes yourself

`Banks` treats all the banks as one long row of bytes, numbered from 0. `Banks.Size` is how many there
are:

```csharp no-sample
Banks.Write(100000, tile);  // an address in all the banks, one after another
Banks.Read(100000, tile);
Banks.Fill(0, Banks.Size, 0);
int b = Banks.Peek(5);          // -1 outside the banks
```

```text
 Banks.Write(100000, tile)

 address 100000 = bank 13, offset 1696   (8192 bytes a bank; address 0 is
                                          bank 1 when there are no code banks)

  fixed RAM            window $A000            banked RAM
  +--------+   copy   +-----------+   bank    +--------+--------+-----
  | tile[] | -------> | bank 13   | <-------- | bank 12| bank 13| ...
  +--------+          +-----------+  switched +--------+--------+-----
                                     back after
```

- A copy may cross from one bank into the next.
- A copy that doesn't fit in the banks returns `false` and does nothing.
- At the start the banks hold whatever was in them, so don't expect zeros.
- **Don't mix the two ways by accident.** `Banks.Write` to an address of your choice can overwrite a
  `BankedArray`. Get the address from `Banks.Alloc` if the program uses both.

The emulator starts with 512 KB. The X16's system keeps bank 0, which leaves 63 banks for you. With 2
MB there are 255. If your program is so big that the build put [code in
banks](#fit-a-large-program-on-the-x16), that code comes first, and you have that many fewer.

During the copy the interrupts are off, and `Banks` puts back the bank that was there before. The bank
is chosen by the byte at address `$00`.

<a id="loading-a-file-into-the-banks"></a>

### Load a file into the banks

`Banks.Load` reads a whole file from the disk straight into the banks. It returns the number of bytes,
or -1 if it can't:

```csharp no-sample
int length = Banks.Load(0, "level1.bin");     // or "data/level1.bin"
```

This needs far less code than `File`. A program that only loads a file was 6 KB with `Banks.Load` and
24 KB when it read the file with `File` and wrote it to the banks.

- The name must be ASCII, and it starts from the current folder of the drive the program came from.
- **Leave enough room.** The length isn't known before the file is read. A file longer than the banks
  from that address on overwrites what is there.

See also: [Use files on the X16](use-files-on-the-x16.html). The samples are
[`BankedDemo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/BankedDemo.cs) and
[`BankedListDemo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/BankedListDemo.cs).

## Fit a large program on the X16

A program for the Commander X16 runs in 38 KB of ordinary memory. When its code is bigger than that,
the build moves some of the methods into the machine's other memory, 8 KB pieces called **banks**
([The memory](build-for-cx16.html#the-memory)). You don't have to do anything for it, and your code
doesn't change.

You need this part in three cases: the build prints a line about a method that is too large, the
program has too little memory left when it runs, or you want to know why there is a second file.

### Keep the .BNK file with the program

A program with code in banks has two files. `Game.prg` is the program, and `GAME.BNK` holds the banks.
The second name is the program's name in capitals, at most 12 characters. When the program starts, it
loads the `.BNK` file from the disk it came from.

So the two files have to stay together, in the folder you give x16emu with `-fsroot`, or on the SD
card. A program that fits in the 38 KB has no `.BNK` file.

<a id="large-methods"></a>

### Split a large method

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

### Ask for more heap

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
large array out of the way, use a [`BankedArray<T>`](#keep-data-in-the-x16s-banked-ram). To make the code
itself smaller, see [what each feature costs](../c64/fit-in-50-kb.html#what-each-feature-costs).

<a id="code-in-banks"></a>

### How the build moves code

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


