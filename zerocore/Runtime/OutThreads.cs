// The console buffers of a program with threads: one for each thread, from
// the first thread the program starts (lib/Out.cs uses its own static one
// until then). A buffer each, and no lock: the values in $"..." are
// formatted while the line is half written, by code that may print, wait or
// throw, and a signal handler may print too, whatever it stopped.
//
// A line goes out in one write(), which keeps it whole. The one exception
// is a pipe that is full: there the system may split a write over PIPE_BUF
// (4096 bytes on Linux, 512 on macOS), and put another thread's in between.
//
// A thread gets its buffer when it starts, so that printing never allocates.
// What it leaves there (Out.Write without a Flush) is written when the thread
// ends, or the work it was given (lib/ThreadTasks.cs), or when it ends the
// program (Environment.WritePendingOutput). Another thread still running then
// is stopped as it is, and the line it was putting together never comes, as
// in .NET.
//
// In zerocore for Environment.FailFast and Exit, which write what is left.
// dotnet/ZeroLib compiles it too, with lib/.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace System.Runtime
{
    // Written for both of the compiler's memory safety rules, as SignalChain.
    internal static class OutThreads
    {
#if WASM
        // No threads, or (the web's) none that lib/ starts.
        internal static bool Any => false;
        internal static void Starting() { }
        internal static void Enter() { }
        internal static void Put(byte b) { }
        internal static void Flush() { }
        internal static bool ToError { get => false; set { } }
#else
        private struct Block
        {
            internal nint Next;     // Block*; a block stays on the list for good
            internal nint Bytes;    // byte*
            internal int Length;    // not written yet
            internal int Used;      // 1: a running thread's
            internal int ToError;   // 1: for standard error
            internal int Busy;      // 1: Put or Flush is at work on it
        }

        // Room for a line; a longer one goes out in pieces. The system gives
        // memory to the pages that are used.
        private const int Capacity = 64 * 1024;

        // What the key holds for a thread that has no block, as it wasn't
        // started here (a host's, calling a library), instead of one: where
        // its text goes. Each byte is written at once.
        private const int DirectError = 1;

        // Busy is for a signal handler that prints on the thread it stopped: in
        // the middle of Put or Flush it leaves the block alone, and its text
        // goes out at once, as for a thread without a block. One thread sees
        // its own steps in order, so Busy needs no Interlocked; Volatile keeps
        // the compiler from moving Length's use out of it. On .NET no C# runs
        // in a handler, but another thread may have the block for a moment
        // (FlushStarter): there this waits for it.
        private static unsafe bool Take(Block* block)
        {
            unsafe
            {
                // SAFETY: blocks are never freed.
#if ZERO_DOTNET
                while (Interlocked.CompareExchange(ref block->Busy, 1, 0) != 0)
                    Thread.SpinWait(20);
                return true;
#else
                if (Volatile.Read(ref block->Busy) != 0)
                    return false;
                Volatile.Write(ref block->Busy, 1);
                return true;
#endif
            }
        }

        private static int s_state;  // 0: no thread yet, 1: a thread is setting this up, 2: ready
        private static nuint s_key;  // the thread's Block
        private static nint s_first; // Block*

        // False at build time where there are no threads, so that those
        // targets have none of this.
        internal static bool Any => (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()
            || OperatingSystem.IsAndroid() || OperatingSystem.IsWindows())
            && Volatile.Read(ref s_state) == 2; // and so s_key: a host's thread may be the one that asks

        // Before a thread is started, on the thread that starts it. What that
        // one has printed comes before anything the new one prints.
        internal static void Starting()
        {
            // Two can only meet here as threads of a library's host.
            if (Interlocked.CompareExchange(ref s_state, 1, 0) == 0)
            {
                unsafe
                {
                    // SAFETY: Ended is a static method that takes the key's value.
                    nuint key;
                    if (Platform.pthread_key_create(&key, (void*)(delegate* unmanaged<void*, void>)&Ended) != 0)
                        Environment.FailFast("Out: no more pthread keys");
                    s_key = key;
                }
                Volatile.Write(ref s_state, 2);
            }
            while (Volatile.Read(ref s_state) != 2) { }
            Enter();
            Flush();
#if ZERO_DOTNET
            if (s_starter == 0)
                unsafe { s_starter = (nint)Platform.pthread_getspecific(s_key); } // SAFETY: as in Enter
#endif
        }

#if ZERO_DOTNET
        // .NET tells of the program's end on a thread of its own, when Main
        // has returned: what the thread that started the others, Main's as a
        // rule, has left.
        private static nint s_starter; // Block*

        // That thread may still print, if another one called Environment.Exit.
        // So this takes its block as it does, between two bytes, but gives up
        // if the thread has it all along: it waits in a write, maybe for good.
        internal static void FlushStarter()
        {
            unsafe
            {
                // SAFETY: blocks are never freed.
                Block* block = (Block*)s_starter;
                if (block == null)
                    return;
                for (int i = 0; i < 1000; i++)
                {
                    if (Interlocked.CompareExchange(ref block->Busy, 1, 0) == 0)
                    {
                        Write(block);
                        Volatile.Write(ref block->Busy, 0);
                        return;
                    }
                    Thread.SpinWait(20);
                }
            }
        }
#endif

        // First thing on a thread started here: a block for it, one that an
        // ended thread left or a new one.
        [AllocatesOnce] // one per thread, kept on s_first for the next
        internal static void Enter()
        {
            unsafe
            {
                // SAFETY: blocks are never freed nor taken off the list, and
                // Used gives each to one thread at a time.
                if ((nint)Platform.pthread_getspecific(s_key) > DirectError)
                    return;
                Block* block = (Block*)Volatile.Read(ref s_first);
                while (block != null && Interlocked.CompareExchange(ref block->Used, 1, 0) != 0)
                    block = (Block*)block->Next;
                if (block == null)
                {
#if ZERO_DOTNET
                    block = (Block*)NativeMemory.Alloc((nuint)sizeof(Block) + Capacity);
                    *block = default;
#else
                    // Not NativeMemory's: the leak report would list it, as
                    // it stays for the program's life.
                    block = (Block*)Platform.calloc(1, (nuint)sizeof(Block) + Capacity);
                    if (block == null)
                        Environment.FailFast("Out: out of memory");
#endif
                    block->Bytes = (nint)(block + 1);
                    block->Used = 1;
                    nint first;
                    do
                    {
                        first = Volatile.Read(ref s_first);
                        block->Next = first;
                    }
                    while (Interlocked.CompareExchange(ref s_first, (nint)block, first) != first);
                }
                if (Platform.pthread_setspecific(s_key, block) != 0)
                    Environment.FailFast("Out: out of memory");
            }
        }

        // The thread has ended (on .NET, perhaps some time ago).
        [UnmanagedCallersOnly]
        private static unsafe void Ended(void* value)
        {
            unsafe
            {
                // SAFETY: the block Enter gave the thread, which no longer
                // prints through it.
                if ((nint)value <= DirectError)
                    return;
                Block* block = (Block*)value;
                Write(block);
                block->ToError = 0;
                Volatile.Write(ref block->Used, 0);
            }
        }

        // Whether this thread's text is for standard error.
        internal static bool ToError
        {
            get
            {
                unsafe
                {
                    // SAFETY: this thread's block, if it has one.
                    nint mine = (nint)Platform.pthread_getspecific(s_key);
                    return mine > DirectError ? ((Block*)mine)->ToError != 0 : mine == DirectError;
                }
            }
            set
            {
                unsafe
                {
                    // SAFETY: as above.
                    nint mine = (nint)Platform.pthread_getspecific(s_key);
                    if (mine > DirectError)
                        ((Block*)mine)->ToError = value ? 1 : 0;
                    else
                        Platform.pthread_setspecific(s_key, (void*)(nint)(value ? DirectError : 0));
                }
            }
        }

        internal static void Put(byte b)
        {
            unsafe
            {
                // SAFETY: this thread's block, flushed if the byte has no room.
                nint mine = (nint)Platform.pthread_getspecific(s_key);
                if (mine <= DirectError)
                {
                    Write(mine == DirectError ? 2 : 1, &b, 1);
                    return;
                }
                Block* block = (Block*)mine;
                if (!Take(block))
                {
                    Write(block->ToError != 0 ? 2 : 1, &b, 1);
                    return;
                }
                int length = Volatile.Read(ref block->Length);
                if (length == Capacity)
                {
                    Write(block);
                    length = 0;
                }
                ((byte*)block->Bytes)[length] = b;
                Volatile.Write(ref block->Length, length + 1);
                Volatile.Write(ref block->Busy, 0);
            }
        }

        internal static void Flush()
        {
            unsafe
            {
                // SAFETY: this thread's block, if it has one.
                nint mine = (nint)Platform.pthread_getspecific(s_key);
                if (mine <= DirectError)
                    return;
                Block* block = (Block*)mine;
                if (!Take(block))
                    return; // what the handler stopped goes on with it
                if (Volatile.Read(ref block->Length) != 0)
                    Write(block);
                Volatile.Write(ref block->Busy, 0);
            }
        }

        private static unsafe void Write(Block* block)
        {
            unsafe
            {
                // SAFETY: the bytes up to Length are filled.
                int length = block->Length;
                block->Length = 0;
                Write(block->ToError != 0 ? 2 : 1, (byte*)block->Bytes, length);
            }
        }

        private static unsafe void Write(int to, byte* from, int left)
        {
            unsafe
            {
                // SAFETY: the caller's left bytes.
                while (left > 0)
                {
                    nint wrote = Platform.write(to, from, (nuint)left);
                    if (wrote > 0)
                    {
                        from += wrote;
                        left -= (int)wrote;
                    }
                    else if (wrote == 0 || *Platform.__errno_location() != 4) // EINTR: a signal came first
                        return;
                }
            }
        }
#endif
    }
}
