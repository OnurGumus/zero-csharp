// The C side of a 64-bit Windows program or native library: the POSIX
// functions zerocore and lib/ call that Windows doesn't have under those names
// (write, read, clock_gettime, fseeko and ftello, the pthreads lib/Threads.cs
// uses), and where the compiler's module list is. The rest of the C library
// (calloc, malloc, puts, fopen, abort, the math functions) comes from Windows'
// own, the Universal CRT;
// memset and memmove from ntdll. The entry point is start.c's (programs) or
// library.c's (native libraries).
//
// Compiled with clang for x86_64-pc-windows-msvc.

#include "declarations.h"

// ---- where the compiler's module list is ------------------------------------
//
// The compiler puts a pointer to each module's header in section
// ".modules$I". The linker sorts sections by the part after "$", so these two
// land just before and just after it, which is what the ELF linker's
// __start___modules and __stop___modules give zerocore on Linux. Startup.cs
// skips the null entries (this first one, and any padding).

#pragma section(".modules$A", read)
#pragma section(".modules$Z", read)
__declspec(allocate(".modules$A")) void *__start___modules[1] = { 0 };
__declspec(allocate(".modules$Z")) void *__stop___modules[1] = { 0 };

// ---- POSIX functions --------------------------------------------------------

static Handle handle_for(int fd)
{
    switch (fd) {
    case 0: return GetStdHandle(STD_INPUT_HANDLE);
    case 1: return GetStdHandle(STD_OUTPUT_HANDLE);
    case 2: return GetStdHandle(STD_ERROR_HANDLE);
    default: return 0;
    }
}

static int is_wake_socket(int fd);
static i64 wake_send(int fd, const void *buffer, u64 count);
static i64 wake_recv(int fd, void *buffer, u64 count);
// Child processes' pipes, null device and processes as fds (see "child
// processes" below): what kind of handle an fd is, and the handle.
enum { HANDLE_FREE, HANDLE_READ, HANDLE_WRITE, HANDLE_FILE, HANDLE_PROCESS };
static int handle_kind(int fd);
static Handle handle_of(int fd);
static i64 handle_write(int fd, const void *buffer, u64 count);
static i64 handle_read(int fd, void *buffer, u64 count);

i64 write(int fd, const void *buffer, u64 count)
{
    if (handle_kind(fd))
        return handle_write(fd, buffer, count);
    if (is_wake_socket(fd))
        return wake_send(fd, buffer, count);
    Handle file = handle_for(fd);
    const char *next = buffer;
    u64 left = count;
    while (left > 0) {
        u32 chunk = left > 0x40000000 ? 0x40000000 : (u32)left;
        u32 written = 0;
        if (!WriteFile(file, next, chunk, &written, 0))
            return -1;
        next += written;
        left -= written;
    }
    return (i64)count;
}

#define KEYS_READ ReadConsoleInputW
#define KEYS_PEEK PeekConsoleInputW
#define KEYS_POLL keys_poll
#include "console-keys.h"

// A typed line from the console, as UTF-8. ReadFile would give it in the
// console's input code page (OEM: 437, 850...), where lib/In reads UTF-8,
// so "café" came out as "caf\uFFFD"; ReadConsoleW gives UTF-16, as .NET
// reads it, and that is converted here. What doesn't fit the caller's
// buffer waits for the next read; a high surrogate at the end of a batch
// waits for its other half. A line that starts with Ctrl+Z is the end, as
// ReadFile and .NET have it.
static char console_text[3 * 1024];
static u32 console_text_at, console_text_end;
static wchar console_high; // a surrogate's first half, held over

static i64 read_console(Handle file, char *bytes, u32 chunk)
{
    while (console_text_at == console_text_end) {
        wchar wide[1025];
        u32 held = console_high != 0, got = 0;
        if (held)
            wide[0] = console_high;
        console_high = 0;
        if (!ReadConsoleW(file, wide + held, 1024 - held, &got, 0))
            return -1;
        if (got == 0)
            return 0;
        if (wide[held] == 0x1A) // Ctrl+Z
            return 0;
        got += held;
        if (wide[got - 1] >= 0xD800 && wide[got - 1] <= 0xDBFF)
            console_high = wide[--got];
        u32 kept = 0;
        for (u32 i = 0; i < got; i++)
            if (wide[i] != '\r')
                wide[kept++] = wide[i];
        console_text_at = 0;
        console_text_end = kept ? (u32)WideCharToMultiByte(CP_UTF8, 0, wide, (int)kept, console_text, sizeof console_text, 0, 0) : 0;
    }
    u32 n = console_text_end - console_text_at;
    if (n > chunk)
        n = chunk;
    for (u32 i = 0; i < n; i++)
        bytes[i] = console_text[console_text_at + i];
    console_text_at += n;
    return n;
}

// A console hands over typed lines ending in "\r\n", so carriage returns from
// a console are dropped (read_console above). In raw mode (Console.ReadKey)
// it hands over keys, as console-keys.h has them. A file or a pipe is passed
// through as it is: its bytes may not be text (lib/In's Read), and In's
// ReadLine handles "\r\n".
i64 read(int fd, void *buffer, u64 count)
{
    if (handle_kind(fd))
        return handle_read(fd, buffer, count);
    if (is_wake_socket(fd))
        return wake_recv(fd, buffer, count);
    Handle file = handle_for(fd);
    char *bytes = buffer;
    u32 chunk = count > 0x40000000 ? 0x40000000 : (u32)count;
    if (fd == 0 && keys_raw)
        return keys_read(buffer, chunk);
    u32 mode;
    if (GetConsoleMode(file, &mode))
        return read_console(file, bytes, chunk);
    u32 got = 0;
    if (!ReadFile(file, bytes, chunk, &got, 0))
        return GetLastError() == ERROR_BROKEN_PIPE ? 0 : -1;
    return got;
}

// ---- threads, as pthreads ---------------------------------------------------
//
// lib/Threads.cs and zerocore's ObjectAllocator use the POSIX names; these are
// the few they need, on Windows threads and thread-local storage.

typedef struct { void *(*start)(void *); void *argument; } ThreadStart;

// The keys with a destructor (zerocore's thread statics, lib's Scratch
// arena, getenv's buffer below): a TLS slot has none, so run_thread calls
// them when the thread's start function returns, as pthreads does. Only
// threads made by pthread_create, and not the main thread at exit: as on
// Linux. A destructor is published after its slot, so a thread that ends
// meanwhile sees either both or neither.
enum { MaxKeyDestructors = 16, DestructorPasses = 4 }; // PTHREAD_DESTRUCTOR_ITERATIONS
static struct { u32 index; void (*destructor)(void *); } key_destructors[MaxKeyDestructors];
static int key_destructor_count;

static void run_key_destructors(void)
{
    int count = __atomic_load_n(&key_destructor_count, __ATOMIC_ACQUIRE);
    // A destructor may set a key again: look again, a few times, as pthreads does.
    for (int pass = 0; pass < DestructorPasses; pass++) {
        int called = 0;
        for (int i = 0; i < count; i++) {
            void (*destructor)(void *) = __atomic_load_n(&key_destructors[i].destructor, __ATOMIC_ACQUIRE);
            if (!destructor)
                continue;
            u32 index = key_destructors[i].index;
            void *value = TlsGetValue(index);
            if (value) {
                TlsSetValue(index, 0);
                destructor(value);
                called = 1;
            }
        }
        if (!called)
            break;
    }
}

static u32 run_thread(void *parameter)
{
    ThreadStart start = *(ThreadStart *)parameter;
    HeapFree(GetProcessHeap(), 0, parameter);
    start.start(start.argument);
    run_key_destructors();
    return 0;
}

// pthread_attr_t as lib/Threads.cs's NativeThread uses it: the stack size
// only, which CreateThread reserves (0: the program's default).
typedef struct { u64 stack_size; } ThreadAttributes;

int pthread_attr_init(ThreadAttributes *attributes)
{
    attributes->stack_size = 0;
    return 0;
}

int pthread_attr_setstacksize(ThreadAttributes *attributes, u64 size)
{
    attributes->stack_size = size;
    return 0;
}

int pthread_attr_getstacksize(ThreadAttributes *attributes, u64 *size)
{
    *size = attributes->stack_size;
    return 0;
}

int pthread_attr_destroy(ThreadAttributes *attributes)
{
    (void)attributes;
    return 0;
}

int pthread_create(Handle *thread, ThreadAttributes *attributes, void *(*start)(void *), void *argument)
{
    u64 stack_size = attributes ? attributes->stack_size : 0;
    ThreadStart *parameter = HeapAlloc(GetProcessHeap(), 0, sizeof(ThreadStart));
    if (!parameter)
        return 11; // EAGAIN
    parameter->start = start;
    parameter->argument = argument;
    // STACK_SIZE_PARAM_IS_A_RESERVATION: reserved, committed as it grows.
    *thread = CreateThread(0, stack_size, run_thread, parameter, stack_size ? 0x10000 : 0, 0);
    if (!*thread) {
        HeapFree(GetProcessHeap(), 0, parameter);
        return 11;
    }
    return 0;
}

// What a thread waiting for another's static constructor calls between checks.
int sched_yield(void)
{
    SwitchToThread();
    return 0;
}

int pthread_join(Handle thread, void **result)
{
    WaitForSingleObject(thread, 0xFFFFFFFF);
    CloseHandle(thread);
    if (result)
        *result = 0;
    return 0;
}

int pthread_key_create(u64 *key, void (*destructor)(void *))
{
    // A slot for the destructor, claimed without ever counting past the
    // table: a thread ending meanwhile reads only slots below the count.
    int slot = 0;
    if (destructor) {
        slot = __atomic_load_n(&key_destructor_count, __ATOMIC_ACQUIRE);
        do {
            if (slot >= MaxKeyDestructors)
                return 11; // EAGAIN
        } while (!__atomic_compare_exchange_n(&key_destructor_count, &slot, slot + 1, 0, __ATOMIC_ACQ_REL, __ATOMIC_ACQUIRE));
    }
    u32 index = TlsAlloc();
    if (index == 0xFFFFFFFF)
        return 11; // a claimed slot stays without a destructor: skipped
    *key = index;
    if (destructor) {
        key_destructors[slot].index = index;
        __atomic_store_n(&key_destructors[slot].destructor, destructor, __ATOMIC_RELEASE);
    }
    return 0;
}

// For a native library that unloads (ZeroShutdownLibrary).
int pthread_key_delete(u64 key) { return TlsFree((u32)key) ? 0 : 22; }

void *pthread_getspecific(u64 key) { return TlsGetValue((u32)key); }

int pthread_setspecific(u64 key, void *value) { return TlsSetValue((u32)key, value) ? 0 : 22; }

int get_nprocs(void) { return (int)GetActiveProcessorCount(0xFFFF); }

// lib/File.cs passes paths as UTF-8, as every other target takes them; the
// Universal CRT's fopen and remove read them in the ANSI code page, which
// garbles or refuses any other character. These take UTF-8 and call the
// UTF-16 functions. Like getenv below, they are linked with /wrap:fopen and
// /wrap:remove, which send calls here, since the Universal CRT is read first.
enum { MaxPath = 4096 }; // in UTF-16 units; lib/File.cs's limit is 1024 bytes

void *__wrap_fopen(const char *path, const char *mode)
{
    wchar wide_path[MaxPath], wide_mode[16];
    if (!MultiByteToWideChar(CP_UTF8, 0, path, -1, wide_path, MaxPath)
        || !MultiByteToWideChar(CP_UTF8, 0, mode, -1, wide_mode, 16))
        return 0;
    return _wfopen(wide_path, wide_mode);
}

int __wrap_remove(const char *path)
{
    wchar wide_path[MaxPath];
    if (!MultiByteToWideChar(CP_UTF8, 0, path, -1, wide_path, MaxPath))
        return -1;
    return _wremove(wide_path);
}

