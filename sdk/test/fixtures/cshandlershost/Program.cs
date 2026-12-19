// ZERO027 in a program for the host (no ZeroTarget): methods marked
// [NoAlloc] or [NoLock] are checked against the host's zerocore, as a
// signal handler of the program's own would need. Each line marked
// with the warns comment warns, and nothing else.

static class Program
{
    static readonly object s_gate = new();
    static int s_count;

    [NoAlloc]
    static string Formats(int x) => x.ToString(); // warns

    [NoLock]
    static void Locks() { lock (s_gate) s_count++; } // warns

    [NoAlloc, NoLock]
    static int Fine(int x) => System.Threading.Interlocked.Add(ref s_count, x);

    // The desktop allocator can wait. The WebAssembly one cannot.
    [NoLock]
    static nint Allocate() => System.Runtime.InteropServices.Marshal.AllocHGlobal(4); // warns

    static int Main()
    {
        Locks();
        return Fine(Formats(1).Length) > 0 ? 0 : 1;
    }
}
