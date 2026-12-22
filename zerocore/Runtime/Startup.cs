#nullable enable annotations
using Internal.Runtime;
using System;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Internal.Runtime.CompilerHelpers
{
    // The compiler's generated entry point calls InitializeCommandLineArgs
    // before Main. That's where static fields get set up.
    internal static unsafe class StartupCodeHelpers
    {
        private const int GCStaticRegionSection = 201;
        private const int ThreadStaticRegionSection = 202;
        private const int ModuleInitializerListSection = 213;

        // The low bits of a static base's address, as the compiler emits it.
        private const nint Uninitialized = 1;
        private const nint HasPreInitializedData = 2;
        private const nint FlagsMask = 3;

        // Main's return value, which Shutdown hands back.
        private static int s_exitCode;

        // The compiler's generated entry point calls these two after Main
        // returns (both or neither must exist): SetLatchedExitCode with Main's
        // int, if it returns one, then Shutdown, whose result is the exit code.
        // Shutdown writes what lib/'s Out still holds, as Environment.Exit does,
        // so a last Console.Write without a newline isn't lost, then runs lib/'s
        // check for work left undone (Environment.s_atMainReturn).
        internal static void SetLatchedExitCode(int exitCode) => s_exitCode = exitCode;

        internal static int Shutdown()
        {
            Environment.WritePendingOutput();
            delegate*<void> atMainReturn = Environment.s_atMainReturn;
            if (atMainReturn != null)
                atMainReturn();
            if (AllocationReport.Enabled)
                AllocationReport.Write();
            return s_exitCode;
        }

#if WASM
        // WebAssembly can't take a data symbol's address from C#, so
        // wasm/runtime.c hands over the module header.
        [RuntimeImport("*", "ZeroGetModuleHeader"), MethodImpl(MethodImplOptions.InternalCall)]
        private static extern ModuleHeader* GetModuleHeader();
#else
        // The linker defines these two symbols around the __modules section,
        // which holds a pointer to each module's header. They're data, declared
        // as functions only to get at their addresses.
        [RuntimeImport("*", "__start___modules"), MethodImpl(MethodImplOptions.InternalCall)]
        private static extern void ModulesStart();

        [RuntimeImport("*", "__stop___modules"), MethodImpl(MethodImplOptions.InternalCall)]
        private static extern void ModulesStop();

        // Not inlined on purpose: the compiler can't know where the linker will
        // put these symbols, and when it sees both addresses in one method it
        // decides the loop between them never runs.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ModuleHeader** ModulesBegin() => (ModuleHeader**)(delegate*<void>)&ModulesStart;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ModuleHeader** ModulesEnd() => (ModuleHeader**)(delegate*<void>)&ModulesStop;
#endif

        private static int s_argc;
        private static byte** s_argv;

        private static void InitializeCommandLineArgs(int argc, byte** argv)
        {
            s_argc = argc;
            s_argv = argv;
#if WASM
            InitializeModule(GetModuleHeader());
#else
            ModuleHeader** end = ModulesEnd();
            for (ModuleHeader** module = ModulesBegin(); module < end; module++)
            {
                if (*module != null)
                    InitializeModule(*module);
            }
            if (ExceptionTrace.Supported)
                ExceptionTrace.Prepare();
#endif
        }

#if !WASM
        // A native library (NativeLib=Shared) has no main: the startup object
        // linked into it (zerocore/native/library-*.S, mac/library.c,
        // win/library.c) calls this when the library loads, to set up static
        // fields as a program's entry point does.
        [RuntimeExport("ZeroInitializeLibrary")]
        private static void InitializeLibrary()
        {
            s_library = true;
            InitializeCommandLineArgs(0, null);
        }

        // Set in a native library: its FailFast trace holds offsets into the
        // library, which the program's link map can't name, so it doesn't go
        // to ZERO_TRACE_FILE (Environment.WriteTrace).
        internal static bool s_library;

        // And this when it unloads (on Windows, not when the process ends):
        // the thread-local keys it made are deleted (ThreadKeys), and the
        // fault handler a Catch.Run set is taken away (Faults), so the
        // process doesn't call into the freed library on its next fault.
        [RuntimeExport("ZeroShutdownLibrary")]
        private static void ShutdownLibrary()
        {
            ThreadKeys.Delete();
            delegate*<void> release = Faults.s_release;
            if (release != null)
                release();
        }
#endif

        // What the compiler calls instead on Windows, where .NET's arguments
        // are UTF-16. win/start.c's entry point converts them to UTF-8 before
        // calling Main, so they arrive as on Linux under another type.
        private static void InitializeCommandLineArgsW(int argc, char** argv)
            => InitializeCommandLineArgs(argc, (byte**)argv);

        // For Main(string[] args) and top-level statements: the arguments after
        // the program's name, converted from UTF-8.
        private static string[] GetMainMethodArguments() => Arguments(1);

        internal static string[] Arguments(int skip)
        {
            int count = s_argc > skip ? s_argc - skip : 0;
            string[] args = new string[count];
            for (int i = 0; i < count; i++)
                args[i] = FromUtf8(s_argv[i + skip]);
            return args;
        }

        private static string FromUtf8(byte* text)
        {
            // First pass counts UTF-16 units, second pass writes them.
            int length = DecodeUtf8(text, ref Unsafe.As<byte, char>(ref *text), write: false);
            string result = string.Allocate(length);
            DecodeUtf8(text, ref result.FirstChar, write: true);
            return result;
        }

        private static int DecodeUtf8(byte* text, ref char output, bool write)
        {
            int length = 0;
            while (*text != 0)
            {
                uint lead = *text++;
                int extra = lead < 0x80 ? 0 : lead < 0xC0 ? -1 : lead < 0xE0 ? 1 : lead < 0xF0 ? 2 : lead < 0xF8 ? 3 : -1;
                uint value = extra <= 0 ? lead : lead & (0x3Fu >> extra);
                bool valid = extra >= 0;
                for (int i = 0; i < extra && valid; i++)
                {
                    if ((*text & 0xC0) != 0x80)
                        valid = false; // cut short: the next byte starts a new character
                    else
                        value = (value << 6) | (*text++ & 0x3Fu);
                }
                if (!valid || value > 0x10FFFF || (value >= 0xD800 && value < 0xE000))
                    value = 0xFFFD; // the replacement character

                if (value < 0x10000)
                {
                    if (write)
                        Unsafe.Add(ref output, length) = (char)value;
                    length++;
                }
                else
                {
                    if (write)
                    {
                        value -= 0x10000;
                        Unsafe.Add(ref output, length) = (char)(0xD800 + (value >> 10));
                        Unsafe.Add(ref output, length + 1) = (char)(0xDC00 + (value & 0x3FF));
                    }
                    length += 2;
                }
            }
            return length;
        }

        private struct ModuleHeader
        {
            public uint Signature;
            public ushort MajorVersion;
            public ushort MinorVersion;
            public uint Flags;
            public ushort NumberOfSections;
            public byte EntrySize;
            public byte EntryType;
        }

        private struct ModuleSection
        {
            public int Id;
            public int Flags;
            public byte* Start;
            public byte* End;
        }

        private static void InitializeModule(ModuleHeader* header)
        {
            // A pointer walk, not an index: on a 6502 an index into these
            // 16-byte entries is 32-bit arithmetic, several hundred bytes of it.
            ModuleSection* section = (ModuleSection*)(header + 1);
            ModuleSection* end = section + header->NumberOfSections;
            for (; section < end; section++)
            {
                if (section->Id == ThreadStaticRegionSection && ThreadStatics.s_region == null)
                {
                    ThreadStatics.s_region = (MethodTable**)section->Start;
                    ThreadStatics.s_count = (int)((section->End - section->Start) / sizeof(nint));
                }
#if !C64 && !NO_MODULE_INITIALIZERS
                if (section->Id == ModuleInitializerListSection)
                {
                    s_initializers = section->Start;
                    s_initializersEnd = section->End;
                }
#endif
                if (section->Id == GCStaticRegionSection)
                {
                    InitializeStatics(section->Start, section->End);
                    if (s_regionStart == null)
                    {
                        s_regionStart = section->Start;
                        s_regionEnd = section->End;
                    }
                }
            }
        }

        // The [ModuleInitializer] methods, in the order the compiler worked
        // out (a module's after those of the modules it uses): its entry point
        // calls RunModuleInitializers after InitializeCommandLineArgs, before
        // Main. A program without any has an empty list, and the loop doesn't
        // run. Not in the builds of zerocore for the C64, the Commander X16 and
        // the microcontrollers (C64 or NO_MODULE_INITIALIZERS; the SDK's X16 and
        // microcontroller targets share the C64's): the loop and its call
        // through a function pointer cost every program, used or not, about 400
        // bytes on the 6502 and 270 bytes of flash on a Cortex-M; without the
        // method, the compiler calls nothing.
#if !C64 && !NO_MODULE_INITIALIZERS
        private static byte* s_initializers;
        private static byte* s_initializersEnd;

        private static void RunModuleInitializers()
        {
            bool relative = MethodTable.SupportsRelativePointers;
            for (byte* entry = s_initializers; entry < s_initializersEnd; entry += relative ? sizeof(int) : sizeof(nint))
            {
                delegate*<void> initializer = relative ? (delegate*<void>)ReadRelative(entry) : *(delegate*<void>*)entry;
                initializer();
            }
        }
#endif

        // The GC static region, kept for StaticsReferInto. A bflat program is
        // one module, so it has one.
        private static byte* s_regionStart;
        private static byte* s_regionEnd;

        // Whether any static field holds a reference to an object in
        // [start, end). Lib's arena uses it, with debug checks on, to catch a
        // static field left pointing into memory about to be freed. It reads
        // every word of every static base, so a non-reference field whose
        // value happens to be such an address counts too; static bases hold
        // little else.
        internal static bool StaticsReferInto(byte* start, byte* end)
        {
            bool relative = MethodTable.SupportsRelativePointers;
            for (byte* entry = s_regionStart; entry < s_regionEnd; entry += relative ? sizeof(int) : sizeof(nint))
            {
                nint* slot = relative ? (nint*)ReadRelative(entry) : *(nint**)entry;
                byte* statics = (byte*)*slot;
                if (((nint)statics & FlagsMask) != 0)
                    continue; // never initialized
                nuint size = (*(MethodTable**)statics)->BaseSize;
                for (nuint offset = (nuint)sizeof(nint); offset + (nuint)sizeof(nint) <= size; offset += (nuint)sizeof(nint))
                {
                    byte* value = *(byte**)(statics + offset);
                    if (value >= start && value < end)
                        return true;
                }
            }
            return false;
        }

        // Static fields that hold object references live in one object per type
        // (its "GC static base"), which the garbage collector would normally
        // allocate. The region lists a slot for each; a slot starts out holding
        // the base's method table, tagged Uninitialized, and ends up holding the
        // object, which is what compiled code reads.
        private static void InitializeStatics(byte* region, byte* regionEnd)
        {
            bool relative = MethodTable.SupportsRelativePointers;
            for (byte* entry = region; entry < regionEnd; entry += relative ? sizeof(int) : sizeof(nint))
            {
                nint* slot = relative ? (nint*)ReadRelative(entry) : *(nint**)entry;
                nint value = relative ? (nint)ReadRelative(slot) : *slot;
                if ((value & Uninitialized) == 0)
                    continue;

                MethodTable* type = (MethodTable*)(value & ~FlagsMask);
                object statics = RuntimeExports.RhpNewFast(type);
                if ((value & HasPreInitializedData) != 0)
                {
                    // Fields the compiler evaluated at build time (string
                    // literals, for instance): copy them over the new object.
                    byte* source = relative ? ReadRelative((int*)slot + 1) : (byte*)slot[1];
                    byte* target = (byte*)Unsafe.AsPointer(ref Unsafe.As<RawData>(statics).Data);
                    byte* targetEnd = target + ((nint)type->BaseSize - 2 * sizeof(nint));
                    while (target < targetEnd)
                        *target++ = *source++;
                }
                *slot = Unsafe.As<object, nint>(ref statics);
            }
        }

        private static byte* ReadRelative(void* address) => (byte*)address + *(int*)address;
    }

    // What compiled code calls to turn a type, method or field named in the
    // source (typeof, an array initializer's data) into a handle: the handle is
    // the address the compiler passes.
    internal static unsafe class LdTokenHelpers
    {
        // typeof(T): the compiler skips the handle and asks for the Type itself.
        private static Type GetRuntimeType(MethodTable* type) => Type.Of(type);

        private static RuntimeTypeHandle GetRuntimeTypeHandle(MethodTable* type)
        {
            RuntimeTypeHandle handle;
            *(nint*)&handle = (nint)type;
            return handle;
        }

        private static RuntimeMethodHandle GetRuntimeMethodHandle(nint signature)
        {
            RuntimeMethodHandle handle;
            *(nint*)&handle = signature;
            return handle;
        }

        private static RuntimeFieldHandle GetRuntimeFieldHandle(nint signature)
        {
            RuntimeFieldHandle handle;
            *(nint*)&handle = signature;
            return handle;
        }
    }

    // The exceptions the runtime's own checks throw, and the library's.
    internal enum RuntimeFailure
    {
        NullReference,
        IndexOutOfRange,
        Overflow,
        DivideByZero,
        ArrayTypeMismatch,
        InvalidCast,
        ArgumentOutOfRange,
        ArgumentNull,
        Argument,
        DataMisaligned,
        Format, // only from interrupt handlers: elsewhere the caller makes the exception itself
    }

    // What compiled code calls where .NET throws: an index past an array's
    // end, a null check, `checked` arithmetic, an integer division by zero.
    internal static unsafe class ThrowHelpers
    {
        private static void ThrowNullReferenceException()
            => Fail(RuntimeFailure.NullReference, "NullReferenceException");
        private static void ThrowIndexOutOfRangeException()
            => Fail(RuntimeFailure.IndexOutOfRange, "IndexOutOfRangeException");
        internal static void ThrowOverflowException()
            => Fail(RuntimeFailure.Overflow, "OverflowException");
        private static void ThrowDivideByZeroException()
            => Fail(RuntimeFailure.DivideByZero, "DivideByZeroException");
        private static void ThrowArrayTypeMismatchException()
            => Fail(RuntimeFailure.ArrayTypeMismatch, "ArrayTypeMismatchException");

        // Throws the exception .NET throws for the failure, so a Catch.Run
        // around gets it; with none, the program ends with line. line is
        // also the exception's message ("IndexOutOfRangeException", "Span:
        // slice out of range"), not .NET's wording: a small machine has no
        // room for .NET's messages in every program that can catch.
        //
        // The exception is made by the first Catch.Run's pointer
        // (Runtime/Catch.cs), not here: ILC's scanner doesn't look into the
        // helpers compiled code calls, so a type made only in them would be
        // one it never saw made, and the build stops. Without a Catch.Run
        // nothing could catch the throw, so nothing is made, and a program
        // that never throws has none of the code for throwing.
        [System.Diagnostics.CodeAnalysis.DoesNotReturn]
        internal static void Fail(RuntimeFailure failure, string line)
        {
            delegate*<RuntimeFailure, string, void> thrower = CatchFrames.s_fail;
            if (thrower != null)
                thrower(failure, line);
            Environment.FailFast(line);
            while (true) { } // so the compiler knows Fail never returns, as FailFast
        }

        private static void ThrowInvalidProgramException() => Environment.FailFast("InvalidProgramException");
        // No ThrowInvalidProgramExceptionWithArgument, on purpose: for a method
        // whose IL it can't compile, ILC would compile a call of it in its place,
        // and the program would fail only when the method runs. Without it the
        // build stops, and the SDK explains ILC's message (ZERO015).
        private static void ThrowPlatformNotSupportedException() => Environment.FailFast("PlatformNotSupportedException");
        private static void ThrowArgumentException() => Environment.FailFast("ArgumentException");
        // .NET's message: a Catch.Run sees it as the exception's Message.
        private static void ThrowArgumentOutOfRangeException()
            => Fail(RuntimeFailure.ArgumentOutOfRange, "Specified argument was out of the range of valid values.");
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ThrowDataMisalignedException()
            => Fail(RuntimeFailure.DataMisaligned, DataMisalignedException.DefaultMessage);
    }
}

