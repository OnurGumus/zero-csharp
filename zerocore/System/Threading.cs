using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Internal.Runtime.CompilerHelpers;

namespace System.Threading
{
    // Atomic operations on a variable shared between threads.
    //
    // On Linux the compiler replaces each call with the processor's atomic
    // instruction (lock cmpxchg / lock xadd on x64, an exclusive load/store loop
    // on arm64), so the bodies, which call themselves, never run. The
    // WebAssembly build is single-threaded and also serves DOS on a 386, which
    // has no such instruction (cmpxchg and xadd arrived with the 486). So there
    // the methods are ordinary code, and aren't marked [Intrinsic], which would
    // make the compiler replace them anyway.
    //
    // With INTERRUPTS (the microcontrollers), 32-bit operations use the
    // processor's atomic instructions, inlined on Cortex-M by arm-ir. Each
    // is a full fence (seq_cst), as in .NET. For 64 bits arm/bare-metal.c
    // masks interrupts and, on the Pico 2, takes a lock shared by both cores.
    public static unsafe class Interlocked
    {
#if INTERRUPTS
        // Each returns what the variable held before.
        [DllImport("*"), SuppressGCTransition] private static extern uint ZeroAtomicCompareExchange32(void* location, uint value, uint comparand);
        [DllImport("*"), SuppressGCTransition] private static extern uint ZeroAtomicExchange32(void* location, uint value);
        [DllImport("*"), SuppressGCTransition] private static extern uint ZeroAtomicAdd32(void* location, uint value);
        [DllImport("*"), SuppressGCTransition] private static extern ulong ZeroAtomicCompareExchange64(void* location, ulong value, ulong comparand);
        [DllImport("*"), SuppressGCTransition] private static extern ulong ZeroAtomicExchange64(void* location, ulong value);
        [DllImport("*"), SuppressGCTransition] private static extern ulong ZeroAtomicAdd64(void* location, ulong value);
#endif

        // The compiler replaces an [Intrinsic] call, including its entire
        // body. Keep the check in the caller and only mark the private
        // overloads that operate on an already aligned address.
#if !WASM
        [Intrinsic]
        private static int CompareExchange(int* location, int value, int comparand) => CompareExchange(location, value, comparand);
        [Intrinsic]
        private static long CompareExchange(long* location, long value, long comparand) => CompareExchange(location, value, comparand);
        [Intrinsic]
        private static int Exchange(int* location, int value) => Exchange(location, value);
        [Intrinsic]
        private static long Exchange(long* location, long value) => Exchange(location, value);
#endif

        // ARM64 and the microcontrollers can fault on packed fields. x64
        // accepts unaligned operands; the single-threaded builds use plain
        // loads and stores. The architecture test folds at compile time.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void CheckAlignment<T>(ref readonly T location) where T : unmanaged
        {
#if !INTERRUPTS
            if (!Runtime.Intrinsics.Arm.ArmBase.Arm64.IsSupported)
                return;
#endif
            if (((nuint)Unsafe.AsPointer(ref Unsafe.AsRef(in location)) & (nuint)(sizeof(T) - 1)) != 0)
                ThrowHelpers.ThrowDataMisalignedException();
        }

        /// <summary>Stores <paramref name="value"/> if the variable equals <paramref name="comparand"/>. Returns what the variable held.</summary>
        public static int CompareExchange(ref int location, int value, int comparand)
        {
            CheckAlignment(in location);
#if INTERRUPTS
            return (int)ZeroAtomicCompareExchange32(Unsafe.AsPointer(ref location), (uint)value, (uint)comparand);
#elif WASM
            int original = location;
            if (original == comparand)
                location = value;
            return original;
#else
            return CompareExchange((int*)Unsafe.AsPointer(ref location), value, comparand);
#endif
        }

        public static long CompareExchange(ref long location, long value, long comparand)
        {
            CheckAlignment(in location);
#if INTERRUPTS
            return (long)ZeroAtomicCompareExchange64(Unsafe.AsPointer(ref location), (ulong)value, (ulong)comparand);
#elif WASM
            long original = location;
            if (original == comparand)
                location = value;
            return original;
#else
            return CompareExchange((long*)Unsafe.AsPointer(ref location), value, comparand);
#endif
        }

