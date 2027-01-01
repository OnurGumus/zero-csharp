// Test: two threads print at once. Each line comes out whole, whatever its
// length, and nothing a thread printed is lost. The threads used to share one
// buffer and its length: lines mixed, and a long one ran past the buffer's
// end. What the threads print goes to CONSOLET.TMP and CONSOLEE.TMP (standard
// error), which the test then reads. (Linux and macOS: it needs dup2.) Nor is
// anything lost or repeated when a signal handler prints in the middle of a
// line. Exit code = number of failed checks.
// Build: ./build.sh ConsoleThreads

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ConsoleThreadsSample;

public static class Program
{
    [DllImport("libc")] static unsafe extern int dup(int fd);
    [DllImport("libc")] static unsafe extern int dup2(int from, int to);
    [DllImport("libc")] static unsafe extern int close(int fd);

    const string Name = "CONSOLET.TMP", ErrorName = "CONSOLEE.TMP";
    const int Lines = 2000;

    static int s_failures;

    static void Check(string name, bool ok)
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}");
        if (!ok)
            s_failures++;
    }

    // Lines of one letter, a number between two of its runs, and in the end
    // a line with no newline and no Flush: it's written when the work is done.
    static void Print(char letter, int length)
    {
        string half = new string(letter, length / 2);
        for (int i = 0; i < Lines; i++)
            Console.WriteLine($"{half}{i % 10}{half}");
        Out.Write(half);
        Out.Write("*\n");
    }

    static bool Whole(ReadOnlySpan<byte> line, int length)
    {
        int half = length / 2;
        bool last = line.Length == half + 1 && line[half] == '*';
        if (!last && line.Length != 2 * half + 1)
            return false;
        for (int i = 0; i < line.Length; i++)
            if (i != half && line[i] != line[0])
                return false;
        return (line[0] | 0x20) is (byte)'a' or (byte)'b' && (last || line[half] is >= (byte)'0' and <= (byte)'9');
    }

    static void TwoThreads(string name, int length)
    {
        int whole = 0, all = 0;
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            Out.Flush();
            int console = Redirect(1, Name);
            Task other = Task.RunOnThread(() => Print('b', length));
            Print('a', length);
            other.Wait();
            Out.Flush();
            ReadOnlySpan<byte> text = Back(1, console, Name);
            for (int end; (end = text.IndexOf((byte)'\n')) >= 0; text = text.Slice(end + 1))
            {
                all++;
                if (Whole(text.Slice(0, end), length))
                    whole++;
            }
            if (all != 2 * (Lines + 1) || whole != all || text.Length != 0)
                Console.WriteLine($"  {whole} of {all} lines are whole, {text.Length} bytes after the last");
            Check(name, all == 2 * (Lines + 1) && whole == all && text.Length == 0);
        }
        else
            Check(name, true); // no dup2
    }

    // Standard output or error to a file; gives what Back needs.
    static int Redirect(int fd, string name)
    {
        unsafe
        {
            // SAFETY: numbers only; Back puts fd back.
            int was = dup(fd), file = open(name);
            dup2(file, fd);
            close(file);
            return was;
        }
    }

    static ReadOnlySpan<byte> Back(int fd, int was, string name)
    {
        // SAFETY: as in Redirect.
        unsafe { dup2(was, fd); close(was); }
        ReadOnlySpan<byte> text = File.ReadAllBytes(name);
        File.Delete(name);
        return text;
    }

    // Lines in capitals to standard error, the others to standard output.
    static void PrintBoth(char letter)
    {
        string half = new string(letter, 10), error = new string((char)(letter - 32), 10);
        for (int i = 0; i < Lines; i++)
        {
            Console.Error.WriteLine($"{error}{i % 10}{error}");
            Console.WriteLine($"{half}{i % 10}{half}");
        }
    }

    static bool AllWhole(ReadOnlySpan<byte> text, bool capitals)
    {
        int lines = 0;
        for (int end; (end = text.IndexOf((byte)'\n')) >= 0; text = text.Slice(end + 1), lines++)
            if (!Whole(text.Slice(0, end), 20) || (text[0] < 'a') != capitals)
                return false;
        return lines == 2 * Lines && text.Length == 0;
    }

    static void StandardError()
    {
        bool ok = true;
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            Out.Flush();
            int console = Redirect(1, Name), error = Redirect(2, ErrorName);
            Task other = Task.RunOnThread(() => PrintBoth('b'));
            PrintBoth('a');
            other.Wait();
            ok = AllWhole(Back(2, error, ErrorName), capitals: true);
            ok &= AllWhole(Back(1, console, Name), capitals: false);
        }
        Check("standard error from two threads", ok);
    }

