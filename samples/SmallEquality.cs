// Test: equality and hash codes as .NET has them, sized for a small machine:
// structs with a string compared field by field, tuples, Nullable's methods and NaN hash
// codes. Equality.cs checks more and doesn't fit in a Commodore 64
// (./build.sh --c64); this is the part with pointer sizes in it (structs
// boxed on the stack). It runs on every target. Exit code = number of
// failed checks.
// Build: ./build.sh SmallEquality

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace SmallEqualitySample;

// Compared field by field: the string by its Equals. (Equality.cs has the
// float and double fields: comparing a struct that has one costs that
// type's ToString, too big for a C64 next to these checks.)
public struct Named
{
    public string Name;
    public short Weight;
}

// A struct inside one: compared field by field too, where it is.
public struct Tagged
{
    public Named Inner;
    public byte Tag;
}

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void End(string section)
    {
        Console.Write(s_sectionFailures == 0 ? "PASS " : "FAIL ");
        Console.Write(section);
        Console.Write(" (");
        Console.Write(s_sectionChecks);
        Console.WriteLine(" checks)");
        s_failures += s_sectionFailures;
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_sectionFailures++;
            Console.Write("  failed: ");
            Console.WriteLine(name);
        }
    }

    // Always false: see SmallIntegers.cs. It keeps the build from working
    // the checks out ahead of time.
    static bool s_never;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Opaque(int value) => s_never ? 0 : value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static object Opaque(object value) => s_never ? null! : value;

    public static int Main()
    {
        // Two equal strings at different addresses.
        string a = new string('a', Opaque(2)), b = new string('a', Opaque(2));

        var first = new Named { Name = a, Weight = 7 };
        var second = new Named { Name = b, Weight = (short)Opaque(7) };
        var names = EqualityComparer<Named>.Default;
        Check("a string field by Equals", names.Equals(first, second));
        Check("and the hash codes agree", names.GetHashCode(first) == names.GetHashCode(second));
        Check("boxed, ValueType.Equals", Opaque(first).Equals(second));
        Check("a different field", !names.Equals(first, new Named { Name = "b" }));
        var tags = EqualityComparer<Tagged>.Default;
        Check("a struct in a struct",
            tags.Equals(new Tagged { Inner = first, Tag = 1 }, new Tagged { Inner = second, Tag = 1 })
            && !tags.Equals(new Tagged { Inner = first, Tag = 1 }, new Tagged { Inner = second, Tag = 2 }));
        End("structs");

        // Called directly: through EqualityComparer<(string, int)>.Default a
        // C64 program hangs, as it does for any generic struct over a class
        // (Equality.cs checks that on the other targets).
        Check("a tuple with an equal string", (a, 1).Equals((b, Opaque(1)))
            && (a, 1).GetHashCode() == (b, Opaque(1)).GetHashCode());
        Check("a tuple prints", (a, Opaque(1)).ToString() == "(aa, 1)");
        End("tuples");

        int? some = s_never ? null : 5, none = s_never ? 5 : null;
        Check("Nullable.ToString", some.ToString() == "5" && none.ToString() == "");
        Check("Nullable.GetHashCode and Equals",
            none.GetHashCode() == 0 && some.GetHashCode() == 5 && none.Equals(null) && some.Equals(5));
        End("Nullable");

        float nan = float.NaN, otherNaN = BitConverter.Int32BitsToSingle(Opaque(0x7FC0) << 16);
        Check("every NaN hashes alike", nan.GetHashCode() == 2139095040 && otherNaN.GetHashCode() == 2139095040);
        End("hash codes");

        Console.WriteLine();
        if (s_failures == 0)
            Console.WriteLine("All checks passed.");
        else
        {
            Console.Write(s_failures);
            Console.WriteLine(" checks FAILED.");
        }
        return s_failures;
    }
}
