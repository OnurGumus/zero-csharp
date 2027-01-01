// Exercise the SDK's generated handlers with both native compilers.
// Build: ./build.sh SmallHandlers
using System;

namespace SmallHandlersSample;

public static class Program
{
    static int s_never = 0;

    static void Read(bool fail)
    {
        if (fail) throw new ArgumentOutOfRangeException("index");
    }

    static bool Handles(bool fail)
    {
        int state = 0;
        try
        {
            state = 1;
            Read(fail);
            state = 2;
        }
        catch (ArgumentException)
        {
            state += 10;
        }
        finally
        {
            state *= 2;
        }
        return state == (fail ? 22 : 4);
    }

    public static int Main()
    {
        if (!Handles(s_never != 0) || !Handles(s_never == 0)) return 1;
        Console.WriteLine("PASS exception handlers");
        return 0;
    }
}
