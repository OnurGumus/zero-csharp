// A 64-bit Windows native library's entry point (NativeLib=Shared; the
// linker's /entry:zero_dll_start). Windows calls it when the library loads,
// when threads start and stop (which need nothing), and when it unloads.
// On load it sets up zerocore's static fields, as a program's entry point
// (start.c) does before Main. It doesn't touch the console's code page: that
// belongs to the program that loaded the library. On unload (FreeLibrary)
// zerocore deletes the thread-local keys it made, which would outlive the
// library otherwise, and the fault handlers it added are taken away; not
// when the process ends, when nothing needs freeing and other threads may
// still be running the library's code.
//
// It runs under Windows' loader lock: setting up static fields only allocates
// (HeapAlloc, through calloc), static constructors run later, on first use,
// deleting the keys only frees memory, and removing a vectored exception
// handler takes only that list's own lock.
//
// Compiled with clang for x86_64-pc-windows-msvc.

#include "declarations.h"

#define DLL_PROCESS_DETACH 0
#define DLL_PROCESS_ATTACH 1

void ZeroInitializeLibrary(void);
void ZeroShutdownLibrary(void);
void ZeroBacktraceShutdown(void);
void zero_remove_fault_filters(void);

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
        // The fault filters go too: a Catch.Run's (zerocore takes it away)
        // and Arena.PageProtection's (runtime.c's sigaction).
        ZeroShutdownLibrary();
        zero_remove_fault_filters();
        // After the filters: fault_filter reads the backtrace slot this frees.
        ZeroBacktraceShutdown();
    }
    return 1;
}
