// The properties scripts/prove/check.sh proves for every input.
//
// Each [Prove] method returns true for every argument, or Z3 names one where
// it doesn't. Write the reference the plain way (a bit at a time, a loop
// with a constant bound): it is the specification, and the code under test
// is the clever one. Prove.Assume(c) limits the inputs.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

/// <summary>Checks a specification for every allowed input. A Boolean result must be true.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class ProveAttribute : Attribute;

[AttributeUsage(AttributeTargets.Method)]
sealed class ConcurrentProveAttribute : Attribute;

/// <summary>Expects a counterexample. To expect a skip, prefix the reason with <c>skipped:</c> and a space.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class ProveFailsAttribute(string? reason = null) : Attribute
{
    /// <summary>Text the expected diagnostic must contain, or null to accept any counterexample.</summary>
    public string? Reason { get; } = reason;
}

// Its span and array inputs are in separate memory: what it calls requires
// that (Base64's source and destination may not overlap). Without it, a
// spec that writes memory can't take two, as they could be one. A call to
// a method with a contract and this mark must pass it separate spans.
/// <summary>Requires separate storage for span and array inputs.</summary>
[AttributeUsage(AttributeTargets.Method)]
sealed class SeparateInputsAttribute : Attribute;

/// <summary>Marks assumptions and proof obligations for DotNetProve. These methods perform no runtime checks.</summary>
static class Prove
{
    // The prover schedules the two delegates. Never run them sequentially.
    public static (T, U) Concurrent<T, U>(Func<T> first, Func<U> second) =>
        throw new NotSupportedException("Prove.Concurrent is a proof marker");

    /// <summary>Restricts the proof to paths where <paramref name="c"/> holds.</summary>
    /// <remarks>
    /// The prover takes this condition as true when checking the current method.
    /// If it appears in the method's contract block, checked callers must establish it.
    /// </remarks>
    public static void Assume([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool c) { }

    /// <summary>States a condition that must hold before each loop test, including the final test.</summary>
    /// <remarks>
    /// Put invariants first in the loop body, followed by <c>Prove.Decreases</c>.
    /// </remarks>
    public static void Invariant(bool condition) { }

    /// <summary>Gives a termination measure for recursion or a loop.</summary>
    /// <remarks>
    /// Use a nonnegative value that strictly decreases on each recursive call or return to the loop test.
    /// </remarks>
    public static void Decreases(long measure) { }

    /// <summary>Limits the proof to inputs where <paramref name="length"/> is at most <paramref name="max"/>.</summary>
    /// <remarks>
    /// Use this bound to unroll a loop. The result says nothing about longer inputs.
    /// </remarks>
    public static void UpTo(int length, int max) { }
}

static class Specs
{
    [Prove, NoAlloc]
    static bool CountNext(int count)
    {
        Prove.Assume(count >= 0 && count < int.MaxValue);
        return Seq.IncrementCount(count) == (long)count + 1;
    }

    [MustThrow(typeof(OverflowException))]
    static void CountRejectsOverflow() => Seq.IncrementCount(int.MaxValue);

    // ---- references

    static int RefPopCount(ulong v, int bits)
    {
        int count = 0;
        for (int i = 0; i < bits; i++)
            if (((v >> i) & 1) != 0)
                count++;
        return count;
    }

    static int RefLeadingZeros(ulong v, int bits)
    {
        int count = 0;
        for (int i = bits - 1; i >= 0; i--)
        {
            if (((v >> i) & 1) != 0)
                break;
            count++;
        }
        return count;
    }

    static int RefTrailingZeros(ulong v, int bits)
    {
        int count = 0;
        for (int i = 0; i < bits; i++)
        {
            if (((v >> i) & 1) != 0)
                break;
            count++;
        }
        return count;
    }

    // ---- System.Numerics.BitOperations: the software paths

