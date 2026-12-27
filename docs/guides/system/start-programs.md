---
title: Start programs
index: 6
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

In a native Zero program, each call makes objects that stay in memory. For example,
running `git --version` once on a Mac with SDK 0.27.0 left about 33 KB for
`RunAndCaptureText` and 6 KB for `Run`. In a loop that adds up.

**With a native SDK build newer than 0.27.0**, open a [temporary scope](../../memory/temporary/temporary-scopes.html)
for each child. Print its output while the scope is open and return the exit code.
The result, its strings and the buffers are freed together when the function returns.
SDK 0.27.0 stops at these calls with `ZERO036`.

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.cs capture -->
```csharp
static int ShowOutput(string program, string[] args)
{
    using var scope = Temporary.Open();
    var result = Process.RunAndCaptureText(program, args);
    Console.Write(result.StandardOutput);
    Console.Write(result.StandardError);
    return result.ExitStatus.ExitCode;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.fs capture -->
```fsharp no-check reason="the temporary_processes SDK test builds and runs it"
let showOutput (program: string) (args: string[]) =
    use scope = Temporary.Open()
    let result = Process.RunAndCaptureText(program, args)
    Console.Write(result.StandardOutput)
    Console.Write(result.StandardError)
    result.ExitStatus.ExitCode
