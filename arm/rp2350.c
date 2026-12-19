// A Cortex-M program on a real Raspberry Pi Pico 2 (RP2350, Arm cores,
// secure state): no host to lean on, so this file drives the chip itself.
// See arm/runtime.c for the rest.
//
//   clocks   the 12 MHz crystal (XOSC) for the reference clock and the
//            timer's ticks; the system clock and the peripherals at
//            150 MHz, from PLL_SYS, with the flash's clock slowed to match
//            (PICO2_CLOCK=12 ./build.sh --pico2 keeps them at 12 MHz).
//   console  UART0 at 115200 baud, 8N1, on GP0 (TX, pin 1) and GP1 (RX,
//            pin 2): the Raspberry Pi Debug Probe's UART port, or any 3.3 V
//            USB-serial adapter. Typed lines are echoed and can be edited
//            with backspace; Ctrl-D at the start of a line ends the input.
//   clock    TIMER0, counting microseconds from the start.
//   exit     prints "--- exit code N ---" and stops the core.
//   args     what arm/board.sh wrote into the program's argument slot
//            (./run.sh --pico2 --board Sample args...; see the end).
//
// Files don't exist here: open fails. Register addresses and values are
// from the pico-sdk's hardware_regs headers (src/rp2350/hardware_regs) and
// its hardware_uart and pico_runtime_init sources.

#include <stdint.h>
#include <stddef.h>
#include <stdio.h>
#include <sys/types.h>

#define REG(address) (*(volatile uint32_t *)(address))
#define SET 0x2000u // a register's atomic "set these bits" alias
#define CLR 0x3000u // and "clear these bits"

// ---- the clocks -----------------------------------------------------------------

#define XOSC 0x40048000u
#define XOSC_CTRL (XOSC + 0x00)
#define XOSC_STATUS (XOSC + 0x04)
#define XOSC_STATUS_STABLE (1u << 31)
// FREQ_RANGE 1-15 MHz (0xaa0), ENABLE (0xfab in bits 23:12).
#define XOSC_CTRL_ENABLE_12MHZ ((0xfabu << 12) | 0xaa0u)

#define CLOCKS 0x40010000u
#define CLK_REF_CTRL (CLOCKS + 0x30)
#define CLK_REF_SELECTED (CLOCKS + 0x38)
#define CLK_SYS_CTRL (CLOCKS + 0x3c)
#define CLK_SYS_SELECTED (CLOCKS + 0x44)
#define CLK_PERI_CTRL (CLOCKS + 0x48)
#define CLK_REF_SRC_XOSC 2u
#define CLK_SYS_SRC_CLK_REF 0u
#define CLK_PERI_ENABLE (1u << 11)
#define CLK_PERI_AUXSRC_CLK_SYS (0u << 5)

#define RESETS 0x40020000u
#define RESETS_RESET (RESETS + 0x00)
#define RESETS_RESET_DONE (RESETS + 0x08)
#define RESET_IO_BANK0 (1u << 6)
#define RESET_PADS_BANK0 (1u << 9)
#define RESET_TIMER0 (1u << 23)
#define RESET_UART0 (1u << 26)

#define TICKS 0x40108000u
#define TICKS_TIMER0_CTRL (TICKS + 0x18)
#define TICKS_TIMER0_CYCLES (TICKS + 0x1c)

#define TIMER0 0x400b0000u
#define TIMER0_TIMERAWH (TIMER0 + 0x24)
#define TIMER0_TIMERAWL (TIMER0 + 0x28)

// The flash's clock (QMI M0_TIMING): clk_sys / CLKDIV. The boot ROM leaves
// it set for 12 MHz and whatever read command it found working; at 150 MHz
// CLKDIV 4 gives 37.5 MHz, inside what even the plain 03h read allows (50 MHz
// on the Pico 2's W25Q32). RXDELAY 2 samples the data a 150 MHz cycle later,
// for the pads and the flash's own delay, and COOLDOWN 1, as the pico-sdk's
// boot2_w25q080.S (which goes faster, at CLKDIV 2, having set quad reads).
// Run from RAM (.data), not from the flash whose timing it changes.
#define QMI_M0_TIMING 0x400d000cu
#define FLASH_TIMING ((1u << 30) | (2u << 8) | 4u)

__attribute__((section(".data.zero_flash_timing"), noinline))
static void set_flash_timing(void)
{
    REG(QMI_M0_TIMING) = FLASH_TIMING;
    (void)REG(QMI_M0_TIMING); // done before the next fetch from flash
    __asm__ volatile("dsb\n\tisb" ::: "memory");
}

// PLL_SYS: 12 MHz / REFDIV 1 * FBDIV 125 = a 1500 MHz oscillator, / 5 / 2 =
// 150 MHz, the RP2350's rated speed; the pico-sdk's numbers and its pll_init
// order.
#define PLL_SYS 0x40050000u
#define PLL_CS (PLL_SYS + 0x0)
#define PLL_PWR (PLL_SYS + 0x4)
#define PLL_FBDIV_INT (PLL_SYS + 0x8)
#define PLL_PRIM (PLL_SYS + 0xc)
#define PLL_CS_LOCK (1u << 31)
#define PLL_PWR_PD (1u << 0)
#define PLL_PWR_POSTDIVPD (1u << 3)
#define PLL_PWR_VCOPD (1u << 5)
#define RESET_PLL_SYS (1u << 14)
#define CLK_SYS_DIV (CLOCKS + 0x40)
#define CLK_SYS_SRC_AUX 1u
#define CLK_SYS_AUXSRC_PLL_SYS (0u << 5)

