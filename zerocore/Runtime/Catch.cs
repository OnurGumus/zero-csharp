// Recovery points for lib/Catch.cs's Catch.Run and SDK exception regions.
//
// Catch.Run marks a point on the stack and runs its callback. A `throw`
// anywhere inside, however deep, jumps straight back to that point, as C's
// longjmp does: nothing between the throw and the mark runs, so neither do the
// catch and finally blocks or the using disposals of the methods it skips.
// With ZeroExceptionHandling the SDK gives each protected region its own
// mark, so control returns to the method containing the handler first. A
// `throw` with no mark on this thread (or fiber) still prints its message and
// ends the program (RhpThrowEx in RuntimeExports.cs).
//
// Saving and jumping are native code: ZeroCatchCall saves what a function
// must keep for its caller, as ZeroFiberSwitch does, and calls the callback;
// ZeroCatchJump puts all that back and returns from ZeroCatchCall as if the
// callback had returned. To the C# code around, ZeroCatchCall is a call like
// any other: it returns once, with the registers and the stack as a call
// leaves them. In assembly next to ZeroFiberSwitch on x64 and arm64
// (native/*.S), with setjmp in C on DOS, microcontrollers and the C64
// (dos, arm and c64/runtime.c). WebAssembly uses a private exception tag
// and restores the linear stack pointer (wasm/catch.s).
//
// They're runtime imports rather than P/Invokes so that on the targets that
// pass a shadow stack (see wasm/runtime.c) ZeroCatchCall gets the caller's,
// to hand to the callback.
//
// A program that never establishes a recovery point can omit this code.
// `throw`, runtime checks (an index out of range, a failed cast), the static
// constructor runner and the fiber scheduler reach it through the pointers
// below, which the first Run sets. (A direct call would bring
// the thread-local storage code into every program that has a `throw`,
// 2 KB for a program of 7.)

#nullable enable annotations
using Internal.Runtime.CompilerHelpers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Internal.Runtime;

namespace System.Runtime
{
    // Only a public Run owns ordinary resources. A region can handle a
    // failure, but a cleanup mark (Lazy, collections) can only rethrow it.
    internal enum CatchKind : byte { Public, Cleanup, Region }

    // One mark, in the frame of the call that made it.
    internal unsafe struct CatchFrame
    {
        public void* Saved;          // what ZeroCatchJump needs to come back
        public CatchFrame* Outer;    // the mark further up the stack, if any
        public Exception? Exception;  // what was thrown, once it was
        public void* Handles;        // lib/Catch.cs's: the files and sockets to close if something is
        public System.Collections.Generic.CollectionHome Home; // an inner mark's: where objects went when it was made
#if ZERO_SDK
        internal ObjectAllocator.Snapshot Allocator;
        internal Enumeration* Enumerations;
#endif
        internal CatchKind Kind;
        public bool Inner => Kind != CatchKind.Public;
        public void* Natives;        // native blocks code under this mark holds (TextBuffer's): freed when Run ends
        public void* Locks;          // lib/Catch.cs's: the locks taken under it and not yet left (Lock, Monitor)
        public void* Leaving;        // lib/Catch.cs's: exceptions kept while cleanup under this mark runs
        public void* Around;         // the one of them this mark was made for: still there if its cleanup throws
        public int LocksBefore;      // locks already held when a repair mark borrowed the list
        public int Claims;           // lib/Arena.cs's DebugChecks claims this thread held when the mark was made
    }

#if ZERO_SDK
    // The SDK instruments synchronous library loops. Their stack frames
    // are still live immediately before ZeroCatchJump. No heap registration
    // or recovery call per loop, and no registration outside a recovery mark.
    internal unsafe struct Enumeration
    {
        private Enumeration* _outer;
        // Only Enter takes the address of DisposeAll. A program that
        // catches errors but never enumerates can then omit IDisposable
        // dispatch (over 4 KB on the C64).
        private delegate*<CatchFrame*, void> _disposeAll;
        private IDisposable? _iterator;

