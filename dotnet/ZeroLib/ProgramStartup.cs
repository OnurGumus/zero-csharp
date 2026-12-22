// What an F# program on ZeroTarget=dotnet starts with, before its first line.
// A C# program compiles a module initializer in (ZeroStartup.cs); F# has none,
// and runs a file's top-level code only once something in it is used. So it
// is here, in the lib/ assembly the program references:
//   - .NET calls StartupHook.Initialize before Main, because the SDK names
//     this assembly as STARTUP_HOOKS in the program's runtimeconfig.json;
//   - NativeAOT has no startup hooks, but runs every assembly's module
//     initializers before Main (ZeroLib.program.xml keeps this one).
// Only where the SDK set the switch: a plain .NET program that installed a
// zero library keeps its console and its own imports as they are.
internal static class StartupHook
{
    static bool s_started;

    internal static void Initialize() => Start();

    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Start()
    {
        if (s_started || !System.AppContext.TryGetSwitch("Zero.FSharpProgram", out bool program) || !program)
            return;
        s_started = true;
        NativeResolver.UseUtf8Console();
        // The program's own DllImport("libc"), as lib/'s.
        if (System.Reflection.Assembly.GetEntryAssembly() is { } entry)
            NativeResolver.Register(entry);
    }
}
