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
    [DllImport("libc")] static unsafe extern int siginterrupt(int number, int on);
    [DllImport("libc")] static unsafe extern int pipe(int* fds);
    [DllImport("libc")] static unsafe extern nint read(int fd, void* buffer, nuint count);
    [DllImport("libc")] static unsafe extern int pthread_sigmask(int how, long* set, long* old);

    const int Signaled = 2000;
    static int s_signals; // only Main's thread changes it: see Mask

    // The timer's signal goes to any thread of the process that doesn't block
    // it. Main blocks it before it starts one, which each inherits, and lets
    // it through only for itself, from Alarm to Calm. So the handler runs
    // inside what Main does, and is done when Main goes on.
    static void Mask(bool block)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            unsafe
            {
                // SAFETY: as long as the longest sigset_t (glibc's, 128
                // bytes), used during the call. A signal's bit is its number - 1.
                long* set = stackalloc long[16];
                for (int i = 0; i < 16; i++)
                    set[i] = 0;
                set[0] = 1L << (Alarms - 1);
                // SIG_BLOCK and SIG_UNBLOCK: 0 and 1, and 1 and 2 on macOS.
                pthread_sigmask((block ? 0 : 1) + (OperatingSystem.IsMacOS() ? 1 : 0), set, null);
            }
    }

    // The handlers end it themselves: where a write is slow, the next signal
    // is there before one returns, and the program would never get its turn.
    [NoAlloc, NoLock]
    static void Counted()
    {
        if (++s_signals == Signaled)
            Stop();
    }

    [UnmanagedCallersOnly, NoAlloc, NoLock]
    static void Alarm(int number)
    {
        Counted();
        Out.Line("ss");
    }

    // Not marked: scripts/no-alloc can't follow the virtual call. The two
    // methods it runs, Counted and Console.Error's own WriteLine, are.
    [UnmanagedCallersOnly]
    static void AlarmToError(int number)
    {
        Counted();
        Console.Error.WriteLine("ss");
    }

    [UnmanagedCallersOnly, NoAlloc, NoLock]
    static void Count(int number) => Counted();

    const int Alarms = 14; // SIGALRM

    // The handler runs every 50 microseconds, 2000 times or until Calm.
    static unsafe void Alarm(delegate* unmanaged<int, void> handler)
    {
        unsafe
        {
            // SAFETY: two timevals (seconds, microseconds), used during the call.
            long* every = stackalloc long[4] { 0, 50, 0, 50 };
            s_signals = 0;
            signal(Alarms, (nint)handler);
            setitimer(0, every, null);
        }
        Mask(block: false);
    }

    static void Stop()
    {
        unsafe
        {
            // SAFETY: as in Alarm.
            long* never = stackalloc long[4] { 0, 0, 0, 0 };
            setitimer(0, never, null);
        }
    }

    static void Calm()
    {
        Stop();
        Mask(block: true);
        unsafe { signal(Alarms, 1); } // SAFETY: SIG_IGN, which drops one that waits
    }

    static long CountOf(ReadOnlySpan<byte> text, byte letter)
    {
        long n = 0;
        foreach (byte b in text)
            if (b == letter)
                n++;
        return n;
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
            long lines = 0;
            unsafe { Alarm(&Alarm); } // SAFETY: a static method
            for (; System.Threading.Volatile.Read(ref s_signals) < Signaled; lines++)
                Out.Line("aaaaaaaaaaaaaaaaaaaa");
            Calm();
            Out.Flush();
            ReadOnlySpan<byte> text = Back(1, console, Name);
            long a = CountOf(text, (byte)'a'), s = CountOf(text, (byte)'s'), ends = CountOf(text, (byte)'\n');
            ok = a == 20 * lines && s == 2 * s_signals && ends == lines + s_signals && s_signals > 0;
            if (!ok)
                Console.WriteLine($"  {lines} lines and {s_signals} signals: {a} a, {s} s, {ends} line ends");
        }
