using System;

public static class Dependency
{
    public static readonly object Gate = new object();
    public static int Cleanups;

    public static void Fail()
    {
        lock (Gate)
        {
            try
            {
#line 60104
                throw new FormatException();
#line default
            }
            finally
            {
#line 60105
                Cleanups++;
#line default
            }
        }
    }
}
