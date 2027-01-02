#if !WASM
using System.Threading;

namespace System.Runtime
{
    // The thread-local keys zerocore and lib/ make (Platform.pthread_key_create),
    // each the first time something needs one: Arena.Scratch, [ThreadStatic],
    // the printf buffer, async locals, the optional heap guard, Out's buffer
    // (OutThreads), and
    // ObjectAllocator's thread record (also used by static constructors
    // run at run time). A native library
    // (NativeLib=Shared) deletes them when it unloads (Delete, through
    // ZeroShutdownLibrary). Left behind, each load of the library would take
    // keys that are never given back, until the process has none left (about
    // a thousand, on every system); and on Linux and macOS, a thread that used
    // the library and ends after it was unloaded would call a key's
    // destructor, gone with the library.
    //
    // On Linux and macOS, Delete also runs when the process ends: .fini_array
    // and a destructor run for exit() as for dlclose, and nothing tells them
    // apart (Windows does, and skips it). A thread still inside one of the
    // library's exports then finds its keys deleted: a value it sets fails,
    // and the owner of the key stops the process with a FailFast. That needs
    // a thread in the library at the moment the process ends, which is ending
    // anyway; the owners don't check for it.
    internal static unsafe class ThreadKeys
    {
        // zerocore and lib/ make seven, including the printf buffer.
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
        // A destructor may still set a value again, or make a key that didn't
        // exist yet (DestroyScratch's debug checks, the first time they ask
        // for the thread's record): as POSIX does for a thread that ends, the
        // rounds repeat until no value is left and no key was added.
        internal static void Delete()
        {
            int count;
            fixed (Made* made = &s_made)
            {
                for (int round = 0; ; round++)
                {
                    count = Math.Min(Volatile.Read(ref s_count), Max);
                    bool found = false;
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
                            found = true;
                            Platform.pthread_setspecific(key, null);
                            if (made->Destructor[i] != 0)
                                ((delegate* unmanaged<void*, void>)made->Destructor[i])(value);
                            else
                                Platform.free(value);
                        }
                    }
                    if (!found && count == Math.Min(Volatile.Read(ref s_count), Max))
                        break;
                    // PTHREAD_DESTRUCTOR_ITERATIONS is 4: a destructor that
                    // keeps setting values is a bug, not a reason to hang.
                    if (round == 4)
                    {
                        count = Math.Min(Volatile.Read(ref s_count), Max);
                        break;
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
