---
title: Fast graphics and math on the X16
index: 3
---

# Fast graphics and math on the X16

The X16's processor runs at 8 MHz and can't multiply by itself. The video chip can do some of the work instead. This
page shows [how to rotate, scale and draw walls with its help](#draw-faster-on-the-x16), and
[which math functions are fast enough](#use-math-on-the-x16) for a game.

## Draw faster on the X16

Some pictures are too much work for the Commander X16's processor alone: a picture that turns, or the
walls of a 3D maze that change in every frame. This part shows the library calls for them, and how the
video chip helps. It assumes that you have drawn a [bitmap](draw-on-the-x16.html#draw-a-bitmap-on-the-x16) before.

### Rotate and scale a picture

`CX16.Affine` takes a source picture and draws it into the bitmap turned, larger, smaller, slanted or
mirrored. The source is made of tiles of 8 by 8 pixels, and a map says which tile goes where:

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

`Draw` doesn't take an angle. For each pixel it draws, it needs to know which pixel of the source to
copy, and you describe that with three pairs of numbers: where in the source the top left corner is,
how far to move there for each pixel to the right, and how far for each row down.

```text
  not turned                    turned by an angle
  right: move (1, 0)            right: move ( cos, sin)
  down:  move (0, 1)            down:  move (-sin, cos)
```

If the steps are twice as long, you skip every second pixel of the source, so the picture is half as
big. A negative step mirrors it.

- **Positions and steps** are in 256ths of a pixel of the source, so 256 means one pixel. `CX16.Sin`
  and `CX16.Cos` take an angle in 256ths of a full turn and return up to 32,767, so shifting by 7 gives
  the same scale. The first pair of numbers in the example keeps the middle of the source, pixel (32,
  32), in the middle of the drawn square.
- **The map** is 2, 8, 32 or 128 tiles each way, with up to 256 different tiles of 8 bits a pixel.
- **Outside the map** the picture repeats. With `Source(8, clip: true)` you see tile 0 there instead.
- **`transparent: true`** in `Draw` leaves the bitmap as it was where the source has color 0.
- **A map of 128** is 16 KB and doesn't fit at the usual place. `CX16.Affine.Source(128, tileAddress:
  0x19000, mapAddress: 0x15000)` puts it elsewhere and leaves room for 128 tiles.

A square of 64 by 64 pixels takes 93,000 cycles, less than one frame of 133,000. A full screen takes
about 9 frames. The processor's interrupts get their turn between the rows, so the clock and the mouse
go on. Without the video chip's help the same square takes 6,300,000 cycles, about 70 times as long.

<a id="columns-for-a-raycaster"></a>

### Draw the walls of a 3D maze

A **raycaster** is an old way to show a maze in 3D. For each column of the screen, the program finds
the wall that you would see there and how far away it is. A near wall fills most of the column and a far
one only the middle. Above the wall is the ceiling and below it the floor:

```text
   ceiling   . . . . . . . . . . .
             # # . . . . . . . . #      each column has three parts:
   wall      # # # # . . . # # # #        ceiling to row top[i]
             # # # # # # # # # # #        wall    to row bottom[i]
             # # # # . . . # # # #        floor   to the end
             # # . . . . . . . . #
   floor     . . . . . . . . . . .
```

`CX16.Bitmap.Columns` draws such a picture in one call. For each column you give the row where the wall
starts, the row where it ends and the wall's color:

```csharp no-sample
// column 0 + i: ceiling to top[i], wall[i] to bottom[i], floor to row 120
CX16.Bitmap.Columns(0, 120, top, bottom, wall, ceilingColor, floorColor);
```

It draws as many columns as the shortest of the three spans has. Each pixel is written only once, so
nothing flickers. 160 columns of 120 pixels take 213,000 cycles. One call for the whole picture
matters: a call for each column would cost more than the drawing itself.

For walls with a picture on them, use `CX16.Affine.Columns`. The picture is the source of
`CX16.Affine`, as above. For each column you also say which column of the source it shows, where to
start in it, and how far to move there for each row:

```csharp no-sample
// ceiling to first[i], the source's column across[i] to second[i], then floor
CX16.Affine.Columns(0, 0, 120, first, second, across, start, step,
    ceiling, floor);
```

80 columns of 120 rows take about 190,000 cycles with the video chip's help. To keep the drawing out
of sight until it is finished, use [two
pictures](draw-on-the-x16.html#draw-without-flicker-two-pictures).

<a id="columns-of-text"></a>

### Draw columns with characters

The text screen can show such a picture too, and it needs less work, because a character covers 64
pixels. `CX16.TextColumns` fills columns from **runs**. A run is three bytes: how many cells, which
character, and its color. A column takes runs until all its rows are filled, and then the next column
begins:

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

- **Two pages:** there are two text screens. Page 0 is the usual one, and page 1 is at the start of the
  video memory, where the bitmap would be, so it is only for the text modes. Draw into the hidden page,
  and then show it with `ShowText`. `CX16.Print` writes to the page that is shown, and
  `Console.WriteLine` always to page 0.
- **Which character:** the number is a screen code, the character's place in the character set. It is
  not the ASCII code.
- **Character sets:** `CharsetIso` has ordinary letters and is what `Clear` switches to.
  `CharsetGraphics` is PETSCII with lines and blocks, and `CharsetLowercase` is PETSCII with small
  letters. Go back to `CharsetIso` before you print text.

A full screen, 80 columns with up to 11 runs each, takes about 170,000 cycles.

<a id="the-multiplier"></a>

### Multiply with the video chip

The processor has no instruction to multiply, so `a * b` with two `int`s takes 2,200 cycles. The video
chip can multiply, and two calls use it:

| Call | What it does | With FX | Without |
|---|---|---|---|
| `CX16.Multiply(a, b)` | multiplies two `short`s and returns an `int` | 400 | 1,300 |
| `CX16.Dot(a, b)` | multiplies two spans of `short`s element by element and adds up the results, here for 100 pairs | 15,000 | 170,000 |

A loop in C# that does what `Dot` does takes 167,000 cycles. The compiler doesn't use the chip for `*`
by itself, so call these methods where it matters. A sum that is too big for 32 bits wraps round.

<a id="vera-fx"></a>

### VERA FX: the video chip's helpers

VERA is the name of the X16's video chip. From version 0.3.1 on it has helpers for drawing, called FX,
and the emulator has them too. You don't have to do anything to use them. `CX16.Bitmap`, `CX16.Tiles`,
`CX16.Affine`, `Multiply` and `Dot` use them where they are faster, and do the same without them, more
slowly, on an older chip.

- `CX16.HasVeraFx` says whether this chip has them.
- `CX16.UseVeraFx = false` switches them off, so that you can compare the two ways.

The rest of this section is about small differences that you may notice, and how the helpers work.

#### Lines and triangles can differ by one pixel

- **Lines.** In a long line, a pixel in the middle can be one off from where the exact calculation
  (Bresenham's) puts it, because the chip's slope has only 9 bits after the point. The two ends are
  always exact. The chip draws only lines that are wholly on the picture. The others are drawn by the
  processor.
- **Triangles.** A pixel belongs to a triangle when its center is inside. The left edge and the top row
  belong to it as well. With the chip, a pixel whose center is within 1/32 of a pixel of a side can
  differ from that rule. In a comparison of 38 triangles, 97 of 5,458 rows differed, none by more than
  one pixel.
- **Triangles that share a side** still leave no gap and don't overlap. The exception is a triangle
  that isn't wholly on the picture, or that has an edge flatter than 60 pixels a row. The processor
  draws it, and next to one drawn by the chip it may leave out or double a pixel along the common side.

The chip draws triangles about 1.5 times as fast as the processor, and very small ones no faster. The
tests check fills of every width and position, lines in all eight directions and 15 triangles against
the exact rule, with the helpers and without.

#### A long call delays the mouse

While a call uses FX, the interrupts are off. The mouse driver writes to the video memory from an
interrupt, and that write would otherwise go through the helper. So a `Clear` delays the mouse pointer
by its 127,000 cycles, almost a frame.

#### How the helpers work

- **Fills** (`Bitmap.Clear`, `Tiles.Fill`, and `Bitmap.Fill` from 16 pixels wide or 32 tall): the chip
  has a cache of four bytes, and one write stores all four. At the ends of a row, a mask says which of
  them to leave alone, one bit for each half byte. So a row of any width and position is made of whole
  groups of four.
- **Lines:** the chip steps one address along the longer direction of the line. It adds up the slope,
  and when the sum carries, it steps along the shorter direction too.
- **Triangles:** the chip follows the two edges and says where each row starts and how long it is. The
  row is then written four pixels at a time. The chip holds a slope to 1/256 of a pixel a row, so each
  edge starts again from the exact position every 16 rows.
- **Finding the chip's version:** its version registers are at DCSEL 63, and the first byte is "V".

See also: [Draw a bitmap](draw-on-the-x16.html#draw-a-bitmap-on-the-x16). The
samples are [`VeraFxDemo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/VeraFxDemo.cs)
and [`ColumnsDemo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/ColumnsDemo.cs).

## Use math on the X16

`Math.Sin`, `Math.Pow` and the others work on the Commander X16, but its processor knows only whole
numbers of 8 bits. Everything else is done in software, and one `Math.Sin` takes a twentieth of a
second. This part helps you choose between three ways to calculate:

| | `Math` (`double`) | `MathF` (`float`) | `CX16.Sin`, `CX16.Cos` |
|---|---|---|---|
| Use it for | exact results, a few times | most calculations | turning things in a game |
| Accuracy | a unit in the last place or two (`tan` three) | a few units in the last place of a float | 1.5e-5 |
| Cycles for one call | 380,000 to 870,000 | 9,000 to 53,000 | about a hundred |
| Code | about 28 KB, plus 18 KB for `double` arithmetic | no `double` code needed | a table of 65 numbers |

The processor has 133,000 cycles in each frame of the screen, a sixtieth of a second. "A unit in the
last place" is the smallest step between two neighbouring values, so an error of one or two changes
only the last digit.

### In a game: CX16.Sin and CX16.Cos

These take a whole number as the angle, where 256 is a full turn. So 64 is a right angle. The result
is a whole number too, from -32767 to 32767, where 32767 stands for 1:

```csharp no-sample
// A point on a circle of radius 100 around the middle of the screen.
int x = 320 + (CX16.Cos(angle) * 100 >> 15);
int y = 240 + (CX16.Sin(angle) * 100 >> 15);
CX16.MoveSprite(0, x, y);
```

Shifting right by 15 divides by 32,768, which takes the scale out again. The angle may be any whole
number. After 255 it starts again at 0.

### Fast enough for most things: MathF

`MathF.Sin`, `Cos`, `Exp`, `Log`, `Pow` and `Tanh` calculate in `float` from start to end. They are 10
to 16 times faster than `Math`:

| Function | Cycles |
|---|---|
| `Sin` | 24,000 |
| `Exp` | 24,000 |
| `Log` | 27,000 |
| `Tanh` | 31,000 |
| `Pow` | 53,000, or 9,000 for a whole exponent |

A program that uses only `float` also saves the 18 KB of code for `double`. So take care with
constants: `0.5` is a `double` in C#, and `0.5f` is a `float`.

The results are good to a few units in the last place of a `float`: about 1e-7 of the value, 1e-7 in
all for `Sin` and `Cos`, and 3e-7 for `Tanh`. Two cases are worse:

- `Pow` with an exponent that isn't a whole number up to 64 loses about `|y * log(x)|` units.
- `Sin` and `Cos` of more than 8192 radians lose one digit each time the number is ten times larger.

### Exact but slow: Math

One call takes 50 to 110 milliseconds:

| Operation | Cycles |
|---|---|
| a multiplication of two `double`s | 37,000 |
| `Math.Sqrt` | 80,000 |
| `Math.Exp` | 380,000 |
| `Math.Sin` | 400,000 |
| `Math.Log` | 450,000 |
| `Math.Atan2` | 620,000 |
| `Math.Pow` | 870,000 |

The results are good to a unit in the last place or two, and three for `Tan`. They were checked against
a PC's math library and in the emulator. Two cases are worse:

- `Pow` with a whole exponent is exact where the result is. With any other exponent it is good to about
  `|y * log(x)|` units, which is a relative error of 1e-14 for results up to e^100. A better version
  would take 12 KB.
- `Sin`, `Cos` and `Tan` of more than 1.6 million radians lose one digit each time the number is ten
  times larger.

A program that uses one of these functions gets all of them, about 28 KB of code. The build moves the
large ones into [banks](use-banked-ram-on-the-x16.html#fit-a-large-program-on-the-x16), so the program still fits. A program that uses none
of them has none of this code.

### Many multiplications

`a * b` with two `int`s takes 2,200 cycles. For 16-bit numbers, `CX16.Multiply` takes 400, because the
video chip does the work, and `CX16.Dot` adds up many products at once. See [Multiply with the video
chip](#the-multiplier).

### Where the functions come from

The 6502 compiler's C library has no `sin`, `cos`, `tan`, `exp`, `log`, `log2`, `log10`, `pow` or
`atan2`. The library takes them from FreeBSD's math library (msun, which is based on fdlibm). `MathF`
uses a polynomial for the sine and the cosine, and FreeBSD's `expf` and `logf` for the others. A table
would not be better there: to reach 1e-7 it would need 2,048 entries, 8 KB, and it would hardly be
faster.

See also: [Build for the Commander X16](build-for-cx16.html).
