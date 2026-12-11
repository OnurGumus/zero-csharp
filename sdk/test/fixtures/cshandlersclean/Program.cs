// ZERO027 with nothing to report: built for the host, then for the Pico 2
// in the same obj/, each build is checked and notes it in its own stamp.

static class Program
{
    static int s_count;

    [NoAlloc, NoLock]
    static int Fine(int x) => System.Threading.Interlocked.Add(ref s_count, x);

    static int Main() => Fine(1) > 0 ? 0 : 1;
}
