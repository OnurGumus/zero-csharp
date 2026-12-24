using System;
using System.Runtime;

// Native memory a method holds only until it returns (a path too long for
// its stack buffer, a file being decoded): an array or a string would stay
// for good. The method frees it in a finally block, or before. In zero mode a
// throw jumps over that, and Catch.Run frees it (zerocore's HeldMemory).
struct HeldRoom
{
    unsafe void* _memory;

    // Room for length chars or bytes, not cleared. Frees what was there before.
    internal Span<char> Chars(int length)
    {
        unsafe { return new Span<char>(Allocate(length, sizeof(char)), length); } // SAFETY: made with room for them
    }

    internal Span<byte> Bytes(int length)
    {
        unsafe { return new Span<byte>(Allocate(length, sizeof(byte)), length); } // SAFETY: made with room for them
    }

    // Bytes(length), starting with what's in data, the Bytes it had so far.
    internal Span<byte> Grow(ReadOnlySpan<byte> data, int length)
    {
        HeldRoom bigger = default;
        Span<byte> room = bigger.Bytes(length);
        data.CopyTo(room);
        Free();
        this = bigger;
        return room;
    }

    unsafe void* Allocate(int count, int size)
    {
        Free();
        unsafe { return _memory = HeldMemory.Alloc(count, size); } // SAFETY: freed once, by Free or after a throw
    }

    internal void Free()
    {
        unsafe
        {
            HeldMemory.Free(_memory); // SAFETY: from Allocate, or null
            _memory = null;
        }
    }
}
