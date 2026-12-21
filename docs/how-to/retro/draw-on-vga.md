---
title: Draw on the VGA screen
index: 19
---

# Draw on the VGA screen

This page shows how a DOS program draws moving pictures in 256 colors, reads the keyboard and makes
sound. It starts with a small program that slides a square across the screen, and then goes through the
parts of a real game.

DOS programs are built with a clone of the zero-csharp repository. [Build for DOS](build-for-dos.html)
shows how to set it up and where to put a program of your own.

## A square that moves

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
members ([Build for UEFI](../platforms/build-for-uefi.html)).

## Switch to graphics mode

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

## Choose the colors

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

## Draw into the picture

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

## Show the finished picture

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

## Read the keyboard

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

## Sound, and back to the text screen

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

## Run the game

```bash
./build.sh --dos Vga
./run.sh --dos --window Vga      # arrow keys steer, Esc quits
```

The emulator is faster than a real 386. To see the game at about the speed of a 386DX-33 in Bochs, use:

```bash
DOS_IPS=6000000 ./run.sh --dos --window Vga
```

At that speed a frame of the game takes 11 ms, so it still fits in the 14.3 ms between two frames.

## Things to know for a game

- **Move by the clock, not by pictures.** The square above moves one pixel for each picture, so on a
  machine that can't draw 70 pictures a second, it is slower. A game shouldn't slow down. `Vga.cs`
  looks at `Dos.Ticks`, the time in milliseconds, and makes 70 steps a second. A slow machine then
  makes several steps between two pictures.
- **Start the mouse after `Dos.Graphics()`,** because a mouse driver resets itself when the screen mode
  changes. `Dos.MouseStart()` returns the number of buttons, or 0 without a driver.
  `Dos.Mouse(out x, out y)` gives the position in pixels and returns the buttons that are held.
- **File names** have at most 8 characters, a dot and 3 more, such as `VGA.DAT`.

## In the zero-csharp repository

`./run.sh --dos Vga test` lets the game play 300 frames by itself. It then checks that the screen shows
the picture it drew, that the clock runs, that the speaker switches on and off, and that a file can be
written, appended to, read back and deleted. `test.sh --dos` uses it. The functions behind `Dos` are in
`dos/runtime.c`.

See also: the [`Dos` reference](../../reference/dos.html), [Build for DOS](build-for-dos.html) and
[How the targets work](../../concepts/targets.html).
