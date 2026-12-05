// The C side of a kernel module written in C#: the module's entry points, and
// the few C library functions zerocore calls, done with the kernel's own.
//
// The C# code (Module.cs, compiled by bflat to Module_cs.o) uses NEON
// registers (the compiler zeroes and copies memory with them), which kernel
// code may only touch between kernel_neon_begin() and kernel_neon_end(): every
// call into C# goes through enter()/leave(). Inside, the code must not sleep,
// so memory comes from GFP_ATOMIC.
#include <linux/module.h>
#include <linux/kernel.h>
#include <linux/slab.h>
#include <linux/string.h>
#include <asm/neon.h>

MODULE_LICENSE("GPL");
MODULE_DESCRIPTION("A kernel module in C#, built with zero-csharp");

void ZeroInitializeLibrary(void);
void ZeroShutdownLibrary(void);
int zero_module_init(void);
void zero_module_exit(void);

// ---- what zerocore imports from the C library ----

// Console output: whole lines go to the kernel log.
static char line[256];
static size_t line_length;

static void flush_line(void)
{
    if (line_length) {
        pr_info("%.*s\n", (int)line_length, line);
        line_length = 0;
    }
}

long write(int fd, const void *buffer, size_t count)
{
    const char *text = buffer;
    size_t i;
    for (i = 0; i < count; i++) {
        if (text[i] == '\n' || line_length == sizeof line)
            flush_line();
        if (text[i] != '\n')
            line[line_length++] = text[i];
    }
    return count;
}

void *calloc(size_t count, size_t size)
{
    return kcalloc(count, size, GFP_ATOMIC);
}

void free(void *p)
{
    kfree(p);
}

void abort(void)
{
    flush_line();
    panic("zero-csharp: the C# code stopped (abort)");
}

// Thread-local keys: one value per key, enough while only module_init and
// module_exit call into C#, one at a time.
static void *key_values[16];
static int key_count;

int pthread_key_create(unsigned *key, void (*destructor)(void *))
{
    if (key_count == ARRAY_SIZE(key_values))
        return -1;
    *key = key_count++;
    return 0;
}

int pthread_key_delete(unsigned key)
{
    return 0;
}

void *pthread_getspecific(unsigned key)
{
    return key < ARRAY_SIZE(key_values) ? key_values[key] : NULL;
}

int pthread_setspecific(unsigned key, const void *value)
{
    if (key >= ARRAY_SIZE(key_values))
        return -1;
    key_values[key] = (void *)value;
    return 0;
}

// ---- the module ----

static int __init zero_init(void)
{
    int result;
    kernel_neon_begin();
    ZeroInitializeLibrary();
    result = zero_module_init();
    kernel_neon_end();
    flush_line();
    return result;
}

static void __exit zero_exit(void)
{
    kernel_neon_begin();
    zero_module_exit();
    ZeroShutdownLibrary();
    kernel_neon_end();
    flush_line();
}

module_init(zero_init);
module_exit(zero_exit);
