// expect: CS9362
// Raw bflat cannot check a caller-owned round either.
public static class Program
{
    public static void Main()
    {
        using var round = Temporary.Open(Arena.Create());
    }
}