#if !ZERO_DOTNET // .NET can't run C# in a signal handler
    [DllImport("libc")] static unsafe extern nint signal(int number, nint handler);
    [DllImport("libc")] static unsafe extern int setitimer(int which, long* value, long* old);

    static int s_signals;

    [UnmanagedCallersOnly]
    static void Alarm(int number)
    {
        s_signals++;
        Out.Line("ss");
    }
#endif

    // A handler prints every 50 microseconds, whatever this thread was doing:
    // its text may come inside a line, but each byte comes once.
    static void Signals()
    {
        bool ok = true;
#if !ZERO_DOTNET
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            Out.Flush();
            int console = Redirect(1, Name);
            const int Alarms = 14; // SIGALRM
            long lines = 0;
            unsafe
            {
                // SAFETY: two timevals (seconds, microseconds), used during the call.
                long* every = stackalloc long[4] { 0, 50, 0, 50 };
                long* never = stackalloc long[4] { 0, 0, 0, 0 };
                signal(Alarms, (nint)(delegate* unmanaged<int, void>)&Alarm);
                setitimer(0, every, null);
                for (; System.Threading.Volatile.Read(ref s_signals) < 2000 && lines < 3_000_000; lines++)
                    Out.Line("aaaaaaaaaaaaaaaaaaaa");
                setitimer(0, never, null);
                signal(Alarms, 1); // SIG_IGN
            }
            Out.Flush();
            long a = 0, s = 0, ends = 0;
            foreach (byte b in Back(1, console, Name))
            {
                if (b == 'a') a++;
                else if (b == 's') s++;
                else if (b == '\n') ends++;
            }
            ok = a == 20 * lines && s == 2 * s_signals && ends == lines + s_signals && s_signals > 0;
            if (!ok)
                Console.WriteLine($"  {lines} lines and {s_signals} signals: {a} a, {s} s, {ends} line ends");
        }
#endif
        Check("a signal handler prints too", ok);
    }

    // A new empty file, as a descriptor: creat's arguments are the same everywhere.
    [DllImport("libc")] static unsafe extern int creat(byte* path, int mode);
    static int open(string name)
    {
        Span<byte> path = stackalloc byte[32];
        path.Clear();
        for (int i = 0; i < name.Length; i++)
            path[i] = (byte)name[i];
        unsafe
        {
            fixed (byte* p = path)
                return creat(p, 0x1A4); // SAFETY: ends in a zero; rw-r--r--
        }
    }

    // What a thread holds (Out.Write) comes before what the work it gives out
    // prints, and that before what it prints next. In tests/expected.
    static void Order()
    {
        Out.Write("1 before, ");
        Task.RunOnThread(() => Out.Write("2 in the work, ")).Wait();
        Out.Write("3 after, ");
        Task.RunOnThread(() => Out.Write("4 in more, ")).Wait();
        Out.Line("5 after");
    }

    public static int Main()
    {
        Order();
        TwoThreads("short lines", 20);
        TwoThreads("lines longer than the first buffer", 1000);
        TwoThreads("lines of 5000 characters", 5000);
        StandardError();
        Signals();
        Out.Write("Held back until the program ends.\n");
        return s_failures;
    }
}
