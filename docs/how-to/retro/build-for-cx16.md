---
title: Build for the Commander X16
index: 4
---

# Build for the Commander X16

**This target is community-maintained,** by [AMersch](https://github.com/AMersch), and **CI doesn't
run it**: its tests need x16emu and the X16's ROM. The SDK's own tests build a program for it, but
changes to the C64's runtime aren't carried over by themselves, so it can fall behind.

A [Commander X16](https://www.commanderx16.com/) is a new 8-bit computer in the style of the
Commodore machines: a 65C02 processor at 8 MHz, 512 KB of ROM, 2 MB of banked RAM and the VERA
video chip. This page shows how to build a C# program for it with `dotnet build`, run it in the
X16's emulator, and then use the machine from C#: the screen, sprites, the mouse, files, sound,
graphics and the banked memory.

The X16 is built the same way as the Commodore 64, so
[Build for the Commodore 64](build-for-c64.html) and [Fit in 50 KB](fit-in-50-kb.html) cover what
the two share.

## Your first program

You need the SDK ([Your first program](../../get-started/install-with-dotnet.html)) and the X16's
emulator, [x16emu](https://github.com/X16Community/x16-emulator) (release 49 was used), with its
ROM. Make a project and build it for the X16:

```bash
dotnet new zero -o Hello && cd Hello
dotnet build -p:ZeroTarget=cx16
x16emu -prg bin/Debug/zero03/cx16/Hello.prg -run -fsroot bin/Debug/zero03/cx16
```

The build makes `bin/Debug/zero03/cx16/Hello.prg`, a program the X16 loads at $0801. `-prg`
loads it, `-run` starts it, and `-fsroot` makes that folder the X16's disk.

The template's program asks "What's your name? " on the X16's screen. Type a name with the X16's
own line editor and press RETURN: it answers "Hello, " and the name. When the program ends, BASIC's
`READY.` comes back.

```text
  your PC                                   x16emu

  Program.cs                                +---------------------------+
      |  dotnet build -p:ZeroTarget=cx16    | What's your name? Ada     |
      v                                     | Hello, Ada!               |
  bin/Debug/zero03/cx16/                    |                           |
      Hello.prg   ---- -prg, -run -------> | READY.                    |
      HELLO.BNK   (only when the code      +---------------------------+
                   doesn't fit; read from the -fsroot folder)
```

- **A second file, `NAME.BNK`,** appears next to the `.prg` when the program's code doesn't fit
  the fixed RAM (see [Code in banks](#code-in-banks)). It belongs with the program on the disk:
  keep the two in one folder.
- **`dotnet run` doesn't start an emulator.** Start x16emu yourself, as above.
- **The first build downloads NativeAOT-LLVM and llvm-mos**, the two compilers behind this target
  ([bitcode targets](../../concepts/glossary.html#nativeaot-llvm-and-the-bitcode-targets)). On a
  Mac it needs Docker, and Linux arm64 can't build for the X16
  ([Targets that download tools](../platforms/build-for-another-target.html#targets-that-download-tools)).
- **The X16's classes** (`CX16`, which holds `Bitmap`, `Tiles`, `Affine`, `Fm` and `Pcm`, and
  `Banks` and `Disk`) are in the package's library. Calling them in a program built for another
  target fails at the link.

## What C# works there

Ordinary C#: classes, interfaces, lambdas, 32-bit and 64-bit numbers, strings. The program runs in
[zero mode](../../concepts/glossary.html#zero-mode): no .NET runtime and no garbage collector. Here
is part of a demo that draws its title in six colors:

<!-- sample: samples/CX16Demo.cs cx16-text -->
```csharp
CX16.Clear(CX16.Black);
CX16.Border(CX16.Black);

string title = "C# on the Commander X16";
for (int i = 0; i < title.Length; i++)
    CX16.Print(9 + i, 2, title[i], CX16.Red + i % 6);
CX16.Print(4, 4, "zero-mode .NET, no runtime, 65C02", CX16.LightGray);
```

What is there and what isn't:

| | On the X16 |
|---|---|
| `Console` output | the screen |
| `Console` input | the keyboard, a line at a time through the KERNAL's line editor; `Console.ReadKey` reads single keys |
| Files | the SD card, or a drive on the serial bus ([Files on the disk](#files-on-the-disk)) |
| [Fibers](../../concepts/glossary.html#fiber) and timers | yes ([Fibers and timers](#fibers-and-timers)) |
| Threads, `Parallel.For` | no |
| Sockets | no: the X16 has no network |
| `double` and `float` | in software ([Math](#math)) |
| Exceptions | a `catch` block never runs, and on the 6502 an exception ends the program |

**Memory is the limit to plan for.** The X16 has far more memory than a C64 (512 KB of banked RAM
as the emulator starts, up to 2 MB), but a program's pointers are 16 bits. So what it can address
directly is the fixed RAM from $0801 to $9EFF: 38 KB, against about 50 KB on the C64. The rest is
banked through an 8 KB window at $A000:

```text
 $0801            $9EFF $A000      $BFFF
 +-------------------+  +------------+
 | fixed RAM, 38 KB  |  | 8 KB window| <- one bank at a time:
 | program, data,    |  +------------+    bank 0 (the KERNAL's), 1, 2, ... 63
 | heap, stack       |                    (up to 255 with 2 MB)
 +-------------------+
```

- Code that doesn't fit goes into banks by itself ([Code in banks](#code-in-banks)).
- The heap and the program's data can't span banks.
- `Banks`, `BankedArray<T>` and `BankedList<T>` are for explicit use of the rest
  ([Banked RAM](#banked-ram)).

A keyboard has no end of input, and programs that read "until the end" wait for one. As Ctrl-Z
does on DOS, a line that holds only the X16's left-arrow key (top left) ends the input for good.

## The machine, from C#

`CX16` is the X16's own side. The demo above goes on: it makes a ball sprite, then moves it once a
frame and lets a tone follow its height, until a key is pressed.

<!-- sample: samples/CX16Demo.cs cx16-main -->
```csharp
Draw();
Span<byte> ball = stackalloc byte[128];
MakeBall(ball);
CX16.Sprite(0, 0, ball);

int x = 100, y = 120, dx = 4, dy = 3, frames = 0;
// The first second runs whatever is typed (a key pressed while the
// program was loading waits in the keyboard's buffer).
while (frames < 60 || CX16.ReadKey() == 0)
{
    Frame(ref x, ref y, ref dx, ref dy);
    frames++;
}
```

Each frame:

<!-- sample: samples/CX16Demo.cs cx16-frame -->
```csharp
CX16.WaitFrame();

x += dx;
y += dy;
if (x <= 0 || x >= 624)
    dx = -dx;
if (y <= 0 || y >= 464)
    dy = -dy;
CX16.MoveSprite(0, x, y);
CX16.Tone(0, 220 + y, 20, CX16.Triangle);
```

What `CX16` has:

| Area | Calls | What they do |
|---|---|---|
| Text | `Clear`, `Print`, `Border` | `Print(column, row, text, color)` writes characters and colors (background too) into the video chip's text layer, on the 80x60 screen, and returns the column after the text. The screen is in ISO text, so a character is its Latin-1 code; `Clear` switches to it, and leaving the program switches back for BASIC. |
| Video memory | `VPeek`, `VPoke` | The VERA has 128 KB of its own, which `Peek` and `Poke` don't reach: `VPeek` and `VPoke` do. |
| Sprites | `Sprite`, `MoveSprite`, `HideSprite` | 128 of them, in front of the text. The short form takes a 16x16 shape of 4 bits a pixel; the long one any size from 8 to 64 pixels, 4 or 8 bits a pixel (256 colors), at an address of the video memory you choose, and says false for a shape that doesn't fit. |
| Mouse | `MouseOn`, `MouseOff`, `MouseX`, `MouseY`, `MouseButtons`, `ReadMouseWheel` | See below. |
| Sound | `Tone`, `Silence` | `Tone` plays a note on one of the 16 voices of the VERA's sound generator (pulse, sawtooth, triangle or noise). See [Sound](#sound). |
| Input | `ReadKey`, `Joystick` | `ReadKey` gives the next key pressed as its character (`'\n'` for RETURN), or 0 if no key waits; keys without an ASCII character come as the KERNAL's own codes. `Joystick(0)` is the keyboard's cursor keys, Ctrl and Alt; 1-4 are controllers. |
| Time | `WaitFrame`, `Ticks` | At 60 Hz. |

**The mouse.** `MouseOn` switches the KERNAL's mouse driver on, which then moves sprite 0 as the
pointer in every frame's interrupt. `MouseOn()` shows its arrow; `MouseOn(defaultCursor: false)`
keeps whatever picture the program gave sprite 0. `MouseX`, `MouseY` and `MouseButtons` read it,
and `ReadMouseWheel` says how many notches the wheel has turned since it was last asked: negative
away from you, positive towards you (the emulator passes on the host's direction, which "natural
scrolling" turns round).

### Before the program ends

A program that returns from `Main` (or is stopped by one of the library's checks) leaves the
screen mode, the mouse driver and the sound voices as it set them, and BASIC comes back with
them: so with the FM chip's notes, the tile layer and a text page that `ShowText` has switched
to. Put them back first:

| What you changed | Put it back with |
|---|---|
| the screen mode | `SetMode(Text80x60)` |
| the mouse | `MouseOff()` |
| a PSG voice | `Silence`, or `Tone` with volume 0 |
| an FM note | `Fm.NoteOff` |
| the text page | `ShowText(0)` |

The PCM and the interrupt it hooks are put back for you. The demo ends like this:

<!-- sample: samples/CX16Demo.cs cx16-leave -->
```csharp
// Leave the machine as BASIC expects it.
CX16.Silence(0);
CX16.HideSprite(0);
CX16.Border(CX16.LightBlue);
CX16.Clear(CX16.Blue);
```

## Files on the disk

`File` reads and writes the SD card, or a drive on the serial bus. The runtime uses the KERNAL's
file calls for it, not llvm-mos's stdio, which is made for the old Commodore drives: it can't open
a file on the SD card for reading, and allows only 16 characters of a name.

The first two calls replace `notes.txt` with two lines, `hello` and `more`.
The third needs a byte array named `bytes` and a drive at device 9.
For the last call, supply an [arena for the file text](../system/read-and-write-files.html#if-the-file-isnt-there)
and check the return value before using `text`.

```csharp no-sample
File.TryWriteAllText("notes.txt", "hello\n");
File.TryAppendAllText("notes.txt", "more\n");
File.TryWriteAllBytes("#9:data.bin", bytes);    // on device 9
// in a folder
File.TryReadAllText(arena, "//levels/:one.txt", out string text);
```

The `Try` forms return false when they can't. `WriteAllText`, `AppendAllText`, `WriteAllBytes` and
the `ReadAll*` calls throw instead, as .NET's do, and on the 6502 an exception ends the program.
`TryReadAllText` makes the string in an [arena](../../concepts/glossary.html#arena), a block of
memory that is freed all at once.

- **Names:** long names and spaces are fine, up to about 70 characters with the folder; a comma
  isn't (the drive takes what follows for the file's type). Upper and lower case find the same
  file.
- **Folders:** `"folder/name"` from the current folder, which `Directory.SetCurrentDirectory` (or
  `Disk.Command("cd:folder")`) changes, and `"/folder/name"` from the root. CBM DOS's own forms
  work too, where `//folder/:name` is from the root and `/folder/:name` from the current folder.
- **Device:** a path starting with `#` and a number and a colon is on that device (8 to 30):
  `"#9:data.bin"`. Without it, a file is on the device the program was loaded from, 8 for the SD
  card. A device that isn't there closes all the program's open files, because the KERNAL can't
  open anything else until it has.
- **Binary:** every file is read and written byte for byte.
- **Moving about:** a file opened for reading can be moved anywhere with `Seek`, and `Length` and
  `Position` work, but only by reading (forward) or opening it again (backward): `Length` reads a
  file through twice. A file opened for writing, or for appending, can only go on from where it is.
  `File.OpenAppend` adds to a file (it reads the folder's listing to find the end); `File.Create`
  replaces one. A `FileStream` opened to read and write moves anywhere at no cost (below).
- **Limits:** four files open at once. `File.Delete(path.AsSpan())` returns false for a file that
  isn't there.

### The other file APIs

The rest of `File`, `Directory`, `Path` and `FileStream` work as on the other systems, except the
asynchronous forms (`ReadAllTextAsync` and the like), which need threads: a program that calls
them doesn't build.

```csharp no-sample
File.GetInfo("a.txt", out FileStatus info);  // length, date, folder or not
File.Move("a.txt".AsSpan(), "levels/a.txt", overwrite: true);
Directory.CreateDirectory("levels/deep".AsSpan());
foreach (DirectoryEntry entry in Directory.Enumerate("levels")) { }
using var save = new FileStream("save.bin", FileMode.OpenOrCreate,
    FileAccess.ReadWrite, FileShare.None, 64);
```

- **What it costs:** the drive has no "stat", so `File.Exists`, `GetInfo` and what builds on them
  read the folder's listing. These APIs are much code: expect banks, and leave out what isn't
  needed.
- **Read and write at once** is CMDR-DOS's `,M` mode with its position command; a drive on the
  serial bus hasn't got it.
- **Memory:** `FileStream` takes a 4 KB buffer from the heap unless given a smaller size, and
  `Directory.Enumerate` holds the folder's entries on the heap until the loop ends.
- **No `catch`:** on the 6502 an exception ends the program. Use the forms that return a
  `FileError` (`FileStream.TryOpen`).
- **Names** don't tell capitals apart (FAT32), and can't hold a comma, `*` or `?`. A path is at
  most 127 bytes: the buffers for it are on the stack.
- **Appending** finds the file's end in the folder's listing. A drive on the serial bus counts in
  blocks, so there an appended file's `Position` and `Length` are only about right.

### Folders

`Disk` lists a folder and sends commands to the drive. `Out.Line` writes a line to the screen
([Out](../../concepts/glossary.html#out-and-in)):

```csharp no-sample
char[] name = new char[80];
if (Disk.OpenDirectory())  // the current folder; or OpenDirectory("levels")
{
    while (Disk.Next())
    {
        int length = Disk.CopyName(name);       // and Disk.Size, Disk.IsFolder
        Out.Line(new ReadOnlySpan<char>(name, 0, length));
    }
}
Disk.Command("md:levels");  // make a folder; "cd:..", "rd:levels", "r:new=old"
```

- `OpenDirectory` reads the whole folder at once into the topmost bank of the banked RAM (a
  program that uses it has one bank less for `Banks`), because CMDR-DOS can't have a listing open
  while files are used: it then ends early, gives nonsense or hangs. So the loop may open, write
  and delete files, and goes through the folder as it was. The bank holds some 250 entries;
  `Disk.IsComplete` says false if there were more.
- It says false for a folder or a device that isn't there.
- A drive on the serial bus gives sizes in blocks of 254 bytes, not bytes. Nothing here was tried
  with one.

### On the emulator and on a card

Without a card image the emulator serves a folder of the computer as the disk (`-fsroot`). That is
more forgiving than the SD card's own DOS, and different with folders:

- A listing of a named folder shows the root, so `Directory.Enumerate` and `Disk` can't list one
  there.
- `Directory.Delete(path.AsSpan(), recursive: true)` fails with `NotFound`.
- It takes no folder in CBM DOS's `folder/:name` form. The library sends plain paths, and so should
  `Disk.Command` (`"s:folder/name"`), or a file of the same name in the root is removed, which is a
  file on your computer.

The emulator's release has an empty SD card image, which the emulator can use instead of a folder.

## Screen modes

`CX16.SetMode(mode)` switches the screen, `CX16.Mode` says which one it is in, and `Columns` and
`Rows` follow it. The modes (the KERNAL's, as BASIC's `SCREEN` has them):

| Constant | Mode | Columns x rows | Picture |
|----------|------|----------------|---------|
| `Text80x60` | $00 | 80x60 | 640x480, the start |
| `Text80x30` | $01 | 80x30 | 640x240 |
| `Text40x60` | $02 | 40x60 | 320x480 |
| `Text40x30` | $03 | 40x30 | 320x240 |
| `Text40x15` | $04 | 40x15 | 320x120 |
| `Text20x30` | $05 | 20x30 | 160x240 |
| `Text20x15` | $06 | 20x15 | 160x120 |
| `Graphics320x240` | $80 | 40x30 | 320x240, 256 colors under the text |

- **The picture's size** is the columns and rows times 8: a mode with fewer columns has fewer,
  bigger pixels, 2 or 4 times as wide, and the sprites, the mouse and `MoveSprite` use that
  picture's pixels. In `Text40x30` the mouse goes from 0 to 319 across and 0 to 239 down, and a
  sprite at (304, 224) is in the bottom right corner.
- **What a change does:** the KERNAL clears the screen and sets the video chip up again. The
  character set (ISO or PETSCII) stays, sprites stay on (shapes and positions aren't touched), and
  the mouse gets the new size (`MouseOn` need not be called again). A program that has set the
  video chip's own registers has to do that again.
- `SetMode` says false, and changes nothing, for a number that isn't a mode.
- `Graphics320x240` is the mode with the bitmap (see below).

## Bitmap and palette

`CX16.Bitmap.Enable()` switches to the mode with a bitmap (`Graphics320x240`): 320 by 240 pixels
of 256 colors, a byte a pixel, with the 40x30 text screen in front (text color 0 is see-through
there).

```csharp no-sample
CX16.Bitmap.Enable();
CX16.Bitmap.Clear(0);
// palette color 40 is orange: red, green, blue, 0-15
CX16.SetColor(40, 15, 8, 0);
CX16.Bitmap.Line(10, 10, 300, 200, 40);            // the colors of the palette
CX16.Bitmap.Fill(100, 50, 40, 30, 8);              // x, y, width, height
CX16.Bitmap.Rectangle(0, 0, CX16.Bitmap.Width, CX16.Bitmap.Height, 15);
CX16.Bitmap.Circle(160, 120, 50, 5);
// a filled triangle, corners in any order
CX16.Bitmap.FillTriangle(20, 100, 120, 90, 70, 180, 12);
// or with a background color: Text(8, 8, "x", 1, 0)
CX16.Bitmap.Text(8, 8, "drawn", 1);
```

`Plot`, `Get`, `Fill`, `Rectangle`, `Line`, `Triangle`, `FillTriangle`, `Circle` and `Text` cut
off what is outside the picture, and do nothing in another screen mode. The palette is
`CX16.SetColor` and `GetColor`: 12 bits a color, and colors 0 to 15 start as the C64's
(`CX16.Black` ... `LightGray`).

### Columns for a raycaster

`Columns` draws a picture made of columns, each of them in three colors one below the other, as a
raycaster's are (ceiling, wall, floor). It takes the whole picture in one call: for each column the
row where the middle color starts, the row where it ends, and that color.

```csharp no-sample
// column 0 + i: ceiling to top[i], wall[i] to bottom[i], floor to row 120
CX16.Bitmap.Columns(0, 120, top, bottom, wall, ceilingColor, floorColor);
```

Each pixel is written once, so nothing flickers, and a call for each column would cost more than
the drawing itself. As many columns are drawn as the shortest of the three spans has.
`CX16.Affine.Columns` (see [Rotating and scaling](#rotating-and-scaling)) does the same with a
texture in the middle.

### Two pictures

`CX16.Bitmap.Show(row)` starts the screen's picture at another row of the video memory, a multiple
of 32. With the picture scaled so that 120 rows fill the screen, the next one can be drawn from row
128 on while the last is shown. The rows from 240 on are past the 320 by 240 picture; from row 243
they reach into the sprites' shapes.

### Where things are in the video memory

This is the KERNAL's own layout, which the VERA leaves to the program: anything from $00000 to
$1F9BF is free.

| Address | What |
|---------|------|
| $00000 to $12BFF | the bitmap (and, in other layer setups, tile maps and tiles) |
| $13000 to $14FFF | the 64 shapes of `CX16.Sprite(sprite, slot, ...)`, 128 bytes each |
| $15000 to $1AFFF | free for sprite shapes at an address of your own (`Sprite(sprite, address, ...)`); `CX16.Affine` puts its tiles at $15000 and its map at $19000 unless told otherwise |
| $1B000 to $1EBFF | the text screen |
| $1F000 to $1F7FF | the character set |
| $1F800 to $1F803 | where the multiplier leaves its result |
| $1F9C0 to $1FFFF | the video chip's own registers: sound, palette, sprite attributes |

### How fast it draws

Measured at 8 MHz (a frame is 133,000 cycles), in cycles, with the video chip's FX helpers (see
below) and without them:

| | with FX | without |
|-|---------|---------|
| `Clear` (76,800 pixels) | 127,000 | 460,000 |
| `Fill`, the whole picture | 133,000 | 650,000 |
| `Fill`, 100 by 50 pixels | 25,000 | 100,000 |
| `Line` across the picture | 6,700 | 116,000 |
| `Circle` of radius 100 | 133,000 | 133,000 |
| `FillTriangle`, 50 by 50 | 40,000 | 67,000 |
| `FillTriangle`, 100 by 100 | 93,000 | 140,000 |
| `FillTriangle`, 200 wide, 100 high | 140,000 | 180,000 |
| `FillTriangle`, 10 by 10 | 25,000 | 24,000 |
| `CX16.Affine.Draw`, 64 by 64 | 93,000 | 6,300,000 |
| `CX16.Multiply` (C#'s `a * b`: 2,200) | 400 | 1,300 |
| `CX16.Dot` of 100 pairs (a C# loop: 167,000) | 15,000 | 170,000 |
| `Text`, a character | 12,000 | 12,000 |
| `Plot` | 1,500 | 1,500 |
| `Columns`, 160 columns of 120 pixels | 213,000 | 213,000 |

`Plot` is mostly the call from C#: a lot of pixels want `Fill`, `Line` or `Text`. With FX a frame
holds a whole picture's fill or a few dozen lines.

Fills of every width and position, lines in all eight directions and 15 triangles are checked
against an exact rule (a pixel is inside when its center is; the left edge and the top row belong
to a triangle), with the helpers and again without them.

### VERA FX

From VERA 0.3.1 on, the video chip has helpers (FX) for drawing. `CX16.HasVeraFx` says whether this
one has them (the emulator does; the chip says so in its version registers, DCSEL 63, whose first
byte is "V"). `CX16.Bitmap`, `CX16.Tiles`, `CX16.Affine`, `Multiply` and `Dot` use them where they
pay, and do the same without them, slower. `CX16.UseVeraFx = false` switches them off, to compare
the two ways.

- **Cache fills:** `CX16.Bitmap.Clear`, `Fill` (from 16 pixels wide, or 32 tall) and
  `CX16.Tiles.Fill`. A write to the data port with the cache on writes four bytes, with a mask for
  the ends of a row (a bit for each nibble, both of a byte's bits set to leave it alone), so a row
  of any width and position is whole groups of four.
- **Lines:** `CX16.Bitmap.Line`, for a line that is wholly on the picture. The line helper steps
  one address along the longer axis and another along the shorter one when its slope accumulator
  carries. The slope has 9 fractional bits, so a pixel in the middle of a long line can be one off
  Bresenham's, and the two ends are always exact.
- **Interrupts:** FX is switched on only while a call needs it, with the interrupts off (the
  KERNAL's own writes to the video memory, those of the mouse pointer, must not become cache
  writes): so a long `Clear` delays the mouse by its 127,000 cycles.
- **Triangles** (`CX16.Bitmap.FillTriangle`): the polygon helper follows the two edges and says
  where each row starts and how long it is; the row is written four pixels at a time through the
  cache. It is about 1.5 times as fast as the software, and no faster for very small triangles.
  - The helper holds a slope to 1/256 of a pixel a row, so each edge starts again from the exact
    one every 16 rows. Its edges are within 1/32 of a pixel: a pixel whose center is that close to
    a side may differ from the software's. In a comparison of 38 triangles, 97 of 5,458 rows
    differed, none by more than one pixel.
  - Two triangles with a side in common still leave no gap and don't overlap.
  - A triangle that isn't wholly on the picture, or has an edge flatter than 60 pixels a row, is
    drawn in software. Next to one drawn by the helper, such a triangle may leave or double a pixel
    along the common side.

### The multiplier

`CX16.Multiply(a, b)` multiplies two `short`s to an `int`, and `CX16.Dot(a, b)` adds up the
products of two spans (vectors, filters), wrapping round at 32 bits. The 65C02 has no multiply
instruction, so even one product is about five times faster than C#'s `a * b`; the compiler
doesn't use the chip for `*` by itself. Without FX both are worked out in software.

### Rotating and scaling

`CX16.Affine` draws a rectangle of the bitmap from a picture made of tiles, rotated, scaled,
sheared or mirrored:

```csharp no-sample
CX16.Affine.Source(8);                   // a map of 8 by 8 tiles
CX16.Affine.SetTile(1, pixels);          // 64 bytes: 8x8, a color each
CX16.Affine.SetMap(0, 0, 1);             // column, row, tile
CX16.Bitmap.Enable();
int cos = CX16.Cos(angle) >> 7, sin = CX16.Sin(angle) >> 7;  // 256 is 1
CX16.Affine.Draw(128, 88, 64, 64,        // where, and how big
    // the source position of the top left corner,
    32 * 256 - 32 * cos + 32 * sin,
    32 * 256 - 32 * sin - 32 * cos,
    cos, sin,                       // its step for each pixel to the right
    -sin, cos);                     // and for each row down
```

- The map is 2, 8, 32 or 128 tiles each way, with up to 256 tiles of 8 bits a pixel. Outside it
  the picture repeats, or shows tile 0 (`clip: true`). `transparent: true` leaves the bitmap as it
  was where the source has color 0.
- Positions and steps are in 256ths of a source pixel.
- A map of 128 is 16 KB and doesn't fit at the usual place: `CX16.Affine.Source(128,
  tileAddress: 0x19000, mapAddress: 0x15000)`, which leaves room for 128 tiles.
- A large picture is slow even with the helper (a full screen is about 9 frames). The interrupts
  get in between rows, so the clock and the mouse go on.
- Without FX the same pixels are worked out in software, about 70 times slower.

`CX16.Affine.Columns` draws a raycaster's picture with textured walls: for each column the rows
where the wall starts and ends, which column of the source it shows, where in it to start and how
far each row goes on. 80 columns of 120 rows take about 190,000 cycles with FX:

```csharp no-sample
// ceiling to first[i], the source's column across[i] to second[i], then floor
CX16.Affine.Columns(0, 0, 120, first, second, across, start, step,
    ceiling, floor);
```

### Columns of text

`CX16.TextColumns` fills columns of the text screen from runs of equal cells, three bytes a run:
how many, the screen code and the color. A column takes runs until they make up its rows, then the
next begins:

```csharp no-sample
CX16.SetCharset(CX16.CharsetGraphics);        // PETSCII's lines and blocks
// 20 blanks on blue, 20 half blocks, 20 blanks on gray: one column of 60
byte[] runs = new byte[] { 20, 0x20, 0x60, 20, 0x62, 0x68, 20, 0x20, 0xB0 };
CX16.TextColumns(1, 40, 60, runs);            // page 1, column 40, 60 rows
CX16.ShowText(1);
// ... and before the program ends
CX16.ShowText(0);
CX16.SetCharset(CX16.CharsetIso);
```

- **Pages:** page 0 is the screen `Out` writes to; page 1 lies at the start of the video memory,
  where the bitmap would be, so it is for the text modes. `TextColumns` draws into either; draw into
  the hidden one, then `ShowText` it. `Print` writes to the page that is shown.
- **Codes** are screen codes, not characters: what is in the video memory.
- **Character sets:** `SetCharset` loads ISO (what `Clear` switches the screen to), PETSCII with
  graphics characters or PETSCII with small letters. Go back to `CharsetIso` before printing.
- A full screen of runs (80 columns of up to 11 runs) takes about 170,000 cycles.

## Tiles

`CX16.Tiles` is layer 0 of the video chip as a map of tiles that scrolls smoothly: the background
of most games. It is behind the text and the sprites, and it is the layer the bitmap uses, so each
takes it from the other; a screen mode change switches it off (`Enable` again after one).

```csharp no-sample
// 64 by 64 tiles of 8x8 pixels, 4 bits a pixel
CX16.Tiles.Enable(64, 64, 8, 4);
// tile 1's picture: 32 bytes, two pixels a byte, the left one in the high bits
CX16.Tiles.SetTile(1, brick);
CX16.Tiles.Fill(1);
// column, row, tile
CX16.Tiles.Set(5, 3, 2, paletteOffset: 1, flipHorizontally: true);
CX16.Tiles.Scroll(frame, 0);              // the picture moves left
```

- **Map:** 32, 64, 128 or 256 tiles each way (two bytes a tile, from `MapAddress`), tiles of 8x8
  or 16x16 pixels, 2, 4 or 8 bits a pixel, a tile index of 0 to 1023. The 1-bit mode of the video
  chip, which works like text, isn't there.
- **Colors:** pixel color 0 is see-through (tile 0, empty at first, shows what is behind the layer,
  black). With 4 bits a pixel a map entry's palette offset (0-15) adds 16 times itself to the
  colors 1-15; colors above 15 are not changed.
- **Where in the video memory:** with `Enable`'s defaults the map starts at $00000 and the tile
  pictures follow it at the next multiple of 2048 (`TileAddress`): in the 75 KB below the sprites
  ($13000), which the bitmap uses too. `mapAddress` and `tileAddress` choose other places
  (multiples of 512 and 2048); the map and the tiles can go anywhere up to $1F9C0, so keep them
  clear of the sprite shapes, the text screen and the character set (see
  [Where things are in the video memory](#where-things-are-in-the-video-memory)).
- **Scrolling:** `Scroll(x, y)` takes 0 to 4095 (more wraps round), the picture moves left and up
  as they grow, and the map repeats where it ends; `ScrollX` and `ScrollY` read it back.
- `Enable` clears the map, `Fill` and `Clear` set all of it, `Hide` and `Show` switch the layer,
  and what doesn't fit (a size, an index, an address, a picture of the wrong length) gives `false`
  and changes nothing.
- **Speed**, at 8 MHz (a frame is 133,000 cycles): `Fill` of a 64x64 map 120,000; `Set` and `Get`
  about 1,000 a tile; `Scroll` 400; `SetTile` 2,700 for 32 bytes. A frame can change a hundred
  tiles and scroll.

## Sound

The X16 makes sound in three ways, all reached from C#:

| Chip | Class | What it plays |
|---|---|---|
| the video chip's sound generator (PSG) | `CX16.Tone`, `CX16.Silence` | 16 voices of pulse, sawtooth, triangle or noise waves |
| the FM chip (YM2151) | `CX16.Fm` | 8 channels of 4 operators that modulate each other |
| the video chip's PCM channel | `CX16.Pcm` | samples, in the background ([Sampled sound](#sampled-sound)) |

This plays a 440 Hz triangle wave on the PSG, then the same pitch on the FM chip. `Wait` is the
sample's own loop of `CX16.WaitFrame()` calls, a sixtieth of a second each:

<!-- sample: samples/SoundDemo.cs psg-and-fm -->
```csharp
// 1. The video chip's sound generator: a triangle wave of 440 Hz, voice 0.
CX16.Print(2, 4, "1. PSG triangle, 440 Hz", CX16.White);
CX16.Tone(0, 440, 40, CX16.Triangle);
Wait(60);
CX16.Silence(0);
Wait(30);

// 2. The FM chip: the same pitch as a pure tone, from MIDI note 69.
CX16.Print(2, 5, "2. FM sine, A 440 Hz", CX16.White);
CX16.Fm.SetPatch(0, CX16.Fm.Sine);
CX16.Fm.NoteOn(0, 69);
Wait(60);
CX16.Fm.NoteOff(0);
Wait(30);
```

`CX16.Tone(voice, hertz, volume, waveform)` rounds the frequency to the chip's steps of 0.37 Hz.

### The FM chip

```csharp no-sample
CX16.Fm.Reset();  // silences everything, sets every channel to a sine
CX16.Fm.SetPatch(0, CX16.Fm.Organ);         // an instrument on channel 0
// a note: MIDI 69 is the A of 440 Hz (13 to 108 are in the chip's range)
CX16.Fm.NoteOn(0, 69);
CX16.Fm.SetVolume(0, 100);      // 0 to 127, 127 the instrument's own level
CX16.Fm.SetPan(0, left: true, right: false);
CX16.Fm.NoteOff(0);  // it dies away as the instrument's release says
```

- **Instruments:** `CX16.Fm.Sine` (one pure tone, to hear a pitch with) and `CX16.Fm.Organ` (four
  operators an octave apart) are built in. Others are 26 bytes in the order of the chip's registers
  (`SetPatch` documents the layout): the algorithm, feedback and speakers; vibrato; and for each of
  the four operators the ratio (MUL, DT1), level (TL, 0 loudest to 127 silent) and envelope (KS,
  AR, D1R, D2R, D1L, RR). What the sound of such numbers is, the YM2151's manual says.
- **The ROM's presets:** the ROM's 162 presets (`ym_loadpatch`) are not reachable yet; and the
  ROM's audio routines keep a copy of the chip's registers of their own, so don't drive the chip
  with both.
- **`CX16.Fm.NoteOn(channel, note, fine)`:** `fine` is 0 to 63 sixty-fourths of a semitone above
  the note. The chip is tuned for the X16's 3.58 MHz clock.
- **`CX16.Fm.Write(register, value)`** is the chip's own interface for what has no call (the LFO,
  noise, the timers). It waits until the chip is ready: a write that comes while it is busy (150
  cycles) is dropped. Its registers can't be read back, so `CX16.Fm` keeps what it needs (the
  algorithm of each channel, the levels, the volume) and `Write` should stay off the registers
  $20-$27 and $60-$7F.

### Sampled sound

`CX16.Pcm` plays samples on the video chip's PCM channel, in the background:

```csharp no-sample
// a byte[] of signed 8-bit samples; returns at once
CX16.Pcm.Play(samples, 8000);
CX16.Pcm.Play(music, 22050, sixteenBit: true, stereo: true, loop: true);
// from the banked RAM, as Banks counts
CX16.Pcm.PlayBanked(address, count, 16000);
CX16.Pcm.Volume = 10;                  // 0 to 15
if (!CX16.Pcm.IsPlaying) CX16.Pcm.Stop();
```

- **The samples are signed**, 16-bit ones low byte first, stereo left before right. A WAV file's
  8-bit samples are unsigned: flip the top bit of each. Rates are 191 to 48828 Hz, in the chip's
  steps of 381 Hz (8000 plays at 8011).
- **Nothing to call while it plays:** the chip interrupts when its 4 KB buffer is down to 1 KB, and
  a handler in the runtime fills it up. The handler is hooked into the KERNAL's interrupt vector
  ($0314) at the first `Play`, and taken out when the program ends.
- **Long sounds** don't fit in 38 KB: load them from a file a piece at a time into the banks
  (`Banks.Write`), then `PlayBanked`. The bytes must stay as they are while they play. Playing
  straight from a file is not there.
- **Gaps:** a refill that comes later than the last 1 KB lasts (an eighth of a second at 8000 Hz
  mono 8-bit, 5 ms at 48828 Hz stereo 16-bit) is heard. Interrupts are off during disk loads and
  during some drawing with VERA FX.
- **Processor time**, measured: 2% at 8000 Hz mono 8-bit, 4% at 16000, 10% at 22050 Hz mono
  16-bit, 46% at 48828 Hz stereo 16-bit.

### Hearing and recording it

The emulator makes no sound without a window, and cannot record without one either. In a window,
x16emu's `-wav` option records what it plays to a file, and `CX16.StartRecording()` (the
emulator's debug register $9FB6) lets the program start the recording itself.

## Date, time and random numbers

- **`Clock.UtcNow`, `Clock.UnixMilliseconds`:** the X16's real-time clock, read once when a program
  first asks, and from then on advanced by the jiffy clock (sixtieths of a second), so it has
  fractions of a second and costs no more reads. The clock keeps what was set, usually the local
  time: the X16 knows no time zone, so the "UTC" of `Clock.UtcNow` is whatever the clock says. A
  real X16 has to have the time set (`CX16.SetDateTime`, or BASIC's `SETTIME`); x16emu's `-rtc`
  option gives it the computer's time.
- **`CX16.SetDateTime(year, month, day, hour, minute, second)`:** sets it (1900 to 2155; dates that
  don't exist are ignored).
- **`Clock.Monotonic`:** the jiffies since power-on, plus a start somewhere in the first second,
  taken from the hardware's random bits (a monotonic clock's origin is up to the machine). That is
  what makes `SeededRandom.FromClock()` give different numbers on every run, even on a machine
  whose clock isn't set.
- **`CX16.Entropy`:** 24 random bits from the KERNAL, for a seed:
  `new SeededRandom((ulong)CX16.Entropy)`.

## Math

llvm-mos's C library has no `sin`, `cos`, `tan`, `exp`, `log`, `log2`, `log10`, `pow` or `atan2`,
which `Math` (and `MathF`) need. The X16's runtime has them, from FreeBSD's msun (fdlibm). A
program that uses one gets all of them, and nothing is in a program that doesn't.

| | `Math` (`double`) | `MathF` (`float`) | `CX16.Sin`, `CX16.Cos` |
|---|---|---|---|
| Accuracy | a unit in the last place or two (`tan` three) | a few units in the last place of a float | 1.5e-5 |
| Cycles a call | 380,000 to 870,000 | 9,000 to 53,000 | about a hundred |
| Size | some 28 KB, plus 18 KB of soft-double routines | no `double` routines needed | a table of 65 numbers |

**`Math`:**

- **Accuracy:** double precision, a unit in the last place or two (`tan` three), checked against a
  computer's math library and in the emulator. Two exceptions, to keep `pow` from being 12 KB:
  `pow` with a whole-number exponent is exact where the result is, and for the others it is good to
  about `|y * log(x)|` units in the last place (1e-14 up to results near e^100). `sin`, `cos` and
  `tan` reduce their argument exactly up to 1.6 million radians; beyond that they lose a digit for
  every factor of ten.
- **Size and speed:** the functions are some 28 KB of code, on top of the 18 KB of the soft-float
  routines every `double` program has, so the build compiles them like the program's own code and
  moves the big ones into banks (see [Code in banks](#code-in-banks)). A call takes 0.4 to 0.9
  million cycles: 50 to 110 milliseconds at 8 MHz (measured: `sin` 400,000, `exp` 380,000, `log`
  450,000, `atan2` 620,000, `pow` 870,000, a `double` multiplication 37,000, `sqrt` 80,000). A game
  that needs many sines a frame wants `MathF`, or `CX16.Sin`.

**`MathF`:** `Sin`, `Cos`, `Exp`, `Log`, `Pow` and `Tanh` of a `float` are computed in `float`: a
polynomial for sine and cosine, FreeBSD's `expf` and `logf` for the others.

- They are 10 to 16 times faster (`sin` 24,000 cycles, `exp` 24,000, `log` 27,000, `tanh` 31,000,
  `pow` 53,000, or 9,000 for a whole exponent).
- They are good to a few units in the last place of a float (1e-7 relative: `Sin`, `Cos` an
  absolute 1e-7, `Tanh` 3e-7).
- They use no `double` at all, so a program that only has floats doesn't carry the soft-double
  routines (18 KB).
- `Pow` with another exponent than a whole one up to 64 loses `|y * log(x)|` units. Beyond 8192
  radians `Sin` and `Cos` lose a digit for every factor of ten.
- A table with linear interpolation reaches 1e-7 only with 2,048 entries of 4 bytes (8 KB), and
  then it is not much faster than the polynomial, so `MathF` has none.

**`CX16.Sin(angle)` and `CX16.Cos(angle)`**, for games that turn things by whole steps: the angle
in 256ths of a turn, the result from -32767 to 32767, from a table of 65 numbers: good to 1.5e-5,
about a hundred cycles.

## Banked RAM

`Banks` copies bytes to and from the banked RAM, which is 63 banks of 8 KB in the emulator (512 KB;
the KERNAL keeps bank 0) and up to 255 on a machine with 2 MB:

```csharp no-sample
Banks.Write(100000, tile);  // an address in all the banks, one after another
Banks.Read(100000, tile);
Banks.Fill(0, Banks.Size, 0);
int b = Banks.Peek(5);          // -1 outside the banks
```

A program's pointers are 16 bits, so nothing it uses, not an object or an array, can be in a bank.
The processor sees one bank at a time in a window at $A000, and `Banks` switches the bank (the
register at $00), copies, and switches back, with interrupts off.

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

- Addresses run over the banks without a gap, so a copy can cross from one into the next.
- A copy that doesn't fit in the banks returns false and does nothing.
- The banks hold whatever was in them at startup.

### Loading a file into the banks

`Banks.Load` reads a whole file from the card straight into the banks and returns how many bytes it
was, or -1:

```csharp no-sample
int length = Banks.Load(0, "level1.bin");     // or "data/level1.bin"
```

It is one KERNAL `LOAD`, without the code behind `File`: a program that only loads a file came out
at 6 KB, where one that reads it with `File` and writes it to the banks was 24 KB. The name is
ASCII, in the current folder of the drive the program came from. Leave room: the length isn't
known before the file is read, and a file longer than the banks from that address on overwrites
what is there.

### Arrays in the banks

`BankedArray<T>` is an array whose elements are in the banks, for data that doesn't fit in the
38 KB. `Banks.Alloc` reserves the room (a pointer that moves forward; `Banks.Reset` or
`Banks.Release(mark)` takes it back), and the array copies each element in and out. This counts
primes with the flags in banked RAM:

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

Many elements at once are faster:

```csharp no-sample
BankedArray<int> counts = BankedArray<int>.Create(100000);   // 400 KB, zeroed
counts[5]++;
counts.Read(0, span);                                  // many at once is faster
```

- `T` is any unmanaged type, including structs that lie across the border between two banks.
- Every access is a bank switch and a copy, a few hundred cycles, so loop over ranges with `Read`
  and `Write` when there are many elements.
- An index out of range stops the program, as for `List<T>`.
- `Create` returns a not-created array when the banks are full.

`BankedList<T>` is the growable kind, with `Add`, `AddRange`, the indexer, `Read`, `RemoveAt` and
`Clear`. Like `List<T>` it is a handle, so copies share the elements; its count and capacity are
kept in the banks too. It doubles when full, in place while it is the last thing `Banks.Alloc`
handed out, and otherwise into a new region (the old one stays reserved until `Banks.Reset` or
`Banks.Release`).

## Fibers and timers

`Fiber`, channels and the timers work as on the C64
([fibers on a Commodore 64](../concurrency/use-fibers.html#fibers-on-a-commodore-64)).

- A switch also keeps the RAM bank, so fibers may run code that is in banks.
- A fiber takes 2 KB of the heap for its stack unless `Spawn` is given another size (512 bytes at
  least, which little code gets by with), so a program with fibers usually has to ask for
  [more heap](#more-heap).
- In the headless emulator, where the clock stands still, what a program sleeps is added to the
  clock.
- Sockets aren't there: the X16 has no network.

## Large methods

Only a whole method moves into a bank, and one over 7 KB (7168 bytes) doesn't: it takes fixed RAM
for good, however many banks are free. `Main` gets there easily. 6502 code is long (50 lines can
come to 13 KB), and the compiler builds the methods a method calls into it, above all those called
once.

A build that needs banks, or doesn't fit, names such methods:

```text
[cx16]   Game: Game_Program__Main is 13168 bytes, too large for a bank (7168 at most): it stays in fixed
RAM. Split it, with [MethodImpl(MethodImplOptions.NoInlining)] on the parts, and they can move.
```

The name is the program's, the type's and the method's; the size is what was measured before
anything moved. A program that fits as it is gets no such line.

Split the method, and **mark each part** so that it stays a method of its own:

```csharp no-sample
using System.Runtime.CompilerServices;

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
```

**Without the attribute, splitting doesn't help:** the parts are put together again. Tried on a
sample whose `Main` is 13 KB:

| `Main` | Largest method | Heap left |
|---|---|---|
| as it is | 13,168 bytes | 4,876 bytes |
| in three parts, not marked | 12,994 bytes | 548 bytes |
| in three parts, marked | 6,940 bytes, in a bank | 6,828 bytes |

- **Where to cut:** by what runs when (setting up, one level, the end), not through a loop that
  runs often: a call into a bank costs about 33 cycles more (see [Code in banks](#code-in-banks)),
  which a part called once a frame doesn't notice and one called for every pixel does.
- **Data between the parts** goes in parameters and return values, or in `static` fields.
- **A part that is still too large** is named again: split it further.
- Marking the library's own methods wouldn't do this for you: it made one sample smaller and
  another larger.

## More heap

A program with code in banks is given 4 KB of heap if there is enough code to move. One that
allocates more asks for it, in bytes, in the project file:

```xml
<PropertyGroup>
  <ZeroCx16Heap>9000</ZeroCx16Heap>
</PropertyGroup>
```

More functions then go into banks, as far as there are any to move; the build says how little it
got if that is less than 3 KB or than asked for.

## Code in banks

A program with more code than the 38 KB of fixed RAM keeps its largest functions in RAM banks. The
build does it by itself when the first link is too big:

1. It links once with room to spare, to see how big each function is. The program's own functions
   count, the math library's, and the floating point of the compiler's library (`libcrt.a`, whose
   members are LLVM IR): about 25 KB for a program that computes with doubles.
2. It moves the largest functions (150 bytes or more, up to 7 KB) into banks, about as much as is
   over plus 4 KB, and links again, moving more if it was not enough. Once the program links, it
   goes on moving while less than 4 KB are left for the heap, and keeps the link that left the
   most; so a banked program can take a few links more.
3. A moved function `f` becomes `f__bank`, placed at $A000 in a bank of its own. A small function
   `f` stays in fixed RAM: it saves the bank register (the byte at $00), selects the bank, calls
   `f__bank`, and puts the old bank back. Calls, function pointers and virtual calls all go through
   it, so nothing else in the program changes. Each costs about 20 cycles and 40 bytes of fixed
   RAM.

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

The banks are written to a second file next to the program, `NAME.BNK` (the program's name in
capitals, at most 12 characters). At startup the program loads it from the disk it came from, in
one KERNAL `LOAD` into $A000, which carries on into the next bank when one is full. So the two
files have to be together: on an SD card, and for `x16emu` in the folder given with `-fsroot`.

A call through a thunk costs about 33 cycles more (measured in `x16emu`: 60,000 calls of a small
function took 183 jiffies in fixed RAM and 198 banked, 407 and 440 cycles a call, so a call that
does little gets 8% slower). The build moves the largest functions, which are rarely the ones that
loop.

Only code moves: the data, the heap and the stack stay in fixed RAM. The data banks of `Banks`
start after the code banks, so such a program has that many fewer. A program that fits has no
`.BNK` file, and nothing is different.

## How output reaches you

An X16 has no standard output and no exit code. In the emulator, the runtime also writes each
character and the exit code to the emulator's debug registers, which is how the repository's
scripts read a program's output. On a real X16 those registers aren't there: the runtime leaves
them alone, and a program ends at BASIC's `READY.`.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, with a clone of the repository.

### Get the tools

```bash
./setup.sh --cx16
```

The tools are the C64's (NativeAOT-LLVM and llvm-mos 23.4.0 or newer, which has `mos-cx16-clang`),
and the emulator, [x16emu](https://github.com/X16Community/x16-emulator) (release 49 was used).
`setup.sh` doesn't download it, but says whether it and its ROM are found. Put it on the `PATH`, or
set `X16_EMULATOR` (`X16_HOME`, `/Applications/X16` and `~/X16` are tried too), and `X16_ROM` if
its `rom.bin` isn't next to it.

### Build and run

```bash
./build.sh --cx16                 # the samples that fit, into bin/cx16/*.prg
./run.sh --cx16 Refs              # prints the output, exits with the program's code
./run.sh --cx16 --window Minimal  # shows the X16's screen, at its real speed
./run.sh --cx16 --window --capture Mouse  # the window keeps the mouse and keyboard
./run.sh --cx16 QuizStep2 < answers.txt
./test.sh --cx16                  # every X16 sample, compared with tests/expected
```

- `run.sh --cx16` reads the emulator's debug registers, which `cx16/runtime.c` writes each
  character and the exit code to, and feeds input through a cartridge image; `cx16/run.sh` and
  `cx16/watch.py` have the details.
- `run.sh` points `-fsroot` at `bin/cx16/`, and starts the emulator with `-rtc`, which gives it the
  computer's time. `./run.sh --cx16` and `./test.sh --cx16` keep a program and its `.BNK` together
  (the banks go to `bin/cx16/NAME.BNK`).
- `X16_SDCARD=sdcard.img.zip ./run.sh --cx16 Name` runs a program with a copy of a card image
  instead of a folder (the emulator's release has an empty one), and where there is one,
  `./test.sh --cx16` runs the samples that use the disk both ways.
- The headless runs (`./test.sh --cx16`) draw nothing and have no frame interrupt, so there
  `WaitFrame` gives up after about two frames' time, and the clock, the joysticks and the mouse
  stand still; the demo's checks read the video memory back, and leave those two to a run in a
  window.
- `--capture` keeps the mouse in the window, whose pointer covers 0-639 across and 0-479 down.
- `ZERO_CX16_HEAP=9000 ./build.sh --cx16 Name` asks for more heap, as `ZeroCx16Heap` does in a
  project. `samples/SmallArena.cs` needs it (`build.sh` sets it).
- `ZERO_CX16_BANK=Name ./build.sh --cx16 Sample` moves the functions whose names contain `Name`
  into banks, whether the program needs it or not, for trying what a banked call costs.
- `SmallBuilders`, `SmallDoubles`, `SmallFloats`, `SmallFormats` and `SmallDoubleFormats` have
  more code than the fixed RAM, so they keep code in banks.

### Where the code is

| What | Where |
|---|---|
| the `CX16` class; `Bitmap`, `Tiles`, `Affine`, `Fm`, `Pcm` | `lib/CX16.cs`, `lib/Bitmap.cs`, `lib/Tiles.cs`, `lib/Affine.cs`, `lib/Fm.cs`, `lib/Pcm.cs` |
| `Banks`, `BankedArray<T>`, `BankedList<T>` | `lib/Banks.cs`, `lib/BankedArray.cs`, `lib/BankedList.cs` |
| `File`, `Disk` | `lib/File.cs`, `lib/Disk.cs`, on `cx16/runtime.c` |
| `Math` functions | `cx16/math.c` |
| moving code into banks | `sdk/ZeroCSharp.Bitcode/X16.cs` |

### The samples

| Sample | What it shows or tests |
|---|---|
| `CX16Demo.cs` | most of `CX16`: `./run.sh --cx16 --window CX16Demo` |
| `Mouse.cs` | a pointer, an arrow as an 8-bit sprite that the mouse moves, with the wheel counted: `./run.sh --cx16 --window --capture Mouse` |
| `ScreenModes.cs` | every screen mode |
| `BitmapDemo.cs` | draws a picture and checks every function against the video memory |
| `BitmapShapes.cs` | fills, lines and triangles against the exact rule, with the FX helpers and without them |
| `VeraFxDemo.cs` | the same for the multiplier and `CX16.Affine` |
| `ColumnsDemo.cs` | the columns of all three kinds (`CX16.Bitmap.Columns`, `CX16.Affine.Columns`, `CX16.TextColumns`), the second picture (`CX16.Bitmap.Show`, `CX16.ShowText`) and the character sets |
| `TileDemo.cs` | draws four tiles in code into a map that scrolls, and checks the registers and the video memory for every function and for other sizes |
| `SoundDemo.cs`, `PcmDemo.cs` | the PSG, the FM chip, and each kind of sampled sound |
| `DiskList.cs`, `DiskFolders.cs` | `Disk` |
| `DiskFiles.cs`, `DiskInfo.cs`, `DiskChange.cs` | the files; `samples/Files.cs` is for the other targets (it wants 64 KB arenas and writes into the middle of files) |
| `ClockSeed.cs` | the clock and the random bits; it sets the clock and puts the time back (to the second) |
| `SmallMathFunctions.cs` | the math functions, in the emulator; `cx16/test-math.c` (`cc -O1 -o /tmp/test-math cx16/test-math.c -lm`) checks them against a computer's math library |
| `BanksDemo.cs`, `BankLoad.cs` | `Banks` and `Banks.Load` |
| `BankedDemo.cs` | a 240 KB array of structs and a sieve over flags in the banks |
| `BankedListDemo.cs` | grows a `BankedList<T>` to 5,000 structs; its 13 KB `Main` is the one in [Large methods](#large-methods) |
| `SmallFibers.cs`, `SmallChannels.cs` | fibers and channels |

### Testing sound

The emulator makes no sound without a window, and cannot record without one either, so
`./test.sh --cx16` only runs `samples/SoundDemo.cs` and `PcmDemo.cs` through and checks what
`CX16.Fm` and `CX16.Pcm` refuse and what they tell the chips (its PCM buffer never empties there).
`./test.sh --cx16-audio` (`cx16/test-audio.sh`) opens the emulator for each of the two with `-wav`,
which records what it plays, lets the program start the recording itself (`CX16.StartRecording()`,
the emulator's debug register $9FB6) and measures the file (`cx16/audio-check.py`, with numpy): the
pitch of the PSG tone and of the FM notes within 1.5 Hz, the partials of the organ, a fifth as two
peaks, a note in the left speaker only, and the volume ratio of two volumes to a few percent of
what 0.75 dB a step gives. That is how the pitch formulas were checked, and a regression in them
shows there. For `PcmDemo` it measures the pitch and length of each sound, the speaker and the
volume.
