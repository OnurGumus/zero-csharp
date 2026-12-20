// Ordinary Main owns the configuration. Reclaim just one round at a time.
// Build: ./build.sh SmallTemporary
using System;
using System.Runtime.CompilerServices;

namespace SmallTemporarySample;

public static class Program
{
    static int s_length;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Read(int[] data) => data[0] + data.Length;

    static int Round()
    {
        int[] data = new int[s_length];
        data[0] = 32;
        return Read(data);
    }

    public static int Main(string[] args)
    {
        // Run this Guards.fail case here so Guards need not link Temporary.
        if (args.Length != 0 && args[0] == "temporary-order")
        {
            // SAFETY: deliberately violate the disposal order to test the guard.
            unsafe
            {
                var outer = Temporary.Open();
                using var inner = Temporary.Open();
                outer.Dispose();
            }
            return 0;
        }

        s_length = 10;
        int[] config = new int[1];
        config[0] = 42;
        int total = 0;
        // SAFETY: only the integer total survives a round.
        unsafe
        {
            int first;
            using (Temporary.Open())
                first = Round();
            if (first != config[0])
                return 1;
            long before = GC.GetTotalAllocatedBytes();
            for (int i = 0; i < 1000; i++)
            {
                using var scope = Temporary.Open();
                total += Round();
            }
#if !ZERO_DOTNET
            if (GC.GetTotalAllocatedBytes() != before)
                return 1;
#endif
        }
        Out.Line("1000 temporary arrays");
        return total == 1000 * config[0] ? 0 : 1;
    }
}
