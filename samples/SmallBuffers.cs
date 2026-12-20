using System;
using System.Buffers;

namespace SmallBuffersSample;

public static class Program
{
    static int s_never = 0;
    public static int Main()
    {
        byte[] data = { 10, 11, 12, 13, 14 };
        var segment = new ArraySegment<byte>(data, 1 + s_never, 3);
        segment.AsMemory().Span[1] = 255;
        segment.Slice(0, 2).CopyTo(segment.Slice(1));
        if (data[2] != 11 || segment[2] != 255 || segment.Offset != 1) return 1;
        var separators = SearchValues.Create(new byte[] { 12, 255 });
        if (segment.AsSpan().IndexOfAny(separators) != 2) return 2;
        var chars = SearchValues.Create(",;λ");
        if ("aλ;b".AsSpan().LastIndexOfAny(chars) != 2 ||
            "λ;!".AsSpan().IndexOfAnyExcept(chars) != 2) return 3;
        var pool = ArrayPool<byte>.Shared;
        var first = pool.Rent(17 + s_never);
        first[16] = 9;
        pool.Return(first, true);
        var next = pool.Rent(17);
        if (next.Length < 17 || next[16] != 0) return 4;
        pool.Return(next);
        Console.WriteLine("PASS buffers");
        return 0;
    }
}