    [Prove] static bool PopCount32(uint v) => BitOperations.PopCount(v) == RefPopCount(v, 32);
    [Prove] static bool PopCount64(ulong v) => BitOperations.PopCount(v) == RefPopCount(v, 64);
    [Prove] static bool PopCountNative(nuint v) => BitOperations.PopCount(v) == RefPopCount(v, sizeof(nuint) * 8);

    [Prove] static bool LeadingZeroCount32(uint v) => BitOperations.LeadingZeroCount(v) == RefLeadingZeros(v, 32);
    [Prove] static bool LeadingZeroCount64(ulong v) => BitOperations.LeadingZeroCount(v) == RefLeadingZeros(v, 64);

    [Prove] static bool TrailingZeroCount32(uint v) => BitOperations.TrailingZeroCount(v) == RefTrailingZeros(v, 32);
    [Prove] static bool TrailingZeroCount64(ulong v) => BitOperations.TrailingZeroCount(v) == RefTrailingZeros(v, 64);

    // .NET: the position of the highest set bit, 0 for 0.
    [Prove] static bool Log2_32(uint v) => BitOperations.Log2(v) == (v == 0 ? 0 : 31 - RefLeadingZeros(v, 32));
    [Prove] static bool Log2_64(ulong v) => BitOperations.Log2(v) == (v == 0 ? 0 : 63 - RefLeadingZeros(v, 64));

    [Prove] static bool IsPow2_Int(int v) => BitOperations.IsPow2(v) == (v > 0 && RefPopCount((uint)v, 32) == 1);
    [Prove] static bool IsPow2_ULong(ulong v) => BitOperations.IsPow2(v) == (RefPopCount(v, 64) == 1);

    // .NET: the smallest power of 2 not below v; 0 for 0 and above 2^31.
    [Prove]
    static bool RoundUpToPowerOf2_32(uint v)
    {
        uint r = BitOperations.RoundUpToPowerOf2(v);
        if (v == 0 || v > 1u << 31)
            return r == 0;
        return RefPopCount(r, 32) == 1 && r >= v && r / 2 < v;
    }

    [Prove]
    static bool RoundUpToPowerOf2_64(ulong v)
    {
        ulong r = BitOperations.RoundUpToPowerOf2(v);
        if (v == 0 || v > 1ul << 63)
            return r == 0;
        return RefPopCount(r, 64) == 1 && r >= v && r / 2 < v;
    }

    // Counts are taken modulo the width, so any int is a valid count.
    [Prove]
    static bool RotateLeft32(uint v, int k)
    {
        int s = k & 31;
        uint expected = 0;
        for (int i = 0; i < 32; i++)
            if (((v >> i) & 1) != 0)
                expected |= 1u << ((i + s) & 31);
        return BitOperations.RotateLeft(v, k) == expected;
    }

    [Prove]
    static bool RotateLeft64(ulong v, int k)
    {
        int s = k & 63;
        ulong expected = 0;
        for (int i = 0; i < 64; i++)
            if (((v >> i) & 1) != 0)
                expected |= 1ul << ((i + s) & 63);
        return BitOperations.RotateLeft(v, k) == expected;
    }

    // With RotateLeft proved against the reference, the round trips prove
    // RotateRight is its inverse.
    [Prove] static bool RotateRoundTrip32(uint v, int k) => BitOperations.RotateRight(BitOperations.RotateLeft(v, k), k) == v;
    [Prove] static bool RotateRoundTrip64(ulong v, int k) => BitOperations.RotateRight(BitOperations.RotateLeft(v, k), k) == v;

    // ---- System.Array

    // The null check must come before checking the range.
    [MustThrow(typeof(ArgumentNullException))]
    static void ClearRejectsNull(int index, int length) =>
        Array.Clear(null!, index, length);

    [MustThrow(typeof(ArgumentNullException))]
    static void ReverseRejectsNull(int index, int length) => Array.Reverse(null!, index, length);

    [MustThrow(typeof(ArgumentNullException))]
    static void ReverseTypedRejectsNull(int index, int length) => Array.Reverse<int>(null!, index, length);

