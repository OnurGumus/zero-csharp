// The native half of zerocore on Cortex-M microcontrollers (bare metal): what
// only a Cortex-M has. The rest, the same on every microcontroller, is in
// arm/bare-metal.c, included below.
//
// The C library is Arm Toolchain for Embedded's picolibc. This file is what
// every Cortex-M program has. The rest depends on where it runs, and is
// linked in from one of:
//
//   arm/semihost.c  in QEMU (or with a debugger attached): input, output,
//                   files, the clock and the exit code go to the host
//   arm/rp2350.c    on a real Raspberry Pi Pico 2: its clocks, a UART
//                   console and a timer
//
// Each defines zero_start, which main calls first.

#include <stdint.h>
#include <string.h>

// The number of the exception being handled (IPSR), 0 for none.
static uint32_t current_exception(void)
{
    uint32_t exception;
    __asm__ volatile("mrs %0, ipsr" : "=r"(exception));
    return exception;
}

// picolibc's vector table: where the processor finds each interrupt's
// handler (arm_systick_isr among them).
extern char __interrupt_vector[];
#define SCB_VTOR (*(volatile uint32_t *)0xE000ED08)

// The processor looks for interrupt handlers where VTOR points, which isn't
// necessarily here: the RP2350's boot ROM leaves it at the start of RAM, and
// an interrupt would then jump to an address read from data.
static void cpu_start(void)
{
    SCB_VTOR = (uint32_t)__interrupt_vector;
    __asm__ volatile("dsb\n\tisb" ::: "memory");
}

// ---- flash is read-only ----------------------------------------------------------
//
// String literals stay in flash (zero-bitcode wasm2arm puts them in .rodata).
// Nothing may write to them, and on a real chip a write to flash is lost or
// faults. In QEMU the "flash" is RAM, though, so a write would go unnoticed.
// The memory protection unit makes it fault in both places: one region, the
// whole of flash, read-only; everything else keeps its default rights.

extern char __boot_flash[], __flash[], __flash_size[];

#define MPU_TYPE (*(volatile uint32_t *)0xE000ED90)
#define MPU_CTRL (*(volatile uint32_t *)0xE000ED94)
#define MPU_RNR (*(volatile uint32_t *)0xE000ED98)
#define MPU_RBAR (*(volatile uint32_t *)0xE000ED9C)
#define MPU_CTRL_ENABLE 1u
#define MPU_CTRL_PRIVDEFENA 4u // the default memory map where no region is

static void protect_flash(void)
{
    uint32_t start = (uint32_t)__boot_flash;
    uint32_t end = (uint32_t)__flash + (uint32_t)__flash_size; // just past it
    if (((MPU_TYPE >> 8) & 0xFF) == 0)
        return; // no MPU
    MPU_CTRL = 0;
    MPU_RNR = 0;
#if defined(__ARM_ARCH_8M_MAIN__) || defined(__ARM_ARCH_8_1M_MAIN__)
    // ARMv8-M (Cortex-M33): a region is a start and a last address, 32 bytes apart.
    // Attribute 0: normal memory, write-through, as flash is.
    *(volatile uint32_t *)0xE000EDC0 = 0xAA;                  // MPU_MAIR0
    MPU_RBAR = (start & ~31u) | (3u << 1);                      // AP = read-only
    *(volatile uint32_t *)0xE000EDA0 = ((end - 1) & ~31u) | 1u; // MPU_RLAR: attribute 0, enabled
#else
    // ARMv7-M (Cortex-M4): a region is a power of two in size, aligned to it.
    uint32_t log2 = 5;
    while (log2 < 32 && (1u << log2) < end - start)
        log2++;
    if (start & ((1u << log2) - 1))
        return;
    MPU_RBAR = start;
    // AP = 110: read-only; C: write-through; SIZE = log2 - 1; enabled.
    *(volatile uint32_t *)0xE000EDA0 = (6u << 24) | (1u << 17) | ((log2 - 1) << 1) | 1u; // MPU_RASR
#endif
    MPU_CTRL = MPU_CTRL_ENABLE | MPU_CTRL_PRIVDEFENA;
    __asm__ volatile("dsb\n\tisb" ::: "memory");
}

// The shadow stack's guard (arm/bare-metal.c): MPU region 1, which writes
// fault in (ARMv8-M has no way to stop privileged reads; ARMv7-M stops
// both). MemManage faults on, so arm_memmanage_isr below sees the address.
// Only where protect_flash turned the MPU on.
#define SCB_SHCSR (*(volatile uint32_t *)0xE000ED24)

