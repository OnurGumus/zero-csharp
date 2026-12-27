#nullable enable annotations
using Internal.Runtime.CompilerHelpers;
using System.Runtime.CompilerServices;
using Internal.Runtime;

namespace System.Runtime
{
    // The functions compiled code calls to allocate objects and to store object
    // references. Memory comes from calloc and is never freed: there is no
    // garbage collector.
    //
    // Storing an object reference also goes through runtime functions, with a
    // calling convention C# can't express; those are in native/*.S.
    //
    // On WebAssembly those are in wasm/runtime.c.
    internal static unsafe class RuntimeExports
    {
        [RuntimeExport("RhpNewFast")]
        internal static object RhpNewFast(MethodTable* type)
        {
            return Allocate(type, ExceptionTrace.Supported
                ? ExceptionTrace.AllocationSize(type) : type->BaseSize);
        }

        // Arrays and strings: the element count follows the method table.
        //
        // No longer than Array.MaxLength, where .NET throws OutOfMemoryException;
        // and the size in bytes must fit (ArraySize).
        [RuntimeExport("RhpNewArray")]
        //
        // A negative length is the program's bug, not memory running out:
        // OverflowException, as in .NET (ThrowHelpers.Fail).
        internal static object RhpNewArray(MethodTable* type, int length)
#if MOS6502
        {
            if (length < 0)
                ThrowHelpers.ThrowOverflowException();
            // ArraySize's own limit covers a negative length and a long one,
            // and a second maximum argument would cost the C64 some 60 bytes.
            object array = Allocate(type, ArraySize(type, length));
            Unsafe.As<byte, int>(ref Unsafe.As<RawData>(array).Data) = length;
            return array;
        }
#else
        {
            if (length < 0)
                ThrowHelpers.ThrowOverflowException();
            return NewArray(type, length, ArrayMaxLength);
        }

        // One place that refuses a length, for arrays and (with its own,
        // shorter maximum) strings: each call to FailFast costs some 30 bytes.
        internal static object NewArray(MethodTable* type, int length, int maxLength)
        {
            // A negative length too, for strings (string.Concat passes a
            // wrapped total: too long, not a bug). On 16-bit pointers
            // ArraySize's own limit covers it.
            if (sizeof(nuint) != 2 && (uint)length > (uint)maxLength)
                OutOfMemory();
            object array = Allocate(type, ArraySize(type, length));
            Unsafe.As<byte, int>(ref Unsafe.As<RawData>(array).Data) = length;
            return array;
        }
#endif

        // Array.MaxLength.
        internal const int ArrayMaxLength = 0x7FFFFFC7;

        // The header plus length elements, in bytes, or a stop as when memory
        // runs out if that doesn't fit in a nuint: with 32-bit or 16-bit
        // pointers, BaseSize + length * ComponentSize could wrap to a small
        // size ("x".PadLeft(int.MaxValue)) and the object be written past
        // its end. Each pointer size gets the check it needs, decided while
        // compiling: none with 64 bits, a 64-bit product with 32 (refused past 2 GB), and with 16
        // (the C64) a length limit first, so the product fits in 32 bits.
        private static nuint ArraySize(MethodTable* type, int length)
        {
            uint component = type->ComponentSize;
            if (sizeof(nuint) == 8)
                return type->BaseSize + (nuint)(uint)length * component;
            if (sizeof(nuint) == 4)
            {
                ulong size = (ulong)type->BaseSize + (ulong)(uint)length * component;
                // Past 2 GB, as .NET refuses there: an allocator that rounds
                // a size up (by 8 for objects) would wrap one near 4 GB.
                if (size > int.MaxValue)
                    OutOfMemory();
                return (nuint)size;
            }
            if ((uint)length > 0xFFFF)
                OutOfMemory();
            uint small = (uint)type->BaseSize + (uint)length * component;
            if (small > 0xFFFF)
                OutOfMemory();
            return (nuint)small;
        }

        [RuntimeExport("RhpNewArrayFast")]
        internal static object RhpNewArrayFast(MethodTable* type, int length) => RhpNewArray(type, length);

        [RuntimeExport("RhpNewPtrArrayFast")]
        internal static object RhpNewPtrArrayFast(MethodTable* type, int length) => RhpNewArray(type, length);

        // On 32-bit targets (WebAssembly, DOS), objects holding a long or a
        // double ask for 8-byte alignment. calloc and ObjectAllocator give it,
        // so these allocate as usual.
        [RuntimeExport("RhpNewFastAlign8")]
        internal static object RhpNewFastAlign8(MethodTable* type) => RhpNewFast(type);

