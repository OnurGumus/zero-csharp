// Test: recursion as deep into the machine stack as a number read from
// standard input (tests/input/SmallStack.txt). It runs on every target.
// Build: ./build.sh SmallStack
//
// Its depth is measured by the addresses of locals, so frame sizes don't
// matter. On the C64, DOS and the microcontrollers, running off the end of a
// stack corrupts memory without a word; a build with ZERO_STACK_CHECK=1
// (zerocore/native/stack-check.h) stops a program at exit when a stack had
// less than an eighth left. test.sh runs this sample with nearly a whole
// stack's worth there, and the check must stop it.

using System;

namespace SmallStackSample;

public static class Program
{
    static nint s_top;

    public static int Main()
    {
        string? line = Console.ReadLine();
        int bytes = 0;
        for (int i = 0; line != null && i < line.Length && line[i] >= '0' && line[i] <= '9'; i++)
            bytes = bytes * 10 + (line[i] - '0');
        if (Deeper(bytes) == 0)   // a sum of bytes that are never 0: never
            return 1;
        Out.Write("went ");
        Out.Write(bytes);
        Out.Line(" bytes deep");
        return 0;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Deeper(int bytes)
    {
        Span<byte> frame = stackalloc byte[16];
        for (int i = 0; i < frame.Length; i++)
            frame[i] = (byte)((bytes + i) | 1);
        nint here;
        unsafe { here = (nint)System.Runtime.CompilerServices.Unsafe.AsPointer(ref frame[0]); } // SAFETY: only compared, never used
        if (s_top == 0)
            s_top = here;
        int below = s_top - here < bytes ? Deeper(bytes) : 0;
        return below + frame[15];
    }
}
