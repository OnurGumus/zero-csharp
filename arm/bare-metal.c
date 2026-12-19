// The part of zerocore's native half that every microcontroller shares,
// whatever its processor: included by arm/runtime.c (Cortex-M) and
// riscv/runtime.c (32-bit RISC-V), which define, before including it:
//
//   static uint32_t current_exception(void)
//       the interrupt being handled, 0 for none (Cortex-M: IPSR)
//   static void cpu_start(void)
//       what the processor needs before anything else runs (Cortex-M: VTOR)
//   static void protect_flash(void)
//       makes flash read-only, after zero_start (see arm/runtime.c)
//   uint32_t zero_irq_save(void), void zero_irq_restore(uint32_t)
//       mask interrupts on this core and restore the previous mask
//
// The C# code is NativeAOT-LLVM's WebAssembly bitcode, compiled by clang for
// the processor, as for DOS (dos/runtime.c): 32-bit little-endian on both
// sides, so the bitcode needs no rewriting. Managed code passes its "shadow
// stack" as a hidden first argument and expects the same few native
// functions as on WebAssembly (wasm/runtime.c).
//
// The C library is picolibc: its startup code copies .data from flash, clears
// .bss, calls main and passes main's result to exit.

#include <stdlib.h>
#include <string.h>
#include <stdint.h>
#include <unistd.h>

// picolibc has no roundeven. rint rounds the same way: to nearest, ties to
// even, the mode a program starts in and never leaves.
double roundeven(double x) { return __builtin_rint(x); }
float roundevenf(float x) { return __builtin_rintf(x); }

static void fatal(const char *message)
{
    write(2, message, strlen(message));
    abort();
}

// ---- the terminal ---------------------------------------------------------------
//
// Console.ReadKey and KeyAvailable (lib/InKeys.cs) ask for raw mode with
// these. A board's standard input is a semihosting file or console, not a
// terminal, so ReadKey reads the next character of it. Weak, in case the C
// library has some of them.

struct pollfd {
    int fd;
    short events, revents;
};

__attribute__((weak)) int isatty(int fd)
{
    (void)fd;
    return 0;
}

__attribute__((weak)) int tcgetattr(int fd, void *termios)
{
    (void)fd;
    (void)termios;
    return -1;
}

__attribute__((weak)) int tcsetattr(int fd, int when, const void *termios)
{
    (void)fd;
    (void)when;
    (void)termios;
    return -1;
}

__attribute__((weak)) void cfmakeraw(void *termios) { (void)termios; }

// Standard input can always be read: there is a next character, or the end.
__attribute__((weak)) int poll(struct pollfd *fds, unsigned long count, int timeout)
{
    (void)timeout;
    for (unsigned long i = 0; i < count; i++)
        fds[i].revents = fds[i].events & 1;
    return (int)count;
}

// ---- threads: there are none (see dos/runtime.c) --------------------------------

#define MAX_KEYS 8
static void *key_values[MAX_KEYS];
static unsigned key_count;

int pthread_create(void *thread, void *attributes, void *(*start)(void *), void *argument)
{
    (void)thread; (void)attributes; (void)start; (void)argument;
    return 38; // ENOSYS
}

// lib/Threads.cs sets a thread's stack size first: nothing to set here.
int pthread_attr_init(void *attributes) { (void)attributes; return 0; }
int pthread_attr_setstacksize(void *attributes, __SIZE_TYPE__ size) { (void)attributes; (void)size; return 0; }
int pthread_attr_getstacksize(void *attributes, __SIZE_TYPE__ *size) { (void)attributes; *size = 0; return 0; }
int pthread_attr_destroy(void *attributes) { (void)attributes; return 0; }

// No pipes (lib/FileAsync.cs then reads and writes files without its I/O
// thread, blocking, as there are no threads either).
int pipe(int fds[2])
{
    (void)fds;
    return -1;
}

int sched_yield(void) { return 0; }

int pthread_join(void *thread, void **result)
{
    (void)thread; (void)result;
    return 3; // ESRCH
}

