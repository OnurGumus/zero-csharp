// Example: starting programs (lib/Process.cs): Process.Run and
// RunAndCaptureText, Process with its standard streams, pipes between
// programs, timeouts, signals and the async forms, as .NET 11 has them. The
// program it starts is itself: run with a first argument, it's the child,
// which echoes, exits with a code, writes to both streams, copies its input
// or sleeps. So it needs nothing installed and prints the same everywhere.
// Exit code = number of failed checks.
// Build: ./build.sh Processes

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace ProcessesSample;

public static class Program
{
    static int s_failures;
    static int s_sectionChecks;
    static int s_sectionFailures;

    static void Section(string section)
    {
        Out.Line($"{(s_sectionFailures == 0 ? "PASS" : "FAIL")} {section} ({s_sectionChecks} checks)");
        s_sectionChecks = 0;
        s_sectionFailures = 0;
    }

    static void Check(string name, bool ok)
    {
        s_sectionChecks++;
        if (!ok)
        {
            s_failures++;
            s_sectionFailures++;
            Out.Line($"  failed: {name}");
        }
    }

    static bool Unix => s_self.Length > 0 && s_self[0] == '/';

    // ---- the child ------------------------------------------------------------

    [DllImport("libc")] static unsafe extern nint write(int fd, byte* buffer, nuint count);

