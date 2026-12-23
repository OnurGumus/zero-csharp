using System.Runtime.InteropServices;

namespace System.Runtime
{
    // Memory used across code that can throw. In zero mode a throw skips
    // finally blocks, so the innermost Catch.Run mark holds the memory too,
    // and frees it if Free wasn't reached (CatchFrames.Own).
    internal static unsafe class HeldMemory
    {
        private struct Header
        {
            public CatchFrames.Held Held;   // first, as Own wants it
            public CatchFrame* Owner;
            public nint Padding;            // four words: what follows can be longs, on 32 bits too
        }

        internal static void* Alloc(int count, int size) => Alloc((nuint)count, size);

        // Too much for an nuint is out of memory, too (NativeMemory.Alloc).
        internal static void* Alloc(nuint count, int size)
        {
            nuint total = count + (nuint)((sizeof(Header) + size - 1) / size);
            if (total < count) total = nuint.MaxValue;
            Header* block = (Header*)NativeMemory.Alloc(total, (nuint)size);
            block->Owner = CatchFrames.Own(&block->Held);
            return block + 1;
        }

        internal static void Free(void* memory)
        {
            if (memory == null) return;
            Header* block = (Header*)memory - 1;
            CatchFrames.Disown(block->Owner, block);
            NativeMemory.Free(block);
        }

        // Has the mark free an object from the heap, until Free(the result).
        // 0, and nothing to undo, in a program that catches nothing.
        internal static nint Hold(object obj)
        {
            if (CatchFrames.s_throw == null) return 0;
            void* hold = Alloc(0, 1);
            ((Header*)hold - 1)->Held.Object = CompilerServices.Unsafe.As<object, nint>(ref obj);
            return (nint)hold;
        }

        internal static void Release(nint hold) => Free((void*)hold);
    }
}