    [Prove]
    static bool ReverseThree(int a, int b, int c)
    {
        int[] items = [a, b, c];
        Array.Reverse(items);
        return items[0] == c && items[1] == b && items[2] == a;
    }

    [Prove]
    static bool ReverseMiddle(int a, int b, int c, int d)
    {
        int[] items = [a, b, c, d];
        Array.Reverse(items, 1, 2);
        return items[0] == a && items[1] == c && items[2] == b && items[3] == d;
    }

    // ---- The check itself: checked arithmetic and conversions

    // Checked 64-bit arithmetic works at 128 bits: -1 must stay -1 there.
    [Prove] static bool CheckedAddMinusOne(long x) { Prove.Assume(x != long.MinValue); return checked(x + -1L) == x - 1; }
    [ProveFails] static bool CheckedAddMinusOneOverflows(long x) => checked(x + -1L) == x - 1;
    [ProveFails] static bool CheckedMulOverflows(ulong x) => checked(x * 3) / 3 == x;

    [Prove] static bool CheckedNarrow(int v) { Prove.Assume(v >= 0 && v <= 255); return checked((byte)v) == v; }
    [ProveFails] static bool CheckedNarrowOverflows(int v) => checked((byte)v) == (v & 0xFF);
    [Prove] static bool CheckedWiden(int v) { Prove.Assume(v >= 0); return checked((ulong)v) == (ulong)(long)v; }
    [ProveFails] static bool CheckedWidenNegative(int v) => checked((ulong)v) != 0 || v == 0;
    [ProveFails] static bool CheckedUnsignedToInt(uint v) => checked((int)v) >= 0;

    // A planted mistake: the check must name an input.
    [ProveFails] static bool WrongPopCount(uint v) => BitOperations.PopCount(v) == RefPopCount(v & 0x7FFFFFFF, 32);
    // Debug.Assert without a message passes null for it.
    [ProveFails] static bool AssertWithoutMessage(uint v) { System.Diagnostics.Debug.Assert(v != 7); return true; }

    // ---- System.Buffers.Binary.BinaryPrimitives: spans of any length

    static int BigEndian32(ReadOnlySpan<byte> s) => s[0] << 24 | s[1] << 16 | s[2] << 8 | s[3];

    // Reads exactly the four bytes, for every span that has them: no read
    // outside the span (Load is an unchecked Unsafe.ReadUnaligned).
    [Prove]
    static bool ReadInt32BigEndian(ReadOnlySpan<byte> s)
    {
        Prove.Assume(s.Length >= 4);
        return BinaryPrimitives.ReadInt32BigEndian(s) == BigEndian32(s);
    }

    [Prove]
    static bool TryReadInt32BigEndian(ReadOnlySpan<byte> s)
    {
        bool ok = BinaryPrimitives.TryReadInt32BigEndian(s, out int v);
        return ok == (s.Length >= 4) && (ok ? v == BigEndian32(s) : v == 0);
    }

    [Prove]
    static bool ReadUInt16LittleEndian(ReadOnlySpan<byte> s)
    {
        Prove.Assume(s.Length >= 2);
        return BinaryPrimitives.ReadUInt16LittleEndian(s) == (s[0] | s[1] << 8);
    }

    // Too short: it must stop the program (FailFast), not read past the end.
    // Only zerocore's code runs here, so only its own check can fail it.
    [ProveFails("calls FailFast")]
    static bool ReadInt32BigEndianTooShort(ReadOnlySpan<byte> s)
    {
        Prove.Assume(s.Length < 4);
        _ = BinaryPrimitives.ReadInt32BigEndian(s);
        return true;
    }

    // docs:prove-write
    // Writes exactly the four bytes, for every span that has room: no write
    // outside the span (Store is an unchecked Unsafe.WriteUnaligned).
    [Prove]
    static bool WriteInt32BigEndian(Span<byte> s, int v)
    {
        Prove.Assume(s.Length >= 4);
        BinaryPrimitives.WriteInt32BigEndian(s, v);
        return BigEndian32(s) == v;
    }
    // docs:end