namespace System.Runtime.CompilerServices
{
    // Compiled code calls these before touching the static fields of a type
    // whose static constructor hasn't run yet.
    internal static unsafe class ClassConstructorRunner
    {
        private static object CheckStaticClassConstructionReturnGCStaticBase(ref StaticClassConstructionContext context, object gcStaticBase)
        {
            CheckStaticClassConstruction(ref context);
            return gcStaticBase;
        }

        private static nint CheckStaticClassConstructionReturnNonGCStaticBase(ref StaticClassConstructionContext context, nint nonGcStaticBase)
        {
            CheckStaticClassConstruction(ref context);
            return nonGcStaticBase;
        }

        // For a type with [ThreadStatic] fields: this thread's storage for
        // them, once the type's static constructor has run.
        private static object CheckStaticClassConstructionReturnThreadStaticBase(void* module, int typeTlsIndex, StaticClassConstructionContext* context)
        {
            object threadStaticBase = ThreadStatics.GetThreadStaticBaseForType(module, typeTlsIndex);
            CheckStaticClassConstruction(ref *context);
            return threadStaticBase;
        }

        // The fast path: the constructor has run (its address is zero).
        private static void CheckStaticClassConstruction(ref StaticClassConstructionContext context)
        {
            if (Volatile.Read(ref context.cctorMethodAddress) != 0)
                RunOrWait((StaticClassConstructionContext*)Unsafe.AsPointer(ref context));
        }

#if WASM && INTERRUPTS
        // The microcontrollers: one thread, but interrupt handlers written in
        // C# can come between any two instructions and touch the same type.
        // Read the address, then clear it, and a handler coming in between
        // ran the constructor and cleared it first: the code it interrupted
        // then called address 0. Or a handler coming while the constructor
        // ran saw it cleared and used the statics half set. So the address
        // is taken in one exchange, and, once the program has a C# handler,
        // the constructor runs with this core's interrupts held off
        // (zero_cctor_begin, arm/bare-metal.c): it is over before any
        // handler looks. Nested constructors nest the hold. Before the
        // first handler there is nothing to hold off, so a program without
        // handlers runs constructors as any one-thread target does.
        //
        // The RP2350 has a second core (lib/Multicore.cs), which holding
        // interrupts off doesn't stop. While a constructor runs, the address
        // holds which core runs it (1 + its number, never a code address):
        // the other core waits until it's over, instead of going on to
        // statics still unset; the same core goes on, as .NET lets a
        // constructor use its own type's statics. Each core notes the
        // constructor it waits for: two cores each in a constructor needing
        // the other's would wait forever, so, as in .NET, a core goes on
        // when the other waits for one it runs, and sees those statics as
        // they are so far.
        //
        // The allocator setting is one for the whole chip (bare-metal.c's
        // pthread keys), core 0's: a constructor on core 1 runs without
        // clearing and restoring it under core 0. (Core 1 may not allocate.)
        //
        // A program's first Fiber.Spawn switches to RunOrWaitWithFibers
        // (FiberExecution.Install), which tells fibers apart: a program
        // without fibers doesn't carry it (about 1 KB on the Uno R4).
        [System.Runtime.InteropServices.DllImport("*"), System.Runtime.InteropServices.SuppressGCTransition]
        private static extern uint zero_cctor_begin();

