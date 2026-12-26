using System;
using System.IO;
using System.Runtime.CompilerServices;

static class Program
{
    // docs:save
    static bool Save(byte level)
    {
        using var scope = Temporary.Open();
        return WriteLevel(level);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool WriteLevel(byte level)
    {
        if (!FileStream.TryOpen("round.bin", FileMode.Create, FileAccess.Write,
                out var save, out _, 64)) return false;
        save.WriteByte(level);
        save.Dispose();
        return true;
    }
    // docs:end

    static int Main()
    {
        if (!Save(0)) return 1;
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 1; i <= 100; ++i)
            if (!Save((byte)i)) return 2;
        if (GC.GetTotalAllocatedBytes() != before) return 3;
        Out.Line("saved");
        return 0;
    }
}
