// The C side of a macOS program or native library: fix-ups where macOS
// differs from Linux (the processor count, the clock, file information and
// directory entries). The entry point is start.c's for a program,
// library.c's constructor for a native library. Everything else zerocore and
// lib/ call (calloc, write, read, abort, puts, the math
// functions) is in macOS's own C library under the same name as on Linux.

// lib/Threads.cs asks get_nprocs for the processor count, as on Linux;
// macOS's sysconf has it under another number than Linux's.
long sysconf(int name);
#define SC_NPROCESSORS_ONLN 58

int get_nprocs(void)
{
    return (int)sysconf(SC_NPROCESSORS_ONLN);
}

// lib/Clock.cs and the samples call clock_gettime with Linux's numbers: 0 for
// the wall clock, which is 0 on macOS too, and 1 for CLOCK_MONOTONIC, which is
// no clock at all on macOS. This definition comes before the C library's, so
// it answers 0 with the wall clock and anything else with the monotonic one.
typedef unsigned long long u64;
u64 clock_gettime_nsec_np(int clock);
#define CLOCK_REALTIME 0
#define CLOCK_UPTIME_RAW 8

int clock_gettime(int clock, long long *timespec)
{
    u64 now = clock_gettime_nsec_np(clock == 0 ? CLOCK_REALTIME : CLOCK_UPTIME_RAW);
    timespec[0] = (long long)(now / 1000000000);
    timespec[1] = (long long)(now % 1000000000);
    return 0;
}

// lib/FileSystem.cs calls glibc's names, with glibc's layouts: these give
// macOS's answers in them. glibc's struct stat as on arm64: the mode at 16,
// the size at 48, the modification time at 88 (seconds) and 96 (nanoseconds).
// macOS's (arm64): the mode at 4 (16 bits), the modification time at 48 and
// 56, the size at 96. Both systems number the file types (S_IFDIR...) alike.
int stat(const char *path, void *buffer);
int lstat(const char *path, void *buffer);
int *__error(void);
void *readdir(void *dir);
void *memset(void *to, int value, unsigned long size);
void *memcpy(void *to, const void *from, unsigned long size);

static int to_glibc_stat(int result, const unsigned char *mac, unsigned char *out)
{
    if (result != 0)
        return result;
    unsigned mode = *(const unsigned short *)(mac + 4);
    memset(out, 0, 128);
    memcpy(out, mac, 4);             // st_dev, zero-extended
    memcpy(out + 8, mac + 8, 8);     // st_ino
    memcpy(out + 16, &mode, 4);
    memcpy(out + 48, mac + 96, 8);
    memcpy(out + 88, mac + 48, 16);
    return 0;
}

int __xstat64(int version, const char *path, unsigned char *out)
{
    (void)version;
    unsigned char mac[144];
    return to_glibc_stat(stat(path, mac), mac, out);
}

// Darwin arm64 passes open's variadic mode on the stack. Expose
// Linux's open64 name with a fixed third argument for File.Copy.
int open(const char *path, int flags, ...);
int open64(const char *path, int flags, unsigned mode)
{
    return open(path, flags, mode);
}

int fstat(int fd, void *buffer);
int __fxstat64(int version, int fd, unsigned char *out)
{
    (void)version;
    unsigned char mac[144];
    return to_glibc_stat(fstat(fd, mac), mac, out);
}

int __lxstat64(int version, const char *path, unsigned char *out)
{
    (void)version;
    unsigned char mac[144];
    return to_glibc_stat(lstat(path, mac), mac, out);
}

// errno: macOS's numbers, which lib/FileSystem.cs knows.
int *__errno_location(void) { return __error(); }

// glibc's struct dirent64: d_type at 18 and d_name from 19. macOS's: d_type
// at 20, d_name from 21; d_type's numbers are the same. Good until the
// thread's next readdir64, as readdir's entry is.
struct glibc_dirent64 {
    unsigned long long d_ino;
    long long d_off;
    unsigned short d_reclen;
    unsigned char d_type;
    char d_name[1024];
};