// ZERO_CLOCK_MHZ (PICO2_CLOCK in env.sh): 150, or 12 to stay on the crystal,
// leaving the PLL and the flash's timing as the boot ROM had them. For when a
// board stays silent: if it talks at 12 MHz, the switch to 150 is to blame.
#ifndef ZERO_CLOCK_MHZ
#define ZERO_CLOCK_MHZ 150
#endif
#if ZERO_CLOCK_MHZ != 150 && ZERO_CLOCK_MHZ != 12
#error ZERO_CLOCK_MHZ is 150 or 12
#endif
#define CLK_SYS_HZ (ZERO_CLOCK_MHZ * 1000000u)

static void start_pll(void)
{
    REG(RESETS_RESET + SET) = RESET_PLL_SYS;
    REG(RESETS_RESET + CLR) = RESET_PLL_SYS;
    while (!(REG(RESETS_RESET_DONE) & RESET_PLL_SYS))
        ;
    REG(PLL_CS) = 1;
    REG(PLL_FBDIV_INT) = 125;
    REG(PLL_PWR + CLR) = PLL_PWR_PD | PLL_PWR_VCOPD;
    while (!(REG(PLL_CS) & PLL_CS_LOCK))
        ;
    REG(PLL_PRIM) = (5u << 16) | (2u << 12);
    REG(PLL_PWR + CLR) = PLL_PWR_POSTDIVPD;
}

static void start_clocks(void)
{
    // The crystal, then the reference clock from it, then the system clock
    // from the reference clock. Each switch is done when its SELECTED
    // register shows the new source.
    REG(XOSC_CTRL) = XOSC_CTRL_ENABLE_12MHZ;
    while (!(REG(XOSC_STATUS) & XOSC_STATUS_STABLE))
        ;
    REG(CLK_REF_CTRL) = CLK_REF_SRC_XOSC;
    while (!(REG(CLK_REF_SELECTED) & (1u << CLK_REF_SRC_XOSC)))
        ;
    REG(CLK_SYS_CTRL) = (REG(CLK_SYS_CTRL) & ~1u) | CLK_SYS_SRC_CLK_REF;
    while (!(REG(CLK_SYS_SELECTED) & 1u))
        ;

    // Then up to 150 MHz: the flash slowed to match first, the PLL started,
    // and the system clock moved to it through its auxiliary source (the
    // glitchless switch is on clk_ref meanwhile), dividing by 1.
    if (ZERO_CLOCK_MHZ == 150) {
        set_flash_timing();
        start_pll();
        REG(CLK_SYS_CTRL) = (REG(CLK_SYS_CTRL) & ~0xe0u) | CLK_SYS_AUXSRC_PLL_SYS;
        REG(CLK_SYS_DIV) = 1u << 16;
        REG(CLK_SYS_CTRL) = (REG(CLK_SYS_CTRL) & ~1u) | CLK_SYS_SRC_AUX;
        while (!(REG(CLK_SYS_SELECTED) & (1u << CLK_SYS_SRC_AUX)))
            ;
    }
    // The peripherals (the UART among them) from the system clock too.
    REG(CLK_PERI_CTRL) = CLK_PERI_ENABLE | CLK_PERI_AUXSRC_CLK_SYS;

    // Take what this file uses out of reset.
    uint32_t used = RESET_IO_BANK0 | RESET_PADS_BANK0 | RESET_TIMER0 | RESET_UART0;
    REG(RESETS_RESET + CLR) = used;
    while ((REG(RESETS_RESET_DONE) & used) != used)
        ;

    // TIMER0 counts the ticks of its tick generator: one each 12 cycles of
    // the 12 MHz reference clock, a microsecond.
    REG(TICKS_TIMER0_CYCLES) = 12;
    REG(TICKS_TIMER0_CTRL) = 1;
}

static uint64_t microseconds(void)
{
    uint32_t high, low;
    do {
        high = REG(TIMER0_TIMERAWH);
        low = REG(TIMER0_TIMERAWL);
    } while (high != REG(TIMER0_TIMERAWH));
    return ((uint64_t)high << 32) | low;
}

// There is no calendar clock: every clock counts from the start.
int clock_gettime(int clock, int64_t *timespec)
{
    (void)clock;
    uint64_t now = microseconds();
    timespec[0] = (int64_t)(now / 1000000u);
    timespec[1] = (int64_t)(now % 1000000u) * 1000;
    return 0;
}

// ---- the console ----------------------------------------------------------------

#define IO_BANK0 0x40028000u
#define GPIO_CTRL(n) (IO_BANK0 + 0x04 + 8 * (n))
#define GPIO_FUNC_UART 2u

#define PADS_BANK0 0x40038000u
#define PAD(n) (PADS_BANK0 + 0x04 + 4 * (n))
// 4 mA drive (DRIVE = 1), input enabled, Schmitt trigger; not isolated (ISO,
// bit 8, is set at reset), output not disabled (OD, bit 7, clear).
#define PAD_TX ((1u << 4) | (1u << 6) | (1u << 1))
#define PAD_RX (PAD_TX | (1u << 3)) // and a pull-up: a line with nothing on it reads idle

#define UART0 0x40070000u
#define UART_DR (UART0 + 0x00)
#define UART_FR (UART0 + 0x18)
#define UART_IBRD (UART0 + 0x24)
#define UART_FBRD (UART0 + 0x28)
#define UART_LCR_H (UART0 + 0x2c)
#define UART_CR (UART0 + 0x30)
#define UART_FR_BUSY (1u << 3)
#define UART_FR_RXFE (1u << 4)
#define UART_FR_TXFF (1u << 5)

#define CLK_PERI_HZ CLK_SYS_HZ
#define BAUD 115200u

