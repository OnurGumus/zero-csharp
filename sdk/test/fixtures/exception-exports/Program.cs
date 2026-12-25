using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

static class Program
{
    [UnmanagedCallersOnly(EntryPoint = "answer")]
    public static int Answer() => 42;

    static async Task<int> Work()
    {
        await Task.Yield();
        return 42;
    }

    static int Main() => Work().Result == 42 ? 0 : 1;
}
