#if !WASM
using System.Threading;

namespace System.Runtime
{
    // The thread-local keys zerocore and lib/ make (Platform.pthread_key_create),
    // each the first time something needs one: Arena.Scratch, [ThreadStatic],
    // the current culture, ObjectAllocator's record of a thread (which a
    // static constructor run at run time makes too). A native library
    // (NativeLib=Shared) deletes them when it unloads (Delete, through
    // ZeroShutdownLibrary). Left behind, each load of the library would take
    // keys that are never given back, until the process has none left (about
    // a thousand, on every system); and on Linux and macOS, a thread that used
    // the library and ends after it was unloaded would call a key's
    // destructor, gone with the library.
    internal static unsafe class ThreadKeys
    {
        // zerocore and lib/ make four.
        private const int Max = 8;

        private struct Made
        {
            public fixed ulong Key[Max];
            public fixed ulong Destructor[Max];
        }

        private static Made s_made;
        private static int s_count;

        internal static void Add(nuint key, void* destructor)
        {
            int index = Interlocked.Increment(ref s_count) - 1;
            if (index >= Max)
                Environment.FailFast("ThreadKeys: more thread-local keys than ThreadKeys.Max");
            fixed (Made* made = &s_made)
            {
                made->Key[index] = key;
                made->Destructor[index] = (ulong)destructor;
            }
        }

        // Gives the calling thread's values to their destructors (the keys
        // without one hold memory from calloc: freed), then deletes the keys.
        // The other threads' values stay: deleting a key runs no destructor,
        // and nothing here can reach them. Nothing may be running the
        // library's code: it is unloading. The keys with a destructor go
        // first, both times, as a destructor may use a key without one (an
        // arena's debug checks use ObjectAllocator's record of the thread).
        internal static void Delete()
        {
            int count = Math.Min(Volatile.Read(ref s_count), Max);
            fixed (Made* made = &s_made)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if ((made->Destructor[i] != 0) != (pass == 0))
                            continue;
                        nuint key = (nuint)made->Key[i];
                        void* value = Platform.pthread_getspecific(key);
                        if (value == null)
                            continue;
                        Platform.pthread_setspecific(key, null);
                        if (made->Destructor[i] != 0)
                            ((delegate* unmanaged<void*, void>)made->Destructor[i])(value);
                        else
                            Platform.free(value);
                    }
                }
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if ((made->Destructor[i] != 0) == (pass == 0))
                            Platform.pthread_key_delete((nuint)made->Key[i]);
                    }
                }
            }
            Volatile.Write(ref s_count, 0);
        }
    }
}
#endif
