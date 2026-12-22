namespace System.Text;

// A count operation uses a copy of the pending input. Only a successful
// conversion advances the state. The encoding still owns fallback policy.
public sealed class Encoder
{
    private readonly Encoding _encoding;
    private char _pending;
    internal Encoder(Encoding encoding) => _encoding = encoding;
    public void Reset() => _pending = default;

    public int GetByteCount(ReadOnlySpan<char> chars, bool flush)
    {
        ConvertCore(chars, default, flush, true, out _, out int count, out _);
        return count;
    }
    public int GetByteCount(char[] chars, int index, int count, bool flush) =>
        GetByteCount(new ReadOnlySpan<char>(chars ?? throw new ArgumentNullException(nameof(chars)), index, count), flush);
    public int GetBytes(ReadOnlySpan<char> chars, Span<byte> bytes, bool flush)
    {
        Convert(chars, bytes, flush, out _, out int count, out bool complete);
        if (!complete) throw new ArgumentException("The output byte buffer is too small.");
        return count;
    }
    public int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex, bool flush) =>
        GetBytes(new ReadOnlySpan<char>(chars ?? throw new ArgumentNullException(nameof(chars)), charIndex, charCount),
            new Span<byte>(bytes ?? throw new ArgumentNullException(nameof(bytes))).Slice(byteIndex), flush);
    public void Convert(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex,
        int byteCount, bool flush, out int charsUsed, out int bytesUsed, out bool completed) =>
        Convert(new ReadOnlySpan<char>(chars ?? throw new ArgumentNullException(nameof(chars)), charIndex, charCount),
            new Span<byte>(bytes ?? throw new ArgumentNullException(nameof(bytes)), byteIndex, byteCount),
            flush, out charsUsed, out bytesUsed, out completed);
    public void Convert(ReadOnlySpan<char> chars, Span<byte> bytes, bool flush,
        out int charsUsed, out int bytesUsed, out bool completed) =>
        ConvertCore(chars, bytes, flush, false, out charsUsed, out bytesUsed, out completed);

    private void ConvertCore(ReadOnlySpan<char> chars, Span<byte> bytes, bool flush, bool countOnly,
        out int charsUsed, out int bytesUsed, out bool completed)
    {
        charsUsed = bytesUsed = 0;
        char pending = _pending;
        Span<char> pair = stackalloc char[2];
        while (pending != 0 || charsUsed < chars.Length)
        {
            int take = pending == 0 ? 1 : 0;
            pair[0] = pending == 0 ? chars[charsUsed] : pending;
            int length = 1;
            if (!_encoding.IsSingleByte && char.IsHighSurrogate(pair[0]))
            {
                if (charsUsed + take == chars.Length && !flush)
                {
                    pending = pair[0];
                    charsUsed += take;
                    break;
                }
                if (charsUsed + take < chars.Length && char.IsLowSurrogate(chars[charsUsed + take]))
                {
                    pair[1] = chars[charsUsed + take++];
                    length++;
                }
            }
            // Where the scalar starts in this block: negative if in an earlier one.
            int at = pending == 0 ? charsUsed : charsUsed - 1;
            // A strict encoding may throw: .NET's UTF-8 forgets the old half then.
            if (!countOnly && _encoding.CodePage == 65001) _pending = default;
            if (countOnly)
                bytesUsed = checked(bytesUsed + _encoding.GetByteCount(pair.Slice(0, length), at));
            else if (_encoding.TryGetBytes(pair.Slice(0, length), bytes.Slice(bytesUsed), at, out int written))
                bytesUsed += written;
            else
            {
                if (bytesUsed == 0) throw new ArgumentException("The output byte buffer is too small.");
                break;
            }
            pending = default;
            charsUsed += take;
        }
        completed = charsUsed == chars.Length && (!flush || pending == 0);
        if (!countOnly) _pending = pending;
    }
}

public sealed class Decoder
{
    private readonly Encoding _encoding;
    // At most three bytes of an incomplete UTF-8, UTF-16 or UTF-32 scalar.
    private readonly byte[] _pending = new byte[3];
    private int _length;
    internal bool HasState => _length != 0;
    internal Decoder(Encoding encoding) => _encoding = encoding;
    public void Reset() => _length = 0;