        /// <summary>Stores <paramref name="value"/> and returns what the variable held.</summary>
        public static int Exchange(ref int location, int value)
        {
            CheckAlignment(in location);
#if INTERRUPTS
            return (int)ZeroAtomicExchange32(Unsafe.AsPointer(ref location), (uint)value);
#elif WASM
            int original = location;
            location = value;
            return original;
#else
            return Exchange((int*)Unsafe.AsPointer(ref location), value);
#endif
        }

        public static long Exchange(ref long location, long value)
        {
            CheckAlignment(in location);
#if INTERRUPTS
            return (long)ZeroAtomicExchange64(Unsafe.AsPointer(ref location), (ulong)value);
#elif WASM
            long original = location;
            location = value;
            return original;
#else
            return Exchange((long*)Unsafe.AsPointer(ref location), value);
#endif
        }

        // Adds and returns the value from before the addition; Add, Increment
        // and Decrement are built on it.
#if !WASM
        [Intrinsic]
#endif
        private static int ExchangeAdd(ref int location, int value)
        {
#if INTERRUPTS
            return (int)ZeroAtomicAdd32(Unsafe.AsPointer(ref location), (uint)value);
#elif WASM
            int original = location;
            location = original + value;
            return original;
#else
            return ExchangeAdd(ref location, value);
#endif
        }

#if !WASM
        [Intrinsic]
#endif
        private static long ExchangeAdd(ref long location, long value)
        {
#if INTERRUPTS
            return (long)ZeroAtomicAdd64(Unsafe.AsPointer(ref location), (ulong)value);
#elif WASM
            long original = location;
            location = original + value;
            return original;
#else
            return ExchangeAdd(ref location, value);
#endif
        }

        /// <summary>Adds and returns the new value.</summary>
        public static int Add(ref int location, int value)
        {
            CheckAlignment(in location);
            return ExchangeAdd(ref location, value) + value;
        }
        public static long Add(ref long location, long value)
        {
            CheckAlignment(in location);
            return ExchangeAdd(ref location, value) + value;
        }

        public static int Increment(ref int location) => Add(ref location, 1);
        public static long Increment(ref long location) => Add(ref location, 1);
        public static int Decrement(ref int location) => Add(ref location, -1);
        public static long Decrement(ref long location) => Add(ref location, -1);

        public static uint Add(ref uint location, uint value) => (uint)Add(ref Unsafe.As<uint, int>(ref location), (int)value);
        public static ulong Add(ref ulong location, ulong value) => (ulong)Add(ref Unsafe.As<ulong, long>(ref location), (long)value);
        public static uint Increment(ref uint location) => Add(ref location, 1u);
        public static ulong Increment(ref ulong location) => Add(ref location, 1ul);
        public static uint Decrement(ref uint location) => Add(ref location, uint.MaxValue);
        public static ulong Decrement(ref ulong location) => Add(ref location, ulong.MaxValue);

        /// <summary>Reads a 64-bit variable in one piece, also on 32-bit targets.</summary>
        public static long Read(ref readonly long location)
        {
            CheckAlignment(in location);
            return Volatile.Read(ref Unsafe.AsRef(in location));
        }
        public static ulong Read(ref readonly ulong location)
        {
            CheckAlignment(in location);
            return Volatile.Read(ref Unsafe.AsRef(in location));
        }

        /// <summary>Stores the variable AND <paramref name="value"/>. Returns what the variable held.</summary>
        public static int And(ref int location, int value)
        {
            CheckAlignment(in location);
            int old = Volatile.Read(ref location);
            while (true)
            {
                int seen = CompareExchange(ref location, old & value, old);
                if (seen == old)
                    return old;
                old = seen;
            }
        }

        public static long And(ref long location, long value)
        {
            long old = Read(ref location);
            while (true)
            {
                long seen = CompareExchange(ref location, old & value, old);
                if (seen == old)
                    return old;
                old = seen;
            }
        }

        /// <summary>Stores the variable OR <paramref name="value"/>. Returns what the variable held.</summary>
        public static int Or(ref int location, int value)
        {
            CheckAlignment(in location);
            int old = Volatile.Read(ref location);
            while (true)
            {
                int seen = CompareExchange(ref location, old | value, old);
                if (seen == old)
                    return old;
                old = seen;
            }
        }

