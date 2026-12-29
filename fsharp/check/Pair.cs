// Both references must expose a single pair type to a C# caller of F#.
using System;
using System.Collections;

static class Pair
{
    public static Tuple<int, string> Read() => TypeArgs.pair();
    public static IStructuralEquatable Equality() => Read();
    public static IStructuralComparable Ordering() => Read();
}
