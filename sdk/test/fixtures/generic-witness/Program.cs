// Build each case separately. A single reference to the witness type
// anywhere in the program can mask a missing vtable in another case.
using System;
using System.Runtime.CompilerServices;

interface IMeasure<T>
{
    static abstract int Measure<V>(T value);
}

struct Length : IMeasure<string>
{
    public static int Measure<V>(string value) => value.Length;
}

static class Reader<T, W> where W : IMeasure<T>
{
    public static T Value = default!;
#if PROPERTY
    public static int Size => W.Measure<int>(Value);
#elif ACCESSOR
    public static int Size { get => W.Measure<int>(Value); }
#elif DIRECTIVE
    public static int Size => Read();
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Read() =>
#if RELEASE
        W.Measure<int>(Value)
#else
        -1
#endif
        ;
#elif GROUP
    public static int Size
    {
        get
        {
            Func<T, int> convert = W.Measure<int>;
            return convert(Value);
        }
    }
#elif PLATFORM
    public static int Size
    {
        get
        {
#if BFLAT && (MACOS || LINUX || WINDOWS) && (ARM64 || X64)
            return W.Measure<int>(Value);
#else
            return -1;
#endif
        }
    }
#elif LOCAL
    public static int Size
    {
        get
        {
            static int Read<X>(T item) where X : IMeasure<T> => X.Measure<int>(item);
            return Read<W>(Value);
        }
    }
#endif
}

static class Program
{
    public static int Main()
    {
        Reader<string, Length>.Value = "Ann";
        return Reader<string, Length>.Size == 3 ? 0 : 1;
    }
}
