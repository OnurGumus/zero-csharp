// A 64-bit Windows native library's entry point (NativeLib=Shared; the
// linker's /entry:zero_dll_start). Windows calls it when the library loads,
// when threads start and stop (which need nothing), and when it unloads.
// On load it sets up zerocore's static fields, as a program's entry point
// (start.c) does before Main. It doesn't touch the console's code page: that
// belongs to the program that loaded the library. On unload (FreeLibrary)
// zerocore deletes the thread-local keys it made, which would outlive the
// library otherwise; not when the process ends, when nothing needs freeing
// and other threads may still be running the library's code.
//
// It runs under Windows' loader lock: setting up static fields only allocates
// (HeapAlloc, through calloc), static constructors run later, on first use,
// and deleting the keys only frees memory.
//
// Compiled with clang for x86_64-pc-windows-msvc.

#include "declarations.h"

#define DLL_PROCESS_DETACH 0
#define DLL_PROCESS_ATTACH 1

void ZeroInitializeLibrary(void);
void ZeroShutdownLibrary(void);
void ZeroBacktraceShutdown(void);

int zero_dll_start(void *instance, u32 reason, void *reserved)
{
    (void)instance;
    if (reason == DLL_PROCESS_ATTACH) {
        // As for a program: zerocore's abort exits with code 3 instead of
        // also offering to report the crash.
        _set_abort_behavior(0, _WRITE_ABORT_MSG | _CALL_REPORTFAULT);
        ZeroInitializeLibrary();
    } else if (reason == DLL_PROCESS_DETACH && reserved == 0) {
        // reserved is null for FreeLibrary, not null when the process ends.
        ZeroShutdownLibrary();
        ZeroBacktraceShutdown();
    }
    return 1;
}
