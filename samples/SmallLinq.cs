// Ordered System.Linq queries small enough for the C64 and R4.
// Equal high nibbles keep their original order in the low nibbles.
using System.Collections.Generic;
using System.Linq;

namespace SmallLinqSample;

public static class Program
{
    static readonly int[] Values = [0x31, 0x22, 0x13, 0x24, 0x35, 0x16];

    static int Digits(IEnumerable<int> items)
    {
        int result = 0;
        foreach (int item in items)
            result = (result << 4) | (item & 15);
        return result;
    }

    public static int Main()
    {
        var ordered = Values.OrderBy(x => x >> 4);
        if (Digits(ordered) != 0x362415) return 1;
        if (Digits(ordered.Skip(2).Take(1)) != 2) return 2;
        if (Digits(ordered.Skip(1).Take(3)) != 0x624) return 3;
        return 0;
    }
}
