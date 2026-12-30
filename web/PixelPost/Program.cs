// A postcard, ten inks and one undo. No JS calls or WASM types in this file.
using System.Diagnostics.Contracts;
using Zero.Web;

static class Program
{
    public const int Width = 64, Height = 36;
    const int Cells = Width * Height;
    public const int DocumentBytes = Cells + 1; // version followed by palette indices
    const int CursorX = Cells, CursorY = Cells + 1, Stroke = Cells + 2;
    const int CanUndo = Cells + 3, ShowCursor = Cells + 4, Ready = Cells + 5;
    public const int StateBytes = Cells + 6; // previous image and transient controls

    static int Ink(int index) => index switch
    {
        0 => 0x182347, 1 => 0x364982, 2 => 0x816da9, 3 => 0xee8192,
        4 => 0xffaf79, 5 => 0xffdf8a, 6 => 0xfff4d5, 7 => 0x88d6cf,
        8 => 0x348da1, _ => 0x195469
    };

    static int Abs(int n) => n < 0 ? -n : n;

    // Mountains, then the lake. Pine silhouettes frame both shores.
    static byte Landscape(int x, int y)
    {
        int dx = Abs(x - 39), dy = y - 13;
        int color = y < 4 ? 2 : y < 9 ? 3 : y < 15 ? 4 : 5;
        if ((y == 5 && x > 9 && x < 20) || (y == 6 && x > 5 && x < 23)
            || (y == 10 && x > 45 && x < 56)) color = 5;
        if (dx * dx + dy * dy <= 38) color = 6;

        int peak = Abs(x - 16);
        if (y >= 7 + peak * 2 / 3)
            color = y < 10 + (x * 7 % 3) ? 6 : x < 16 ? 2 : 1;
        if (y >= 10 + Abs(x - 56) / 2) color = 2;
        if (y >= 13 + Abs(x - 26) / 2 && x < 36) color = 2;
        if (y >= 19 + dx / 6 || y >= 22 - dx / 4) color = 1;
        if (y >= 21)
        {
            int ripple = ((x + y * 7) / 5 + y * 11) % 9;
            color = y < 24 ? 7 : y < 32 ? 8 : 9;
            if (ripple == 3) color = y < 30 ? 7 : 8;
            if (dx <= 2 + (y * 5 % 6) && y % 4 != 0)
                color = y < 26 ? 6 : y < 32 ? 5 : 4;
        }
        int shore = x < 32 ? x : 63 - x;
        if (y >= 23 + shore / 2) color = 9;
        if (y >= 26 + shore / 3) color = 0;
        if (Pine(x - 5, y - 10) || Pine(x - 12, y - 17)
            || Pine(x - 20, y - 23) || Pine(x - 58, y - 13)
            || Pine(x - 51, y - 21)) color = 0;
        return (byte)color;
    }

    static bool Pine(int x, int y)
    {
        if (y < 0) return false;
        int branch = y / 5;
        return x == 0 || (y < 15 && Abs(x) <= branch + y % 5 * 2 / 3);
    }

    static byte Move(int coordinate, int limit)
    {
        Contract.Requires(limit >= 1 && limit <= 256);
        Contract.Ensures(Contract.Result<byte>() < limit);
        Contract.Ensures(coordinate >= 0 || Contract.Result<byte>() == 0);
        Contract.Ensures(coordinate < limit || Contract.Result<byte>() == limit - 1);
        Contract.Ensures(coordinate < 0 || coordinate >= limit ||
            Contract.Result<byte>() == coordinate);
        return (byte)(coordinate < 0 ? 0 : coordinate < limit ? coordinate : limit - 1);
    }

    // Join consecutive pointer samples even if a drag skips several cells.
    static void Line(Bytes pixels, int x, int y, int toX, int toY, byte ink)
    {
        int dx = Abs(toX - x), dy = Abs(toY - y);
        int error = dx - dy;
        while (true)
        {
            pixels[1 + y * Width + x] = ink;
            if (x == toX && y == toY) return;
            int twice = 2 * error;
            if (twice > -dy) { error -= dy; x += x < toX ? 1 : -1; }
            if (twice < dx) { error += dx; y += y < toY ? 1 : -1; }
        }
    }

    static void Remember(Bytes state, Bytes pixels)
    {
        for (int i = 0; i < Cells; i++) state[i] = pixels[1 + i];
        state[CanUndo] = 1;
    }

    public static void Draw(ref Frame frame)
    {
        var pixels = frame.Document;
        var state = frame.State;
        if (state[Ready] == 0)
        {
            state[Ready] = 1;
            state[CursorX] = Width / 2;
            state[CursorY] = Height / 2;
            if (pixels[0] != 1)
            {
                pixels[0] = 1;
                for (int i = 0; i < Cells; i++)
                    pixels[1 + i] = Landscape(i % Width, i / Width);
            }
        }

        // The order of data-keys on the canvas assigns the bits.
        const int Left = 1, Up = 2, Right = 4, Down = 8, Space = 16;
        const int Undo = 32, Clear = 64;
        int keys = frame.NewKeys;
        if (frame.Preference >= 10) frame.Preference = 0;
        bool painting = frame.Down && (uint)frame.X < Width && (uint)frame.Y < Height;
        int x = state[CursorX], y = state[CursorY];
        if (painting)
        {
            state[ShowCursor] = 0;
            if (state[Stroke] == 0 || frame.Pressed)
            {
                Remember(state, pixels);
                x = frame.X;
                y = frame.Y;
            }
            Line(pixels, x, y, frame.X, frame.Y, frame.Preference);
            state[CursorX] = (byte)frame.X;
            state[CursorY] = (byte)frame.Y;
        }
        else if (state[Stroke] != 0) frame.Save = true;
        else if ((keys & Undo) != 0 && state[CanUndo] != 0)
        {
            for (int i = 0; i < Cells; i++) pixels[1 + i] = state[i];
            state[CanUndo] = 0;
            frame.Save = true;
        }
        else if ((keys & Clear) != 0)
        {
            Remember(state, pixels);
            for (int i = 0; i < Cells; i++) pixels[1 + i] = 6;
            frame.Save = true;
        }
        else if ((keys & (Left | Up | Right | Down | Space)) != 0)
        {
            if ((keys & Left) != 0) x--;
            if ((keys & Right) != 0) x++;
            if ((keys & Up) != 0) y--;
            if ((keys & Down) != 0) y++;
            state[CursorX] = Move(x, Width);
            state[CursorY] = Move(y, Height);
            state[ShowCursor] = 1;
            if (((keys | frame.Keys) & Space) != 0)
            {
                Remember(state, pixels);
                state[ShowCursor] = 0;
                pixels[1 + state[CursorY] * Width + state[CursorX]] = frame.Preference;
                frame.Save = true;
            }
        }
        if ((keys & (Undo | Clear)) != 0) state[ShowCursor] = 0;
        state[Stroke] = painting ? (byte)1 : (byte)0;

        for (int i = 0; i < Cells; i++)
            frame.Pixel(i % Width, i / Width, Ink(pixels[1 + i]));
        if (state[ShowCursor] != 0)
            frame.Pixel(state[CursorX], state[CursorY], 0xffffff);
    }
}
