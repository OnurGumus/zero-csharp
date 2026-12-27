---
title: Build for DOS
index: 8
---

# Build for DOS

You can write a C# program that runs under DOS on a PC from around 1990, with a 386 processor. This
page sets up the tools, builds a program and runs it in an emulator.

DOS is different from the other targets: **`dotnet build` can't make DOS programs.** You need a clone
of the zero-csharp repository and its build script. Do these steps first:
[Build from the repository](build-from-the-repository.html). Run all the commands on this
page in the repository's folder.

## 1. Get the tools

```bash
./setup.sh --dos
```

This downloads about 75 MB into the folder `tools/`:

- **NativeAOT-LLVM**, the compiler that DOS shares with WebAssembly.
- **FreeDOS 1.4**, a free DOS for the emulator to start, with its mouse driver CuteMouse.
- **HX 2.23**, a DOS extender. DOS itself runs programs in the 16-bit mode of the processor, where they
  can reach only 1 MB of memory. An extender lets a 32-bit program run under DOS and use all of it.

The script also checks for four things that you install yourself, and says what is missing:

| What | Why | How to get it |
|---|---|---|
| clang that can compile for x86 | it makes the 386 code | Xcode has one on macOS; on Linux it's the system's clang. Set `DOS_CLANG` to choose another. The one in the WASI SDK can't do it |
| the .NET SDK, 10 or newer | builds a tool of the repository that prepares the code for the 386 | [Your first program](../get-started/install-with-dotnet.html) |
| Python 3 | makes the disk image that the emulator starts from | |
| Bochs or QEMU | the emulator | `brew install bochs` on macOS, `sudo apt install bochs` on Ubuntu (or `qemu-system-x86`) |