static void start_console(void)
{
    REG(PAD(0)) = PAD_TX;
    REG(PAD(1)) = PAD_RX;
    REG(GPIO_CTRL(0)) = GPIO_FUNC_UART;
    REG(GPIO_CTRL(1)) = GPIO_FUNC_UART;

    // The baud rate divisor in 1/64ths, rounded, as the pico-sdk's
    // uart_set_baudrate works it out.
    uint32_t divisor = 8 * CLK_PERI_HZ / BAUD + 1;
    REG(UART_IBRD) = divisor >> 7;
    REG(UART_FBRD) = (divisor & 0x7f) >> 1;
    // 8 data bits (WLEN = 3), FIFOs on; this write also latches the divisor.
    REG(UART_LCR_H) = (3u << 5) | (1u << 4);
    REG(UART_CR) = (1u << 0) | (1u << 8) | (1u << 9); // UARTEN, TXE, RXE
}

// ---- the console over USB (lib/UsbSerial.cs) ---------------------------------
//
// UsbSerial runs the USB controller from C#, in its interrupt handler. The
// console's write and read (below) are C, called from C# code that is
// running: they can't call C# themselves (it would start on the shadow
// stack under the running code's frames). So they meet through two byte
// rings here: put adds to one and write raises the USB interrupt line
// (NVIC_ISPR), and the handler, on its own shadow stack, sends what's there;
// the handler puts what the host typed in the other, which get takes. Until
// UsbSerial.Start, none of this runs and the console is the UART alone.

#define USB_RING 512 // a power of two
#define USBCTRL_IRQ 14

struct usb_ring { uint8_t bytes[USB_RING]; volatile uint32_t written, read; };
// Not static: clang would see they can only point at zero_usb_console's
// rings and use those directly, linking them into every program.
struct usb_ring *zero_usb_out, *zero_usb_in;
#define usb_out zero_usb_out
#define usb_in zero_usb_in
static volatile int32_t usb_console_on, usb_connected;

// From C#: started (its handler attached); whether a program on the host
// has the port open (DTR), for put to wait for room or drop. The rings are
// this function's, so only programs that start UsbSerial have them.
void zero_usb_console(int32_t on)
{
    static struct usb_ring out, in;
    usb_out = &out;
    usb_in = &in;
    usb_console_on = on;
}
void zero_usb_connected(int32_t connected) { usb_connected = connected; }

static void usb_kick(void) { *(volatile uint32_t *)0xE000E200 = 1u << USBCTRL_IRQ; }

// A byte for the host: waits a while for room while the host listens (the
// handler empties the ring), dropped when it doesn't, so an unplugged cable
// never stops the program.
static void usb_put(uint8_t c)
{
    if (!usb_console_on)
        return;
    for (int spins = 0; usb_out->written - usb_out->read == USB_RING; spins++) {
        if (!usb_connected || spins > 1000000)
            return;
        usb_kick();
    }
    usb_out->bytes[usb_out->written & (USB_RING - 1)] = c;
    __atomic_store_n(&usb_out->written, usb_out->written + 1, __ATOMIC_RELEASE);
}

// What the host typed, or -1.
static int usb_get(void)
{
    if (!usb_console_on || usb_in->read == __atomic_load_n(&usb_in->written, __ATOMIC_ACQUIRE))
        return -1;
    int c = usb_in->bytes[usb_in->read & (USB_RING - 1)];
    __atomic_store_n(&usb_in->read, usb_in->read + 1, __ATOMIC_RELEASE);
    return c;
}

// The handler sends what has gathered.
static void usb_flush(void)
{
    if (usb_console_on)
        usb_kick();
}

// From the handler: up to max bytes for the host; how many.
int32_t zero_usb_console_take(uint8_t *destination, int32_t max)
{
    uint32_t read = usb_out->read, available = __atomic_load_n(&usb_out->written, __ATOMIC_ACQUIRE) - read;
    int32_t n = (int32_t)available < max ? (int32_t)available : max;
    for (int32_t i = 0; i < n; i++)
        destination[i] = usb_out->bytes[(read + i) & (USB_RING - 1)];
    __atomic_store_n(&usb_out->read, read + n, __ATOMIC_RELEASE);
    return n;
}

// From the handler: bytes from the host; how many fitted.
int32_t zero_usb_console_give(const uint8_t *source, int32_t count)
{
    uint32_t written = usb_in->written, room = USB_RING - (written - __atomic_load_n(&usb_in->read, __ATOMIC_ACQUIRE));
    int32_t n = (int32_t)room < count ? (int32_t)room : count;
    for (int32_t i = 0; i < n; i++)
        usb_in->bytes[(written + i) & (USB_RING - 1)] = source[i];
    __atomic_store_n(&usb_in->written, written + n, __ATOMIC_RELEASE);
    return n;
}

static void put(char c)
{
    while (REG(UART_FR) & UART_FR_TXFF)
        ;
    REG(UART_DR) = (uint8_t)c;
    usb_put((uint8_t)c);
}

// A byte typed on the UART or, once UsbSerial runs, over USB. What was put
// before (an echo, a prompt) goes out first.
static char get(void)
{
    usb_flush();
    for (;;) {
        if (!(REG(UART_FR) & UART_FR_RXFE))
            return (char)REG(UART_DR);
        int c = usb_get();
        if (c >= 0)
            return (char)c;
    }
}

// Core 1 (lib/Multicore.cs) runs with an interrupt handler's rules: the
// console and the heap were written for one core. Breaking them stops the
// program, saying so, rather than garble output or corrupt the heap.
// zero_core1_stacks is set when core 1 is started (below).
struct zero_core_stacks { void *shadow, *interrupt_shadow; };
extern struct zero_core_stacks *zero_core1_stacks;
#define SIO_CPUID 0xd0000000u
static int exiting;
void _exit(int code) __attribute__((noreturn));

