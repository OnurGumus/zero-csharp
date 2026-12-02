// A macOS native library's startup (NativeLib=Shared): dyld runs this
// constructor when the library loads, before any of its exports can be
// called. It does what a program's main (start.c) does before Main: hands
// zerocore the module list, then sets up its static fields. The destructor
// runs when it unloads (dlclose, and when the process ends): zerocore
// deletes the thread-local keys it made, which would outlive the library
// otherwise. clang registers it with __cxa_atexit, for this library's
// __dso_handle, which dyld runs on either.
// Nothing tells the two apart: when the process ends, a thread still inside
// one of the library's exports may find its keys gone and stop with a
// FailFast (see ThreadKeys).
#include "modules.h"

void ZeroInitializeLibrary(void);
void ZeroShutdownLibrary(void);

__attribute__((constructor)) static void zero_library_init(void)
{
    zero_copy_modules();
    ZeroInitializeLibrary();
}

__attribute__((destructor)) static void zero_library_fini(void)
{
    ZeroShutdownLibrary();
}