int pthread_key_create(unsigned *key, void (*destructor)(void *))
{
    (void)destructor;
    if (key_count == MAX_KEYS)
        return 11; // EAGAIN
    *key = key_count++;
    return 0;
}

void *pthread_getspecific(unsigned key) { return key < key_count ? key_values[key] : 0; }

int pthread_setspecific(unsigned key, void *value)
{
    if (key >= key_count)
        return 22; // EINVAL
    key_values[key] = value;
    return 0;
}

int get_nprocs(void) { return 1; }

// ---- random bytes: none to give (lib/CryptoRandom.cs throws) -------------------

int getentropy(void *buffer, size_t length) { (void)buffer; (void)length; return -1; }

// ZeroRootCertificate, for lib/CryptoX509Chain.cs: the system's trusted root
// certificates one at a time. Only Windows keeps them where this can ask
// (win/runtime.c); elsewhere there are none here, and X509Chain reads a PEM
// bundle instead.
const void *ZeroRootCertificate(const void *previous, const unsigned char **data, int *length)
{
    (void)previous; (void)data; (void)length;
    return 0;
}

// Directories, for lib/Directory.cs: there are none to list here, so opendir
// finds nothing. (X509Chain's search for the system's root certificates looks
// for Android's directory of them and links these in.)
void *opendir(const char *path) { (void)path; return 0; }
void *readdir64(void *dir) { (void)dir; return 0; }
int closedir(void *dir) { (void)dir; return -1; }

// ---- the hardware, for lib/Board.cs ---------------------------------------------
//
// C# reaches the chip's registers through these, not through its own pointer
// reads and writes: the compiler may combine, reorder or hoist those out of a
// loop (on the C64 a polling loop stopped reading), and here each access is
// exactly one load or store, where it's written.

uint32_t ZeroRegisterRead32(uintptr_t address) { return *(volatile uint32_t *)address; }
void ZeroRegisterWrite32(uintptr_t address, uint32_t value) { *(volatile uint32_t *)address = value; }

// Volatile.Read and Write (zerocore/System/Threading.cs): an atomic load
// that orders later accesses after it (acquire), an atomic store that orders
// earlier ones before it (release). On Cortex-M zero-bitcode's arm-ir puts
// that load or store in place of each call, as it does Board's above, so
// these are only called by code it hasn't rewritten; RISC-V calls them.
uint32_t ZeroVolatileRead8(const void *location) { return __atomic_load_n((const volatile uint8_t *)location, __ATOMIC_ACQUIRE); }
uint32_t ZeroVolatileRead16(const void *location) { return __atomic_load_n((const volatile uint16_t *)location, __ATOMIC_ACQUIRE); }
uint32_t ZeroVolatileRead32(const void *location) { return __atomic_load_n((const volatile uint32_t *)location, __ATOMIC_ACQUIRE); }
void ZeroVolatileWrite8(void *location, uint32_t value) { __atomic_store_n((volatile uint8_t *)location, (uint8_t)value, __ATOMIC_RELEASE); }
void ZeroVolatileWrite16(void *location, uint32_t value) { __atomic_store_n((volatile uint16_t *)location, (uint16_t)value, __ATOMIC_RELEASE); }
void ZeroVolatileWrite32(void *location, uint32_t value) { __atomic_store_n((volatile uint32_t *)location, value, __ATOMIC_RELEASE); }

// Volatile and Interlocked barriers. arm-ir replaces these with LLVM
// fences on Cortex-M. RISC-V calls them directly.
void ZeroReadBarrier(void) { __atomic_thread_fence(__ATOMIC_ACQUIRE); }
void ZeroWriteBarrier(void) { __atomic_thread_fence(__ATOMIC_RELEASE); }
void ZeroMemoryBarrier(void) { __atomic_thread_fence(__ATOMIC_SEQ_CST); }

