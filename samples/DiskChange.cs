// Test: a file on a Commander X16's disk that is read and written at once, through FileStream: CMDR-DOS's ",M"
// with its position command, behind cx16/runtime.c. And a file that is appended to. ./test.sh --cx16 runs it against the emulator's host folder
// and a card image. Exit code = number of failed checks.
// Build: ./build.sh --cx16 DiskChange

using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace DiskChangeSample;

public static class Program
{
    static int s_failures;
    static int s_checks;
    static string? s_firstFailure;

    static void Check(string name, bool ok)
    {
        s_checks++;
        if (!ok)
        {
            s_failures++;
            s_firstFailure ??= name;
        }
    }

    // A file that is there, read and written at once. (Methods of their own, so that
    // each can go into a bank: see the how-to's "Large methods".)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Change()
    {
        File.WriteAllText("c.tmp", "0123456789");
        byte[] store = new byte[16];
        Span<byte> four = new Span<byte>(store, 0, 4);
        using (var file = new FileStream("c.tmp", FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1))
        {
            Check("length", file.Length == 10);
            Check("read", file.Read(four) == 4 && store[0] == '0' && store[3] == '3');
            file.WriteByte((byte)'x');
            Check("write in the middle, read on", file.ReadByte() == '5' && file.Position == 6);
            file.Position = 1;
            Check("back", file.ReadByte() == '1');
            file.Position = 8;
            Check("to the end", file.Read(four) == 2 && store[1] == '9' && file.Read(four) == 0);
            file.WriteByte((byte)'+');
            file.Position = 13;
            file.WriteByte((byte)'!');
            Check("past the end", file.Length == 14);
        }
        Span<byte> all = store;
        File back = File.OpenRead("c.tmp".AsSpan());
        int n = back.Read(all);
        Check("what was written", n == 14 && store[4] == 'x' && store[5] == '5' && store[10] == '+' && store[11] == 0 && store[13] == '!');
        if (back.IsOpen)
            unsafe { back.Close(); } // SAFETY: back isn't used after this.
        File.Delete("c.tmp".AsSpan());
        // (TryOpen, as an exception can't be caught on a 6502.)
        bool opened = FileStream.TryOpen("c.tmp", FileMode.Open, FileAccess.ReadWrite, out FileStream? stream, out FileError why, 1);
        Check("a file that isn't there isn't made", !opened && why == FileError.NotFound && !File.Exists("c.tmp"));
    }

    // A file written at its end: it starts there, and knows how long it is.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Append()
    {
        File.WriteAllText("a.tmp", "abc");
        File.WriteAllText("r.tmp", "xyz");
        File other = File.OpenRead("r.tmp".AsSpan());        // open all the while
        byte[] store = new byte[8];
        Span<byte> one = new Span<byte>(store, 0, 1);
        other.Read(one);
        // (The error number is written and read as an int: nothing next to it may change.)
        Check("why, with a file open", !File.OpenRead("no.tmp", out FileError missing).IsOpen && missing == FileError.NotFound
            && other.Position == 1);
        File end = File.OpenAppend("a.tmp".AsSpan());
        Check("at the end", end.Position == 3 && end.Length == 3);
        end.Write("d"u8);
        Check("one longer", end.Position == 4 && end.Length == 4);
        if (end.IsOpen)
            unsafe { end.Close(); } // SAFETY: end isn't used after this.
        Check("the other file reads on", other.Read(one) == 1 && store[0] == 'y');
        if (other.IsOpen)
            unsafe { other.Close(); } // SAFETY: other isn't used after this.
        bool opened = FileStream.TryOpen("a.tmp", FileMode.Append, FileAccess.Write, out FileStream? stream, out FileError why, 1);
        Check("a stream that appends", opened && stream!.Position == 4 && stream!.Length == 4);
        if (opened)
        {
            stream!.WriteByte((byte)'e');
            stream.Dispose();
        }
        Check("what was appended", File.GetInfo("a.tmp", out FileStatus info) == FileError.None && info.Length == 5);
        File.Delete("a.tmp".AsSpan());
        File fresh = File.OpenAppend("a.tmp".AsSpan());
        Check("a new file", fresh.Position == 0 && fresh.Length == 0);
        if (fresh.IsOpen)
            unsafe { fresh.Close(); } // SAFETY: fresh isn't used after this.
        File.Delete("a.tmp".AsSpan());
        File.Delete("r.tmp".AsSpan());
    }

    public static int Main()
    {
        Change();
        Append();
        if (s_failures == 0)
            Out.Line("All checks passed.");
        else
            Out.Line(s_failures.ToString() + " of " + s_checks.ToString() + " checks FAILED, the first: " + s_firstFailure);
        return s_failures;
    }
}