    [Prove]
    static bool WriteUInt16LittleEndianKeepsTheRest(Span<byte> s, ushort v)
    {
        Prove.Assume(s.Length >= 3);
        byte third = s[2];
        BinaryPrimitives.WriteUInt16LittleEndian(s, v);
        return (s[0] | s[1] << 8) == v && s[2] == third;
    }

    // Too short: false, and the span is left as it was.
    [Prove]
    static bool TryWriteInt32BigEndian(Span<byte> s, int v)
    {
        byte b0 = s.Length > 0 ? s[0] : (byte)0, b1 = s.Length > 1 ? s[1] : (byte)0, b2 = s.Length > 2 ? s[2] : (byte)0;
        bool ok = BinaryPrimitives.TryWriteInt32BigEndian(s, v);
        if (ok != (s.Length >= 4))
            return false;
        return ok ? BigEndian32(s) == v
            : (s.Length < 1 || s[0] == b0) && (s.Length < 2 || s[1] == b1) && (s.Length < 3 || s[2] == b2);
    }

    // docs:prove-fails
    [ProveFails("calls FailFast")]
    static bool WriteInt32BigEndianTooShort(Span<byte> s, int v)
    {
        Prove.Assume(s.Length < 4);
        BinaryPrimitives.WriteInt32BigEndian(s, v);
        return true;
    }
    // docs:end