    static void Error(string text)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(text);
        unsafe
        {
            // SAFETY: the array's own bytes, of its length.
            fixed (byte* b = bytes)
                write(2, b, (nuint)bytes.Length);
        }
    }

    static int Child(string[] args)
    {
        switch (args[0])
        {
            case "echo": // the arguments after "echo", between bars
                for (int i = 1; i < args.Length; i++)
                    Out.Write(i == 1 ? args[i] : "|" + args[i]);
                Out.Line();
                return 0;
            case "exit":
                return int.Parse(args[1]);
            case "both": // lines to both streams, taking turns
                for (int i = 1; i <= 3; i++)
                {
                    Out.Line("out " + i.ToString());
                    Out.Flush();
                    Error("err " + i.ToString() + "\n");
                }
                return 0;
            case "big": // a lot to both: more than a pipe holds
                {
                    int count = int.Parse(args[1]);
                    string line = new string('x', 99) + "\n";
                    for (int i = 0; i < count; i += 100)
                    {
                        Out.Write(line);
                        Error(line);
                    }
                    return 0;
                }
            case "cat": // standard input to standard output, upper-cased
                {
                    Span<byte> buffer = stackalloc byte[512];
                    int n;
                    while ((n = In.Read(buffer)) > 0)
                    {
                        for (int i = 0; i < n; i++)
                            if (buffer[i] >= 'a' && buffer[i] <= 'z')
                                buffer[i] -= 32;
                        Out.WriteUtf8(buffer.Slice(0, n));
                    }
                    return 0;
                }
            case "env":
                Out.Line(Environment.GetEnvironmentVariable(args[1]) ?? "(unset)");
                return 0;
            case "pwd":
                Out.Line(Directory.GetCurrentDirectory());
                return 0;
            case "sleep":
                Fiber.Sleep(int.Parse(args[1]));
                return 0;
        }
        return 99;
    }

    // ---- the checks -----------------------------------------------------------

    static string s_self = "";

    static ProcessStartInfo Self(params string[] args) => new ProcessStartInfo(s_self, args);

    static void RunAndCapture()
    {
        // docs:capture
        // s_self is this program (Environment.ProcessPath): run with
        // "echo", it prints its other arguments between bars.
        ProcessTextOutput result =
            Process.RunAndCaptureText(s_self, new[] { "echo", "a b", "c" });
        Check("output", result.StandardOutput == "a b|c\n");
        Check("no errors", result.StandardError == "");
        Check("exit code 0", result.ExitStatus.ExitCode == 0);
        // docs:end
        Check("not canceled", !result.ExitStatus.Canceled && result.ExitStatus.Signal == null);
        Check("process id", result.ProcessId > 0);

        ProcessExitStatus status = Process.Run(s_self, new[] { "exit", "3" });
        Check("Run: exit code 3", status.ExitCode == 3 && !status.Canceled && status.Signal == null);

        ProcessTextOutput both = Process.RunAndCaptureText(s_self, new[] { "both" });
        Check("both streams: output", both.StandardOutput == "out 1\nout 2\nout 3\n");
        Check("both streams: errors", both.StandardError == "err 1\nerr 2\nerr 3\n");

        // 300 KB to each stream: read together, neither pipe fills and stalls the child.
        ProcessTextOutput big = Process.RunAndCaptureText(s_self, new[] { "big", "300000" });
        Check("300 KB out", big.StandardOutput.Length == 300000);
        Check("300 KB errors", big.StandardError.Length == 300000);

        var split = new ProcessStartInfo(s_self, "echo \"a b\" c\\\"d \"\"") { RedirectStandardOutput = true, RedirectStandardError = true };
        Check("Arguments split as a command line", Process.RunAndCaptureText(split).StandardOutput == "a b|c\"d|\n");

        Check("Run silent", Process.Run(s_self, new[] { "echo", "unseen" }, silent: true).ExitCode == 0);
        Section("Run and RunAndCaptureText");
    }

    static void Streams()
    {
        // docs:streams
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
        // docs:end
        Check("first line", first == "HELLO");
        Check("the rest", rest == "WORLD\n");
        Check("exit code", cat.HasExited && cat.ExitCode == 0);

        using Process lines = Process.Start(new ProcessStartInfo(s_self, new[] { "both" }) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        int outLines = 0, errLines = 0;
        bool tagged = true;
        foreach (ProcessOutputLine line in lines.ReadAllLines())
        {
            if (line.StandardError) errLines++; else outLines++;
            tagged &= line.Content.StartsWith(line.StandardError ? "err " : "out ");
        }
        Check("ReadAllLines: three of each", outLines == 3 && errLines == 3);
        Check("ReadAllLines: each from its stream", tagged);
        Check("WaitForExitStatus", lines.WaitForExitStatus().ExitCode == 0);

        using Process text = Process.Start(new ProcessStartInfo(s_self, new[] { "both" }) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        (string output, string errors) = text.ReadAllText();
        Check("ReadAllText", output == "out 1\nout 2\nout 3\n" && errors == "err 1\nerr 2\nerr 3\n");
        text.WaitForExit();

        using Process plain = Process.Start(s_self, new[] { "exit", "0" });
        Exception? notRedirected = Catch.Run(() => { _ = plain.StandardOutput; });
        Check("StandardOutput not redirected throws", notRedirected is InvalidOperationException);
        plain.WaitForExit();
        Section("Standard streams");
    }

    static void Environments()
    {
        var start = Self("env", "ZERO_PROCESS_TEST");
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.Environment["ZERO_PROCESS_TEST"] = "hello";
        Check("variable set", Process.RunAndCaptureText(start).StandardOutput == "hello\n");
        start.Environment.Remove("ZERO_PROCESS_TEST");
        Check("variable removed", Process.RunAndCaptureText(start).StandardOutput == "(unset)\n");
        Check("PATH inherited", start.Environment.ContainsKey("PATH") || start.Environment.ContainsKey("Path"));

        string here = Directory.GetCurrentDirectory();
        string parent = Path.GetDirectoryName(here)!;
        if (parent.Length == 0)
            parent = here;
        var pwd = Self("pwd");
        pwd.RedirectStandardOutput = true;
        pwd.RedirectStandardError = true;
        pwd.WorkingDirectory = parent;
        Check("WorkingDirectory", Process.RunAndCaptureText(pwd).StandardOutput == parent + "\n");

        // A relative program path means relative to this program's directory,
        // not to the child's WorkingDirectory (Unix: Windows' CreateProcess
        // has rules of its own).
        bool relativeOk = true;
        if (Unix && s_self.StartsWith(here + "/"))
        {
            var relative = new ProcessStartInfo("./" + s_self.Substring(here.Length + 1), new[] { "pwd" })
            {
                WorkingDirectory = parent,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            relativeOk = Process.RunAndCaptureText(relative).StandardOutput == parent + "\n";
        }
        Check("a relative path is this program's, not WorkingDirectory's", relativeOk);

        // docs:missing
        Exception? missing = Catch.Run(() => Process.Run("no-such-program-anywhere"));
        Check("a missing program: Win32Exception", missing is Win32Exception);
        // docs:end
        // 2 everywhere, as on .NET: ENOENT, and on Windows CreateProcessW's
        // ERROR_FILE_NOT_FOUND.
        Check("a missing program: error 2", missing is Win32Exception { NativeErrorCode: 2 });
        // A file that isn't a program: .NET's errors are the system's, so
        // on Windows CreateProcessW's ERROR_BAD_EXE_FORMAT (193; Windows on
        // arm64 says ERROR_EXE_MACHINE_TYPE_MISMATCH, 216), neither an errno,
        // and elsewhere EACCES (13): it can't be run.
        // In the working directory: the program's own may be read-only
        // (Android's container runs it from a read-only mount).
        string notProgram = Path.Combine(Directory.GetCurrentDirectory(), "Processes-not-a-program.exe");
        File.WriteAllText(notProgram, "not a program");
        Exception? bad = Catch.Run(() => Process.Run(notProgram));
        File.Delete(notProgram);
        bool systemError = OperatingSystem.IsWindows()
            ? bad is Win32Exception { NativeErrorCode: 193 or 216 } windowsBad
#if !ZERO_DOTNET_BCL // .NET's own Process words it as the system does
                && bad.Message.EndsWith("Windows error " + windowsBad.NativeErrorCode.ToString())
#endif
            : bad is Win32Exception { NativeErrorCode: 13 };
        Check("not a program: the system's error", systemError);
        if (!systemError)
            Console.WriteLine("    failed: details: error: "
                + (bad is Win32Exception w ? w.NativeErrorCode.ToString() + ", " : "")
                + (bad == null ? "none" : bad.Message));
        Section("Environment and working directory");
    }

    static void Ending()
    {
        // docs:timeout
        ProcessExitStatus slow = Process.Run(s_self, new[] { "sleep", "10000" },
            timeout: TimeSpan.FromMilliseconds(200));
        Check("killed after the timeout", slow.Canceled);
        // docs:end
        Check("Unix: by SIGKILL", !Unix || slow.Signal == PosixSignal.SIGKILL && slow.ExitCode == 137);

        Exception? timedOut = Catch.Run(() => Process.RunAndCaptureText(s_self, new[] { "sleep", "10000" }, TimeSpan.FromMilliseconds(200)));
        Check("RunAndCaptureText: TimeoutException", timedOut is TimeoutException);

        using Process sleeper = Process.Start(s_self, new[] { "sleep", "10000" });
        Check("still running", !sleeper.TryWaitForExitStatus(TimeSpan.FromMilliseconds(50), out _) && !sleeper.HasExited);
        sleeper.Kill();
        ProcessExitStatus killed = sleeper.WaitForExitStatus();
        Check("Kill: not canceled", !killed.Canceled);
        Check("Kill: Unix SIGKILL", !Unix || killed.Signal == PosixSignal.SIGKILL);

        if (Unix)
        {
            using SafeProcessHandle term = SafeProcessHandle.Start(Self("sleep", "10000"));
            Check("Signal sent", term.Signal(PosixSignal.SIGTERM));
            ProcessExitStatus termed = term.WaitForExit();
            Check("SIGTERM reported", termed.Signal == PosixSignal.SIGTERM && termed.ExitCode == 143);
            Check("Signal after the end: false", !term.Signal(PosixSignal.SIGTERM));
        }
        else
        {
            for (int i = 0; i < 3; i++)
                Check("Signal (Unix only)", true);
        }

        ProcessExitStatus day = Process.Run(s_self, new[] { "exit", "0" }, timeout: TimeSpan.FromDays(1));
        Check("a long timeout waits", day.ExitCode == 0 && !day.Canceled);
        Exception? tooLong = Catch.Run(() => Process.Run(s_self, new[] { "exit", "0" }, timeout: TimeSpan.MaxValue));
        Check("a timeout over int.MaxValue ms throws", tooLong is ArgumentOutOfRangeException);

        using SafeProcessHandle handle = SafeProcessHandle.Start(Self("sleep", "10000"));
        ProcessExitStatus orKill = handle.WaitForExitOrKillOnTimeout(TimeSpan.FromMilliseconds(100));
        Check("WaitForExitOrKillOnTimeout", orKill.Canceled);

        // One thread waits for the end while another asks whether it has
        // come, as .NET allows: both get the code. (On Windows the asking
        // thread closed the process's handle under the waiting one's poll,
        // which then wrote through a null pointer.)
        int agreed = 0;
        for (int round = 0; round < 10; round++)
        {
            using Process quick = Process.Start(s_self, new[] { "exit", "7" });
            var watch = new Watch { Child = quick };
            Parallel.For(0, 2, watch, static (w, i) =>
            {
                if (i == 0)
                {
                    w.Child.WaitForExit();
                    w.Waited = w.Child.ExitCode;
                }
                else
                {
                    while (!w.Child.HasExited) { }
                    w.Asked = w.Child.ExitCode;
                }
            });
            if (watch.Waited == 7 && watch.Asked == 7)
                agreed++;
        }
        Check("waited for and asked about by two threads", agreed == 10);
        Section("Timeouts, Kill and signals");
    }

    sealed class Watch
    {
        public Process Child = null!;
        public int Waited, Asked;
    }

    static void Pipes()
    {
        // docs:pipe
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
        // docs:end
        Check("one program into another", piped.StandardOutput == "PIPED|TEXT\n");

        SafeFileHandle nothing = File.OpenNullHandle();
        var quiet = Self("echo", "gone");
        quiet.StandardOutputHandle = nothing;
        Check("output to the null device", Process.Run(quiet).ExitCode == 0);
        nothing.Dispose();

        int pid = Process.StartAndForget(s_self, new[] { "exit", "0" });
        Check("StartAndForget gives an id", pid > 0);
        Section("Pipes between programs");
    }

    static async Task Async()
    {
        // docs:async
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
        // docs:end
        Check("RunAsync", status.ExitCode == 0 && !status.Canceled);
        Check("other fibers ran meanwhile", ticks >= 5);

        ProcessTextOutput captured = await Process.RunAndCaptureTextAsync(s_self, new[] { "echo", "async" });
        Check("RunAndCaptureTextAsync", captured.StandardOutput == "async\n");

        // 1 MB in while another fiber reads it back out: the writer waits
        // for room in the pipe without stopping the reader.
        using Process cat = Process.Start(new ProcessStartInfo(s_self, new[] { "cat" })
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        })!;
        string line = new string('a', 1023) + "\n";
        Task writer = Task.Run(() =>
        {
            for (int i = 0; i < 1024; i++)
                cat.StandardInput.Write(line);
            cat.StandardInput.Close();
        });
        string echoed = cat.StandardOutput.ReadToEnd();
        await writer;
        cat.WaitForExit();
        Check("1 MB through a child both ways", echoed.Length == 1024 * 1024 && echoed[0] == 'A');

        // A fiber waiting while another finds the program ended (HasExited
        // reaps it): both see its real exit code.
        using Process three = Process.Start(s_self, new[] { "exit", "3" });
        Task<ProcessExitStatus> waiting = three.WaitForExitStatusAsync();
        while (!three.HasExited)
            Fiber.Sleep(5);
        Check("a waiter keeps the real exit code", (await waiting).ExitCode == 3 && three.ExitCode == 3);

        using var cancel = new CancellationTokenSource(200);
        ProcessExitStatus canceled = await Process.RunAsync(s_self, new[] { "sleep", "10000" }, cancellationToken: cancel.Token);
        Check("RunAsync killed when canceled", canceled.Canceled);

        using Process sleeper = Process.Start(s_self, new[] { "sleep", "10000" });
        using var stop = new CancellationTokenSource(100);
        Exception? waitCanceled = await Catch.RunAsync(() => sleeper.WaitForExitAsync(stop.Token));
        Check("WaitForExitAsync canceled", waitCanceled is OperationCanceledException);
        Check("... without killing it", !sleeper.HasExited);
        sleeper.Kill();
        await sleeper.WaitForExitAsync();
        Check("WaitForExitAsync", sleeper.HasExited);
        Section("Async");
    }

    static async Task<int> Main(string[] args)
    {
        if (args.Length > 0)
            return Child(args);
        s_self = Environment.ProcessPath ?? "";
#if ZERO_DOTNET
        // On .NET, dotnet/test.sh runs the .dll with the dotnet host: the
        // child is the apphost the build puts next to it.
        string dll = System.Reflection.Assembly.GetEntryAssembly()!.Location;
        if (dll.EndsWith(".dll"))
            s_self = dll.Substring(0, dll.Length - 4);
#endif
        Check("ProcessPath", s_self.Length > 0);
        RunAndCapture();
        Streams();
        Environments();
        Ending();
        Pipes();
        await Async();
        Out.Line(s_failures == 0 ? "all passed" : $"{s_failures} failed");
        return s_failures;
    }
}