        public static long Or(ref long location, long value)
        {
            long old = Read(ref location);
            while (true)
            {
                long seen = CompareExchange(ref location, old | value, old);
                if (seen == old)
                    return old;
                old = seen;
            }
        }

        public static uint And(ref uint location, uint value) => (uint)And(ref Unsafe.As<uint, int>(ref location), (int)value);
        public static ulong And(ref ulong location, ulong value) => (ulong)And(ref Unsafe.As<ulong, long>(ref location), (long)value);
        public static uint Or(ref uint location, uint value) => (uint)Or(ref Unsafe.As<uint, int>(ref location), (int)value);
        public static ulong Or(ref ulong location, ulong value) => (ulong)Or(ref Unsafe.As<ulong, long>(ref location), (long)value);

        // Pointer-sized variables: the 32- or 64-bit operation, whichever fits.
        public static nint CompareExchange(ref nint location, nint value, nint comparand)
            => sizeof(nint) == 8
                ? (nint)CompareExchange(ref Unsafe.As<nint, long>(ref location), value, comparand)
                : CompareExchange(ref Unsafe.As<nint, int>(ref location), (int)value, (int)comparand);

        public static nint Exchange(ref nint location, nint value)
            => sizeof(nint) == 8
                ? (nint)Exchange(ref Unsafe.As<nint, long>(ref location), value)
                : Exchange(ref Unsafe.As<nint, int>(ref location), (int)value);

        // The other types, as .NET has them: each through the operation of its
        // size on the same bits. A reference is a pointer here (no garbage
        // collector moves objects), and float and double compare bit for bit,
        // as in .NET.
        public static nuint CompareExchange(ref nuint location, nuint value, nuint comparand)
            => (nuint)CompareExchange(ref Unsafe.As<nuint, nint>(ref location), (nint)value, (nint)comparand);
        public static nuint Exchange(ref nuint location, nuint value)
            => (nuint)Exchange(ref Unsafe.As<nuint, nint>(ref location), (nint)value);

        public static uint CompareExchange(ref uint location, uint value, uint comparand)
            => (uint)CompareExchange(ref Unsafe.As<uint, int>(ref location), (int)value, (int)comparand);
        public static uint Exchange(ref uint location, uint value)
            => (uint)Exchange(ref Unsafe.As<uint, int>(ref location), (int)value);

        public static ulong CompareExchange(ref ulong location, ulong value, ulong comparand)
            => (ulong)CompareExchange(ref Unsafe.As<ulong, long>(ref location), (long)value, (long)comparand);
        public static ulong Exchange(ref ulong location, ulong value)
            => (ulong)Exchange(ref Unsafe.As<ulong, long>(ref location), (long)value);

        public static float CompareExchange(ref float location, float value, float comparand)
        {
            int old = CompareExchange(ref Unsafe.As<float, int>(ref location), Unsafe.As<float, int>(ref value), Unsafe.As<float, int>(ref comparand));
            return Unsafe.As<int, float>(ref old);
        }
        public static float Exchange(ref float location, float value)
        {
            int old = Exchange(ref Unsafe.As<float, int>(ref location), Unsafe.As<float, int>(ref value));
            return Unsafe.As<int, float>(ref old);
        }

        public static double CompareExchange(ref double location, double value, double comparand)
        {
            long old = CompareExchange(ref Unsafe.As<double, long>(ref location), Unsafe.As<double, long>(ref value), Unsafe.As<double, long>(ref comparand));
            return Unsafe.As<long, double>(ref old);
        }
        public static double Exchange(ref double location, double value)
        {
            long old = Exchange(ref Unsafe.As<double, long>(ref location), Unsafe.As<double, long>(ref value));
            return Unsafe.As<long, double>(ref old);
        }

        // 8- and 16-bit variables: a compare-exchange loop on the aligned
        // 32-bit word that holds them (every target is little-endian), so
        // the bytes next to the variable are written back as they were.
        public static byte CompareExchange(ref byte location, byte value, byte comparand)
            => (byte)SmallCompareExchange(Unsafe.AsPointer(ref location), 0xFFu, value, comparand, exchange: false);
        public static byte Exchange(ref byte location, byte value)
            => (byte)SmallCompareExchange(Unsafe.AsPointer(ref location), 0xFFu, value, 0, exchange: true);