        [System.Runtime.InteropServices.DllImport("*"), System.Runtime.InteropServices.SuppressGCTransition]
        private static extern void zero_cctor_end(uint saved);

        // The constructor each core waits for (its context), or 0.
        private struct Awaited { public nint Core0, Core1; }
        private static Awaited s_awaits;


        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunOrWait(StaticClassConstructionContext* context)
        {
            FiberExecution.Hooks? fibers = FiberExecution.s_hooks;
            if (fibers != null)
            {
                fibers.RunConstructor(context);
                return;
            }
            uint saved = zero_cctor_begin();
            int core = Platform.zero_core_number();
            nint mine = 1 + core;
            ref nint awaits = ref Unsafe.Add(ref s_awaits.Core0, core);
            while (true)
            {
                nint seen = Volatile.Read(ref context->cctorMethodAddress);
                if (seen == 0 || seen == mine)
                    break;   // run, or running on this core
                // Generic constructors can have bit 31 set (a fat function
                // pointer). Only 1 and 2 are core markers.
                if ((nuint)seen <= 2)
                {
                    // Running on the other core: wait, unless it waits for
                    // a constructor this core runs. The exchange orders the
                    // note before the read of the other's.
                    Interlocked.Exchange(ref awaits, (nint)context);
                    nint theirs = Volatile.Read(ref Unsafe.Add(ref s_awaits.Core0, 1 - core));
                    if (theirs != 0 && Volatile.Read(ref ((StaticClassConstructionContext*)theirs)->cctorMethodAddress) == mine)
                        break;
                    continue;
                }
                if (Interlocked.CompareExchange(ref context->cctorMethodAddress, mine, seen) == seen)
                {
                    ObjectAllocator.RunStaticConstructor(seen, keepSetting: core != 0);
                    Volatile.Write(ref context->cctorMethodAddress, 0);
                    break;
                }
            }
            Volatile.Write(ref awaits, 0);
            zero_cctor_end(saved);
        }