```

For example, call this function with `"git"` and an array containing `"--version"`.
If you need only the exit code, discard both output streams.

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.cs run -->
```csharp
static int RunOnce(string program, string[] args)
{
    using var scope = Temporary.Open();
    return Process.Run(program, args, silent: true).ExitCode;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.fs run -->
```fsharp no-check reason="the temporary_processes SDK test builds and runs it"
let runOnce (program: string) (args: string[]) =
    use scope = Temporary.Open()
    Process.Run(program, args, true).ExitCode
```

You can reuse a string array across calls. A custom sequence could run your own
code while the arguments are read, so the SDK refuses it. Create any
`ProcessStartInfo`, streams and handles inside the scope. If you need the text
afterwards, [return a copy](../../memory/temporary/temporary-scopes.html#return-a-string).
Each copy takes space in the caller.

The examples below that use `Temporary.Open()` need the same newer SDK.
If the program may be missing, [handle the error inside the scope](#when-a-program-cant-start).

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

For example, run the sample with the arguments `"sleep"` and `"10000"`. It tries
to sleep for ten seconds. This function stops it after 200 milliseconds and returns
`true`.

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.cs timeout -->
```csharp
static bool TimedOut(string program, string[] args)
{
    using var scope = Temporary.Open();
    var slow = Process.Run(program, args,
        timeout: TimeSpan.FromMilliseconds(200));
    return slow.Canceled;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.fs timeout -->
```fsharp no-check reason="the temporary_processes SDK test builds and runs it"
let timedOut (program: string) (args: string[]) =
    use scope = Temporary.Open()
    let limit = Nullable(TimeSpan.FromMilliseconds(200L))
    Process.Run(program, args, false, limit).Canceled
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

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.cs streams -->
```csharp
static int Talk(string program)
{
    using var scope = Temporary.Open();
    var start = new ProcessStartInfo(program, new[] { "cat" })
    {
        RedirectStandardInput = true,
        RedirectStandardOutput = true
    };
    using Process cat = Process.Start(start)!;
    cat.StandardInput.WriteLine("hello");
    cat.StandardInput.Write("world\n");
    cat.StandardInput.Close();
    Console.WriteLine(cat.StandardOutput.ReadLine());
    Console.Write(cat.StandardOutput.ReadToEnd());
    cat.WaitForExit();
    return cat.ExitCode;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.fs streams -->
```fsharp no-check reason="the temporary_processes SDK test builds and runs it"
let talk (program: string) =
    use scope = Temporary.Open()
    let start = ProcessStartInfo(program, [| "cat" |])
    start.RedirectStandardInput <- true
    start.RedirectStandardOutput <- true
    use cat = Process.Start(start)
    cat.StandardInput.WriteLine("hello")
    cat.StandardInput.Write("world\n")
    cat.StandardInput.Close()
    Console.WriteLine(cat.StandardOutput.ReadLine())
    Console.Write(cat.StandardOutput.ReadToEnd())
    cat.WaitForExit()
    cat.ExitCode
```

Pass the path of the `Processes` sample as `program`. Its `cat` command prints
`HELLO` and `WORLD` on separate lines. The child is disposed before the scope
frees the streams and text.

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

For example, pass `"git"` and an array containing `"fetch"` and `"--verbose"`.
This function prints each line as it arrives and marks lines from standard error.
The scope keeps all the lines until the function returns, so allow room for the
complete output.

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.cs lines -->
```csharp
static int ShowLines(string program, string[] args)
{
    using var scope = Temporary.Open();
    var info = new ProcessStartInfo(program, args)
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true
    };
    using Process child = Process.Start(info)!;
    foreach (ProcessOutputLine line in child.ReadAllLines())
        Console.WriteLine(line.StandardError ? "error: " + line.Content
                                             : line.Content);
    child.WaitForExit();
    return child.ExitCode;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.fs lines -->
```fsharp no-check reason="the temporary_processes SDK test builds and runs it"
let showLines (program: string) (args: string[]) =
    use scope = Temporary.Open()
    let info = ProcessStartInfo(program, args)
    info.RedirectStandardOutput <- true
    info.RedirectStandardError <- true
    use child = Process.Start(info)
    for line in child.ReadAllLines() do
        if line.StandardError then Console.Write("error: ")
        Console.WriteLine(line.Content)
    child.WaitForExit()
    child.ExitCode
```

`Process.RunAndCaptureText` reads both streams for you, so it is safe too.

## Environment and working directory

A child gets a copy of your program's environment variables and starts in your current directory.
Create the `ProcessStartInfo` inside the scope so the copy of the environment
is freed with the result.

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.cs environment -->
```csharp
static int WithName(string program, string[] args, string directory)
{
    using var scope = Temporary.Open();
    var info = new ProcessStartInfo(program, args)
    {
        WorkingDirectory = directory,
        RedirectStandardOutput = true,
        RedirectStandardError = true
    };
    info.Environment["NAME"] = "Ada";
    info.Environment.Remove("HOME");
    var result = Process.RunAndCaptureText(info);
    Console.Write(result.StandardOutput);
    return result.ExitStatus.ExitCode;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.fs environment -->
```fsharp no-check reason="the temporary_processes SDK test builds and runs it"
let withName (program: string) (args: string[]) (directory: string) =
    use scope = Temporary.Open()
    let info = ProcessStartInfo(program, args)
    info.WorkingDirectory <- directory
    info.RedirectStandardOutput <- true
    info.RedirectStandardError <- true
    info.Environment["NAME"] <- "Ada"
    info.Environment.Remove("HOME") |> ignore
    let result = Process.RunAndCaptureText(info)
    Console.Write(result.StandardOutput)
    result.ExitStatus.ExitCode
```

On a Unix system, pass `"sh"` as the program, `"-c"` and `"echo $NAME; pwd"` as
the two arguments, and `"/"` as the directory. The child prints

```text
Ada
/
```

Your own program's variables and directory don't change.

## When a program can't start

If there is no such program, starting it throws a `Win32Exception`, on every system. The message
begins like this:

```text
An error occurred trying to start process 'no-such-program' with working directory
```

If you need the message, [catch the exception](../../errors/recover-from-errors.html)
outside the temporary scope. If you only need to know whether the program
started, call `Catch.Run` inside the scope and check the result before it closes.

This function **runs** the program without arguments. It returns `false` if
the call throws. A child that starts and exits with a nonzero code still counts
as having started.

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.cs missing -->
```csharp
static bool CanStart(string program)
{
    using var scope = Temporary.Open();
    return TryStart(program);
}

static bool TryStart(string program)
{
    return Catch.Run(() => Process.Run(program)) == null;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.fs missing -->
```fsharp no-check reason="the temporary_processes SDK test builds and runs it"
let tryStart (program: string) =
    let error = Catch.Run(Action(fun () -> Process.Run(program) |> ignore))
    match error with null -> true | _ -> false

let canStart (program: string) =
    use scope = Temporary.Open()
    tryStart program
```

Keep the two functions separate. The helper makes the callback that captures
`program` after the scope has opened. When the outer function returns, it frees
the callback and any exception and message together. You can handle a
`TimeoutException` from `RunAndCaptureText` the same way.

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

One `RunAsync` left about 6 KB in the native SDK 0.27.0 example. A temporary scope
cannot cross an `await`. For repeated runs, start **one task for the batch** and
call [the synchronous helper](#run-a-program-again-and-again) once per child.
Each call opens and closes its own scope on the worker. The loop stops at the first
nonzero exit code. Import `System.Threading.Tasks` for `Task`.

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.cs batch -->
```csharp
static Task StartBatch(string program, string[] args, int count)
{
    return Task.Run(() =>
    {
        for (int i = 0; i < count; i++)
            if (RunOnce(program, args) != 0) break;
    });
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.fs batch -->
```fsharp no-check reason="the temporary_processes SDK test builds and runs it"
let startBatch (program: string) (args: string[]) count =
    Task.Run(Action(fun () ->
        let mutable i = 0
        while i < count && runOnce program args = 0 do
            i <- i + 1))
```

Wait for the returned task outside the scope. The task and its callback live
outside it too, so creating a new task for every child would still use more memory.

In the first example, `Task.Run` starts the counter on a [fiber](../../reference/glossary.html#fiber): a small thread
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
other. Import `Microsoft.Win32.SafeHandles` for the two handle types.

Pass the path of the `Processes` sample as `program`. The first child prints
`pipe`. The second reads it and prints `PIPE`. The function waits for both
children and returns the second child's exit code.

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.cs pipe -->
```csharp
static int Pipe(string program)
{
    using var scope = Temporary.Open();
    SafeFileHandle.CreateAnonymousPipe(out var read, out var write);
    var producer = new ProcessStartInfo(program, new[] { "echo", "pipe" });
    producer.StandardOutputHandle = write;
    var consumer = new ProcessStartInfo(program, new[] { "cat" });
    consumer.StandardInputHandle = read;
    consumer.RedirectStandardOutput = true;
    consumer.RedirectStandardError = true;
    using var first = SafeProcessHandle.Start(producer);
    write.Dispose();
    var result = Process.RunAndCaptureText(consumer);
    read.Dispose();
    first.WaitForExit();
    Console.Write(result.StandardOutput);
    return result.ExitStatus.ExitCode;
}
```

<div class="fs-alt"></div>

<!-- sample: sdk/test/fixtures/temporaryprocesses/Program.fs pipe -->
```fsharp no-check reason="the temporary_processes SDK test builds and runs it"
let pipe (program: string) =
    use scope = Temporary.Open()
    let mutable read: SafeFileHandle = null
    let mutable write: SafeFileHandle = null
    SafeFileHandle.CreateAnonymousPipe(&read, &write, false, false)
    let producer = ProcessStartInfo(program, [| "echo"; "pipe" |])
    producer.StandardOutputHandle <- write
    let consumer = ProcessStartInfo(program, [| "cat" |])
    consumer.StandardInputHandle <- read
    consumer.RedirectStandardOutput <- true
    consumer.RedirectStandardError <- true
    use first = SafeProcessHandle.Start(producer)
    write.Dispose()
    let result = Process.RunAndCaptureText(consumer)
    read.Dispose()
    first.WaitForExit() |> ignore
    Console.Write(result.StandardOutput)
    result.ExitStatus.ExitCode
```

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
- The C# and F# examples with temporary scopes are in `sdk/test/fixtures/temporaryprocesses/`.
  Run them with `sdk/test/run.sh temporary_processes` or `sdk/test/linux.sh temporary_processes`.
