// Types of the program's own with the names of .NET's: the check must look at
// what they do.
#if OWN_ENCODING || OWN_DISPOSABLE
#pragma warning disable CS0436 // on purpose
using System.Collections.Generic;

#if OWN_ENCODING
namespace System.Text
{
    static class Encoding
    {
        static List<int> kept;
        public static List<int> UTF8 => kept = new List<int>();
    }
}
#else
namespace System
{
    interface IDisposable
    {
        static object kept;
        static void Dispose(object value) => kept = value;
    }
}
#endif

static class Program
{
    static int Main()
    {
        using var scope = Temporary.Open();
#if OWN_ENCODING
        return System.Text.Encoding.UTF8.Count;
#else
        var list = new List<int>();
        System.IDisposable.Dispose(list);
        return list.Count;
#endif
    }
}
#endif
