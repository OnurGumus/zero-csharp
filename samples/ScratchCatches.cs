// Test: Catch.Run (lib/Catch.cs) after a throw out of Arena.ScratchOnStack or
// Arena.Scratch in a buffer of the program's (lib/Scratch.cs). Those calls
// put a scratch state that lives in their own memory (a stack frame, the
// buffer) in place of the thread's; a throw jumps past their putting the
// thread's back, so Catch.Run does it. Each case throws, catches, writes
// over the stack where the call's frame was, and then uses Arena.Scratch,
// which must find the thread's own arena, not the dead frame's. Last, a
// throw out of F#'s printf scope (Arena.OpenFormatScope) in a fiber that
// then ends: the exception made in the fiber's format buffer must outlive
// it. Small, but Catch.Run and Scratch together don't fit in a Commodore
// 64; not WebAssembly, where nothing can jump back up the stack. Exit code
// = number of failed checks.
// Build: ./build.sh ScratchCatches

using System;
using System.Runtime.CompilerServices;

namespace ScratchCatchesSample;

public static class Program
{
    static int s_failures;
    // Read at run time, so the compiler can't fold the cases away.
    static int s_stackBytes = 512;
    static int s_smashBytes = 768;
    static int s_count = 24;
    static bool s_inStack;
    static bool s_fiber;
    static Exception? s_thrown;

    static bool AllM(string text)
    {
        if (text.Length != 16)
            return false;
        foreach (char c in text)
            if (c != 'm')
                return false;
        return true;
    }
    static int s_big = 1000;
    static readonly Exception s_boom = new InvalidOperationException("boom");

    static void Check(string name, bool ok)
    {
        Out.Write(ok ? "PASS " : "FAIL ");
        Out.Line(name);
        if (!ok)
            s_failures++;
    }

    // Writes over the stack below the caller: where the frames of the call
    // that threw were.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Smash()
    {
        Span<byte> bytes = stackalloc byte[s_smashBytes];
        bytes.Fill(0xAA);
        return bytes[s_smashBytes - 1];
    }

