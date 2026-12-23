using System;

public static class Dependency
{
    public static readonly object Gate = new object();
    public static int Cleanups;

    public static void Fail()
    {
        lock (Gate)
        {
            try { throw new FormatException(); }
            finally { Cleanups++; }
        }
    }
}
