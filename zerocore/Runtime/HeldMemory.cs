using System.Runtime.InteropServices;

namespace System.Runtime
{
    // A native buffer used across code that can throw. In zero mode a throw
    // skips finally blocks, so the innermost Catch.Run mark holds the buffer
    // too, and frees it if Free wasn't reached (CatchFrames.Own).
    internal static unsafe class HeldMemory
    {
        private struct Header
        {
            public void* Next;          // the mark's list link: first, as Own wants it
            public CatchFrame* Owner;
        }

        internal static void* Alloc(int count, int size)
        {
            Header* block = (Header*)NativeMemory.Alloc(checked((nuint)count * (nuint)size + (nuint)sizeof(Header)));
            block->Owner = CatchFrames.Own(block);
            return block + 1;
        }

        internal static void Free(void* memory)
        {
            if (memory == null) return;
            Header* block = (Header*)memory - 1;
            CatchFrames.Disown(block->Owner, block);
            NativeMemory.Free(block);
        }
    }
}
