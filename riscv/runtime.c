// The native half of zerocore on 32-bit RISC-V microcontrollers (bare metal,
// machine mode): what only RISC-V has. The rest, the same on every
// microcontroller, is in arm/bare-metal.c, included below.
//
// The target is the RP2350's other pair of cores, Hazard3: RV32IMAC with the
// bit-manipulation extensions, and no floating-point unit, so float and
// double are done in software (libgcc). For now it runs in QEMU only, on its
// empty "none" machine (riscv/qemu.ld.in), with arm/semihost.c doing input, output,
// files, the clock and the exit code through the host. The C library is
// picolibc, the same as on Cortex-M.

#include <stdint.h>
#include <string.h>

// ---- interrupts ------------------------------------------------------------------
//
// Unlike a Cortex-M, a RISC-V core doesn't say which interrupt it is in. So
// the trap handler below notes the cause while it runs a handler, and
// arm/bare-metal.c reads it here: 0 for none.
static volatile uint32_t interrupt_cause;

static uint32_t current_exception(void) { return interrupt_cause; }

// ---- flash is read-only ----------------------------------------------------------
//
// String literals stay in flash (zero-bitcode wasm2riscv puts them in
// .rodata), and nothing may write to them. In QEMU the "flash" is RAM, so a
// write would go unnoticed: the physical memory protection makes it fault,
// as on a Cortex-M (arm/runtime.c). One entry covers the whole of flash,
// readable and executable, and is locked, which makes it apply in machine
// mode too. The layout keeps flash a power of two in size, aligned to it (a
// NAPOT region).

extern char __flash[], __flash_size[];

static void protect_flash(void)
{
    uint32_t start = (uint32_t)__flash, size = (uint32_t)__flash_size;
    if (size < 8 || (size & (size - 1)) || (start & (size - 1)))
        return;
    uint32_t address = (start | (size / 2 - 1)) >> 2;
    __asm__ volatile("csrw pmpaddr0, %0" ::"r"(address));
    uint32_t read;
    __asm__ volatile("csrr %0, pmpaddr0" : "=r"(read));
    if (read != address)
        return; // no PMP, or not that fine-grained
    // L (locked) | A = NAPOT | X | R: not W.
    __asm__ volatile("csrw pmpcfg0, %0" ::"r"(0x80u | 0x18u | 0x04u | 0x01u) : "memory");
}

// The shadow stack's guard (arm/bare-metal.c): the next PMP entry, no rights
// at all, locked like the flash's so it applies in machine mode. A power of
// two in size, aligned to it (NAPOT). Only where the flash's entry took.
static void protect_guard(uint32_t start, uint32_t size)
{
    uint32_t flash;
    __asm__ volatile("csrr %0, pmpcfg0" : "=r"(flash));
    if ((flash & 0xFFu) == 0 || size < 8 || (size & (size - 1)) || (start & (size - 1)))
        return;
    __asm__ volatile("csrw pmpaddr1, %0" ::"r"((start | (size / 2 - 1)) >> 2));
    // Entry 1's byte: L | A = NAPOT, no R, W or X.
    __asm__ volatile("csrs pmpcfg0, %0" ::"r"((0x80u | 0x18u) << 8) : "memory");
}

// ---- the timer, for lib/Board.cs ------------------------------------------------
//
// The machine timer every RISC-V core has: a 64-bit count (mtime) going up
// ZERO_MTIME_HZ times a second, and a compare register (mtimecmp) that raises
// the machine timer interrupt when the count reaches it. Where they are
// depends on the chip; env.sh says, per board. Each tick moves the compare
// register one period on and calls a C# method ([UnmanagedCallersOnly]).
// ZERO_MTIME 0: there is no timer (QEMU's empty machine, which arm/run.sh
// uses), and zero_tick_start says so.

#if !defined(ZERO_MTIME) || !defined(ZERO_MTIMECMP) || !defined(ZERO_MTIME_HZ)
#error ZERO_MTIME, ZERO_MTIMECMP and ZERO_MTIME_HZ come from env.sh
#endif

#define MTIME_LO (*(volatile uint32_t *)(ZERO_MTIME))
#define MTIME_HI (*(volatile uint32_t *)(ZERO_MTIME + 4))
#define MTIMECMP_LO (*(volatile uint32_t *)(ZERO_MTIMECMP))
#define MTIMECMP_HI (*(volatile uint32_t *)(ZERO_MTIMECMP + 4))

#define MIE_MTIE (1u << 7)       // mie: the machine timer interrupt
#define MSTATUS_MIE (1u << 3)    // mstatus: interrupts on
#define CAUSE_MACHINE_TIMER 0x80000007u

static void (*volatile tick_handler)(void);
static uint32_t tick_period;
static uint64_t tick_next;

static uint64_t mtime(void)
{
    uint32_t high, low;
    do {
        high = MTIME_HI;
        low = MTIME_LO;
    } while (MTIME_HI != high);
    return ((uint64_t)high << 32) | low;
}

// The high half first set past any count, so that no moment between the two
// stores compares lower than the count.
static void set_mtimecmp(uint64_t value)
{
    MTIMECMP_HI = 0xFFFFFFFFu;
    MTIMECMP_LO = (uint32_t)value;
    MTIMECMP_HI = (uint32_t)(value >> 32);
}

