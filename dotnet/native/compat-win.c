// The native half of dotnet/ZeroCompat on Windows, with win/runtime.c, which
// gives a zero-mode program glibc's names, numbers and layouts there: both
// are linked into zerocompat.dll (./build.sh --dotnet-compat). Windows finds
// a DllImport's function only among the DLL's own exports, not in what it
// links, so zerocompat.def names every one, Windows' own C library's too.

// lib/FileSystem.cs's SystemKind.Windows.
int ZeroSystem(void) { return 4; }
