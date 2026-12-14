// Test: Arena.OpenFormatScope (lib/Scratch.cs), the scope F#'s printf
// formats in, from C#: what doesn't fit in the thread's small buffer goes
// where objects went before (calloc here; an object scope's arena in
// Arena.cs, which has the room for object scopes), and
// fibers that wait inside one (a value's ToString that yields, through
// ToStringOutsideFormatScope as printf calls it) each have their own
// buffer. sdk/test/fixtures/fsprintf-scope has the same through F#'s
// printf. Sized for a small machine; not WebAssembly, which has no fibers.
// Exit code = number of failed checks.
// Build: ./build.sh SmallFormatScope

using System;

namespace SmallFormatScopeSample;

// A value whose ToString lets the other fibers run, as one that waits on a
// channel or a lock would.
public sealed class Yielder
{
    public override string ToString()
    {
        Fiber.Yield();
        return "y";
    }
}

public static class Program
{
    static int s_failures;
    // Read at run time, so the compiler can't fold the cases away. 2100
    // characters are 4 KB: more than the buffer (1 KB on a small machine).
    static int s_big = 2100;
    static int s_small = 16;
    static bool s_fiberOk;

    static void Check(string name, bool ok)
    {
        Out.Write(ok ? "PASS " : "FAIL ");
        Out.Line(name);
        if (!ok)
            s_failures++;
    }

    static bool All(string text, char c, int length)
    {
        if (text.Length != length)
            return false;
        foreach (char each in text)
            if (each != c)
                return false;
        return true;
    }

    // What printf does with a value: formats it inside a scope, with the
    // value's ToString run outside it, and keeps a string of its own made
    // before, checked after.
    static void Format(Yielder? value, char c, int length)
    {
        Arena.FormatScope scope;
        unsafe { scope = Arena.OpenFormatScope(); } // SAFETY: nothing made inside is kept
        using (scope)
        {
            string mine = new string(c, length);
            string? shown = value == null ? "y" : Arena.ToStringOutsideFormatScope(value);
            if (!All(mine, c, length) || shown != "y")
                s_fiberOk = false;
        }
    }

    public static int Main()
    {
        bool big;
        long heapBefore = GC.GetTotalAllocatedBytes(true);
        Arena.FormatScope scope;
        unsafe { scope = Arena.OpenFormatScope(); } // SAFETY: nothing made inside is kept
        using (scope)
        {
            string text = new string('x', s_big);
            big = All(text, 'x', s_big);
        }
        // Counted as any object from calloc is.
        Check("bigger than the buffer, with calloc", big && GC.GetTotalAllocatedBytes(true) >= heapBefore + 2 * s_big);

        // The first fiber's ToString lets the second format over the first's
        // scope; the first then ends its scope and formats again while the
        // second still waits inside its own.
        s_fiberOk = true;
        Fiber.Spawn(new Yielder(), static (Yielder y) =>
        {
            Format(y, 'a', s_small);
            Format(null, 'A', 4 * s_small);
        });
        Fiber.Spawn(new Yielder(), static (Yielder y) => Format(y, 'b', s_small));
        Fiber.Run();
        Check("fibers waiting inside", s_fiberOk);

        Out.Line("");
        if (s_failures == 0)
            Out.Line("All checks passed.");
        else
            Out.Line("Some checks FAILED.");
        return s_failures;
    }
}
