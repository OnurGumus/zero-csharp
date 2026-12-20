// expect: CS9362
// The caller is responsible for all references made in a round.
public static class Program
{
    public static void Main()
    {
        using var round = Temporary.Open();
    }
}