        public static sbyte CompareExchange(ref sbyte location, sbyte value, sbyte comparand)
            => (sbyte)SmallCompareExchange(Unsafe.AsPointer(ref location), 0xFFu, (byte)value, (byte)comparand, exchange: false);
        public static sbyte Exchange(ref sbyte location, sbyte value)
            => (sbyte)SmallCompareExchange(Unsafe.AsPointer(ref location), 0xFFu, (byte)value, 0, exchange: true);

        public static short CompareExchange(ref short location, short value, short comparand)
            => (short)SmallCompareExchange(Unsafe.AsPointer(ref location), 0xFFFFu, (ushort)value, (ushort)comparand, exchange: false);
        public static short Exchange(ref short location, short value)
            => (short)SmallCompareExchange(Unsafe.AsPointer(ref location), 0xFFFFu, (ushort)value, 0, exchange: true);

        public static ushort CompareExchange(ref ushort location, ushort value, ushort comparand)
            => (ushort)SmallCompareExchange(Unsafe.AsPointer(ref location), 0xFFFFu, value, comparand, exchange: false);
        public static ushort Exchange(ref ushort location, ushort value)
            => (ushort)SmallCompareExchange(Unsafe.AsPointer(ref location), 0xFFFFu, value, 0, exchange: true);

        // Returns what the variable held; stores value if it held comparand,
        // or always for an exchange. Every path ends in a CompareExchange of
        // the word, a mismatch too (writing the word back as it was), so each
        // call is a full fence, as the int overload is.
        private static uint SmallCompareExchange(void* address, uint mask, uint value, uint comparand, bool exchange)
        {
            int shift = (int)((nuint)address & 3) * 8;
            if (shift == 24 && mask > 0xFFu)
                return StraddlingCompareExchange(address, value, comparand, exchange);
            // SAFETY: the aligned word around a variable of 1 or 2 bytes is
            // memory of the same object or stack frame; only the variable's
            // bits change.
            ref int word = ref *(int*)((nuint)address & ~(nuint)3);
            while (true)
            {
                int old = Volatile.Read(ref word);
                uint current = ((uint)old >> shift) & mask;
                int replaced = !exchange && current != comparand
                    ? old
                    : (int)(((uint)old & ~(mask << shift)) | ((value & mask) << shift));
                if (CompareExchange(ref word, replaced, old) == old)
                    return current;
            }
        }

        // A 16-bit variable 3 bytes past a word's start (a field of a packed
        // or explicitly laid-out struct) spans two words: one CompareExchange
        // of the aligned 8 bytes holding both changes it, as atomic as the
        // rest and without a lock an interrupt could find taken. At 7 past an
        // 8-byte boundary no such doubleword holds it, and no atomic
        // operation here can change it: DataMisalignedException, as .NET
        // gives where its hardware can't either.
        // On microcontrollers (INTERRUPTS) it throws too. A write to a
        // neighbouring byte need not take the 64-bit lock, so a 64-bit
        // CompareExchange could undo that write on the other core.
        private static uint StraddlingCompareExchange(void* address, uint value, uint comparand, bool exchange)
        {
#if INTERRUPTS
            ThrowHelpers.ThrowDataMisalignedException();
            return 0; // unreachable
#else
            if (((nuint)address & 7) == 7)
                ThrowHelpers.ThrowDataMisalignedException();
            int shift = (int)((nuint)address & 7) * 8;
            // SAFETY: the two 4-byte words that each hold one of the
            // variable's bytes, memory of the same object or stack frame;
            // only the variable's bits change.
            ref long word = ref *(long*)((nuint)address & ~(nuint)7);
            while (true)
            {
                long old = Volatile.Read(ref word);
                uint current = (uint)((ulong)old >> shift) & 0xFFFFu;
                long replaced = !exchange && current != comparand
                    ? old
                    : (long)(((ulong)old & ~(0xFFFFUL << shift)) | ((ulong)(value & 0xFFFFu) << shift));
                if (CompareExchange(ref word, replaced, old) == old)
                    return current;
            }
#endif
        }

