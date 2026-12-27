---
title: Read arguments, environment variables and exit
index: 5
---

# Read arguments, environment variables and exit

This page shows how a command-line program reads its arguments and its environment variables, and
how it tells the caller whether it succeeded. The code is the same as in .NET.

## A small command-line program

This program greets the person named on the command line. An environment variable can change the
greeting:

```csharp no-sample
using System;

if (args.Length == 0)
{
    Console.Error.WriteLine("usage: greet NAME");
    return 2;
}
string greeting =
    Environment.GetEnvironmentVariable("GREETING") ?? "Hello";
Console.WriteLine($"{greeting}, {args[0]}!");
return 0;
```

Pass the arguments after `--`, so that `dotnet run` doesn't read them as its own:

```bash
dotnet run -- Ann
```

```text
Hello, Ann!
```

Now set the variable for one run. This is how you write it on Linux and macOS:

```bash
GREETING=Merhaba dotnet run -- Ann
```

```text
Merhaba, Ann!
```

The program uses three things:

- `args` holds the arguments, without the name of the program. In a program with a `Main` method,
  it is the parameter: `Main(string[] args)`.
- `GetEnvironmentVariable` returns the value, or `null` if the variable isn't set. That is why the
  example can use `??` to give a default.
- The number the program returns is its **exit code**. The caller, for example a shell script, reads
  it to find out what happened. By convention 0 means success and any other number means failure.

## Read a number from an argument

Arguments are always text. This part of the `Env` sample accepts `--exit 7`, turns the `7` into a
number, and ends with that number as its exit code:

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

With `dotnet run -- --exit 7` it prints this, and the exit code is 7:

```text
exiting with 7
```

`Str.TryParse` belongs to this library. It reads a number from a
[span](../../reference/glossary.html#span), a view of text that already exists, so no new string is
made. .NET's `int.TryParse(args[1], out int code)` works too.

## End the program from anywhere

`return` gives the exit code only from the main program. `Environment.Exit(code)`, in the example
above, ends the program from inside any method.

Before the program ends, `Exit` writes out text and file data that is still waiting in the library's
[`Out`](../../reference/glossary.html#out-and-in) class or in the C library. Nothing else runs. The
rest of a `using` block is skipped, so a [`FileStream`](use-streams.html) you haven't disposed loses
what is still in its buffer. Dispose your files first.

A program that stops because of a mistake, such as an index out of range, or because of
`Environment.FailFast`, also writes the waiting text first and then the error message.

Keep exit codes between 0 and 255. That is the range on every system, as on Linux.

<a id="read-an-environment-variable"></a>

## Environment variables on each system

Read each setting once, when the program starts, and keep the result. Each successful read can
create a new string, and in a native Zero program that string normally stays in memory until the
program ends. Reading the same variable inside a loop adds a new string every time.

Not every system has environment variables:

| System | Variables |
|---|---|
| Linux, macOS, Android | the variables of the process |
| Windows | the variables of the process, with any character |
| WebAssembly | only those you pass to the runtime: `wasmtime run --env NAME=value`. `dotnet run` passes none |
| DOS | DOS's own (`SET NAME=value`). Only ASCII text is reliable |
| UEFI | the UEFI Shell's variables (`set name value`), or none without the shell |
| C64, microcontrollers | none |

Except on Windows, which stores them as UTF-16, values are read as UTF-8. A byte that isn't valid
UTF-8 becomes the character U+FFFD (�).

<a id="change-the-process-environment"></a>

## Change the environment

On Linux, macOS, Windows and Android a program can change its own variables and its current
directory, the directory where relative paths start:

| Call | What it does |
|---|---|
| `Environment.SetEnvironmentVariable(name, value)` | sets the variable |
| `Environment.SetEnvironmentVariable(name, null)` | removes the variable |
| `Environment.SetEnvironmentVariable(name, "")` | keeps the variable, with an empty value |
| `Environment.CurrentDirectory` | reads or changes the current directory |
| `Environment.MachineName` | the name of the computer, without the domain |

These changes affect the whole program, and programs it starts later. They don't affect the shell
that started it. Other systems throw `PlatformNotSupportedException`.

To change the variables only for a program you start, use `ProcessStartInfo.Environment`
([Start programs](start-programs.html#environment-and-working-directory)).

## Where arguments come from

| System | Arguments |
|---|---|
| Linux, macOS, Windows, Android | the command line |
| WebAssembly | what you pass to the runtime (`wasmtime run program.wasm a b`) |
| a microcontroller in the QEMU emulator | the computer that runs the emulator, through [semihosting](../../reference/glossary.html#semihosting) |

If you need the program's name as well, `Environment.GetCommandLineArgs()` returns a new array that
starts with it, where the system gives one. `Environment.CommandLine` gives the whole command as one
string. It puts quotes around arguments that are empty or contain spaces or quotes, so it can look
different from what the user typed.

<a id="the-rest"></a>

## The clock, the processors and the rest

| Member | What it gives |
|---|---|
| `Environment.ProcessorCount` | the number of processors, at least 1. It is 1 on DOS, UEFI, the C64 and microcontrollers |
| `Environment.ProcessPath` | the full path of the running program. It is `null` on DOS, UEFI, the C64 and microcontrollers |
| `Environment.TickCount64` | milliseconds since some moment in the past. Subtract two readings to get a duration. For finer steps, see [Measure how long something takes](work-with-dates-and-times.html#measure-how-long-something-takes) |
| `Environment.NewLine` | `"\n"` on every system |
| `Environment.Is64BitProcess` | whether the program runs with 64-bit pointers |

Three of these can surprise you:

- `NewLine` is `"\r\n"` on Windows in .NET, but `"\n"` here. A Zero program writes the same bytes on
  every system, and Windows programs and consoles read `"\n"` without a problem.
- `TickCount64` can start at 0 under wasmtime, because its clock starts with the program. In .NET
  it counts from when the computer started.
- `ProcessorCount` can be higher than `Parallel.ProcessorCount`. The second one is the number of
  threads that `Parallel.For` uses, and it is never more than 64.

## Not here, and what to use

| .NET | Use instead |
|---|---|
| `Environment.GetEnvironmentVariables` | read each variable with `GetEnvironmentVariable`. For a program you start, use `ProcessStartInfo.Environment` ([Start programs](start-programs.html#environment-and-working-directory)) |
| `Environment.OSVersion`, `RuntimeInformation.OSDescription` | `OperatingSystem.IsLinux()`, `IsWindows()`, `IsMacOS()` and the others answer as in .NET. They are all false on DOS, UEFI, the C64 and microcontrollers. Version numbers aren't available |
| `Environment.UserName` | `GetEnvironmentVariable("USER")`, or `("USERNAME")` on Windows, if the shell sets it |
| `Environment.GetFolderPath` | `GetEnvironmentVariable("HOME")` for the home directory. For temporary files, use [`Path.GetTempPath()`](work-with-paths-and-directories.html#the-temporary-directory) |
| `Environment.ExitCode` | return the code from `Main`, or call `Environment.Exit` |
| `Environment.StackTrace` | not available |

See also: [Read input from the user](../text/read-input.html),
[What to use instead](../../from-dotnet/what-to-use-instead.html).

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- `Environment` is part of zerocore (`zerocore/System/Environment.cs`).
- `samples/Env.cs` has the `--exit` example. `./run.sh Env --exit 7` prints
  `exiting with 7` and ends with code 7.
- Under `./run.sh --wasm` the program gets no environment variables.
