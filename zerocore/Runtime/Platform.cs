using System.Runtime.InteropServices;

namespace System.Runtime
{
    // Everything the library needs from outside: a few functions from the C
    // library and, for Math, the C math library.
    // "*" binds them at link time; SuppressGCTransition makes each a plain call.
    internal static unsafe class Platform
    {
        [DllImport("*"), SuppressGCTransition]
        internal static extern void* calloc(nuint count, nuint size);

        // Only for memory nothing else can reach any more: a finished thread's
        // thread-static storage (Internal.Runtime.ThreadStatics).
        [DllImport("*"), SuppressGCTransition]
        internal static extern void free(void* memory);

        // For NativeMemory.Realloc. DOS and UEFI get it from their runtime.c.
        [DllImport("*"), SuppressGCTransition]
        internal static extern void* realloc(void* memory, nuint size);

        [DllImport("*"), SuppressGCTransition]
        internal static extern void* memmove(void* destination, void* source, nuint count);

        [DllImport("*"), SuppressGCTransition]
        internal static extern void* memset(void* destination, int value, nuint count);

        [DllImport("*"), SuppressGCTransition]
        internal static extern nint write(int fd, void* buffer, nuint count);

        [DllImport("*"), SuppressGCTransition]
        internal static extern void abort();

        // For Environment. DOS, UEFI and Windows get get_nprocs, clock_gettime
        // (Linux's clock numbers; 1 is the monotonic clock) and getenv (UTF-8)
        // from their runtime.c, macOS and WebAssembly some of them; DOS and UEFI
        // get exit there too.
        [DllImport("*"), SuppressGCTransition]
        internal static extern void exit(int code);

        [DllImport("*"), SuppressGCTransition]
        internal static extern byte* getenv(byte* name);

#if !WASM
        [DllImport("*"), SuppressGCTransition]
        internal static extern int* __errno_location();
        [DllImport("*"), SuppressGCTransition]
        internal static extern byte* getcwd(byte* buffer, nuint size);
        [DllImport("*"), SuppressGCTransition]
        internal static extern int chdir(byte* path);
        [DllImport("*"), SuppressGCTransition]
        internal static extern int gethostname(byte* buffer, nuint size);
#if LLP64
        [DllImport("*"), SuppressGCTransition]
        internal static extern int ZeroSetEnvironment(char* name, char* value);
#else
        [DllImport("*"), SuppressGCTransition]
        internal static extern int setenv(byte* name, byte* value, int overwrite);
        [DllImport("*"), SuppressGCTransition]
        internal static extern int unsetenv(byte* name);
#endif
#endif

        [DllImport("*"), SuppressGCTransition]
        internal static extern int get_nprocs();

        // For Environment.ProcessPath, with "/proc/self/exe": Linux's own;
        // macOS and Windows get it from their runtime.c.
        [DllImport("*"), SuppressGCTransition]
        internal static extern nint readlink(byte* path, byte* buffer, nuint size);

        [DllImport("*"), SuppressGCTransition]
        internal static extern int clock_gettime(int clock, long* timespec);

        // Which system this is, for OperatingSystem and RuntimeInformation:
        // the numbers there. native/*.S and the runtime.c files define it.
        [DllImport("*"), SuppressGCTransition]
        internal static extern int ZeroSystem();

#if !WASM
        // For Environment.FailFast's trace: the return addresses of the calls
        // this thread is in, innermost first, and the bounds of this program
        // (or library) in memory. native/*.S, win/runtime.c, android/runtime.c
        // (and efi/runtime.c, which finds none) define them. The one-thread
        // targets (-d WASM) have none: the C64's runtime prints its own.
        [DllImport("*"), SuppressGCTransition]
        internal static extern int ZeroBacktrace(void** frames, int max);

        // The same for the leak report (System.Runtime.LeakReport), which
        // walks on every allocation it lists: frame records where every
        // function keeps one (arm64), else the same walk as ZeroBacktrace.
        [DllImport("*"), SuppressGCTransition]
        internal static extern int ZeroFrameWalk(void** frames, int max);

        [DllImport("*"), SuppressGCTransition]
        internal static extern byte* ZeroImageStart();

        [DllImport("*"), SuppressGCTransition]
        internal static extern byte* ZeroImageEnd();

        // For the same trace, written to the file ZERO_TRACE_FILE names too
        // (the SDK's dotnet run names its methods from there). Windows' fopen
        // is win/runtime.c's (UTF-8 paths, /wrap:fopen), UEFI's efi/machine.c's.
        // Each line starts with getpid's number: a program this one starts
        // inherits ZERO_TRACE_FILE, and its trace is named from another map.
        [DllImport("*"), SuppressGCTransition]
        internal static extern void* fopen(byte* path, byte* mode);

        [DllImport("*"), SuppressGCTransition]
        internal static extern nuint fwrite(void* buffer, nuint size, nuint count, void* file);

        [DllImport("*"), SuppressGCTransition]
        internal static extern int fclose(void* file);

        [DllImport("*"), SuppressGCTransition]
        internal static extern int getpid();
#endif

        // Gives the processor to another thread: a thread waiting for another
        // one's static constructor (ClassConstructorRunner) calls it between
        // checks. Windows and DOS get it from their runtime.c.
        [DllImport("*"), SuppressGCTransition]
        internal static extern int sched_yield();

#if WASM && INTERRUPTS
        [DllImport("*"), SuppressGCTransition]
        internal static extern int zero_core_number();

        [DllImport("*"), SuppressGCTransition]
        internal static extern int zero_in_interrupt();
#endif

        // Thread-local storage, for ObjectAllocator. pthread_key_t is an int
        // on Linux and a long on macOS: nuint holds either. Windows, DOS and
        // WebAssembly get these from their runtime.c or C library. The keys
        // made are remembered, for a native library to delete when it
        // unloads (ThreadKeys).
        internal static int pthread_key_create(nuint* key, void* destructor)
        {
            int result = KeyCreate(key, destructor);
#if !WASM
            if (result == 0)
                ThreadKeys.Add(*key, destructor);
#endif
            return result;
        }

        [DllImport("*", EntryPoint = "pthread_key_create"), SuppressGCTransition]
        private static extern int KeyCreate(nuint* key, void* destructor);

#if !WASM
        // UEFI gets it from its runtime.c.
        [DllImport("*"), SuppressGCTransition]
        internal static extern int pthread_key_delete(nuint key);
#endif

        [DllImport("*"), SuppressGCTransition]
        internal static extern void* pthread_getspecific(nuint key);

        [DllImport("*"), SuppressGCTransition]
        internal static extern int pthread_setspecific(nuint key, void* value);

        // ---- libm ----

        [DllImport("*"), SuppressGCTransition]
        internal static extern double fabs(double x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double sqrt(double x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double floor(double x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double ceil(double x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double trunc(double x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double rint(double x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double exp(double x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double log(double x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double log2(double x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double log10(double x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double sin(double x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double cos(double x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double tan(double x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double pow(double x, double y);

        [DllImport("*"), SuppressGCTransition]
        internal static extern double atan2(double x, double y);

#if !LLP64 // MathF.Abs says why
        [DllImport("*"), SuppressGCTransition]
        internal static extern float fabsf(float x);
#endif

        [DllImport("*"), SuppressGCTransition]
        internal static extern float sqrtf(float x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern float floorf(float x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern float ceilf(float x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern float truncf(float x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern float rintf(float x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern float expf(float x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern float logf(float x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern float sinf(float x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern float cosf(float x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern float tanhf(float x);

        [DllImport("*"), SuppressGCTransition]
        internal static extern float powf(float x, float y);
    }
}
