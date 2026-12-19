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
#elif FIELD
    static readonly Func<T, int> Convert = W.Measure<int>;
    public static int Size => Convert(Value);
#elif INITIALIZER
    static Func<T, int> Convert { get; } = W.Measure<int>;
    public static int Size => Convert(Value);
#elif NOALLOC
    [NoAlloc, NoLock, HandlerSafe("Length reads the string length", "IMeasure.Measure")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Read(T item) => W.Measure<int>(item);
    public static int Size => Read(Value);
#elif CONSTRUCTOR
    sealed class Result
    {
        public int Count;
        [MethodImpl(MethodImplOptions.NoInlining)]
        public Result(T item) => Count = W.Measure<int>(item);
    }
    public static int Size => new Result(Value).Count;
#elif OPERATOR
    readonly struct Result
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int operator +(Result x, T item) => W.Measure<int>(item);
    }
    public static int Size => new Result() + Value;
#elif CONVERSION
    readonly struct Result
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static implicit operator int(Result x) => W.Measure<int>(Value);
    }
    public static int Size => new Result();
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
