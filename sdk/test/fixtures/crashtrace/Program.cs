// Throws with nothing to catch it: the program prints the message and, under
// it, where it was ("at +0x..."): in Debug builds, or with
// StackTraceSupport=true.
using System.Runtime.CompilerServices;

public static class Program
{
    static int s_depth;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Fail() => throw new System.InvalidOperationException("stopped on purpose");

    public static int Main()
    {
#if WITH_FINALLY
        try { Fail(); }
        finally { System.Console.WriteLine("cleanup"); }
#else
        if (s_depth == 0)
            Fail();
#endif
        return 0;
    }
}
