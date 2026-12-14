// Example and test: pictures made of columns, as a raycaster draws them, in flat colors (CX16.Bitmap.Columns),
// textured (CX16.Affine.Columns) and in text (CX16.TextColumns); a second picture to draw while the first is shown
// (CX16.Bitmap.Show, CX16.ShowText); the character sets (CX16.SetCharset), and text across the end of a row (CX16.Print). Each is checked by what it leaves in
// the video memory and the video chip's registers. Exit code = number of failed checks.
// Build: ./build.sh --cx16 ColumnsDemo    Run: ./run.sh --cx16 --window ColumnsDemo

using System;

namespace ColumnsDemoSample;

public static class Program
{
    static int s_failures;
    static int s_checks;
    static string? s_firstFailure;

    static void Check(string name, bool ok)
    {
        s_checks++;
        if (!ok)
        {
            s_failures++;
            s_firstFailure ??= name;
        }
    }

    // The video chip's registers that say where layer 0's picture and layer 1's text map start.
    const int Layer0TileBase = 0x9F2F, Layer1MapBase = 0x9F35, BorderColor = 0x9F2C;

    // Where the two text pages are in the video memory, and the character set.
    const int Page0 = 0x1B000, Page1 = 0x00000, Characters = 0x1F000;

    static int Pixel(int x, int y) => CX16.VPeek(y * 320 + x);

    // Whether column x is `above` down to row first, `middle` down to row second and `below` down to row end,
    // with what was there before (9) from there on.
    static bool ColumnIs(int x, int first, int second, int end, int above, int middle, int below)
    {
        for (int y = 0; y < end + 2 && y < 240; y++)
        {
            int color = y < first ? above : y < second ? middle : y < end ? below : 9;
            if (Pixel(x, y) != color)
                return false;
        }
        return true;
    }

    static readonly byte[] s_first = new byte[] { 3, 0, 20, 7 };
    static readonly byte[] s_second = new byte[] { 8, 30, 10, 7 };
    static readonly byte[] s_middle = new byte[] { 1, 2, 3, 4 };

    static void FlatColumns()
    {
        CX16.Bitmap.Clear(9);
        CX16.Bitmap.Columns(10, 16, s_first, s_second, s_middle, 5, 6);
        Check("a column", ColumnIs(10, 3, 8, 16, 5, 1, 6));
        Check("a wall past the height", ColumnIs(11, 0, 16, 16, 5, 2, 6));
        Check("a wall that ends above its start", ColumnIs(12, 16, 16, 16, 5, 3, 6));
        Check("a wall of no height", ColumnIs(13, 7, 7, 16, 5, 4, 6));
        Check("no more columns than there are", Pixel(9, 0) == 9 && Pixel(14, 0) == 9);

        CX16.Bitmap.Clear(9);
        CX16.Bitmap.Columns(-1, 16, s_first, s_second, s_middle, 5, 6);
        Check("cut at the left", ColumnIs(0, 0, 16, 16, 5, 2, 6) && Pixel(319, 0) == 9);
        CX16.Bitmap.Clear(9);
        CX16.Bitmap.Columns(319, 16, s_first, s_second, s_middle, 5, 6);
        Check("cut at the right", ColumnIs(319, 3, 8, 16, 5, 1, 6) && Pixel(0, 1) == 9 && Pixel(0, 2) == 9);
        CX16.Bitmap.Clear(9);
        CX16.Bitmap.Columns(20, 16, s_first, new byte[] { 8 }, s_middle, 5, 6);
        Check("as many as the shortest span", ColumnIs(20, 3, 8, 16, 5, 1, 6) && Pixel(21, 0) == 9);

        // Columns as tall as the picture go past 64 KB of its memory: the next one starts below it again.
        CX16.Bitmap.Clear(9);
        CX16.Bitmap.Columns(10, 240, s_first, s_second, s_middle, 5, 6);
        Check("columns of the picture's height", ColumnIs(10, 3, 8, 240, 5, 1, 6) && ColumnIs(11, 0, 30, 240, 5, 2, 6)
            && ColumnIs(12, 20, 20, 240, 5, 3, 6) && ColumnIs(13, 7, 7, 240, 5, 4, 6) && Pixel(14, 0) == 9);
    }

