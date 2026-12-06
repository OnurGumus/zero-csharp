namespace System.Runtime
{
    using System.Threading;

    // lib/Fibers.cs installs these hooks. The address of a fiber's wait slot
    // also identifies it, and stays valid until the fiber ends.
    internal static unsafe class FiberExecution
    {
        internal static delegate*<nint*> s_current;
        internal static delegate*<void> s_wait;

        internal static bool InInterrupt()
        {
#if WASM && INTERRUPTS
            return Platform.zero_in_interrupt() != 0;
#else
            return false;
#endif
        }

        internal static nint* Current(bool inInterrupt)
        {
            var current = s_current;
            if (current == null || inInterrupt)
                return null;
#if WASM && INTERRUPTS
            // Core 1 on RP2350 doesn't run fibers and shares core 0's TLS.
            if (Platform.zero_core_number() != 0)
                return null;
#endif
            return current();
        }

#if !WASM
        private static int s_lastThread;
        [ThreadStatic] private static nint t_thread;
#endif

        // Odd so the marker cannot be mistaken for a fiber's aligned slot.
        internal static nint ThreadOwner()
        {
#if WASM && INTERRUPTS
            return (Platform.zero_core_number() << 2) | 1;
#elif WASM
            return 1;
#else
            nint thread = t_thread;
            if (thread == 0)
                t_thread = thread = ((nint)Interlocked.Increment(ref s_lastThread) << 1) | 1;
            return thread;
#endif
        }
    }
}
