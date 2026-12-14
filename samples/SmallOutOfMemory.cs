// Test: running out of memory inside Catch.Run (lib/Catch.cs, lib/Arena.cs),
// sized for a small machine. An array longer than any can be and an arena
// past its maxCapacity both throw OutOfMemoryException, the same one each
// time, and a loop of them leaves the heap as it was. A sample of its own:
// SmallCatches has no heap to spare for it on a Commodore 64 built with
// ZERO_STACK_CHECK. Catches.cs checks more (object scopes, scratch, claims).
// It runs on every target with Catch.Run: not WebAssembly, where nothing can
// jump back up the stack. Exit code = number of failed checks.
// Build: ./build.sh SmallOutOfMemory

using System;

namespace SmallOutOfMemorySample;

// What a Catch.Run callback works on: an arena with a budget, and how much
// to ask of it (or how long an array to make).
public struct Request
{
    public Arena Memory;
    public int Length;
}

public static class Program
{
    static int s_failures;
    static bool s_never; // never set: keeps the lengths from being folded at build time

    static int Opaque(int value) => s_never ? 0 : value;

    static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok)
            s_failures++;
    }

    // An array of request.Length bytes, in a Catch.Run.
    static Exception? NewArray(ref Request request)
        => Catch.Run(ref request, static (ref Request r) => { r.Length = new byte[r.Length].Length; });

    // request.Length bytes from the arena, in a Catch.Run, then a Reset.
    static Exception? FromArena(ref Request request)
    {
        Exception? error = Catch.Run(ref request, static (ref Request r) =>
        {
            unsafe { r.Memory.Alloc((nuint)r.Length); } // SAFETY: nothing allocated is used
        });
        unsafe { request.Memory.Reset(); } // SAFETY: nothing from the arena is kept
        return error;
    }

    public static int Main()
    {
        var request = new Request { Length = Opaque(0x7FFFFFFA) };
        Exception? first = NewArray(ref request);
        Check("an array longer than any throws OutOfMemoryException", first is OutOfMemoryException);
        request.Length = Opaque(4);
        Check("and a short one doesn't", NewArray(ref request) == null);

        request.Memory = Arena.Create(64, throwOnOutOfMemory: true, maxCapacity: 128);
        request.Length = Opaque(200);
        Exception? over = FromArena(ref request);
        Check("an arena past its maxCapacity throws it too", over is OutOfMemoryException);
        Check("the same exception each time", over == first);
        request.Length = Opaque(32);
        Check("and the arena works after", FromArena(ref request) == null);

        // Nothing is made for a throw: 100 more leave the heap as it was.
        long before = GC.GetTotalAllocatedBytes();
        int thrown = 0;
        for (int i = 0; i < 100; i++)
        {
            request.Length = Opaque(i % 2 == 0 ? 200 : 0x7FFFFFFA);
            if ((i % 2 == 0 ? FromArena(ref request) : NewArray(ref request)) == first)
                thrown++;
        }
        Check("100 more leave nothing behind", thrown == 100 && GC.GetTotalAllocatedBytes() == before);
        unsafe { request.Memory.Destroy(); } // SAFETY: nothing from it is used after this
        return s_failures;
    }
}