static int on_core1(void)
{
    return zero_core1_stacks && REG(SIO_CPUID) == 1;
}

static void core1_broke_rule(const char *what)
{
    for (const char *c = "\nzero mode: core 1 "; *c; c++)
        put(*c);
    for (const char *c = what; *c; c++)
        put(*c);
    put('\r');
    put('\n');
    _exit(134);
}

// Standard output and error. A terminal wants "\r\n" for a new line.
// Standard error stays open to core 1: a throw there says why on it.
ssize_t write(int fd, const void *buffer, size_t count)
{
    if (fd != 1 && fd != 2)
        return -1;
    if (fd == 1 && !exiting && on_core1())
        core1_broke_rule("printed (Console): leave that to core 0");
    const char *bytes = buffer;
    for (size_t i = 0; i < count; i++) {
        if (bytes[i] == '\n')
            put('\r');
        put(bytes[i]);
    }
    usb_flush();
    return (ssize_t)count;
}

// Standard input, a line at a time: what's typed is echoed, backspace takes
// back a character, Enter ends the line, and Ctrl-D on an empty line is the
// end of the input.
static char line[256];
static size_t line_length, line_read;
static int input_ended;

ssize_t read(int fd, void *buffer, size_t count)
{
    if (fd != 0)
        return -1;
    if (line_read == line_length) {
        if (input_ended)
            return 0;
        line_length = line_read = 0;
        for (;;) {
            char c = get();
            if (c == '\r' || c == '\n') {
                line[line_length++] = '\n';
                put('\r');
                put('\n');
                break;
            }
            if (c == 0x04 && line_length == 0) { // Ctrl-D
                input_ended = 1;
                return 0;
            }
            if ((c == 0x08 || c == 0x7f) && line_length > 0) { // backspace, delete
                line_length--;
                put('\b');
                put(' ');
                put('\b');
                continue;
            }
            if ((unsigned char)c >= ' ' && line_length < sizeof line - 1) {
                line[line_length++] = c;
                put(c);
            }
        }
    }
    size_t n = line_length - line_read;
    if (n > count)
        n = count;
    for (size_t i = 0; i < n; i++)
        ((char *)buffer)[i] = line[line_read + i];
    line_read += n;
    return (ssize_t)n;
}

// The C library's stdin, stdout and stderr (puts, printf): the same console.
static int console_put(char c, FILE *file)
{
    (void)file;
    if (c == '\n')
        put('\r');
    put(c);
    return (unsigned char)c;
}

static int console_get(FILE *file)
{
    (void)file;
    char c;
    return read(0, &c, 1) == 1 ? (unsigned char)c : _FDEV_EOF;
}

static FILE console = FDEV_SETUP_STREAM(console_put, console_get, NULL, _FDEV_SETUP_RW);
FILE *const stdin = &console;
FILE *const stdout = &console;
FILE *const stderr = &console;

// ---- what a C library asks of the system -----------------------------------------

int open(const char *path, int flags, ...) { (void)path; (void)flags; return -1; }
int close(int fd) { (void)fd; return -1; }
off_t lseek(int fd, off_t offset, int whence) { (void)fd; (void)offset; (void)whence; return -1; }
int unlink(const char *path) { (void)path; return -1; }
int isatty(int fd) { return fd >= 0 && fd <= 2; }

struct stat;
int fstat(int fd, struct stat *status) { (void)fd; (void)status; return -1; }

// picolibc's malloc and free take this lock (its other users, stdio and
// the environment, aren't used by programs here): the heap is core 0's.
struct __lock { int unused; };
struct __lock __lock___libc_recursive_mutex;
static void heap_lock(void)
{
    if (!exiting && on_core1())
        core1_broke_rule("allocated (new, a string, a list): leave that to core 0");
}
void __retarget_lock_init(struct __lock **lock) { (void)lock; }
void __retarget_lock_init_recursive(struct __lock **lock) { (void)lock; }
void __retarget_lock_close(struct __lock *lock) { (void)lock; }
void __retarget_lock_close_recursive(struct __lock *lock) { (void)lock; }
void __retarget_lock_acquire(struct __lock *lock) { (void)lock; heap_lock(); }
void __retarget_lock_acquire_recursive(struct __lock *lock) { (void)lock; heap_lock(); }
int __retarget_lock_try_acquire(struct __lock *lock) { (void)lock; heap_lock(); return 1; }
int __retarget_lock_try_acquire_recursive(struct __lock *lock) { (void)lock; heap_lock(); return 1; }
void __retarget_lock_release(struct __lock *lock) { (void)lock; }
void __retarget_lock_release_recursive(struct __lock *lock) { (void)lock; }

// The end of the program, from either core: the other core is stopped
// too, so nothing runs on after it. It rings SIO's doorbell, which the
// other core takes as its NMI (each core sets that up when core 1 starts):
// the handler below parks that core where it is, interrupts off. Powering
// the other core off (the power manager's FRCE_OFF) did that before, but on
// a real Pico 2 core 1 hung right after powering core 0 off, and with
// either core off the Debug Probe could no longer install a program: it
// must halt both.
#define SIO_DOORBELL_OUT_SET (0xd0000000u + 0x180)
#define SIO_DOORBELL_IN_CLR (0xd0000000u + 0x18c)
#define SIO_DOORBELL_OUT_CLR (0xd0000000u + 0x184)
#define EPPB_NMI_MASK0 0xE0080000u
#define SIO_IRQ_BELL 26

void arm_nmi_isr(void)
{
    __asm__ volatile("cpsid i" ::: "memory");
    for (;;)
        __asm__ volatile("wfi");
}

