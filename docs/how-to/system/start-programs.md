---
title: Start programs
index: 8
---

# Start programs

This page shows how to run another program, such as `git` or a compiler, from your own: how to read
what it prints, check whether it succeeded, stop it when it takes too long, and send it input.

The classes are .NET 11's, from `System.Diagnostics`. If you know `Process.Start` and
`ProcessStartInfo` from .NET, they work here too. `Process.Run` and `Process.RunAndCaptureText` are
newer and need only one call. You can start programs on Linux, macOS, Android and Windows.

The page calls the program you start the *child*.

<a id="run-a-program-and-get-its-output"></a>

## Run a program and read its output

```csharp no-sample
using System;
using System.Diagnostics;

ProcessTextOutput result =
    Process.RunAndCaptureText("git", new[] { "--version" });

Console.Write(result.StandardOutput);
Console.WriteLine($"exit code {result.ExitStatus.ExitCode}");
```

```text
git version 2.44.0
exit code 0
```

`RunAndCaptureText` starts the program and waits until it ends. The result has three parts:

- `StandardOutput` is the text the program printed.
- `StandardError` is the text it printed as errors. Programs write their error messages to this
  separate output.
- `ExitStatus.ExitCode` is the number the program ended with. By convention 0 means success.

`RunAndCaptureText` doesn't throw when the child fails, so check the exit code yourself:

```csharp no-sample
result = Process.RunAndCaptureText("git", new[] { "no-such-command" });
if (result.ExitStatus.ExitCode != 0)
    Console.Write($"git failed: {result.StandardError}");
```

```text
git failed: git: 'no-such-command' is not a git command. See 'git --help'.
```

### Run a program without reading its output

`Process.Run` also starts a program and waits. The child prints to the same terminal as your
program, and you get back only a `ProcessExitStatus`, which has the `ExitCode`:

```csharp no-sample
ProcessExitStatus status = Process.Run("git", new[] { "--version" });
```

Pass `silent: true` to throw the child's output away.

### Run a program again and again

A native Zero program has no garbage collector. Every object that a call creates stays in memory until the program ends:
the result, the text, and the buffers that read it. For `git --version`, one call of `RunAndCaptureText` leaves about 33 KB
behind, and one `Process.Run` about 6 KB (SDK 0.27.0, on a Mac). If you start one program, that doesn't matter. If you start
one every second, it does.

This function frees everything but the text that it returns:

```csharp no-sample
using System;
using System.Diagnostics;

static class Program
{
    static string OutputOf(Arena work, string program, string[] args)
    {
        Arena.ObjectScope scope;
        // SAFETY: only the copied string leaves the block.
        unsafe { scope = work.OpenObjectScope(); }
        using (scope)
        {
            ProcessTextOutput result =
                Process.RunAndCaptureText(program, args);
            return scope.CopyOut(result.StandardOutput);
        }   // the result and all buffers are freed here
    }

    static void Main()
    {
        Arena work = Arena.Create(64 * 1024);   // made once
        string[] version = { "--version" };
        for (int i = 0; i < 3; i++)
            Console.Write(OutputOf(work, "git", version));
    }
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
open System
open System.Diagnostics

[<Safety "only the copied string leaves the block">]
let outputOf (work: Arena) (program: string) (args: string[]) =
    arena work {
        let result = Process.RunAndCaptureText(program, args)
        return result.StandardOutput
    }   // the result and all buffers are freed here

let work = Arena.Create(64un * 1024un) // made once
let version = [| "--version" |]
for _ in 1 .. 3 do
    Console.Write(outputOf work "git" version)
```

```text
git version 2.44.0
git version 2.44.0
git version 2.44.0
```