// ---- files and directories, for lib/FileSystem.cs -------------------------
//
// lib/FileSystem.cs calls glibc's names with glibc's layouts and UTF-8 paths;
// these answer through the UTF-16 Win32 functions. Failures set the Universal
// CRT's errno, with its numbers (which lib/FileSystem.cs knows). mkdir, rmdir,
// rename, getcwd and chdir are linked with /wrap:, like fopen; the others
// aren't in the Universal CRT.

// Which system this is: zerocore/native/win-x64.S and win-arm64.S say (4, or
// 5 on UEFI).

int *__errno_location(void) { return _errno(); }

// The Universal CRT's errno for the thread's last Win32 error.
static int set_errno_from_win32(void)
{
    int e;
    switch (GetLastError()) {
    case 2: case 3: case 15: case 53: case 67: e = 2; break;   // not found: ENOENT
    case 5: case 19: case 32: case 33: e = 13; break;          // EACCES
    case 80: case 183: e = 17; break;                          // EEXIST
    case 145: e = 41; break;                                   // ENOTEMPTY
    case 267: e = 20; break;                                   // ENOTDIR
    case 17: e = 18; break;                                    // EXDEV
    case 206: e = 38; break;                                   // ENAMETOOLONG
    case 123: case 161: e = 22; break;                         // EINVAL
    case 39: case 112: e = 28; break;                          // ENOSPC
    default: e = 5; break;                                     // EIO
    }
    *_errno() = e;
    return -1;
}

static int widen(const char *path, wchar *wide)
{
    if (MultiByteToWideChar(CP_UTF8, 0, path, -1, wide, MaxPath))
        return 1;
    *_errno() = 38; // ENAMETOOLONG, or not UTF-8
    return 0;
}

// glibc's struct stat as on arm64: the mode at 16, the size at 48, the
// modification time at 88 (seconds) and 96 (nanoseconds). The attributes are
// the path's own, so a symbolic link to a directory is a directory to stat
// and a link to lstat.
static int stat_windows(const char *path, unsigned char *out, int follow)
{
    wchar wide[MaxPath];
    FileAttributeData data;
    if (!widen(path, wide))
        return -1;
    if (!GetFileAttributesExW(wide, 0, &data))
        return set_errno_from_win32();
    for (int i = 0; i < 128; i++)
        out[i] = 0;
    u32 mode = !follow && (data.attributes & FILE_ATTRIBUTE_REPARSE_POINT) ? 0xA000
             : (data.attributes & FILE_ATTRIBUTE_DIRECTORY) ? 0x4000 : 0x8000;
    *(u32 *)(out + 16) = mode;
    *(i64 *)(out + 48) = (i64)(((u64)data.size_high << 32) | data.size_low);
    // 100-nanosecond intervals since 1601 to seconds and nanoseconds since 1970.
    u64 ticks = ((u64)data.written.high << 32) | data.written.low;
    i64 since1970 = (i64)ticks - 116444736000000000ll;
    *(i64 *)(out + 88) = (i64)(since1970 / 10000000);
    *(i64 *)(out + 96) = (i64)(since1970 % 10000000 * 100);
    return 0;
}

IMPORT Handle CreateFileW(const wchar *name, u32 access, u32 share, void *security, u32 creation, u32 flags, Handle model);
IMPORT u64 GetTickCount64(void);
typedef struct {
    u32 attributes;
    FileTime created, accessed, written;
    u32 volume, size_high, size_low, links, index_high, index_low;
} FileInformation; // BY_HANDLE_FILE_INFORMATION
IMPORT int GetFileInformationByHandle(Handle file, FileInformation *info);

// Open directories as well as files. For rename compare the directory
// entries themselves, for copy compare the files they point to.
static int file_identity(const char *path, unsigned char *out, int follow)
{
    u32 flags = 0x02000000; // FILE_FLAG_BACKUP_SEMANTICS
    if (!follow) flags |= 0x00200000; // FILE_FLAG_OPEN_REPARSE_POINT
    wchar wide[MaxPath];
    if (!widen(path, wide))
        return -1;
    Handle file = CreateFileW(wide, 0, 7, 0, 3, flags, 0);
    if (file == INVALID_HANDLE_VALUE)
        return set_errno_from_win32();
    FileInformation info;
    int result = GetFileInformationByHandle(file, &info) ? 0 : set_errno_from_win32();
    CloseHandle(file);
    if (result == 0) {
        *(u64 *)out = info.volume;
        *(u64 *)(out + 8) = ((u64)info.index_high << 32) | info.index_low;
    }
    return result;
}

int __xstat64(int version, const char *path, unsigned char *out)
{
    return version == 1 ? file_identity(path, out, 1) : stat_windows(path, out, 1);
}

int __lxstat64(int version, const char *path, unsigned char *out)
{
    return version == 1 ? file_identity(path, out, 0) : stat_windows(path, out, 0);
}

// A directory being read: FindFirstFileW's handle, the entry it found first,
// and glibc's struct dirent64 to answer in (d_type at 18, d_name from 19).
typedef struct {
    unsigned long long d_ino;
    long long d_off;
    unsigned short d_reclen;
    unsigned char d_type;
    char d_name[1024];
} Dirent64;

typedef struct {
    Handle find;
    int pending; // FindFirstFileW's entry hasn't been returned yet
    FindData data;
    Dirent64 entry;
} Dir;

void *opendir(const char *path)
{
    wchar pattern[MaxPath];
    if (!widen(path, pattern))
        return 0;
    int n = 0;
    while (pattern[n])
        n++;
    if (n + 3 > MaxPath) {
        *_errno() = 38;
        return 0;
    }
    if (n > 0 && pattern[n - 1] != '\\' && pattern[n - 1] != '/')
        pattern[n++] = '\\';
    pattern[n++] = '*';
    pattern[n] = 0;
    Dir *dir = HeapAlloc(GetProcessHeap(), 0, sizeof(Dir));
    if (!dir) {
        *_errno() = 12; // ENOMEM
        return 0;
    }
    dir->find = FindFirstFileW(pattern, &dir->data);
    dir->pending = 1;
    if (dir->find == INVALID_HANDLE_VALUE) {
        if (GetLastError() == 2) {
            dir->pending = 0; // a drive's root with nothing in it
        } else {
            set_errno_from_win32();
            HeapFree(GetProcessHeap(), 0, dir);
            return 0;
        }
    }
    return dir;
}

void *readdir64(Dir *dir)
{
    if (dir->find == INVALID_HANDLE_VALUE)
        return 0;
    if (!dir->pending) {
        if (!FindNextFileW(dir->find, &dir->data)) {
            if (GetLastError() != 18) // ERROR_NO_MORE_FILES: the end, not an error
                set_errno_from_win32();
            return 0;
        }
    }
    dir->pending = 0;
    u32 attributes = dir->data.attributes;
    u32 tag = dir->data.reparse_tag;
    dir->entry.d_type = (attributes & FILE_ATTRIBUTE_REPARSE_POINT)
            && (tag == IO_REPARSE_TAG_SYMLINK || tag == IO_REPARSE_TAG_MOUNT_POINT) ? 10
        : (attributes & FILE_ATTRIBUTE_DIRECTORY) ? 4 : 8;
    if (!WideCharToMultiByte(CP_UTF8, 0, dir->data.name, -1, dir->entry.d_name,
                             sizeof dir->entry.d_name, 0, 0))
        dir->entry.d_name[0] = 0;
    return &dir->entry;
}

int closedir(Dir *dir)
{
    if (dir->find != INVALID_HANDLE_VALUE)
        FindClose(dir->find);
    HeapFree(GetProcessHeap(), 0, dir);
    return 0;
}

int __wrap_mkdir(const char *path, int mode)
{
    (void)mode;
    wchar wide[MaxPath];
    if (!widen(path, wide))
        return -1;
    return CreateDirectoryW(wide, 0) ? 0 : set_errno_from_win32();
}

int __wrap_rmdir(const char *path)
{
    wchar wide[MaxPath];
    if (!widen(path, wide))
        return -1;
    return RemoveDirectoryW(wide) ? 0 : set_errno_from_win32();
}

// As POSIX's rename: replaces a file already at `to`. Between drives a file
// is copied (directories can't be).
int __wrap_rename(const char *from, const char *to)
{
    wchar wide_from[MaxPath], wide_to[MaxPath];
    if (!widen(from, wide_from) || !widen(to, wide_to))
        return -1;
    return MoveFileExW(wide_from, wide_to, MOVEFILE_REPLACE_EXISTING | MOVEFILE_COPY_ALLOWED)
        ? 0 : set_errno_from_win32();
}

char *__wrap_getcwd(char *buffer, unsigned long long size)
{
    wchar wide[MaxPath];
    u32 length = GetCurrentDirectoryW(MaxPath, wide);
    if (length == 0 || length >= MaxPath) {
        set_errno_from_win32();
        return 0;
    }
    if (!WideCharToMultiByte(CP_UTF8, 0, wide, -1, buffer, (int)size, 0, 0)) {
        *_errno() = 34; // ERANGE
        return 0;
    }
    return buffer;
}

int __wrap_chdir(const char *path)
{
    wchar wide[MaxPath];
    if (!widen(path, wide))
        return -1;
    return SetCurrentDirectoryW(wide) ? 0 : set_errno_from_win32();
}

// Environment.GetEnvironmentVariable passes the name as UTF-8 and expects the
// value back as UTF-8; the Universal CRT's getenv speaks the ANSI code page.
// This one goes through the UTF-16 environment instead. The linker reads the
// Universal CRT before this file, so a getenv here would clash with its; the
// link passes /wrap:getenv instead, which sends calls to getenv here.
// (Environment.Exit uses the Universal CRT's exit, which flushes its files.)
//
// The value is in a buffer of the calling thread's own, valid until that
// thread's next getenv (Environment copies it at once): one buffer for every
// thread let a second thread's call rewrite the value while the first was
// still reading it. The buffer grows to the longest value asked for and is
// freed when the thread ends (pthread_key_create's destructor above).
typedef struct { u64 size; char text[]; } EnvBuffer;
static u32 env_key;
static int env_key_state; // 0: no key yet, 1: being made, 2: made, 3: none to be had

static void free_env_buffer(void *buffer) { HeapFree(GetProcessHeap(), 0, buffer); }

static char *env_buffer(u64 size)
{
    int state = __atomic_load_n(&env_key_state, __ATOMIC_ACQUIRE);
    if (state != 2) {
        int expected = 0;
        if (__atomic_compare_exchange_n(&env_key_state, &expected, 1, 0, __ATOMIC_ACQ_REL, __ATOMIC_ACQUIRE)) {
            u64 key = 0;
            int made = pthread_key_create(&key, free_env_buffer) == 0;
            if (made)
                env_key = (u32)key;
            __atomic_store_n(&env_key_state, made ? 2 : 3, __ATOMIC_RELEASE);
        }
        while ((state = __atomic_load_n(&env_key_state, __ATOMIC_ACQUIRE)) == 1)
            Sleep(0);
        if (state != 2)
            return 0;
    }
    EnvBuffer *buffer = TlsGetValue(env_key);
    if (buffer && buffer->size >= size)
        return buffer->text;
    if (buffer)
        HeapFree(GetProcessHeap(), 0, buffer);
    buffer = HeapAlloc(GetProcessHeap(), 0, sizeof(EnvBuffer) + size);
    if (buffer)
        buffer->size = size;
    TlsSetValue(env_key, buffer);
    return buffer ? buffer->text : 0;
}

#ifdef ZERO_DOTNET_COMPAT
// For dotnet/native/compat-win.c's getenv, which keeps the value elsewhere:
// .NET makes its threads without run_thread, so nothing would call the key's
// destructor when one of them ends.
void free_thread_environment(void)
{
    if (__atomic_load_n(&env_key_state, __ATOMIC_ACQUIRE) != 2)
        return;
    void *buffer = TlsGetValue(env_key);
    if (buffer) {
        TlsSetValue(env_key, 0);
        free_env_buffer(buffer);
    }
}
#endif