        internal static void Enter(ref Enumeration entry, IDisposable iterator)
        {
            entry._iterator = null;
            if (CatchFrames.s_throw == null || iterator == null) return;
            CatchFrame* frame = CatchFrames.Innermost;
            if (frame == null) return;
            entry._disposeAll = &DisposeAll;
            entry._outer = frame->Enumerations;
            entry._iterator = iterator;
            frame->Enumerations = (Enumeration*)Unsafe.AsPointer(ref entry);
        }

        internal static void Leave(ref Enumeration entry)
        {
            if (entry._iterator != null)
                CatchFrames.Innermost->Enumerations = entry._outer;
        }

        internal static void Unwind(CatchFrame* frame) =>
            frame->Enumerations->_disposeAll(frame);

        private static void DisposeAll(CatchFrame* frame)
        {
            while (frame->Enumerations != null)
            {
                Enumeration* entry = frame->Enumerations;
                // Pop first. A throwing Dispose replaces the original error
                // and continues with the remaining outer enumerators.
                frame->Enumerations = entry->_outer;
                entry->_iterator!.Dispose();
            }
        }
    }
#endif

    internal static unsafe class CatchFrames
    {
#if WASI
        // The IL for Run also exists in SDKs whose native jump cannot unwind
        // on WebAssembly. Let proof tools identify the wasm/catch.s runtime.
        internal static bool SupportsWasmExceptions() => true;
#endif
#if WASM && INTERRUPTS
        // A chain per core and a separate one for its interrupt handlers.
        // Neither can jump to a mark on another stack (arm/bare-metal.c).
        [DllImport("*"), SuppressGCTransition]
        private static extern CatchFrame** ZeroCatchChain();

        private static CatchFrame* t_innermost
        {
            get => *ZeroCatchChain();
            set => *ZeroCatchChain() = value;
        }
#elif WASM
        // One thread (WebAssembly, DOS, the C64): a plain static, which
        // spares a small machine the thread-local storage code (1.2 KB on a
        // C64).
        private static CatchFrame* t_innermost;
#elif ZERO_SDK
        private static CatchFrame* t_innermost
        {
            get => ObjectAllocator.Innermost;
            set => ObjectAllocator.Innermost = value;
        }
#else
        [ThreadStatic]
        private static CatchFrame* t_innermost;
#endif

        // Null until the first Run: see the top of the file.
        internal static delegate*<object, void> s_throw;                              // Throw
        internal static delegate*<CatchFrame*, bool, void> s_innerCleanup;
        internal static delegate*<void*, void*> s_swap;                               // Swap
        internal static delegate*<RuntimeFailure, string, void> s_fail;               // Fail
        internal static delegate*<void> s_outOfMemory;                                // ThrowOutOfMemory
        // lib/Arena.cs's, set once a thread holds a DebugChecks claim: how
        // many this thread holds, and give back those past a count.
        internal static delegate*<int> s_claimCount;
        internal static delegate*<int, void> s_releaseClaims;
        private static delegate*<CatchFrame*, void> s_freeOwned;                      // FreeOwned, set by Own

        [RuntimeImport("*", "ZeroCatchCall"), MethodImpl(MethodImplOptions.InternalCall)]
        private static extern void ZeroCatchCall(void** saved, delegate*<void*, void> body, void* argument);

        [RuntimeImport("*", "ZeroCatchJump"), MethodImpl(MethodImplOptions.InternalCall)]
        private static extern void ZeroCatchJump(void* saved);

        // A handler may have stopped malloc halfway through.
        internal static bool InHandler()
        {
#if WASM && INTERRUPTS
            return Platform.zero_in_interrupt() != 0;
#elif WASM
            return false;
#else
            return Faults.InHandler();
#endif
        }

