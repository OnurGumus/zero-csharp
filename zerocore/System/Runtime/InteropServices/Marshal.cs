namespace System.Runtime.InteropServices
{
    // The parts of .NET's Marshal that need no runtime: native blocks, copies
    // between arrays and native memory, reads and writes at an address, and
    // UTF-8 strings. No marshalling of structs or delegates (that needs
    // reflection), and no Ansi strings (a code page on Windows).
    //
    // As in .NET, Windows HGlobal blocks use the Local* APIs and CoTaskMem
    // blocks use the COM allocator, so native code can allocate or free them.
    // Other targets use NativeMemory for both.
    public static unsafe class Marshal
    {
        // zero-layouts checks that a struct has the same representation on
        // both sides of the boundary. The two scalar exceptions are Win32
        // BOOL and the default single-byte native char.
        public static int SizeOf<T>() where T : unmanaged
            => typeof(T) == typeof(bool) ? 4 : typeof(T) == typeof(char) ? 1 : sizeof(T);

        // The SDK and build.sh resolve the field at compile time. Leave no
        // runtime fallback that could return a plausible but wrong offset
        // when compiled without that step.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        public static extern nint OffsetOf<T>(string fieldName) where T : unmanaged;

        // Running out is as for NativeMemory.Alloc. The methods that hand
        // out blocks aren't inlined, and list them with the leak report at a
        // fixed depth (Windows' LocalAlloc and COM blocks too): so its place
        // for a block is where the program called them. Inlined as before
        // on the -d WASM targets, which have no report.
#if !WASM
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#endif
        public static nint AllocHGlobal(int cb) => HGlobal((nint)cb, 1);

#if !WASM
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#endif
        public static nint AllocHGlobal(nint cb) => HGlobal(cb, 1);

        // AllocHGlobal's. above: for the leak report, the calls between the
        // program and this (the public method's 1); this adds its own and
        // those to the report's Add.
#if !WASM
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#endif
        private static nint HGlobal(nint cb, int above)
        {
#if LLP64
            if (OperatingSystem.IsWindows())
            {
                nint block = CheckAllocation(WindowsNative.LocalAlloc(0, (nuint)cb)); // LMEM_FIXED
                if (LeakReport.Enabled)
                    NativeMemory.Listed((void*)block, (nuint)cb, 2 + above); // Listed, this
                return block;
            }
#endif
            return (nint)NativeMemory.AllocFor((nuint)cb, 3 + above); // Listed, AllocFor, this
        }

        public static void FreeHGlobal(nint hglobal)
        {
            if (IsNullOrWin32Atom(hglobal))
                return;
#if LLP64
            if (OperatingSystem.IsWindows())
            {
                if (LeakReport.Enabled)
                    LeakReport.Remove((void*)hglobal);
                // .NET throws the error LocalFree gave; a block it refuses
                // didn't come from LocalAlloc, a mistake that stops the program.
                if (WindowsNative.LocalFree(hglobal) != 0)
                    Environment.FailFast("Marshal.FreeHGlobal: LocalFree refused the block (not from AllocHGlobal?)");
                return;
            }
#endif
            NativeMemory.Free((void*)hglobal);
        }

#if !WASM
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#endif
        public static nint ReAllocHGlobal(nint pv, nint cb)
        {
#if LLP64
            if (OperatingSystem.IsWindows())
            {
                const uint LMEM_MOVEABLE = 2; // Allow a fixed block to move.
                if (pv == 0)
                    return HGlobal(cb, 1);
                nint moved = CheckAllocation(WindowsNative.LocalReAlloc(pv, (nuint)cb, LMEM_MOVEABLE));
                if (LeakReport.Enabled)
                    LeakReport.Move((void*)pv, (void*)moved, (nuint)cb);
                return moved;
            }
#endif
            return (nint)NativeMemory.ReallocFor((void*)pv, (nuint)cb);
        }

        // As in .NET, zero-extend the 32-bit size.
#if !WASM
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#endif
        public static nint AllocCoTaskMem(int cb) => CoTaskMem((nuint)(uint)cb, 1);

        // AllocCoTaskMem's and StringToCoTaskMemUTF8's; above as HGlobal's.
#if !WASM
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#endif
        private static nint CoTaskMem(nuint size, int above)
        {
#if LLP64
            if (OperatingSystem.IsWindows())
            {
                nint block = CheckAllocation(WindowsNative.CoTaskMemAlloc(size));
                if (LeakReport.Enabled)
                    NativeMemory.Listed((void*)block, size, 2 + above); // Listed, this
                return block;
            }
#endif
            return (nint)NativeMemory.AllocFor(size, 3 + above); // Listed, AllocFor, this
        }

        public static void FreeCoTaskMem(nint ptr)
        {
            if (IsNullOrWin32Atom(ptr))
                return;
#if LLP64
            if (OperatingSystem.IsWindows())
            {
                if (LeakReport.Enabled)
                    LeakReport.Remove((void*)ptr);
                WindowsNative.CoTaskMemFree(ptr);
                return;
            }
#endif
            NativeMemory.Free((void*)ptr);
        }

        // As in .NET: on Windows a value below 64 KB is an atom, not an
        // address, so it isn't freed or read. Elsewhere (the C64 too) a low
        // address is an address; IsWindows is false at build time there.
        static bool IsNullOrWin32Atom(nint ptr) =>
            ptr == 0 || (OperatingSystem.IsWindows() && (nuint)ptr < 0x10000);

#if !WASM
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#endif
        public static nint ReAllocCoTaskMem(nint pv, int cb)
        {
#if LLP64
            if (OperatingSystem.IsWindows())
            {
                nint result = WindowsNative.CoTaskMemRealloc(pv, (nuint)(uint)cb);
                if (cb != 0)
                    CheckAllocation(result);
                if (LeakReport.Enabled)
                {
                    // For the leak report: freed (a size of 0), new (from
                    // null: Listed and this, as in CoTaskMem), or moved.
                    if (cb == 0 && pv != 0)
                        LeakReport.Remove((void*)pv);
                    else if (pv == 0 && result != 0)
                        NativeMemory.Listed((void*)result, (nuint)(uint)cb, 2);
                    else if (result != 0)
                        LeakReport.Move((void*)pv, (void*)result, (nuint)(uint)cb);
                }
                return result;
            }
#endif
            // Match CoTaskMemRealloc's free when shrinking an existing block to 0.
            if (cb == 0 && pv != 0)
            {
                NativeMemory.Free((void*)pv);
                return 0;
            }
            return (nint)NativeMemory.ReallocFor((void*)pv, (nuint)(uint)cb);
        }

#if LLP64
        private static nint CheckAllocation(nint block)
        {
            if (block == 0)
            {
                System.Runtime.RuntimeExports.ThrowOutOfMemoryIfCaught();
                Environment.FailFast("Marshal: out of memory");
            }
            return block;
        }

        private static class WindowsNative
        {
            [DllImport("*"), SuppressGCTransition]
            internal static extern nint LocalAlloc(uint flags, nuint size);
            [DllImport("*"), SuppressGCTransition]
            internal static extern nint LocalReAlloc(nint block, nuint size, uint flags);
            [DllImport("*"), SuppressGCTransition]
            internal static extern nint LocalFree(nint block);
            [DllImport("*"), SuppressGCTransition]
            internal static extern nint CoTaskMemAlloc(nuint size);
            [DllImport("*"), SuppressGCTransition]
            internal static extern nint CoTaskMemRealloc(nint block, nuint size);
            [DllImport("*"), SuppressGCTransition]
            internal static extern void CoTaskMemFree(nint block);
        }
#endif

        public static void Copy(byte[] source, int startIndex, nint destination, int length) => CopyIn(source, startIndex, destination, length);
        public static void Copy(char[] source, int startIndex, nint destination, int length) => CopyIn(source, startIndex, destination, length);
        public static void Copy(short[] source, int startIndex, nint destination, int length) => CopyIn(source, startIndex, destination, length);
        public static void Copy(int[] source, int startIndex, nint destination, int length) => CopyIn(source, startIndex, destination, length);
        public static void Copy(long[] source, int startIndex, nint destination, int length) => CopyIn(source, startIndex, destination, length);
        public static void Copy(float[] source, int startIndex, nint destination, int length) => CopyIn(source, startIndex, destination, length);
        public static void Copy(double[] source, int startIndex, nint destination, int length) => CopyIn(source, startIndex, destination, length);
        public static void Copy(nint[] source, int startIndex, nint destination, int length) => CopyIn(source, startIndex, destination, length);

        public static void Copy(nint source, byte[] destination, int startIndex, int length) => CopyOut(source, destination, startIndex, length);
        public static void Copy(nint source, char[] destination, int startIndex, int length) => CopyOut(source, destination, startIndex, length);
        public static void Copy(nint source, short[] destination, int startIndex, int length) => CopyOut(source, destination, startIndex, length);
        public static void Copy(nint source, int[] destination, int startIndex, int length) => CopyOut(source, destination, startIndex, length);
        public static void Copy(nint source, long[] destination, int startIndex, int length) => CopyOut(source, destination, startIndex, length);
        public static void Copy(nint source, float[] destination, int startIndex, int length) => CopyOut(source, destination, startIndex, length);
        public static void Copy(nint source, double[] destination, int startIndex, int length) => CopyOut(source, destination, startIndex, length);
        public static void Copy(nint source, nint[] destination, int startIndex, int length) => CopyOut(source, destination, startIndex, length);

        static void CopyIn<T>(T[] source, int startIndex, nint destination, int length) where T : unmanaged
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (destination == 0)
                throw new ArgumentNullException(nameof(destination));
            CheckRange(source.Length, startIndex, length);
            fixed (T* start = source)
                NativeMemory.Copy(start + startIndex, (void*)destination, (nuint)length * (nuint)sizeof(T));
        }

        static void CopyOut<T>(nint source, T[] destination, int startIndex, int length) where T : unmanaged
        {
            if (source == 0)
                throw new ArgumentNullException(nameof(source));
            if (destination == null)
                throw new ArgumentNullException(nameof(destination));
            CheckRange(destination.Length, startIndex, length);
            fixed (T* start = destination)
                NativeMemory.Copy((void*)source, start + startIndex, (nuint)length * (nuint)sizeof(T));
        }

        // With no parameter name: .NET leaves the check to a span's constructor.
        static void CheckRange(int arrayLength, int startIndex, int length)
        {
            if ((uint)startIndex > (uint)arrayLength || (uint)length > (uint)(arrayLength - startIndex))
                throw new ArgumentOutOfRangeException();
        }

        // Unaligned, as .NET's are: a native struct's fields need not be.
        static T Load<T>(nint address) where T : unmanaged =>
            CompilerServices.Unsafe.ReadUnaligned<T>(ref *(byte*)address);

        static void Store<T>(nint address, T value) where T : unmanaged =>
            CompilerServices.Unsafe.WriteUnaligned(ref *(byte*)address, value);

        public static byte ReadByte(nint ptr) => *(byte*)ptr;
        public static byte ReadByte(nint ptr, int ofs) => *(byte*)(ptr + ofs);
        public static short ReadInt16(nint ptr) => ReadInt16(ptr, 0);
        public static short ReadInt16(nint ptr, int ofs) => Load<short>(ptr + ofs);
        public static int ReadInt32(nint ptr) => ReadInt32(ptr, 0);
        public static int ReadInt32(nint ptr, int ofs) => Load<int>(ptr + ofs);
        public static long ReadInt64(nint ptr) => ReadInt64(ptr, 0);
        public static long ReadInt64(nint ptr, int ofs) => Load<long>(ptr + ofs);
        public static nint ReadIntPtr(nint ptr) => ReadIntPtr(ptr, 0);
        public static nint ReadIntPtr(nint ptr, int ofs) => Load<nint>(ptr + ofs);

        public static void WriteByte(nint ptr, byte val) => *(byte*)ptr = val;
        public static void WriteByte(nint ptr, int ofs, byte val) => *(byte*)(ptr + ofs) = val;
        public static void WriteInt16(nint ptr, short val) => WriteInt16(ptr, 0, val);
        public static void WriteInt16(nint ptr, int ofs, short val) => Store(ptr + ofs, val);
        public static void WriteInt16(nint ptr, char val) => WriteInt16(ptr, 0, (short)val);
        public static void WriteInt16(nint ptr, int ofs, char val) => WriteInt16(ptr, ofs, (short)val);
        public static void WriteInt32(nint ptr, int val) => WriteInt32(ptr, 0, val);
        public static void WriteInt32(nint ptr, int ofs, int val) => Store(ptr + ofs, val);
        public static void WriteInt64(nint ptr, long val) => WriteInt64(ptr, 0, val);
        public static void WriteInt64(nint ptr, int ofs, long val) => Store(ptr + ofs, val);
        public static void WriteIntPtr(nint ptr, nint val) => WriteIntPtr(ptr, 0, val);
        public static void WriteIntPtr(nint ptr, int ofs, nint val) => Store(ptr + ofs, val);

        // A null pointer is a null string, as in .NET.
        public static string? PtrToStringUTF8(nint ptr)
        {
            if (IsNullOrWin32Atom(ptr))
                return null;
            byte* start = (byte*)ptr;
            int length = 0;
            while (start[length] != 0)
                length++;
            return PtrToStringUTF8(ptr, length);
        }

        public static string PtrToStringUTF8(nint ptr, int byteLen)
        {
            if (ptr == 0)
                throw new ArgumentNullException(nameof(ptr));
            if (byteLen < 0)
                throw new ArgumentOutOfRangeException(nameof(byteLen));
            return Text.Encoding.UTF8.GetString((byte*)ptr, byteLen);
        }

        // A zero-terminated UTF-8 copy, for FreeCoTaskMem. Null gives 0.
        // CoTaskMem directly, as AllocCoTaskMem does: the leak report's place
        // for the block is then the program's call to this.
#if !WASM
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#endif
        public static nint StringToCoTaskMemUTF8(string? s)
        {
            if (s == null)
                return 0;
            int count = Text.Encoding.UTF8.GetByteCount(s);
            byte* block = (byte*)CoTaskMem((nuint)(uint)(count + 1), 1);
            fixed (char* chars = s)
                Text.Encoding.UTF8.GetBytes(chars, s.Length, block, count);
            block[count] = 0;
            return (nint)block;
        }
    }
}