void _exit(int code)
{
    static const char digits[] = "0123456789";
    char text[16];
    int n = 0;
    exiting = 1;
    if (zero_core1_stacks)
        REG(SIO_DOORBELL_OUT_SET) = 1;
    unsigned value = code < 0 ? (unsigned)-code : (unsigned)code;
    do {
        text[n++] = digits[value % 10];
        value /= 10;
    } while (value);
    write(1, "\n--- exit code ", 15);
    if (code < 0)
        put('-');
    while (n > 0)
        put(text[--n]);
    write(1, " ---\n", 5);
    while (REG(UART_FR) & UART_FR_BUSY)
        ;
    for (;;)
        __asm__ volatile("wfi");
}

// ---- the LED -------------------------------------------------------------------
//
// The Pico 2's green LED is on GP25, driven by the processor through SIO.

#define SIO 0xd0000000u
#define SIO_GPIO_OUT (SIO + 0x10)
#define SIO_GPIO_OE (SIO + 0x30)
#define GPIO_FUNC_SIO 5u
#define LED_PIN 25

// Changes some bits of a register, with interrupts held off so that a tick
// handler changing the same register can't come in between the read and the
// write. (SIO also has registers that set or clear bits in one write, but
// Wokwi's simulator ignores them in secure state, so the tests couldn't
// check them.)
static void change_bits(uint32_t address, uint32_t mask, int set)
{
    uint32_t primask;
    __asm__ volatile("mrs %0, primask\n\tcpsid i" : "=r"(primask) :: "memory");
    REG(address) = set ? (REG(address) | mask) : (REG(address) & ~mask);
    __asm__ volatile("msr primask, %0" :: "r"(primask) : "memory");
}

static void start_led(void)
{
    REG(PAD(LED_PIN)) = (1u << 4) | (1u << 6); // 4 mA, input enabled, not isolated
    REG(GPIO_CTRL(LED_PIN)) = GPIO_FUNC_SIO;
    change_bits(SIO_GPIO_OUT, 1u << LED_PIN, 0);
    change_bits(SIO_GPIO_OE, 1u << LED_PIN, 1);
}

void zero_led(int32_t on) { change_bits(SIO_GPIO_OUT, 1u << LED_PIN, on); }
int32_t zero_led_is_on(void) { return (int32_t)((REG(SIO_GPIO_OUT) >> LED_PIN) & 1u); }

// The processor runs from PLL_SYS (start_clocks).
uint32_t zero_cpu_hz(void) { return CLK_SYS_HZ; }

// ---- sleeping -------------------------------------------------------------------
//
// usleep (Thread.Sleep, Fiber.Sleep, the timers): the core stops (wfi) until
// a TIMER0 alarm wakes it, instead of watching the clock. Alarm 3 for core
// 0, alarm 2 for core 1: programs mustn't use those two themselves.
//
// Interrupts are held off around the wfi: a pending interrupt still wakes
// the core but isn't taken, so the alarm's line needs no handler, and is
// enabled only meanwhile. Other interrupts (ticks, pins) run each time
// round the loop.

#define TIMER0_ALARM(n) (TIMER0 + 0x10 + 4 * (n))
#define TIMER0_ARMED (TIMER0 + 0x20)
#define TIMER0_INTR (TIMER0 + 0x3c)
#define TIMER0_INTE (TIMER0 + 0x40)
#define NVIC_ISER0 0xE000E100u
#define NVIC_ICER0 0xE000E180u
#define NVIC_ICPR0 0xE000E280u
static void sleep_until(uint64_t until)
{
    uint32_t bit = 1u << (3 - REG(SIO_CPUID));   // the alarm, and its line TIMER0_IRQ_n
    for (;;) {
        uint32_t primask;
        __asm__ volatile("mrs %0, primask\n\tcpsid i" : "=r"(primask) :: "memory");
        uint64_t now = microseconds();
        if (now >= until) {
            REG(TIMER0_ARMED) = bit;          // write 1 to disarm, if it still is
            REG(TIMER0_INTR) = bit;
            REG(NVIC_ICPR0) = bit;
            __asm__ volatile("msr primask, %0" :: "r"(primask) : "memory");
            return;
        }
        // The alarm compares the low 32 bits: at most 2^31 µs at a time,
        // and the last few by watching the clock. Read and set with
        // interrupts off, so the target can't be past when it is set.
        uint64_t left = until - now;
        if (left >= 20 && !(REG(TIMER0_ARMED) & bit)) {
            REG(TIMER0_INTR) = bit;           // write 1 to clear the last one
            REG(NVIC_ICPR0) = bit;
            REG(TIMER0_INTE + SET) = bit;
            REG(TIMER0_ALARM(3 - REG(SIO_CPUID))) = (uint32_t)(left > (1u << 31) ? now + (1u << 31) : until);
        }
        // One wfi, woken by the alarm or by any other interrupt, which then
        // runs once interrupts are back on. The line is enabled only
        // around the wfi: never taken, so it needs no handler.
        if (REG(TIMER0_ARMED) & bit) {
            REG(NVIC_ISER0) = bit;
            __asm__ volatile("wfi" ::: "memory");
            REG(NVIC_ICER0) = bit;
            __asm__ volatile("dsb\n\tisb" ::: "memory");
        }
        __asm__ volatile("msr primask, %0" :: "r"(primask) : "memory");
    }
}

int usleep(unsigned us)
{
    sleep_until(microseconds() + us);
    return 0;
}