        // Runs body(argument) with frame as the innermost mark. On return,
        // frame->Exception holds what it threw, or null. frame must be in
        // the caller's own stack frame.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Run(CatchFrame* frame, delegate*<void*, void> body, void* argument)
        {
#if WASM && INTERRUPTS
            // A handler can interrupt the first Run between any two stores.
            // Publish the last hook with release ordering. A second caller
            // either sees all the hooks or installs the same values itself,
            // never waiting for the code it interrupted.
            fixed (delegate*<object, void>* hook = &s_throw)
            {
                if (System.Threading.Volatile.Read(ref *(nint*)hook) == 0)
                {
                    s_outOfMemory = &ThrowOutOfMemory;
                    s_swap = &Swap;
                    s_fail = &Fail;
                    System.Threading.Volatile.Write(ref *(nint*)hook,
                        (nint)(delegate*<object, void>)&Throw);
                }
            }
#else
            if (s_throw == null)
            {
                // Straight from calloc, whatever allocator is set, with no
                // constructor to run: a few bytes of code, where `new` under
                // Lasting() cost a C64 800. Without memory even for that,
                // running out goes on ending the program.
                if (s_outOfMemoryException == 0)
                {
                    MethodTable* type = MethodTable.Of<OutOfMemoryException>();
                    nint memory = (nint)Platform.calloc(1, ExceptionTrace.Supported
                        ? ExceptionTrace.AllocationSize(type) : type->BaseSize);
                    if (memory != 0)
                    {
                        *(MethodTable**)memory = type;
                        Exception.MessageOf(Unsafe.As<nint, Exception>(ref memory)) = OutOfMemoryException.DefaultMessage;
                        // Before s_outOfMemory, for threads already running.
                        // Threads making their first Catch.Run at once: one
                        // wins, and the others free theirs, so every throw
                        // has the same exception.
                        if (System.Threading.Interlocked.CompareExchange(ref s_outOfMemoryException, memory, 0) != 0)
                            Platform.free((void*)memory);
                    }
                }
                if (s_outOfMemoryException != 0)
                    s_outOfMemory = &ThrowOutOfMemory;
                s_swap = &Swap;
                s_fail = &Fail;
#if !WASM
                // A null dereference, and on x64 an integer division by
                // zero, are faults the compiled code leaves to the processor:
                // made into throws from here on (Runtime/Faults.cs). Before
                // s_throw, which lets other threads' first Catch.Run skip
                // this block: none runs its callback before the handler is
                // set.
                Faults.Catch();
#endif
                s_throw = &Throw;
            }
#endif
            RunInner(frame, body, argument);
        }

        // For a mark of zerocore's own, before RunInner.
        internal static void BeginInner(CatchFrame* frame, System.Collections.Generic.CollectionHome home)
        {
            frame->Saved = null;
            frame->Handles = null;
            frame->Kind = CatchKind.Cleanup;
            frame->Home = home;
            // A lib/Catch.cs HeldLocks starts with its Count.
            CatchFrame* outer = t_innermost;
#if ZERO_SDK
            // A finally shares the enclosing catch's list.
            while (outer != null && outer->Kind == CatchKind.Region && outer->Locks == null)
                outer = outer->Outer;
#endif
            frame->Locks = outer != null ? outer->Locks : null;
            frame->LocksBefore = frame->Locks != null ? *(int*)frame->Locks : 0;
        }

        // The same without setting the pointers: for zerocore's own marks
        // (Lazy's), which matter only once lib/'s Catch.Run has set them.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RunInner(CatchFrame* frame, delegate*<void*, void> body, void* argument)
        {
            frame->Exception = null;
#if ZERO_SDK
            frame->Enumerations = null;
#endif
            frame->Natives = null;
            frame->Leaving = null;
            frame->Around = null;
            // Claims exist only with 64-bit pointers (lib's ThreadsChecked):
            // elsewhere this is left out while compiling (240 bytes on the C64).
            if (sizeof(nuint) == 8)
            {
                delegate*<int> claimCount = s_claimCount;
                frame->Claims = claimCount != null ? claimCount() : 0;
            }
            frame->Outer = t_innermost;
            t_innermost = frame;
            ZeroCatchCall(&frame->Saved, body, argument);
            t_innermost = frame->Outer;
            // What a throw jumped past without freeing (none when body returned).
            // Only Own adds to the list, and it sets s_freeOwned, so a program
            // that never calls Own has none of the freeing code.
            if (frame->Natives != null)
                s_freeOwned(frame);
            // A Lazy factory can throw from a temporary scope. Finish its
            // scopes before the caller can publish the caught exception.
            if (frame->Inner && frame->Handles != null)
                s_innerCleanup(frame, frame->Exception != null);
        }