static void protect_guard(uint32_t start, uint32_t size)
{
    if ((MPU_CTRL & MPU_CTRL_ENABLE) == 0 || size < 32 || (size & (size - 1)) || (start & (size - 1)))
        return;
    MPU_RNR = 1;
#if defined(__ARM_ARCH_8M_MAIN__) || defined(__ARM_ARCH_8_1M_MAIN__)
    MPU_RBAR = start | (2u << 1) | 1u;                                // AP = read-only, privileged; XN
    *(volatile uint32_t *)0xE000EDA0 = ((start + size - 1) & ~31u) | 1u; // MPU_RLAR: attribute 0, enabled
#else
    MPU_RBAR = start;
    uint32_t log2 = 5;
    while ((1u << log2) < size)
        log2++;
    // XN; AP = 000: no access; C; SIZE = log2 - 1; enabled.
    *(volatile uint32_t *)0xE000EDA0 = (1u << 28) | (1u << 17) | ((log2 - 1) << 1) | 1u; // MPU_RASR
#endif
    SCB_SHCSR |= 1u << 16; // MEMFAULTENA
    __asm__ volatile("dsb\n\tisb" ::: "memory");
}

// Hardware.CriticalSection (lib/CriticalSection.cs): interrupts off on this
// core, returning how they were, and back. Its lock between the cores is
// its own.
uint32_t zero_irq_save(void)
{
    uint32_t primask;
    __asm__ volatile("mrs %0, primask\n\tcpsid i" : "=r"(primask) :: "memory");
    return primask;
}

void zero_irq_restore(uint32_t primask)
{
    __asm__ volatile("msr primask, %0" :: "r"(primask) : "memory");
}

#include "bare-metal.c"

// A MemManage fault: one in the shadow stack's guard stops the program with
// a message; any other goes on to picolibc's HardFault handler, as it did
// before MemManage faults were turned on (CFSR's MMARVALID says MMFAR holds
// the address).
void zero_memmanage_check(void)
{
    uint32_t status = *(volatile uint32_t *)0xE000ED28; // CFSR
    if ((status & 0x80u) && in_shadow_guard(*(volatile uint32_t *)0xE000ED34)) { // MMFAR
        uint32_t sp;
        __asm__ volatile("mrs %0, msp" : "=r"(sp));
        shadow_stack_overflow(sp);
    }
}

// With interrupts held off (PRIMASK: inside a CriticalSection), a MemManage
// fault can't come: it becomes a HardFault (HFSR's FORCED), which goes to
// picolibc's handler, which prints the registers and calls _exit. In QEMU,
// arm/semihost.c's _exit asks this, and then says what happened.
int zero_escalated_guard_fault(void)
{
    uint32_t forced = *(volatile uint32_t *)0xE000ED2C & (1u << 30); // HFSR
    uint32_t status = *(volatile uint32_t *)0xE000ED28;              // CFSR
    return forced && (status & 0x80u) && in_shadow_guard(*(volatile uint32_t *)0xE000ED34);
}

void zero_say_shadow_overflow(void) { write(2, shadow_overflow_message, sizeof shadow_overflow_message - 1); }

void arm_hardfault_isr(void);

__attribute__((naked)) void arm_memmanage_isr(void)
{
    __asm__ volatile(
        "push    {r0, lr}\n"
        "bl      zero_memmanage_check\n"
        "pop     {r0, lr}\n"
        "b       arm_hardfault_isr\n");
}

// ---- the timer, for lib/Board.cs ------------------------------------------------
//
// SysTick, the timer every Cortex-M has: an interrupt hz times a second,
// counted from the processor's clock (zero_cpu_hz, in semihost.c and
// rp2350.c), which calls a C# method ([UnmanagedCallersOnly]).
#define SYST_CSR (*(volatile uint32_t *)0xE000E010)
#define SYST_RVR (*(volatile uint32_t *)0xE000E014)
#define SYST_CVR (*(volatile uint32_t *)0xE000E018)

uint32_t zero_cpu_hz(void);
static void (*volatile tick_handler)(void);

// One shadow stack for every C# handler (entry_shadow_stack, below) holds
// only while none interrupts another: they all keep the same priority
// (lib/Interrupts.cs has no way to change it). A program that changes one
// anyway (NVIC_IPR) is stopped rather than have two handlers share it.
// ICSR's RETTOBASE is 0 when another exception was interrupted to run this
// one. Only programs that can have two handlers (ticks, Interrupts.Attach)
// set the pointer (zero_nesting_check, which bare-metal.c's
// entry_shadow_stack calls), and so link the check and its message.
#define nesting_check zero_nesting_check

