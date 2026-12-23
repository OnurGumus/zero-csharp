#nullable enable annotations
namespace System.Runtime
{
    using System.Runtime.InteropServices;
    using System.Threading;

    // lib/Fibers.cs installs these hooks when a program first spawns a
    // fiber. The address of a fiber's wait slot also identifies it, and
    // stays valid until the fiber ends.
    //
    // Virtual methods rather than function pointers, so that their code is
    // only in a program that both has fibers (makes the object) and calls
    // them (waits in a Lazy<T> or a static constructor): Fiber.Spawn alone
    // links none of it, nor does a static constructor alone.
    internal static unsafe class FiberExecution
    {
        internal abstract class Hooks
        {
            // The running fiber's wait slot, or null outside the fibers.
            internal abstract nint* Current();

            // Lets the other fibers run, while this one waits.
            internal abstract void Wait();

#if WASM
            // What Startup.cs's RunOrWait does instead of its own code once
            // a program has fibers.
            internal virtual void RunConstructor(System.Runtime.CompilerServices.StaticClassConstructionContext* context)
                => System.Runtime.CompilerServices.ClassConstructorRunner.RunOrWaitWithFibers(context);
#endif
        }

        [System.Runtime.CompilerServices.ScopeSafe("Fiber.Spawn passes lib/Fibers.cs InitializationHooks.Instance, a static readonly field its static constructor makes: never in an object scope", nameof(Install))]
        internal static Hooks? s_hooks;

        // Called by every Fiber.Spawn.
        // The hooks are lib's static readonly instance, made by its static
        // constructor (scripts/static-stores/allowed.txt says so; Lasting()
        // here would cost 300 bytes on the C64 for nothing).
        internal static void Install(Hooks hooks) => s_hooks = hooks;

        // Only called when Current gave a slot, so there are hooks.
        // The code that makes a lambda for the first time can wait here for a
        // static constructor, after it asked for the heap (CompilerCache):
        // the fibers that run meanwhile mustn't use that up.
        internal static void Wait()
        {
            bool next = ObjectAllocator.TakeNextOnHeap();
            s_hooks!.Wait();
            if (next)
                ObjectAllocator.PutBackNextOnHeap();
        }

        // A microcontroller's interrupt mask belongs to each fiber: Fiber's
        // switches hold interrupts off and put the stack's own mask back
        // after, so a fiber that yields inside a static constructor (which
        // holds them off: Startup.cs) doesn't keep them off for the others.
        // Before the program's first C# handler: nothing to hold (see
        // arm/bare-metal.c's zero_cctor_begin). Elsewhere: nothing.
#if WASM && INTERRUPTS
        [DllImport("*"), SuppressGCTransition]
        private static extern uint zero_cctor_begin();

        [DllImport("*"), SuppressGCTransition]
        private static extern void zero_cctor_end(uint saved);

        // The mask the last switch to a fiber found, which a new fiber
        // starts with (only core 0 runs fibers).
        private static uint s_switchMask;

        internal static uint HoldInterrupts() => s_switchMask = zero_cctor_begin();
        internal static void ReleaseInterrupts(uint saved) => zero_cctor_end(saved);
        internal static void StartInterrupts() => zero_cctor_end(s_switchMask);
#else
        internal static uint HoldInterrupts() => 0;
        internal static void ReleaseInterrupts(uint saved) { }
        internal static void StartInterrupts() { }
#endif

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
            Hooks? hooks = s_hooks;
            if (hooks == null || inInterrupt)
                return null;
#if WASM && INTERRUPTS
            // Core 1 on RP2350 doesn't run fibers and shares core 0's TLS.
            if (Platform.zero_core_number() != 0)
                return null;
#endif
            return hooks.Current();
        }

        // Odd so the marker cannot be mistaken for a fiber's aligned slot.
        internal static nint ThreadOwner()
        {
#if WASM && INTERRUPTS
            return (Platform.zero_core_number() << 2) | 1;
#elif WASM
            return 1;
#else
            nint thread = ThreadNumber.t_thread;
            if (thread == 0)
                ThreadNumber.t_thread = thread = ((nint)Interlocked.Increment(ref ThreadNumber.s_last) << 1) | 1;
            return thread;
#endif
        }
    }

#if !WASM
    // In a class of its own: in FiberExecution, next to s_hooks, it made
    // ILC's Windows arm64 debug info fail ("Failed to load type
    // TypeManagerSlot"), as lib/Tasks.cs's Lambdas notes for a similar case.
    internal static class ThreadNumber
    {
        internal static int s_last;
        [ThreadStatic] internal static nint t_thread;
    }
#endif
}