int ZeroSetEnvironment(const wchar *name, const wchar *value)
{
    if (SetEnvironmentVariableW(name, value))
        return 0;
    return !value && GetLastError() == 203 ? 0 : -1; // ERROR_ENVVAR_NOT_FOUND
}

static char *read_environment(const wchar *wide_name)
{
    for (;;) {
        u32 needed = GetEnvironmentVariableW(wide_name, 0, 0); // in UTF-16 units, with the NUL
        if (needed == 0)
            return 0;
        // The UTF-16 value, then its UTF-8 (at most 3 bytes a unit) after it.
        char *text = env_buffer((u64)needed * 2 + (u64)needed * 3);
        if (!text)
            return 0;
        wchar *wide = (wchar *)text;
        SetLastError(0);
        u32 length = GetEnvironmentVariableW(wide_name, wide, needed);
        if (length == 0)
            return GetLastError() ? 0 : ""; // removed meanwhile, or empty
        if (length >= needed)
            continue; // longer meanwhile: size it again
        char *value = text + (u64)needed * 2;
        return WideCharToMultiByte(CP_UTF8, 0, wide, -1, value, (int)needed * 3, 0, 0) ? value : 0;
    }
}

char *__wrap_getenv(const char *name)
{
    wchar small[256];
    if (MultiByteToWideChar(CP_UTF8, 0, name, -1, small, 256))
        return read_environment(small);

    int count = MultiByteToWideChar(CP_UTF8, 0, name, -1, 0, 0);
    if (count <= 0)
        return 0;
    wchar *wide = HeapAlloc(GetProcessHeap(), 0, (u64)count * sizeof(wchar));
    if (!wide)
        return 0;
    char *value = MultiByteToWideChar(CP_UTF8, 0, name, -1, wide, count)
        ? read_environment(wide) : 0;
    HeapFree(GetProcessHeap(), 0, wide);
    return value;
}

// Linux's clock numbers, as lib/Clock.cs passes them: 0 is the wall clock
// (CLOCK_REALTIME), anything else the monotonic clock.
int clock_gettime(int clock, i64 *timespec)
{
    if (clock == 0) {
        // 100-nanosecond intervals since 1601-01-01, which was 11644473600
        // seconds before 1970-01-01.
        u64 now;
        GetSystemTimePreciseAsFileTime(&now);
        now -= 116444736000000000ull;
        timespec[0] = (i64)(now / 10000000);
        timespec[1] = (i64)(now % 10000000) * 100;
        return 0;
    }
    i64 count, frequency;
    QueryPerformanceCounter(&count);
    QueryPerformanceFrequency(&frequency);
    timespec[0] = count / frequency;
    timespec[1] = (count % frequency) * 1000000000 / frequency;
    return 0;
}

// struct tm's first nine fields: all zerocore's TimeZoneInfo reads.
typedef struct { int sec, min, hour, mday, mon, year, wday, yday, isdst; } zero_tm;

// A Unix time broken down as UTC, for any year (Howard Hinnant's
// civil_from_days).
static void civil_tm(i64 t, zero_tm *tm)
{
    i64 days = t / 86400, rest = t % 86400;
    if (rest < 0) {
        rest += 86400;
        days--;
    }
    tm->hour = (int)(rest / 3600);
    tm->min = (int)(rest / 60 % 60);
    tm->sec = (int)(rest % 60);
    tm->wday = (int)(((days % 7) + 11) % 7); // 1970-01-01 was a Thursday
    i64 z = days + 719468;
    i64 era = (z >= 0 ? z : z - 146096) / 146097;
    i64 day_of_era = z - era * 146097;
    i64 year_of_era = (day_of_era - day_of_era / 1460 + day_of_era / 36524 - day_of_era / 146096) / 365;
    i64 day_of_year = day_of_era - (365 * year_of_era + year_of_era / 4 - year_of_era / 100);
    i64 shifted = (5 * day_of_year + 2) / 153; // 0 is March
    i64 month = shifted < 10 ? shifted + 3 : shifted - 9;
    tm->mday = (int)(day_of_year - (153 * shifted + 2) / 5 + 1);
    tm->mon = (int)(month - 1);
    tm->year = (int)(year_of_era + era * 400 + (month <= 2) - 1900);
    tm->yday = 0;
    tm->isdst = 0;
}

static i64 days_from_civil(i64 year, int month, int day)
{
    year -= month <= 2;
    i64 era = (year >= 0 ? year : year - 399) / 400;
    i64 year_of_era = year - era * 400;
    i64 day_of_year = (153 * (month > 2 ? month - 3 : month + 9) + 2) / 5 + day - 1;
    i64 day_of_era = year_of_era * 365 + year_of_era / 4 - year_of_era / 100 + day_of_year;
    return era * 146097 + day_of_era - 719468;
}

int _localtime64_s(zero_tm *tm, const i64 *time);

// Local time by the system's time zone settings, for zerocore's
// TimeZoneInfo.Local. The Universal CRT's _localtime64_s takes 1970 to 3000:
// outside that, the offset at the nearer end.
zero_tm *localtime_r(const i64 *time, zero_tm *result)
{
    i64 t = *time;
    i64 probe = t < 0 ? 0 : t > 32535215999ll ? 32535215999ll : t;
    zero_tm local;
    if (_localtime64_s(&local, &probe) != 0)
        return 0;
    if (probe == t) {
        *result = local;
        return result;
    }
    i64 offset = days_from_civil(local.year + 1900ll, local.mon + 1, local.mday) * 86400
        + local.hour * 3600 + local.min * 60 + local.sec - probe;
    civil_tm(t + offset, result);
    return result;
}

// No symbolic link names the zone here; TimeZoneInfo.Local's Id is then TZ or
// "Local". Linux's /proc/self/exe, which zerocore's Environment.ProcessPath
// reads, is the program's own file (GetModuleFileNameW).
IMPORT u32 GetModuleFileNameW(Handle module, wchar *buffer, u32 size);

i64 readlink(const char *path, char *buffer, u64 size)
{
    const char *self = "/proc/self/exe";
    for (int i = 0; ; i++) {
        if (path[i] != self[i])
            return -1;
        if (!path[i])
            break;
    }
    wchar wide[MaxPath];
    u32 length = GetModuleFileNameW(0, wide, MaxPath);
    if (length == 0 || length >= MaxPath)
        return -1;
    int n = WideCharToMultiByte(CP_UTF8, 0, wide, (int)length, buffer, (int)size, 0, 0);
    return n > 0 ? n : -1;
}

// 64-bit file positions for lib/File.cs. POSIX calls these fseeko and ftello;
// the Universal CRT has them as _fseeki64 and _ftelli64.
int fseeko(void *stream, i64 offset, int origin) { return _fseeki64(stream, offset, origin); }

i64 ftello(void *stream) { return _ftelli64(stream); }

// ---- fiber stacks -----------------------------------------------------------
//
// lib/Fibers.cs puts a guard page under each fiber's stack, with the POSIX
// calls: mprotect with Linux's flags (0: no access, 3: read and write).

int getpagesize(void) { return 4096; }

int mprotect(void *address, u64 length, int protection)
{
    u32 old;
    return VirtualProtect(address, length, protection == 0 ? PAGE_NOACCESS : PAGE_READWRITE, &old) ? 0 : -1;
}

// ---- guard pages for arenas -------------------------------------------------
//
// lib/ArenaGuard.cs gets an arena's blocks with mmap and hears of faults
// through sigaction, with Linux's arguments and structures.
//
// mmap without an address is new, zeroed pages. mmap over pages it gave
// before, with MAP_FIXED (0x10) and no access rights, is how ArenaGuard
// gives memory up for good. Decommitting does that here: the memory goes
// back to the system, the addresses stay reserved, and touching them is an
// access violation.
void *mmap(void *address, u64 length, int protection, int flags, int file, i64 offset)
{
    (void)file; (void)offset;
    if (!address)
    {
        address = VirtualAlloc(0, length, MEM_RESERVE | MEM_COMMIT, protection == 0 ? PAGE_NOACCESS : PAGE_READWRITE);
        return address ? address : (void *)-1;
    }
    if ((flags & 0x10) && protection == 0 && VirtualFree(address, length, MEM_DECOMMIT))
        return address;
    return (void *)-1;
}

// sigaction for SIGSEGV (11) only: the handler, the first field of Linux's
// struct sigaction, is called for an access violation, with the address
// where Linux's siginfo_t has it, 16 bytes in. When it returns, Windows
// goes on looking for a handler, and ends the program if there is none.
// A null handler (SIG_DFL) stops the calls.
typedef void (*FaultHandler)(int signal, void *information, void *context);
static FaultHandler fault_handler;
static void *fault_filter_added;

typedef struct ExceptionRecord {
    u32 code, flags;
    struct ExceptionRecord *next;
    void *address;
    u32 count;
    u64 information[15];
} ExceptionRecord; // EXCEPTION_RECORD
typedef struct { ExceptionRecord *record; void *context; } ExceptionPointers;

// Whether this thread is inside ZeroBacktrace. The system's unwinder can read
// a bad address on a frame it misreads and catch that fault itself;
// fault_filter runs first, so it leaves that thread's faults alone.
// Otherwise each such fault would be a FailFast that prints a trace, walks
// the stack again, faults again, and never ends.
// A thread-local slot says so; without one (TlsAlloc failed) a slot of
// backtrace_threads does, one per walking thread (the allocation report,
// and on x64 the leak report, walk on every allocation, on any thread), 0
// in a free slot.
static u32 backtrace_key;
static int backtrace_key_state; // 0: new, 1: creating, 2: ready, 3: unavailable
#define BACKTRACE_SLOTS 64
static volatile u32 backtrace_threads[BACKTRACE_SLOTS];
IMPORT u32 GetCurrentThreadId(void);
IMPORT u32 GetCurrentProcessId(void);

// TlsGetValue sets the last error, which the faulting code may still read.
static int in_backtrace(void)
{
    if (__atomic_load_n(&backtrace_key_state, __ATOMIC_ACQUIRE) == 2) {
        u32 error = GetLastError();
        int inside = TlsGetValue(backtrace_key) != 0;
        SetLastError(error);
        return inside;
    }
    u32 thread = GetCurrentThreadId();
    for (int i = 0; i < BACKTRACE_SLOTS; i++)
        if (backtrace_threads[i] == thread)
            return 1;
    return 0;
}

// The threads inside a fault filter (fault_filter, or zerocore's through
// ZeroAddFaultFilter), one per slot, 0 in a free one: zerocore's
// CatchFrames.Fail asks (ZeroInFaultHandler) and makes no exception there,
// where its HeapAlloc could be in the middle of the one the fault stopped.
// No thread-local slot: TlsGetValue is fine here, but making one isn't.
// A filter entered inside another on the same thread (a fault in a filter)
// finds its thread there and takes no second slot. With every slot taken
// the thread is counted in unmarked_handlers instead, and while that isn't
// 0 every thread counts as inside a filter: a failed check anywhere ends
// the program rather than the unmarked thread making its exception.
#define HANDLER_SLOTS 64
#define HANDLER_ALREADY_MARKED -1
#define HANDLER_UNMARKED -2
static volatile u32 handler_threads[HANDLER_SLOTS];
static volatile int unmarked_handlers;

// The slot taken, for leave_handler.
static int enter_handler(void)
{
    u32 thread = GetCurrentThreadId();
    // Only this thread writes its own id in or out.
    for (int i = 0; i < HANDLER_SLOTS; i++)
        if (__atomic_load_n(&handler_threads[i], __ATOMIC_ACQUIRE) == thread)
            return HANDLER_ALREADY_MARKED;
    for (int i = 0; i < HANDLER_SLOTS; i++)
        if (__sync_bool_compare_and_swap(&handler_threads[i], 0, thread))
            return i;
    __atomic_add_fetch(&unmarked_handlers, 1, __ATOMIC_SEQ_CST);
    return HANDLER_UNMARKED;
}

