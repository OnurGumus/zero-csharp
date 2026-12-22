using System;
using System.Runtime;
using System.Runtime.InteropServices;

// Native memory a method holds only until it returns (a path too long for
// its stack buffer): an array or a string would stay for good. The method
// frees it in a finally block, or before.
//
// In zero mode a throw jumps over that, so the innermost Catch.Run's mark
// holds the block too, and frees it then (CatchFrames.Own). It needs no
// memory of its own for that, which could run out: its list goes through the
// blocks' first words.
struct HeldMemory
{
    unsafe byte* _block;
    unsafe CatchFrame* _owner;

    // Room for length chars, not cleared. Frees what was there before.
    internal Span<char> Chars(int length)
    {
        unsafe { return new Span<char>(Allocate((nuint)length, sizeof(char)), length); } // SAFETY: made with room for them
    }

    unsafe void* Allocate(nuint count, int size)
    {
        Free();
        unsafe
        {
            // SAFETY: a word more than asked for, for the mark's list; the
            // block is freed once, by Free or by the mark after a throw.
            _block = (byte*)NativeMemory.Alloc(count + (nuint)(sizeof(void*) / size), (nuint)size);
            _owner = CatchFrames.Own(_block);
            return _block + sizeof(void*);
        }
    }

    internal void Free()
    {
        unsafe
        {
            // SAFETY: from Allocate, and taken off the mark's list first.
            if (_block == null)
                return;
            CatchFrames.Disown(_owner, _block);
            NativeMemory.Free(_block);
            _block = null;
        }
    }
}
