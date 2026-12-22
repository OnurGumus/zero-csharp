// The native half of dotnet/ZeroCompat on Windows, with win/runtime.c, which
// gives a zero-mode program glibc's names, numbers and layouts there: both
// are linked into libzerocompat.dll (./build.sh --dotnet-compat). Windows finds
// a DllImport's function only among the DLL's own exports, not in what it
// links, so libzerocompat.def names every one, Windows' own C library's too.

#include "../../win/declarations.h"

// lib/FileSystem.cs's SystemKind.Windows.
int ZeroSystem(void) { return 4; }

char *__wrap_getenv(const char *name); // win/runtime.c
void free_thread_environment(void);

// getenv for a program's own import. win/runtime.c's answer lasts until the
// thread's next call or its end, and a fiber on .NET is a thread of its own:
// the pointer would end with the fiber, where in zero mode and on the other
// systems it lives on. So each different value is kept once, for good, and
// the thread's buffer is freed at once.
typedef struct Value { struct Value *next; u64 size; char text[]; } Value;
static Value *values;
static int values_busy;

char *compat_getenv(const char *name)
{
    const char *found = __wrap_getenv(name);
    if (!found) {
        free_thread_environment();
        return 0;
    }
    u64 size = 1;
    while (found[size - 1])
        size++;

    while (__atomic_exchange_n(&values_busy, 1, __ATOMIC_ACQUIRE))
        Sleep(0);
    Value *value = values;
    for (; value; value = value->next) {
        u64 same = 0;
        if (value->size == size)
            while (same < size && value->text[same] == found[same])
                same++;
        if (same == size)
            break;
    }
    if (!value && (value = HeapAlloc(GetProcessHeap(), 0, sizeof(Value) + size))) {
        for (u64 i = 0; i < size; i++)
            value->text[i] = found[i];
        value->size = size;
        value->next = values;
        values = value;
    }
    __atomic_store_n(&values_busy, 0, __ATOMIC_RELEASE);
    free_thread_environment();
    return value ? value->text : 0;
}