        // With fibers: once C# handlers are installed, a constructor runs
        // with its core's interrupts held off, as without. The mask belongs
        // to each fiber (Fiber's switches keep it: FiberExecution.
        // HoldInterrupts), so a constructor that yields or sleeps holds them
        // off only while its own fiber runs, and each call puts back the
        // mask it found. Each core's slots tell its code outside the fibers,
        // and an interrupt handler, apart from the fibers.
        private struct CoreState
        {
            public nint WaitingFor;
            public nint InterruptWait;
        }

        private static CoreState s_core0, s_core1;

        // FiberExecution.Hooks.RunConstructor: virtual, so that this code is
        // only in a program that both runs static constructors and has fibers.
        internal static void RunOrWaitWithFibers(StaticClassConstructionContext* context)
        {
            bool inInterrupt = FiberExecution.InInterrupt();
            nint* fiber = FiberExecution.Current(inInterrupt);
            uint saved = zero_cctor_begin();
            bool secondCore = Platform.zero_core_number() != 0;
            ref CoreState core = ref (secondCore ? ref s_core1 : ref s_core0);
            ref nint wait = ref (inInterrupt ? ref core.InterruptWait : ref core.WaitingFor);
            Initialize(context, fiber, fiber != null ? fiber : (nint*)Unsafe.AsPointer(ref wait), secondCore);
            zero_cctor_end(saved);
        }
#elif WASM
        // One thread (WebAssembly, DOS, the C64): without fibers, the
        // constructor runs now. It's marked as run first, so that its own
        // uses of the type's statics go on, as in .NET, instead of starting
        // it again. A program's first Fiber.Spawn switches to
        // RunOrWaitWithFibers (FiberExecution.Install), which lets a fiber
        // wait for a constructor another fiber is running: a program without
        // fibers doesn't carry it (1.1 to 1.6 KB on a C64).
        private static nint s_threadWait;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunOrWait(StaticClassConstructionContext* context)
        {
#if !WASI
            // The WASI host has one stack. Even an unreachable fiber hook
            // here would require a stack switch at link time.
            FiberExecution.Hooks? fibers = FiberExecution.s_hooks;
            if (fibers != null)
            {
                fibers.RunConstructor(context);
                return;
            }
#endif
            nint constructor = context->cctorMethodAddress;
            context->cctorMethodAddress = 0;
            ObjectAllocator.RunStaticConstructor(constructor);
        }