        [RuntimeExport("RhpNewArrayFastAlign8")]
        internal static object RhpNewArrayFastAlign8(MethodTable* type, int length) => RhpNewArray(type, length);

        // A boxed long or double on a 32-bit target: its value follows the
        // 4-byte method table pointer, so the object must start 4 bytes past
        // an 8-byte boundary for the value to be aligned.
        [RuntimeExport("RhpNewFastMisalign")]
        internal static object RhpNewFastMisalign(MethodTable* type)
        {
            nint memory = AllocateZeroed(type->BaseSize + 4);
            if ((memory & 7) == 0)
                memory += 4;
            *(MethodTable**)memory = type;
            return Unsafe.As<nint, object>(ref memory);
        }

        // Boxing: a struct converted to object or to an interface becomes an
        // object holding a copy of it.
        internal static object RhBox(MethodTable* type, ref byte data)
        {
            // A nullable is null or a box of its value: never a boxed int?.
            if (type->IsNullable)
            {
                if (data == 0) // HasValue
                    return null;
                MethodTable* value = type->FirstGenericArgument;
                data = ref Unsafe.Add(ref data, (nint)(type->ValueTypeSize - value->ValueTypeSize));
                type = value;
            }
            object box = RhpNewFast(type);
            ref byte target = ref Unsafe.As<RawData>(box).Data;
            for (uint i = 0; i < type->ValueTypeSize; i++)
                Unsafe.Add(ref target, (nint)i) = Unsafe.Add(ref data, (nint)i);
            return box;
        }

        // Unboxing: `(Point)obj` gets a reference to the copy inside the box.
        internal static ref byte RhUnbox2(MethodTable* type, object obj)
        {
            if (obj == null)
                ThrowHelpers.Fail(RuntimeFailure.NullReference, "NullReferenceException");
            RhUnboxTypeTest(type, obj.m_pEEType);
            return ref Unsafe.As<RawData>(obj).Data;
        }

        internal static void RhUnboxTypeTest(MethodTable* type, MethodTable* boxType)
        {
            if (type == boxType)
                return;

            // As NativeAOT: an enum and its underlying integer (or two enums
            // with the same one) match, by element kind, SByte through
            // UIntPtr; sizes alone don't (int and uint differ).
            uint kind = type->ElementTypeKind;
            if (kind >= 4 && kind <= 13 && kind == boxType->ElementTypeKind
                && !type->IsParameterized && !boxType->IsParameterized)
                return;

            TypeCast.ThrowInvalidCast();
        }

        // `(int?)obj`: null, or the value of a boxed int. The value comes after
        // HasValue, at the end: a struct's size is a multiple of its alignment.
        internal static void RhUnboxNullable(ref byte data, MethodTable* type, object obj)
        {
            uint size = type->ValueTypeSize;
            for (uint i = 0; i < size; i++)
                Unsafe.Add(ref data, (nint)i) = 0;
            if (obj == null)
                return;
            MethodTable* value = type->FirstGenericArgument;
            RhUnboxTypeTest(value, obj.m_pEEType);
            data = 1;
            uint offset = size - value->ValueTypeSize;
            ref byte source = ref Unsafe.As<RawData>(obj).Data;
            for (uint i = 0; offset + i < size; i++)
                Unsafe.Add(ref data, (nint)(offset + i)) = Unsafe.Add(ref source, (nint)i);
        }

#if !WASM
        // Calls into native code that aren't marked SuppressGCTransition are
        // bracketed by these, so a garbage collector could run meanwhile.
        // (WebAssembly's versions are in wasm/runtime.c: compiled code there
        // calls them without the hidden argument every C# method takes.)
        [RuntimeExport("RhpPInvoke")]
        internal static void RhpPInvoke(void* frame) { }

        [RuntimeExport("RhpPInvokeReturn")]
        internal static void RhpPInvokeReturn(void* frame) { }

        // The same in the other direction: native code calling managed code
        // (the program's entry point, [UnmanagedCallersOnly] callbacks).
        [RuntimeExport("RhpReversePInvoke")]
        internal static void RhpReversePInvoke(void* frame) { }

        [RuntimeExport("RhpReversePInvokeReturn")]
        internal static void RhpReversePInvokeReturn(void* frame) { }
#endif

        // Compiled code polls here so a garbage collector could suspend it.
        [RuntimeExport("RhpGcPoll")]
        internal static void RhpGcPoll() { }

