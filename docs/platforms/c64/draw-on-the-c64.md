---
title: Draw and read keys on the C64
index: 2
---

# Draw and read keys on the C64

This page shows how a program puts text and moving pictures on the Commodore 64's screen, and how it
reads the keyboard and a joystick. At the end you will have seen every part of this demo, in which
the ball bounces around the text until you press a key:

<img src="../../img/c64-demo.png" width="576" alt="A Commodore 64 screen with colored text on black, a white ball in front of it, and bands of color in the yellow border.">

Everything here is in the library's `C64` class, and it works only in a program built for the C64.
[Build for the Commodore 64](build-for-c64.html) shows how to build and run one.

## Write text at a position

`Console.WriteLine` works on the C64, but it always writes at the bottom of the text so far, and the
screen scrolls. A game or a demo wants to say where the text goes. `C64.Print` takes a column, a row,
the text and a color:

```csharp no-sample
C64.Clear(C64.Black);
C64.Border(C64.Black);

int column = C64.Print(4, 7, "Rect", C64.Yellow);
column = C64.Print(column, 7, " area = ", C64.Yellow);
C64.Print(column, 7, 42, C64.White);
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="calls the C64 hardware"
C64.Clear C64.Black
C64.Border C64.Black

let afterName = C64.Print(4, 7, "Rect", C64.Yellow)
let afterLabel = C64.Print(afterName, 7, " area = ", C64.Yellow)
C64.Print(afterLabel, 7, 42, C64.White) |> ignore
```

```text
Rect area = 42
```

- The screen has 40 columns, 0 to 39, and 25 rows, 0 to 24.
- `Print` returns the column after what it wrote, so the next call can go on from there. That way you
  can put several colors in one line, and you don't have to join strings, which would allocate.
- It accepts a text, a single character or a whole number.
- Text that reaches the end of a row goes on in the next one. Text that would go past the last row
  isn't written at all.
- `C64.Clear` empties the screen and sets the background color. `C64.Border` colors the frame around
  the 40 by 25 characters. The C64 has 16 colors, named from `C64.Black` to `C64.LightGray`.

`Print` takes about 170 processor cycles for each character. The processor gets about 20,000 cycles
in the time the screen is drawn once, so a full line of 40 characters takes a third of that time.

## A whole screen in ordinary C#

