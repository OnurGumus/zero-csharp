// Exercise publication with the .NET 10 read and write barriers on every
// target. Separate methods keep both barriers visible in generated code.
// This checks API and linkage, not concurrent scheduling.
using System.Runtime.CompilerServices;
using System.Threading;

namespace SmallBarriersSample;

public static class Program
{
    static int s_data, s_ready;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Publish(int value)
    {
        s_data = value;
        Volatile.WriteBarrier();
        s_ready = 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int ReadPublished()
    {
        int ready = s_ready;
        Volatile.ReadBarrier();
        return ready == 0 ? -1 : s_data;
    }

    public static int Main()
    {
        if (ReadPublished() != -1) return 1;
        Publish(42);
        return ReadPublished() == 42 ? 0 : 2;
    }
}