    // Sizes that would wrap around when added to a position: a width of int.MaxValue goes to the edge.
    static void BitmapEdges()
    {
        CX16.Bitmap.Clear(9);
        CX16.Bitmap.Fill(10, 0, int.MaxValue, 5, 5);
        CX16.Bitmap.Fill(0, 100, 20, int.MaxValue, 6);
        Check("a fill as wide as int goes to the edge", Pixel(10, 0) == 5 && Pixel(319, 4) == 5 && Pixel(9, 0) == 9
            && Pixel(319, 5) == 9 && Pixel(0, 100) == 6 && Pixel(19, 239) == 6 && Pixel(20, 100) == 9);
        CX16.Bitmap.Clear(9);
        CX16.Bitmap.Rectangle(10, 10, int.MaxValue, 3, 5);
        Check("a rectangle that ends past the picture", Pixel(10, 10) == 5 && Pixel(319, 10) == 5 && Pixel(10, 11) == 5
            && Pixel(319, 11) == 9 && Pixel(319, 12) == 5 && Pixel(9, 10) == 9);
    }

    // The source of the textured columns: a map of 2 by 2 tiles, all of them tile 0, whose pixels each say
    // where in the tile they are.
    static void MakeSource()
    {
        byte[] tile = new byte[64];
        for (int row = 0; row < 8; row++)
            for (int column = 0; column < 8; column++)
                tile[row * 8 + column] = (byte)(100 + row * 8 + column);
        CX16.Affine.SetTile(0, tile);
        for (int row = 0; row < 2; row++)
            for (int column = 0; column < 2; column++)
                CX16.Affine.SetMap(column, row, 0);
    }

    static int Texel(int across, int down) => 100 + (down & 7) * 8 + (across & 7);

    static readonly byte[] s_from = new byte[] { 2, 0, 5 };
    static readonly byte[] s_to = new byte[] { 12, 14, 5 };
    static readonly ushort[] s_across = new ushort[] { 1, 14, 3 };
    static readonly ushort[] s_start = new ushort[] { 0, 3 * 256 + 128, 0 };
    static readonly ushort[] s_step = new ushort[] { 256, 128, 256 };

    // Whether column x, from row y on, is the textured column i of the arrays above.
    static bool TexturedIs(int x, int y, int i)
    {
        for (int row = 0; row < 18; row++)
        {
            int color = row < s_from[i] ? 5
                : row < s_to[i] ? Texel(s_across[i], (s_start[i] + (row - s_from[i]) * s_step[i]) >> 8)
                : row < 16 ? 6 : 9;
            if (Pixel(x, y + row) != color)
                return false;
        }
        return true;
    }

    static void TexturedColumns(string with)
    {
        CX16.Bitmap.Clear(9);
        CX16.Affine.Columns(30, 4, 16, s_from, s_to, s_across, s_start, s_step, 5, 6);
        Check(with, TexturedIs(30, 4, 0) && TexturedIs(31, 4, 1) && TexturedIs(32, 4, 2)
            && Pixel(29, 4) == 9 && Pixel(33, 4) == 9 && Pixel(30, 3) == 9);
        CX16.Bitmap.Clear(9);
        CX16.Affine.Columns(-1, 0, 16, s_from, s_to, s_across, s_start, s_step, 5, 6);
        Check(with, TexturedIs(0, 0, 1) && TexturedIs(1, 0, 2) && Pixel(2, 0) == 9);
    }

    // Where layer 0's picture starts, as the register says it: in steps of 2 KB, from bit 2 on.
    static int ShownFrom() => (CX16.Peek(Layer0TileBase) >> 2) * 2048;

    static void SecondPicture()
    {
        Check("the picture from row 32", CX16.Bitmap.Show(32) && ShownFrom() == 32 * 320);
        Check("and from row 224", CX16.Bitmap.Show(224) && ShownFrom() == 224 * 320);
        Check("not from rows that aren't", !CX16.Bitmap.Show(31) && !CX16.Bitmap.Show(256) && !CX16.Bitmap.Show(-32)
            && ShownFrom() == 224 * 320);
        Check("and back", CX16.Bitmap.Show(0) && ShownFrom() == 0);
    }

    static bool Cell(int page, int column, int row, int code, int color)
    {
        int at = page + row * 256 + column * 2;
        return CX16.VPeek(at) == code && CX16.VPeek(at + 1) == color;
    }

    static bool Cells(int page, int column, int from, int to, int code, int color)
    {
        for (int row = from; row < to; row++)
            if (!Cell(page, column, row, code, color))
                return false;
        return true;
    }