// ---- saving power (lib/Power.cs) ----------------------------------------------
//
// zero_power_sleep: deep sleep until a time. The system clock moves to the
// crystal (12 MHz) and the PLLs stop; then each clock not in SLEEP_EN stops
// while the core sleeps (SCR.SLEEPDEEP), all but the timer's: its alarm
// wakes the core, as in usleep. As the pico-extras's sleep_goto_sleep_for.
//
// zero_power_dormant: the same, and then the crystal itself stops (XOSC
// DORMANT), and with it every clock, the timer's too, until a pin's edge
// starts it again (IO_BANK0's DORMANT_WAKE_INTE). As the pico-extras's
// sleep_goto_dormant_until_pin. TIMER0 stands still meanwhile, and so do
// the clocks that count from it. POWMAN's timer can't measure the time
// either: on a real Pico 2 it stood still too (its logic runs on clk_ref,
// which stops; the pico-extras runs clk_ref from the 32 kHz LPOSC to time a
// dormant sleep, which is then no longer dormant).
//
// Both only from core 0 with core 1 never started: the clock changes
// would slow core 1 down and change its peripherals' clocks under it.
// Interrupts are held off throughout, from before that check: no handler
// runs on the slow clocks.

#define PLL_USB 0x40058000u
#define PLL_PWR_ALL 0x2du                     // PD, DSMPD, POSTDIVPD, VCOPD: pll_deinit
#define CLK_HSTX_CTRL (CLOCKS + 0x54)
#define CLK_USB_CTRL (CLOCKS + 0x60)
#define CLK_ADC_CTRL (CLOCKS + 0x6c)
#define CLK_ENABLE (1u << 11)
#define CLOCKS_SLEEP_EN0 (CLOCKS + 0xb4)
#define CLOCKS_SLEEP_EN1 (CLOCKS + 0xb8)
#define SLEEP_EN1_CLK_REF_TICKS (1u << 17)
#define SLEEP_EN1_CLK_SYS_TIMER0 (1u << 19)
#define SCB_SCR 0xE000ED10u
#define SCR_SLEEPDEEP (1u << 2)
#define NVIC_ISER1 0xE000E104u
#define NVIC_ICER1 0xE000E184u
#define SYST_CSR 0xE000E010u
#define SYST_TICKINT (1u << 1)
#define SCB_ICSR 0xE000ED04u
#define ICSR_PENDSTSET (1u << 26)
#define ICSR_PENDSTCLR (1u << 25)

#define XOSC_DORMANT (XOSC + 0x08)
#define XOSC_DORMANT_VALUE 0x636f6d61u        // "coma"
#define ROSC 0x400e8000u
#define ROSC_CTRL (ROSC + 0x00)
#define ROSC_STATUS (ROSC + 0x1c)
#define ROSC_ENABLE_FIELD (0xfffu << 12)
#define ROSC_DISABLED (0xd1eu << 12)
#define ROSC_STATUS_STABLE (1u << 31)

#define IO_INTR(n) (IO_BANK0 + 0x230 + 4 * (n))
#define IO_DORMANT_WAKE_INTE(n) (IO_BANK0 + 0x2d8 + 4 * (n))

#define UART1 0x40078000u
#define RESET_UART1 (1u << 27)

struct clocks_saved { uint32_t sys_ctrl, usb_ctrl, adc_ctrl, hstx_ctrl, plls; };

static int pll_running(uint32_t pll) { return !(REG(pll + 0x4) & PLL_PWR_PD); }

static void pll_restart(uint32_t pll)
{
    // pll_init's order; the dividers kept their values while it was off.
    REG(pll + 0x4 + CLR) = PLL_PWR_PD | PLL_PWR_VCOPD;
    while (!(REG(pll) & PLL_CS_LOCK))
        ;
    REG(pll + 0x4 + CLR) = PLL_PWR_POSTDIVPD;
}

static void clocks_down(struct clocks_saved *saved)
{
    // What is still being sent goes out at the speed it began at.
    while (REG(UART_FR) & UART_FR_BUSY)
        ;
    if ((REG(RESETS_RESET_DONE) & RESET_UART1) && (REG(UART1 + 0x30) & 1u))
        while (REG(UART1 + 0x18) & UART_FR_BUSY)
            ;
    saved->sys_ctrl = REG(CLK_SYS_CTRL);
    saved->usb_ctrl = REG(CLK_USB_CTRL);
    saved->adc_ctrl = REG(CLK_ADC_CTRL);
    saved->hstx_ctrl = REG(CLK_HSTX_CTRL);
    REG(CLK_USB_CTRL + CLR) = CLK_ENABLE;
    REG(CLK_ADC_CTRL + CLR) = CLK_ENABLE;
    REG(CLK_HSTX_CTRL + CLR) = CLK_ENABLE;
    REG(CLK_SYS_CTRL) = (saved->sys_ctrl & ~1u) | CLK_SYS_SRC_CLK_REF;
    while (!(REG(CLK_SYS_SELECTED) & 1u))
        ;
    saved->plls = (pll_running(PLL_SYS) ? 1u : 0u) | (pll_running(PLL_USB) ? 2u : 0u);
    REG(PLL_SYS + 0x4) = PLL_PWR_ALL;
    REG(PLL_USB + 0x4) = PLL_PWR_ALL;
}

static void clocks_up(const struct clocks_saved *saved)
{
    if (saved->plls & 1u)
        pll_restart(PLL_SYS);
    if (saved->plls & 2u)
        pll_restart(PLL_USB);
    REG(CLK_SYS_CTRL) = saved->sys_ctrl;
    if (saved->sys_ctrl & 1u)
        while (!(REG(CLK_SYS_SELECTED) & (1u << CLK_SYS_SRC_AUX)))
            ;
    REG(CLK_USB_CTRL) = saved->usb_ctrl;
    REG(CLK_ADC_CTRL) = saved->adc_ctrl;
    REG(CLK_HSTX_CTRL) = saved->hstx_ctrl;
}