// In a section of its own: string literals share one, which --gc-sections
// keeps whole.
__attribute__((section(".rodata.zero_nested_message")))
static const char nested_message[] =
    "zero mode: an interrupt handler in C# interrupted another; keep their priorities the same\n";

static void check_not_nested(void)
{
    if (!(*(volatile uint32_t *)0xE000ED04 & (1u << 11)))
        fatal(nested_message);
}

void arm_systick_isr(void)
{
    void (*handler)(void) = tick_handler;
    if (handler)
        handler();
}

// 0, or -1 if hz is too slow or too fast for the timer's 24 bits.
int zero_tick_start(int32_t hz, void (*handler)(void))
{
    if (hz <= 0)
        return -1;
    uint32_t reload = zero_cpu_hz() / (uint32_t)hz;
    if (reload < 2 || reload > (1u << 24))
        return -1;
    SYST_CSR = 0;
    nesting_check = check_not_nested;
    zero_handlers_start();
    tick_handler = handler;
    SYST_RVR = reload - 1;
    SYST_CVR = 0;
    SYST_CSR = 7; // enabled, interrupting, from the processor's clock
    return 0;
}

void zero_tick_stop(void)
{
    SYST_CSR = 0;
    tick_handler = 0;
}

// The chip's own interrupts (lib/Interrupts.cs). picolibc's vector table in
// flash has only the processor's 16 exceptions, so the first handler
// attached moves the table to RAM: a copy of those 16, then one entry per
// interrupt line, which the processor jumps through straight into the C#
// method ([UnmanagedCallersOnly]; RhpReversePInvoke gives it the interrupt
// shadow stack). A program that attaches nothing doesn't have the copy:
// --gc-sections drops it with this function.
//
// ZERO_IRQ_COUNT: the chip's lines (env.sh): the RP2350 has 52, the Uno R4's
// RA4M1 32.
#ifndef ZERO_IRQ_COUNT
#define ZERO_IRQ_COUNT 52
#endif


// An interrupt that was enabled without a handler.
__attribute__((section(".rodata.zero_unattached_message")))
static const char unattached_message[] =
    "zero mode: an interrupt came that has no handler (Interrupts.Attach)\n";

static void irq_unattached(void)
{
    fatal(unattached_message);
}

// VTOR wants the table aligned to its size, rounded up to a power of 2.
static void (*ram_vectors[16 + ZERO_IRQ_COUNT])(void) __attribute__((aligned(512)));

// The table is filled once, by whichever core comes first, and each core
// then points its own VTOR at it: the Pico 2's two cores each have a VTOR
// but share the table, and a core that took "my VTOR isn't there yet" for
// "the table is empty" filled it again, wiping the handlers the other core
// had attached. The other core waits while the first fills it.
static volatile int ram_vectors_state; // 0: empty, 1: being filled, 2: filled

static void use_ram_vectors(void)
{
    if (SCB_VTOR == (uint32_t)ram_vectors)
        return;
    int empty = 0;
    if (__atomic_compare_exchange_n(&ram_vectors_state, &empty, 1, 0, __ATOMIC_ACQ_REL, __ATOMIC_ACQUIRE)) {
        void (**flash)(void) = (void (**)(void))__interrupt_vector;
        for (int i = 0; i < 16; i++)
            ram_vectors[i] = flash[i];
        for (int i = 16; i < 16 + ZERO_IRQ_COUNT; i++)
            ram_vectors[i] = irq_unattached;
        __atomic_store_n(&ram_vectors_state, 2, __ATOMIC_RELEASE);
    }
    while (__atomic_load_n(&ram_vectors_state, __ATOMIC_ACQUIRE) != 2) {
        // the other core is filling it
    }
    __asm__ volatile("dsb" ::: "memory");
    SCB_VTOR = (uint32_t)ram_vectors;
    __asm__ volatile("dsb\n\tisb" ::: "memory");
}

// 0, or -1 if there is no such line.
int zero_irq_attach(int32_t irq, void (*handler)(void))
{
    if (irq < 0 || irq >= ZERO_IRQ_COUNT)
        return -1;
    use_ram_vectors();
    nesting_check = check_not_nested;
    zero_handlers_start();
    ram_vectors[16 + irq] = handler ? handler : irq_unattached;
    __asm__ volatile("dsb" ::: "memory");
    return 0;
}