    public int GetCharCount(ReadOnlySpan<byte> bytes, bool flush)
    {
        ConvertCore(bytes, default, flush, true, out _, out int count, out _);
        return count;
    }
    public int GetCharCount(byte[] bytes, int index, int count, bool flush = false) =>
        GetCharCount(new ReadOnlySpan<byte>(bytes ?? throw new ArgumentNullException(nameof(bytes)), index, count), flush);
    public int GetChars(ReadOnlySpan<byte> bytes, Span<char> chars, bool flush)
    {
        ConvertCore(bytes, chars, flush, false, out _, out int count, out bool complete, allowPartial: false);
        if (!complete) throw new ArgumentException("The output char buffer is too small.");
        return count;
    }
    public int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex, bool flush = false) =>
        GetChars(new ReadOnlySpan<byte>(bytes ?? throw new ArgumentNullException(nameof(bytes)), byteIndex, byteCount),
            new Span<char>(chars ?? throw new ArgumentNullException(nameof(chars))).Slice(charIndex), flush);
    public void Convert(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex,
        int charCount, bool flush, out int bytesUsed, out int charsUsed, out bool completed) =>
        Convert(new ReadOnlySpan<byte>(bytes ?? throw new ArgumentNullException(nameof(bytes)), byteIndex, byteCount),
            new Span<char>(chars ?? throw new ArgumentNullException(nameof(chars)), charIndex, charCount),
            flush, out bytesUsed, out charsUsed, out completed);
    public void Convert(ReadOnlySpan<byte> bytes, Span<char> chars, bool flush,
        out int bytesUsed, out int charsUsed, out bool completed) =>
        ConvertCore(bytes, chars, flush, false, out bytesUsed, out charsUsed, out completed);

    // Return the length of the first scalar or maximal invalid prefix.
    // A length beyond the available bytes means more input is needed.
    private int Width(ReadOnlySpan<byte> data)
    {
        int page = _encoding.CodePage;
        if (page == 12000 || page == 12001) return 4;
        if (page == 1200 || page == 1201)
        {
            int high = page == 1200 ? 1 : 0;
            if (data.Length < 2 || (data[high] & 0xfc) != 0xd8) return 2;
            return data.Length < 4 || (data[2 + high] & 0xfc) == 0xdc ? 4 : 2;
        }
        if (page != 65001) return 1;
        int b = data[0];
        if (b < 0xc2 || b > 0xf4) return 1;
        int width = b < 0xe0 ? 2 : b < 0xf0 ? 3 : 4;
        for (int i = 1; i < width && i < data.Length; i++)
        {
            int c = data[i];
            if (c < 0x80 || c > 0xbf) return i;
            if (i == 1 && ((b == 0xe0 && c < 0xa0) || (b == 0xed && c >= 0xa0) ||
                           (b == 0xf0 && c < 0x90) || (b == 0xf4 && c >= 0x90))) return 1;
        }
        return width;
    }

    private void ConvertCore(ReadOnlySpan<byte> bytes, Span<char> chars, bool flush, bool countOnly,
        out int bytesUsed, out int charsUsed, out bool completed, bool allowPartial = true)
    {
        bytesUsed = charsUsed = 0;
        Span<byte> data = stackalloc byte[4];
        int pending = _length;
        new ReadOnlySpan<byte>(_pending, 0, pending).CopyTo(data);
        while (pending > 0 || bytesUsed < bytes.Length)
        {
            int take = Math.Min(4 - pending, bytes.Length - bytesUsed);
            bytes.Slice(bytesUsed, take).CopyTo(data.Slice(pending));
            int available = pending + take;
            int width = Width(data.Slice(0, available));
            bool cut = width > available;
            if (cut)
            {
                if (!flush)
                {
                    pending = available;
                    bytesUsed += take;
                    break;
                }
                // Half a unit after a high surrogate is a second error.
                width = available == 3 && _encoding.CodePage is (1200 or 1201) ? 2 : available;
            }
            // Where the scalar starts in this block: negative if in an earlier one.
            // For a lone high surrogate, .NET gives the place after it.
            int at = bytesUsed - pending;
            if (width == 2 && available > 2 && _encoding.CodePage is (1200 or 1201) &&
                (data[_encoding.CodePage == 1200 ? 1 : 0] & 0xfc) == 0xd8) at += available - 2;
            // A strict encoding may throw. .NET's UTF-8 has forgotten the bytes from
            // earlier blocks then if this one completed their character, or the
            // text ended in it, but not if a byte that can't follow them came.
            if (!countOnly && width > pending && _encoding.CodePage == 65001 &&
                (cut || width == (data[0] < 0xe0 ? 2 : data[0] < 0xf0 ? 3 : 4))) _length = 0;
            if (countOnly)
                charsUsed = checked(charsUsed + _encoding.GetCharCount(data.Slice(0, width), at));
            else if (_encoding.TryGetChars(data.Slice(0, width), chars.Slice(charsUsed), at, out int written))
                charsUsed += written;
            else
            {
                // Too small a buffer isn't an error in the text.
                if (!countOnly && charsUsed == 0) _length = pending;
                if (charsUsed == 0) throw new ArgumentException("The output char buffer is too small.");
                break;
            }
            if (width < pending)
            {
                pending -= width;
                data.Slice(width, pending).CopyTo(data);
            }
            else
            {
                bytesUsed += width - pending;
                pending = 0;
            }
        }
        completed = bytesUsed == bytes.Length && (!flush || pending == 0);
        // On GetChars overflow .NET's UTF-16 and UTF-32 decoders retain
        // their original prefix. UTF-8 commits a prefix it already emitted.
        if (!countOnly && (completed || allowPartial || _encoding.CodePage == 65001))
        {
            _length = pending;
            data.Slice(0, pending).CopyTo(_pending);
        }
    }
}