// Called by riscv_trap for every interrupt, with mcause.
void riscv_interrupt(uint32_t cause)
{
    if (cause != CAUSE_MACHINE_TIMER)
        return;
    tick_next += tick_period;
    set_mtimecmp(tick_next);
    void (*handler)(void) = tick_handler;
    if (handler) {
        interrupt_cause = cause;
        handler();
        interrupt_cause = 0;
    }
}

// From here on, static constructors run with interrupts held off
// (arm/bare-metal.c).
extern int32_t zero_handlers_started;
void zero_handlers_start(void);

// 0, or -1 if hz is too slow or too fast for the timer.
int zero_tick_start(int32_t hz, void (*handler)(void))
{
    if (ZERO_MTIME == 0 || hz <= 0)
        return -1;
    uint32_t period = (uint32_t)ZERO_MTIME_HZ / (uint32_t)hz;
    if (period < 2)
        return -1;
    zero_handlers_start();
    __asm__ volatile("csrc mie, %0" ::"r"(MIE_MTIE));
    tick_handler = handler;
    tick_period = period;
    tick_next = mtime() + period;
    set_mtimecmp(tick_next);
    __asm__ volatile("csrs mie, %0" ::"r"(MIE_MTIE));
    __asm__ volatile("csrs mstatus, %0" ::"r"(MSTATUS_MIE) : "memory");
    return 0;
}

void zero_tick_stop(void)
{
    __asm__ volatile("csrc mie, %0" ::"r"(MIE_MTIE) : "memory");
    if (ZERO_MTIME != 0)
        set_mtimecmp(UINT64_MAX);
    tick_handler = 0;
}

// The trap vector (mtvec, direct mode): every interrupt and exception comes
// here. It saves the registers a C function may change, and passes an
// interrupt (mcause's top bit set) to riscv_interrupt. An exception (a fault,
// a bad instruction) goes on, with every register as it was, to picolibc's
// _trap, which prints them and the cause, and exits with 1.
__attribute__((naked, aligned(4))) static void riscv_trap(void)
{
    __asm__ volatile(
        "addi    sp, sp, -64\n"
        "sw      ra, 0(sp)\n"
        "sw      t0, 4(sp)\n"
        "sw      t1, 8(sp)\n"
        "sw      t2, 12(sp)\n"
        "sw      a0, 16(sp)\n"
        "sw      a1, 20(sp)\n"
        "sw      a2, 24(sp)\n"
        "sw      a3, 28(sp)\n"
        "sw      a4, 32(sp)\n"
        "sw      a5, 36(sp)\n"
        "sw      a6, 40(sp)\n"
        "sw      a7, 44(sp)\n"
        "sw      t3, 48(sp)\n"
        "sw      t4, 52(sp)\n"
        "sw      t5, 56(sp)\n"
        "sw      t6, 60(sp)\n"
        "csrr    a0, mcause\n"
        "bgez    a0, 1f\n"
        "call    riscv_interrupt\n"
        "j       3f\n"
        // An exception: one zero_riscv_fault recognizes stops the program
        // with a message; any other goes on to _trap below.
        "1:\n"
        "csrr    a1, mtval\n"
        "addi    a2, sp, 64\n"
        "call    zero_riscv_fault\n"
        "3:\n"
        "lw      ra, 0(sp)\n"
        "lw      t0, 4(sp)\n"
        "lw      t1, 8(sp)\n"
        "lw      t2, 12(sp)\n"
        "lw      a0, 16(sp)\n"
        "lw      a1, 20(sp)\n"
        "lw      a2, 24(sp)\n"
        "lw      a3, 28(sp)\n"
        "lw      a4, 32(sp)\n"
        "lw      a5, 36(sp)\n"
        "lw      a6, 40(sp)\n"
        "lw      a7, 44(sp)\n"
        "lw      t3, 48(sp)\n"
        "lw      t4, 52(sp)\n"
        "lw      t5, 56(sp)\n"
        "lw      t6, 60(sp)\n"
        "addi    sp, sp, 64\n"
        // mcause again: the handler may have changed every register saved.
        "csrw    mscratch, t0\n"
        "csrr    t0, mcause\n"
        "bltz    t0, 2f\n"
        "csrr    t0, mscratch\n"
        "j       _trap\n"
        "2:\n"
        "csrr    t0, mscratch\n"
        "mret\n");
}

// Before anything else: interrupts and faults come to riscv_trap.
static void cpu_start(void)
{
    __asm__ volatile("csrw mtvec, %0" ::"r"((uint32_t)(uintptr_t)riscv_trap) : "memory");
}

// zerocore runs a static constructor with interrupts held off
// (ClassConstructorRunner, zerocore/Runtime/Startup.cs), as on the
// Cortex-M (arm/runtime.c): a handler never sees one half done.
uint32_t zero_irq_save(void)
{
    uint32_t mstatus;
    __asm__ volatile("csrrci %0, mstatus, 8" : "=r"(mstatus) :: "memory");
    return mstatus;
}

