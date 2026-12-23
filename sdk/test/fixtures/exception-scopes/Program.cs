using System;

static class Program
{
    static int index = 1;

    static void Work(Arena arena)
    {
        // SAFETY: no objects escape the scope, even on failure.
        unsafe
        {
            var scope = arena.AllocateObjectsHere();
            int value = (new int[1])[index];
            scope.Dispose();
        }
    }

    static void ThrowInScope(Arena arena, bool rewindObjects)
    {
        // SAFETY: the using cleanup promotes the exception before rewinding.
        unsafe
        {
            if (rewindObjects)
            {
                using (arena.OpenObjectScope())
                    throw new FormatException("object" + index);
            }
            using (arena.AllocateObjectsHere())
            using (arena.OpenScope())
                throw new FormatException("raw" + index);
        }
    }

    static string CopyFromCatch(Arena arena)
    {
        Arena.ObjectScope objects = default;
        try
        {
            // SAFETY: only the copy in the parent leaves the scope.
            unsafe { objects = arena.OpenObjectScope(); }
            throw new FormatException("caught" + index);
        }
        catch (FormatException e) { return objects.CopyOut(e.Message); }
        finally { objects.Dispose(); }
    }

    static void Finish(Arena arena)
    {
        // SAFETY: all callbacks have ended and no objects are retained.
        unsafe
        {
            var next = arena.AllocateObjectsHere();
            next.Dispose();
            arena.Reset();
            arena.Destroy();
        }
    }

    static int Main()
    {
        // No prior Catch.Run or Temporary to install the tracker.
        var arena = Arena.Create();
        for (int i = 0; i < 5; i++)
        {
            try { Work(arena); return 1; }
            catch (IndexOutOfRangeException) { }
        }
        // A stack buffer owned by the calling method survives a throw.
        Span<int> seen = stackalloc int[2];
        nuint before = arena.Used;
        for (int i = 0; i < 2; i++)
        {
            try { ThrowInScope(arena, i == 0); return 2; }
            catch (FormatException e)
            {
                seen[i] = e.Message.Length;
                if (arena.Used != before || e.Message != (i == 0 ? "object1" : "raw1"))
                    return 3;
            }
        }
        if (seen[0] != 7 || seen[1] != 4) return 4;
        if (CopyFromCatch(arena) != "caught1" || arena.Used != before) return 5;
        Finish(arena);
        Console.WriteLine("PASS");
        return 0;
    }
}
