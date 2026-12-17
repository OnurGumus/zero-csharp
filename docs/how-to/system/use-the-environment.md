---
title: Read arguments, environment variables and exit
index: 5
---

# Read arguments, environment variables and exit

A command-line tool learns what to do from its arguments and its environment (`tool --verbose
input.txt`, `HOME`, `PATH`), and tells the shell how it went with its exit code. In .NET that is
`Main(string[] args)`, `System.Environment` and `Environment.Exit`, and all three work here.
Which of them a program can use depends on the system it runs on: the tables below say what
each one gives.

The examples come from one sample program, `Env`.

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

Run it with `dotnet run -- --exit 7`, and it prints this and ends with exit code 7:

```text
exiting with 7
```

`Str.TryParse` is this library's way to read a number from a span;
`int.TryParse(args[1], out int code)` works too.

- Each argument is a string made once, at startup, and decoded from UTF-8. On Windows the
  arguments are read as UTF-16 first, so any character comes through.
- `Environment.GetCommandLineArgs()` returns a fresh array that starts with the program's name,
  where the system gives one.
- `Environment.CommandLine` puts the command back together, quoting arguments that are empty
  or hold spaces or quotes. The shell's original spelling may differ.

Where the arguments come from:

| System | Arguments |
|---|---|
| Linux, macOS, Windows, Android | the command line |
| WebAssembly | what the runtime passes (`wasmtime run program.wasm a b`) |
| a microcontroller in QEMU | the host, through [semihosting](../../concepts/glossary.html#semihosting) |

## Read an environment variable

`GetEnvironmentVariable` returns the value, or `null` when the variable isn't set:

<!-- sample: samples/Env.cs variable -->
```csharp
string? value = Environment.GetEnvironmentVariable(args[0]);
if (value == null)
    Console.WriteLine($"{args[0]} isn't set");
else
    Console.WriteLine($"{args[0]}={value}");
```

`dotnet run -- ZERO_CSHARP_UNSET` prints:

```text
ZERO_CSHARP_UNSET isn't set
```

and a set variable prints as `NAME=value`.

- The value is decoded from UTF-8; an invalid byte becomes U+FFFD.
- The value is a new string, allocated as the result of `a + b` is. By default it is never
  freed. Inside `arena.AllocateObjectsHere()` it goes in that
  [arena](../../concepts/glossary.html#arena) instead.
- So read a variable once, at the start, rather than in a loop.

What a program sees on each system:

| System | Variables |
|---|---|
| Linux, macOS, Android | The process's environment |
| Windows | The process's environment, read as UTF-16, so any character comes through |
| WebAssembly | Only what the runtime passes: `wasmtime run --env NAME=value` passes one. `dotnet run` passes none |
| DOS | DOS's environment (`SET NAME=value`), in the code page, so only ASCII is reliable |
| UEFI | The UEFI Shell's variables (`set name value`); none without the shell |
| C64, microcontrollers | None |

<a id="change-the-process-environment"></a>

## Change the environment

On Linux, macOS, Windows and Android:

| Call | What it does |
|---|---|
| `Environment.SetEnvironmentVariable(name, value)` | changes the process's environment |
| `Environment.SetEnvironmentVariable(name, null)` | removes the variable |
| `Environment.SetEnvironmentVariable(name, "")` | keeps the variable, with an empty value |
| `Environment.CurrentDirectory` | reads, and changes, the working directory of the whole process |
| `Environment.MachineName` | the host name, without the domain |

On systems without these, they throw `PlatformNotSupportedException`.

To give a program you start an environment of its own, use `ProcessStartInfo.Environment`
([Start programs](start-programs.html#environment-and-working-directory)).

## End the program from anywhere

`Environment.Exit(code)` ends the program from any depth, as returning `code` from `Main`
would:

<!-- sample: samples/Env.cs exit -->
```csharp
// No newline: Out holds the text, and Exit writes it before it ends.
Out.Write(s_failures == 0 ? "PASS" : "FAIL");
Environment.Exit(s_failures);
```

The sample ends this way after its checks. When they all pass, its last line is `PASS`, and it
ends with exit code 0.

- Text not written yet is written first: what [`Out`](../../concepts/glossary.html#out-and-in)
  holds (a last `Out.Write` without a newline), and files the C library buffers.
- A program that fails (an index out of range, `Environment.FailFast`) writes that text too,
  before the failure's message.
- Nothing else runs: arenas aren't freed and `using` blocks don't end. That is fine when the
  process is about to end anyway.
- Exit codes are 0 to 255 everywhere, as on Linux.

<a id="the-rest"></a>

## The clock, the processors and the rest

| Member | What it gives |
|---|---|
| `Environment.TickCount64` | milliseconds from the monotonic clock, counted from an arbitrary start: use it for differences only |
| `Environment.ProcessorCount` | the number of processors, at least 1 |
| `Environment.ProcessPath` | the full path of the program's executable, as in .NET, or `null` where the system can't say |
| `Environment.NewLine` | `"\n"` on every system |
| `Environment.Is64BitProcess` | whether pointers are eight bytes on the current target |

To measure a duration, subtract one reading of `TickCount64` from a later one. For finer durations, use `Stopwatch` or `Clock.Monotonic`, in nanoseconds
([Measure how long something takes](work-with-dates-and-times.html#measure-how-long-something-takes)).

Details:

- **`TickCount64`**: under wasmtime the clock starts with the program, so it can read 0 at
  first, where .NET counts from boot.
- **`ProcessorCount`** is 1 on DOS, UEFI, the C64 and microcontrollers. It isn't capped,
  unlike `Parallel.ProcessorCount`, which is the number of threads `Parallel.For` uses.
- **`ProcessPath`** is `null` on DOS, UEFI, the C64 and microcontrollers.
- **`NewLine`** is the line ending `Console.WriteLine` writes. In .NET it is `"\r\n"` on
  Windows. Here a program writes the same bytes everywhere, and Windows programs and consoles
  read `"\n"` fine.

## Not here, and what to use

| .NET | Use instead |
|---|---|
| `Environment.GetEnvironmentVariables` | read individual variables with `GetEnvironmentVariable`. A child gets its own with `ProcessStartInfo.Environment` ([Start programs](start-programs.html#environment-and-working-directory)) |
| `Environment.OSVersion`, `RuntimeInformation.OSDescription` | `OperatingSystem.IsLinux()`, `IsWindows()`, `IsMacOS()` and the rest, with .NET's answers (all false on DOS, UEFI, the C64 and microcontrollers); no versions |
| `Environment.UserName` | `GetEnvironmentVariable("USER")` or `("USERNAME")` on Windows, where the shell sets it |
| `Environment.GetFolderPath` | `GetEnvironmentVariable("HOME")` for the home directory. Use [`Path.GetTempPath()`](work-with-paths-and-directories.html#join-and-tidy-paths) for temporary files |
| `Environment.ExitCode` | return the code from `Main`, or call `Environment.Exit` |
| `Environment.StackTrace` | not here |

See also: [Read input from the user](../text/read-input.html),
[What to use instead](../../from-dotnet/what-to-use-instead.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `Environment` is part of zerocore (`zerocore/System/Environment.cs`).
- `samples/Env.cs` runs the examples on this page. `./run.sh Env --exit 7` prints
  `exiting with 7` and ends with code 7.
- Under `./run.sh --wasm` the program gets no environment variables.
