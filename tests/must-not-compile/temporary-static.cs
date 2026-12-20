// expect: ZERO035
// Returning an int does not excuse keeping the array.
public static class Program
{
    static int[]? s_cache;

    public static int Main()
    {
        unsafe
        {
            using var round = Temporary.Open();
            var cells = new int[16];
            s_cache = cells;
            return cells.Length;
        }
    }
}