static void leave_handler(int slot)
{
    if (slot == HANDLER_UNMARKED)
        __atomic_sub_fetch(&unmarked_handlers, 1, __ATOMIC_SEQ_CST);
    else if (slot >= 0)
        __atomic_store_n(&handler_threads[slot], 0, __ATOMIC_RELEASE);
}

int ZeroInFaultHandler(void)
{
    if (__atomic_load_n(&unmarked_handlers, __ATOMIC_ACQUIRE) != 0)
        return 1;
    u32 thread = GetCurrentThreadId();
    for (int i = 0; i < HANDLER_SLOTS; i++)
        if (__atomic_load_n(&handler_threads[i], __ATOMIC_ACQUIRE) == thread)
            return 1;
    return 0;
}

static int fault_filter(void *pointers)
{
    ExceptionRecord *record = ((ExceptionPointers *)pointers)->record;
    FaultHandler handler = fault_handler;
    if (in_backtrace())
        return 0; // EXCEPTION_CONTINUE_SEARCH
    if (handler && record->code == 0xC0000005u && record->count >= 2)
    {
        u64 information[4] = { 0, 0, record->information[1], 0 };
        int slot = enter_handler();
        handler(11, information, 0);
        leave_handler(slot);
    }
    return 0; // EXCEPTION_CONTINUE_SEARCH
}

int sigaction(int signal, const void *action, void *previous)
{
    if (previous)
        for (int i = 0; i < 152; i++)
            ((char *)previous)[i] = 0;
    if (signal != 11)
        return 0;
    fault_handler = action ? *(FaultHandler *)action : 0;
    if (fault_handler && !fault_filter_added)
        fault_filter_added = AddVectoredExceptionHandler(1, fault_filter);
    return 0;
}

// zerocore/Runtime/SignalChain.cs, which lib/ArenaGuard.cs doesn't call
// here (fault_filter passes each fault on by itself). raise is the UCRT's.
int pthread_sigmask(int how, const void *set, void *previous)
{
    (void)how; (void)set; (void)previous;
    return -1;
}

// When a DLL unloads (win/library.c): the filter above, if it was added,
// would otherwise stay in the process's list, and the next access violation
// anywhere in the process would call into the freed DLL.
void zero_remove_fault_filters(void)
{
    void *filter = fault_filter_added;
    fault_filter_added = 0;
    fault_handler = 0;
    if (filter)
        RemoveVectoredExceptionHandler(filter);
}

// For zerocore's Runtime/Faults.cs, which makes a fault in compiled C# code
// (a null dereference, an integer division by zero) a throw: the bounds of
// that code, and a vectored exception handler, first in line, with its
// removal. The compiler puts the code in ".managedcode$I", the linker sorts
// sections by the part after "$", and bflat merges .managedcode into .text,
// so these two functions land just before and just after it. Their bodies
// differ, so /opt:icf doesn't fold them into one.
__attribute__((section(".managedcode$A"), used)) static int managed_code_first(void) { return 1; }
__attribute__((section(".managedcode$Z"), used)) static int managed_code_last(void) { return 2; }

void ZeroManagedCode(void **start, void **end)
{
    *start = (void *)managed_code_first;
    *end = (void *)managed_code_last;
}

static int (*zerocore_filter)(void *pointers);

static int zerocore_filter_call(void *pointers)
{
    int slot = enter_handler();
    int result = zerocore_filter(pointers);
    leave_handler(slot);
    return result;
}

void *ZeroAddFaultFilter(int (*filter)(void *pointers))
{
    zerocore_filter = filter;
    return AddVectoredExceptionHandler(1, zerocore_filter_call);
}

void ZeroRemoveFaultFilter(void *filter)
{
    RemoveVectoredExceptionHandler(filter);
}

// Whether the function at pc has an exception handler of its own
// (__try/__except, a C++ catch): Faults.cs's handler runs before any, and
// leaves a fault in such a function to it. From the function's unwind data:
// none at all means a leaf function, which has no handler. On x64,
// UNWIND_INFO's first byte holds the flags above its 3-bit version
// (UNW_FLAG_EHANDLER 1, UNW_FLAG_UHANDLER 2), and UNW_FLAG_CHAININFO (4)
// means the function's primary entry follows the unwind codes. On arm64 an
// entry's low 2 bits are 0 when it points to .xdata, whose header has the X
// bit (20) when exception data follows; packed unwind data has none.
IMPORT void *RtlLookupFunctionEntry(u64 pc, u64 *image_base, void *history);

int ZeroHasExceptionHandler(u64 pc)
{
    u64 image_base;
    u32 *entry = RtlLookupFunctionEntry(pc, &image_base, 0);
    if (!entry)
        return 0;
#if defined(__x86_64__)
    for (int chained = 0; chained < 8; chained++) {
        unsigned char *info = (unsigned char *)(image_base + entry[2]);
        unsigned flags = info[0] >> 3u;
        if (flags & 3)
            return 1;
        if (!(flags & 4))
            return 0;
        // The chained RUNTIME_FUNCTION, after an even number of 2-byte codes.
        entry = (u32 *)(info + 4 + ((info[2] + 1) & ~1) * 2);
    }
    return 0;
#else
    u32 data = entry[1];
    if (data & 3)
        return 0;
    return (*(u32 *)(image_base + data) >> 20) & 1;
#endif
}

int usleep(u32 microseconds)
{
    Sleep((microseconds + 999) / 1000);
    return 0;
}

// ---- random bytes, for lib/CryptoRandom.cs ----------------------------------
//
// getentropy from BCryptGenRandom with the system's preferred generator
// (BCRYPT_USE_SYSTEM_PREFERRED_RNG, 2), looked up at run time so programs
// that never ask for random bytes don't import bcrypt.dll.

int getentropy(void *buffer, u64 length)
{
    typedef long (*GenRandom)(void *, void *, u32, u32);
    static GenRandom gen_random;
    if (length > 256)
        return -1;
    if (!gen_random) {
        Handle module = LoadLibraryA("bcrypt.dll");
        if (module)
            gen_random = (GenRandom)GetProcAddress(module, "BCryptGenRandom");
        if (!gen_random)
            return -1;
    }
    return gen_random(0, buffer, (u32)length, 2) == 0 ? 0 : -1;
}

// ---- trusted root certificates, for lib/CryptoX509Chain.cs -------------------
//
// ZeroRootCertificate walks the system's ROOT store, one certificate per
// call: given the one before (null to start), it returns the next one's
// context and points data and length at its DER bytes, valid until the next
// call; null at the end. crypt32.dll is looked up at run time, so programs
// that never check a chain don't import it. CertEnumCertificatesInStore
// frees the context it is given, so the walk keeps nothing.

typedef struct {
    u32 encoding_type;
    unsigned char *encoded;
    u32 length;
    void *info;
    void *store;
} CertContext;

const void *ZeroRootCertificate(const void *previous, const unsigned char **data, int *length)
{
    typedef void *(*OpenStore)(u64 provider, const wchar *name);
    typedef const CertContext *(*Enumerate)(void *store, const CertContext *previous);
    static Enumerate enumerate;
    static void *store;
    if (!store) {
        Handle module = LoadLibraryA("crypt32.dll");
        if (!module)
            return 0;
        OpenStore open_store = (OpenStore)GetProcAddress(module, "CertOpenSystemStoreW");
        enumerate = (Enumerate)GetProcAddress(module, "CertEnumCertificatesInStore");
        static const wchar root[] = { 'R', 'O', 'O', 'T', 0 };
        if (!open_store || !enumerate || !(store = open_store(0, root)))
            return 0;
    }
    const CertContext *next = enumerate(store, (const CertContext *)previous);
    if (!next)
        return 0;
    *data = next->encoded;
    *length = (int)next->length;
    return next;
}

// ---- sockets, for lib/Sockets.cs -------------------------------------------
//
// lib/Sockets.cs calls the C library's socket functions with Linux's numbers
// and layouts; these answer through Winsock. The names Winsock also has are
// linked with /wrap:, like getenv, and find Winsock's own at run time
// (GetProcAddress): naming them here would make every program link them,
// and lld can't resolve a wrapped name's original that only this file calls.
// poll and ZeroFcntl Winsock doesn't have. Failures set errno to Linux's
// number for what went wrong. SOCKETs go to lib/ as ints: Windows hands out
// handles that fit in 32 bits.

// Winsock's function `name`, looked up once into *slot.
static void *winsock_function(void **slot, const char *name)
{
    static Handle module;
    if (!*slot) {
        if (!module)
            module = LoadLibraryA("ws2_32.dll");
        *slot = GetProcAddress(module, name);
    }
    return *slot;
}

