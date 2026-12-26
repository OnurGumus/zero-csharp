#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

static class Program
{
    // docs:capture
    static int ShowOutput(string program, string[] args)
    {
        using var scope = Temporary.Open();
        var result = Process.RunAndCaptureText(program, args);
        Console.Write(result.StandardOutput);
        Console.Write(result.StandardError);
        return result.ExitStatus.ExitCode;
    }
    // docs:end

    // docs:run
    static int RunOnce(string program, string[] args)
    {
        using var scope = Temporary.Open();
        return Process.Run(program, args, silent: true).ExitCode;
    }
    // docs:end

    // docs:timeout
    static bool TimedOut(string program, string[] args)
    {
        using var scope = Temporary.Open();
        var slow = Process.Run(program, args,
            timeout: TimeSpan.FromMilliseconds(200));
        return slow.Canceled;
    }
    // docs:end

    // docs:streams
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
    // docs:end

    // docs:lines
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
    // docs:end

    // docs:environment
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
    // docs:end

    // docs:missing
    static bool CanStart(string program)
    {
        using var scope = Temporary.Open();
        return TryStart(program);
    }

    static bool TryStart(string program)
    {
        return Catch.Run(() => Process.Run(program)) == null;
    }
    // docs:end

    // docs:pipe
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
    // docs:end

    // docs:batch
    static Task StartBatch(string program, string[] args, int count)
    {
        return Task.Run(() =>
        {
            for (int i = 0; i < count; i++)
                if (RunOnce(program, args) != 0) break;
        });
    }
    // docs:end

#if REJECT
    static string? saved;

    static void BadSave(string program)
    {
        using var scope = Temporary.Open();
        saved = Process.RunAndCaptureText(program).StandardOutput;
    }

    static ProcessExitStatus BadReturn(string program)
    {
        using var scope = Temporary.Open();
        return Process.Run(program);
    }

    static void BadArguments(string program, System.Collections.Generic.IEnumerable<string> args)
    {
        using var scope = Temporary.Open();
        Process.Run(program, args);
    }

    static void BadInfo(ProcessStartInfo info)
    {
        using var scope = Temporary.Open();
        Process.RunAndCaptureText(info);
    }

    static void BadOuter(ProcessStartInfo info, string path)
    {
        using var scope = Temporary.Open();
        info.WorkingDirectory = path.Trim();
    }

    static void BadLine(string program, string[] args)
    {
        using var scope = Temporary.Open();
        var info = new ProcessStartInfo(program, args) { RedirectStandardOutput = true };
        using Process child = Process.Start(info)!;
        foreach (var line in child.ReadAllLines()) saved = line.Content;
    }

    static void BadInput(Process child)
    {
        using var scope = Temporary.Open();
        child.StandardInput.Write("text");
    }

    static void BadHandle(string program, string[] args, SafeFileHandle handle)
    {
        using var scope = Temporary.Open();
        var info = new ProcessStartInfo(program, args);
        info.StandardInputHandle = handle;
    }

    static void BadAsync(string program, System.Threading.CancellationToken token)
    {
        using var scope = Temporary.Open();
        Process.RunAsync(program, cancellationToken: token);
    }

    static SafeFileHandle BadPipe()
    {
        using var scope = Temporary.Open();
        SafeFileHandle.CreateAnonymousPipe(out var read, out var write);
        return read;
    }

    static void BadAlias()
    {
        using var scope = Temporary.Open();
        SafeFileHandle handle;
        SafeFileHandle.CreateAnonymousPipe(out handle, out handle);
    }
#endif

    static int Child(string[] args)
    {
        switch (args[0])
        {
            case "echo": Console.WriteLine(args[1]); return 0;
            case "cat":
                string? line;
                while ((line = Console.ReadLine()) != null)
                    Console.WriteLine(line.ToUpperInvariant());
                return 0;
            case "env":
                Console.WriteLine(Environment.GetEnvironmentVariable("NAME"));
                return Environment.GetEnvironmentVariable("HOME") == null ? 0 : 1;
            case "fail": Console.Error.WriteLine("problem"); return 7;
            case "sleep": Fiber.Sleep(10000); return 0;
            default: return 99;
        }
    }

    static int Main(string[] args)
    {
        if (args.Length != 0) return Child(args);
        string self = Environment.ProcessPath!;
        string dir = Directory.GetCurrentDirectory();
        string[] echo = { "echo", "a b" }, fail = { "fail" }, env = { "env" };
        string[] sleep = { "sleep" };
        StartBatch(self, echo, 2).Wait();
        long before = 0;
        for (int i = 0; i < 5; i++)
        {
            if (ShowOutput(self, echo) != 0) return 1;
            if (RunOnce(self, fail) != 7) return 2;
            if (!TimedOut(self, sleep)) return 3;
            if (Talk(self) != 0) return 4;
            if (ShowLines(self, fail) != 7) return 5;
            if (WithName(self, env, dir) != 0) return 6;
            if (CanStart("zero-no-such-program-anywhere")) return 7;
            if (Pipe(self) != 0) return 8;
            if (i == 0) before = GC.GetTotalAllocatedBytes();
            if (GC.GetTotalAllocatedBytes() != before) return 9;
        }
        return 0;
    }
}
