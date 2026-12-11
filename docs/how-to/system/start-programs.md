---
title: Start programs
index: 4
---

# Start programs

A command-line tool often has to run another program: `git` to find out what changed, a compiler, a
formatter, a test runner. Starting it is the easy part. Reading what it writes without both programs
stalling, giving up when it takes too long, and keeping the rest of your program going while it
runs are the parts that go wrong.

`lib/Process.cs` has .NET 11's API for this: `Process` and `ProcessStartInfo`, and the newer one-call
forms `Process.Run`, which returns a `ProcessExitStatus`, and `Process.RunAndCaptureText`, which
returns a `ProcessTextOutput` with it. Code written
against .NET 11 compiles here. Waiting for a program, or for its output, parks the
[fiber](../concurrency/use-fibers.html) that waits and lets the others run, as a socket does.

```
   your program                          the child
  ┌────────────────────┐   stdin pipe   ┌──────────┐
  │  fiber: Run...  ───┼───────────────►│          │
  │                 ◄──┼── stdout pipe ─┤  git,    │
  │                 ◄──┼── stderr pipe ─┤  make... │
  │  other fibers keep │                └──────────┘
  │  running meanwhile │
  └────────────────────┘
```

`samples/Processes.cs` runs every example below. The program it starts is itself: given a first
argument, the sample is the child, which echoes its arguments, copies its input or sleeps. So it
needs nothing installed and prints the same on every system.

Starting programs works on Linux, macOS, Android and Windows.

## Run a program and get its output

`Process.RunAndCaptureText` starts the program, reads everything it writes to its standard output and
error, and waits for it to end:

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

It reads both streams at once, so a program that writes a lot to each never stalls on a full pipe. Pass
a timeout as the third argument, and the program is killed when it runs out, and `TimeoutException`
thrown.

When the output should go where yours goes, `Process.Run` only waits: it returns how the program ended.
`silent: true` sends its output to the null device instead.

## Arguments

`ProcessStartInfo` takes the arguments one of two ways:

- a list (`new ProcessStartInfo("git", new[] { "commit", "-m", message })` or `ArgumentList.Add`),
  each passed to the program exactly as it is, spaces and quotes included;
- one string (`new ProcessStartInfo("git", "commit -m \"a message\"")`), split the way a command line
  is: spaces separate, double quotes group, a backslash before a quote escapes it.

Prefer the list for anything that comes from input or a file name: there's nothing to quote. On
Windows, the list is quoted into a command line that the program splits back into the same
arguments.

A program named without a path is looked for as .NET looks for it: on Unix next to your program, in
the current directory, then in each directory of `PATH`; on Windows, by `CreateProcess`.

## Talk to a program

Set `RedirectStandardInput`, `RedirectStandardOutput` or `RedirectStandardError`, and the `Process` that
`Process.Start` returns has `StandardInput`, a `StreamWriter`, and `StandardOutput` and
`StandardError`, `StreamReader`s:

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

`StandardInput` flushes every write, as in .NET. Close it when you've sent everything: many programs
read until their input ends. When you redirect both output and error, read them with `ReadAllText`,
`ReadAllBytes` or `ReadAllLines` rather than one after the other: a program that fills the pipe you
aren't reading stops until you do, and if you're waiting on the other one, both programs wait for
ever. `ReadAllLines` gives the lines as they come, each saying which stream it came from.

`StreamReader` and `StreamWriter` (`lib/TextStreams.cs`) work over any `Stream`, a file or a network
connection too. They read and write UTF-8.

## Timeouts, killing and signals

A timeout on `Run` kills the program when it runs out, and says so in `Canceled`:

<!-- sample: samples/Processes.cs timeout -->
```csharp
ProcessExitStatus slow = Process.Run(s_self, new[] { "sleep", "10000" },
    timeout: TimeSpan.FromMilliseconds(200));
Check("killed after the timeout", slow.Canceled);
```

On Unix a program that a signal ended has `Signal` set and an `ExitCode` of 128 plus the signal's
number, as a shell reports it: 137 for `SIGKILL`.

The rest:

- `process.Kill()` kills it; `WaitForExit`, `WaitForExitStatus` and `TryWaitForExitStatus(timeout)` wait.
- `SafeProcessHandle.Signal(PosixSignal.SIGTERM)` asks it to end, on Unix. Windows has only
  `SIGKILL`.
- `SafeProcessHandle.WaitForExitOrKillOnTimeout` waits, and kills the program when the time is up.

## Pipe one program into another

`SafeFileHandle.CreateAnonymousPipe` makes a pipe. Give its writing end to one program as its standard
output, and its reading end to another as its standard input, as a shell's `|` does:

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

`SafeProcessHandle.Start` starts a program without a `Process`: its standard streams are yours, or the
handles you give. Dispose your copies of the pipe's ends once both programs have started, or the
second never sees the end of its input. `File.OpenNullHandle()` gives the null device, for a stream
that should go nowhere.

## Async, and other fibers

`RunAsync`, `RunAndCaptureTextAsync`, `WaitForExitAsync`, `WaitForExitStatusAsync` and
`ReadAllTextAsync` run on a fiber of their own. A canceled token kills the program in `RunAsync`
(`Canceled` is true then) and only stops the waiting in `WaitForExitAsync`. The other fibers keep
running while a program does, async or not:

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

On Linux, a fiber waiting for a program waits on a pidfd in `Fiber.Run`'s poll, as it waits on a
socket. On macOS, which has no pidfd, it looks every few milliseconds, sleeping in between.

## Environment and working directory

`ProcessStartInfo.Environment` starts as your program's environment. Change it and the program gets
the changed one: set a name to a value, `Remove` one, or set it to null. `WorkingDirectory` is where
the program starts.

## What differs from .NET

- Text is UTF-8 both ways: there's no `StandardOutputEncoding`.
- `Environment` is a `ProcessEnvironment` with the dictionary members code uses (the indexer, `Add`,
  `Remove`, `ContainsKey`, `TryGetValue`, `Count`), not an `IDictionary<string, string?>`.
- No `UseShellExecute` (opening a document with its application), no user names or passwords, no
  `Exited` events or `OutputDataReceived` callbacks, no `GetProcesses`: a program sees only its own
  children. `Kill(entireProcessTree: true)` kills only the program, not its children.
- On Unix, a program that has ended stays a zombie until something waits for it (`WaitForExit`,
  `HasExited`, `ExitCode`, the `Run` forms) or your program ends. .NET reaps its children by itself.
- A throw ends the program unless a [`Catch.Run`](../errors/recover-from-errors.html) waits for it: catch the
  `Win32Exception` of a program that isn't there, or the `TimeoutException`, with one.

How a child starts underneath: on Linux, macOS and Android, `fork`, then the redirections, `chdir`
and `execve` in the child, which inherits nothing else of yours; on Windows, `CreateProcessW` with
real anonymous pipes, inheriting only its three standard streams. On .NET (`ZeroTarget=dotnet`), where `fork` isn't
safe beside the runtime's other threads, `posix_spawn` starts it.
