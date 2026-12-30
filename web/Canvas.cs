// Compiled into a standalone canvas. Only this adapter sees raw WASM addresses.
using System.Diagnostics.Contracts;
using System.Runtime.InteropServices;

namespace Zero.Web;

public readonly ref struct Bytes
{
    readonly uint start;
    public readonly int Length;

    internal Bytes(uint address, int length)
    {
        start = address;
        Length = length;
    }

    // Clip writes and read zero outside a buffer, including negative indices.
    public byte this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Length) return 0;
            uint p = start + (uint)index;
            unsafe { return p < 65536 ? (byte)0 : *(byte*)p; }
        }
        set
        {
            if ((uint)index >= (uint)Length) return;
            uint p = start + (uint)index;
            unsafe { if (p >= 65536) *(byte*)p = value; }
        }
    }
}

public ref struct Frame
{
    public readonly Bytes Document; // Restored before the first frame.
    public readonly Bytes State;    // Zero on startup, never persisted.
    public readonly float Milliseconds;
    public readonly int X, Y;
    public readonly bool Down, Pressed;
    public readonly int Keys, NewKeys;
    public byte Preference;
    public bool Save;
    readonly uint pixels;

    internal Frame(uint address, float ms, int keys, int pressed,
        int x, int y, int pointer, byte preference)
    {
        pixels = address;
        uint data = address + Program.Width * Program.Height * 4;
        Document = new Bytes(data, Program.DocumentBytes);
        State = new Bytes(data + Program.DocumentBytes, Program.StateBytes);
        Milliseconds = ms;
        X = x;
        Y = y;
        Down = (pointer & 1) != 0;
        Pressed = (pointer & 2) != 0;
        Keys = keys;
        NewKeys = pressed;
        Preference = preference;
        Save = false;
    }

    // Accept ordinary 0xRRGGBB colors. ImageData consumes RGBA bytes.
    public void Pixel(int x, int y, int rgb)
    {
        if ((uint)x >= Program.Width || (uint)y >= Program.Height) return;
        uint p = pixels + (uint)(y * Program.Width + x) * 4;
        if (p < 65536) return;
        unsafe
        {
            *(uint*)p = 0xff000000u | ((uint)rgb << 16 & 0xff0000)
                | (uint)(rgb & 0xff00) | ((uint)rgb >> 16 & 255);
        }
    }
}

static class Canvas
{
    public static void Main() { }

    [UnmanagedCallersOnly(EntryPoint = "width")]
    static int Width() => Program.Width;
    [UnmanagedCallersOnly(EntryPoint = "height")]
    static int Height() => Program.Height;
    [UnmanagedCallersOnly(EntryPoint = "documentBytes")]
    static int DocumentBytes() => Program.DocumentBytes;
    [UnmanagedCallersOnly(EntryPoint = "stateBytes")]
    static int StateBytes() => Program.StateBytes;

    // The host reserves exactly these bytes above the module's stack.
    internal static bool Fits(uint address)
    {
        const int Size = Program.Width * Program.Height * 4 +
            Program.DocumentBytes + Program.StateBytes;
        const uint EndOfShadowStack = 1024 + 1024 * 1024;
        Contract.Ensures(Contract.Result<bool>() ==
            (address >= EndOfShadowStack && (ulong)address + Size <= 4294967296UL));
        return address >= EndOfShadowStack && address <= uint.MaxValue - (Size - 1);
    }

    [UnmanagedCallersOnly(EntryPoint = "render")]
    static int Render(uint address, float ms, int keys, int pressed,
        int x, int y, int pointer, int preference)
    {
        if (!Fits(address)) return 0;
        var frame = new Frame(address, ms, keys, pressed,
            x, y, pointer, (byte)preference);
        Program.Draw(ref frame);
        return frame.Preference | (frame.Save ? 256 : 0);
    }
}
