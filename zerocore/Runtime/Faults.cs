// Hardware faults in C# code, made into exceptions a Catch.Run catches.
//
// On Linux, macOS, Android and Windows the compiler checks no reference for
// null: it lets the processor fault on the access, as .NET does, and .NET's
// runtime turns the fault into a NullReferenceException. On x64 an integer
// division by zero, or of MinValue by -1, is a fault too. With nothing to
// turn them into exceptions, each would end the program with a signal, even
// inside a Catch.Run. (The bitcode targets check in code, and the checks
// throw through ThrowHelpers.Fail; arm64 checks divisions in code too.)
//
//     the compiled code             with this handler
//     -----------------             -----------------
//     ldr w0, [x1, #8]  ; x1 null   the system calls OnFault
//         |                         pc  := NullFault, as if called from
//         v                                the faulting instruction
//     SIGSEGV, program ends         NullFault -> ThrowHelpers.Fail
//                                   -> the innermost Catch.Run
//
// The first Catch.Run sets the handler (CatchFrames.Run): a program without
// one has none of this. It acts only on a fault in this program's (or this
// library's) compiled C# code, between ZeroManagedCode's bounds, and for a
// memory access only at an address below 64 KB, where a field or an element
// of a null reference is: the compiler checks a reference itself before an
// access further away. Anything else goes on to the handler there was before:
// an arena's guard pages (lib/ArenaGuard.cs), another library's (a process can
// hold several zero libraries, each with its own handler and code), the host
// program's, or the system's, which ends the program.
//
// One kind of fault in C code is taken too: in a C function that compiled
// C# code called and that hasn't called anything yet. The compiler copies a
// big struct with a call of memmove, with no check of its own, so a null
// reference's struct faults there; so does a P/Invoke handed a null pointer
// it reads. The return address then still points back into the C# code: in
// the link register on arm64, on top of the stack on x64. On Windows, where
// this handler runs before any __try, a function with an exception handler
// of its own is left to it. The address is
// below 64 KB, or between a first or second argument below 64 KB and that
// plus the third, as memmove's, memcpy's and memset's are (Windows' memcpy
// copies a big block's end first). The thread throws as if the call
// instruction had faulted. A C function that has called
// another (which may have taken a lock) is past that point, and a fault in it
// stays fatal, as do faults in the host's code: a jump over C frames could
// leave a lock taken.
//
// The handler doesn't jump: it makes the faulting thread call NullFault (or
// DivideFault, OverflowFault) and returns, so the system puts back what it
// saved for the signal (the signal mask among them) before the throw. The
// call is made as the processor would: the return address is the faulting
// instruction's, on the stack on x64 and in the link register on arm64, so a
// FailFast trace starts at the method that faulted. Without a Catch.Run on
// the thread, ThrowHelpers.Fail ends the program with "NullReferenceException"
// and the trace, instead of a signal and nothing else.
//
// Only a fault the processor made is taken: not a SIGSEGV sent with kill
// (except on macOS, which reports it as a fault at address 0), nor one Linux
// reports for a noncanonical address (a wild pointer on x64).
//
// A native library (NativeLib=Shared) takes its handler away when it unloads
// (ZeroShutdownLibrary), so that the process doesn't call into freed code
// afterwards. Windows keeps its handlers in a list, and any can go. On Linux
// and macOS each handler calls the one set before it, so a library can take
// its own away only while it's the last one set: a handler set after it (a
// second zero library's) would go on calling into freed code. Unload such
// libraries in the reverse of the order they first ran a Catch.Run in.

