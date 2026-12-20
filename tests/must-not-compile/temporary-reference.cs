// expect: CS1662
// Ordinary return is limited to values, strings and unmanaged arrays.
using System;

public static class Program
{
    public static int Main()
    {
        unsafe { return Temporary.Run(static () => { return new object(); }).GetHashCode(); }
    }
}