Choose Bochs if you can. [Below](#bochs-or-qemu) is why.

## 2. Build a program

The repository's own example programs, the samples, are in the folder `samples/`. Build one of them:

```bash
./build.sh --dos Hello     # makes bin/dos/Hello.exe
```

Without a name, `./build.sh --dos` builds all the samples for DOS.

To build a program of your own, put its file in `samples/`, for example `samples/MyGame.cs`, and add
the name `MyGame` to the list `DOS_SAMPLES` in `build.sh`. Two samples aren't in that list, Simd and
Kernels. They measure SIMD instructions, which work on several numbers at once, and a 386 has none.

After linking, `build.sh` looks through the program for instructions that a 386 or its math
coprocessor doesn't have, and it fails if it finds one. It needs `llvm-objdump` for that. Without it,
the script says that it skipped the check.

## 3. Run it in the emulator

```bash
./run.sh --dos Hello
```

```text
Hello from zero-mode!
```

The script starts FreeDOS in the emulator, runs the program there, and prints its output in your
terminal. No window appears. To see the DOS screen, for a game or to type something, add `--window`:

```bash
./run.sh --dos --window Vga          # shows the DOS screen
./run.sh --dos Quiz < answers.txt    # the program reads its input from a file
```

The window stays at the DOS prompt when the program ends. Type `PROGRAM` to run it again, and close the
window when you are done.

If a run without a window hasn't finished after 120 seconds, the script stops it and exits with 125. Set
`DOS_TIMEOUT` to another number of seconds.

[Draw on the VGA screen](#draw-on-the-vga-screen) goes on from here with graphics, the keyboard and sound.

<a id="run-on-a-real-machine-or-another-emulator"></a>

## Run on a real machine, or in another emulator

The machine needs 2 MB of memory or more, and **a 386 with a 387 math coprocessor, or a 486DX or
later.** The 387 is a second chip that calculates with fractions, and the 486DX has one built in. All
`float` and `double` arithmetic uses it, so a 386 or a 486SX without one doesn't work.

Copy the program together with three files of the DOS extender: `HDPMI32.EXE`, `DPMILD32.EXE` and
`DKRNL32.DLL`, from `tools/dos/hx-2.23`. Then start it through the extender's loader:

```text
DPMILD32 HELLO.EXE
```

If you run `HXLDR32.EXE` once, `HELLO.EXE` also starts by its own name after that. A program that uses
the mouse needs a mouse driver loaded in DOS, such as CuteMouse.

## Memory

The emulator has 4 MB of memory, and most samples run with 2 MB. That is little, and there is no
garbage collector, so a program really can run out. Each program sets aside 512 KB for its two
stacks, where the running methods keep their local variables: 256 KB for the usual stack and 256 KB for
the [shadow stack](../reference/glossary.html#shadow-stack), which holds references to objects.

Two settings of an [arena](../reference/glossary.html#arena), a block of memory that is freed all at
once, help here:

- `throwOnOutOfMemory: true` makes it throw an exception when there is no more memory, and you can
  catch it ([Catch arena mistakes](../memory/checks/catch-arena-mistakes.html)).
- `maxCapacity` sets the most it may take. Use it for an arena that grows with its input, so that it
  leaves memory for the others
  ([Running out of memory](../memory/arenas/work-with-an-arena.html#what-happens-when-the-memory-runs-out)).

**A stack that grows too far corrupts memory** without any message on DOS. A method that calls itself
thousands of times can do that. [The last section](#in-the-zero-csharp-repository) has a check for it.

<a id="whats-different"></a>

## What's different from other targets

- **Error messages go to standard output,** because DOS's command line can redirect nothing else. A
  failed cast or an index out of range ends the program with exit code 134, unless a
  [`Catch.Run`](../reference/glossary.html#catch.run) catches it. A `catch` block
  [doesn't run](../errors/without-catch-blocks.html) in a DOS program.
- **One thread.** [Fibers](../guides/concurrency/use-fibers.html), functions that take turns on that thread,
  do work. Each has a stack of 4 KB unless you ask for more.
- **Pointers have 32 bits,** as on WebAssembly.
- **The last digits of a `double` can differ.** The 387 calculates in its own way, at the precision of
  a `double` (53 bits). The build rounds each result of `float` arithmetic to a `float`, so sums of
  `float` come out as elsewhere. A different last digit is possible when a `long` above 2^53 becomes a
  `double`, when a result is rounded twice near the middle between two values, and in functions such as
  `Exp`, `Log`, `Pow` and `Sin`.
- **C functions:** C# can call only the ones that `dos/runtime.c` defines. A `[DllImport("libc")]` of
  another one fails to link.

## Bochs or QEMU

Test with Bochs. Its `i386` processor refuses every instruction that a 386 doesn't have, so a program
that runs there really is a 386 program. QEMU's `486` accepts the instructions that came with the 486
(`bswap`, `cmpxchg` and `xadd`), so it can't tell the two apart. It does refuse those of the Pentium Pro
and SSE. `run.sh` and `test.sh` use Bochs when it is installed.

These variables change the emulated machine:

| Variable | Default | What |
|---|---|---|
| `DOS_EMULATOR` | `bochs` if installed, else `qemu` | the emulator |
| `DOS_CPU` | `i386` (Bochs), `486` (QEMU) | the processor model |
| `DOS_MEMORY` | `4` | the machine's memory, in MB |
| `DOS_IPS` | `50000000` | Bochs only: instructions per second |
| `DOS_BOCHS_DISPLAY` | `sdl2` | Bochs's display library for `--window` |

Bochs doesn't imitate the speed of a 386. With the default it runs several times faster than a real one.
To see your program at about the speed of a 386DX-33, use `DOS_IPS=6000000 ./run.sh --dos Hello`.

## Draw on the VGA screen

This part shows how a DOS program draws moving pictures in 256 colors, reads the keyboard and makes
sound. It starts with a small program that slides a square across the screen, and then goes through the
parts of a real game.

### A square that moves

**VGA** is the graphics hardware of a PC of that time. Its simplest mode has 320 by 200 pixels in 256
colors, and one pixel is one byte. The library's `Dos` class uses this mode:

```csharp no-sample
using System;

public static class Program
{
    public static int Main()
    {
        // One byte for each pixel: 64,000 bytes, made once.
        Span<byte> picture = new byte[Dos.Width * Dos.Height];

        Dos.Graphics();
        Dos.SetColor(1, 63, 40, 0);         // color 1 is orange

        int x = 0;
        while (true)
        {
            Dos.PollKeys();
            if (Dos.KeyDown(Dos.Esc))
                break;

            // Draw the whole picture in memory.
            Dos.Fill(picture, 0);
            for (int row = 90; row < 110; row++)
                Dos.Fill(picture.Slice(row * Dos.Width + x, 20), 1);
            x = (x + 1) % (Dos.Width - 20);

            // Then show it.
            Dos.WaitFrame();
            Dos.Show(picture);
        }

        Dos.Text();
        return 0;
    }
}
```

An orange square moves to the right and starts again at the left edge, until you press Esc.

The important idea is that the program never draws on the screen directly. If it erased the old square
on the screen and then drew the new one, you would sometimes see the moment in between, and the picture
would flicker. So it draws each picture completely in memory first, in the array `picture`, and then
copies the finished one to the screen.

The array is made once and used again for every picture. There is no garbage collector, so a new array
for each picture would soon fill the memory.

The next sections explain each step, with code from a game in which you steer a ship between falling
rocks:
[`samples/Vga.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Vga.cs). The game says
`Machine` where your program says `Dos`. That is only a name for `Dos` in a DOS build. In a build for
UEFI, where a program runs with no operating system, it stands for `Uefi`, a class with the same
members ([Build for UEFI](build-for-uefi.html)).

### Switch to graphics mode

<!-- sample: samples/Vga.cs setup -->
```csharp
Span<byte> picture = new byte[W * H];

Machine.Graphics();
SetPalette();
```

`Dos.Graphics()` switches the screen to 320 by 200 pixels with 256 colors, which PC programmers know as
mode 0x13.

The pixels are in the array row after row. The first row has the positions 0 to 319, and the first
pixel of the second row is at 320. So the pixel in column `x` and row `y` is
`picture[y * Dos.Width + x]`. For example, `x = 3, y = 1` is at position 323.

### Choose the colors

A pixel's byte is only a number. Which color it means is set by `Dos.SetColor(index, red, green,
blue)`, for each number that you use. Red, green and blue go from 0 to 63, not to 255, because the VGA
has 6 bits for each:

<!-- sample: samples/Vga.cs palette -->
```csharp
Machine.SetColor(Black, 0, 0, 4);
Machine.SetColor(DimStar, 20, 20, 28);
Machine.SetColor(BrightStar, 50, 50, 63);
Machine.SetColor(Hull, 10, 50, 60);
Machine.SetColor(Cockpit, 63, 55, 10);
```

The game gives its color numbers names, as `byte` constants such as `Hull`, so that the drawing code
says what it draws.

### Draw into the picture

`Dos.Fill` sets a row of bytes to one color. A filled rectangle is one call for each of its rows. The
first two lines cut off what is outside the picture; without them, a rock at the edge would be drawn
into the next row, or outside the array:

<!-- sample: samples/Vga.cs fill-rect -->
```csharp
int left = Math.Max(x, 0), right = Math.Min(x + width, W);
int top = Math.Max(y, 0), bottom = Math.Min(y + height, H);
if (left >= right)
    return;
for (int row = top; row < bottom; row++)
    Machine.Fill(picture.Slice(row * W + left, right - left), color);
```

`Slice(start, length)` gives the part of `picture` that belongs to this row, without copying it.
`Dos.Fill(picture, Black)` clears the whole picture in the same way.

<a id="show-it-after-waitframe"></a>

### Show the finished picture

<!-- sample: samples/Vga.cs frame -->
```csharp
Draw(picture, hit);
Machine.WaitFrame();
Machine.Show(picture);
```

The monitor draws the screen from top to bottom, 70 times a second in this mode. If you change the
picture while it is half drawn, you see the top of the old one above the bottom of the new one, which
is called tearing. `Dos.WaitFrame()` waits until the monitor has finished and goes back to the top.
`Dos.Show` then copies your picture to the screen.

`Dos.Show` and `Dos.Fill` use the processor's instructions for whole blocks of memory. For a full
screen they take a few milliseconds. `CopyTo` and `Fill` of a `Span` take about a hundred. (That was
measured in Bochs at the speed of a 386DX-33. It is the emulator's count of instructions, not a
measurement on a real machine.)

Some emulators don't imitate the timing of the VGA. In QEMU, `WaitFrame` would return almost at once.
So it also waits until 13 ms have passed since the last frame. On a real VGA the frames are 14.3 ms
apart, and that extra wait never happens.

### Read the keyboard

Call `Dos.PollKeys()` once for each picture. It takes in everything that happened on the keyboard since
the last call. After it there are two ways to ask:

- `Dos.KeyDown(key)` says whether a key is held down now. Use it for steering.
- `Dos.ReadKey()` gives the key presses one after another, and 0 when there are no more. Use it for
  commands. A press is kept until you read it, so a quick tap isn't lost. Up to 32 presses can wait.

<!-- sample: samples/Vga.cs input -->
```csharp
// Esc is taken from the key presses, not from what is held down
// right now: pressed and released during the pause after a crash,
// it would otherwise go unnoticed.
Machine.PollKeys();
for (int key = Machine.ReadKey(); key != 0; key = Machine.ReadKey())
    if (key >> 8 == Machine.Esc)
        return;
int steer = (Machine.KeyDown(Machine.Right) ? 1 : 0)
            - (Machine.KeyDown(Machine.Left) ? 1 : 0);
```

`Dos.Esc`, `Enter`, `Space`, `Up`, `Down`, `Left` and `Right` are **scan codes**. A scan code is the
position of a key on the keyboard, whatever is printed on it. `ReadKey` returns two things in one
number: the scan code in the high byte, which is why the code above shifts by 8, and the character in
the low byte. The character is 0 for a key without one, such as an arrow.

### Sound, and back to the text screen

`Dos.Sound(hertz)` starts a tone on the PC's speaker. It goes on until the next call, and
`Dos.Sound(0)` turns it off. `Dos.Text()` switches back to the text screen with 80 columns and 25 rows.
The game does both before it prints the best score:

<!-- sample: samples/Vga.cs back-to-text -->
```csharp
Play(picture);
Machine.Sound(0);
Machine.Text();
if (s_best > bestBefore)
    SaveBest(s_best);
Console.WriteLine($"Best score: {s_best}");
```

If your program ends without `Dos.Text()`, DOS is left in graphics mode.

### Run the game

```bash
./build.sh --dos Vga
./run.sh --dos --window Vga      # arrow keys steer, Esc quits
```

The emulator is faster than a real 386. To see the game at about the speed of a 386DX-33 in Bochs, use:

```bash
DOS_IPS=6000000 ./run.sh --dos --window Vga
```

At that speed a frame of the game takes 11 ms, so it still fits in the 14.3 ms between two frames.

### Things to know for a game

- **Move by the clock, not by pictures.** The square above moves one pixel for each picture, so on a
  machine that can't draw 70 pictures a second, it is slower. A game shouldn't slow down. `Vga.cs`
  looks at `Dos.Ticks`, the time in milliseconds, and makes 70 steps a second. A slow machine then
  makes several steps between two pictures.
- **Start the mouse after `Dos.Graphics()`,** because a mouse driver resets itself when the screen mode
  changes. `Dos.MouseStart()` returns the number of buttons, or 0 without a driver.
  `Dos.Mouse(out x, out y)` gives the position in pixels and returns the buttons that are held.
- **File names** have at most 8 characters, a dot and 3 more, such as `VGA.DAT`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

This section is for people working on zero-csharp itself.

```bash
./test.sh --dos      # every DOS sample, on an emulated 386 with 4 MB
```

- **What is tested where:** runs were tested on macOS, with Xcode's clang (Apple clang 21) and Bochs
  3.1. CI builds every DOS program on Linux and checks it for instructions newer than a 386, but
  doesn't run them, because a run under an emulated 386 takes too long.
- **How a run works:** `run.sh --dos` boots FreeDOS from one disk and gives the machine a second disk,
  `D:`, with the program (as `PROGRAM.EXE`), the HX runtime and a batch file that runs it. The output
  goes to a file on `D:`, which is printed afterwards, and `run.sh` exits with the program's exit code.
  Standard input from a file or a pipe goes onto `D:` as `IN.TXT`, and the program reads it with `<`.
  With `--window`, the program reads the keyboard.
- **The stack check:** `ZERO_STACK_CHECK=1 ./test.sh --dos` stops any program whose run left less than
  an eighth of a stack. `ZERO_STACK_CHECK=2` also says how much each used.
- **The compiler versions are a set,** as for WebAssembly: the DOS build compiles the same bitcode. The
  tool that turns it into sources for the 386 is `zero-bitcode` (`sdk/ZeroCSharp.Bitcode`).
- **Memory of the samples:** Strings needs more than 2 MB for its arenas and runs with 4 MB.

See also: [How the build gets from C# to a
386](targets.html#dos-on-a-386) and [Build for
WebAssembly](web/build-for-webassembly.html).

`./run.sh --dos Vga test` lets the game play 300 frames by itself. It then checks that the screen shows
the picture it drew, that the clock runs, that the speaker switches on and off, and that a file can be
written, appended to, read back and deleted. `test.sh --dos` uses it. The functions behind `Dos` are in
`dos/runtime.c`.

See also: the [`Dos` reference](../reference/library/dos.html) and [How the targets work](targets.html).
