using System;
using System.Threading;

static class Program
{
    static bool released;

    static void Handle()
    {
        try { Dependency.Fail(); }
        catch (FormatException)
        {
            // Check before Catch.Run has a chance to release anything.
            released = !Monitor.IsEntered(Dependency.Gate);
        }
    }

    static int Main()
    {
        Exception error = Catch.Run(Handle);
        if (Monitor.IsEntered(Dependency.Gate)) return 1;
        if (error == null && released && Dependency.Cleanups == 1)
            Console.WriteLine("handled");
        else if (error is FormatException && !released && Dependency.Cleanups == 0)
            Console.WriteLine("escaped");
        else
            return 2;
        return 0;
    }
}
