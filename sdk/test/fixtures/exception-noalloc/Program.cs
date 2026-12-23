static class Program
{
    static int value;

    static void Work()
    {
#if !NATIVE_ONLY || BFLAT
        try { value = 1; }
        finally { value++; }
#else
        value = 1;
#endif
    }

    [NoAlloc]
    static void Checked() => Work();

    static int Main()
    {
        Checked();
        return value == 2 ? 0 : 1;
    }
}
