---
title: More memory and more speed on the C64
index: 5
---

# More memory and more speed on the C64

When a program has outgrown the C64, there are two separate problems. If it doesn't fit, it can keep data
[outside the normal 50 KB](#use-memory-beyond-the-c64s-50-kb). If it is too slow, a few operations usually take most
of the time, and [there is a faster way for each](#make-a-c64-program-faster).

First try to [make the program smaller](fit-in-50-kb.html). Smaller code is often faster too.

## Use memory beyond the C64's 50 KB

A program on the Commodore 64 gets about 50 KB for its code and its data together. If your data
doesn't fit beside the code, there are two more places for it:

| Where | How much | What it needs |
|---|---|---|
| The RAM under the KERNAL ROM | 8,065 bytes | nothing: every C64 has it |
| A RAM Expansion Unit (REU) | 128 KB to 16 MB | a cartridge, a C64 Ultimate, or an option of the VICE emulator |

Only data can go there, not the program's code or its ordinary objects. If the code is what is too
big, [Fit in 50 KB](fit-in-50-kb.html) says how to make it smaller.

<a id="kb-more-the-ram-under-the-kernal"></a>

### The 8 KB under the KERNAL

The KERNAL is the C64's operating system. (That is how Commodore spelled it.) It reads the keyboard
and writes to the screen, and it is stored in ROM at the address `$E000`. The C64 also has RAM at the
same addresses. The processor sees one of the two at a time, and normally it sees the ROM.

`C64.KernalRom = false` switches the ROM out, so that the RAM appears in its place.
`C64.RamUnderKernal` is that RAM as a `Span<byte>`, a view of memory that you use like an array.

First write something there. Then switch the ROM out and read it back. In this example, `ram` is
`C64.RamUnderKernal`, and it was filled with the numbers that `Pattern` returns:

<!-- sample: samples/C64RomOut.cs rom-out -->
```csharp
C64.KernalRom = false;
// Now the RAM is there, to read and write like any other memory.
bool same = true;
for (int i = 0; i < ram.Length; i++)
    same &= ram[i] == Pattern(i);
Console.WriteLine("Printed with the KERNAL ROM out.");
```

The last line shows that the KERNAL goes on working while its ROM is out. Printing, `In.ReadLine`,
the keyboard and `C64.Ticks` all still work, because the library switches the ROM in for each of these
calls and out again afterwards. When the program ends, the ROM is switched back in for you.

- **Reading needs the ROM out, and writing doesn't.** A write always reaches the RAM. A read with the
  ROM in gives the ROM's bytes, so your data looks wrong, but it is still there.
- **Each call of the KERNAL costs about 100 cycles more** while the ROM is out.
- **Code of your own that switches memory** through the processor port, the byte at address `$01`,
  should put back the value it found there.

There are 8,192 bytes under the ROM, and you get 8,065 of them. The processor looks for the KERNAL's
interrupt routine at fixed addresses at the end of this area, also while the ROM is out. The library
keeps a few lines of code there, above `$FF80`, that switch the ROM in for each call and each
interrupt.

<a id="memory-beyond-64-kb-an-reu"></a>

### Hundreds of kilobytes in an REU

A RAM Expansion Unit is a cartridge with memory of its own. Commodore's were the 1700 (128 KB), the
1764 (256 KB) and the 1750 (512 KB), and the C64 Ultimate has one built in with up to 16 MB. The 6502
can only address 64 KB, so your program can't use this memory directly. What it can do is copy a piece
from the REU into its own memory, work on it, and copy it back:

```text
  C64 memory, 64 KB                    REU, for example 512 KB
  +---------------+                    +----------------------+
  | your program  |                    |                      |
  | 300 bytes     | <--- Reu.Read ---  | 300 bytes at $FF80   |
  |               |  --- Reu.Write --> |                      |
  +---------------+                    +----------------------+
```

`C64.Reu.Write(address, bytes)` copies to the REU and `C64.Reu.Read(address, bytes)` copies from it.
The address counts bytes from the start of the REU:

<!-- sample: samples/C64Reu.cs reu -->
```csharp
Span<byte> bytes = stackalloc byte[300];
for (int i = 0; i < bytes.Length; i++)
    bytes[i] = (byte)(i * 7);
// Across the boundary between the first and the second 64 KB.
C64.Reu.Write(0xFF80, bytes);

Span<byte> back = stackalloc byte[300];
C64.Reu.Read(0xFF80, back);
```

The copying is done by the REU itself, one byte in each processor cycle. A kilobyte takes about a
millisecond.

`C64.Reu.Size` gives the size in bytes, or 0 when there is no REU. Check it first, so that your
program can say what is missing:

```csharp no-sample
if (C64.Reu.Size == 0)
{
    Console.WriteLine("This program needs an REU.");
    return;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="calls the C64 hardware"
if C64.Reu.Size = 0 then
    Out.Line "This program needs an REU."
else
    Out.Line "Found an REU."
```

- To find the size, the library writes one byte at each of nine addresses and then puts back what was
  there.
- An address past the end of the REU starts again at 0. So on a smaller REU than you expected, one
  piece of data can overwrite another without an error.

#### Switch the REU on

In VICE, an option adds an REU. A second one fills it from a file before the program starts:

```bash
x64sc -reu -reusize 512 bin/Release/zero03/c64/Hello.prg
x64sc -reu -reusize 512 -reuimage data.reu bin/Release/zero03/c64/Hello.prg
```

On a C64 Ultimate, switch the REU on in its menu. You can load a file into it from the file browser.

<a id="a-language-model"></a>

### An example: a language model

[`samples/C64Llm`](https://github.com/OnurGumus/zero-csharp/tree/master/samples/C64Llm) uses both
kinds of memory to run stories260K, a language model made by Andrej Karpathy, on a C64. The model has
260,000 parameters, the numbers it learned in training, and they are far too many for 50 KB. They stay
in an REU of 512 KB or more, and the program copies in the part it needs next.

You type the start of a story and the program goes on with it, about one minute for each token, which
is a word or a piece of one. It picks each token by chance, weighted by how likely the model finds it,
so every story is a new one:

<video controls preload="none" poster="../../img/c64-llm.jpg" style="width:100%;max-width:720px;border-radius:8px" aria-label="An F# language model telling a story on a Commodore 64, in VICE, sped up">
  <source src="../../img/c64-llm.mp4" type="video/mp4" />
</video>

The video shows a story of 23 tokens, which took 28 minutes of C64 time. It was recorded in VICE and
sped up, with the program's F# beside it.

The program is written in F# and calculates in whole numbers only. From the library it uses `C64.Reu`,
`C64.KernalRom` and `Kernels.DotI8`, which multiplies two rows of small numbers and adds up the
results. The same program also answers questions, with another model of the same shape that was trained
for it. That takes about 15 minutes a question, and it says "I don't know." to what it can't know. The
sample's README says how to build and run both.

See also: [Fit in 50 KB](fit-in-50-kb.html) and [Run a language model](../../guides/speed/run-a-language-model.html).

## Make a C64 program faster

The Commodore 64's processor does about a million simple steps, called **cycles**, in a second. A
program that draws 50 pictures a second has about 20,000 cycles for each one, and some ordinary C#
uses thousands of them. This part says what is slow, and shows three ways to get time back: a faster
multiplication, switching off the operating system's interrupt, and C or assembly for one hot loop.

### What things cost

| Operation | Cost |
|---|---|
| `C64.Peek`, `C64.Poke` | One load or store, a few cycles |
| `C64.Print` | About 170 cycles a character. A full line of 40 takes a third of a frame |
| Multiplying two `int`s that hold 16-bit numbers | About 1,100 cycles |
| `C64.Reu.Read`, `C64.Reu.Write` | One cycle a byte, about a millisecond for a KB |
| The KERNAL's interrupt | About a tenth of all the processor's time |

Two rules follow from this. Redraw only what has changed, not the whole screen. And avoid
multiplication and division in code that runs often: keep a running sum, or shift (`x << 3` is `x * 8`).

### Faster multiplication

The 6502 has no instruction that multiplies. Each multiplication of two `int`s becomes a loop of
shifts and additions, which takes the 1,100 cycles from the table. If your program multiplies a lot,
add this to the project file:

```xml
<PropertyGroup>
  <ZeroC64FastMultiply>true</ZeroC64FastMultiply>
</PropertyGroup>
```

A multiplication of two 16-bit numbers then takes about 700 cycles. The results are the same, and you
don't change your code: it applies to every 32-bit multiplication in the program, in C#, in F# and in
C of your own. The price is 1 KB of RAM for a table.

The table holds squares, each divided by four. With `f(m) = m * m / 4`, the product `a * b` is equal to
`f(a + b) - f(a - b)`. So two look-ups and a few additions take the place of the loop. The [language
model](#a-language-model), which multiplies all the time, runs 11% faster
this way.

<a id="the-kernals-interrupt-and-the-clock"></a>

### Switch off the KERNAL's interrupt

The KERNAL is the C64's operating system. 60 times a second it interrupts your program to look at the
keyboard, count the time and make the cursor blink. That takes about a tenth of the processor's time.

A game that reads keys with [`C64.KeyHeld`](draw-on-the-c64.html#read-keys-and-the-joystick) doesn't
need it, because `KeyHeld` looks at the keyboard itself. It can switch the interrupt off while the
player plays:

```csharp no-sample
C64.KernalInterrupt = false;
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="calls the C64 hardware"
C64.KernalInterrupt <- false
```

Set it back to `true` before you need the keyboard for typing. The end of the program does it for you.

While the interrupt is off:

- `C64.ReadKey` gets no keys, and a typed line doesn't arrive.
- `C64.Ticks`, the KERNAL's count of sixtieths of a second, stands still.
- `Clock`, `Stopwatch`, `Environment.TickCount64`, `Fiber.Sleep` and the timers go on, but they move
  in steps of a tenth of a second. They read a clock in one of the C64's other chips, CIA 2, which
  counts the cycles of the mains electricity.

Just after you switch it off, the clock can stand still for up to 200 ms, and then it jumps forward to
the right time. So start a measurement after the clock has moved.

If you program the hardware yourself: switching the interrupt off for the first time sets CIA 2's
time-of-day clock to 0. CIA 2's timers aren't touched, so you can use them for a serial port (RS-232)
or for interrupts of your own (NMI). The code that reads this clock is only in programs that switch
the interrupt off.

<a id="c-and-assembly-of-your-own"></a>

### Write one loop in C or assembly

C# and F# calculate in 32 bits, and the 6502 handles 8 at a time, so even an addition of two `int`s
takes several steps. In C or assembly you can use bytes where bytes are enough. The build compiles
such a file with llvm-mos, the C compiler for the 6502, together with the rest of the program.

This example adds up bytes. First, the C# declares the C function and decides when to call it:

<!-- sample: samples/SmallNativeSource.cs switch -->
```csharp
static class Bytes
{
    // True only in the builds that compile a ZeroNativeSource
    // with Feature="Samples.Bytes.NativeSum".
    [FeatureSwitchDefinition("Samples.Bytes.NativeSum")]
    static bool HasNativeSum => false;

    [DllImport("libc", EntryPoint = "zn_sum_bytes")]
    static unsafe extern int NativeSum(byte* bytes, int count);

    public static int Sum(ReadOnlySpan<byte> bytes)
    {
        if (HasNativeSum)
        {
            unsafe
            {
                // SAFETY: the routine reads count bytes of the span.
                fixed (byte* p = bytes)
                    return NativeSum(p, bytes.Length);
            }
        }
        int sum = 0;
        foreach (byte b in bytes)
            sum += b;
        return sum;
    }
}
```

`HasNativeSum` is a feature switch, a property that the build replaces with `true` or `false`. It is
`true` only in the builds that have the C file. On every other target the C# loop below it runs, so
the program still works everywhere.

Second, write the function in C, in a file `sum.c` next to the project file:

```c
long cs_zn_sum_bytes(const unsigned char *bytes, long count)
{
    long sum = 0;
    unsigned int left = (unsigned int)count;
    while (left-- > 0)
        sum += *bytes++;
    return sum;
}
```

- The name is the `EntryPoint` from the C# with `cs_` in front.
- C#'s `int` is C's `long` here, because C's `int` has only 16 bits on the 6502.
- A pointer stays a pointer. A count of 16 bits is enough, because the machine has 64 KB.

Third, tell the build about the file, the target and the switch it turns on:

```xml
<ItemGroup>
  <ZeroNativeSource Include="sum.c" ZeroTarget="c64"
                    Feature="Samples.Bytes.NativeSum" />
</ItemGroup>
```

For 6502 assembly, use a `.s` file in the same way.
[Add C or assembly to a project](../../guides/libraries/write-c-and-assembly.html) has the rules for other targets, for
F# and for passing arguments in assembly.

See also: [Draw and read keys on the C64](draw-on-the-c64.html) and [Fit in 50 KB](fit-in-50-kb.html).