        // Initialize's work for one thread, without its lock or thread
        // owners, which a 6502 pays for in code: the constructor's runner
        // goes on its stack's list; another fiber waits, yielding, until
        // it's over; the same fiber (recursion), one in a cycle of
        // constructors, or one that the code outside the fibers runs while
        // it runs the constructor goes on with the statics as they are so
        // far. Code outside the fibers can't wait for a fiber's: it would
        // never go on, so the program stops instead of hanging.
        // FiberExecution.Hooks.RunConstructor: virtual, so that this code is
        // only in a program that both runs static constructors and has fibers.
        internal static void RunOrWaitWithFibers(StaticClassConstructionContext* context)
        {
            nint* fiber = FiberExecution.Current(false);
            nint* outside = (nint*)Unsafe.AsPointer(ref s_threadWait);
            nint* me = fiber != null ? fiber : outside;
            nint constructor;
            while ((constructor = context->cctorMethodAddress) != 0)
            {
                Running* entry = Find(context);
                if (entry == null)
                {
                    Running running;
                    running.Context = context;
                    running.Owner = me;
                    running.Next = s_running;
                    s_running = &running;
                    ObjectAllocator.RunStaticConstructor(constructor);
                    if (s_running == &running)
                    {
                        s_running = running.Next;
                    }
                    else
                    {
                        Running* previous = s_running;
                        while (previous->Next != &running)
                            previous = previous->Next;
                        previous->Next = running.Next;
                    }
                    context->cctorMethodAddress = 0;
                    return;
                }
                // The same thread's code goes on, as in .NET: recursion, and
                // fibers that the code outside them, running the constructor,
                // runs (Fiber.Run, Task.Wait).
                if (entry->Owner == me || entry->Owner == outside || WaitsFor(entry->Owner, me))
                    return;
                if (me == outside)
                    Environment.FailFast("Static constructor: the initializer is suspended on this thread.");
                *me = (nint)context;
                FiberExecution.Wait();
                *me = 0;
            }
        }
#else
        // Threads: the first thread or fiber to get here runs the
        // constructor; the others wait until it has finished (a thread
        // yielding the processor, a fiber yielding to the other fibers).
        // Only recursion by the same owner, or a cycle in the constructor
        // dependency graph, gets the in-progress statics, as in .NET.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunOrWait(StaticClassConstructionContext* context)
        {
            nint* fiber = FiberExecution.Current(false);
            Initialize(context, fiber, fiber != null ? fiber : ObjectAllocator.ThreadWaitSlot());
        }
#endif