The **object scope** sends all new objects to an [arena](../../concepts/glossary.html#arena), a block of memory that you made
before, and frees them when it closes. <span class="lang-text" data-lang="csharp">`CopyOut`</span><span class="lang-text" data-lang="fsharp">`return`</span>
makes a copy of the text outside the arena. That copy stays, 60 bytes for this line. If you need only a number, such as the exit
code, return that, and nothing stays.
[Run ordinary .NET code in an arena](../memory/run-dotnet-code-in-an-arena.html) explains object scopes from the start. A
[temporary scope](../memory/temporary-scopes.html) would be simpler, but the SDK can't check these calls in it and stops with
`ZERO036`.

Two calls that run at the same time must not use the same arena, because the first to finish would free the other's memory.
Give each thread, and each task or fiber that calls the function, [an arena of its own](../concurrency/protect-shared-data.html#give-each-thread-its-own-arena).

**An exception must not leave the scope**, or the objects stay in the arena. If the program may be missing, put the
`Catch.Run` [inside the scope](#when-a-program-cant-start).

The examples below are parts of such a function. A ⚠️ below an example says so.

## Pass arguments

Pass the arguments as a list, one item for each argument, as in the examples above. The child gets
every item exactly as it is, even if it contains spaces or quotes. That makes a list the safe choice
for file names and for text that a user typed.

You can also write all arguments in one string. Then you have to add the quotes yourself, as on a
command line:

| Form | Example |
|---|---|
| a list | `new ProcessStartInfo("git", new[] { "commit", "-m", message })` |
| one string | `new ProcessStartInfo("git", "commit -m \"a message\"")` |

In the string, spaces separate the arguments, double quotes keep words together, and a backslash
before a quote makes it an ordinary character.

This check from the `Processes` sample shows that the list keeps `a b` as one argument. The sample
program starts itself (`s_self` is its own path). When its first argument is `echo`, it prints the
others with a bar between them. `Check(name, condition)` states that the condition is true:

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

## Stop a program that takes too long

Give `Process.Run` a timeout. When the time is up, it kills the child and sets `Canceled`:

<!-- sample: samples/Processes.cs timeout -->
```csharp
ProcessExitStatus slow = Process.Run(s_self, new[] { "sleep", "10000" },
    timeout: TimeSpan.FromMilliseconds(200));
Check("killed after the timeout", slow.Canceled);
```

`RunAndCaptureText` takes a timeout as its third argument. It also kills the child, but then it
throws a `TimeoutException`, because it has no complete output to return.

On Linux, macOS and Android the system ends a program by sending it a *signal*. `ExitStatus.Signal`
then says which one, and the exit code is 128 plus the number of the signal, as a shell shows it. A
killed program has `SIGKILL` and 137.

If you have a `Process` object (see the next section), you have more control:

| Call | What it does |
|---|---|
| `process.WaitForExit()` | waits until the child ends |
| `process.WaitForExitStatus()` | the same, and returns its `ProcessExitStatus` |
| `process.TryWaitForExitStatus(timeout, out status)` | waits for at most that time, and returns `false` if the child is still running |
| `process.Kill()` | kills the child |

A `SafeProcessHandle` (see [Pipe one program into another](#pipe-one-program-into-another)) has two
more. `Signal(PosixSignal.SIGTERM)` asks a child to end by itself, on Linux, macOS and Android;
Windows has only `SIGKILL`. `WaitForExitOrKillOnTimeout(timeout)` waits, and kills the child when
the time is up.

<a id="talk-to-a-program"></a>

## Send input to a program

To write to a child while it runs, start it with `Process.Start` and say which of its three streams
you want: `RedirectStandardInput`, `RedirectStandardOutput` and `RedirectStandardError`. In this
example the child copies its input to its output in capital letters:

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

Afterwards `first` is `"HELLO"` and `rest` is `"WORLD\n"`.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The `Process`, its streams and the two strings stay in memory, about 22 KB. `using` closes them, but doesn't free them. Do this in [a function with an object scope](#run-a-program-again-and-again).

</div>

**Close `StandardInput` when you have sent everything.** Many programs read until their input ends.
If you don't close it, the child waits for more input and your program waits for the child.

`StandardInput` is a `StreamWriter`, and `StandardOutput` and `StandardError` are `StreamReader`s.
What you write is sent at once. All text is UTF-8.

### Read output and errors together

If you redirect both output and errors, don't read one to its end and then the other. The system
keeps only a limited amount of text that nobody has read yet. When that space is full, the child
stops and waits:

```text
 your program                       the child
 reads StandardOutput to the end    writes many errors
 waits for the end of the output    waits, because the space for errors is full
                    both wait forever
```

These methods read both at the same time, so that can't happen:

| Method | What you get |
|---|---|
| `ReadAllText()` | the text of each stream |
| `ReadAllBytes()` | the bytes of each stream |
| `ReadAllLines()` | the lines as they arrive. Each one says which stream it came from |

For example, this prints every line as soon as the child writes it:

```csharp no-sample
var info = new ProcessStartInfo("git", new[] { "fetch", "--verbose" })
{
    RedirectStandardOutput = true,
    RedirectStandardError = true,
};
using Process git = Process.Start(info)!;
foreach (ProcessOutputLine line in git.ReadAllLines())
    Console.WriteLine(line.StandardError ? "error: " + line.Content
                                         : line.Content);
git.WaitForExit();
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** Every line is a new string, and `"error: " + line.Content` is another one. Put the whole example in [a function with an object scope](#run-a-program-again-and-again).

</div>

`Process.RunAndCaptureText` reads both streams for you, so it is safe too.

## Environment and working directory

A child gets a copy of your program's environment variables and starts in your current directory.
Change either one in the `ProcessStartInfo`:

```csharp no-sample
var info = new ProcessStartInfo("sh", new[] { "-c", "echo $NAME; pwd" })
{
    WorkingDirectory = "/",
    RedirectStandardOutput = true,
    RedirectStandardError = true,
};
info.Environment["NAME"] = "Ada";
info.Environment.Remove("HOME");
Console.Write(Process.RunAndCaptureText(info).StandardOutput);
```

```text
Ada
/
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The `ProcessStartInfo` has a copy of all environment variables. Make it and use it in [a function with an object scope](#run-a-program-again-and-again).

</div>

Your own program's variables and directory don't change.

## When a program can't start

If there is no such program, starting it throws a `Win32Exception`, on every system. The message
begins like this:

```text
An error occurred trying to start process 'no-such-program' with working directory
```

In a native Zero program an exception ends the program, and a `catch` block never runs. Use
[`Catch.Run`](../errors/recover-from-errors.html) in place of `try`/`catch`. It runs your code and
returns the exception, or `null` if there was none:

<!-- sample: samples/Processes.cs missing -->
```csharp
Exception? missing = Catch.Run(() => Process.Run("no-such-program-anywhere"));
Check("a missing program: Win32Exception", missing is Win32Exception);
```

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The exception and its message stay in memory, about 10 KB. Use `TryRun` below inside [an object scope](#run-a-program-again-and-again).

</div>

Handle the `TimeoutException` of `RunAndCaptureText` in the same way.

To try programs again and again, put the `Catch.Run` in a method of its own, and call that method inside the scope:

```csharp no-sample
static int ExitCodeOf(Arena work, string program, string[] args)
{
    Arena.ObjectScope scope;
    // SAFETY: only a number leaves the block.
    unsafe { scope = work.OpenObjectScope(); }
    using (scope)
        return TryRun(program, args);
}

// The exit code, or -1 if the program couldn't start.
static int TryRun(string program, string[] args)
{
    Exception error = Catch.Run(
        () => Process.Run(program, args), out ProcessExitStatus status);
    return error == null ? status.ExitCode : -1;
}
```

<div class="fs-alt"></div>

```fsharp no-sample no-check reason="run by hand with SDK 0.27.0"
[<Safety "only a number leaves the block">]
let exitCodeOf (work: Arena) (program: string) (args: string[]) =
    arena work {
        match Catch.result (fun () -> Process.Run(program, args)) with
        | Ok status -> return status.ExitCode
        | Error _ -> return -1
    }
```

100 calls with a missing program left 0 bytes behind.
<span class="lang-text" data-lang="csharp">Keep the two methods apart: the lambda uses `program` and `args`, so its object is made at the start of
the method that has these parameters. In `ExitCodeOf` that would be before the scope opens. A lambda that uses no variable
from around it is worse: the compiler [keeps it for later calls](../memory/fix-objects-that-outlive-a-scope.html#a-lambda-that-captures-nothing-first-run-in-the-scope),
and if it was made inside a scope, the program crashes.</span>

If you give a name without a directory, such as `git`, the system searches for it. On Linux, macOS
and Android it looks next to your program, then in the current directory, then in each directory of
the `PATH` variable, as .NET does. On Windows the system function `CreateProcess` does the search.

<a id="keep-the-rest-of-the-program-going"></a>
<a id="async-and-other-fibers"></a>
<a id="async-methods"></a>

## Do other work while a program runs

Each of the calls that wait has an async form: `RunAsync`, `RunAndCaptureTextAsync`,
`WaitForExitAsync`, `WaitForExitStatusAsync` and `ReadAllTextAsync`. While you `await` one, your
other tasks go on. Here one task counts while a child sleeps for 300 milliseconds:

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

The sample checks that `ticks` is at least 5 at the end, so the counter really ran during the wait.

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** One `RunAsync` leaves about 6 KB, and an object scope can't stay open across an `await`. Instead, call [a function with an object scope](#run-a-program-again-and-again) in a fiber: `Task.Run(() => { ... })`, with the loop and the arena inside it. While it waits there, your other tasks go on.

</div>

Here `Task.Run` starts the counter on a [fiber](../../concepts/glossary.html#fiber): a small thread
that the program switches itself. All fibers of the main thread take turns on it, and one that waits
lets the others run. This is why the counter calls `Fiber.Sleep` and doesn't only loop.
[Use fibers](../concurrency/use-fibers.html) explains fibers.

You can pass a `CancellationToken` to the async forms. What happens when it is canceled differs:

| Method | When the token is canceled |
|---|---|
| `RunAsync` | the child is killed, and `Canceled` is true |
| `WaitForExitAsync` | only the waiting stops, with an `OperationCanceledException`. The child keeps running |

## Pipe one program into another

In a shell, `a | b` sends the output of `a` into `b`. To do the same, create a pipe and give one end
to each program. A pipe is a channel in the system: what is written into one end comes out of the
other. `Self(...)` in this example makes a `ProcessStartInfo` that starts the sample itself:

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

<div class="leak-note">

⚠️ **This leaks if it runs again and again.** The two `ProcessStartInfo`s, the handles and the result stay in memory. Put the whole example in [a function with an object scope](#run-a-program-again-and-again).

</div>

`SafeProcessHandle.Start` starts a program without creating a `Process` object. The child uses your
program's streams, or the handles you set.

**Dispose your own ends of the pipe**, as `write.Dispose()` does here. The second program sees the
end of its input only when every copy of the writing end is closed, and your program has one too.

To send a stream nowhere, use the handle from `File.OpenNullHandle()`.

## What's different from .NET

- Text is always UTF-8. There is no `StandardOutputEncoding`.
- On Linux, macOS and Android, wait for every child you start, with `WaitForExit`, `HasExited`,
  `ExitCode` or one of the `Run` methods. Until you do, the system keeps a small entry for a child
  that has ended (a *zombie*). .NET removes these entries by itself. They also go away when your
  program ends.
- `Kill(entireProcessTree: true)` kills only the child, not the programs that the child started.
- `ProcessStartInfo.Environment` isn't an `IDictionary<string, string?>`. It has the indexer, `Add`,
  `Remove`, `ContainsKey`, `TryGetValue` and `Count`.
- Not available: `UseShellExecute` (opening a document with its program), user names and passwords,
  the `Exited` and `OutputDataReceived` events, and `GetProcesses`.

## Limits

| System | Starting programs |
|---|---|
| Linux, macOS, Android, Windows | yes |
| .NET (`ZeroTarget=dotnet`) | yes |
| WebAssembly, DOS, UEFI, microcontrollers, the C64 | no: it throws `PlatformNotSupportedException` |

## How it works

Your program and the child are connected by up to three pipes:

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

| System | How the child is started |
|---|---|
| Linux, macOS, Android | with `fork` and `execve`. The child gets its three streams and none of your other open files |
| Windows | with `CreateProcessW`. The child gets only its three streams |
| .NET (`ZeroTarget=dotnet`) | with `posix_spawn`, because `fork` isn't safe when .NET's own threads are running |

When a fiber waits for a child on Linux, the system wakes it up. macOS has no such notice for a
child, so there the fiber checks every few milliseconds and sleeps in between.

## In the zero-csharp repository

This section is for people working on zero-csharp itself, not for SDK projects.

- The types live in `lib/Process.cs`, with `lib/ProcessNative.cs` underneath. `StreamReader`
  and `StreamWriter` are in `lib/TextStreams.cs`.
- `samples/Processes.cs` runs the examples with `Check` and `s_self`. Run it with
  `./run.sh Processes`. On Linux the fiber waits on a pidfd in `Fiber.Run`'s poll.
