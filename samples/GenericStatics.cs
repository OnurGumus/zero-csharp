// A shared generic static constructor has a tagged function pointer on ARM.
// Its high bit must not turn it into a wait for the other core.
using System.Runtime.CompilerServices;

namespace GenericStaticsSample;

public static class Program
{
    static bool s_never;
    static int s_calls;

    static class Box<T>
    {
        internal static readonly T[] Items = new T[Length()];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Length()
    {
        s_calls++;
        return s_never ? 0 : 1;
    }

    public static int Main()
    {
        s_never = false;
        Box<string>.Items[0] = "one";
        Box<object>.Items[0] = "two";
        return s_calls == 2 && Box<string>.Items[0] == "one" ? 0 : 1;
    }
}