        // The running list points to entries on the constructors' stacks.
        // Its lock isn't held while invoking a constructor or waiting.
        private struct Running
        {
            public StaticClassConstructionContext* Context;
            public nint* Owner;
            public nint Thread;
            public bool Fiber;
            public Running* Next;
        }

        private static Running* s_running;

#if !WASM || INTERRUPTS
        private static int s_lock;

        private static void Lock()
        {
            while (Interlocked.CompareExchange(ref s_lock, 1, 0) != 0)
            {
                // another thread is looking at the list
            }
        }

        private static void Unlock() => Volatile.Write(ref s_lock, 0);
#else
        private static void Lock() { }
        private static void Unlock() { }
#endif

        private static Running* Find(StaticClassConstructionContext* context)
        {
            for (Running* entry = s_running; entry != null; entry = entry->Next)
            {
                if (entry->Context == context)
                    return entry;
            }
            return null;
        }

        // Whether owner is waiting, directly or through other owners, for a
        // constructor that me is running: waiting for it would never end.
        private static bool WaitsFor(nint* owner, nint* me)
        {
            for (int step = 0; step < 64; step++)
            {
                StaticClassConstructionContext* awaited = (StaticClassConstructionContext*)*owner;
                Running* entry = awaited == null ? null : Find(awaited);
                if (entry == null)
                    return false;
                if (entry->Owner == me)
                    return true;
                owner = entry->Owner;
            }
            return false;
        }



#if !WASM || INTERRUPTS
        private static void Initialize(StaticClassConstructionContext* context, nint* fiber, nint* me, bool keepSetting = false)
        {
            nint thread = FiberExecution.ThreadOwner();
            Lock();
            nint constructor = context->cctorMethodAddress;
            if (constructor == 0)
            {
                Unlock();
                return;
            }
#if WASM && INTERRUPTS
            // Started before the first Fiber.Spawn, by RunOrWait's own code,
            // which keeps 1 + its core's number there while it runs: as
            // there, the same core goes on, the other waits.
            if ((nuint)constructor <= 2)
            {
                Unlock();
                if (constructor != 1 + Platform.zero_core_number())
                {
                    while (Volatile.Read(ref context->cctorMethodAddress) != 0)
                    {
                    }
                }
                return;
            }
#endif

            Running* entry = Find(context);
            if (entry == null)
            {
                Running running;
                running.Context = context;
                running.Owner = me;
                running.Thread = thread;
                running.Fiber = fiber != null;
                running.Next = s_running;
                s_running = &running;
                Unlock();

                ObjectAllocator.RunStaticConstructor(constructor, keepSetting);

                Lock();
                if (s_running == &running)
                    s_running = running.Next;
                else
                {
                    Running* previous = s_running;
                    while (previous->Next != &running)
                        previous = previous->Next;
                    previous->Next = running.Next;
                }
                Volatile.Write(ref context->cctorMethodAddress, 0);
                Unlock();
                return;
            }

            // .NET's same-thread rule: the thread's own code goes on with the
            // statics as they are so far. That covers the fibers and handlers
            // of the thread (or core) whose code outside the fibers runs the
            // constructor: it runs them itself (Fiber.Run, Task.Wait).
            if (entry->Owner == me || (entry->Thread == thread && !entry->Fiber))
            {
                Unlock();
                return;
            }
            // A constructor suspended in a fiber can't go on until this
            // thread's code outside the fibers (or a handler) returns to the
            // scheduler: waiting would never end.
            if (entry->Thread == thread && fiber == null)
            {
                Unlock();
                Environment.FailFast("Static constructor: the initializer is suspended on this thread.");
            }
            if (WaitsFor(entry->Owner, me))
            {
                Unlock();
                return;
            }

            *me = (nint)context;
            Unlock();
            while (Volatile.Read(ref context->cctorMethodAddress) != 0)
            {
                if (fiber != null)
                    FiberExecution.Wait();
#if !WASM
                else
                    Platform.sched_yield();
#endif
            }
            Lock();
            *me = 0;
            Unlock();
        }
#endif
    }

    // The address of a type's static constructor; zero once it has run.
    public struct StaticClassConstructionContext
    {
        public nint cctorMethodAddress;
    }
}
