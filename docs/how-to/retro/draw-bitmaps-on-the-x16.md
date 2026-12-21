---
title: Draw a bitmap on the X16
index: 10
---

# Draw a bitmap on the X16

A **bitmap** is a picture in which your program can set the color of every pixel. On the Commander X16
it is 320 by 240 pixels in 256 colors. Use it for charts, paintings, maps and simple 3D. For a
background that scrolls, [tiles](scroll-tiles-on-the-x16.html) need far less work.

## Draw a picture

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

```fsharp no-check reason="calls the X16 hardware, no-sample holds it"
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

## Choose the colors

A pixel holds a number from 0 to 255, and the **palette** says which color each number means. Colors 0
to 15 start as the C64's, from `CX16.Black` to `CX16.LightGray`. 16 to 31 are grays, and the rest are
other hues.

`CX16.SetColor(index, red, green, blue)` changes a color, with each part from 0 to 15. In the example,
`CX16.SetColor(40, 15, 8, 0)` makes color 40 orange. `CX16.GetColor(index)` reads one. Everything on
the screen that already uses the number changes at once, because the picture holds only the numbers.

## Draw without flicker: two pictures

If you draw while the picture is shown, the player sees it half finished. A second picture solves that:
draw into the one that isn't shown, and then show it.

`CX16.Bitmap.Show(row)` starts the visible picture at another row of the video memory, a multiple of
32. There isn't room for two full pictures. But if the screen is scaled so that 120 rows fill it, you
can draw the next picture from row 128 on while the last one is shown. The rows from 240 on are below
the normal picture, and from row 243 they reach into the memory of the sprites' pictures. Call
`CX16.Bitmap.Show(0)` before the program ends, because a change of the screen mode doesn't do it.

## Where things are in the video memory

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

## How fast it draws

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

[Draw faster on the X16](draw-faster-on-the-x16.html) explains the helpers, and shows how to rotate
pictures and draw walls.

See also: [Show text, sprites and a mouse pointer](draw-on-the-x16.html) and
[`samples/BitmapDemo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/BitmapDemo.cs),
the complete example.