// Enables a line (NVIC_ISER), with the table in RAM first: the one in flash
// ends after the processor's own 16, and a line enabled without a handler
// must reach irq_unattached, not whatever follows it. -1: no such line.
int zero_irq_enable(int32_t irq)
{
    if (irq < 0 || irq >= ZERO_IRQ_COUNT)
        return -1;
    use_ram_vectors();
    ((volatile uint32_t *)0xE000E100)[(uint32_t)irq >> 5] = 1u << (irq & 31);
    return 0;
}

// Disables a line (NVIC_ICER); done once the dsb and isb are.
void zero_irq_disable(int32_t irq)
{
    ((volatile uint32_t *)0xE000E180)[(uint32_t)irq >> 5] = 1u << (irq & 31);
    __asm__ volatile("dsb\n\tisb" ::: "memory");
}

// ---- fibers (lib/Fibers.cs) ------------------------------------------------------
//
// Switching from one stack to another: save the registers a function must
// keep (r4-r11, s16-s31), change stacks, restore them. On ARMv8-M (the Pico
// 2's Cortex-M33) the switch also swaps MSPLIM, the lowest address sp may
// reach, so the hardware stops a fiber that runs past its stack (a UsageFault)
// as it would the main stack.
//
// A fiber's memory is [guard][pattern][shadow stack ->   <- stack][record]:
// managed code keeps its references on a shadow stack (see above), so each
// fiber needs one of its own, and gets the bottom quarter of its stack. It
// grows up, the machine stack down. Fibers.cs writes a pattern below both and
// checks it on every switch back; MSPLIM stops the machine stack at the top
// of the shadow stack. Nothing stops the shadow stack growing into the
// machine stack. (No guard pages: see getpagesize in arm/bare-metal.c.)
//
// The frame a switch leaves, from the saved sp up (104 bytes):
//   0   s16-s31
//   64  the stack limit (MSPLIM; unused on ARMv7-M)
//   68  r4-r11
//   100 lr: where the switch returns to
// An interrupt arriving while a fiber runs uses the fiber's stack for its
// own frame and its handler's: leave room for that.

#if !defined(__ARM_FP)
#error "the fiber switch saves s16-s31: build with a hardware FPU"
#endif

// r0: where to store this stack's pointer; r1: the stack pointer to resume.
__attribute__((naked)) void ZeroFiberSwitch(void **save, void *resume)
{
    __asm__ volatile(
        "push    {r4-r11, lr}\n"
#if __ARM_ARCH_8M_MAIN__
        "mrs     r2, msplim\n"
#endif
        "push    {r2}\n"
        "vpush   {s16-s31}\n"
        "mov     r2, sp\n"
        "str     r2, [r0]\n"
#if __ARM_ARCH_8M_MAIN__
        // No limit while sp moves: the new stack may be below the old one's.
        "movs    r2, #0\n"
        "msr     msplim, r2\n"
#endif
        "mov     sp, r1\n"
        "vpop    {s16-s31}\n"
        "pop     {r2}\n"
#if __ARM_ARCH_8M_MAIN__
        "msr     msplim, r2\n"
#endif
        "pop     {r4-r11, pc}\n");
}

// Where a new fiber's first switch returns to: r4 its argument, r5 its entry,
// r6 its shadow stack. The entry is an ordinary C# method, which takes its
// shadow stack as a hidden first argument. It never returns: it switches
// away for good.
__attribute__((naked)) static void ZeroFiberStart(void)
{
    __asm__ volatile(
        "mov     r0, r6\n"
        "mov     r1, r4\n"
        "blx     r5\n"
        "udf     #0\n");
}

// top: the stack's top; bottom: its lowest byte, where Fibers.cs's pattern
// (64 bytes) starts. Returns the stack pointer to give ZeroFiberSwitch.
void *ZeroFiberInit(char *top, char *bottom, void (*entry)(void *), void *argument)
{
    uintptr_t stack_top = (uintptr_t)top & ~(uintptr_t)7;
    uint32_t *frame = (uint32_t *)(stack_top - 104);
    char *shadow = bottom + 64;
    uintptr_t shadow_size = ((stack_top - (uintptr_t)shadow) / 4) & ~(uintptr_t)7;
    memset(frame, 0, 104);
    frame[16] = (uint32_t)(uintptr_t)(shadow + shadow_size); // the stack limit
    frame[17] = (uint32_t)(uintptr_t)argument;               // r4
    frame[18] = (uint32_t)(uintptr_t)entry;                  // r5
    frame[19] = (uint32_t)(uintptr_t)shadow;                 // r6
    frame[25] = (uint32_t)(uintptr_t)ZeroFiberStart;         // lr (a Thumb address)
    return frame;
}
