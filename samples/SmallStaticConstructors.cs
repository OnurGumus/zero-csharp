// Test: generic static constructors that cannot run at build time.
// Build: ./build.sh SmallStaticConstructors
using System;

namespace SmallStaticConstructorsSample;

static class Holder<T>
{
    public static readonly int Value;
    public static int Runs;

    static Holder()
    {
        Value = Program.Seed ^ 5;
        Runs++;
    }
}

static class Folded<T>
{
    public static readonly int[] Values = { 1, 1, 1 };
}

static class Program
{
    public static int Seed;
    static int s_never;
    static int s_failures;

    static void Check(string name, bool ok)
    {
        if (!ok)
        {
            Console.Write("FAIL ");
            Console.WriteLine(name);
            s_failures++;
        }
    }

    static int Main()
    {
        Seed = s_never + 2;
        Check("reference type", Holder<string>.Value == 7);
        Seed = s_never + 4;
        Check("another reference type", Holder<object>.Value == 1);
        Seed = s_never + 8;
        Check("value type", Holder<int>.Value == 13);
        Check("independent static fields", Holder<string>.Value == 7
            && Holder<object>.Value == 1 && Holder<int>.Value == 13);
        Check("once per instantiation", Holder<string>.Runs == 1
            && Holder<object>.Runs == 1 && Holder<int>.Runs == 1);
        Check("folded constructors", Folded<string>.Values.Length == 3
            && Folded<int>.Values.Length == 3);
        Console.WriteLine(s_failures == 0 ? "All checks passed."
            : "Static constructor checks FAILED.");
        return s_failures;
    }
}
