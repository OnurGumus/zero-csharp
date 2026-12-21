---
title: Scroll a background of tiles on the X16
index: 9
---

# Scroll a background of tiles on the X16

Many games show a world bigger than the screen, and the screen moves over it. Drawing every pixel of
such a world again in each frame would be far too slow. The usual answer is **tiles**: a few small
pictures, such as a brick, some grass and a piece of sky, and a **map** that says which picture goes in
each place. The video chip puts the picture together from them, and to scroll you only give it one new
position.

`CX16.Tiles` does this on the Commander X16. The tiles appear behind the text and the sprites, so text
can show the score, and sprites can be the player and the enemies.

## An example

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

```fsharp no-check reason="calls the X16 hardware, no-sample holds it"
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

## Sizes, colors and mirrored tiles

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

## Where the tiles are kept

The map and the pictures are in the video chip's memory. Normally the map starts at `$00000`, and the
pictures follow at the next multiple of 2048. That is the 75 KB below the sprites, and the
[bitmap](draw-bitmaps-on-the-x16.html) uses the same place. The two also use the same layer of the
video chip. So a program shows tiles or a bitmap, not both.

`Enable` takes other addresses as `mapAddress`, a multiple of 512, and `tileAddress`, a multiple of
2048. They can be anywhere below `$1F9C0`. Keep them away from the sprites' pictures, the text screen
and the character set, because nothing checks that ([the map of the video
memory](draw-bitmaps-on-the-x16.html#where-things-are-in-the-video-memory)). `MapAddress` and
`TileAddress` tell you where they are.

- A change of the [screen mode](draw-on-the-x16.html#bigger-characters-screen-modes) switches the tiles
  off. Call `Enable` again after it.
- `Hide` and `Show` switch the layer off and on and keep the map and the pictures.
- `Clear` puts tile 0 in every place.
- `ScrollX` and `ScrollY` tell you the position now.

## How fast it is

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

See also: [Show text, sprites and a mouse pointer](draw-on-the-x16.html) and [Draw a
bitmap](draw-bitmaps-on-the-x16.html).