// Neither Cortex-M nor RV32 has a 64-bit atomic instruction. Mask interrupts
// before taking the lock so a handler cannot spin on its own core's lock.
// On the Pico 2 both cores use the same 32-bit lock for all five operations.
// Use RAM as the pico-sdk does: RP2350-E2 can release SIO spinlocks on an
// unrelated write. The Uno R4 (Cortex-M4) has only one core.
#if defined(__riscv) || defined(__ARM_ARCH_8M_MAIN__) || defined(__ARM_ARCH_8_1M_MAIN__)
#define ZERO_DUAL_CORE
static uint32_t atomic64_lock;
#endif

static uint32_t atomic64_enter(void)
{
    uint32_t saved = zero_irq_save();
    ZeroMemoryBarrier();
#ifdef ZERO_DUAL_CORE
    while (__atomic_exchange_n(&atomic64_lock, 1u, __ATOMIC_ACQUIRE))
        ;
#endif
    return saved;
}

static void atomic64_exit(uint32_t saved)
{
#ifdef ZERO_DUAL_CORE
    __atomic_store_n(&atomic64_lock, 0u, __ATOMIC_RELEASE);
#endif
    ZeroMemoryBarrier();
    zero_irq_restore(saved);
}

uint64_t ZeroVolatileRead64(const void *location)
{
    uint32_t saved = atomic64_enter();
    uint64_t value = *(const volatile uint64_t *)location;
    atomic64_exit(saved);
    return value;
}

void ZeroVolatileWrite64(void *location, uint64_t value)
{
    uint32_t saved = atomic64_enter();
    *(volatile uint64_t *)location = value;
    atomic64_exit(saved);
}

uint64_t ZeroAtomicCompareExchange64(uint64_t *location, uint64_t value, uint64_t comparand)
{
    uint32_t saved = atomic64_enter();
    uint64_t original = *(volatile uint64_t *)location;
    if (original == comparand)
        *(volatile uint64_t *)location = value;
    atomic64_exit(saved);
    return original;
}

uint64_t ZeroAtomicExchange64(uint64_t *location, uint64_t value)
{
    uint32_t saved = atomic64_enter();
    uint64_t original = *(volatile uint64_t *)location;
    *(volatile uint64_t *)location = value;
    atomic64_exit(saved);
    return original;
}

uint64_t ZeroAtomicAdd64(uint64_t *location, uint64_t value)
{
    uint32_t saved = atomic64_enter();
    uint64_t original = *(volatile uint64_t *)location;
    *(volatile uint64_t *)location = original + value;
    atomic64_exit(saved);
    return original;
}

// Interlocked's 32-bit operations (zerocore/System/Threading.cs), each
// returning what the variable held (Interlocked.Add adds the value again to
// return the new one): an exclusive load and store (Cortex-M) or an AMO /
// LR-SC pair (RISC-V), between full barriers. arm-ir replaces calls to these
// too.
uint32_t ZeroAtomicCompareExchange32(uint32_t *location, uint32_t value, uint32_t comparand)
{
    __atomic_compare_exchange_n(location, &comparand, value, 0, __ATOMIC_SEQ_CST, __ATOMIC_SEQ_CST);
    return comparand;
}
uint32_t ZeroAtomicExchange32(uint32_t *location, uint32_t value)
{
    return __atomic_exchange_n(location, value, __ATOMIC_SEQ_CST);
}
uint32_t ZeroAtomicAdd32(uint32_t *location, uint32_t value)
{
    return __atomic_fetch_add(location, value, __ATOMIC_SEQ_CST);
}

void zero_wait_for_interrupt(void) { __asm__ volatile("wfi" ::: "memory"); }

// ---- entry -------------------------------------------------------------------

int __managed__Main(int argc, char **argv);

// Sets up the machine and may change the arguments (each board's file:
// arm/semihost.c, arm/rp2350.c, riscv/semihost.c).
void zero_start(int *argc, char ***argv);

#ifdef ZERO_STACK_CHECK
static void stack_check_start(void);
#endif
static void guard_shadow_stack(void);

