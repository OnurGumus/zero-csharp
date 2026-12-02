// A native library that the .NET caller (nativelib-caller unload) loads and
// unloads again and again. Each export uses something that keeps a value per
// thread behind a thread-local key: unloading the library must delete the key.
using System;
using System.Globalization;
using System.Runtime.InteropServices;

public static class Native
{
    // A call the compiler can't evaluate at build time, so Answer's static
    // constructor runs when the library is used.
    [DllImport("libc")]
    public static safe extern int abs(int value);
}

public static class Answer
{
    public static readonly int Value;

    static Answer()
    {
        Value = Native.abs(-41) + 1;
    }
}

public static class Exports
{
    [ThreadStatic] static int t_calls;

    [UnmanagedCallersOnly(EntryPoint = "nu_scratch")]
    public static int Scratch() => Arena.Scratch(scope => scope.AllocSpan<int>(4).Length);

    [UnmanagedCallersOnly(EntryPoint = "nu_thread_static")]
    public static int ThreadStatic() => ++t_calls;

    [UnmanagedCallersOnly(EntryPoint = "nu_culture")]
    public static int Culture()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        return 1;
    }

    [UnmanagedCallersOnly(EntryPoint = "nu_cctor")]
    public static int Cctor() => Answer.Value;
}
