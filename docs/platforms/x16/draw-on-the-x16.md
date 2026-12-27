---
title: Draw text, sprites, tiles and bitmaps on the X16
index: 2
---

# Draw text, sprites, tiles and bitmaps on the X16

The X16's video chip can show several kinds of picture at once. Choose by what you want to draw:

| What you want on the screen | Use |
|---|---|
| Text, and small pictures that move | [Text, sprites and a mouse pointer](#show-text-sprites-and-a-mouse-pointer-on-the-x16) |
| A world that is bigger than the screen | [A background of tiles](#scroll-a-background-of-tiles-on-the-x16) |
| Lines, circles and single pixels | [A bitmap](#draw-a-bitmap-on-the-x16) |

If you haven't built a program for the X16 yet, start with [Build for the Commander X16](build-for-cx16.html).

## Show text, sprites and a mouse pointer on the X16

This part shows how a program for the Commander X16 writes colored text, moves pictures around the
screen, and reads the keyboard, a game controller and the mouse. The example is a demo in which a ball
bounces across the text, and a tone follows its height, until you press a key.

Everything here is in the library's `CX16` class. [Build for the Commander X16](build-for-cx16.html)
shows how to build and run a program.

### Write text at a position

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

### Show and move a sprite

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
[Play sound](play-sound-on-the-x16.html#play-sound-on-the-x16).

`HideSprite` hides a sprite, and `ShowSprite` brings it back as it was.

#### Bigger sprites, or more colors

The long form takes any width and height of 8, 16, 32 or 64 pixels, with 4 or 8 bits for each pixel. 8
bits give 256 colors. You also choose where the picture goes in the video chip's memory:

```csharp no-sample
// 16 by 16 pixels, 8 bits each: 256 bytes, at $15000 in video memory
bool ok = CX16.Sprite(0, 0x15000, arrow, 16, 16, 8);
```

It returns `false`, and changes nothing, when the picture's length doesn't fit the numbers. The
addresses from `$15000` to `$1AFFF` are free for such pictures. [Where things are in the video
memory](#where-things-are-in-the-video-memory) has the whole map.

### Read keys and game controllers

| Call | What it gives you |
|---|---|
| `CX16.ReadKey()` | The next key pressed, as its character (`'\n'` for RETURN), or 0 if there is none. It doesn't wait. Keys without an ASCII character come as the X16's own codes |
| `CX16.Joystick(0)` | The keyboard used as a joystick: the cursor keys, Ctrl and Alt |
| `CX16.Joystick(1)` to `(4)` | A game controller |

`Joystick` returns `CX16.Up`, `Down`, `Left`, `Right`, `Fire` and `Fire2` added up, so test each one
with `&` (`&&&` in F#): `(CX16.Joystick(0) & CX16.Left) != 0`. A controller that isn't there gives 128.

### Follow the mouse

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

```fsharp no-sample no-check reason="calls the X16 hardware"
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

### Bigger characters: screen modes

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
[bitmap](#draw-a-bitmap-on-the-x16), a picture in which you can set each pixel.

A character is always 8 by 8 pixels of the picture. With fewer columns the picture has fewer pixels,
and each one is 2 or 4 times as wide on your screen. Sprites and the mouse count in the same pixels.
For example, in `Text40x30` the mouse goes from 0 to 319 across and from 0 to 239 down, and a sprite at
(304, 224) is in the bottom right corner.

A change of mode clears the screen and sets the video chip up again. The character set and the sprites
stay as they are, and the mouse learns the new size without a new `MouseOn`. If you wrote to the video
chip's own registers, do that again. A number that isn't a mode changes nothing, and `SetMode` returns
`false`.

### Memory of the processor, and of the video chip

`CX16.Peek(address)` reads a byte of the processor's memory and `CX16.Poke(address, value)` writes one.
The video chip has 128 KB of its own that the processor can't address. For that memory, use
`CX16.VPeek` and `CX16.VPoke`. Nothing checks these addresses, so a `Poke` to a wrong one can
overwrite your own program.

Put the screen, the sprites and the mouse back before your program ends: [Before the program
ends](build-for-cx16.html#before-the-program-ends) has the calls.

The complete demos are
[`samples/CX16Demo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/CX16Demo.cs) and
[`samples/Mouse.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Mouse.cs).

## Scroll a background of tiles on the X16

Many games show a world bigger than the screen, and the screen moves over it. Drawing every pixel of
such a world again in each frame would be far too slow. The usual answer is **tiles**: a few small
pictures, such as a brick, some grass and a piece of sky, and a **map** that says which picture goes in
each place. The video chip puts the picture together from them, and to scroll you only give it one new
position.

`CX16.Tiles` does this on the Commander X16. The tiles appear behind the text and the sprites, so text
can show the score, and sprites can be the player and the enemies.

### An example

This makes a map of 64 by 64 tiles, fills it with bricks, puts one other tile in it, and scrolls to the
left until a key is pressed:

```csharp no-sample
CX16.Clear(CX16.Black);
// 64 by 64 tiles of 8x8 pixels, 4 bits a pixel
CX16.Tiles.Enable(64, 64, 8, 4);

byte[] picture = new byte[32];
for (int i = 0; i < 32; i++)
    picture[i] = i % 16 < 4 ? (byte)0x77 : (byte)0x88;
CX16.Tiles.SetTile(1, picture);     // stripes in colors 7 and 8
for (int i = 0; i < 32; i++)
    picture[i] = 0x55;
CX16.Tiles.SetTile(2, picture);     // all color 5

CX16.Tiles.Fill(1);                 // tile 1 everywhere
CX16.Tiles.Set(5, 3, 2);            // tile 2 at column 5, row 3

int x = 0;
while (CX16.ReadKey() == 0)
{
    CX16.WaitFrame();
    CX16.Tiles.Scroll(x++, 0);
}
CX16.Tiles.Hide();
CX16.Clear(CX16.Blue);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="calls the X16 hardware"
CX16.Clear CX16.Black
// 64 by 64 tiles of 8x8 pixels, 4 bits a pixel
CX16.Tiles.Enable(64, 64, 8, 4) |> ignore

let picture = Array.zeroCreate<byte> 32
for i in 0 .. 31 do
    picture[i] <- if i % 16 < 4 then 0x77uy else 0x88uy
CX16.Tiles.SetTile(1, picture) |> ignore // stripes in colors 7 and 8
for i in 0 .. 31 do
    picture[i] <- 0x55uy
CX16.Tiles.SetTile(2, picture) |> ignore // all color 5

CX16.Tiles.Fill 1 // tile 1 everywhere
CX16.Tiles.Set(5, 3, 2) |> ignore // tile 2 at column 5, row 3

let mutable x = 0
while CX16.ReadKey() = 0 do
    CX16.WaitFrame()
    CX16.Tiles.Scroll(x, 0)
    x <- x + 1
CX16.Tiles.Hide()
CX16.Clear CX16.Blue
```

- `Enable` sets the tiles up: the columns and rows of the map, the size of a tile, and the bits for
  each pixel. It empties the map, so every place starts with tile 0, which is see-through.
- `SetTile` gives a tile its picture. An 8 by 8 tile with 4 bits for each pixel is 32 bytes: two pixels
  in a byte, the left one in the high bits, row after row.
- `Fill` puts one tile in every place of the map, and `Set` puts a tile at one column and row.
- `Scroll(x, y)` moves the picture left and up as the numbers grow. They go from 0 to 4095, and
  larger ones start again. Where the map ends, it repeats.

### Sizes, colors and mirrored tiles

- **The map** can have 32, 64, 128 or 256 tiles each way. It takes two bytes of video memory for each
  tile.
- **A tile** is 8x8 or 16x16 pixels, with 2, 4 or 8 bits for each pixel. Tiles are numbered from 0 to
  1023. The video chip also has a mode with 1 bit, which works like text; the library doesn't offer it.
- **Mirrored:** `CX16.Tiles.Set(5, 3, 2, flipHorizontally: true)` shows the tile the other way round,
  and `flipVertically` turns it upside down. So you need only one picture for the left and the right
  end of a wall.
- **Other colors:** with 4 bits for each pixel a tile has colors 0 to 15. `paletteOffset: 1` moves
  colors 1 to 15 up by 16, 2 moves them by 32, and so on up to 15. The same picture can then appear in
  other colors. In tiles with more bits, colors above 15 aren't changed by it.
- **Color 0** is see-through, and behind the tiles is black.

What doesn't fit, such as a size that isn't allowed, a place outside the map or a picture of the wrong
length, returns `false` and changes nothing.

### Where the tiles are kept

The map and the pictures are in the video chip's memory. Normally the map starts at `$00000`, and the
pictures follow at the next multiple of 2048. That is the 75 KB below the sprites, and the
[bitmap](#draw-a-bitmap-on-the-x16) uses the same place. The two also use the same layer of the
video chip. So a program shows tiles or a bitmap, not both.

`Enable` takes other addresses as `mapAddress`, a multiple of 512, and `tileAddress`, a multiple of
2048. They can be anywhere below `$1F9C0`. Keep them away from the sprites' pictures, the text screen
and the character set, because nothing checks that ([the map of the video
memory](#where-things-are-in-the-video-memory)). `MapAddress` and
`TileAddress` tell you where they are.

- A change of the [screen mode](#bigger-characters-screen-modes) switches the tiles
  off. Call `Enable` again after it.
- `Hide` and `Show` switch the layer off and on and keep the map and the pictures.
- `Clear` puts tile 0 in every place.
- `ScrollX` and `ScrollY` tell you the position now.

### How fast it is

The processor has 133,000 cycles in each frame:

| Call | Cycles |
|---|---|
| `Scroll` | 400 |
| `Set`, `Get` | about 1,000 for each tile |
| `SetTile` with 32 bytes | 2,700 |
| `Fill` of a 64x64 map | 120,000 |

So in one frame you can scroll and change a hundred tiles. `Fill` takes almost a whole frame, so use it
when a level starts.

[`samples/TileDemo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/TileDemo.cs)
draws four tiles in code and scrolls them.

## Draw a bitmap on the X16

A **bitmap** is a picture in which your program can set the color of every pixel. On the Commander X16
it is 320 by 240 pixels in 256 colors. Use it for charts, paintings, maps and simple 3D. For a
background that scrolls, [tiles](#scroll-a-background-of-tiles-on-the-x16) need far less work.

### Draw a picture

`CX16.Bitmap.Enable()` switches to the screen mode that has the bitmap. Then draw with the methods of
`CX16.Bitmap`:

```csharp no-sample
CX16.Bitmap.Enable();
CX16.Bitmap.Clear(0);

// Color 40 of the palette is now orange: red, green, blue, 0-15.
CX16.SetColor(40, 15, 8, 0);

CX16.Bitmap.Rectangle(0, 0, CX16.Bitmap.Width, CX16.Bitmap.Height, 15);
CX16.Bitmap.Line(10, 10, 300, 200, 40);
CX16.Bitmap.Fill(100, 50, 40, 30, CX16.Orange);
CX16.Bitmap.Circle(160, 120, 50, CX16.Green);
CX16.Bitmap.FillTriangle(20, 100, 120, 90, 70, 180, CX16.Gray);
CX16.Bitmap.Text(8, 8, "drawn", CX16.White);

while (CX16.ReadKey() == 0)
    CX16.WaitFrame();
CX16.SetMode(CX16.Text80x60);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="calls the X16 hardware"
CX16.Bitmap.Enable() |> ignore
CX16.Bitmap.Clear 0

// Color 40 of the palette is now orange: red, green, blue, 0-15.
CX16.SetColor(40, 15, 8, 0)

CX16.Bitmap.Rectangle(0, 0, CX16.Bitmap.Width, CX16.Bitmap.Height, 15)
CX16.Bitmap.Line(10, 10, 300, 200, 40)
CX16.Bitmap.Fill(100, 50, 40, 30, CX16.Orange)
CX16.Bitmap.Circle(160, 120, 50, CX16.Green)
CX16.Bitmap.FillTriangle(20, 100, 120, 90, 70, 180, CX16.Gray)
CX16.Bitmap.Text(8, 8, "drawn", CX16.White) |> ignore

while CX16.ReadKey() = 0 do
    CX16.WaitFrame()
CX16.SetMode CX16.Text80x60 |> ignore
```

This draws a frame around the picture, an orange line across it, a filled rectangle, a circle, a
filled triangle and a word. Then it waits for a key and goes back to the text screen.

Every method takes a column and a row in pixels, counted from the top left corner, and ends with a
color. These are all of them:

| Call | What it draws |
|---|---|
| `Clear(color)` | the whole picture in one color |
| `Plot(x, y, color)`, `Get(x, y)` | one pixel; `Get` reads its color |
| `Line(x1, y1, x2, y2, color)` | a line |
| `Fill(x, y, width, height, color)` | a filled rectangle |
| `Rectangle(x, y, width, height, color)` | only its outline |
| `Triangle(x1, y1, x2, y2, x3, y3, color)` | the outline of a triangle |
| `FillTriangle(x1, y1, x2, y2, x3, y3, color)` | a filled triangle, corners in any order |
| `Circle(x, y, radius, color)` | the outline of a circle |
| `Text(x, y, text, color)` | text at any pixel. A fifth argument gives it a background color |

What is outside the picture is cut off, so a line may start or end outside it. In another screen mode
these methods do nothing.

The text screen is still there, with 40 columns and 30 rows, in front of the bitmap. Its color 0 is
see-through, so `CX16.Print` can write a score over the picture.

When your program ends, go back to the usual screen with `CX16.SetMode(CX16.Text80x60)`
([Before the program ends](build-for-cx16.html#before-the-program-ends)).

### Choose the colors

A pixel holds a number from 0 to 255, and the **palette** says which color each number means. Colors 0
to 15 start as the C64's, from `CX16.Black` to `CX16.LightGray`. 16 to 31 are grays, and the rest are
other hues.

`CX16.SetColor(index, red, green, blue)` changes a color, with each part from 0 to 15. In the example,
`CX16.SetColor(40, 15, 8, 0)` makes color 40 orange. `CX16.GetColor(index)` reads one. Everything on
the screen that already uses the number changes at once, because the picture holds only the numbers.

### Draw without flicker: two pictures

If you draw while the picture is shown, the player sees it half finished. A second picture solves that:
draw into the one that isn't shown, and then show it.

`CX16.Bitmap.Show(row)` starts the visible picture at another row of the video memory, a multiple of
32. There isn't room for two full pictures. But if the screen is scaled so that 120 rows fill it, you
can draw the next picture from row 128 on while the last one is shown. The rows from 240 on are below
the normal picture, and from row 243 they reach into the memory of the sprites' pictures. Call
`CX16.Bitmap.Show(0)` before the program ends, because a change of the screen mode doesn't do it.

### Where things are in the video memory

The video chip has 128 KB of memory of its own. The X16's system uses it as in this table, and the
library follows it. Your own pictures can go anywhere from `$00000` to `$1F9BF` that you don't
otherwise need:

| Address | What |
|---------|------|
| $00000 to $12BFF | the bitmap (or tile maps and tiles) |
| $13000 to $14FFF | the 64 pictures of `CX16.Sprite(sprite, slot, ...)`, 128 bytes each |
| $15000 to $1AFFF | free for sprite pictures at an address of your own (`Sprite(sprite, address, ...)`); `CX16.Affine` puts its tiles at $15000 and its map at $19000 unless told otherwise |
| $1B000 to $1EBFF | the text screen |
| $1F000 to $1F7FF | the character set |
| $1F800 to $1F803 | where the multiplier leaves its result |
| $1F9C0 to $1FFFF | the video chip's own registers: sound, palette, sprite attributes |

### How fast it draws

One frame, a sixtieth of a second, has 133,000 processor cycles. The video chip has helpers for
drawing, called VERA FX, and the library uses them when the chip has them. These are the measured
cycles, with the helpers and without:

| | with FX | without |
|-|---------|---------|
| `Clear` (76,800 pixels) | 127,000 | 460,000 |
| `Fill`, the whole picture | 133,000 | 650,000 |
| `Fill`, 100 by 50 pixels | 25,000 | 100,000 |
| `Line` across the picture | 6,700 | 116,000 |
| `Circle` of radius 100 | 133,000 | 133,000 |
| `FillTriangle`, 10 by 10 | 25,000 | 24,000 |
| `FillTriangle`, 50 by 50 | 40,000 | 67,000 |
| `FillTriangle`, 100 by 100 | 93,000 | 140,000 |
| `FillTriangle`, 200 wide, 100 high | 140,000 | 180,000 |
| `Text`, a character | 12,000 | 12,000 |
| `Plot` | 1,500 | 1,500 |

So in one frame you can fill the whole picture once, or draw a few dozen lines. Almost all the time of
`Plot` is the call from C#, so when you want many pixels, use `Fill`, `Line` or `Text` instead of many
`Plot`s.

[Draw faster on the X16](draw-faster-on-the-x16.html#draw-faster-on-the-x16) explains the helpers, and shows how to rotate
pictures and draw walls.

The complete example is [`samples/BitmapDemo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/BitmapDemo.cs).
