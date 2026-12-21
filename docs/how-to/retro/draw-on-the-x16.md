---
title: Show text, sprites and a mouse pointer on the X16
index: 8
---

# Show text, sprites and a mouse pointer on the X16

This page shows how a program for the Commander X16 writes colored text, moves pictures around the
screen, and reads the keyboard, a game controller and the mouse. The example is a demo in which a ball
bounces across the text, and a tone follows its height, until you press a key.

Everything here is in the library's `CX16` class. [Build for the Commander X16](build-for-cx16.html)
shows how to build and run a program.

## Write text at a position

<!-- sample: samples/CX16Demo.cs cx16-text -->
```csharp
CX16.Clear(CX16.Black);
CX16.Border(CX16.Black);

string title = "C# on the Commander X16";
for (int i = 0; i < title.Length; i++)
    CX16.Print(9 + i, 2, title[i], CX16.Red + i % 6);
CX16.Print(4, 4, "zero-mode .NET, no runtime, 65C02", CX16.LightGray);
```

`CX16.Print(column, row, text, color)` writes at a place on the screen. It takes a text, a character
or a whole number, and it returns the column after the text, so the next call can go on from there.
The screen starts with 80 columns and 60 rows.

- **The color** is one of the 16 from `CX16.Black` to `CX16.LightGray`. For a background color, add 16
  times that color: `CX16.White + 16 * CX16.Blue` is white on blue.
- **Characters.** The X16 starts with PETSCII, Commodore's own character codes from the 1970s.
  `CX16.Clear` switches the screen to ISO text, where a character has its Latin-1 code, so letters such
  as `ä` and `é` print correctly. So call `Clear` before the first `Print`. When the program ends, the
  screen is switched back for BASIC.

`Console.WriteLine` works too. It writes below the text so far, and the screen scrolls.

## Show and move a sprite

A **sprite** is a small picture that the video chip shows in front of the screen, at any position. The
text behind it isn't changed, so to move it you only say where it is now. The X16 has 128 sprites,
numbered from 0.

The short form of `CX16.Sprite` takes a picture of 16 by 16 pixels in 16 colors. Each pixel is 4 bits,
so two pixels fit in a byte, the left one in the high bits, and the whole picture is 128 bytes. Color
0 is see-through. The demo draws a white ball, gives it to sprite 0, and then calls its `Frame` method
until a key is pressed:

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

The arguments of `CX16.Sprite` are the sprite's number, a **slot** and the picture. The library copies
the picture into the slot, a place in the video chip's own memory. There are 64 slots, and several
sprites can share one.

`Frame` moves the ball and changes the direction when it reaches an edge:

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

`CX16.WaitFrame` waits for the start of the next frame. A **frame** is one drawing of the screen, and
there are 60 in a second. Moving things right at the start keeps them from being drawn half at the old
place and half at the new one. It also gives the loop a steady speed. `CX16.Tone` is explained in
[Play sound](play-sound-on-the-x16.html).

`HideSprite` hides a sprite, and `ShowSprite` brings it back as it was.

### Bigger sprites, or more colors

The long form takes any width and height of 8, 16, 32 or 64 pixels, with 4 or 8 bits for each pixel. 8
bits give 256 colors. You also choose where the picture goes in the video chip's memory:

```csharp no-sample
// 16 by 16 pixels, 8 bits each: 256 bytes, at $15000 in video memory
bool ok = CX16.Sprite(0, 0x15000, arrow, 16, 16, 8);
```

