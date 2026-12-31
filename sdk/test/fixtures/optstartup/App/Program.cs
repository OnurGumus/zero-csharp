using System;
using System.Runtime.CompilerServices;

static class Program
{
    static int port;
    [ModuleInitializer]
    internal static void Init() => port = Startup.Port;
    static void Main() => Console.WriteLine(port);
}