using Internal.Runtime.CompilerHelpers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace System.Runtime
{
#if !WASM
    internal static unsafe class Faults
    {
        // Set by Catch, read by the handler: no static constructor, so nothing
        // runs on the handler's first read. s_set: 0 before the first Catch,
        // 1 while one thread sets the handler, 2 once it's set (or there's
        // nothing to set).
        private static int s_set;
        private static nuint s_codeStart, s_codeEnd;
        private static int s_system;

        // A fault at an address below this is a null reference's. Windows
        // and Linux map nothing there, nor does macOS (its first 4 GB).
        private const nuint NullArea = 64 * 1024;

        // Called by ZeroShutdownLibrary when it isn't null.
        internal static delegate*<void> s_release;

        // The bounds of the compiled C# code (the __managedcode section; on
        // Windows .managedcode, merged into .text). native/*.S, win/runtime.c
        // and efi/runtime.c (none) define it.
        [DllImport("*"), SuppressGCTransition]
        private static extern void ZeroManagedCode(nuint* start, nuint* end);

        // Sets the handler, once per program or library. From the first
        // Catch.Run of each thread that gets there before s_throw is set,
        // which CatchFrames.Run sets only after this returns: a thread that
        // finds the handler being set waits until it is, so that no Catch.Run
        // runs its callback without it.
        internal static void Catch()
        {
            if (Threading.Interlocked.CompareExchange(ref s_set, 1, 0) != 0)
            {
                while (Threading.Volatile.Read(ref s_set) != 2)
                {
                }
                return;
            }
            Set();
            Threading.Volatile.Write(ref s_set, 2);
        }

        private static void Set()
        {
            int system = Platform.ZeroSystem();
            nuint start, end;
            ZeroManagedCode(&start, &end);
            if (start == 0 || end <= start)
                return;
            s_codeStart = start;
            s_codeEnd = end;
            s_system = system;
#if LLP64
            if (system != OperatingSystem.Windows)
                return; // UEFI: no handlers, and memory at 0 that reads
            s_filter = ZeroAddFaultFilter((delegate* unmanaged<void*, int>)&OnException);
            if (s_filter != null)
                s_release = &RemoveFilter;
#else
            if (system != OperatingSystem.LinuxX64 && system != OperatingSystem.LinuxArm64
                && system != OperatingSystem.MacOS && system != OperatingSystem.Android)
                return;
            SetSignalHandlers();
#endif
        }

        // What the faulting thread is made to call.
        private static void NullFault()
            => ThrowHelpers.Fail(RuntimeFailure.NullReference, "NullReferenceException");

        private static void DivideFault()
            => ThrowHelpers.Fail(RuntimeFailure.DivideByZero, "DivideByZeroException");

        private static void OverflowFault()
            => ThrowHelpers.Fail(RuntimeFailure.Overflow, "OverflowException");

        private static bool InCode(nuint pc) => pc >= s_codeStart && pc < s_codeEnd;

        // Whether a fault outside the C# code is in a C function the C# code
        // called that hasn't called anything yet: the return address, in lr
        // on arm64 and on top of the stack on x64, is in the C# code, just
        // after a call instruction (arm64: bl or blr; x64: CallEndsAt). The
        // caller then makes the thread call NullFault as that call would
        // have, on the same stack: pc is the thrower, the return address
        // stays.
        private static bool IsCalledFunctionFault(bool x64, nuint* sp, nuint* lr, nuint address,
            nuint first, nuint second, nuint third)
        {
            if (address >= NullArea && !Within(first, third, address) && !Within(second, third, address))
                return false;
            if (x64)
            {
                nuint back = *(nuint*)*sp;
                return InCode(back) && CallEndsAt((byte*)back);
            }
            if (!InCode(*lr))
                return false;
            uint instruction = *(uint*)(*lr - 4);
            return (instruction & 0xFC000000u) == 0x94000000u      // bl
                || (instruction & 0xFFFFFC1Fu) == 0xD63F0000u;     // blr
        }

        // Whether an x64 call instruction ends just before after: call rel32
        // (E8), or a call through a register or memory (FF /2, a REX prefix
        // before it or not), in any of its lengths: [rip + disp32] as Windows
        // calls an import, [reg], [reg + disp], with or without an index.
        private static bool CallEndsAt(byte* after)
        {
            if (after[-5] == 0xE8)
                return true;
            for (int length = 2; length <= 8; length++)
            {
                byte* p = after - length;
                if (*p >= 0x40 && *p <= 0x4F)
                    p++;
                if (p[0] != 0xFF || ((p[1] >> 3) & 7) != 2)
                    continue;
                int mod = p[1] >> 6, rm = p[1] & 7;
                byte* end = p + 2;
                if (mod != 3)
                {
                    if (rm == 4)
                    {
                        int sib = *end++;
                        if (mod == 0 && (sib & 7) == 5)
                            end += 4;
                    }
                    else if (mod == 0 && rm == 5)
                    {
                        end += 4;
                    }
                    if (mod == 1)
                        end += 1;
                    else if (mod == 2)
                        end += 4;
                }
                if (end == after)
                    return true;
            }
            return false;
        }

        // Whether address is in the length bytes from a pointer near null.
        private static bool Within(nuint pointer, nuint length, nuint address)
            => pointer < NullArea && address >= pointer && address - pointer < length;

        // On x64, a division's fault is the same for a zero divisor and for
        // MinValue / -1 (Linux's SIGFPE says FPE_INTDIV for both, and Wine
        // says divide by zero where Windows says overflow), so the
        // instruction tells: an idiv (F7 /7) of MinValue by -1 is .NET's
        // OverflowException, anything else its DivideByZeroException. regs
        // gives the address of the saved register numbered as the
        // instruction numbers it (rax 0, rcx 1, ..., r15 15).
        private static delegate*<void> DivisionFault(byte* pc, nuint* regs, byte* map)
        {
            byte* p = pc;
            int rex = 0;
            if (*p >= 0x40 && *p <= 0x4F)
                rex = *p++;
            if (p[0] != 0xF7 || ((p[1] >> 3) & 7) != 7)
                return &DivideFault;
            bool wide = (rex & 8) != 0;
            long dividend = (long)regs[map[0]];
            if (wide ? dividend != long.MinValue : (int)dividend != int.MinValue)
                return &DivideFault;
            int modrm = p[1], mod = modrm >> 6, rm = modrm & 7;
            byte* next = p + 2;
            long divisor;
            if (mod == 3)
            {
                divisor = (long)regs[map[rm | (rex & 1) << 3]];
            }
            else
            {
                nuint address;
                if (rm == 4)
                {
                    int sib = *next++;
                    int index = ((sib >> 3) & 7) | (rex & 2) << 2;
                    int baseReg = (sib & 7) | (rex & 1) << 3;
                    address = index == 4 ? 0 : regs[map[index]] << (sib >> 6);
                    if ((sib & 7) == 5 && mod == 0)
                    {
                        address += (nuint)(nint)(*(int*)next);
                        next += 4;
                    }
                    else
                    {
                        address += regs[map[baseReg]];
                    }
                }
                else if (rm == 5 && mod == 0)
                {
                    // [rip + disp32]: from the end of the instruction.
                    address = (nuint)(next + 4) + (nuint)(nint)(*(int*)next);
                    next += 4;
                }
                else
                {
                    address = regs[map[rm | (rex & 1) << 3]];
                }
                if (mod == 1)
                    address += (nuint)(nint)(sbyte)*next;
                else if (mod == 2)
                    address += (nuint)(nint)(*(int*)next);
                // The instruction read it before it faulted.
                divisor = wide ? *(long*)address : *(int*)address;
            }
            return (wide ? divisor == -1 : (int)divisor == -1) ? &OverflowFault : &DivideFault;
        }

        // Makes the thread call thrower, from pc, as a call instruction at pc
        // would have: on x64 the return address goes on the stack, which
        // must then be 16-byte aligned plus 8, as at the start of a function.
        // A method faults with its stack aligned, after its prologue, or
        // aligned plus 8, before; in that case pc goes twice.
        private static void CallFromX64(nuint* sp, nuint* pc, delegate*<void> thrower)
        {
            nuint top = *sp - 8;
            if ((top & 15) != 8)
            {
                *(nuint*)top = *pc;
                top -= 8;
            }
            *(nuint*)top = *pc;
            *sp = top;
            *pc = (nuint)thrower;
        }

        private static void CallFromArm64(nuint* lr, nuint* pc, delegate*<void> thrower)
        {
            *lr = *pc;
            *pc = (nuint)thrower;
        }

#if LLP64
        // ---- Windows: a vectored exception handler ----------------------

        // AddVectoredExceptionHandler, first in line, and its removal:
        // win/runtime.c's (efi/runtime.c's add none).
        [DllImport("*"), SuppressGCTransition]
        private static extern void* ZeroAddFaultFilter(delegate* unmanaged<void*, int> filter);

        [DllImport("*"), SuppressGCTransition]
        private static extern void ZeroRemoveFaultFilter(void* filter);

        // Whether this thread is inside a fault filter: win/runtime.c's, the
        // one lib/ArenaGuard.cs sets through sigaction, or this file's
        // (ZeroAddFaultFilter calls it between the two). efi/runtime.c's
        // says no.
        [DllImport("*"), SuppressGCTransition]
        private static extern int ZeroInFaultHandler();

        // For CatchFrames.Fail: see there.
        internal static bool InHandler() => ZeroInFaultHandler() != 0;

        // Whether the function at pc has an exception handler of its own
        // (__try/__except, a C++ catch), from its unwind data: win/runtime.c's
        // (efi/runtime.c's says no).
        [DllImport("*"), SuppressGCTransition]
        private static extern int ZeroHasExceptionHandler(nuint pc);

        private static void* s_filter;

        private static void RemoveFilter()
        {
            void* filter = s_filter;
            s_filter = null;
            if (filter != null)
                ZeroRemoveFaultFilter(filter);
        }

        // The registers in CONTEXT, from Rax at 0x78 in the instruction's
        // order; Rip at 0xF8. arm64: Lr at 0xF8, Pc at 0x108.
        private static ReadOnlySpan<byte> SameOrder => [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];

        // EXCEPTION_POINTERS: the record, then CONTEXT. The record: code at
        // 0, the faulting address at 16, the number of parameters at 24 and
        // the parameters from 32 (an access violation's address is the
        // second). Returns EXCEPTION_CONTINUE_EXECUTION (-1) when the thread
        // is to call a thrower, EXCEPTION_CONTINUE_SEARCH (0) otherwise.
        // A signal handler: it may run in the middle of malloc, or of a lock's holder.
        [UnmanagedCallersOnly, NoAlloc, NoLock]
        private static int OnException(void* pointers)
        {
            byte* record = *(byte**)pointers;
            byte* context = *((byte**)pointers + 1);
            uint code = *(uint*)record;
            bool x64 = X86Base.IsSupported;
            nuint* pc = (nuint*)(context + (x64 ? 0xF8 : 0x108));
            nuint* sp = (nuint*)(context + (x64 ? 0x98 : 0x100));
            bool inCode = InCode(*pc);
            delegate*<void> thrower;
            if (code == 0xC0000005u) // EXCEPTION_ACCESS_VIOLATION
            {
                if (*(uint*)(record + 24) < 2)
                    return 0;
                nuint address = *(nuint*)(record + 40);
                if (!inCode)
                {
                    // The first three arguments: rcx, rdx, r8; x0, x1, x2. This
                    // handler runs before any __try: a function that has one
                    // (an API that checks its arguments so) is left to it.
                    if (!IsCalledFunctionFault(x64, sp, (nuint*)(context + 0xF8), address,
                            *(nuint*)(context + (x64 ? 0x80 : 0x08)), *(nuint*)(context + (x64 ? 0x88 : 0x10)),
                            *(nuint*)(context + (x64 ? 0xB8 : 0x18)))
                        || ZeroHasExceptionHandler(*pc) != 0)
                        return 0;
                    *pc = (nuint)(delegate*<void>)&NullFault;
                    return -1;
                }
                if (address >= NullArea)
                    return 0;
                thrower = &NullFault;
            }
            else if (!inCode)
            {
                return 0;
            }
            else if (x64 && (code == 0xC0000094u || code == 0xC0000095u)) // INT_DIVIDE_BY_ZERO, INT_OVERFLOW
            {
                fixed (byte* map = SameOrder)
                    thrower = DivisionFault((byte*)*pc, (nuint*)(context + 0x78), map);
            }
            else
            {
                return 0;
            }
            if (x64)
                CallFromX64(sp, pc, thrower);
            else
                CallFromArm64((nuint*)(context + 0xF8), pc, thrower);
            return -1;
        }
#else
        // ---- Linux, macOS, Android: signal handlers ---------------------

        [DllImport("*"), SuppressGCTransition]
        private static extern int sigaction(int signal, void* action, void* previous);

        private const int SegmentationFault = 11, ArithmeticFault = 8;
        private static int s_busSignal;

        // For CatchFrames.Fail: whether this thread is inside a fault's
        // signal handler (SignalChain.InHandler).
        internal static bool InHandler() => SignalChain.InHandler();

        // The actions there were before, 256 bytes for each of the three
        // signals (more than any system's struct sigaction): from calloc.
        private static byte* s_previous;
        private const int ActionRoom = 256;

        // Where struct sigaction keeps the handler and the flags, SA_SIGINFO,
        // SA_ONSTACK, and where siginfo_t keeps the address.
        private static int s_handlerOffset, s_flagsOffset, s_infoFlag, s_onStackFlag, s_addressOffset;

        // Linux's registers in ucontext_t's gregs (40 bytes in), numbered as
        // the instruction numbers them: rax is gregs[13], rcx [14], ...
        private static ReadOnlySpan<byte> LinuxOrder => [13, 14, 12, 11, 15, 10, 9, 8, 0, 1, 2, 3, 4, 5, 6, 7];

        private static void SetSignalHandlers()
        {
            byte* previous = (byte*)Platform.calloc(3, ActionRoom);
            if (previous == null)
                return;
            if (s_system == OperatingSystem.MacOS)
            {
                // { handler; uint mask; int flags; }, SA_SIGINFO = 0x40,
                // SA_ONSTACK = 1.
                s_handlerOffset = 0; s_flagsOffset = 12; s_infoFlag = 0x40; s_onStackFlag = 1;
                s_busSignal = 10; s_addressOffset = 24;
            }
            else if (s_system == OperatingSystem.Android)
            {
                // Bionic, 64-bit: { int flags; handler; ulong mask; restorer; }.
                s_handlerOffset = 8; s_flagsOffset = 0; s_infoFlag = 4; s_onStackFlag = 0x08000000;
                s_busSignal = 7; s_addressOffset = 16;
            }
            else
            {
                // glibc: { handler; mask (128 bytes); int flags; restorer; },
                // SA_SIGINFO = 4, SA_ONSTACK = 0x08000000.
                s_handlerOffset = 0; s_flagsOffset = 136; s_infoFlag = 4; s_onStackFlag = 0x08000000;
                s_busSignal = 7; s_addressOffset = 16;
            }
            byte* action = stackalloc byte[ActionRoom];
            new Span<byte>(action, ActionRoom).Clear();
            *(delegate* unmanaged<int, byte*, byte*, void>*)(action + s_handlerOffset) = &OnSignal;
            // SA_ONSTACK: on the thread's alternate stack, if it has one, as a
            // host that sets one up (.NET does) expects for its stack
            // overflows, which this handler passes on to its own.
            *(int*)(action + s_flagsOffset) = s_infoFlag | s_onStackFlag;
            s_previous = previous;
            sigaction(SegmentationFault, action, PreviousOf(SegmentationFault));
            sigaction(s_busSignal, action, PreviousOf(s_busSignal));
            if (X86Base.IsSupported)
                sigaction(ArithmeticFault, action, PreviousOf(ArithmeticFault));
            s_release = &PutBackSignalHandlers;
        }

        private static byte* PreviousOf(int signal)
            => s_previous + (signal == SegmentationFault ? 0 : signal == ArithmeticFault ? 2 : 1) * ActionRoom;

        // When the library unloads: the actions there were before, where this
        // file's handler is still the one set.
        private static void PutBackSignalHandlers()
        {
            byte* current = stackalloc byte[ActionRoom];
            PutBack(SegmentationFault, current);
            PutBack(s_busSignal, current);
            if (X86Base.IsSupported)
                PutBack(ArithmeticFault, current);
            s_release = null;
            byte* previous = s_previous;
            s_previous = null;
            Platform.free(previous);
        }

        private static void PutBack(int signal, byte* current)
        {
            new Span<byte>(current, ActionRoom).Clear();
            delegate* unmanaged<int, byte*, byte*, void> mine = &OnSignal;
            if (sigaction(signal, null, current) == 0 && *(void**)(current + s_handlerOffset) == mine)
                sigaction(signal, PreviousOf(signal), null);
        }

        // A signal handler: it may run in the middle of malloc, or of a lock's holder.
        [UnmanagedCallersOnly, NoAlloc, NoLock]
        private static void OnSignal(int signal, byte* information, byte* context)
        {
            int slot = SignalChain.EnterHandler();
            if (!Take(signal, information, context))
                PassOn(signal, information, context);
            SignalChain.LeaveHandler(slot);
        }

        // Whether the fault was this code's, and the thread made to throw.
        private static bool Take(int signal, byte* information, byte* context)
        {
            // Only a fault the processor made: a signal sent with kill has a
            // process number where the address would be. Nor SI_KERNEL
            // (si_code 128) on Linux: an access through a noncanonical
            // address (a wild pointer) on x64 reports it, with address 0.
            int layout = Layout();
            if (SignalChain.Sent(information, layout)
                || (layout != SignalChain.MacOS && *(int*)(information + 8) == 0x80))
                return false;
            bool x64 = X86Base.IsSupported;
            bool mac = s_system == OperatingSystem.MacOS;
            // macOS: uc_mcontext, a pointer, 48 bytes in. arm64: x0-x28, fp,
            // lr, sp, pc from 16 in it; x64: rax, rbx, rcx, rdx, rdi, rsi,
            // rbp, rsp, r8-r15, rip from 16. Linux and Android: mcontext_t
            // 176 bytes in on arm64 (x0-x30 from 184, sp, pc), gregs 40 in on
            // x64 (rsp 15th, rip 16th). (lr means nothing on x64.)
            byte* machine = mac ? *(byte**)(context + 48) : context;
            nuint* pc = mac ? (nuint*)(machine + (x64 ? 144 : 272))
                            : (nuint*)(machine + (x64 ? 168 : 440));
            nuint* sp = mac ? (nuint*)(machine + (x64 ? 72 : 264))
                            : (nuint*)(machine + (x64 ? 160 : 432));
            nuint* lr = mac ? (nuint*)(machine + 256) : (nuint*)(context + 424);
            delegate*<void> thrower;
            if (!InCode(*pc))
            {
                if (signal == ArithmeticFault)
                    return false;
                // The first three arguments: x0, x1, x2 (8 bytes apart, from
                // 16 in macOS's, 184 in Linux's); rdi, rsi, rdx (gregs 8, 9,
                // 12) on x64.
                nuint* arguments = mac ? (nuint*)(machine + 16) : (nuint*)(context + (x64 ? 40 : 184));
                if (!IsCalledFunctionFault(x64, sp, lr, *(nuint*)(information + s_addressOffset),
                        x64 ? arguments[8] : arguments[0], x64 ? arguments[9] : arguments[1], x64 ? arguments[12] : arguments[2]))
                    return false;
                *pc = (nuint)(delegate*<void>)&NullFault;
                return true;
            }
            if (signal == ArithmeticFault)
            {
                // No division faults on arm64; macOS has no x64 build.
                if (!x64 || mac)
                    return false;
                fixed (byte* map = LinuxOrder)
                    thrower = DivisionFault((byte*)*pc, (nuint*)(context + 40), map);
            }
            else
            {
                if (*(nuint*)(information + s_addressOffset) >= NullArea)
                    return false;
                thrower = &NullFault;
            }
            if (x64)
                CallFromX64(sp, pc, thrower);
            else
                CallFromArm64(lr, pc, thrower);
            return true;
        }

        // To the handler there was before (SignalChain): the system's own
        // ends the program as it would have.
        private static void PassOn(int signal, byte* information, byte* context)
            => SignalChain.PassOn(signal, information, context, PreviousOf(signal), Layout());

        private static int Layout()
            => s_system == OperatingSystem.MacOS ? SignalChain.MacOS
             : s_system == OperatingSystem.Android ? SignalChain.Bionic : SignalChain.Glibc;
#endif
    }
#endif
}