        public static object CompareExchange(ref object location, object value, object comparand)
            => CompareExchange<object>(ref location, value, comparand);
        public static object Exchange(ref object location, object value)
            => Exchange<object>(ref location, value);

        // bool, char, the number types and enums (whose kind is their
        // underlying type's): .NET's EETypeElementType 2 (Boolean) to 15 (Double).
        private static bool IsPrimitiveOrEnum<T>()
        {
            uint kind = Internal.Runtime.MethodTable.Of<T>()->ElementTypeKind;
            return kind >= 2 && kind <= 15;
        }

        /// <summary>
        /// For a reference type, a primitive type or an enum, as in .NET 9 and
        /// later; another struct throws NotSupportedException.
        /// </summary>
        public static T CompareExchange<T>(ref T location, T value, T comparand)
        {
            if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            {
                // A struct holding references, or a Nullable of one: default
                // is null for the Nullable, but it is bigger than a pointer
                // (both tests fold when the method is compiled).
                if (default(T) != null || sizeof(T) != sizeof(nint))
                    throw new NotSupportedException("The specified type must be a reference type, a primitive type, or an enum type.");
                nint was = CompareExchange(ref Unsafe.As<T, nint>(ref location), Unsafe.As<T, nint>(ref value), Unsafe.As<T, nint>(ref comparand));
                return Unsafe.As<nint, T>(ref was);
            }
            if (!IsPrimitiveOrEnum<T>())
                throw new NotSupportedException("The specified type must be a reference type, a primitive type, or an enum type.");
            switch (sizeof(T))
            {
                case 1:
                {
                    byte was = CompareExchange(ref Unsafe.As<T, byte>(ref location), Unsafe.As<T, byte>(ref value), Unsafe.As<T, byte>(ref comparand));
                    return Unsafe.As<byte, T>(ref was);
                }
                case 2:
                {
                    ushort was = CompareExchange(ref Unsafe.As<T, ushort>(ref location), Unsafe.As<T, ushort>(ref value), Unsafe.As<T, ushort>(ref comparand));
                    return Unsafe.As<ushort, T>(ref was);
                }
                case 4:
                {
                    int was = CompareExchange(ref Unsafe.As<T, int>(ref location), Unsafe.As<T, int>(ref value), Unsafe.As<T, int>(ref comparand));
                    return Unsafe.As<int, T>(ref was);
                }
                case 8:
                {
                    long was = CompareExchange(ref Unsafe.As<T, long>(ref location), Unsafe.As<T, long>(ref value), Unsafe.As<T, long>(ref comparand));
                    return Unsafe.As<long, T>(ref was);
                }
            }
            throw new NotSupportedException("The specified type must be a reference type, a primitive type, or an enum type.");
        }

        public static T Exchange<T>(ref T location, T value)
        {
            if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            {
                // A struct holding references, or a Nullable of one: default
                // is null for the Nullable, but it is bigger than a pointer
                // (both tests fold when the method is compiled).
                if (default(T) != null || sizeof(T) != sizeof(nint))
                    throw new NotSupportedException("The specified type must be a reference type, a primitive type, or an enum type.");
                nint was = Exchange(ref Unsafe.As<T, nint>(ref location), Unsafe.As<T, nint>(ref value));
                return Unsafe.As<nint, T>(ref was);
            }
            if (!IsPrimitiveOrEnum<T>())
                throw new NotSupportedException("The specified type must be a reference type, a primitive type, or an enum type.");
            switch (sizeof(T))
            {
                case 1:
                {
                    byte was = Exchange(ref Unsafe.As<T, byte>(ref location), Unsafe.As<T, byte>(ref value));
                    return Unsafe.As<byte, T>(ref was);
                }
                case 2:
                {
                    ushort was = Exchange(ref Unsafe.As<T, ushort>(ref location), Unsafe.As<T, ushort>(ref value));
                    return Unsafe.As<ushort, T>(ref was);
                }
                case 4:
                {
                    int was = Exchange(ref Unsafe.As<T, int>(ref location), Unsafe.As<T, int>(ref value));
                    return Unsafe.As<int, T>(ref was);
                }
                case 8:
                {
                    long was = Exchange(ref Unsafe.As<T, long>(ref location), Unsafe.As<T, long>(ref value));
                    return Unsafe.As<long, T>(ref was);
                }
            }
            throw new NotSupportedException("The specified type must be a reference type, a primitive type, or an enum type.");
        }