    // Arena.Scratch, with the stack written over in the middle: true if
    // what it allocated still holds what was written.
    static bool ScratchWorks() => Arena.Scratch(static (scoped ScratchScope scratch) =>
    {
        Span<int> numbers = scratch.AllocSpan<int>(s_count);
        for (int i = 0; i < numbers.Length; i++)
            numbers[i] = i * 3;
        Smash();
        bool nested = Arena.Scratch(static (scoped ScratchScope inner) =>
        {
            Span<int> more = inner.AllocSpan<int>(s_count);
            more.Fill(-1);
            return more.Length == s_count;
        });
        int sum = 0;
        foreach (int n in numbers)
            sum += n;
        return nested && sum == 3 * s_count * (s_count - 1) / 2;
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ThrowOnStack()
    {
        Arena.ScratchOnStack(s_stackBytes, static (scoped ScratchScope scratch) =>
        {
            scratch.AllocSpan<int>(10).Fill(7);
            throw s_boom;
        });
    }

    // The same with a buffer on this frame's stack, which is gone after the
    // throw as ScratchOnStack's is.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ThrowInBuffer()
    {
        Span<byte> buffer = stackalloc byte[s_stackBytes];
        // SAFETY: nothing but the call uses the buffer.
        unsafe
        {
            Arena.Scratch(buffer, static (scoped ScratchScope scratch) =>
            {
                scratch.AllocSpan<int>(10).Fill(7);
                throw s_boom;
            });
        }
    }

    // A buffer's scratch arena filled past its end: it throws an
    // OutOfMemoryException, which a Catch.Run gets back.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void OverfillBuffer()
    {
        Span<byte> buffer = stackalloc byte[s_stackBytes];
        // SAFETY: nothing but the call uses the buffer.
        unsafe
        {
            Arena.Scratch(buffer, static (scoped ScratchScope scratch) =>
            {
                scratch.AllocSpan<int>(10).Fill(7);
                scratch.AllocSpan<byte>(s_big);
            });
        }
    }

    // Whether Arena.Scratch can allocate more than a scratch arena made now
    // could: true only if the thread already has its arena.
    static bool HasOwnArena()
    {
        Arena.ScratchSize = 64;
        Arena.ScratchMaxCapacity = 64;
        bool big = Arena.Scratch(static (scoped ScratchScope scratch) => scratch.AllocSpan<byte>(s_big).Length == s_big);
        Arena.ScratchSize = 0;
        Arena.ScratchMaxCapacity = 0;
        return big;
    }

    public static int Main()
    {
        // The program's first scratch use is inside its first Catch.Run, and
        // the throw comes from a ScratchOnStack over it: the thread's arena
        // made there stays the thread's, emptied.
        Exception? e = Catch.Run(static () => Arena.Scratch(static (scoped ScratchScope scratch) =>
        {
            scratch.AllocSpan<int>(10).Fill(5);
            ThrowOnStack();
        }));
        Smash();
        Check("made inside the first Catch.Run, then ScratchOnStack", e == s_boom && HasOwnArena() && ScratchWorks());

        // The thread has its scratch arena before the Catch.Run.
        e = Catch.Run(ThrowOnStack);
        Smash();
        Check("ScratchOnStack, outside Scratch", e == s_boom && ScratchWorks());
        e = Catch.Run(ThrowInBuffer);
        Smash();
        Check("a buffer, outside Scratch", e == s_boom && ScratchWorks());
        // Under DebugChecks the arena in the buffer is claimed while it
        // allocates, by a word in the buffer: the throw gives the claim back
        // before it jumps, while that stack is still the callback's.
        if (IntPtr.Size == 8)
            Arena.DebugChecks = true;
        e = Catch.Run(OverfillBuffer);
        Arena.DebugChecks = false;
        Smash();
        Check("a buffer filled past its end", e is OutOfMemoryException && ScratchWorks());

        // The Catch.Run inside an Arena.Scratch callback.
        bool inside = Arena.Scratch(static (scoped ScratchScope scratch) =>
        {
            Span<int> mine = scratch.AllocSpan<int>(s_count);
            mine.Fill(9);
            Exception? thrown = Catch.Run(ThrowOnStack);
            Smash();
            Exception? again = Catch.Run(ThrowInBuffer);
            Smash();
            bool kept = true;
            foreach (int n in mine)
                kept &= n == 9;
            return thrown == s_boom && again == s_boom && kept && ScratchWorks();
        });
        Check("inside Scratch", inside && ScratchWorks());

        // The Catch.Run inside a ScratchOnStack that is still running: the
        // outer call's arena is in place again afterwards.
        Arena.ScratchOnStack(s_stackBytes * 2, static (scoped ScratchScope scratch) =>
        {
            Span<int> mine = scratch.AllocSpan<int>(8);
            mine.Fill(4);
            Exception? thrown = Catch.Run(ThrowInBuffer);
            Smash();
            bool after = Arena.Scratch(static (scoped ScratchScope inner) => inner.AllocSpan<int>(4).Length == 4);
            bool kept = true;
            foreach (int n in mine)
                kept &= n == 4;
            s_inStack = thrown == s_boom && after && kept;
        });
        Check("inside ScratchOnStack", s_inStack && ScratchWorks());

        // A fiber starts with no scratch arena, and Catch.Run makes none:
        // the throw from ScratchOnStack leaves it with none, until its first
        // Arena.Scratch makes it one (with the default sizes, set back by
        // then).
        Fiber.Spawn(0, static _ =>
        {
            Arena.ScratchSize = 64;
            Arena.ScratchMaxCapacity = 64;
            Exception? nothing = Catch.Run(static () => { });
            Exception? thrown = Catch.Run(ThrowOnStack);
            Arena.ScratchSize = 0;
            Arena.ScratchMaxCapacity = 0;
            Smash();
            s_fiber = nothing == null && thrown == s_boom && ScratchWorks()
                && Arena.Scratch(static (scoped ScratchScope scratch) => scratch.AllocSpan<byte>(s_big).Length == s_big);
        });
        Fiber.Run();
        Check("a fiber's Catch.Run makes no scratch arena", s_fiber);

        // A throw out of a format scope, caught in a fiber that then ends:
        // the exception, made in the fiber's buffer, is handed to main. The
        // buffer stays: freed, it would be poisoned under DebugChecks.
        Arena.DebugChecks = true;
        Fiber.Spawn(0, static _ =>
        {
            s_thrown = Catch.Run(static () =>
            {
                Arena.FormatScope scope;
                unsafe { scope = Arena.OpenFormatScope(); } // SAFETY: what is kept is the exception, as printf's would be
                using (scope)
                    throw new InvalidOperationException(new string('m', 16));
            });
        });
        Fiber.Run();
        Arena.DebugChecks = false;
        Check("an exception from an ended fiber's scope", s_thrown != null && AllM(s_thrown.Message));

        Out.Line("");
        if (s_failures == 0)
            Out.Line("All checks passed.");
        else
            Out.Line("Some checks FAILED.");
        return s_failures;
    }
}
