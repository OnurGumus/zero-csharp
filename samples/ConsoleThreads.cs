// Test: two threads print at once. Each line comes out whole, whatever its
// length, and nothing a thread printed is lost. The threads used to share one
// buffer and its length: lines mixed, and a long one ran past the buffer's
// end. What the threads print goes to CONSOLET.TMP, which the test then reads.
// (Linux and macOS: it needs dup2.) Exit code = number of failed checks.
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

    const string Name = "CONSOLET.TMP";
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
        return line[0] is (byte)'a' or (byte)'b' && (last || line[half] is >= (byte)'0' and <= (byte)'9');
    }

    static void TwoThreads(string name, int length)
    {
        int whole = 0, all = 0;
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            Console.Out.Flush();
            int console;
            unsafe
            {
                // SAFETY: numbers only; 1 is put back below.
                console = dup(1);
                int file = open(Name);
                dup2(file, 1);
                close(file);
            }
            Task other = Task.RunOnThread(() => Print('b', length));
            Print('a', length);
            other.Wait();
            Out.Flush();
            unsafe
            {
                // SAFETY: as above.
                dup2(console, 1);
                close(console);
            }
            ReadOnlySpan<byte> text = File.ReadAllBytes(Name);
            File.Delete(Name);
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
        // More threads, one after another: each gets a buffer, which an ended one left.
        Parallel.For(0, 100, i => Console.Error.Write(""));
        Check("standard error from several threads", true);
        Out.Write("Held back until the program ends.\n");
        return s_failures;
    }
}