        /// <summary>For an integer primitive type or an enum, as in .NET 10 and later; another type throws NotSupportedException.</summary>
        public static T And<T>(ref T location, T value) where T : struct => AndOr(ref location, value, or: false);
        public static T Or<T>(ref T location, T value) where T : struct => AndOr(ref location, value, or: true);

        private static T AndOr<T>(ref T location, T value, bool or) where T : struct
        {
            // bool, char and the integer types, and enums: .NET's
            // EETypeElementType 2 (Boolean) to 13 (UIntPtr); 14 and 15 are
            // float and double.
            uint kind = Internal.Runtime.MethodTable.Of<T>()->ElementTypeKind;
            if (kind < 2 || kind > 13)
                throw new NotSupportedException("The specified type must be an integer primitive type or an enum type.");
            switch (sizeof(T))
            {
                case 1:
                {
                    ref byte variable = ref Unsafe.As<T, byte>(ref location);
                    byte bits = Unsafe.As<T, byte>(ref value);
                    byte old = Volatile.Read(ref variable);
                    while (true)
                    {
                        byte seen = CompareExchange(ref variable, (byte)(or ? old | bits : old & bits), old);
                        if (seen == old)
                            return Unsafe.As<byte, T>(ref old);
                        old = seen;
                    }
                }
                case 2:
                {
                    ref ushort variable = ref Unsafe.As<T, ushort>(ref location);
                    ushort bits = Unsafe.As<T, ushort>(ref value);
                    ushort old = Volatile.Read(ref variable);
                    while (true)
                    {
                        ushort seen = CompareExchange(ref variable, (ushort)(or ? old | bits : old & bits), old);
                        if (seen == old)
                            return Unsafe.As<ushort, T>(ref old);
                        old = seen;
                    }
                }
                case 4:
                {
                    int bits = Unsafe.As<T, int>(ref value);
                    int was = or ? Or(ref Unsafe.As<T, int>(ref location), bits) : And(ref Unsafe.As<T, int>(ref location), bits);
                    return Unsafe.As<int, T>(ref was);
                }
                default:
                {
                    long bits = Unsafe.As<T, long>(ref value);
                    long was = or ? Or(ref Unsafe.As<T, long>(ref location), bits) : And(ref Unsafe.As<T, long>(ref location), bits);
                    return Unsafe.As<long, T>(ref was);
                }
            }
        }

        /// <summary>
        /// A full barrier: no read or write moves across it, in the compiler
        /// or the processor. Also what a driver puts between filling a buffer
        /// and the register write that starts DMA or PIO on it: Board.Write
        /// keeps register writes in order, but orders no other memory.
        /// </summary>
#if !WASM
        [Intrinsic]
#endif
        public static void MemoryBarrier()
        {
#if INTERRUPTS
            // fence seq_cst (dmb) in place of the call: zero-bitcode's arm-ir.
            ZeroMemoryBarrier();
#elif !WASM
            MemoryBarrier();
#endif
        }

#if INTERRUPTS
        [DllImport("*"), SuppressGCTransition] private static extern void ZeroMemoryBarrier();
#endif
    }

    // Reading and writing a variable another thread may change, without the
    // compiler caching the value or reordering the access. Each goes through a
    // struct with a `volatile` field, which is what makes the compiler emit the
    // right instructions. C# doesn't allow volatile 64-bit fields, so those go
    // through the pointer-sized struct on 64-bit targets.
    //
    // With INTERRUPTS (the microcontrollers, where an interrupt handler
    // written in C# shares variables with the program it interrupts) each is
    // a call instead. NativeAOT-LLVM's code generator drops `volatile`: a loop
    // waiting for a handler to set a flag read the flag once and then spun for
    // ever. The build puts an atomic load with acquire ordering, or an atomic
    // store with release ordering, in place of each call (zero-bitcode's
    // arm-ir; lda and stl on the Pico 2's Cortex-M33), as .NET defines
    // Volatile: no read or write written after a Volatile.Read moves before
    // it, none written before a Volatile.Write moves after it. So data written
    // before a flag is there when a handler sees the flag. The 64-bit ones are
    // calls that use the same protection as 64-bit Interlocked above.
    // (Hardware registers are Board.Read and Write: volatile, unordered.)
    public static unsafe class Volatile
    {
        // Native compilers that recognize the intrinsics can emit lighter
        // barriers. A full fence is a safe fallback on other native builds.
        /// <summary>Keep later reads and writes after preceding reads.</summary>
#if !WASM
        [Intrinsic]
#endif
        public static void ReadBarrier()
        {
#if INTERRUPTS
            ZeroReadBarrier();
#elif !WASM
            Interlocked.MemoryBarrier();
#endif
        }

