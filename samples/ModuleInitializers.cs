// Test: [ModuleInitializer] methods run once each, before Main, in the
// order the compiler gives them (a module's after the modules it uses).
// Not on the C64, the Commander X16 and the microcontrollers, whose builds of
// zerocore leave them out (zerocore/Runtime/Startup.cs says why).
// Build: ./build.sh ModuleInitializers

using System;
using System.Runtime.CompilerServices;

namespace ModuleInitializersSample;

public static class Program
{
    internal static bool MainStarted;
    internal static string Order = "";

    public static int Main()
    {
        MainStarted = true;
        Console.WriteLine($"first ran {First.Runs} time(s), before Main: {First.BeforeMain}");
        Console.WriteLine($"second ran {Second.Runs} time(s), before Main: {Second.BeforeMain}");
        Console.WriteLine($"both ran: {Order.Length == 2}");
        return First.Runs == 1 && Second.Runs == 1 && First.BeforeMain && Second.BeforeMain ? 0 : 1;
    }
}

static class First
{
    internal static int Runs;
    internal static bool BeforeMain;

    [ModuleInitializer]
    internal static void Run()
    {
        Runs++;
        BeforeMain = !Program.MainStarted;
        Program.Order += "1";
    }
}

static class Second
{
    internal static int Runs;
    internal static bool BeforeMain;

    [ModuleInitializer]
    internal static void Run()
    {
        Runs++;
        BeforeMain = !Program.MainStarted;
        Program.Order += "2";
    }
}