It returns `false`, and changes nothing, when the picture's length doesn't fit the numbers. The
addresses from `$15000` to `$1AFFF` are free for such pictures. [Where things are in the video
memory](draw-bitmaps-on-the-x16.html#where-things-are-in-the-video-memory) has the whole map.

## Read keys and game controllers

| Call | What it gives you |
|---|---|
| `CX16.ReadKey()` | The next key pressed, as its character (`'\n'` for RETURN), or 0 if there is none. It doesn't wait. Keys without an ASCII character come as the X16's own codes |
| `CX16.Joystick(0)` | The keyboard used as a joystick: the cursor keys, Ctrl and Alt |
| `CX16.Joystick(1)` to `(4)` | A game controller |

`Joystick` returns `CX16.Up`, `Down`, `Left`, `Right`, `Fire` and `Fire2` added up, so test each one
with `&` (`&&&` in F#): `(CX16.Joystick(0) & CX16.Left) != 0`. A controller that isn't there gives 128.

## Follow the mouse

```csharp no-sample
CX16.MouseOn();
while (CX16.ReadKey() == 0)
{
    CX16.WaitFrame();
    // A star where the left button is held down.
    if ((CX16.MouseButtons & CX16.LeftButton) != 0)
        CX16.Print(CX16.MouseX / 8, CX16.MouseY / 8, '*', CX16.Yellow);
}
CX16.MouseOff();
```

<div class="fs-alt"></div>

```fsharp no-check reason="calls the X16 hardware, no-sample holds it"
CX16.MouseOn()
while CX16.ReadKey() = 0 do
    CX16.WaitFrame()
    // A star where the left button is held down.
    if (CX16.MouseButtons &&& CX16.LeftButton) <> 0 then
        CX16.Print(CX16.MouseX / 8, CX16.MouseY / 8, '*', CX16.Yellow)
CX16.MouseOff()
```

`MouseOn` switches on the mouse driver of the X16's operating system, which is called the KERNAL. The
driver uses sprite 0 as the pointer and moves it in every frame, so your program doesn't have to.
`MouseX` and `MouseY` are in pixels. Each character is 8 pixels wide and high, so dividing by 8 gives
the column and the row.

- **A pointer of your own:** give sprite 0 a picture first, and then call
  `CX16.MouseOn(defaultCursor: false)`.
- **The wheel:** `CX16.ReadMouseWheel()` says how many notches it has turned since you last asked.
  Away from you is negative and towards you is positive. The emulator passes on your PC's direction,
  so the "natural scrolling" setting turns it round.

## Bigger characters: screen modes

`CX16.SetMode(mode)` switches the screen to another number of columns and rows. `CX16.Columns` and
`CX16.Rows` then have the new numbers, and `CX16.Mode` says which mode it is:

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

The numbers are the same as in BASIC's `SCREEN` command. The last mode has a
[bitmap](draw-bitmaps-on-the-x16.html), a picture in which you can set each pixel.

A character is always 8 by 8 pixels of the picture. With fewer columns the picture has fewer pixels,
and each one is 2 or 4 times as wide on your screen. Sprites and the mouse count in the same pixels.
For example, in `Text40x30` the mouse goes from 0 to 319 across and from 0 to 239 down, and a sprite at
(304, 224) is in the bottom right corner.

A change of mode clears the screen and sets the video chip up again. The character set and the sprites
stay as they are, and the mouse learns the new size without a new `MouseOn`. If you wrote to the video
chip's own registers, do that again. A number that isn't a mode changes nothing, and `SetMode` returns
`false`.

## Memory of the processor, and of the video chip

`CX16.Peek(address)` reads a byte of the processor's memory and `CX16.Poke(address, value)` writes one.
The video chip has 128 KB of its own that the processor can't address. For that memory, use
`CX16.VPeek` and `CX16.VPoke`. Nothing checks these addresses, so a `Poke` to a wrong one can
overwrite your own program.

Put the screen, the sprites and the mouse back before your program ends: [Before the program
ends](build-for-cx16.html#before-the-program-ends) has the calls.

The complete demos are
[`samples/CX16Demo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/CX16Demo.cs) and
[`samples/Mouse.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Mouse.cs).

See also: [Scroll a background of tiles](scroll-tiles-on-the-x16.html) and [Draw a
bitmap](draw-bitmaps-on-the-x16.html).