        // The first recovery point installs the throw hook. It only
        // returns when this thread has no mark to receive the exception.
        // As on .NET, throwing null reports a NullReferenceException.
        [RuntimeExport("RhpThrowEx")]
        internal static void RhpThrowEx(object exception)
        {
            delegate*<object, void> toCatch = CatchFrames.s_throw;
            if (toCatch != null)
                toCatch(exception);
            Exception? e = exception as Exception;
            if (e == null)
                Environment.FailFast("Unhandled exception: NullReferenceException");
            Environment.FailFast(UnhandledMessage(e));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static string UnhandledMessage(Exception e)
        {
            string message = e.Message;
            return message == null ? "Unhandled exception" : "Unhandled exception: " + message;
        }

#if !WASM
        // NativeAOT-LLVM uses an exception flag instead. Even an unused
        // export changes the bitcode layout and can grow a C64 program.
        // A typed F# try/with emits rethrow for the unmatched case. The
        // native linker needs this symbol even though zero mode never enters
        // a catch handler (RhpThrowEx jumps to Catch.Run or stops).
        [RuntimeExport("RhpRethrow")]
        internal static void RhpRethrow() => RhpFallbackFailFast();
#endif

        // Where compiled code ends up when it would throw and has nowhere to go.
        [RuntimeExport("RhpFallbackFailFast")]
        internal static void RhpFallbackFailFast() => Environment.FailFast("Unhandled exception");

        // An object straight from calloc, ignoring any ObjectAllocator: for
        // objects zerocore keeps for the rest of the run (see Type).
        internal static T AllocateCalloc<T>() where T : class
            => Unsafe.As<T>(AllocateCalloc(MethodTable.Of<T>()));

        internal static object AllocateCalloc(MethodTable* type)
        {
            ObjectAllocator.HeapGuard.Check();
            System.Threading.Interlocked.Add(ref s_allocatedBytes, (long)type->BaseSize);
            nint memory = (nint)(AllocationReport.Enabled
                ? AllocationReport.Allocate(type->BaseSize)
                : Platform.calloc(1, type->BaseSize));
            if (memory == 0)
                OutOfMemory();
            *(MethodTable**)memory = type;
            return Unsafe.As<nint, object>(ref memory);
        }

        // Memory ran out, or an object would be longer than any can be (.NET
        // throws OutOfMemoryException for both): back to the innermost
        // Catch.Run with an OutOfMemoryException, or with none, the end of
        // the program. One function, so each place costs a call, not a
        // message and FailFast's arguments.
        [System.Diagnostics.CodeAnalysis.DoesNotReturn]
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void OutOfMemory()
        {
            ThrowOutOfMemoryIfCaught();
            Environment.FailFast("Out of memory");
        }

        // The first half of that, for a place with a message of its own to
        // stop with when no Catch.Run is waiting (lib/Arena.cs).
        internal static void ThrowOutOfMemoryIfCaught()
        {
            delegate*<void> toCatch = CatchFrames.s_outOfMemory;
            if (toCatch != null)
                toCatch(); // returns only if no Catch.Run is waiting
        }

        // Every byte allocated with calloc so far, for GC.GetTotalAllocatedBytes.
        internal static long s_allocatedBytes;

        // C# requires new objects to be zeroed, which calloc guarantees, and
        // so must an ObjectAllocator.
        private static object Allocate(MethodTable* type, nuint size)
        {
            nint memory = AllocateZeroed(size);
            *(MethodTable**)memory = type;
            return Unsafe.As<nint, object>(ref memory);
        }

        // size zeroed bytes, 8-byte aligned, from this thread's ObjectAllocator
        // or calloc.
        private static nint AllocateZeroed(nuint size)
        {
            nint memory;
            void* setting = System.Threading.Volatile.Read(ref ObjectAllocator.s_threadsWithSetting) != 0
                ? ObjectAllocator.CurrentSetting() : null;
            bool scoped = ObjectAllocator.HasAllocate(setting);
            if (scoped && !ObjectAllocator.TakeNextOnHeap(setting))
            {
                memory = (nint)ObjectAllocator.Allocate(setting, size);
            }
            else
            {
                // Not for the object TakeNextOnHeap was asked for: that's one
                // for each place in the program, not what a loop leaves behind.
                if (!scoped)
                    ObjectAllocator.HeapGuard.Check();
                System.Threading.Interlocked.Add(ref s_allocatedBytes, (long)size);
                memory = (nint)(AllocationReport.Enabled
                    ? AllocationReport.Allocate(size)
                    : Platform.calloc(1, size));
            }
            if (memory == 0)
                OutOfMemory();
            return memory;
        }
    }
}