    // Two columns of 10 rows. The first takes the first two runs and 3 rows of the third, which is longer
    // than what is left; the second begins with the fourth.
    static readonly byte[] s_runs = new byte[] { 4, 0x20, 0x60, 3, 0x62, 0x68, 9, 0x66, 0x01, 10, 0xA0, 0x25 };

    static void TextPage(int page, int address, string name)
    {
        for (int row = 0; row <= 10; row++)
            for (int column = 4; column <= 7; column++)
            {
                CX16.VPoke(address + row * 256 + column * 2, 0x2A);
                CX16.VPoke(address + row * 256 + column * 2 + 1, 0x16);
            }
        CX16.TextColumns(page, 5, 10, s_runs);
        Check(name, Cells(address, 5, 0, 4, 0x20, 0x60) && Cells(address, 5, 4, 7, 0x62, 0x68)
            && Cells(address, 5, 7, 10, 0x66, 0x01) && Cells(address, 6, 0, 10, 0xA0, 0x25));
        Check(name, Cells(address, 4, 0, 11, 0x2A, 0x16) && Cells(address, 7, 0, 11, 0x2A, 0x16)
            && Cell(address, 5, 10, 0x2A, 0x16) && Cell(address, 6, 10, 0x2A, 0x16));
    }

    // Marks cells of the first text page, to see whether anything writes there.
    static void Fill(int column, int row, int count)
    {
        for (int i = 0; i < count; i++)
        {
            CX16.VPoke(Page0 + row * 256 + (column + i) * 2, 0x2A);
            CX16.VPoke(Page0 + row * 256 + (column + i) * 2 + 1, 0x16);
        }
    }

    // Text that reaches the end of a row goes on in the first cell of the next, and not in the cells past
    // the 80 of a row; text that wouldn't fit on the screen isn't written at all.
    static void PrintAcrossRows()
    {
        for (int row = 0; row < 4; row++)
            Fill(80, row, 3);
        Fill(79, 59, 1);
        Fill(0, 1, 3);
        int next = CX16.Print(79, 0, "ab", CX16.Yellow);
        Check("text past the end of a row", Cell(Page0, 79, 0, 'a', CX16.Yellow) && Cell(Page0, 0, 1, 'b', CX16.Yellow)
            && next == 81);
        Check("and nothing in the cells past it", Cell(Page0, 80, 0, 0x2A, 0x16) && Cell(Page0, 81, 0, 0x2A, 0x16)
            && Cell(Page0, 80, 1, 0x2A, 0x16));

        Fill(0, 2, 5);
        CX16.Print(78, 1, 12345, CX16.Yellow);
        Check("a number past the end of a row", Cell(Page0, 78, 1, '1', CX16.Yellow) && Cell(Page0, 79, 1, '2', CX16.Yellow)
            && Cell(Page0, 0, 2, '3', CX16.Yellow) && Cell(Page0, 1, 2, '4', CX16.Yellow)
            && Cell(Page0, 2, 2, '5', CX16.Yellow) && Cell(Page0, 3, 2, 0x2A, 0x16) && Cell(Page0, 80, 1, 0x2A, 0x16));

        CX16.Print(79, 59, "xy", CX16.Yellow);
        CX16.Print(80, 3, 'z', CX16.Yellow);
        CX16.Print(0, 60, "z", CX16.Yellow);
        Check("text that doesn't fit", Cell(Page0, 79, 59, 0x2A, 0x16) && Cell(Page0, 80, 3, 0x2A, 0x16));
        CX16.Print(79, 59, "x", CX16.Yellow);
        Check("the last cell", Cell(Page0, 79, 59, 'x', CX16.Yellow));
    }

    // What the library refuses before the video chip could be told something that wraps around.
    static void Refusals()
    {
        Fill(3, 3, 1);
        Check("no screen mode", !CX16.SetMode(256) && !CX16.SetMode(-1) && !CX16.SetMode(1 << 20)
            && Cell(Page0, 3, 3, 0x2A, 0x16) && CX16.Columns == 80);

        byte[] shape = new byte[128];
        Check("a sprite shape's address that wraps around", !CX16.Sprite(0, 0x7FFFFFE0, shape, 16, 16)
            && !CX16.Sprite(0, 0x1F960, shape, 16, 16) && !CX16.Sprite(0, 64, shape));
        Check("a map's address that wraps around", !CX16.Affine.Source(128, 0x15000, 0x7FFFF800)
            && !CX16.Affine.Source(128, 0x15000, -2048) && CX16.Affine.Source(2));

        bool everyMode = true;                  // the KERNAL's maps are 128 characters wide in all of them
        for (int mode = CX16.Text80x60; mode <= CX16.Text20x15; mode++)
        {
            CX16.SetMode(mode);
            everyMode &= CX16.ShowText(1) && CX16.Peek(Layer1MapBase) == 0 && CX16.ShowText(0);
        }
        CX16.SetMode(CX16.Text80x60);
        Check("text pages in every text mode", everyMode);
    }

