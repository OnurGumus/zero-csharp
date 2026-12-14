// The C side of an Android program: what Android's C library (Bionic) lacks
// of glibc's names, which lib/FileSystem.cs calls everywhere (see there), and
// ZeroSystem's answer. bflat links the program against Bionic itself
// (--libc bionic); everything else zerocore and lib/ call is there under the
// same name as in glibc. No headers, so any clang compiles it, without the
// Android NDK.

// 10: Android (lib/FileSystem.cs, SystemKind). zerocore/native/arm64.S's
// ZeroSystem, which says Linux, is weak, so this one is used instead.
int ZeroSystem(void)
{
    return 10;
}

// Environment.FailFast's trace, and a caught exception's (zerocore/native/
// arm64.S's ZeroBacktrace, which calls glibc's backtrace, is weak: Bionic has
// none). Every arm64 function zerocore and C# code are compiled into keeps a
// frame record, two words: the caller's record, then the return address.
// Each record is higher on the stack than the one before; the walk stops when
// that isn't so. A C function that keeps no record may leave anything in
// x29, and this can run when the program is already failing, so a record
// must be 16-byte aligned, at most 1 MB above the one before, and readable:
// process_vm_readv on our own process returns an error for memory that isn't
// mapped instead of faulting, and opens nothing (a pipe per throw could fail
// once descriptors run out). A caught throw goes on afterwards, so errno is
// left as it was.
struct zero_iovec {
    void *base;
    unsigned long length;
};
long syscall(long number, ...);
int getpid(void);
int *__errno(void);

static int readable(int pid, void *address)
{
    void *copy[2];
    struct zero_iovec local = { copy, 16 }, remote = { address, 16 };
    // process_vm_readv, by number: Bionic's wrapper needs API level 23.
    return syscall(270, pid, &local, 1UL, &remote, 1UL, 0UL) == 16;
}

int ZeroBacktrace(void **frames, int max)
{
    void **record = __builtin_frame_address(0);
    int count = 0;
    int saved = *__errno();
    int pid = getpid();
    while (record && count < max) {
        if (((unsigned long)record & 15) != 0 || !readable(pid, record))
            break;
        void **outer = record[0];
        void *address = record[1];
        if (!address)
            break;
        frames[count++] = address;
        if (outer <= record || (char *)outer - (char *)record > (1 << 20))
            break;
        record = outer;
    }
    *__errno() = saved;
    return count;
}

// Bionic's errno is __errno(); glibc's is __errno_location().

int *__errno_location(void)
{
    return __errno();
}

// glibc's old stat entry points, with a version argument. Bionic's struct
// stat on arm64 is the kernel's, which is glibc's arm64 layout too: the mode
// at 16, the size at 48, the modification time at 88.
int stat(const char *path, void *buffer);
int lstat(const char *path, void *buffer);

int __xstat64(int version, const char *path, void *buffer)
{
    (void)version;
    return stat(path, buffer);
}

int fstat(int fd, void *buffer);
int __fxstat64(int version, int fd, void *buffer)
{
    (void)version;
    return fstat(fd, buffer);
}

int __lxstat64(int version, const char *path, void *buffer)
{
    (void)version;
    return lstat(path, buffer);
}
