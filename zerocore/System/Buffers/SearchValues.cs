namespace System.Buffers;

public static class SearchValues
{
    public static SearchValues<byte> Create(ReadOnlySpan<byte> values) => new Bytes(values);
    public static SearchValues<char> Create(ReadOnlySpan<char> values) => new Chars(values);

    public static SearchValues<string> Create(ReadOnlySpan<string> values, StringComparison comparisonType)
    {
        if (comparisonType != StringComparison.Ordinal && comparisonType != StringComparison.OrdinalIgnoreCase)
            throw new ArgumentException("Only ordinal comparisons are supported.", nameof(comparisonType));
        foreach (var value in values)
            if (value is null) throw new ArgumentNullException(nameof(values));
        return new Strings(values, comparisonType);
    }

    internal sealed class Strings : SearchValues<string>
    {
        internal readonly string[] Values;
        internal readonly StringComparison Comparison;
        internal Strings(ReadOnlySpan<string> values, StringComparison comparison)
        {
            Values = values.ToArray();
            Comparison = comparison;
        }
        public override bool Contains(string value)
        {
            foreach (string candidate in Values)
                if (string.Equals(value, candidate, Comparison)) return true;
            return false;
        }
    }

    private sealed class Bytes : SearchValues<byte>
    {
        private readonly uint[] _bits = new uint[8];
        internal Bytes(ReadOnlySpan<byte> values)
        {
            foreach (byte b in values) _bits[b >> 5] |= 1u << (b & 31);
        }
        public override bool Contains(byte value) => (_bits[value >> 5] & (1u << (value & 31))) != 0;
    }

    private sealed class Chars : SearchValues<char>
    {
        private readonly uint[] _bits;
        internal Chars(ReadOnlySpan<char> values)
        {
            int max = 0;
            foreach (char c in values) if (c > max) max = c;
            _bits = new uint[(max >> 5) + 1];
            foreach (char c in values) _bits[c >> 5] |= 1u << (c & 31);
        }
        public override bool Contains(char value) => (value >> 5) < _bits.Length &&
            (_bits[value >> 5] & (1u << (value & 31))) != 0;
    }
}

public abstract class SearchValues<T> where T : System.IEquatable<T>?
{
    internal SearchValues() { }
    public abstract bool Contains(T value);
}
