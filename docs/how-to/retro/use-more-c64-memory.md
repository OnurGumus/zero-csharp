---
title: Use memory beyond the C64's 50 KB
index: 5
---

# Use memory beyond the C64's 50 KB

A program on the Commodore 64 gets about 50 KB for its code and its data together. If your data
doesn't fit beside the code, there are two more places for it:

| Where | How much | What it needs |
|---|---|---|
| The RAM under the KERNAL ROM | 8,065 bytes | nothing: every C64 has it |
| A RAM Expansion Unit (REU) | 128 KB to 16 MB | a cartridge, a C64 Ultimate, or an option of the VICE emulator |

Only data can go there, not the program's code or its ordinary objects. If the code is what is too
big, [Fit in 50 KB](fit-in-50-kb.html) says how to make it smaller.

<a id="kb-more-the-ram-under-the-kernal"></a>

## The 8 KB under the KERNAL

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

## Hundreds of kilobytes in an REU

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

```fsharp no-check reason="calls the C64 hardware, no-sample holds it"
if C64.Reu.Size = 0 then
    Out.Line "This program needs an REU."
else
    Out.Line "Found an REU."
```

- To find the size, the library writes one byte at each of nine addresses and then puts back what was
  there.
- An address past the end of the REU starts again at 0. So on a smaller REU than you expected, one
  piece of data can overwrite another without an error.

### Switch the REU on

In VICE, an option adds an REU. A second one fills it from a file before the program starts:

```bash
x64sc -reu -reusize 512 bin/Release/zero03/c64/Hello.prg
x64sc -reu -reusize 512 -reuimage data.reu bin/Release/zero03/c64/Hello.prg
```

On a C64 Ultimate, switch the REU on in its menu. You can load a file into it from the file browser.

<a id="a-language-model"></a>

## An example: a language model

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

See also: [Fit in 50 KB](fit-in-50-kb.html), [Make a C64 program faster](speed-up-a-c64-program.html)
and [Run a language model](../speed/run-a-language-model.html).