        private static void FreeOwned(CatchFrame* frame)
        {
            while (frame->Natives != null)
            {
                Held* block = (Held*)frame->Natives;
                frame->Natives = block->Next;
                if (block->Object != 0)
                    ObjectAllocator.FreeHeapMemory((void*)block->Object);
                System.Runtime.InteropServices.NativeMemory.Free(block);
            }
        }

        // What a block given to Own starts with.
        internal struct Held
        {
            public void* Next;
            public nint Object;         // an object from the heap to free with it, or 0
        }

        // A native block that starts with a Held: held by the
        // innermost mark until Disown, so a throw past its owner doesn't leak
        // it. Returns the mark (null if none: then a throw ends the program).
        // Called directly by the code that owns such blocks (TextBuffer), so
        // a program that catches but owns none has none of this.
        internal static CatchFrame* Own(Held* block)
        {
            block->Object = 0;
            CatchFrame* frame = t_innermost;
            if (frame != null)
            {
                s_freeOwned = &FreeOwned;
                block->Next = frame->Natives;
                frame->Natives = block;
            }
            return frame;
        }

        // Takes block back from the mark Own gave it to.
        internal static void Disown(CatchFrame* frame, void* block)
        {
            if (frame == null)
                return;
            for (void** link = &frame->Natives; *link != null; link = (void**)*link)
            {
                if (*link == block)
                {
                    *link = *(void**)block;
                    return;
                }
            }
        }

        // From RhpThrowEx: back to the innermost mark, or return if there's
        // none. `throw null` throws a NullReferenceException, as in .NET.
        private static void Throw(object exception)
        {
            CatchFrame* frame = t_innermost;
            if (frame == null)
                return;
#if WASM && INTERRUPTS
            // Explicit throw null needs the same treatment as a null check.
            if (exception == null && InInterrupt)
            {
                if (!HasRecoveryMark(frame))
                    return; // RhpThrowEx has a fixed message for null.
                exception = InterruptException(RuntimeFailure.NullReference);
            }
#endif
            frame->Exception = exception as Exception ?? new NullReferenceException();
#if !WASM
            if (ExceptionTrace.Supported)
            {
                // Each throw records where it was, as .NET's `throw e`, but
                // the shared out-of-memory exception keeps its first.
                Exception thrown = frame->Exception!;
                ExceptionTrace.Capture(thrown,
                    Unsafe.As<Exception, nint>(ref thrown) == s_outOfMemoryException);
            }
#endif
            Jump(frame);
        }