        /// <summary>Keep earlier reads and writes before subsequent writes.</summary>
#if !WASM
        [Intrinsic]
#endif
        public static void WriteBarrier()
        {
#if INTERRUPTS
            ZeroWriteBarrier();
#elif !WASM
            Interlocked.MemoryBarrier();
#endif
        }

#if INTERRUPTS
        [DllImport("*"), SuppressGCTransition] private static extern void ZeroReadBarrier();
        [DllImport("*"), SuppressGCTransition] private static extern void ZeroWriteBarrier();
        [DllImport("*"), SuppressGCTransition] private static extern ulong ZeroVolatileRead64(void* location);
        [DllImport("*"), SuppressGCTransition] private static extern void ZeroVolatileWrite64(void* location, ulong value);
        [DllImport("*"), SuppressGCTransition] private static extern uint ZeroVolatileRead8(void* location);
        [DllImport("*"), SuppressGCTransition] private static extern uint ZeroVolatileRead16(void* location);
        [DllImport("*"), SuppressGCTransition] private static extern uint ZeroVolatileRead32(void* location);
        [DllImport("*"), SuppressGCTransition] private static extern void ZeroVolatileWrite8(void* location, uint value);
        [DllImport("*"), SuppressGCTransition] private static extern void ZeroVolatileWrite16(void* location, uint value);
        [DllImport("*"), SuppressGCTransition] private static extern void ZeroVolatileWrite32(void* location, uint value);

        public static bool Read(ref bool location) => ZeroVolatileRead8(Unsafe.AsPointer(ref location)) != 0;
        public static void Write(ref bool location, bool value) => ZeroVolatileWrite8(Unsafe.AsPointer(ref location), value ? 1u : 0u);

        public static byte Read(ref byte location) => (byte)ZeroVolatileRead8(Unsafe.AsPointer(ref location));
        public static void Write(ref byte location, byte value) => ZeroVolatileWrite8(Unsafe.AsPointer(ref location), value);

        public static sbyte Read(ref sbyte location) => (sbyte)ZeroVolatileRead8(Unsafe.AsPointer(ref location));
        public static void Write(ref sbyte location, sbyte value) => ZeroVolatileWrite8(Unsafe.AsPointer(ref location), (byte)value);

        public static short Read(ref short location) => (short)ZeroVolatileRead16(Unsafe.AsPointer(ref location));
        public static void Write(ref short location, short value) => ZeroVolatileWrite16(Unsafe.AsPointer(ref location), (ushort)value);

        public static ushort Read(ref ushort location) => (ushort)ZeroVolatileRead16(Unsafe.AsPointer(ref location));
        public static void Write(ref ushort location, ushort value) => ZeroVolatileWrite16(Unsafe.AsPointer(ref location), value);

        public static int Read(ref int location) => (int)ZeroVolatileRead32(Unsafe.AsPointer(ref location));
        public static void Write(ref int location, int value) => ZeroVolatileWrite32(Unsafe.AsPointer(ref location), (uint)value);

        public static uint Read(ref uint location) => ZeroVolatileRead32(Unsafe.AsPointer(ref location));
        public static void Write(ref uint location, uint value) => ZeroVolatileWrite32(Unsafe.AsPointer(ref location), value);

        // Pointers are 32 bits in the bitcode (the C64's are cut to 16 later).
        public static nint Read(ref nint location) => (nint)ZeroVolatileRead32(Unsafe.AsPointer(ref location));
        public static void Write(ref nint location, nint value) => ZeroVolatileWrite32(Unsafe.AsPointer(ref location), (uint)value);

