using System;
using System.Threading;

static class Program
{
    static bool released;

    static void Handle()
    {
        try
        {
#line 60101
            Dependency.Fail();
#line default
        }
        catch (FormatException)
        {
            // Check before Catch.Run has a chance to release anything.
#line 60102
            released = !Monitor.IsEntered(Dependency.Gate);
#line default
        }
    }

    static int Main()
    {
#line 60103
        Exception error = Catch.Run(Handle);
#line default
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
