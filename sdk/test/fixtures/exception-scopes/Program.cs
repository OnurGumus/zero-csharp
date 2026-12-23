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
        Finish(arena);
        Console.WriteLine("PASS");
        return 0;
    }
}
