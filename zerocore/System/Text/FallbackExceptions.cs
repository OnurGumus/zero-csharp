#nullable enable annotations
namespace System.Text
{
    public sealed class DecoderFallbackException : ArgumentException
    {
        public byte[]? BytesUnknown { get; }
        public int Index { get; }

        public DecoderFallbackException() { }
        public DecoderFallbackException(string message) : base(message) { }

        internal DecoderFallbackException(byte[] bytes, int index)
            : base("Unable to translate bytes " + Describe(bytes) + " at index "
                + index.ToString() + " from specified code page to Unicode.")
        {
            BytesUnknown = bytes;
            Index = index;
        }

        private static string Describe(byte[] bytes)
        {
            const string Hex = "0123456789ABCDEF";
            Span<char> text = stackalloc char[bytes.Length * 4];
            for (int i = 0; i < bytes.Length; i++)
            {
                text[i * 4] = '[';
                text[i * 4 + 1] = Hex[bytes[i] >> 4];
                text[i * 4 + 2] = Hex[bytes[i] & 15];
                text[i * 4 + 3] = ']';
            }
            return new string(text);
        }
    }

    public sealed class EncoderFallbackException : ArgumentException
    {
        public char CharUnknown { get; }
        public int Index { get; }

        // UTF-8, UTF-16 and UTF-32 can encode every valid surrogate pair.
        public char CharUnknownHigh => '\0';
        public char CharUnknownLow => '\0';
        public bool IsUnknownSurrogate() => false;

        public EncoderFallbackException() { }
        public EncoderFallbackException(string message) : base(message) { }

        internal EncoderFallbackException(char value, int index)
            : base(@"Unable to translate Unicode character \\u" + ((int)value).ToString("X4")
                + " at index " + index.ToString() + " to specified code page.")
        {
            CharUnknown = value;
            Index = index;
        }
    }
}
