---
title: Read arguments, environment variables and exit
index: 5
---

# Read arguments, environment variables and exit

A command-line tool learns what to do from its arguments and its environment (`tool --verbose
input.txt`, `HOME`, `PATH`), and tells the shell how it went with its exit code. In .NET that is
`Main(string[] args)`, `System.Environment` and `Environment.Exit`, and all three work here.
`Environment` is part of zerocore. The host determines which process facilities are available.
`samples/Env.cs` runs the examples below.

## Read the command line

`Main(string[] args)` gets the arguments, without the program's name, as in .NET. A program of
top-level statements has `args` too:

<!-- sample: samples/Env.cs args -->
```csharp
// "Env --exit 7": ends with that code, after a line with no newline.
if (args.Length == 2 && args[0] == "--exit"
    && Str.TryParse(args[1].AsSpan(), out int code))
{
    Console.Write($"exiting with {code}");
    Environment.Exit(code);
}
```

`./run.sh Env --exit 7` prints `exiting with 7` and ends with code 7. `Str.TryParse` reads a number
from a span; `int.TryParse(args[1], out int code)` works too. Each argument is a string made once, at
startup, and decoded from UTF-8 (on Windows they are read as UTF-16 first, so any character comes
through). On WebAssembly they are what the runtime passes
(`wasmtime run program.wasm a b`); on a microcontroller in QEMU they come from the host, through
semihosting. `Environment.GetCommandLineArgs()` returns a fresh array including the program name
when supplied. `Environment.CommandLine` reconstructs the command with quoting for spaces, empty
arguments and embedded quotes. The shell's original spelling may differ.

## Read an environment variable

<!-- sample: samples/Env.cs variable -->
```csharp
string? value = Environment.GetEnvironmentVariable(args[0]);
if (value == null)
    Console.WriteLine($"{args[0]} isn't set");
else
    Console.WriteLine($"{args[0]}={value}");
```

`GetEnvironmentVariable` returns `null` when the variable isn't set. The value is a new string, allocated
like the result of `a + b`: by default it is never freed, and inside `arena.AllocateObjectsHere()` it goes
in that arena. Read a variable once, at the start, rather than in a loop. The value is decoded from UTF-8;
an invalid byte becomes U+FFFD.

What a program sees on each target:

| Target | Variables |
|---|---|
| Linux, macOS, Android | The process's environment |
| Windows | The process's environment, read as UTF-16, so any character comes through |
| WebAssembly | Only what the runtime passes: none under `./run.sh --wasm`; `wasmtime run --env NAME=value` passes one |
| DOS | DOS's environment (`SET NAME=value`), in the code page, so only ASCII is reliable |
| UEFI | The UEFI Shell's variables (`set name value`); none without the shell |
| C64, microcontrollers | None |

## End the program from anywhere

<!-- sample: samples/Env.cs exit -->
```csharp
// No newline: Out holds the text, and Exit writes it before it ends.
Out.Write(s_failures == 0 ? "PASS" : "FAIL");
Environment.Exit(s_failures);
```

`Environment.Exit(code)` ends the program as returning `code` from `Main` would, from any depth. What
`Out` holds that isn't written yet (a last `Out.Write` without a newline) is written first, and so are
files the C library buffers. A program that fails (an index out of range, `Environment.FailFast`)
writes it too, before the failure's message. Nothing else runs: arenas aren't freed and `using` blocks don't end, which
is fine when the process is about to end anyway. Exit codes are 0 to 255 everywhere, as on Linux.

## The rest

- **`Environment.ProcessorCount`**: the number of processors, at least 1; 1 on DOS, UEFI, the C64 and
  microcontrollers. It isn't
  capped, unlike `Parallel.ProcessorCount`, which is the number of threads `Parallel.For` uses.
- **`Environment.TickCount64`**: milliseconds from the monotonic clock, counted from an arbitrary
  start: use it for differences only. Under wasmtime the clock starts with the program, so it can read
  0 at first, where .NET counts from boot. For finer durations, use `Stopwatch` or
  `Clock.Monotonic`, in nanoseconds
  ([Measure how long something takes](work-with-dates-and-times.html#measure-how-long-something-takes)).
- **`Environment.ProcessPath`**: the full path of the program's executable, as in .NET, or `null`
  where the system can't say, such as on DOS, UEFI, the C64 and microcontrollers.
- **`Environment.NewLine`**: `"\n"` on every target, the line ending `Console.WriteLine` writes. In .NET it is
  `"\r\n"` on Windows; here a program writes the same bytes everywhere, and Windows programs and consoles
  read `"\n"` fine.

## Change the process environment

On Linux, macOS, Windows and Android, `Environment.SetEnvironmentVariable(name, value)` changes
the process environment. Pass `null` to remove a variable. An empty string keeps the variable.
`Environment.CurrentDirectory` reads and changes the working directory for the whole process.
`Environment.MachineName` gives the host name without the domain. These operations throw
`PlatformNotSupportedException` on targets without those host facilities.

`Environment.Is64BitProcess` reports whether pointers are eight bytes on the current target.

## Not here, and what to use

| .NET | Use instead |
|---|---|
| `Environment.GetEnvironmentVariables` | read individual variables with `GetEnvironmentVariable`. A child gets its own with `ProcessStartInfo.Environment` ([Start programs](start-programs.html#environment-and-working-directory)) |
| `Environment.OSVersion`, `RuntimeInformation.OSDescription` | `OperatingSystem.IsLinux()`, `IsWindows()`, `IsMacOS()` and the rest, with .NET's answers (all false on DOS, UEFI, the C64 and microcontrollers); no versions |
| `Environment.UserName` | `GetEnvironmentVariable("USER")` or `("USERNAME")` on Windows, where the shell sets it |
| `Environment.GetFolderPath` | `GetEnvironmentVariable("HOME")` for the home directory. Use [`Path.GetTempPath()`](work-with-paths-and-directories.html#join-and-tidy-paths) for temporary files |
| `Environment.ExitCode` | return the code from `Main`, or call `Environment.Exit` |
| `Environment.StackTrace` | not here |

See also: [Read input from the user](../text/read-input.html), [What to use instead](../../from-dotnet/what-to-use-instead.html).