        public static nuint Read(ref nuint location) => ZeroVolatileRead32(Unsafe.AsPointer(ref location));
        public static void Write(ref nuint location, nuint value) => ZeroVolatileWrite32(Unsafe.AsPointer(ref location), (uint)value);

        public static long Read(ref long location) => (long)ZeroVolatileRead64(Unsafe.AsPointer(ref location));
        public static void Write(ref long location, long value) => ZeroVolatileWrite64(Unsafe.AsPointer(ref location), (ulong)value);
#else
        private struct VolatileBoolean { public volatile bool Value; }
        private struct VolatileByte { public volatile byte Value; }
        private struct VolatileSByte { public volatile sbyte Value; }
        private struct VolatileInt16 { public volatile short Value; }
        private struct VolatileUInt16 { public volatile ushort Value; }
        private struct VolatileInt32 { public volatile int Value; }
        private struct VolatileUInt32 { public volatile uint Value; }

        public static bool Read(ref bool location) => Unsafe.As<bool, VolatileBoolean>(ref location).Value;
        public static void Write(ref bool location, bool value) => Unsafe.As<bool, VolatileBoolean>(ref location).Value = value;

        public static byte Read(ref byte location) => Unsafe.As<byte, VolatileByte>(ref location).Value;
        public static void Write(ref byte location, byte value) => Unsafe.As<byte, VolatileByte>(ref location).Value = value;

        public static sbyte Read(ref sbyte location) => Unsafe.As<sbyte, VolatileSByte>(ref location).Value;
        public static void Write(ref sbyte location, sbyte value) => Unsafe.As<sbyte, VolatileSByte>(ref location).Value = value;

        public static short Read(ref short location) => Unsafe.As<short, VolatileInt16>(ref location).Value;
        public static void Write(ref short location, short value) => Unsafe.As<short, VolatileInt16>(ref location).Value = value;

        public static ushort Read(ref ushort location) => Unsafe.As<ushort, VolatileUInt16>(ref location).Value;
        public static void Write(ref ushort location, ushort value) => Unsafe.As<ushort, VolatileUInt16>(ref location).Value = value;

        public static int Read(ref int location) => Unsafe.As<int, VolatileInt32>(ref location).Value;
        public static void Write(ref int location, int value) => Unsafe.As<int, VolatileInt32>(ref location).Value = value;

        public static uint Read(ref uint location) => Unsafe.As<uint, VolatileUInt32>(ref location).Value;
        public static void Write(ref uint location, uint value) => Unsafe.As<uint, VolatileUInt32>(ref location).Value = value;

        public static nint Read(ref nint location) => Unsafe.As<nint, VolatileIntPtr>(ref location).Value;
        public static void Write(ref nint location, nint value) => Unsafe.As<nint, VolatileIntPtr>(ref location).Value = value;

        public static nuint Read(ref nuint location) => Unsafe.As<nuint, VolatileUIntPtr>(ref location).Value;
        public static void Write(ref nuint location, nuint value) => Unsafe.As<nuint, VolatileUIntPtr>(ref location).Value = value;

        private struct VolatileIntPtr { public volatile nint Value; }
        private struct VolatileUIntPtr { public volatile nuint Value; }

        public static long Read(ref long location)
        {
            if (sizeof(nint) == 8)
                return Unsafe.As<long, VolatileIntPtr>(ref location).Value;
            long value = location; // 32-bit targets here are single-threaded
            return value;
        }

        public static void Write(ref long location, long value)
        {
            if (sizeof(nint) == 8)
                Unsafe.As<long, VolatileIntPtr>(ref location).Value = (nint)value;
            else
                location = value;
        }
#endif

        public static T Read<T>(ref T location) where T : class?
        {
            nint value = Read(ref Unsafe.As<T, nint>(ref location));
            return Unsafe.As<nint, T>(ref value);
        }
        public static void Write<T>(ref T location, T value) where T : class?
            => Write(ref Unsafe.As<T, nint>(ref location), Unsafe.As<T, nint>(ref value));

        public static ulong Read(ref ulong location) => (ulong)Read(ref Unsafe.As<ulong, long>(ref location));
        public static void Write(ref ulong location, ulong value) => Write(ref Unsafe.As<ulong, long>(ref location), (long)value);
    }
}
