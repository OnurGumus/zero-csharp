using System.Diagnostics.Contracts;

static partial class Program
{
    [System.Runtime.InteropServices.LibraryImport("libc", EntryPoint = "abs")]
    internal static partial int Abs(int value);

    public static int AboveFreezing(int value)
    {
        Contract.Ensures(Contract.Result<int>() >= 0);
#if BFLAT && ((MACOS && ARM64) || ((LINUX || WINDOWS) && (X64 || ARM64)))
        return value;
#else
        return 0;
#endif
    }

    static int Main() => AboveFreezing(-1);
}