    static void TextColumnsAndPages()
    {
        TextPage(1, Page1, "columns on the second page");
        TextPage(0, Page0, "columns on the screen");
        CX16.TextColumns(2, 4, 10, s_runs);
        CX16.TextColumns(0, 128, 10, s_runs);
        CX16.TextColumns(0, 4, 0, s_runs);
        CX16.TextColumns(0, 4, 10, new byte[] { 4, 0x20 });
        Check("no page, column, rows or run", Cells(Page0, 4, 0, 11, 0x2A, 0x16));

        int screen = CX16.Peek(Layer1MapBase);
        Check("the screen is the first page", screen * 512 == Page0);
        Check("the second page", CX16.ShowText(1) && CX16.Peek(Layer1MapBase) == 0);
        Check("no other page", !CX16.ShowText(2) && !CX16.ShowText(-1) && CX16.Peek(Layer1MapBase) == 0);
        Check("the screen again", CX16.ShowText(0) && CX16.Peek(Layer1MapBase) == screen);
    }

    // A character's 8 rows of pixels, as one number.
    static int Shape(int code)
    {
        int sum = 0;
        for (int row = 0; row < 8; row++)
            sum = sum * 31 + CX16.VPeek(Characters + code * 8 + row);
        return sum;
    }

    // Screen code 0x62 of PETSCII's graphics: the lower half block.
    static bool LowerHalfBlock()
    {
        for (int row = 0; row < 8; row++)
            if (CX16.VPeek(Characters + 0x62 * 8 + row) != (row < 4 ? 0 : 0xFF))
                return false;
        return true;
    }

    static void Charsets()
    {
        int iso = Shape(0x01) + Shape(0x41);
        Check("PETSCII with graphics", CX16.SetCharset(CX16.CharsetGraphics) && LowerHalfBlock());
        int capital = Shape(0x01);
        Check("PETSCII with small letters", CX16.SetCharset(CX16.CharsetLowercase) && Shape(0x01) != capital);
        Check("no other set", !CX16.SetCharset(0) && !CX16.SetCharset(4));
        Check("ISO again", CX16.SetCharset(CX16.CharsetIso) && Shape(0x01) + Shape(0x41) == iso);
    }

    static void PeekPokeAndTicks()
    {
        int border = CX16.Peek(BorderColor);
        CX16.Poke(BorderColor, CX16.Green);
        Check("Poke and Peek", CX16.Peek(BorderColor) == CX16.Green);
        CX16.Poke(BorderColor, border);

        // Sleeping, not WaitFrame: the headless emulator draws no frames, and counts only what is slept.
        uint before = CX16.Ticks;
        Fiber.Sleep(100);
        uint passed = CX16.Ticks - before;
        Check("Ticks goes on in sixtieths", passed >= 5 && passed <= 9);
    }

    public static int Main()
    {
        CX16.Bitmap.Enable();
        bool chip = CX16.HasVeraFx;
        FlatColumns();
        BitmapEdges();

        CX16.Affine.Source(2);
        MakeSource();
        TexturedColumns("textured columns");
        CX16.UseVeraFx = false;
        TexturedColumns("textured columns without the helper");
        CX16.UseVeraFx = chip;

        SecondPicture();
        Check("no text pages with the bitmap on", !CX16.ShowText(1) && !CX16.ShowText(0));

        CX16.SetMode(CX16.Text80x60);
        Check("no second picture in a text mode", !CX16.Bitmap.Show(32));
        PrintAcrossRows();
        Refusals();
        TextColumnsAndPages();
        Charsets();
        PeekPokeAndTicks();

        CX16.SetMode(CX16.Text80x60);
        CX16.Clear(CX16.Blue);
        if (s_failures == 0)
            Out.Line("All " + s_checks.ToString() + " checks passed.");
        else
            Out.Line(s_failures.ToString() + " of " + s_checks.ToString() + " checks FAILED, the first: " + s_firstFailure);
        return s_failures;
    }
}
