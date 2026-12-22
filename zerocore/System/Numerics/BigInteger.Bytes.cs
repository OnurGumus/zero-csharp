namespace System.Numerics;

public readonly partial struct BigInteger
{
    public BigInteger(byte[] value)
        : this(new ReadOnlySpan<byte>(value ?? throw new ArgumentNullException(nameof(value)))) { }

    public BigInteger(ReadOnlySpan<byte> value, bool isUnsigned = false, bool isBigEndian = false)
    {
        int length = value.Length;
        if (length == 0) { this = Zero; return; }

        bool negative = !isUnsigned && (value[isBigEndian ? 0 : length - 1] & 128) != 0;
        int size = 1 + (length - 1) / 4;
        Span<uint> words = size <= 64 ? stackalloc uint[size] : new uint[size];
        // Read the most significant byte first. Sign extend the partial
        // high word. Four more shifts replace it completely for each word.
        uint word = negative ? uint.MaxValue : 0;
        for (int i = length - 1; i >= 0; i--)
        {
            word = (word << 8) | value[NumberBounds.ByteIndex(i, length, isBigEndian)];
            if ((i & 3) == 0) words[i / 4] = word;
        }
        this = FromWords(words, negative);
    }

    // Every base-10^9 digit fits in 30 bits, leaving room for the sign.
    // The bit length excludes the infinite run of sign bits, including
    // all bits for zero and minus one.
    private long WriteAndMeasure(Span<uint> words)
    {
        WriteWords(words);
        uint sign = Sign < 0 ? uint.MaxValue : 0;
        int n = words.Length;
        while (n > 0 && words[n - 1] == sign) n--;
        return n == 0 ? 0 : 32L * n - BitOperations.LeadingZeroCount(words[n - 1] ^ sign);
    }

    public long GetBitLength()
    {
        Span<uint> words = _length <= 64 ? stackalloc uint[_length] : new uint[_length];
        return WriteAndMeasure(words);
    }

    private int ByteCount(long bits, bool isUnsigned)
    {
        if (isUnsigned && Sign < 0)
            throw new OverflowException("Negative values do not have an unsigned representation.");
        // Signed output needs a sign bit. Both encodings use one byte for zero.
        return checked((int)(1 + (isUnsigned && bits != 0 ? bits - 1 : bits) / 8));
    }

    public int GetByteCount(bool isUnsigned = false) => ByteCount(GetBitLength(), isUnsigned);

    public byte[] ToByteArray() => ToByteArray(false, false);

    public byte[] ToByteArray(bool isUnsigned = false, bool isBigEndian = false)
    {
        Span<uint> words = _length <= 64 ? stackalloc uint[_length] : new uint[_length];
        int count = ByteCount(WriteAndMeasure(words), isUnsigned);
        var bytes = new byte[count];
        WriteBytes(words, bytes, isBigEndian);
        return bytes;
    }

    public bool TryWriteBytes(Span<byte> destination, out int bytesWritten,
        bool isUnsigned = false, bool isBigEndian = false)
    {
        Span<uint> words = _length <= 64 ? stackalloc uint[_length] : new uint[_length];
        int count = ByteCount(WriteAndMeasure(words), isUnsigned);
        if (destination.Length < count) { bytesWritten = 0; return false; }
        WriteBytes(words, destination.Slice(0, count), isBigEndian);
        bytesWritten = count;
        return true;
    }

    private static void WriteBytes(ReadOnlySpan<uint> words, Span<byte> bytes, bool bigEndian)
    {
        if (words.Length == 0) { bytes[0] = 0; return; }
        for (int i = 0; i < bytes.Length; i++)
            bytes[NumberBounds.ByteIndex(i, bytes.Length, bigEndian)] =
                (byte)(words[i / 4] >> ((i & 3) * 8));
    }
}