static int power_refused(void) { return zero_core1_stacks != 0 || REG(SIO_CPUID) != 0; }

// Interrupts off before the check: a handler mustn't start core 1 in between.
static uint32_t power_begin(void)
{
    uint32_t primask;
    __asm__ volatile("mrs %0, primask\n\tcpsid i" : "=r"(primask) :: "memory");
    return primask;
}

static void power_end(uint32_t primask) { __asm__ volatile("msr primask, %0" :: "r"(primask) : "memory"); }

int32_t zero_power_sleep(uint64_t us)
{
    uint32_t primask = power_begin();
    if (power_refused()) {
        power_end(primask);
        return -1;
    }
    uint64_t until = microseconds() + us;
    struct clocks_saved saved;
    clocks_down(&saved);
    // Only the alarm may wake the core: with interrupts held off, any other
    // enabled one pending (a pin, a tick) would end each wfi at once, and the
    // sleep would spin at 12 MHz instead. Their lines and SysTick's
    // interrupt are off meanwhile; what is pending stays so, and runs after.
    uint32_t lines0 = REG(NVIC_ISER0), lines1 = REG(NVIC_ISER1);
    REG(NVIC_ICER0) = lines0;
    REG(NVIC_ICER1) = lines1;
    uint32_t tick = REG(SYST_CSR) & SYST_TICKINT;
    REG(SYST_CSR) &= ~SYST_TICKINT;
    uint32_t tick_pending = REG(SCB_ICSR) & ICSR_PENDSTSET;
    if (tick_pending)
        REG(SCB_ICSR) = ICSR_PENDSTCLR;
    uint32_t en0 = REG(CLOCKS_SLEEP_EN0), en1 = REG(CLOCKS_SLEEP_EN1);
    REG(CLOCKS_SLEEP_EN0) = 0;
    REG(CLOCKS_SLEEP_EN1) = SLEEP_EN1_CLK_REF_TICKS | SLEEP_EN1_CLK_SYS_TIMER0;
    REG(SCB_SCR) |= SCR_SLEEPDEEP;
    sleep_until(until);    // its wfi is now a deep sleep
    REG(SCB_SCR) &= ~SCR_SLEEPDEEP;
    REG(CLOCKS_SLEEP_EN0) = en0;
    REG(CLOCKS_SLEEP_EN1) = en1;
    clocks_up(&saved);
    REG(SYST_CSR) |= tick;
    if (tick_pending)
        REG(SCB_ICSR) = ICSR_PENDSTSET;
    REG(NVIC_ISER0) = lines0;
    REG(NVIC_ISER1) = lines1;
    power_end(primask);
    return 0;
}

// pin: 0 to 47; edges: bit 0 rising, bit 1 falling. Returns the edges seen
// (the same bits); -1 when core 1 runs, -3 when the pin's input is off or
// the pad still isolated (as after a reset), so no edge could ever wake it.
int32_t zero_power_dormant(int32_t pin, int32_t edges)
{
    uint32_t primask = power_begin();
    if (power_refused()) {
        power_end(primask);
        return -1;
    }
    if ((REG(PAD(pin)) & ((1u << 8) | (1u << 6))) != (1u << 6)) {
        power_end(primask);
        return -3;
    }
    // Each pin has 4 bits: LEVEL_LOW, LEVEL_HIGH, EDGE_LOW, EDGE_HIGH.
    uint32_t shift = 4u * ((uint32_t)pin % 8u);
    uint32_t wanted = (((edges & 1) ? 8u : 0u) | ((edges & 2) ? 4u : 0u)) << shift;
    uint32_t bank = (uint32_t)pin / 8u;
    struct clocks_saved saved;
    clocks_down(&saved);
    uint32_t rosc = REG(ROSC_CTRL);
    if ((rosc & ROSC_ENABLE_FIELD) != ROSC_DISABLED) {
        REG(ROSC_CTRL) = (rosc & ~ROSC_ENABLE_FIELD) | ROSC_DISABLED;
        while (REG(ROSC_STATUS) & ROSC_STATUS_STABLE)
            ;
    }
    REG(IO_INTR(bank)) = wanted;                 // an old edge mustn't wake it at once
    REG(IO_DORMANT_WAKE_INTE(bank) + SET) = wanted;

    REG(XOSC_DORMANT) = XOSC_DORMANT_VALUE;      // everything stops here
    while (!(REG(XOSC_STATUS) & XOSC_STATUS_STABLE))
        ;

    REG(IO_DORMANT_WAKE_INTE(bank) + CLR) = wanted;
    uint32_t seen = REG(IO_INTR(bank)) & wanted;
    REG(IO_INTR(bank)) = wanted;
    if ((rosc & ROSC_ENABLE_FIELD) != ROSC_DISABLED) {
        REG(ROSC_CTRL) = rosc;
        while (!(REG(ROSC_STATUS) & ROSC_STATUS_STABLE))
            ;
    }
    clocks_up(&saved);
    power_end(primask);
    seen >>= shift;
    return (int32_t)(((seen & 8u) ? 1 : 0) | ((seen & 4u) ? 2 : 0));
}

// ---- the second core ------------------------------------------------------------
//
// Core 1 waits in the boot ROM for a handshake through SIO's FIFOs (the
// pico-sdk's multicore_launch_core1_raw): 0, 0, 1, its vector table, its
// stack, its entry, each echoed back; a wrong echo starts it over. Its
// entry here sets up the core (the FPU on, as picolibc's start does for core
// 0) and calls the C# method. Stacks: a machine stack and two shadow stacks
// (runtime.c's entry_shadow_stack), only in programs that start the core.