#define WINSOCK(result, name, parameters) \
    static void *name##_slot; \
    result (*name) parameters = (result (*) parameters)winsock_function(&name##_slot, #name)

static void start_winsock(void)
{
    static int started;
    if (!started) {
        u64 data[64]; // WSADATA: 408 bytes on x64
        WINSOCK(int, WSAStartup, (unsigned short, void *));
        WSAStartup(0x0202, data);
        started = 1;
    }
}

// errno, with Linux's number, for the thread's last Winsock error.
static int set_errno_from_winsock(void)
{
    WINSOCK(int, WSAGetLastError, (void));
    int e;
    switch (WSAGetLastError()) {
    case 10004: e = 4; break;   case 10009: e = 9; break;   case 10013: e = 13; break;
    case 10022: e = 22; break;  case 10024: e = 24; break;  case 10035: e = 11; break;
    case 10036: e = 115; break; case 10037: e = 114; break; case 10038: e = 88; break;
    case 10039: e = 89; break;  case 10040: e = 90; break;  case 10043: e = 93; break;
    case 10045: e = 95; break;  case 10047: e = 97; break;  case 10048: e = 98; break;
    case 10049: e = 99; break;  case 10050: e = 100; break; case 10051: e = 101; break;
    case 10052: e = 102; break; case 10053: e = 103; break; case 10054: e = 104; break;
    case 10055: e = 105; break; case 10056: e = 106; break; case 10057: e = 107; break;
    case 10058: e = 108; break; case 10060: e = 110; break; case 10061: e = 111; break;
    case 10064: e = 112; break; case 10065: e = 113; break;
    default: e = 5; break; // EIO
    }
    *_errno() = e;
    return -1;
}

// Linux's address family numbers to Winsock's and back: only IPv6 differs.
static int to_windows_family(int family) { return family == 10 ? 23 : family; }
static int to_linux_family(int family) { return family == 23 ? 10 : family; }

// A sockaddr (sockaddr_in or sockaddr_in6, which Winsock lays out as Linux
// does) with its 16-bit family changed.
static const void *windows_address(const void *address, int length, unsigned char *copy)
{
    if (!address || length < 2 || length > 28)
        return address;
    for (int i = 0; i < length; i++)
        copy[i] = ((const unsigned char *)address)[i];
    *(unsigned short *)copy = (unsigned short)to_windows_family(*(unsigned short *)copy);
    return copy;
}

static void linux_address(void *address, int *length)
{
    if (address && length && *length >= 2)
        *(unsigned short *)address = (unsigned short)to_linux_family(*(unsigned short *)address);
}

int __wrap_socket(int family, int type, int protocol)
{
    start_winsock();
    WINSOCK(Socket, socket, (int, int, int));
    Socket s = socket(to_windows_family(family), type, protocol);
    return s == ~(Socket)0 ? set_errno_from_winsock() : (int)s;
}

int __wrap_bind(int s, const void *address, unsigned length)
{
    unsigned char copy[28];
    WINSOCK(int, bind, (Socket, const void *, int));
    return bind((Socket)(unsigned)s, windows_address(address, (int)length, copy), (int)length) == 0 ? 0 : set_errno_from_winsock();
}

int __wrap_listen(int s, int backlog)
{
    WINSOCK(int, listen, (Socket, int));
    return listen((Socket)(unsigned)s, backlog) == 0 ? 0 : set_errno_from_winsock();
}

int __wrap_accept(int s, void *address, int *length)
{
    WINSOCK(Socket, accept, (Socket, void *, int *));
    Socket accepted = accept((Socket)(unsigned)s, address, length);
    if (accepted == ~(Socket)0)
        return set_errno_from_winsock();
    linux_address(address, length);
    return (int)accepted;
}

int __wrap_connect(int s, const void *address, unsigned length)
{
    unsigned char copy[28];
    WINSOCK(int, connect, (Socket, const void *, int));
    return connect((Socket)(unsigned)s, windows_address(address, (int)length, copy), (int)length) == 0 ? 0 : set_errno_from_winsock();
}

// MSG_NOSIGNAL (0x4000) means nothing here: Windows has no SIGPIPE.
long long __wrap_sendto(int s, const void *buffer, unsigned long long length, int flags, const void *to, unsigned tolength)
{
    unsigned char copy[28];
    WINSOCK(int, sendto, (Socket, const void *, int, int, const void *, int));
    int n = sendto((Socket)(unsigned)s, buffer, (int)(length > 0x7FFFFFFF ? 0x7FFFFFFF : length), flags & ~0x4000,
                          windows_address(to, (int)tolength, copy), (int)tolength);
    return n < 0 ? set_errno_from_winsock() : n;
}

long long __wrap_recvfrom(int s, void *buffer, unsigned long long length, int flags, void *from, int *fromlength)
{
    WINSOCK(int, recvfrom, (Socket, void *, int, int, void *, int *));
    WINSOCK(int, WSAGetLastError, (void));
    int n = recvfrom((Socket)(unsigned)s, buffer, (int)(length > 0x7FFFFFFF ? 0x7FFFFFFF : length), flags, from, fromlength);
    if (n < 0) {
        // A datagram bigger than the buffer: Linux gives what fits.
        if (WSAGetLastError() == 10040)
            return (long long)length;
        return set_errno_from_winsock();
    }
    linux_address(from, fromlength);
    return n;
}

int __wrap_shutdown(int s, int how)
{
    WINSOCK(int, shutdown, (Socket, int));
    return shutdown((Socket)(unsigned)s, how) == 0 ? 0 : set_errno_from_winsock();
}

static int handle_close(int fd);

int __wrap_close(int s)
{
    if (handle_kind(s))
        return handle_close(s);
    WINSOCK(int, closesocket, (Socket));
    return closesocket((Socket)(unsigned)s) == 0 ? 0 : set_errno_from_winsock();
}

// Linux's option numbers to Winsock's. SO_REUSEADDR is left out: on Windows
// it lets two sockets listen on one port, not what lib/ asks it for.
static int windows_option(int *level, int *name)
{
    if (*level == 1) { // SOL_SOCKET
        *level = 0xFFFF;
        switch (*name) {
        case 2: return 0;                   // SO_REUSEADDR: ignored
        case 4: *name = 0x1007; break;      // SO_ERROR
        case 6: *name = 0x20; break;        // SO_BROADCAST
        }
    } else if (*level == 41 && *name == 26) { // IPPROTO_IPV6, IPV6_V6ONLY
        *name = 27;
    }
    return 1;
}

int __wrap_setsockopt(int s, int level, int name, const void *value, unsigned length)
{
    if (level == 1 && name == 13 && length >= 8) {
        // SO_LINGER: Linux's struct linger is two ints, Winsock's two u_shorts.
        unsigned short linger[2] = { (unsigned short)((const int *)value)[0], (unsigned short)((const int *)value)[1] };
        WINSOCK(int, setsockopt, (Socket, int, int, const void *, int));
        return setsockopt((Socket)(unsigned)s, 0xFFFF, 0x80, linger, 4) == 0 ? 0 : set_errno_from_winsock();
    }
    if (!windows_option(&level, &name))
        return 0;
    WINSOCK(int, setsockopt, (Socket, int, int, const void *, int));
    return setsockopt((Socket)(unsigned)s, level, name, value, (int)length) == 0 ? 0 : set_errno_from_winsock();
}

// Whether the socket's connect failed. An error from WSAPoll alone doesn't say
// so: a connection made and then reset has one too, but also a connect time.
static int connect_failed(int s)
{
    struct { Socket fd; short events, revents; } entry = { (Socket)(unsigned)s, 0x10, 0 }; // POLLWRNORM
    WINSOCK(int, WSAPoll, (void *, u32, int));
    if (WSAPoll(&entry, 1, 0) <= 0 || !(entry.revents & 1)) // POLLERR
        return 0;
    WINSOCK(int, getsockopt, (Socket, int, int, void *, int *));
    u32 seconds = 0;
    int size = 4;
    return getsockopt((Socket)(unsigned)s, 0xFFFF, 0x700C, &seconds, &size) == 0 && seconds == 0xFFFFFFFF; // SO_CONNECT_TIME
}

int __wrap_getsockopt(int s, int level, int name, void *value, int *length)
{
    if (level == 1 && name == 13 && *length >= 8) {
        // SO_LINGER, as in __wrap_setsockopt.
        unsigned short linger[2] = { 0, 0 };
        int size = 4;
        WINSOCK(int, getsockopt, (Socket, int, int, void *, int *));
        if (getsockopt((Socket)(unsigned)s, 0xFFFF, 0x80, linger, &size) != 0)
            return set_errno_from_winsock();
        ((int *)value)[0] = linger[0];
        ((int *)value)[1] = linger[1];
        *length = 8;
        return 0;
    }
    if (!windows_option(&level, &name)) {
        *(int *)value = 0;
        return 0;
    }
    WINSOCK(int, getsockopt, (Socket, int, int, void *, int *));
    if (getsockopt((Socket)(unsigned)s, level, name, value, length) != 0)
        return set_errno_from_winsock();
    // How a connect turned out (lib/Sockets.cs). WSAPoll can report that it
    // failed a moment before SO_ERROR says why: 0 then would read as success.
    // Wait for the reason. A socket that did connect never waits here.
    if (level == 0xFFFF && name == 0x1007 && *(int *)value == 0 && connect_failed(s)) {
        u64 until = GetTickCount64() + 100;
        do {
            Sleep(1);
            if (getsockopt((Socket)(unsigned)s, level, name, value, length) != 0)
                return set_errno_from_winsock();
        } while (*(int *)value == 0 && GetTickCount64() < until);
        if (*(int *)value == 0)
            *(int *)value = -1; // failed, no reason given: EIO below
    }
    // SO_ERROR holds a Winsock error: Linux's number for it.
    if (level == 0xFFFF && name == 0x1007 && *(int *)value != 0) {
        int e = *(int *)value;
        *(int *)value = e == 10061 ? 111 : e == 10060 ? 110 : e == 10065 ? 113 : e == 10051 ? 101
                      : e == 10054 ? 104 : e == 10048 ? 98 : e == 10049 ? 99 : 5;
    }
    return 0;
}

int __wrap_getsockname(int s, void *address, int *length)
{
    WINSOCK(int, getsockname, (Socket, void *, int *));
    if (getsockname((Socket)(unsigned)s, address, length) != 0)
        return set_errno_from_winsock();
    linux_address(address, length);
    return 0;
}

int __wrap_getpeername(int s, void *address, int *length)
{
    WINSOCK(int, getpeername, (Socket, void *, int *));
    if (getpeername((Socket)(unsigned)s, address, length) != 0)
        return set_errno_from_winsock();
    linux_address(address, length);
    return 0;
}

// poll over WSAPoll, whose entries are 16 bytes (a 64-bit SOCKET) and whose
// event bits differ: POLLIN is POLLRDNORM, POLLOUT is POLLWRNORM.
typedef struct { int fd; short events, revents; } LinuxPoll;
static int poll_handles(LinuxPoll *in, unsigned long long count, int timeout);
static int poll_sockets(LinuxPoll *in, unsigned long long count, int timeout);

int poll(void *fds, unsigned long long count, int timeout)
{
    LinuxPoll *in = fds;
    // Standard input (Console.KeyAvailable) is the console's, not a socket.
    if (count == 1 && in[0].fd == 0)
        return keys_poll(fds, (unsigned long)count, timeout);
    // Pipes to child processes and the processes themselves (see below)
    // aren't sockets either.
    for (unsigned long long i = 0; i < count; i++)
        if (handle_kind(in[i].fd))
            return poll_handles(in, count, timeout);
    return poll_sockets(in, count, timeout);
}

static int poll_sockets(LinuxPoll *in, unsigned long long count, int timeout)
{
    typedef struct { Socket fd; short events, revents; } WinPoll;
    start_winsock();
    WinPoll *out = HeapAlloc(GetProcessHeap(), 0, count * sizeof(WinPoll));
    if (!out) {
        *_errno() = 12; // ENOMEM
        return -1;
    }
    for (unsigned long long i = 0; i < count; i++) {
        out[i].fd = (Socket)(unsigned)in[i].fd;
        out[i].events = (short)(((in[i].events & 1) ? 0x100 : 0) | ((in[i].events & 4) ? 0x10 : 0));
        out[i].revents = 0;
    }
    WINSOCK(int, WSAPoll, (void *, u32, int));
    int ready = WSAPoll(out, (u32)count, timeout);
    if (ready < 0) {
        HeapFree(GetProcessHeap(), 0, out);
        return set_errno_from_winsock();
    }
    for (unsigned long long i = 0; i < count; i++) {
        short r = out[i].revents;
        in[i].revents = (short)(((r & 0x300) ? 1 : 0) | ((r & 0x10) ? 4 : 0) | ((r & 1) ? 8 : 0)
                              | ((r & 2) ? 0x10 : 0) | ((r & 4) ? 0x20 : 0));
    }
    HeapFree(GetProcessHeap(), 0, out);
    return ready;
}

// pipe, for lib/FileAsync.cs: its I/O thread and Fiber.Run wake each other
// through two of them, and Fiber.Run waits on one in poll with the sockets.
// WSAPoll takes only sockets, so a pipe here is a connected pair of loopback
// sockets (blocking ones: the I/O thread waits in read, and Fiber.Run reads
// only once poll says there's something). read and write above send and
// receive on them.
//
// The wake sockets are listed in chunks of 64, added as needed and never
// freed: every thread's read and write looks here, while any thread may make
// a pipe (lib/ThreadTasks.cs takes one per worker, lib/ThreadCompletion.cs
// one per thread that makes sources). Adding is under a spin lock; the count
// is published after the entries, so a reader sees only filled ones.
#define WAKE_CHUNK 64
#define WAKE_CHUNKS 256
static int *wake_chunks[WAKE_CHUNKS];
static int wake_count;
static int wake_lock;

static int is_wake_socket(int fd)
{
    if (fd <= 2)
        return 0;
    int count = __atomic_load_n(&wake_count, __ATOMIC_ACQUIRE);
    for (int i = 0; i < count; i++)
        if (wake_chunks[i / WAKE_CHUNK][i % WAKE_CHUNK] == fd)
            return 1;
    return 0;
}

// Lists a pipe's two sockets; 0 when out of room or memory.
static int add_wake_sockets(int reader, int writer)
{
    while (__atomic_exchange_n(&wake_lock, 1, __ATOMIC_ACQUIRE))
        Sleep(0);
    int count = wake_count, added = 0;
    if (count + 2 <= WAKE_CHUNK * WAKE_CHUNKS) {
        added = 1;
        // count is even and WAKE_CHUNK too: both land in the same chunk.
        int *chunk = wake_chunks[count / WAKE_CHUNK];
        if (!chunk) {
            chunk = HeapAlloc(GetProcessHeap(), 0, WAKE_CHUNK * sizeof(int));
            wake_chunks[count / WAKE_CHUNK] = chunk;
            added = chunk != 0;
        }
        if (added) {
            chunk[count % WAKE_CHUNK] = reader;
            chunk[count % WAKE_CHUNK + 1] = writer;
            __atomic_store_n(&wake_count, count + 2, __ATOMIC_RELEASE);
        }
    }
    __atomic_store_n(&wake_lock, 0, __ATOMIC_RELEASE);
    return added;
}

static i64 wake_send(int fd, const void *buffer, u64 count)
{
    WINSOCK(int, send, (Socket, const void *, int, int));
    int sent = send((Socket)(unsigned)fd, buffer, (int)count, 0);
    return sent < 0 ? set_errno_from_winsock() : sent;
}

static i64 wake_recv(int fd, void *buffer, u64 count)
{
    WINSOCK(int, recv, (Socket, void *, int, int));
    int got = recv((Socket)(unsigned)fd, buffer, (int)count, 0);
    return got < 0 ? set_errno_from_winsock() : got;
}

int pipe(int fds[2])
{
    start_winsock();
    WINSOCK(Socket, socket, (int, int, int));
    WINSOCK(int, bind, (Socket, const void *, int));
    WINSOCK(int, listen, (Socket, int));
    WINSOCK(int, getsockname, (Socket, void *, int *));
    WINSOCK(int, connect, (Socket, const void *, int));
    WINSOCK(Socket, accept, (Socket, void *, int *));
    WINSOCK(int, closesocket, (Socket));
    // sockaddr_in for 127.0.0.1, port 0 (the system chooses).
    unsigned char address[16] = { 2, 0, 0, 0, 127, 0, 0, 1 };
    int length = sizeof address;
    Socket none = ~(Socket)0;
    Socket listener = socket(2, 1, 6), writer = none, reader = none;
    if (listener == none)
        return set_errno_from_winsock();
    if (bind(listener, address, length) != 0 || listen(listener, 1) != 0
        || getsockname(listener, address, &length) != 0)
        goto failed;
    writer = socket(2, 1, 6);
    if (writer == none || connect(writer, address, length) != 0)
        goto failed;
    reader = accept(listener, 0, 0);
    if (reader == none)
        goto failed;
    closesocket(listener);
    if (!add_wake_sockets((int)reader, (int)writer)) {
        closesocket(reader);
        closesocket(writer);
        *_errno() = 24; // EMFILE
        return -1;
    }
    fds[0] = (int)reader;
    fds[1] = (int)writer;
    return 0;
failed:
    set_errno_from_winsock();
    closesocket(listener);
    if (writer != none)
        closesocket(writer);
    return -1;
}

// fcntl's F_GETFL (3) and F_SETFL (4) with O_NONBLOCK (0x800), which is all
// lib/Sockets.cs asks of it, over ioctlsocket's FIONBIO.
IMPORT int SetNamedPipeHandleState(Handle pipe, u32 *mode, u32 *maxCollection, u32 *timeout);

int ZeroFcntl(int s, int command, int argument)
{
    if (command == 3)
        return 0;
    if (command == 4 && handle_kind(s)) {
        // lib/ProcessNative.cs: the program's own end of a pipe to a child.
        // A writing end that mustn't block becomes PIPE_NOWAIT; reads wait
        // for poll instead, and the null device never blocks.
        if (handle_kind(s) == HANDLE_WRITE && (argument & 0x800)) {
            u32 mode = 1; // PIPE_NOWAIT (PIPE_READMODE_BYTE)
            if (!SetNamedPipeHandleState(handle_of(s), &mode, 0, 0)) {
                *_errno() = 22;
                return -1;
            }
        }
        return 0;
    }
    if (command == 4) {
        u32 on = (argument & 0x800) ? 1 : 0;
        WINSOCK(int, ioctlsocket, (Socket, long, u32 *));
        return ioctlsocket((Socket)(unsigned)s, (long)0x8004667E, &on) == 0 ? 0 : set_errno_from_winsock();
    }
    *_errno() = 22;
    return -1;
}

// getaddrinfo, answering in Linux's struct addrinfo: ai_addr at 24 and
// ai_canonname at 32, where Winsock has them the other way round (and a
// 64-bit ai_addrlen). Each entry is copied, with its address after it.
typedef struct LinuxAddrinfo {
    int flags, family, socktype, protocol;
    unsigned addrlen;
    void *addr;
    char *canonname;
    struct LinuxAddrinfo *next;
    unsigned char address[28];
} LinuxAddrinfo;

int __wrap_getaddrinfo(const char *node, const char *service, const int *hints, LinuxAddrinfo **result)
{
    start_winsock();
    int windows_hints[12] = { 0 }; // ADDRINFOA: 48 bytes
    if (hints) {
        windows_hints[0] = hints[0];
        windows_hints[1] = to_windows_family(hints[1]);
        windows_hints[2] = hints[2];
        windows_hints[3] = hints[3];
    }
    unsigned char *list = 0;
    WINSOCK(int, getaddrinfo, (const char *, const char *, const void *, void **));
    WINSOCK(void, freeaddrinfo, (void *));
    int e = getaddrinfo(node, service, hints ? windows_hints : 0, (void **)&list);
    if (e != 0) {
        // Linux's EAI_ numbers.
        return e == 11001 ? -2 : e == 11002 ? -3 : e == 11003 ? -4 : e == 11004 ? -5 : -11;
    }
    LinuxAddrinfo *first = 0, **link = &first;
    for (unsigned char *entry = list; entry; entry = *(unsigned char **)(entry + 40)) {
        LinuxAddrinfo *copy = HeapAlloc(GetProcessHeap(), 8, sizeof(LinuxAddrinfo)); // zeroed
        if (!copy)
            break;
        copy->flags = ((int *)entry)[0];
        copy->family = to_linux_family(((int *)entry)[1]);
        copy->socktype = ((int *)entry)[2];
        copy->protocol = ((int *)entry)[3];
        unsigned long long length = *(unsigned long long *)(entry + 16);
        const unsigned char *address = *(unsigned char **)(entry + 32);
        if (address && length <= sizeof copy->address) {
            for (unsigned i = 0; i < length; i++)
                copy->address[i] = address[i];
            *(unsigned short *)copy->address = (unsigned short)to_linux_family(*(unsigned short *)copy->address);
            copy->addr = copy->address;
            copy->addrlen = (unsigned)length;
        }
        *link = copy;
        link = &copy->next;
    }
    freeaddrinfo(list);
    *result = first;
    return 0;
}

void __wrap_freeaddrinfo(LinuxAddrinfo *list)
{
    while (list) {
        LinuxAddrinfo *next = list->next;
        HeapFree(GetProcessHeap(), 0, list);
        list = next;
    }
}

int __wrap_gethostname(char *name, unsigned long long length)
{
    start_winsock();
    WINSOCK(int, gethostname, (char *, int));
    return gethostname(name, (int)length) == 0 ? 0 : set_errno_from_winsock();
}

// ---- child processes --------------------------------------------------------
//
// For lib/ProcessNative.cs: starting a program (ZeroSpawn, over
// CreateProcessW), the pipes to it (pipe2), the null device (open of
// "/dev/null"), and waiting for it and ending it (ZeroExitCode,
// ZeroTerminate). The pipes are real anonymous pipes, which a child can have
// as its standard streams, unlike pipe()'s loopback sockets above.
//
// lib/ sees each pipe end, null device and process as an fd: a number from
// HANDLE_FD_BASE up, an index into this table, far above any socket or C
// runtime fd. read, write, close and poll above look here first. poll can't
// wait for a pipe and a socket together (WSAPoll takes only sockets), so with
// any of these among its fds it looks at each in turn, napping a millisecond
// or more in between: PeekNamedPipe says whether a pipe has bytes, and a
// process is ready once its handle is signaled.

IMPORT int CreatePipe(Handle *read, Handle *write, void *security, u32 size);
IMPORT int PeekNamedPipe(Handle pipe, void *buffer, u32 size, u32 *read, u32 *available, u32 *left);
IMPORT Handle GetCurrentProcess(void);
IMPORT int DuplicateHandle(Handle fromProcess, Handle from, Handle toProcess, Handle *to, u32 access, int inherit, u32 options);
IMPORT int CreateProcessW(const wchar *application, wchar *commandLine, void *processSecurity, void *threadSecurity,
                          int inheritHandles, u32 flags, void *environment, const wchar *directory,
                          void *startupInfo, void *processInformation);
IMPORT int GetExitCodeProcess(Handle process, u32 *code);
IMPORT int TerminateProcess(Handle process, u32 code);
IMPORT int InitializeProcThreadAttributeList(void *list, u32 count, u32 flags, u64 *size);
IMPORT int UpdateProcThreadAttribute(void *list, u32 flags, u64 attribute, void *value, u64 size, void *previous, u64 *returned);
IMPORT void DeleteProcThreadAttributeList(void *list);
IMPORT wchar *GetEnvironmentStringsW(void);
IMPORT int FreeEnvironmentStringsW(wchar *strings);
IMPORT i64 _get_osfhandle(int fd);

#define HANDLE_FD_BASE 0x40000000
#define HANDLE_FDS 1024
// users: polls looking at the entry now; closing: closed while they were,
// so the handle is closed (and the entry free to reuse) when the last ends.
static struct { Handle handle; int kind; int full; int users; int closing; } handle_fds[HANDLE_FDS];
static int handle_lock;

static void lock_handles(void)
{
    while (__atomic_exchange_n(&handle_lock, 1, __ATOMIC_ACQUIRE))
        Sleep(0);
}

static void unlock_handles(void) { __atomic_store_n(&handle_lock, 0, __ATOMIC_RELEASE); }

static int handle_kind(int fd)
{
    if (fd < HANDLE_FD_BASE || fd >= HANDLE_FD_BASE + HANDLE_FDS)
        return HANDLE_FREE;
    return __atomic_load_n(&handle_fds[fd - HANDLE_FD_BASE].kind, __ATOMIC_ACQUIRE);
}

static Handle handle_of(int fd) { return handle_fds[fd - HANDLE_FD_BASE].handle; }

// The handle's new fd, or -1 (EMFILE) if the table is full.
static int add_handle_fd(Handle handle, int kind)
{
    lock_handles();
    int fd = -1;
    for (int i = 0; i < HANDLE_FDS; i++)
        if (handle_fds[i].kind == HANDLE_FREE && !handle_fds[i].closing) {
            handle_fds[i].handle = handle;
            handle_fds[i].full = 0;
            __atomic_store_n(&handle_fds[i].kind, kind, __ATOMIC_RELEASE);
            fd = HANDLE_FD_BASE + i;
            break;
        }
    unlock_handles();
    if (fd < 0)
        *_errno() = 24; // EMFILE
    return fd;
}

// Closing an fd a poll in another thread is looking at: the poll sees it
// closed (POLLNVAL), and the handle stays open until that poll ends, so it
// never waits on a handle that was closed, or given to something else. A
// second close of the same fd is EBADF, not a close of whatever has the
// handle now.
static int handle_close(int fd)
{
    int i = fd - HANDLE_FD_BASE;
    lock_handles();
    if (handle_fds[i].kind == HANDLE_FREE) {
        unlock_handles();
        *_errno() = 9; // EBADF
        return -1;
    }
    Handle handle = handle_fds[i].handle;
    __atomic_store_n(&handle_fds[i].kind, HANDLE_FREE, __ATOMIC_RELEASE);
    int in_use = handle_fds[i].users != 0;
    handle_fds[i].closing = in_use;
    unlock_handles();
    if (!in_use)
        CloseHandle(handle);
    return 0;
}

static i64 handle_read(int fd, void *buffer, u64 count)
{
    u32 got = 0;
    u32 chunk = count > 0x40000000 ? 0x40000000 : (u32)count;
    if (!ReadFile(handle_of(fd), buffer, chunk, &got, 0)) {
        if (GetLastError() == ERROR_BROKEN_PIPE)
            return 0; // the writer has gone: the end
        *_errno() = 5; // EIO
        return -1;
    }
    return got;
}

// A writing end made PIPE_NOWAIT (ZeroFcntl's O_NONBLOCK) writes what fits
// and returns at once: nothing fitting is EAGAIN, as on Unix, and the end is
// marked full for poll (handle_revents).
static i64 handle_write(int fd, const void *buffer, u64 count)
{
    u32 written = 0;
    u32 chunk = count > 0x40000000 ? 0x40000000 : (u32)count;
    if (!WriteFile(handle_of(fd), buffer, chunk, &written, 0)) {
        u32 error = GetLastError();
        *_errno() = error == ERROR_BROKEN_PIPE || error == 232 ? 32 : 5; // ERROR_NO_DATA: EPIPE; else EIO
        return -1;
    }
    if (written == 0 && chunk > 0) {
        handle_fds[fd - HANDLE_FD_BASE].full = 1;
        *_errno() = 11; // EAGAIN
        return -1;
    }
    return written;
}

// What poll says about one of the table's fds, in Linux's bits.
static short handle_revents(int fd, short events)
{
    Handle handle = handle_of(fd);
    switch (handle_kind(fd)) {
    case HANDLE_READ: {
        if (!(events & 1))
            return 0;
        u32 available = 0;
        if (!PeekNamedPipe(handle, 0, 0, 0, &available, 0))
            return 1 | 0x10; // POLLIN | POLLHUP: the writer has gone, read says 0
        return available ? 1 : 0;
    }
    case HANDLE_WRITE:
        // Windows can't say how much room a pipe has. After a write found it
        // full, the first look says "not yet", so poll_handles naps before
        // the writer tries again, rather than spinning.
        if (handle_fds[fd - HANDLE_FD_BASE].full) {
            handle_fds[fd - HANDLE_FD_BASE].full = 0;
            return 0;
        }
        return events & 4;
    case HANDLE_FILE:
        return events & (1 | 4);
    case HANDLE_PROCESS:
        return (events & 1) && WaitForSingleObject(handle, 0) == 0 ? 1 : 0;
    }
    return 0;
}

// Which entries are the table's and which are sockets is decided once, at
// the start: an fd closed meanwhile is POLLNVAL from then on, as on Linux,
// never taken for a socket. The table's entries are held (users) until the
// poll ends, so their handles stay open.
static int poll_handles(LinuxPoll *in, unsigned long long count, int timeout)
{
    u64 start = GetTickCount64();
    u32 nap = 1;
    // The sockets' entries for poll_sockets, then a byte per entry: the table's?
    LinuxPoll *sockets = HeapAlloc(GetProcessHeap(), 0, count * (sizeof(LinuxPoll) + 1));
    if (!sockets) {
        *_errno() = 12; // ENOMEM
        return -1;
    }
    unsigned char *table = (unsigned char *)(sockets + count);
    unsigned long long socket_count = 0;
    lock_handles();
    for (unsigned long long i = 0; i < count; i++) {
        table[i] = handle_kind(in[i].fd) != HANDLE_FREE;
        if (table[i])
            handle_fds[in[i].fd - HANDLE_FD_BASE].users++;
        else
            socket_count++;
    }
    unlock_handles();
    int ready;
    for (;;) {
        ready = 0;
        unsigned long long k = 0;
        for (unsigned long long i = 0; i < count; i++) {
            if (!table[i]) {
                sockets[k++] = in[i];
                continue;
            }
            in[i].revents = handle_kind(in[i].fd) == HANDLE_FREE
                ? 0x20 // POLLNVAL: closed meanwhile
                : handle_revents(in[i].fd, in[i].events);
            if (in[i].revents)
                ready++;
        }
        if (socket_count) {
            int found = poll_sockets(sockets, socket_count, 0);
            k = 0;
            for (unsigned long long i = 0; i < count; i++)
                if (!table[i])
                    in[i].revents = found < 0 ? 1 : sockets[k++].revents;
            ready += found < 0 ? (int)socket_count : found;
        }
        u64 waited = GetTickCount64() - start;
        if (ready || timeout == 0 || (timeout > 0 && waited >= (u64)timeout))
            break;
        u32 left = timeout < 0 ? 0xFFFFFFFF : (u32)((u64)timeout - waited);
        if (count == 1 && table[0] && handle_kind(in[0].fd) == HANDLE_PROCESS) {
            // Nothing else to watch: wait for it. The handle is held open
            // (users) even if another thread closes the fd meanwhile; the
            // wait goes in slices of 100 ms, after each of which the loop
            // looks again and reports such a close (POLLNVAL).
            WaitForSingleObject(handle_of(in[0].fd), left < 100 ? left : 100);
            continue;
        }
        Sleep(nap < left ? nap : left);
        if (nap < 10)
            nap++;
    }
    lock_handles();
    for (unsigned long long i = 0; i < count; i++) {
        if (!table[i])
            continue;
        int e = in[i].fd - HANDLE_FD_BASE;
        if (--handle_fds[e].users == 0 && handle_fds[e].closing) {
            CloseHandle(handle_fds[e].handle);
            handle_fds[e].closing = 0;
        }
    }
    unlock_handles();
    HeapFree(GetProcessHeap(), 0, sockets);
    return ready;
}

// pipe2: a real anonymous pipe, both ends kept to this program (not
// inheritable); ZeroSpawn hands a child its end. The flags (O_CLOEXEC,
// O_NONBLOCK) change nothing here: poll says when a read won't block.
int pipe2(int fds[2], int flags)
{
    (void)flags;
    Handle reader, writer;
    if (!CreatePipe(&reader, &writer, 0, 65536)) {
        *_errno() = 24; // EMFILE
        return -1;
    }
    int r = add_handle_fd(reader, HANDLE_READ);
    int w = r < 0 ? -1 : add_handle_fd(writer, HANDLE_WRITE);
    if (w < 0) {
        if (r >= 0)
            handle_close(r);
        else
            CloseHandle(reader);
        CloseHandle(writer);
        return -1;
    }
    fds[0] = r;
    fds[1] = w;
    return 0;
}

// open, for File.OpenNullHandle and silent children: only "/dev/null",
// which is Windows' NUL.
int open(const char *path, int flags)
{
    (void)flags;
    const char *null = "/dev/null";
    for (int i = 0; ; i++) {
        if (path[i] != null[i]) {
            *_errno() = 2; // ENOENT
            return -1;
        }
        if (!path[i])
            break;
    }
    static const wchar nul[] = { 'N', 'U', 'L', 0 };
    Handle file = CreateFileW(nul, 0xC0000000, 3, 0, 3, 0, 0); // read and write, shared, OPEN_EXISTING
    if (file == INVALID_HANDLE_VALUE) {
        *_errno() = 2;
        return -1;
    }
    int fd = add_handle_fd(file, HANDLE_FILE);
    if (fd < 0)
        CloseHandle(file);
    return fd;
}

// The Windows handle a child gets for one of lib's fds: the table's, the
// program's own standard streams, or a C runtime fd's.
static Handle handle_for_child(int fd)
{
    if (handle_kind(fd))
        return handle_of(fd);
    if (fd <= 2)
        return handle_for(fd);
    i64 handle = _get_osfhandle(fd);
    return handle == -1 ? 0 : (Handle)handle;
}

// UTF-8 (length bytes, or up to its '\0' with -1) as UTF-16 from the heap,
// '\0'-terminated; 0 if it isn't UTF-8 or there's no memory.
static wchar *to_utf16(const char *text, int length)
{
    int n = MultiByteToWideChar(CP_UTF8, 0, text, length, 0, 0);
    if (n <= 0)
        return 0;
    wchar *wide = HeapAlloc(GetProcessHeap(), 0, ((u64)n + 1) * sizeof(wchar));
    if (!wide)
        return 0;
    MultiByteToWideChar(CP_UTF8, 0, text, length, wide, n);
    wide[n] = 0;
    return wide;
}

typedef struct {
    u32 cb;
    wchar *reserved, *desktop, *title;
    u32 x, y, xSize, ySize, xCountChars, yCountChars, fillAttribute, flags;
    unsigned short showWindow, reserved2Size;
    void *reserved2;
    Handle input, output, error;
    void *attributes;           // STARTUPINFOEXW's lpAttributeList
} StartupInfo;

typedef struct { Handle process, thread; u32 processId, threadId; } ProcessInformation;

// ZeroSpawn(commandLine, environment, directory, stdio, flags, exitFd): starts
// the command line (the program first, quoted as lib/Process.cs does) with
// the environment ("NAME=value\0...\0\0", or 0 for this program's), in the
// directory (or 0), its standard streams lib's fds stdio[0..2] (-1: this
// program's). flags: 1 detached, without a console (DETACHED_PROCESS),
// 2 no console window (CREATE_NO_WINDOW).
// Returns the process id, and in *exitFd the process as one of the table's
// fds; -1, errno and in *windowsError CreateProcessW's error (GetLastError,
// which .NET's Win32Exception carries) if it couldn't start.
int ZeroSpawn(const char *commandLine, const char *environment, const char *directory,
              const int *stdio, int flags, int *exitFd, int *windowsError)
{
    int result = -1;
    wchar *line = to_utf16(commandLine, -1);
    wchar *folder = directory ? to_utf16(directory, -1) : 0;
    wchar *block = 0;
    if (environment) {
        int length = 0;
        while (environment[length] || environment[length + 1])
            length++;
        block = to_utf16(environment, length + 2);
    }
    Handle streams[3] = { 0, 0, 0 };
    Handle self = GetCurrentProcess();
    for (int i = 0; i < 3; i++) {
        Handle h = stdio[i] < 0 ? handle_for(i) : handle_for_child(stdio[i]);
        if (h && h != INVALID_HANDLE_VALUE)
            DuplicateHandle(self, h, self, &streams[i], 0, 1, 2); // inheritable, DUPLICATE_SAME_ACCESS
    }
    StartupInfo info = { 0 };
    info.cb = sizeof info;
    info.flags = 0x100; // STARTF_USESTDHANDLES
    info.input = streams[0];
    info.output = streams[1];
    info.error = streams[2];
    // Only these three are inherited (PROC_THREAD_ATTRIBUTE_HANDLE_LIST), not
    // whatever else in the program happens to be inheritable.
    Handle inherited[3];
    u32 count = 0;
    for (int i = 0; i < 3; i++)
        if (streams[i] && (i == 0 || streams[i] != streams[i - 1]) && (i < 2 || streams[2] != streams[0]))
            inherited[count++] = streams[i];
    u64 size = 0;
    void *attributes = 0;
    InitializeProcThreadAttributeList(0, 1, 0, &size);
    if (count && size && (attributes = HeapAlloc(GetProcessHeap(), 0, size))) {
        if (InitializeProcThreadAttributeList(attributes, 1, 0, &size)
            && UpdateProcThreadAttribute(attributes, 0, 0x20002, inherited, count * sizeof(Handle), 0, 0)) {
            info.attributes = attributes;
        } else {
            HeapFree(GetProcessHeap(), 0, attributes);
            attributes = 0;
        }
    }
    u32 creation = 0x400                                   // CREATE_UNICODE_ENVIRONMENT
                 | (info.attributes ? 0x80000 : 0)         // EXTENDED_STARTUPINFO_PRESENT
                 | ((flags & 1) ? 0x8 : 0)                 // DETACHED_PROCESS
                 | ((flags & 2) && !(flags & 1) ? 0x08000000 : 0); // CREATE_NO_WINDOW
    ProcessInformation process;
    // ERROR_INVALID_PARAMETER when a string wasn't UTF-8 (or there was no
    // memory for its UTF-16) and CreateProcessW never ran.
    int ready = line && (!directory || folder) && (!environment || block);
    int started = ready && CreateProcessW(0, line, 0, 0, count > 0, creation, block, folder, &info, &process);
    u32 error = started ? 0 : ready ? GetLastError() : 87;
    if (attributes) {
        DeleteProcThreadAttributeList(attributes);
        HeapFree(GetProcessHeap(), 0, attributes);
    }
    for (int i = 0; i < 3; i++)
        if (streams[i])
            CloseHandle(streams[i]);
    if (started) {
        CloseHandle(process.thread);
        *exitFd = add_handle_fd(process.process, HANDLE_PROCESS);
        if (*exitFd < 0) {
            // No room to keep it: a child nobody could wait for or kill
            // mustn't run on. add_handle_fd said EMFILE.
            TerminateProcess(process.process, (u32)-1);
            CloseHandle(process.process);
        } else {
            result = (int)process.processId;
        }
    } else {
        int e;
        switch (error) {
        case 2: case 3: case 267: e = 2; break;     // not found, path not found, bad directory: ENOENT
        case 5: e = 13; break;                      // EACCES
        case 8: case 14: e = 12; break;             // ENOMEM
        case 193: case 216: e = 8; break;           // not a program: ENOEXEC
        default: e = 22; break;                     // EINVAL
        }
        *windowsError = (int)error;
        *_errno() = e;
    }
    if (line)
        HeapFree(GetProcessHeap(), 0, line);
    if (folder)
        HeapFree(GetProcessHeap(), 0, folder);
    if (block)
        HeapFree(GetProcessHeap(), 0, block);
    return result;
}

// 1 and the exit code once the process (a table fd) has ended, 0 while it
// runs, -1 if exitFd isn't one.
int ZeroExitCode(int exitFd, int *code)
{
    if (handle_kind(exitFd) != HANDLE_PROCESS) {
        *_errno() = 9; // EBADF
        return -1;
    }
    Handle process = handle_of(exitFd);
    u32 state = WaitForSingleObject(process, 0);
    if (state == 258) // WAIT_TIMEOUT: still running
        return 0;
    if (state != 0) {
        *_errno() = 5; // EIO
        return -1;
    }
    u32 exit = 0;
    GetExitCodeProcess(process, &exit);
    *code = (int)exit;
    return 1;
}

// Ends the process with the exit code: 0, or -1.
int ZeroTerminate(int exitFd, int code)
{
    if (handle_kind(exitFd) != HANDLE_PROCESS || !TerminateProcess(handle_of(exitFd), (u32)code)) {
        *_errno() = 1; // EPERM
        return -1;
    }
    return 0;
}

// The environment as execve takes it, in UTF-8: made once, kept.
char **ZeroEnviron(void)
{
    static char **environ;
    if (environ)
        return environ;
    wchar *strings = GetEnvironmentStringsW();
    if (!strings)
        return 0;
    int count = 0;
    for (wchar *p = strings; *p; p++, count++)
        while (*p)
            p++;
    char **list = HeapAlloc(GetProcessHeap(), 0, ((u64)count + 1) * sizeof(char *));
    if (!list) {
        FreeEnvironmentStringsW(strings);
        return 0;
    }
    int n = 0;
    for (wchar *p = strings; *p && n < count; ) {
        int length = 0;
        while (p[length])
            length++;
        int size = WideCharToMultiByte(CP_UTF8, 0, p, length + 1, 0, 0, 0, 0);
        char *entry = size > 0 ? HeapAlloc(GetProcessHeap(), 0, (u64)size) : 0;
        if (entry) {
            WideCharToMultiByte(CP_UTF8, 0, p, length + 1, entry, size, 0, 0);
            if (entry[0] != '=') // "=C:=C:\..." are cmd.exe's, not variables
                list[n++] = entry;
        }
        p += length + 1;
    }
    list[n] = 0;
    FreeEnvironmentStringsW(strings);
    environ = list;
    return list;
}

// What lib/ProcessNative.cs calls only on Linux and macOS (it starts programs
// with ZeroSpawn here): they fail with ENOSYS.
static int no_such_call(void) { *_errno() = 40; return -1; }
int fork(void) { return no_such_call(); }
int execve(const char *path, char *const *argv, char *const *envp) { (void)path; (void)argv; (void)envp; return no_such_call(); }
int waitpid(int pid, int *status, int options) { (void)pid; (void)status; (void)options; return no_such_call(); }
int kill(int pid, int signal) { (void)pid; (void)signal; return no_such_call(); }
int setsid(void) { return no_such_call(); }
i64 syscall(i64 number, i64 a, i64 b, i64 c) { (void)number; (void)a; (void)b; (void)c; return no_such_call(); }
int dup2(int fd, int to) { (void)fd; (void)to; return no_such_call(); }
int access(const char *path, int mode) { (void)path; (void)mode; return no_such_call(); }
int getrlimit(int resource, i64 *limits) { (void)resource; (void)limits; return no_such_call(); }

// ---- the trace Environment.FailFast prints ----------------------------------
//
// ZeroBacktrace(frames, max) fills frames with the return addresses of the
// calls the thread is in, innermost first, and returns how many, without its
// own. They are found with the unwind tables (.pdata) every function has, so
// methods without a frame pointer are found too. ZeroImageStart and
// ZeroImageEnd bound this program (or DLL), so the trace prints offsets into
// it and leaves out ntdll's and kernel32's frames.
//
// On x64 the walk is this file's own, not RtlCaptureStackBackTrace: under
// Wine that one never came back from some traces (an IndexOutOfRange thrown
// by a runtime helper, for one). A call that never returns can be a
// function's last instruction, so its return address is the next function's
// first byte; the walk looks up the address before it (pc - 1), as debuggers
// do. It reads only the thread's own stack, and stops when a frame isn't
// above the one before it.

extern char __ImageBase[];

#if defined(__x86_64__)
IMPORT void RtlCaptureContext(void *context);
IMPORT void *RtlLookupFunctionEntry(u64 pc, u64 *image_base, void *history);
IMPORT void *RtlVirtualUnwind(u32 type, u64 image_base, u64 pc, void *function,
                              void *context, void **handler_data, u64 *frame, void *pointers);

// CONTEXT on x64: 1232 bytes, 16-byte aligned, Rsp at 0x98 and Rip at 0xF8.
#define CONTEXT_RSP(c) (*(u64 *)((c) + 0x98))
#define CONTEXT_RIP(c) (*(u64 *)((c) + 0xF8))

// Not inlined: clang 14 drops the __try around code that it inlines there
// (18 doesn't, and doesn't inline it). The first step leads to ZeroBacktrace,
// which is left out.
static __attribute__((noinline)) int walk_stack(void **frames, int max)
{
    __attribute__((aligned(16))) unsigned char context[1232];
    // The stack's bounds from the thread information block: gs:[8] its top,
    // gs:[16] its lowest committed page. Fibers (win-x64.S) switch both, so
    // on a fiber these are the fiber's stack.
    u64 low, high;
    __asm__ volatile("mov %%gs:16, %0" : "=r"(low));
    __asm__ volatile("mov %%gs:8, %0" : "=r"(high));
    RtlCaptureContext(context);
    int count = 0;
    for (int step = 0; count < max && step < max + 17; step++)
    {
        u64 pc = CONTEXT_RIP(context), sp = CONTEXT_RSP(context);
        if (pc == 0 || sp < low || sp >= high)
            break;
        // The first pc is in this function, at RtlCaptureContext's return;
        // the others are return addresses, so the call is the byte before.
        u64 call = step == 0 ? pc : pc - 1;
        u64 image_base = 0;
        void *function = RtlLookupFunctionEntry(call, &image_base, 0);
        if (function)
        {
            void *handler_data;
            u64 frame;
            RtlVirtualUnwind(0, image_base, call, function, context, &handler_data, &frame, 0);
        }
        else
        {
            // A function without unwind data has no frame: the return
            // address is on top of the stack.
            if (high - sp < 8)
                break;
            CONTEXT_RIP(context) = *(u64 *)sp;
            CONTEXT_RSP(context) = sp + 8;
        }
        u64 next_pc = CONTEXT_RIP(context), next_sp = CONTEXT_RSP(context);
        if (next_pc == 0 || next_sp <= sp || next_sp < low || next_sp > high)
            break;
        if (step > 0)
            frames[count++] = (void *)next_pc;
    }
    return count;
}
#else
IMPORT unsigned short RtlCaptureStackBackTrace(u32 skip, u32 count, void **frames, u32 *hash);

static inline __attribute__((always_inline)) int walk_stack(void **frames, int max)
{
    // 1: from the caller on, without this function's own frame.
    return RtlCaptureStackBackTrace(1, (u32)max, frames, 0);
}
#endif

int ZeroBacktrace(void **frames, int max)
{
    if (max <= 0)
        return 0;
    // A caught throw goes on afterwards: the last error is left as it was.
    u32 error = GetLastError();
    int expected = 0;
    if (__atomic_compare_exchange_n(&backtrace_key_state, &expected, 1, 0,
                                    __ATOMIC_ACQ_REL, __ATOMIC_ACQUIRE))
    {
        backtrace_key = TlsAlloc();
        __atomic_store_n(&backtrace_key_state,
            backtrace_key == 0xFFFFFFFF ? 3 : 2, __ATOMIC_RELEASE);
    }
    while (__atomic_load_n(&backtrace_key_state, __ATOMIC_ACQUIRE) == 1) { }
    int keyed = __atomic_load_n(&backtrace_key_state, __ATOMIC_ACQUIRE) == 2;
    // Not again inside a walk (a fault in it that ends in a FailFast).
    if (keyed ? TlsGetValue(backtrace_key) || !TlsSetValue(backtrace_key, (void *)1)
              : in_backtrace())
    {
        SetLastError(error);
        return 0;
    }
    // Without a thread-local slot, a slot of its own; with every slot taken
    // (64 threads walking at once) the walk goes on unmarked.
    int slot = -1;
    if (!keyed)
    {
        u32 thread = GetCurrentThreadId();
        for (int i = 0; i < BACKTRACE_SLOTS && slot < 0; i++)
            if (__sync_bool_compare_and_swap(&backtrace_threads[i], 0, thread))
                slot = i;
    }
    int count = 0;
    // Unlike FailFast, a caught throw must go on even if an unwind table
    // leads our x64 walker to an unreadable address: an access violation
    // ends the walk. Anything else (a stack overflow) goes on as it would.
    // ARM64 uses the system's guarded RtlCaptureStackBackTrace instead.
#if defined(__x86_64__)
    __try {
        count = walk_stack(frames, max);
    }
    __except (__exception_code() == 0xC0000005u) { }
#else
    count = walk_stack(frames, max);
#endif
    if (keyed)
        TlsSetValue(backtrace_key, 0);
    else if (slot >= 0)
        __atomic_store_n(&backtrace_threads[slot], 0, __ATOMIC_RELEASE);
    SetLastError(error);
    return count;
}

// For the leak report (zerocore's LeakReport): the same walk on x64.
// Windows' unwinder reads the unwind tables, as C# code on x64 keeps no
// frame pointer in many methods; the report asks for only the frames it
// needs. On arm64, zerocore/native/win-arm64.S follows the frame records.
#if defined(__x86_64__)
int ZeroFrameWalk(void **frames, int max)
{
    return ZeroBacktrace(frames, max);
}
#endif

void ZeroBacktraceShutdown(void)
{
    if (__atomic_load_n(&backtrace_key_state, __ATOMIC_ACQUIRE) == 2)
        TlsFree(backtrace_key);
}

void *ZeroImageStart(void)
{
    return __ImageBase;
}

// The PE header's SizeOfImage: e_lfanew at 0x3C, then 4 bytes of signature,
// 20 of file header and 56 into the optional header.
void *ZeroImageEnd(void)
{
    u32 header = *(u32 *)(__ImageBase + 0x3C);
    return __ImageBase + *(u32 *)(__ImageBase + header + 4 + 20 + 56);
}

// The process's number, before each trace line zerocore copies to
// ZERO_TRACE_FILE (Environment.WriteTrace). The UCRT has only _getpid.
int getpid(void) { return (int)GetCurrentProcessId(); }
