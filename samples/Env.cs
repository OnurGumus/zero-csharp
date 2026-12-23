// Example: System.Environment (zerocore/System/Environment.cs): environment
// variables, the processor count, a millisecond clock, NewLine and Exit.
// With an argument, prints that environment variable's value instead;
// with "--exit N", ends with exit code N.
// Exit code = number of failed checks, through Environment.Exit.
// Build: ./build.sh Env

using System;

namespace EnvSample;

public static class Program
{
    static int s_failures;

    static void Check(string name, bool ok)
    {
        if (!ok)
        {
            s_failures++;
            Console.WriteLine($"  FAIL: {name}");
        }
    }

    public static int Main(string[] args)
    {
        Check("process width", Environment.Is64BitProcess == (IntPtr.Size == 8));
        // Hosts supply argv[0]. Bare boards can have no command line at all.
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
        {
            string[] command = Environment.GetCommandLineArgs();
            Check("program name and arguments", command.Length == args.Length + 1);
            if (command.Length == args.Length + 1)
            {
                for (int i = 0; i < args.Length; i++)
                    Check("argument", command[i + 1] == args[i]);
                string program = command[0];
                command[0] = "changed";
                Check("fresh arguments", Environment.GetCommandLineArgs()[0] == program);
            }
        }
        // docs:args
        // "Env --exit 7": ends with that code, after a line with no newline.
        if (args.Length == 2 && args[0] == "--exit"
            && Str.TryParse(args[1].AsSpan(), out int code))
        {
            Console.Write($"exiting with {code}");
            Environment.Exit(code);
        }
        // docs:end
        if (args.Length > 0)
        {
            // docs:variable
            string? value = Environment.GetEnvironmentVariable(args[0]);
            if (value == null)
                Console.WriteLine($"{args[0]} isn't set");
            else
                Console.WriteLine($"{args[0]}={value}");
            // docs:end
            return 0;
        }

        Check("an unset variable is null",
            Environment.GetEnvironmentVariable("ZERO_CSHARP_UNSET") == null);
        Check("an empty name is null",
            Environment.GetEnvironmentVariable("") == null);
        Check("NewLine", Environment.NewLine == "\n");
        Check("ProcessorCount", Environment.ProcessorCount >= 1);

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
        {
            Check("command line", Environment.CommandLine.Length > 0);
            Check("machine name", Environment.MachineName.Length != 0);
            string directory = Environment.CurrentDirectory;
            Environment.CurrentDirectory = ".";
            Check("current directory", directory.Length > 0 && Environment.CurrentDirectory == directory);
#if !ZERO_DOTNET
            // Until the string no longer fits: the throw then frees the block
            // the path was read into.
            Arena small = Arena.Create(256, throwOnOutOfMemory: true, maxCapacity: 1024);
            Exception? full = Catch.Run(ref small, static (ref Arena arena) =>
            {
                // SAFETY: nothing made in the scope is used after it.
                unsafe
                {
                    using (arena.OpenObjectScope())
                        for (int i = 0; i < 1000; i++) _ = Environment.CurrentDirectory;
                }
            });
            unsafe { small.Destroy(); } // SAFETY: nothing from it is used after this
            Check("current directory without memory for it", full is OutOfMemoryException
                && Environment.CurrentDirectory == directory);
            Check("missing directory", Catch.Run(static () =>
                Environment.CurrentDirectory = "ZERO_CSHARP_MISSING_DIRECTORY")
                is System.IO.DirectoryNotFoundException);
            Check("path too long", Catch.Run(static () =>
                Environment.CurrentDirectory = new string('x', 5000))
                is System.IO.PathTooLongException);
#endif
            string key = "ZERO_CSHARP_ENV_" + new string('x', 256);
            string? previous = Environment.GetEnvironmentVariable(key);
            Environment.SetEnvironmentVariable(key, "zéro");
            Check("set variable", Environment.GetEnvironmentVariable(key) == "zéro");
            Environment.SetEnvironmentVariable(key, "");
            Check("empty variable", Environment.GetEnvironmentVariable(key) == "");
            Environment.SetEnvironmentVariable(key, null);
            Check("remove variable", Environment.GetEnvironmentVariable(key) == null);
            Environment.SetEnvironmentVariable(key, previous);
        }

        long start = Environment.TickCount64;
        long later = start;
        for (int i = 0; i < 1_000_000 && later == start; i++)
            later = Environment.TickCount64;
        Check("TickCount64 goes forward", later >= start);
        Console.WriteLine("checked Environment");

        // docs:exit
        // No newline: Out holds the text, and Exit writes it before it ends.
        Out.Write(s_failures == 0 ? "PASS" : "FAIL");
        Environment.Exit(s_failures);
        // docs:end
        return 99; // not reached
    }
}