int main(int argc, char **argv)
{
    cpu_start();
    zero_start(&argc, &argv);
    protect_flash();
#ifdef ZERO_STACK_CHECK
    stack_check_start();
#endif
    guard_shadow_stack();
    return __managed__Main(argc, argv);
}

extern char __ReadyToRunHeader[];

void *ZeroGetModuleHeader(void *shadowStack)
{
    (void)shadowStack;
    return __ReadyToRunHeader;
}

// ---- transitions between native and managed code (see wasm/runtime.c) --------

// Managed code's locals that hold references live here, not on the machine
// stack. 16 KB of the RP2350's 520 KB by default; build.sh sets less for
// smaller chips.
#ifndef SHADOW_STACK_SIZE
#define SHADOW_STACK_SIZE (16 << 10)
#endif

// Running off the shadow stack's end would overwrite the statics after it
// without a word: wrong answers, then a crash at some other place. So it is
// followed by a guard, SHADOW_GUARD bytes nothing may write to (each
// processor's protect_guard: the MPU, the PMP), and a write there stops the
// program saying the shadow stack ran out. A sixteenth of the stack: a
// frame bigger than that could still jump over it. A power of two, aligned
// to its size, as an ARMv7-M MPU region must be.
#ifndef SHADOW_GUARD
#define SHADOW_GUARD (SHADOW_STACK_SIZE / 16)
#endif
static char shadow_stack[SHADOW_STACK_SIZE + SHADOW_GUARD] __attribute__((aligned(SHADOW_GUARD)));

// Whether address is in the guard (each processor's fault handler asks).
static int in_shadow_guard(uint32_t address)
{
    uint32_t guard = (uint32_t)(shadow_stack + SHADOW_STACK_SIZE);
    return address - guard < SHADOW_GUARD;
}

// After the stack check fills the stack (the guard isn't part of it).
static void guard_shadow_stack(void) { protect_guard((uint32_t)(shadow_stack + SHADOW_STACK_SIZE), SHADOW_GUARD); }

// sp: the machine stack's pointer when the fault came. The machine stack
// grows down from the top of RAM and can reach the guard too, after running
// through everything below it: then it's the one that ran out.
// Short: every program carries it (docs/how-to/platforms/build-for-microcontrollers.md
// says what to do).
static const char shadow_overflow_message[] = "Stack overflow: the shadow stack (C# locals holding references) ran out\n";

static void shadow_stack_overflow(uint32_t sp)
{
    uint32_t guard = (uint32_t)(shadow_stack + SHADOW_STACK_SIZE);
    if (sp - guard < SHADOW_GUARD + 256)
        fatal("Stack overflow: the machine stack ran out\n");
    fatal(shadow_overflow_message);
}

// An interrupt handler written in C# needs one of its own: it can interrupt
// managed code anywhere, and must leave that code's frames alone. Handlers
// don't interrupt each other (they all have the same priority), so one is
// enough. A quarter of the other.
//
// Only a program with handlers pays for it: the array's section is referenced
// by zero_handlers_start alone, which only the code that attaches a handler
// (a tick, an interrupt line) calls, so --gc-sections drops the array, and
// that code, from every other program. (A static 1 KB of the Uno R4's 32 KB
// of RAM in every program, before.) It is no malloc: a program that has
// filled its heap can still attach a handler.
#define INTERRUPT_SHADOW_SIZE (SHADOW_STACK_SIZE / 4)
static char interrupt_shadow_storage[INTERRUPT_SHADOW_SIZE] __attribute__((aligned(16)));
static char *interrupt_shadow_stack;
int32_t zero_handlers_started;
#ifdef ZERO_STACK_CHECK
static void stack_check_fill_interrupt(void);
#endif

