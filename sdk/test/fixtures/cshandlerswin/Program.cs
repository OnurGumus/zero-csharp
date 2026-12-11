// ZERO027 in a program for Windows: its own P/Invokes of Windows' heap
// allocators allocate, as one of malloc does. Each line marked with the
// comment must warn, and nothing else.
using System.Runtime.InteropServices;

static class Program
{
    [DllImport("kernel32")] static unsafe extern nint LocalAlloc(uint flags, nuint size);
    [DllImport("ole32")] static unsafe extern nint CoTaskMemAlloc(nuint size);
    [DllImport("kernel32")] static unsafe extern nint HeapAlloc(nint heap, uint flags, nuint size);
    [DllImport("kernel32")] static unsafe extern nint GetProcessHeap();

    [NoAlloc] static nint Local() { unsafe { return LocalAlloc(0, 16); } } // warns
    [NoAlloc] static nint CoTask() { unsafe { return CoTaskMemAlloc(16); } } // warns
    [NoAlloc] static nint Heap() { unsafe { return HeapAlloc(GetProcessHeap(), 0, 16); } } // warns

    // Fine: finding the heap allocates nothing.
    [NoAlloc] static nint Fine() { unsafe { return GetProcessHeap(); } }

    static int Main() => Local() + CoTask() + Heap() + Fine() != 0 ? 0 : 1;
}
