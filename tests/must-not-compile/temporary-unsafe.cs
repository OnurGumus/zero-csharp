// expect: CS9362
// An integer result cannot rule out an escape through side effects.
public static class Program
{
    public static int Main() => Temporary.Run(static () => 42);
}