// Called by every runtime's first attach, before an interrupt can come:
// from then on interrupts run on their own shadow stack, and static
// constructors with interrupts held off (see zero_cctor_begin). The two
// are set together, so no interrupt can find one without the other.
// Not static: each runtime.c calls it.
void zero_handlers_start(void)
{
    if (zero_handlers_started)
        return;
    interrupt_shadow_stack = interrupt_shadow_storage;
#ifdef ZERO_STACK_CHECK
    stack_check_fill_interrupt();
#endif
    zero_handlers_started = 1;
}

// One shadow stack for every C# handler holds only while none interrupts
// another. A processor's runtime that can tell (arm/runtime.c: ICSR's
// RETTOBASE) points this at its check once a program has handlers; null
// otherwise, and on RISC-V. Not static: clang would see it can hold only one
// function and call that directly, linking it into every program.
void (*zero_nesting_check)(void);

// Set once a program has a C# interrupt handler (ticks, Interrupts.Attach;
// each processor's runtime.c sets it). From then on zerocore runs a static
// constructor with this core's interrupts held off (ClassConstructorRunner,
// zerocore/Runtime/Startup.cs), so a handler never finds one half done.
// Before, nothing interrupts C# code, and a constructor runs with
// interrupts on: so a program without handlers never waits for one, and a
// long one delays nothing. Not static, for the reason above.
// zero_irq_save/restore are the including file's.
uint32_t zero_cctor_begin(void)
{
    return zero_handlers_started ? zero_irq_save() : 0xffffffffu;
}

void zero_cctor_end(uint32_t saved)
{
    if (saved != 0xffffffffu)
        zero_irq_restore(saved);
}

// The RP2350's second core (lib/Multicore.cs) has shadow stacks of its own,
// which arm/rp2350.c points this at when it starts the core (so only
// programs that start it have them); which core is running is in SIO's
// CPUID. Null on every other board.
struct zero_core_stacks { void *shadow, *interrupt_shadow; };
struct zero_core_stacks *zero_core1_stacks;

// The core running: 0, or 1 once the second has been started.
int32_t zero_core_number(void)
{
    return zero_core1_stacks ? (int32_t)*(volatile uint32_t *)0xd0000000 : 0;
}

int32_t zero_in_interrupt(void)
{
    return current_exception() != 0;
}

// Where C calls into C#: from main, or from an interrupt. A fiber starts
// differently: each processor's ZeroFiberStart passes its entry its shadow
// stack.
static void *entry_shadow_stack(void)
{
    uint32_t exception = current_exception();
    if (exception && zero_nesting_check)
        zero_nesting_check();
    if (zero_core1_stacks && *(volatile uint32_t *)0xd0000000 == 1)
        return exception ? zero_core1_stacks->interrupt_shadow : zero_core1_stacks->shadow;
    if (exception && !interrupt_shadow_stack)
        fatal("An interrupt came in a program that attached no handler\n");
    return exception ? interrupt_shadow_stack : shadow_stack;
}

// The program's entry point, which has a catch or fault block to register.
void *RhpReversePInvokeAndPushSparseVirtualUnwindFrame(void *frame, void *a, void *b)
{
    (void)frame; (void)a; (void)b;
    return entry_shadow_stack();
}

void RhpReversePInvokeReturnAndPopSparseVirtualUnwindFrame(void *frame) { (void)frame; }

// Any other [UnmanagedCallersOnly] method, such as an interrupt handler.
void *RhpReversePInvoke(int32_t unused)
{
    (void)unused;
    return entry_shadow_stack();
}

void RhpReversePInvokeReturn(void *frame) { (void)frame; }

#ifdef ZERO_STACK_CHECK
// ZERO_STACK_CHECK (zerocore/native/stack-check.h): the machine stack is
// picolibc's, [__stack_bottom, __stack) at the top of RAM (__stack_size in
// the board's linker script); the shadow stacks are the two above.
#define ZERO_STACK_WRITE(text, length) write(2, text, length)
#include "stack-check.h"
extern unsigned char __stack_bottom[], __stack[];