This is the method that draws the text in the picture above. The objects, the interface, the list in
an [arena](../../reference/glossary.html#arena) and the lambda are there to show that this is ordinary
C#, on a processor from 1975. `Apply` calls the function it is given, and `Opaque` returns its
argument in a way that keeps the compiler from doing the multiplication in advance.

<!-- sample: samples/C64Demo.cs text -->
```csharp
static void Draw()
{
    C64.Clear(C64.Black);
    C64.Border(C64.Black);

    string title = "C# on the Commodore 64";
    for (int i = 0; i < title.Length; i++)
        C64.Print(9 + i, 2, title[i], C64.Red + i % 6);
    C64.Print(4, 4, "zero-mode .NET, no runtime, 6502", C64.LightGray);

    // Interface calls on objects from the heap.
    IShape[] shapes = { new Rect { W = 6, H = 7 }, new Circle { Radius = 10 } };
    for (int i = 0; i < shapes.Length; i++)
    {
        int column = C64.Print(4, 7 + i, shapes[i].Name, C64.Yellow);
        column = C64.Print(column, 7 + i, " area = ", C64.Yellow);
        C64.Print(column, 7 + i, shapes[i].Area());
    }

    // A generic list in an arena, filled with Fibonacci numbers.
    Arena arena = Arena.Create(1024);
    ArenaList<int> fib = ArenaList<int>.Create(arena, 16);
    int a = 0, b = 1;
    for (int i = 0; i < 16; i++)
    {
        fib.Add(a);
        int next = a + b;
        a = b;
        b = next;
    }
    int x = C64.Print(4, 11, "Fib: ", C64.LightGreen);
    for (int i = 0; i < fib.Count && x < 36; i++)
        x = C64.Print(x, 11, fib.Get(i)) + 1;

    // A lambda that captures a local.
    int offset = 1900;
    Func<int, int> year = n => n + offset;
    x = C64.Print(4, 13, "Lambda: 82 + 1900 = ", C64.LightBlue);
    C64.Print(x, 13, Apply(year, 82));

    x = C64.Print(4, 15, "32-bit int: 123456 * 789 = ", C64.LightRed);
    C64.Print(4, 16, 123456 * Opaque(789));

    C64.Print(4, 22, "Press a key to stop", C64.Gray);
}
```

## Show a sprite

If you drew a moving ball with characters, you would have to put back the text behind it every time
it moved. The C64's video chip has something better: a **sprite** is a small picture that the chip
shows in front of the screen, at any position. The text behind it isn't changed, so you only have to
say where the sprite is.

There are 8 sprites, numbered 0 to 7. A sprite is 24 pixels wide and 21 high, and each pixel is one
bit: 1 is colored and 0 is see-through. Eight pixels fit in a byte, so a row takes 3 bytes and the
whole shape takes 63:

<!-- sample: samples/C64Demo.cs sprite -->
```csharp
// A ball, 24 pixels wide and 21 high: three bytes a row.
static ReadOnlySpan<byte> Ball => new byte[]
{
    0x00, 0x7E, 0x00,  0x03, 0xFF, 0xC0,  0x07, 0xFF, 0xE0,
    0x1F, 0xFF, 0xF8,  0x1F, 0xFF, 0xF8,  0x3F, 0xFF, 0xFC,
    0x7F, 0xFF, 0xFE,  0x7F, 0xFF, 0xFE,  0xFF, 0xFF, 0xFF,
    0xFF, 0xFF, 0xFF,  0xFF, 0xFF, 0xFF,  0xFF, 0xFF, 0xFF,
    0xFF, 0xFF, 0xFF,  0x7F, 0xFF, 0xFE,  0x7F, 0xFF, 0xFE,
    0x3F, 0xFF, 0xFC,  0x1F, 0xFF, 0xF8,  0x1F, 0xFF, 0xF8,
    0x07, 0xFF, 0xE0,  0x03, 0xFF, 0xC0,  0x00, 0x7E, 0x00,
};
```

In the first row, `0x7E` is `01111110` in binary: the six pixels at the top of the ball.

Give the shape to sprite 0, and then move it once per frame until a key is pressed:

<!-- sample: samples/C64Demo.cs main -->
```csharp
Draw();
C64.Sprite(0, 0, Ball, C64.White);

int x = 100, y = 120, dx = 2, dy = 1, frames = 0;
uint started = C64.Ticks;
// The first second runs whatever is typed (a key pressed while the
// program was loading waits in the keyboard's buffer).
while (frames < 50 || C64.ReadKey() == 0)
    Frame(frames++, ref x, ref y, ref dx, ref dy);
```

The four arguments of `C64.Sprite` are the sprite's number, a **slot**, the shape and the color. The
library copies the shape into the slot, a place in memory where the video chip can read it. There are
three slots, 0 to 2, and several sprites can share one, as two equal paddles in a game would.

`C64.MoveSprite(sprite, x, y)` puts a sprite somewhere, and `C64.HideSprite(sprite)` takes it away.
The positions are in pixels, but they don't start at the corner of the screen: at `x` 24 and `y` 50,
the sprite's top left corner is exactly at the top left corner of the text. Smaller numbers move the
sprite under the border, so it can slide in from outside. `x` goes up to 343 and `y` to 249.

## Move things without flicker

The video chip draws the picture as a television shows it: one line of pixels after another, from top
to bottom, 50 times a second (60 on an American machine). One such picture is a **frame**. If you
move a sprite while the chip is in the middle of drawing it, the top half appears at the old place
and the bottom half at the new one.

`C64.WaitFrame` waits until the chip has reached the border below the text. Nothing you change then
is on its way to the screen, so this is the moment to move things. It also gives your program a steady
speed, since the loop now runs once for each frame:

<!-- sample: samples/C64Demo.cs loop -->
```csharp
// One frame: color bars down the border, then move the ball while the
// video chip is below the screen. Returns the ball's new position.
static void Frame(int frame, ref int x, ref int y, ref int dx, ref int dy)
{
    for (int line = 56; line < 248; line += 8)
    {
        C64.WaitLine(line);
        C64.Border(((line >> 3) + frame) & 15);
    }
    C64.WaitFrame();
    C64.Border(C64.Black);

    x += dx;
    y += dy;
    if (x <= 24 || x >= 320)
        dx = -dx;
    if (y <= 50 || y >= 229)
        dy = -dy;
    C64.MoveSprite(0, x, y);
}
```

The first half of this method uses the same idea for an effect. `C64.WaitLine(line)` waits until the
chip starts to draw a given line, 0 to 255; the text is on lines 51 to 250. If you change the border
color at that moment, everything below that line gets the new color, and everything above keeps the old
one. Doing it every 8 lines makes the bars you see at the sides of the picture. They are often called
raster bars, because the line that is being drawn is the raster line.

## Read keys and the joystick

There are three ways to ask what the player is doing:

| Call | What it gives you |
|---|---|
| `C64.ReadKey()` | The next key that was pressed, or 0 if there is none. It doesn't wait. Use it for commands, such as Q to quit |
| `C64.KeyHeld('w')` | Whether a key is held down now. Use it to move something for as long as the key is down. Several keys at once work, so a player can move and fire |
| `C64.Joystick` | What the joystick in port 2 is doing: `C64.Up`, `Down`, `Left`, `Right` and `Fire`, added up |

Because the joystick's directions are added up, test each one with `&` (`&&&` in F#). This is how the
game [Paddles](write-a-c64-game.html) lets you use W and S or a joystick:

<!-- sample: samples/Paddles.cs joystick -->
```csharp
// W and S, or the joystick in port 2: -1 for up, 1 for down, 0 for neither.
static class Joystick
{
    public static int Direction()
    {
        int stick = C64.Joystick;
        if (C64.KeyHeld('w') || (stick & C64.Up) != 0)
            return -1;
        if (C64.KeyHeld('s') || (stick & C64.Down) != 0)
            return 1;
        return 0;
    }
}
```

<div class="fs-alt"></div>

<!-- sample: samples/Paddles.fs joystick -->
```fsharp no-check reason="a C64 sample: the repository's tests build and run it"
// W and S, or the joystick in port 2: -1 for up, 1 for down, 0 for neither.
module Joystick =
    let direction () =
        let stick = C64.Joystick
        if C64.KeyHeld 'w' || (stick &&& C64.Up) <> 0 then -1
        elif C64.KeyHeld 's' || (stick &&& C64.Down) <> 0 then 1
        else 0
```

Keys that have no ASCII character come from `ReadKey` as the C64's own codes. For example, cursor
down is 17 and F1 is 133.

## Play a sound, or use any other part of the machine

The library has no calls for the C64's sound chip, the SID. You control it, like every chip in the
C64, by writing numbers to fixed addresses in memory. Such an address is called a **register**.
`C64.Poke` writes a byte to an address and `C64.Peek` reads one:

```csharp no-sample
C64.Poke(0xD418, 15);       // full volume
C64.Poke(0xD405, 8);        // voice 1: the note fades out by itself
C64.Poke(0xD406, 0);
C64.Poke(0xD400, 12000 & 0xFF);     // the pitch, low byte
C64.Poke(0xD401, 12000 >> 8);       // and high byte
C64.Poke(0xD404, 0x10);     // a triangle wave, note off
C64.Poke(0xD404, 0x11);     // note on
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="calls the C64 hardware"
C64.Poke(0xD418, 15) // full volume
C64.Poke(0xD405, 8) // voice 1: the note fades out by itself
C64.Poke(0xD406, 0)
C64.Poke(0xD400, 12000 &&& 0xFF) // the pitch, low byte
C64.Poke(0xD401, 12000 >>> 8) // and high byte
C64.Poke(0xD404, 0x10) // a triangle wave, note off
C64.Poke(0xD404, 0x11) // note on
```

[`samples/Paddles.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/Paddles.cs) plays
its sound effects and a tune this way, with a small class around these addresses.

- A `Peek` or a `Poke` costs what one load or store costs the processor: `C64.Poke(0xD020, 0)` becomes
  the single instruction `STA $D020`.
- Nothing checks the address. A `Poke` to a wrong one can overwrite your own program.
- The byte at address `$01`, the processor port, decides which ROMs the processor sees. Code of yours
  that changes it should put back the value it found there.

## Leave the screen as BASIC expects it

When your program ends, the C64 goes back to BASIC, and your sprites and colors are still there. Hide
the sprites and put the usual colors back at the end:

<!-- sample: samples/C64Demo.cs leave -->
```csharp
// Leave the machine as BASIC expects it.
C64.HideSprite(0);
C64.Border(C64.LightBlue);
C64.Clear(C64.Blue);
```

The complete demo is
[`samples/C64Demo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/C64Demo.cs).

See also: [Write a C64 game](write-a-c64-game.html), [Make a C64 program
faster](use-more-c64-memory.html#make-a-c64-program-faster) and the [`C64` reference](../../reference/library/c64.html).