void *readdir64(void *dir)
{
    static __thread struct glibc_dirent64 out;
    const unsigned char *entry = readdir(dir);
    if (!entry)
        return 0;
    unsigned short length = *(const unsigned short *)(entry + 18);
    if (length > 1023)
        length = 1023;
    out.d_type = entry[20];
    memcpy(out.d_name, entry + 21, length);
    out.d_name[length] = 0;
    return &out;
}

// pipe2, for lib/ProcessNative.cs: macOS has only pipe. O_CLOEXEC and
// O_NONBLOCK in macOS's numbers (0x1000000, 4), set right after; nothing
// can fork in between unless another thread starts a program at that moment.
int pipe(int fds[2]);
int fcntl(int fd, int command, ...);
#define F_SETFD 2
#define F_GETFL 3
#define F_SETFL 4

int pipe2(int fds[2], int flags)
{
    if (pipe(fds) != 0)
        return -1;
    for (int i = 0; i < 2; i++) {
        if (flags & 0x1000000)
            fcntl(fds[i], F_SETFD, 1);
        if (flags & 4)
            fcntl(fds[i], F_SETFL, fcntl(fds[i], F_GETFL) | 4);
    }
    return 0;
}

// readlink, for zerocore's Environment.ProcessPath, which asks Linux's
// /proc/self/exe: macOS answers that with _NSGetExecutablePath (made
// absolute and resolved by realpath). Any other path goes to readlinkat.
int _NSGetExecutablePath(char *buffer, unsigned *size);
char *realpath(const char *path, char *resolved);
long readlinkat(int fd, const char *path, char *buffer, unsigned long size);
int strcmp(const char *a, const char *b);
unsigned long strlen(const char *s);

long readlink(const char *path, char *buffer, unsigned long size)
{
    if (strcmp(path, "/proc/self/exe") != 0)
        return readlinkat(-2, path, buffer, size); // AT_FDCWD
    char raw[4096], resolved[4096];
    unsigned length = sizeof raw;
    if (_NSGetExecutablePath(raw, &length) != 0 || !realpath(raw, resolved))
        return -1;
    unsigned long n = strlen(resolved);
    if (n > size)
        n = size;
    memcpy(buffer, resolved, n);
    return (long)n;
}


// Environment.FailFast's trace, and a caught exception's: ZeroBacktrace(frames,
// max) fills frames with the return addresses of the calls the thread is in,
// innermost first, and returns how many. Every arm64 function on Apple's
// systems keeps a frame record, two words: the caller's record, then the
// return address; each is higher on the stack than the one before, and the
// first frame of a thread or fiber (ZeroFiberInit) has none (0). libSystem's
// backtrace walks them too, but stops outside the thread's own stack, which
// a fiber's isn't: on the iOS simulator a fiber's trace came out empty. So a
// record must be 16-byte aligned, at most 1 MB above the one before, and
// readable, which vm_read_overwrite answers with an error instead of a fault.
typedef unsigned int mach_port_t;
extern mach_port_t mach_task_self_;
int vm_read_overwrite(mach_port_t task, unsigned long address, unsigned long size,
                      unsigned long data, unsigned long *copied);

int ZeroBacktrace(void **frames, int max)
{
    void **record = __builtin_frame_address(0);
    int count = 0;
    while (record && count < max) {
        void *copy[2];
        unsigned long copied = 0;
        if (((unsigned long)record & 15) != 0
            || vm_read_overwrite(mach_task_self_, (unsigned long)record, 16,
                                 (unsigned long)copy, &copied) != 0
            || copied != 16)
            break;
        void **outer = copy[0];
        void *address = copy[1];
        if (!address)
            break;
        frames[count++] = address;
        if (outer <= record || (char *)outer - (char *)record > (1 << 20))
            break;
        record = outer;
    }
    return count;
}
