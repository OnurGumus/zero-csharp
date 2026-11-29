// [Comptime] types that ILC works out while compiling: none may keep a
// static constructor, or the build fails (ZERO017).
using System;

namespace Tables.Inside
{
    [Comptime]
    static class Squares
    {
        public static readonly int[] Table = Make();
        static int[] Make()
        {
            var t = new int[256];
            for (int i = 0; i < t.Length; i++) t[i] = i * i;
            return t;
        }
    }

    static class Outer
    {
        [Comptime]
        public static class Inner
        {
            public static readonly string Name = "inner";
            public static readonly long Sum = Add(1000);
            static long Add(int n) { long s = 0; for (int i = 1; i <= n; i++) s += i; return s; }
        }
    }

    [Comptime]
    static class Sized<T>
    {
        public static readonly int[] Ones = { 1, 1, 1 };
    }
}

static class Program
{
    static void Main()
    {
        Console.WriteLine(Tables.Inside.Squares.Table[255]);
        Console.WriteLine(Tables.Inside.Outer.Inner.Sum);
        Console.WriteLine(Tables.Inside.Sized<int>.Ones.Length + Tables.Inside.Sized<string>.Ones.Length);
    }
}
