using System;
using System.Buffers;

namespace SmallBuffersSample;

public static class Program
{
    static int s_never = 0;
    // Nothing collects a buffer the pool doesn't keep, so Return has to free
    // it. Without that, these loans take 96 MB on a PC.
    static bool LongBuffers()
    {
        var pool = ArrayPool<byte>.Create(64, 1);
        int length = nint.Size > 4 ? 1 << 20 : 256;
        for (int i = 0; i < 32; i++)
        {
            byte[] longer = pool.Rent(length + i), first = pool.Rent(20), second = pool.Rent(20);
            if (longer.Length < length || second.Length < 20 || ReferenceEquals(first, second)) return false;
            longer[length - 1] = first[19] = second[19] = 1;
            pool.Return(second);
            pool.Return(longer);
            pool.Return(first);
            pool.Return(new byte[32]);
        }
        return true;
    }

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
        if (!LongBuffers()) return 5;
        Console.WriteLine("PASS buffers");
        return 0;
    }
}