void zero_irq_restore(uint32_t mstatus)
{
    __asm__ volatile("csrs mstatus, %0" :: "r"(mstatus & 8u) : "memory");
}

#include "../arm/bare-metal.c"

// From riscv_trap, for an exception: a load or store access fault (mcause 5
// or 7) in the shadow stack's guard is the shadow stack running out.
void zero_riscv_fault(uint32_t cause, uint32_t address, uint32_t sp)
{
    if ((cause == 5 || cause == 7) && in_shadow_guard(address))
        shadow_stack_overflow(sp);
}

// ---- file positions are 64 bits (lib/File.cs) ------------------------------------
//
// lib/File.cs calls fseeko and ftello with 64-bit positions, as every other C
// library here takes them. Ubuntu's picolibc for RISC-V has a 32-bit off_t,
// so the program's own calls are renamed to these (riscv/compile.sh, with
// objcopy), which stand in front of it. Not with the linker's --wrap: that
// would catch the C library's own calls too (fopen's seek to the end for
// "a", with a 32-bit offset). A position past what 32 bits hold fails as the
// C library fails one past its own limit: -1 with EOVERFLOW (75).
#include <errno.h>
#include <stdio.h>

int zero_fseeko64(FILE *stream, int64_t offset, int origin)
{
    if (offset != (off_t)offset) {
        errno = 75;
        return -1;
    }
    return fseeko(stream, (off_t)offset, origin);
}

int64_t zero_ftello64(FILE *stream) { return ftello(stream); }

// ---- fibers (lib/Fibers.cs) ------------------------------------------------------
//
// Switching from one stack to another: save the registers a function must
// keep (s0-s11 and ra; there are no floating-point ones), change stacks,
// restore them. There is no stack limit register, as there is on the Cortex-M33:
// Fibers.cs's pattern below each stack is what catches an overflow.
//
// A fiber's memory is laid out as on Cortex-M (arm/runtime.c): the shadow
// stack in its bottom quarter, growing up, the machine stack above, growing
// down.
//
// The frame a switch leaves, from the saved sp up (64 bytes, keeping sp
// 16-byte aligned):
//   0   ra: where the switch returns to
//   4   s0-s11
// An interrupt arriving while a fiber runs uses the fiber's stack for its
// own frame and its handler's: leave room for that.

// a0: where to store this stack's pointer; a1: the stack pointer to resume.
__attribute__((naked)) void ZeroFiberSwitch(void **save, void *resume)
{
    __asm__ volatile(
        "addi    sp, sp, -64\n"
        "sw      ra, 0(sp)\n"
        "sw      s0, 4(sp)\n"
        "sw      s1, 8(sp)\n"
        "sw      s2, 12(sp)\n"
        "sw      s3, 16(sp)\n"
        "sw      s4, 20(sp)\n"
        "sw      s5, 24(sp)\n"
        "sw      s6, 28(sp)\n"
        "sw      s7, 32(sp)\n"
        "sw      s8, 36(sp)\n"
        "sw      s9, 40(sp)\n"
        "sw      s10, 44(sp)\n"
        "sw      s11, 48(sp)\n"
        "sw      sp, 0(a0)\n"
        "mv      sp, a1\n"
        "lw      ra, 0(sp)\n"
        "lw      s0, 4(sp)\n"
        "lw      s1, 8(sp)\n"
        "lw      s2, 12(sp)\n"
        "lw      s3, 16(sp)\n"
        "lw      s4, 20(sp)\n"
        "lw      s5, 24(sp)\n"
        "lw      s6, 28(sp)\n"
        "lw      s7, 32(sp)\n"
        "lw      s8, 36(sp)\n"
        "lw      s9, 40(sp)\n"
        "lw      s10, 44(sp)\n"
        "lw      s11, 48(sp)\n"
        "addi    sp, sp, 64\n"
        "ret\n");
}

// Where a new fiber's first switch returns to: s0 its argument, s1 its entry,
// s2 its shadow stack. The entry is an ordinary C# method, which takes its
// shadow stack as a hidden first argument. It never returns: it switches
// away for good.
__attribute__((naked)) static void ZeroFiberStart(void)
{
    __asm__ volatile(
        "mv      a0, s2\n"
        "mv      a1, s0\n"
        "jalr    s1\n"
        "unimp\n");
}

// top: the stack's top; bottom: its lowest byte, where Fibers.cs's pattern
// (64 bytes) starts. Returns the stack pointer to give ZeroFiberSwitch.
void *ZeroFiberInit(char *top, char *bottom, void (*entry)(void *), void *argument)
{
    uintptr_t stack_top = (uintptr_t)top & ~(uintptr_t)15;
    uint32_t *frame = (uint32_t *)(stack_top - 64);
    char *shadow = bottom + 64;
    memset(frame, 0, 64);
    frame[0] = (uint32_t)(uintptr_t)ZeroFiberStart; // ra
    frame[1] = (uint32_t)(uintptr_t)argument;       // s0
    frame[2] = (uint32_t)(uintptr_t)entry;          // s1
    frame[3] = (uint32_t)(uintptr_t)shadow;         // s2
    return frame;
}
