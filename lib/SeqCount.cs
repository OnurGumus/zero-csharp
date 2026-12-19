using System;

public static partial class Seq
{
    // A join can yield more than int.MaxValue items even when both
    // inputs are small. Count before applying an ordered Take limit.
    internal static int IncrementCount(int count)
    {
        if (count == int.MaxValue)
            ThrowOverflow();
        return count + 1;
    }

    // A throw, not `checked`: zerocore ends the program on a checked
    // overflow, but a throw can be caught by Catch.Run, as on .NET.
    internal static void ThrowOverflow() => throw new OverflowException("Arithmetic operation resulted in an overflow.");
}