#endif
        Check("a signal handler prints too", ok);
    }

    // The same on standard error: the line it stopped goes on there, and not
    // to standard output. Before the program starts a thread there is one
    // buffer for both, which a handler may empty twice: then only where the
    // text went counts.
    static void SignalsToError(string name, bool threads)
    {
        bool ok = true;
#if !ZERO_DOTNET
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            Out.Flush();
            int console = Redirect(1, Name), error = Redirect(2, ErrorName);
            long lines = 0;
            unsafe { Alarm(&AlarmToError); } // SAFETY: a static method
            for (; System.Threading.Volatile.Read(ref s_signals) < Signaled; lines++)
                Console.Error.WriteLine("aaaaaaaaaaaaaaaaaaaa");
            Calm();
            ReadOnlySpan<byte> text = Back(2, error, ErrorName);
            int strayed = Back(1, console, Name).Length;
            long a = CountOf(text, (byte)'a'), s = CountOf(text, (byte)'s');
            ok = strayed == 0 && s_signals > 0 && (!threads || a == 20 * lines && s == 2 * s_signals);
            if (!ok)
                Console.WriteLine($"  {lines} lines and {s_signals} signals: {a} a, {s} s, {strayed} bytes on standard output");
        }
#endif
        Check(name, ok);
    }

    // A signal that ends a write which waits for room in a pipe: the line
    // still comes, whole.
    static void InterruptedWrites()
    {
        bool ok = true;
#if !ZERO_DOTNET
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            Out.Flush();
            int from, console;
            unsafe
            {
                // SAFETY: room for two; numbers only after that.
                int* ends = stackalloc int[2];
                if (pipe(ends) != 0)
                {
                    Check("a signal interrupts a write", false);
                    return;
                }
                from = ends[0];
                console = dup(1);
                dup2(ends[1], 1);
                close(ends[1]);
            }
            Task<long> reader = Task.RunOnThread(() => ReadSlowly(from));
            unsafe
            {
                // SAFETY: a static method, and numbers.
                Alarm(&Count);
                siginterrupt(Alarms, 1); // after signal, which turns it off
            }
            for (int i = 0; i < 10 * Lines; i++)
                Out.Line("aaaaaaaaaaaaaaaaaaaa");
            Calm();
            // SAFETY: as in Redirect. The reader gets the end of the pipe.
            unsafe { dup2(console, 1); close(console); }
            long got = reader.Result;
            unsafe { close(from); } // SAFETY: the reader is done
            ok = got == 21 * 10 * Lines && s_signals > 0;
            if (!ok)
                Console.WriteLine($"  {got} bytes of {21 * 10 * Lines}, {s_signals} signals");
        }
#endif
        Check("a signal interrupts a write", ok);
    }

#if !ZERO_DOTNET
    // Everything up to the end of the pipe, which is full most of the time.
    static long ReadSlowly(int from)
    {
        unsafe
        {
            // SAFETY: read writes at most the 1000 bytes there are.
            byte* bytes = stackalloc byte[1000];
            long all = 0;
            while (true)
            {
                nint n = read(from, bytes, 1000);
                if (n > 0)
                    all += n;
                else if (n == 0)
                    return all;
                for (int i = 0; i < 2000; i++)
                    System.Threading.Volatile.Read(ref s_failures); // takes its time
            }
        }
    }
#endif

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
#if !ZERO_DOTNET
        Mask(block: true);
#endif
        SignalsToError("a signal handler prints to standard error, before any thread", threads: false);
        Order();
        TwoThreads("short lines", 20);
        TwoThreads("lines longer than the first buffer", 1000);
        TwoThreads("lines of 5000 characters", 5000);
        StandardError();
        Signals();
        SignalsToError("and to standard error", threads: true);
        InterruptedWrites();
        Out.Write("Held back until the program ends.\n");
        return s_failures;
    }
}
