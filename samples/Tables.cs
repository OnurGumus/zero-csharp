// Constant tables in the program's data: bytes written out in the source,
// and a table the compiler works out while compiling ([Comptime]).
using System;

namespace TablesSample;

static class Program
{
    static void Main()
    {
        // docs:use-tables
        Console.WriteLine(Gamma[3]);
        Console.WriteLine(Squares.Table[255]);
        Console.WriteLine(Squares.Table.Length);
        // docs:end
    }

    // docs:span-table
    // The bytes are in the program file and the span points at them: no
    // copy, no heap, no code at startup. Read-only.
    static ReadOnlySpan<byte> Gamma => [0, 1, 4, 9, 16, 25, 36, 49];
    // docs:end
}

// docs:comptime-table
// Worked out while compiling: the program starts with the table already
// in its data. [Comptime] makes a Release build fail (ZERO017) if the
// compiler can't, instead of quietly running Make at startup.
[Comptime]
static class Squares
{
    public static readonly int[] Table = Make();

    static int[] Make()
    {
        var table = new int[256];
        for (int i = 0; i < table.Length; i++)
            table[i] = i * i;
        return table;
    }
}
// docs:end