    // A planted mistake: a write one int past the end must be caught.
    [ProveFails("writes outside its memory")]
    static bool WritesPastTheEnd(Span<byte> s, int v)
    {
        Prove.Assume(s.Length >= 4);
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref MemoryMarshal.GetReference(s), s.Length - 3), v);
        return true;
    }

    // A span over native memory can be 2 GB or more on a 32-bit target...
    [ProveFails("returns false")]
    static bool SpansReach2GB(Span<int> s) => s.Length < (1 << 29);

    // ...but never past the address space.
    [Prove]
    static bool SpanFitsTheAddressSpace(Span<int> s) => sizeof(nint) == 8 || s.Length < (1 << 30);

    // Two indexes of one span are two addresses, on 32-bit targets too: no
    // span is so big that its offsets wrap around.
    [Prove]
    static bool IndexesDontAlias(Span<int> s, int i, int j)
    {
        Prove.Assume(i >= 0 && i < j && j < s.Length);
        return !Unsafe.AreSame(ref s[i], ref s[j]);
    }

    // default(Span<T>) set through the local's address (ldloca, initobj).
    [Prove]
    static bool DefaultSpanIsEmpty()
    {
        Span<int> s = default;
        return s.Length == 0 && s.IsEmpty;
    }

    // Ref arithmetic wraps at the native width: on a 32-bit target 2^30 ints
    // further is 2^32 bytes, the same address.
    [Prove]
    static bool RefAddWrapsOn32Bit(Span<int> s)
    {
        ref int r = ref MemoryMarshal.GetReference(s);
        bool same = Unsafe.AreSame(ref Unsafe.Add(ref r, 1 << 30), ref r);
        return same == (sizeof(nint) == 4);
    }

    // A planted mistake: big-endian isn't little-endian (the counterexample
    // shows the bytes, so the check sees the span's contents).
    [ProveFails("returns false")]
    static bool BigEndianIsLittle(ReadOnlySpan<byte> s)
    {
        Prove.Assume(s.Length >= 4);
        return BinaryPrimitives.ReadInt32BigEndian(s) == BinaryPrimitives.ReadInt32LittleEndian(s);
    }

    // A planted mistake: reading one byte past the end must be caught.
    [ProveFails("reads outside its memory")]
    static bool ReadsPastTheEnd(ReadOnlySpan<byte> s)
    {
        Prove.Assume(s.Length >= 1);
        return System.Runtime.CompilerServices.Unsafe.Add(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(s), s.Length) != 0 || true;
    }

    // ---- System.Buffers.Text.Base64: loops over the input, so bounded
    //
    // Every read and write is checked, including Base64Core.Get's unchecked
    // Unsafe.Add, whose comment says "the callers keep index below
    // span.Length". The output span may be any length, the input any bytes.

    [Prove, SeparateInputs]
    static bool DecodeStaysInside(ReadOnlySpan<byte> text, Span<byte> data, bool final)
    {
        Prove.UpTo(text.Length, 9);
        Base64.DecodeFromUtf8(text, data, out int consumed, out int written, final);
        return consumed >= 0 && consumed <= text.Length && written >= 0 && written <= data.Length;
    }

    [Prove, SeparateInputs]
    static bool EncodeStaysInside(ReadOnlySpan<byte> data, Span<byte> text, bool final)
    {
        Prove.UpTo(data.Length, 7);
        Base64.EncodeToUtf8(data, text, out int consumed, out int written, final);
        return consumed >= 0 && consumed <= data.Length && written >= 0 && written <= text.Length;
    }

    // Decoding what was encoded gives the bytes back.
    [Prove, SeparateInputs]
    static bool RoundTrip(ReadOnlySpan<byte> data, Span<byte> text, Span<byte> back)
    {
        Prove.UpTo(data.Length, 4);
        Prove.Assume(text.Length >= 8 && back.Length >= 4);
        if (Base64.EncodeToUtf8(data, text, out _, out int written) != OperationStatus.Done)
            return false;
        if (Base64.DecodeFromUtf8(text.Slice(0, written), back, out _, out int n) != OperationStatus.Done || n != data.Length)
            return false;
        for (int i = 0; i < data.Length; i++)
            if (back[i] != data[i])
                return false;
        return true;
    }

    // ---- System.Math

    [Prove]
    static bool ClampInt(int v, int min, int max)
    {
        Prove.Assume(min <= max);
        int r = Math.Clamp(v, min, max);
        return r == (v < min ? min : v > max ? max : v);
    }

    // min above max: zerocore's check (ThrowHelpers.Fail) must stop it.
    [ProveFails("throws")]
    static bool ClampReversed(int v) => Math.Clamp(v, 5, 1) >= 1;

    // .NET throws OverflowException for MinValue (without the Assume, the
    // check reports that throw); every other value has its magnitude.
    [Prove] static bool AbsInt(int v) { Prove.Assume(v != int.MinValue); int r = Math.Abs(v); return r >= 0 && (r == v || r == -v); }
    [Prove] static bool AbsLong(long v) { Prove.Assume(v != long.MinValue); long r = Math.Abs(v); return r >= 0 && (r == v || r == -v); }
    [Prove] static bool AbsShort(short v) { Prove.Assume(v != short.MinValue); short r = Math.Abs(v); return r >= 0 && (r == v || r == -v); }
    [Prove] static bool AbsSByte(sbyte v) { Prove.Assume(v != sbyte.MinValue); sbyte r = Math.Abs(v); return r >= 0 && (r == v || r == -v); }
    // MinValue has no absolute value: Abs throws, as on .NET (it returned
    // MinValue before #452). These fail only by the throw.
    [ProveFails] static bool AbsIntMinValueThrows(int v) { Prove.Assume(v == int.MinValue); _ = Math.Abs(v); return true; }
    [ProveFails] static bool AbsLongMinValueThrows(long v) { Prove.Assume(v == long.MinValue); _ = Math.Abs(v); return true; }
    [ProveFails] static bool AbsShortMinValueThrows(short v) { Prove.Assume(v == short.MinValue); _ = Math.Abs(v); return true; }
    [ProveFails] static bool AbsSByteMinValueThrows(sbyte v) { Prove.Assume(v == sbyte.MinValue); _ = Math.Abs(v); return true; }
}
