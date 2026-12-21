// The native half of dotnet/ZeroCompat on Windows, with win/runtime.c, which
// gives a zero-mode program glibc's names, numbers and layouts there: both
// are linked into zerocompat.dll (./build.sh --dotnet-compat). Windows finds
// a DllImport's function only among the DLL's own exports, not in what it
// links, so zerocompat.def names every one, Windows' own C library's too.

// lib/FileSystem.cs's SystemKind.Windows.
int ZeroSystem(void) { return 4; }

void free_thread_environment(void); // win/runtime.c

// Windows calls this as each thread ends, .NET's too, with its thread-local
// slots still there. Only getenv's buffer: a program's own pthread keys may
// have destructors in C#, which must not run here (Windows holds its loader's
// lock, and .NET may be done with the thread); see dotnet/README.md.
int zerocompat_entry(void *module, unsigned reason, void *reserved)
{
    (void)module;
    (void)reserved;
    if (reason == 3) // DLL_THREAD_DETACH
        free_thread_environment();
    return 1;
}