#define SIO_FIFO_ST (SIO + 0x50)
#define SIO_FIFO_WR (SIO + 0x54)
#define SIO_FIFO_RD (SIO + 0x58)
#define FIFO_VLD (1u << 0)
#define FIFO_RDY (1u << 1)
#define SCB_CPACR (*(volatile uint32_t *)0xE000ED88)

#ifndef CORE1_STACK_SIZE
#define CORE1_STACK_SIZE (8 << 10)
#endif

extern char __interrupt_vector[];

static void (*core1_entry)(void);

// Exclusive loads and stores (Interlocked, the 64-bit lock, Critical-
// Section) exclude the other core only through SRAM's global monitor, and
// the Cortex-M33 sends them there only for memory it takes as shareable,
// which the default memory map's SRAM isn't: each core's own monitor then
// let both take the same lock, and Interlocked.Increment lost counts
// between the cores on a real Pico 2. ACTLR.EXTEXCLALL sends them all to
// the global monitor, as the pico-sdk does; set on each core (it has its
// own ACTLR), before any atomic.
#define SCB_ACTLR (*(volatile uint32_t *)0xE000E008)
#define ACTLR_EXTEXCLALL (1u << 29)

static void exclusives_global(void)
{
    SCB_ACTLR |= ACTLR_EXTEXCLALL;
    __asm__ volatile("dsb\n\tisb" ::: "memory");
}

static void core1_start(void)
{
    exclusives_global();
    // Not cleared here (core 0 did, before the launch): a ring from core 0
    // ending the program meanwhile must still stop this core.
    REG(EPPB_NMI_MASK0) |= 1u << SIO_IRQ_BELL;
    SCB_CPACR |= 0xfu << 20;   // CP10, CP11: the FPU
    __asm__ volatile("dsb\n\tisb" ::: "memory");
    core1_entry();
    for (;;)
        __asm__ volatile("wfe");
}

static void fifo_push(uint32_t value)
{
    while (!(REG(SIO_FIFO_ST) & FIFO_RDY))
        ;
    REG(SIO_FIFO_WR) = value;
    __asm__ volatile("sev");
}

static uint32_t fifo_pop(void)
{
    while (!(REG(SIO_FIFO_ST) & FIFO_VLD))
        __asm__ volatile("wfe");
    return REG(SIO_FIFO_RD);
}

// 0, or -1 if core 1 was already started.
int32_t zero_core1_launch(void (*entry)(void))
{
    static uint64_t stack[CORE1_STACK_SIZE / 8];
    static char shadow[SHADOW_STACK_SIZE / 2] __attribute__((aligned(16)));
    static char interrupt_shadow[SHADOW_STACK_SIZE / 8] __attribute__((aligned(16)));
    static struct zero_core_stacks stacks = { shadow, interrupt_shadow };
    if (zero_core1_stacks)
        return -1;
    core1_entry = entry;
    // Core 1's doorbell is this core's NMI: how its _exit stops this one
    // (core1_start sets up the other way). Cleared first: a reset leaves
    // SIO's doorbells as they were, and the last program may have rung it.
    REG(SIO_DOORBELL_IN_CLR) = 0xffu;
    REG(SIO_DOORBELL_OUT_CLR) = 0xffu;
    REG(EPPB_NMI_MASK0) |= 1u << SIO_IRQ_BELL;
    zero_core1_stacks = &stacks;
    __asm__ volatile("dsb" ::: "memory");
    // The vector table core 0 uses (in RAM once Interrupts.Attach has run).
    uint32_t vectors = *(volatile uint32_t *)0xE000ED08;
    const uint32_t sequence[] = { 0, 0, 1, vectors, (uint32_t)(stack + CORE1_STACK_SIZE / 8), (uint32_t)core1_start };
    unsigned i = 0;
    while (i < sizeof sequence / sizeof sequence[0]) {
        uint32_t command = sequence[i];
        if (command == 0) {
            while (REG(SIO_FIFO_ST) & FIFO_VLD)  // drain what core 1 sent before
                (void)REG(SIO_FIFO_RD);
            __asm__ volatile("sev");
        }
        fifo_push(command);
        i = fifo_pop() == command ? i + 1 : 0;
    }
    return 0;
}

// ---- the arguments --------------------------------------------------------------

// A board has no command line, so arm/board.sh writes the arguments into a
// copy of the program before installing it: into this slot, which it finds
// by its first 16 bytes. The slot is one UF2 block (256 bytes at a multiple
// of 256), so the script rewrites that block whole. Byte 16 is how many
// arguments follow, each ended by a zero byte; a program installed some other
// way has none. argv points into the slot itself, in flash: no copy in RAM.
// volatile: the compiler must read what the flash holds, not what the
// initializer says.
#define ARGS_SIZE 256
#define ARGS_MAX 8
__attribute__((aligned(ARGS_SIZE), used, section(".rodata.zero_board_args")))
volatile const char zero_board_args[ARGS_SIZE] = "ZERO-ARGUMENTS:1";

static void read_arguments(int *argc, char ***argv)
{
    static char name[] = "program";
    static char *arguments[ARGS_MAX + 2] = {name};
    int count = (uint8_t)zero_board_args[16], n = 1, at = 17;
    while (n <= count && n <= ARGS_MAX) {
        int start = at;
        while (at < ARGS_SIZE && zero_board_args[at] != 0)
            at++;
        if (at == ARGS_SIZE)
            break; // no zero byte to end it: not one board.sh wrote
        arguments[n++] = (char *)&zero_board_args[start];
        at++;
    }
    arguments[n] = 0;
    *argc = n;
    *argv = arguments;
}

// ---- start --------------------------------------------------------------------

void zero_start(int *argc, char ***argv)
{
    exclusives_global();
    start_clocks();
    start_console();
    start_led();
    read_arguments(argc, argv);
}