        // Resume the same throw after a finally, an unmatched handler or
        // C# rethrow. A fresh throw would replace the original trace.
        internal static void Resume(Exception error)
        {
            CatchFrame* frame = t_innermost;
            if (frame == null)
            {
#if !WASM
                if (ExceptionTrace.Supported)
                    Environment.FailFastResumed(RuntimeExports.UnhandledMessage(error), error);
#endif
#if WASM && INTERRUPTS
                // A finally or an unmatched handler can resume a reserved
                // interrupt exception. Do not allocate an error string or
                // call a virtual getter in the interrupt.
                if (InInterrupt)
                {
                    Environment.WritePendingOutput();
                    ReadOnlySpan<byte> prefix = "Unhandled exception: "u8;
                    fixed (byte* text = prefix)
                        Platform.write(2, text, (nuint)prefix.Length);
                    Environment.FailFast(Exception.MessageOf(error) ?? "Exception");
                }
#endif
                RuntimeExports.RhpThrowEx(error);
            }
            else
            {
                frame->Exception = error;
                Jump(frame);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Jump(CatchFrame* frame)
        {
#if ZERO_SDK
            if (frame->Enumerations != null)
                Enumeration.Unwind(frame);
#endif
            // Before the jump, while the frames it leaves are still there:
            // an arena in a stackalloc'd buffer keeps its busy word in them.
            if (sizeof(nuint) == 8)
            {
                delegate*<int, void> releaseClaims = s_releaseClaims;
                if (releaseClaims != null)
                    releaseClaims(frame->Claims);
            }
            t_innermost = frame->Outer;
            ZeroCatchJump(frame->Saved);
        }

#if WASM && INTERRUPTS
        private static void ThrowOutOfMemory()
            => Throw(Reserved(ref Oom.Slot, MethodTable.Of<OutOfMemoryException>(), OutOfMemoryException.DefaultMessage));
#else
        // The one OutOfMemoryException every out-of-memory throws, made by
        // the first Run: making one when memory has run out could fail too.
        // Threads can share it; with crash tracing on, only its first throw
        // records a trace (ExceptionTrace.Capture), so another thread's
        // throw doesn't replace it while it's being read.
        // Its address: an object reference would be the class's first GC
        // static, whose access code cost a C64 some 300 bytes.
        private static nint s_outOfMemoryException;

        // From the places that run out of memory (RuntimeExports' allocation,
        // an arena made with throwOnOutOfMemory): back to the innermost mark
        // with s_outOfMemoryException, or return if there's none, and the
        // caller stops the program with its own message, as it always did.
        // Not through RhpThrowEx: with no mark that makes a message, which
        // would allocate where nothing can.
        private static void ThrowOutOfMemory()
        {
            nint made = System.Threading.Volatile.Read(ref s_outOfMemoryException);
            if (made != 0) // 0 only on a thread that saw s_outOfMemory first: its caller stops
                Throw(Unsafe.As<nint, Exception>(ref made));
        }
#endif

        // If neither Board.StartTicks nor Interrupts.Attach is linked,
        // ILC sees no store and drops the interrupt path from Fail. With
        // no Catch.Run the flag is never read and no slots are linked either.
        internal static void PrepareInterrupts()
        {
#if WASM && INTERRUPTS
            InterruptSupport.Enabled = true;
#endif
        }

        internal static bool InInterrupt
        {
            get
            {
#if WASM && INTERRUPTS
                return InterruptSupport.Enabled && InHandler();
#else
                return false;
#endif
            }
        }

#if WASM && INTERRUPTS
        // ILC groups a type's statics. An interrupt-only program must
        // not keep the catch hooks just because it sets this switch.
        private static class InterruptSupport { internal static bool Enabled; }

        // Lazy and collections use internal marks to repair their own
        // state and rethrow. Only Catch.Run and user exception regions
        // can recover from a fault in an interrupt.
        [NoAlloc, NoLock]
        private static bool HasRecoveryMark(CatchFrame* frame)
        {
            while (frame != null && frame->Kind == CatchKind.Cleanup)
                frame = frame->Outer;
            return frame != null;
        }

        // Reserve one zeroed object per type in the image. The largest is
        // ArgumentOutOfRangeException: method table, message, inner exception,
        // actual value and the header word counted by BaseSize. No trace on
        // these targets. Unlike a managed static initializer, this needs no
        // malloc, even on the second core or with a full heap.
        [InlineArray(5)]
        private struct ExceptionSlot { private nint _first; }

        private static class Oom { internal static ExceptionSlot Slot; }
        private static class InterruptErrors
        {
            internal static ExceptionSlot NullReference, IndexOutOfRange, Overflow,
                DivideByZero, ArrayTypeMismatch, InvalidCast, ArgumentOutOfRange,
                ArgumentNull, Argument, Format;
        }

        // Both cores can get here first. Install each word only once,
        // always with the same value. Neither core waits for the other.
        [NoAlloc, NoLock]
        private static Exception Reserved(ref ExceptionSlot slot, MethodTable* type, string message)
        {
            if (type->BaseSize > sizeof(ExceptionSlot))
                Environment.FailFast("Interrupt exception too large");
            nint address = (nint)Unsafe.AsPointer(ref slot);
            Exception error = Unsafe.As<nint, Exception>(ref address);
            System.Threading.Interlocked.CompareExchange(ref *(nint*)address, (nint)type, 0);
            System.Threading.Interlocked.CompareExchange(
                ref Unsafe.As<string?, nint>(ref Exception.MessageOf(error)), Unsafe.As<string, nint>(ref message), 0);
            return error;
        }

        [NoAlloc, NoLock]
        private static Exception InterruptException(RuntimeFailure failure) => failure switch
        {
            RuntimeFailure.NullReference => Reserved(ref InterruptErrors.NullReference,
                MethodTable.Of<NullReferenceException>(), nameof(NullReferenceException)),
            RuntimeFailure.IndexOutOfRange => Reserved(ref InterruptErrors.IndexOutOfRange,
                MethodTable.Of<IndexOutOfRangeException>(), nameof(IndexOutOfRangeException)),
            RuntimeFailure.Overflow => Reserved(ref InterruptErrors.Overflow,
                MethodTable.Of<OverflowException>(), nameof(OverflowException)),
            RuntimeFailure.DivideByZero => Reserved(ref InterruptErrors.DivideByZero,
                MethodTable.Of<DivideByZeroException>(), nameof(DivideByZeroException)),
            RuntimeFailure.ArrayTypeMismatch => Reserved(ref InterruptErrors.ArrayTypeMismatch,
                MethodTable.Of<ArrayTypeMismatchException>(), nameof(ArrayTypeMismatchException)),
            RuntimeFailure.InvalidCast => Reserved(ref InterruptErrors.InvalidCast,
                MethodTable.Of<InvalidCastException>(), nameof(InvalidCastException)),
            RuntimeFailure.ArgumentOutOfRange => Reserved(ref InterruptErrors.ArgumentOutOfRange,
                MethodTable.Of<ArgumentOutOfRangeException>(), nameof(ArgumentOutOfRangeException)),
            RuntimeFailure.ArgumentNull => Reserved(ref InterruptErrors.ArgumentNull,
                MethodTable.Of<ArgumentNullException>(), nameof(ArgumentNullException)),
            RuntimeFailure.Format => Reserved(ref InterruptErrors.Format,
                MethodTable.Of<FormatException>(), nameof(FormatException)),
            _ => Reserved(ref InterruptErrors.Argument,
                MethodTable.Of<ArgumentException>(), nameof(ArgumentException)),
        };
#endif

        // From ThrowHelpers.Fail (Runtime/Startup.cs). In a handler, never
        // allocate or touch a thread static (scripts/no-alloc relies on
        // this). Throw can only find the interrupt's own marks. With none,
        // or in a fault signal handler, return for FailFast's original line.
        private static void Fail(RuntimeFailure failure, string line)
        {
            if (InHandler())
            {
#if WASM && INTERRUPTS
                if (InterruptSupport.Enabled && HasRecoveryMark(t_innermost))
                    Throw(InterruptException(failure));
#endif
                return;
            }
            Exception exception;
            switch (failure)
            {
                case RuntimeFailure.NullReference: exception = new NullReferenceException(line); break;
                case RuntimeFailure.IndexOutOfRange: exception = new IndexOutOfRangeException(line); break;
                case RuntimeFailure.Overflow: exception = new OverflowException(line); break;
                case RuntimeFailure.DivideByZero: exception = new DivideByZeroException(line); break;
                case RuntimeFailure.ArrayTypeMismatch: exception = new ArrayTypeMismatchException(line); break;
                case RuntimeFailure.InvalidCast: exception = new InvalidCastException(line); break;
                case RuntimeFailure.ArgumentOutOfRange: exception = new ArgumentOutOfRangeException(null, line); break;
                case RuntimeFailure.ArgumentNull: exception = new ArgumentNullException(null, line); break;
                case RuntimeFailure.DataMisaligned: exception = new DataMisalignedException(line); break;
                default: exception = new ArgumentException(line); break;
            }
            throw exception;
        }

        // The innermost mark on this thread or fiber, or null.
        internal static CatchFrame* Innermost => t_innermost;

        // Puts another chain of marks in place and returns the one that was.
        // Each fiber has its own (they're on its own stack): the scheduler
        // (lib/Fibers.cs) swaps on every switch. A static constructor runs
        // with none (ObjectAllocator.RunStaticConstructor).
        private static void* Swap(void* innermost)
        {
            void* previous = t_innermost;
            t_innermost = (CatchFrame*)innermost;
            return previous;
        }
    }
}
