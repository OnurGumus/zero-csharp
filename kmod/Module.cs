// A Linux kernel module's code, in C#: kmod/shim.c calls these exports from
// module_init and module_exit.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

static class KernelModule
{
    [UnmanagedCallersOnly(EntryPoint = "zero_module_init")]
    static int Init()
    {
        var squares = new List<int>();
        for (int i = 1; i <= 10; i++)
            squares.Add(i * i);
        int sum = 0;
        foreach (int s in squares)
            sum += s;
        Console.WriteLine($"zero-csharp: hello from C# in the kernel, {squares.Count} squares sum to {sum}");
        Console.WriteLine($"zero-csharp: fib(30) = {Fib(30)}, \"{"KERNEL".ToLowerInvariant()}\"");
        return 0;
    }

    [UnmanagedCallersOnly(EntryPoint = "zero_module_exit")]
    static void Exit() => Console.WriteLine("zero-csharp: goodbye from C#");

    static int Fib(int n) => n < 2 ? n : Fib(n - 1) + Fib(n - 2);
}
