---
title: Start programs
index: 4
---

# Start programs

A command-line tool often has to run another program: `git` to find out what changed, a
compiler, a formatter, a test runner. Starting it is the easy part. The parts that go wrong are
reading what it writes without both programs stalling, giving up when it takes too long, and
keeping the rest of your program going while it runs.

The library has .NET 11's API for this: `Process` and `ProcessStartInfo` from
`System.Diagnostics`, and the newer one-call forms `Process.Run` and
`Process.RunAndCaptureText`. Code written against .NET 11 compiles here. It works on Linux,
macOS, Android and Windows ([Limits](#limits) has the rest).

## Run a program and get its output

How do you pass a name that contains a space? The example starts a second
copy of itself and asks it to print a bar between arguments. If `a b`
arrives as one argument, you'll see `a b|c`. If it splits in two, you'll
see `a|b|c`.

`Process.RunAndCaptureText` waits for the child program and returns three
things to check. Look for the printed answer, any error messages and the
exit code that tells you whether the child succeeded.

<!-- sample: samples/Processes.cs capture -->
```csharp
// s_self is this program (Environment.ProcessPath): run with
// "echo", it prints its other arguments between bars.
ProcessTextOutput result =
    Process.RunAndCaptureText(s_self, new[] { "echo", "a b", "c" });
Check("output", result.StandardOutput == "a b|c\n");
Check("no errors", result.StandardError == "");
Check("exit code 0", result.ExitStatus.ExitCode == 0);
```

The examples on this page come from one sample program that starts itself. Given a first
argument, it is the child: `echo` prints the other arguments between bars, `cat` copies its
input in capitals, `sleep` waits. So the examples need nothing installed and give the same
result on every system. Each `Check` line states a result the sample checks. Here the output is
`a b|c` and a newline, nothing came on standard error, and the exit code is 0.

With a real program it reads the same:
`Process.RunAndCaptureText("git", new[] { "status", "--short" })`.

- It reads both streams at once, so a program that writes a lot to each never stalls on a full
  pipe. (The sample checks this with 300 KB on each.)
- A timeout as the third argument kills the program when it runs out, and throws
  `TimeoutException`.

When the program's output should go where yours goes, `Process.Run` only waits. It returns a
`ProcessExitStatus`, which says how the program ended. `silent: true` sends the program's
output to the null device instead.

## Arguments

`ProcessStartInfo` takes the arguments in one of two ways:

| Form | Example | What the program gets |
|---|---|---|
| a list (or `ArgumentList.Add`) | `new ProcessStartInfo("git", new[] { "commit", "-m", message })` | each item exactly as it is, spaces and quotes included |
| one string | `new ProcessStartInfo("git", "commit -m \"a message\"")` | the string split as a command line is: spaces separate, double quotes group, a backslash before a quote escapes it |

Prefer the list for anything that comes from input or a file name: there's nothing to quote. On
Windows, the list is quoted into a command line that the program splits back into the same
arguments.

A program named without a path is looked for as .NET looks for it:

- on Unix, next to your program, then in the current directory, then in each directory of
  `PATH`;
- on Windows, by `CreateProcess`.

## Talk to a program

To write to a program's input and read its output yourself, set `RedirectStandardInput`,
`RedirectStandardOutput` or `RedirectStandardError`, and start it with `Process.Start`. The
`Process` it returns has `StandardInput`, a `StreamWriter`, and `StandardOutput` and
`StandardError`, which are `StreamReader`s:

<!-- sample: samples/Processes.cs streams -->
```csharp
var start = new ProcessStartInfo(s_self, new[] { "cat" })
{
    RedirectStandardInput = true,
    RedirectStandardOutput = true,
};
using Process cat = Process.Start(start)!;
cat.StandardInput.WriteLine("hello");
cat.StandardInput.Write("world\n");
cat.StandardInput.Close();          // the end of its input
string first = cat.StandardOutput.ReadLine()!;
string rest = cat.StandardOutput.ReadToEnd();
cat.WaitForExit();
```

The child here copies its input in capitals, so `first` is `"HELLO"` and `rest` is
`"WORLD\n"`.

- `StandardInput` flushes every write, as in .NET.
- Close `StandardInput` when you've sent everything: many programs read until their input ends.
- `StreamReader` and `StreamWriter` work over any `Stream`, a file or a network connection too.
  They read and write UTF-8.

### Read output and error together

When you redirect both output and error, don't read one and then the other. A program that
fills the pipe you aren't reading stops until you read it. If you are waiting on the other
pipe, both programs wait for ever:

```text
 your program                    the child
 ReadToEnd(StandardOutput)  ...  writes to stderr until its pipe is full
   waits for more output          waits for room in stderr
                  neither one goes on
```

Read both at once with one of these:

| Method | Gives |
|---|---|
| `ReadAllText` | the text of each stream |
| `ReadAllBytes` | the bytes of each stream |
| `ReadAllLines` | the lines as they come, each saying which stream it came from |

## Timeouts, killing and signals

A timeout on `Run` kills the program when it runs out, and says so in `Canceled`:

<!-- sample: samples/Processes.cs timeout -->
```csharp
ProcessExitStatus slow = Process.Run(s_self, new[] { "sleep", "10000" },
    timeout: TimeSpan.FromMilliseconds(200));
Check("killed after the timeout", slow.Canceled);
```

On Unix, a program that a signal ended has `Signal` set, and an `ExitCode` of 128 plus the
signal's number, as a shell reports it: 137 for `SIGKILL`. The sample checks that `slow` ended
that way.

The other ways to wait and to end a program:

| Call | What it does |
|---|---|
| `process.Kill()` | kills it |
| `WaitForExit`, `WaitForExitStatus` | wait for it to end |
| `TryWaitForExitStatus(timeout)` | waits at most `timeout` |
| `SafeProcessHandle.Signal(PosixSignal.SIGTERM)` | asks it to end, on Unix. Windows has only `SIGKILL`. |
| `SafeProcessHandle.WaitForExitOrKillOnTimeout` | waits, and kills the program when the time is up |

## Pipe one program into another

`SafeFileHandle.CreateAnonymousPipe` makes a pipe. Give its writing end to one program as its
standard output, and its reading end to another as its standard input, as a shell's `|` does.
`Self(...)` here is the sample's helper for `new ProcessStartInfo(s_self, ...)`:

<!-- sample: samples/Processes.cs pipe -->
```csharp
// The first child's output is the second one's input.
SafeFileHandle.CreateAnonymousPipe(out SafeFileHandle read,
    out SafeFileHandle write);
var producer = Self("echo", "piped", "text");
producer.StandardOutputHandle = write;
var consumer = Self("cat");
consumer.StandardInputHandle = read;
consumer.RedirectStandardOutput = true;
consumer.RedirectStandardError = true;
using SafeProcessHandle first = SafeProcessHandle.Start(producer);
write.Dispose(); // the children have their own copies now
ProcessTextOutput piped = Process.RunAndCaptureText(consumer);
read.Dispose();
first.WaitForExit();
```

`piped.StandardOutput` is `"PIPED|TEXT\n"`.

- `SafeProcessHandle.Start` starts a program without a `Process`: its standard streams are
  yours, or the handles you give.
- Dispose your copies of the pipe's ends once both programs have started, or the second never
  sees the end of its input.
- `File.OpenNullHandle()` gives the null device, for a stream that should go nowhere.

## Keep the rest of the program going

Waiting for a program, or for its output, lets the rest of your program run. The library runs
your code on [fibers](../../concepts/glossary.html#fiber): functions with small stacks of their
own that take turns on one thread. A fiber that waits for a program steps aside, and the others
run, as they do while one waits for a socket. [Run green threads](../concurrency/use-fibers.html)
explains fibers.

<a id="async-and-other-fibers"></a>

### Async methods

`RunAsync`, `RunAndCaptureTextAsync`, `WaitForExitAsync`, `WaitForExitStatusAsync` and
`ReadAllTextAsync` each run on a fiber of their own. Here a task keeps counting while a child
sleeps for 300 ms:

<!-- sample: samples/Processes.cs async -->
```csharp
// A fiber that keeps counting while the child sleeps: waiting for a
// program doesn't stop the others.
int ticks = 0;
bool done = false;
Task counter = Task.Run(() =>
{
    while (!done)
    {
        ticks++;
        Fiber.Sleep(10);
    }
});
ProcessExitStatus status =
    await Process.RunAsync(s_self, new[] { "sleep", "300" });
done = true;
await counter;
```

The sample checks that `ticks` reached at least 5 while it waited.

A canceled token does different things:

| Method | A canceled token |
|---|---|
| `RunAsync` | kills the program; `Canceled` is true |
| `WaitForExitAsync` | stops the waiting, and the await throws `OperationCanceledException`; the program goes on |

## Environment and working directory

`ProcessStartInfo.Environment` starts as your program's environment. Change it, and the program
gets the changed one: set a name to a value, `Remove` one, or set it to null.
`WorkingDirectory` is where the program starts.

## When a program can't start

A program that isn't there makes the start throw a `Win32Exception`. In a zero program a throw
ends the program unless a [`Catch.Run`](../../concepts/glossary.html#catch.run) waits for it.
`Catch.Run` is this library's replacement for `try`/`catch`: it returns the exception, or null:

<!-- sample: samples/Processes.cs missing -->
```csharp
Exception? missing = Catch.Run(() => Process.Run("no-such-program-anywhere"));
Check("a missing program: Win32Exception", missing is Win32Exception);
```

The `TimeoutException` of `RunAndCaptureText` is caught the same way.
[Recover from errors](../errors/recover-from-errors.html) explains `Catch.Run`.

## What differs from .NET

- Text is UTF-8 both ways: there's no `StandardOutputEncoding`.
- `Environment` is a `ProcessEnvironment` with the dictionary members code uses (the indexer,
  `Add`, `Remove`, `ContainsKey`, `TryGetValue`, `Count`), not an
  `IDictionary<string, string?>`.
- No `UseShellExecute` (opening a document with its application), no user names or passwords,
  no `Exited` events or `OutputDataReceived` callbacks, no `GetProcesses`: a program sees only
  its own children.
- `Kill(entireProcessTree: true)` kills only the program, not its children.
- On Unix, a program that has ended stays a zombie until something waits for it
  (`WaitForExit`, `HasExited`, `ExitCode`, the `Run` forms) or your program ends. .NET reaps
  its children by itself.
- A throw ends the program unless a `Catch.Run` waits for it (see
  [When a program can't start](#when-a-program-cant-start)).

## Limits

| System | Starting programs |
|---|---|
| Linux, macOS, Android, Windows | yes |
| .NET (`ZeroTarget=dotnet`) | yes |
| WebAssembly, DOS, UEFI, microcontrollers, the C64 | no: starting a program throws `PlatformNotSupportedException` |

How a fiber waits for a program differs:

- On Linux, a fiber waiting for a program waits on a pidfd in `Fiber.Run`'s poll, as it waits
  on a socket.
- On macOS, which has no pidfd, it looks every few milliseconds, sleeping in between.

## How it works

```text
   your program                          the child
  ┌────────────────────┐   stdin pipe   ┌──────────┐
  │  fiber: Run...  ───┼───────────────►│          │
  │                 ◄──┼── stdout pipe ─┤  git,    │
  │                 ◄──┼── stderr pipe ─┤  make... │
  │  other fibers keep │                └──────────┘
  │  running meanwhile │
  └────────────────────┘
```

How a child starts underneath:

| System | How |
|---|---|
| Linux, macOS, Android | `fork`, then the redirections, `chdir` and `execve` in the child, which inherits nothing else of yours |
| Windows | `CreateProcessW` with real anonymous pipes, inheriting only its three standard streams |
| .NET (`ZeroTarget=dotnet`) | `posix_spawn`, because `fork` isn't safe beside the runtime's other threads |

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The types live in `lib/Process.cs`, with `lib/ProcessNative.cs` underneath; `StreamReader`
  and `StreamWriter` are in `lib/TextStreams.cs`.
- `samples/Processes.cs` runs every example on this page; run it with `./run.sh Processes`.