// exit, instead of picolibc's (crt0 calls it with Main's result, and so does
// Environment.Exit): picolibc's atexit would bring a writable section that
// lands in .text. Nothing here needs what its exit does besides.
void exit(int code)
{
    int close = zero_stack_check("machine stack",
        zero_stack_used_down(__stack_bottom, __stack), (unsigned long)(__stack - __stack_bottom));
    close |= zero_stack_check("shadow stack",
        zero_stack_used_up((unsigned char *)shadow_stack, (unsigned char *)shadow_stack + SHADOW_STACK_SIZE),
        SHADOW_STACK_SIZE);
    if (interrupt_shadow_stack)
        close |= zero_stack_check("interrupt shadow stack",
            zero_stack_used_up((unsigned char *)interrupt_shadow_stack,
                (unsigned char *)interrupt_shadow_stack + INTERRUPT_SHADOW_SIZE),
            INTERRUPT_SHADOW_SIZE);
    _exit(close ? 134 : code);
}

// Before Main: the machine stack below this function's frame (less a
// margin for the frames filling it), and all of both shadow stacks.
static void stack_check_start(void)
{
    zero_stack_fill(__stack_bottom, (unsigned char *)__builtin_frame_address(0) - 64);
    zero_stack_fill((unsigned char *)shadow_stack, (unsigned char *)shadow_stack + SHADOW_STACK_SIZE);
}

// The same for the interrupt shadow stack, when it is made.
static void stack_check_fill_interrupt(void)
{
    zero_stack_fill((unsigned char *)interrupt_shadow_stack,
        (unsigned char *)interrupt_shadow_stack + INTERRUPT_SHADOW_SIZE);
}
#endif

void RhpPushSparseVirtualUnwindFrame(void *frame, void *table, unsigned index)
{
    (void)frame; (void)table; (void)index;
}

void RhpPopSparseVirtualUnwindFrame(void) {}

int RhpTrapThreads;
void RhpPInvoke(void *frame) { (void)frame; }
void RhpPInvokeReturn(void *frame) { (void)frame; }

int RhpExceptionThrown;

int RhpHandleExceptionWasmCatch(void *a, void *b)
{
    (void)a; (void)b;
    fatal("zero mode: exception thrown\n");
    return 0;
}

void RhpHandleUnhandledException(void *a, void *b)
{
    (void)a; (void)b;
    fatal("zero mode: unhandled exception\n");
}

void RhpAssignRef(void **destination, void *reference) { *destination = reference; }
void RhpCheckedAssignRef(void **destination, void *reference) { *destination = reference; }
// Says so, as every other way out does: an exit code 134 with nothing printed
// is then the emulator's, not the program's.
void RhpInitialDynamicInterfaceDispatch(void) { fatal("zero mode: an interface call no type answers\n"); }

// ---- memory: no pages (fibers, lib/ArenaGuard.cs) --------------------------------
//
// There's no memory protection to make a guard page with (an MPU or PMP has
// too few regions for one per fiber), so getpagesize reports 1 KB: Fibers.cs
// reserves that much below each stack, which an overflow lands in before
// anything else, and sizes stacks for a small machine. mprotect does nothing.

int getpagesize(void) { return 1024; }

int mprotect(void *address, size_t length, int protection)
{
    (void)address; (void)length; (void)protection;
    return 0;
}

// lib/ArenaGuard.cs (Arena.PageProtection) asks for pages with mmap and for
// faults with sigaction. A microcontroller has no pages, so mmap fails,
// and page protection stays off.
void *mmap(void *address, size_t length, int protection, int flags, int file, long long offset)
{
    (void)address; (void)length; (void)protection; (void)flags; (void)file; (void)offset;
    return (void *)-1;
}

int sigaction(int signal, const void *action, void *previous)
{
    (void)signal; (void)action; (void)previous;
    return -1;
}

// zerocore/Runtime/SignalChain.cs, which calls a handler sigaction set: as
// sigaction sets none here, these are never called.
int pthread_sigmask(int how, const void *set, void *previous)
{
    (void)how; (void)set; (void)previous;
    return -1;
}

int raise(int signal)
{
    (void)signal;
    return -1;
}

// Weak: a board with a timer to wake it does better (arm/rp2350.c sleeps on
// TIMER0's alarm).
__attribute__((weak)) int usleep(useconds_t microseconds)
{
    struct { int64_t seconds, nanoseconds; } now;
    extern int clock_gettime(int clock, void *timespec);
    clock_gettime(1, &now);
    int64_t until = now.seconds * 1000000 + now.nanoseconds / 1000 + microseconds;
    do
        clock_gettime(1, &now);
    while (now.seconds * 1000000 + now.nanoseconds / 1000 < until);
    return 0;
}

// Catch.Run (zerocore/Runtime/Catch.cs): a throw inside body jumps back
// here through ZeroCatchJump, and ZeroCatchCall returns as if body had.
// picolibc's setjmp saves what a function must keep for its caller. Managed
// code passes its shadow stack first (see wasm/runtime.c); body gets the
// caller's.
//
// An interrupt handler written in C# runs on top of the code it interrupted
// and finds that code's marks. A throw in the handler mustn't jump to one:
// the processor would be left inside the interrupt, with later ones never
// served. So a mark remembers which interrupt it was made in (0 for none),
// and ZeroCatchJump returns when it's called from another: the throw then
// ends the program with its message, as it does with no Catch.Run. A
// handler's own Catch.Run works.
#include <setjmp.h>

// Catch.Run's chain of marks, the innermost first (zerocore/Runtime/Catch.cs
// keeps it here): one per core. One core here; arm/rp2350.c gives each of
// the real Pico 2's two cores its own.
__attribute__((weak)) void **ZeroCatchChain(void)
{
    static void *chain;
    return &chain;
}

struct catch_mark
{
    jmp_buf buffer;
    uint32_t exception;
};

void ZeroCatchCall(void *shadowStack, void **saved, void (*body)(void *, void *), void *argument)
{
    struct catch_mark mark;
    mark.exception = current_exception();
    *saved = &mark;
    if (setjmp(mark.buffer) == 0)
        body(shadowStack, argument);
}

void ZeroCatchJump(void *shadowStack, void *saved)
{
    struct catch_mark *mark = saved;
    (void)shadowStack;
    if (mark->exception == current_exception())
        longjmp(mark->buffer, 1);
}

// ---- lib/FileSystem.cs ----------------------------------------------------

// Which system this is: 8 for Arm and 12 for RISC-V microcontrollers.
#if defined(__riscv)
int ZeroSystem(void) { return 12; }
#else
int ZeroSystem(void) { return 8; }
#endif

// File.Exists calls stat only on Linux, macOS, Windows and WebAssembly; here
// it opens the file instead. These are there for the link, and always fail.
static int file_system_errno;
int *__errno_location(void) { return &file_system_errno; }
int __xstat64(int version, const char *path, void *out) { (void)version; (void)path; (void)out; file_system_errno = 38; return -1; }
int __lxstat64(int version, const char *path, void *out) { (void)version; (void)path; (void)out; file_system_errno = 38; return -1; }
// Directories, moving and the working directory (Directory, File.Move):
// there for the link too, so a program that uses them builds here and gets
// a FileError instead of a link error (scripts/shim-coverage).
int mkdir(const char *path, uint32_t mode) { (void)path; (void)mode; file_system_errno = 38; return -1; }
int rmdir(const char *path) { (void)path; file_system_errno = 38; return -1; }
int rename(const char *from, const char *to) { (void)from; (void)to; file_system_errno = 38; return -1; }
char *getcwd(char *buffer, size_t size) { (void)buffer; (void)size; file_system_errno = 38; return 0; }
// Environment.ProcessPath asks for "/proc/self/exe": no such link here, so it
// answers null (as UEFI's efi/runtime.c does).
ssize_t readlink(const char *restrict path, char *restrict buffer, size_t size) { (void)path; (void)buffer; (void)size; return -1; }
int chdir(const char *path) { (void)path; file_system_errno = 38; return -1; }
