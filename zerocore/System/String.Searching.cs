#nullable enable annotations
using Internal.Runtime.CompilerHelpers;
using System.Runtime.CompilerServices;
using System.Text;

namespace System
{
    // string's searching members and the small ones around them, with .NET 11's
    // overloads, checks and answers (dotnet/runtime's String.Searching.cs). The
    // char overloads without a StringComparison are ordinal, and so are the Rune
    // ones and Contains(string). StartsWith, EndsWith, IndexOf and LastIndexOf
    // with a string and no StringComparison use the current culture, which is
    // ordinal until a program sets CurrentCulture (see StringOps). None of the
    // searches allocate.
    public sealed partial class String
    {
        /// <summary>The empty string, "".</summary>
        [Intrinsic]
        public static readonly string Empty = "";

        /// <summary>Whether the string is null, empty, or only whitespace (char.IsWhiteSpace).</summary>
        public static bool IsNullOrWhiteSpace([System.Diagnostics.CodeAnalysis.NotNullWhen(false)] string? value)
        {
            if (value == null)
                return true;
            for (int i = 0; i < value.Length; i++)
                if (!char.IsWhiteSpace(value[i]))
                    return false;
            return true;
        }

        private ReadOnlySpan<char> Slice(int start, int count) => new ReadOnlySpan<char>(ref Unsafe.Add(ref _firstChar, start), count);

        private ReadOnlySpan<char> All => new ReadOnlySpan<char>(ref _firstChar, _stringLength);

        // ---- Contains ----

        /// <summary>Whether <paramref name="value"/> occurs in the string, comparing ordinally.</summary>
        public bool Contains(string value)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'value\')");
            return OrdinalIndexOf(All, value.All) >= 0;
        }

        public bool Contains(char value) => IndexOf(value) >= 0;

        public bool Contains(Rune value) => value.IsBmp ? Contains((char)value.Value) : Contains(value, StringComparison.Ordinal);

        public bool Contains(Rune value, StringComparison comparisonType) => IndexOf(value, comparisonType) >= 0;

        // ---- StartsWith and EndsWith ----

        /// <summary>Whether the string starts with <paramref name="value"/>, in the current culture.</summary>
        public bool StartsWith(string value) => StringOps.StartsWithCurrent(this, value);

        /// <summary>Whether the string ends with <paramref name="value"/>, in the current culture.</summary>
        public bool EndsWith(string value) => StringOps.EndsWithCurrent(this, value);

        public bool StartsWith(char value) => _stringLength != 0 && _firstChar == value;

        public bool EndsWith(char value) => _stringLength != 0 && Unsafe.Add(ref _firstChar, _stringLength - 1) == value;

        public unsafe bool StartsWith(char value, StringComparison comparisonType) => StringOps.StartsWith(All, new ReadOnlySpan<char>(&value, 1), comparisonType);

        public unsafe bool EndsWith(char value, StringComparison comparisonType) => StringOps.EndsWith(All, new ReadOnlySpan<char>(&value, 1), comparisonType);

        public bool StartsWith(Rune value)
        {
            if (value.IsBmp)
                return StartsWith((char)value.Value);
            Span<char> chars = stackalloc char[2];
            value.EncodeToUtf16(chars);
            return _stringLength > 1 && _firstChar == chars[0] && Unsafe.Add(ref _firstChar, 1) == chars[1];
        }

        public bool EndsWith(Rune value)
        {
            if (value.IsBmp)
                return EndsWith((char)value.Value);
            Span<char> chars = stackalloc char[2];
            value.EncodeToUtf16(chars);
            return _stringLength > 1 && Unsafe.Add(ref _firstChar, _stringLength - 2) == chars[0] && Unsafe.Add(ref _firstChar, _stringLength - 1) == chars[1];
        }

        public bool StartsWith(Rune value, StringComparison comparisonType)
        {
            Span<char> chars = stackalloc char[2];
            return StringOps.StartsWith(All, chars.Slice(0, value.EncodeToUtf16(chars)), comparisonType);
        }

        public bool EndsWith(Rune value, StringComparison comparisonType)
        {
            Span<char> chars = stackalloc char[2];
            return StringOps.EndsWith(All, chars.Slice(0, value.EncodeToUtf16(chars)), comparisonType);
        }

        // ---- IndexOf: char ----

        /// <summary>The first index of <paramref name="value"/>, or -1.</summary>
        public int IndexOf(char value) => OrdinalIndexOf(All, value);

        public int IndexOf(char value, int startIndex) => IndexOf(value, startIndex, _stringLength - startIndex);

        /// <summary>The first index of <paramref name="value"/> among the <paramref name="count"/> chars from <paramref name="startIndex"/>, or -1.</summary>
        public int IndexOf(char value, int startIndex, int count)
        {
            CheckStartCount(startIndex, count);
            int found = OrdinalIndexOf(Slice(startIndex, count), value);
            return found < 0 ? found : found + startIndex;
        }

        public int IndexOf(char value, int startIndex, StringComparison comparisonType) => IndexOf(value, startIndex, _stringLength - startIndex, comparisonType);

        public int IndexOf(char value, int startIndex, int count, StringComparison comparisonType)
        {
            if (comparisonType == StringComparison.Ordinal)
                return IndexOf(value, startIndex, count);
            if (comparisonType == StringComparison.OrdinalIgnoreCase)
            {
                // .NET checks this one with its own messages (the culture
                // comparisons' come from CompareInfo).
                if (startIndex < 0)
                    RangeFailure.Negative("startIndex", startIndex);
                if (startIndex > _stringLength)
                    RangeFailure.GreaterThan("startIndex", startIndex, _stringLength);
                if (count < 0)
                    RangeFailure.Negative("count", count);
                if (count > _stringLength - startIndex)
                    RangeFailure.GreaterThan("count", count, _stringLength - startIndex);
            }
            return StringOps.IndexOf(this, value, startIndex, count, comparisonType);
        }

        // ---- IndexOf: string ----

        /// <summary>The first index of <paramref name="value"/>, in the current culture, or -1. An empty value is found at 0.</summary>
        public int IndexOf(string value) => StringOps.IndexOfCurrent(this, value, 0, _stringLength);

        public int IndexOf(string value, int startIndex) => StringOps.IndexOfCurrent(this, value, startIndex, _stringLength - startIndex);

        public int IndexOf(string value, int startIndex, int count) => StringOps.IndexOfCurrent(this, value, startIndex, count);

        // ---- IndexOf: Rune (ordinal unless a comparison is given) ----

        public int IndexOf(Rune value) => IndexOf(value, 0, _stringLength, StringComparison.Ordinal);

        public int IndexOf(Rune value, int startIndex) => IndexOf(value, startIndex, _stringLength - startIndex, StringComparison.Ordinal);

        public int IndexOf(Rune value, int startIndex, int count) => IndexOf(value, startIndex, count, StringComparison.Ordinal);

        public int IndexOf(Rune value, StringComparison comparisonType) => IndexOf(value, 0, _stringLength, comparisonType);

        public int IndexOf(Rune value, int startIndex, StringComparison comparisonType) => IndexOf(value, startIndex, _stringLength - startIndex, comparisonType);

        public int IndexOf(Rune value, int startIndex, int count, StringComparison comparisonType)
        {
            if (startIndex < 0)
                RangeFailure.Negative("startIndex", startIndex);
            if (startIndex > _stringLength)
                RangeFailure.GreaterThan("startIndex", startIndex, _stringLength);
            if (count < 0)
                RangeFailure.Negative("count", count);
            if (count > _stringLength - startIndex)
                RangeFailure.GreaterThan("count", count, _stringLength - startIndex);
            Span<char> chars = stackalloc char[2];
            int found = StringOps.IndexOf(Slice(startIndex, count), chars.Slice(0, value.EncodeToUtf16(chars)), comparisonType);
            return found < 0 ? found : found + startIndex;
        }

        // ---- IndexOfAny ----

        /// <summary>The first index of any of <paramref name="anyOf"/>, or -1.</summary>
        public int IndexOfAny(char[] anyOf) => IndexOfAny(anyOf, 0, _stringLength);

        public int IndexOfAny(char[] anyOf, int startIndex) => IndexOfAny(anyOf, startIndex, _stringLength - startIndex);

        public int IndexOfAny(char[] anyOf, int startIndex, int count)
        {
            if (anyOf == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'anyOf\')");
            CheckStartCount(startIndex, count);
            ReadOnlySpan<char> chars = Slice(startIndex, count);
            for (int i = 0; i < chars.Length; i++)
                if (OrdinalIndexOf(anyOf, chars[i]) >= 0)
                    return i + startIndex;
            return -1;
        }

        // ---- LastIndexOf: char ----
        //
        // startIndex is the last char searched, and the count chars ending
        // there are the ones searched, as .NET's.

        /// <summary>The last index of <paramref name="value"/>, or -1.</summary>
        public int LastIndexOf(char value) => OrdinalLastIndexOf(All, value);

        public int LastIndexOf(char value, int startIndex) => LastIndexOf(value, startIndex, startIndex + 1);

        public int LastIndexOf(char value, int startIndex, int count)
        {
            if (_stringLength == 0)
                return -1;
            int from = CheckLastStartCount(startIndex, count);
            int found = OrdinalLastIndexOf(Slice(from, count), value);
            return found < 0 ? found : found + from;
        }

        public int LastIndexOf(char value, StringComparison comparisonType) => LastIndexOf(value, _stringLength - 1, _stringLength, comparisonType);

        public int LastIndexOf(char value, int startIndex, StringComparison comparisonType) => LastIndexOf(value, startIndex, startIndex + 1, comparisonType);

        public int LastIndexOf(char value, int startIndex, int count, StringComparison comparisonType)
        {
            if (_stringLength == 0)
                return -1;
            if (comparisonType == StringComparison.Ordinal)
                return LastIndexOf(value, startIndex, count);
            if (comparisonType == StringComparison.OrdinalIgnoreCase)
            {
                // .NET checks this one strictly: no startIndex == Length, which
                // the culture comparisons take as the last char.
                if (startIndex < 0)
                    RangeFailure.Negative("startIndex", startIndex);
                if (startIndex >= _stringLength)
                    RangeFailure.GreaterThanOrEqual("startIndex", startIndex, _stringLength);
                if (count < 0)
                    RangeFailure.Negative("count", count);
                if (startIndex + 1 - count < 0)
                    RangeFailure.Negative("startSearchAt", startIndex + 1 - count);
            }
            return StringOps.LastIndexOf(this, value, startIndex, count, comparisonType);
        }

        // ---- LastIndexOf: string ----

        /// <summary>The last index of <paramref name="value"/>, in the current culture, or -1.</summary>
        public int LastIndexOf(string value) => StringOps.LastIndexOfCurrent(this, value, _stringLength - 1, _stringLength);

        public int LastIndexOf(string value, int startIndex) => StringOps.LastIndexOfCurrent(this, value, startIndex, startIndex + 1);

        public int LastIndexOf(string value, int startIndex, int count) => StringOps.LastIndexOfCurrent(this, value, startIndex, count);

        // ---- LastIndexOf: Rune ----

        public int LastIndexOf(Rune value) => LastIndexOf(value, _stringLength - 1, _stringLength, StringComparison.Ordinal);

        public int LastIndexOf(Rune value, int startIndex) => LastIndexOf(value, startIndex, startIndex + 1, StringComparison.Ordinal);

        public int LastIndexOf(Rune value, int startIndex, int count) => LastIndexOf(value, startIndex, count, StringComparison.Ordinal);

        public int LastIndexOf(Rune value, StringComparison comparisonType) => LastIndexOf(value, _stringLength - 1, _stringLength, comparisonType);

        public int LastIndexOf(Rune value, int startIndex, StringComparison comparisonType) => LastIndexOf(value, startIndex, startIndex + 1, comparisonType);

        public int LastIndexOf(Rune value, int startIndex, int count, StringComparison comparisonType)
        {
            if (_stringLength == 0)
                return -1;
            if (startIndex < 0)
                RangeFailure.LessThan("startIndex", startIndex, 0);
            if (count < 0)
                RangeFailure.LessThan("count", count, 0);
            if (startIndex - count + 1 < 0)
                RangeFailure.LessThan("startIndex - count + 1", startIndex - count + 1, 0);
            if (startIndex >= _stringLength)
                RangeFailure.GreaterThanOrEqual("startIndex", startIndex, _stringLength);
            int from = startIndex - count + 1;
            Span<char> chars = stackalloc char[2];
            int found = StringOps.LastIndexOf(Slice(from, count), chars.Slice(0, value.EncodeToUtf16(chars)), comparisonType);
            return found < 0 ? found : found + from;
        }

        // ---- LastIndexOfAny ----

        /// <summary>The last index of any of <paramref name="anyOf"/>, or -1.</summary>
        public int LastIndexOfAny(char[] anyOf)
        {
            if (anyOf == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'anyOf\')");
            return LastIndexOfAny(anyOf, _stringLength - 1, _stringLength);
        }

        public int LastIndexOfAny(char[] anyOf, int startIndex) => LastIndexOfAny(anyOf, startIndex, startIndex + 1);

        public int LastIndexOfAny(char[] anyOf, int startIndex, int count)
        {
            if (anyOf == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'anyOf\')");
            if (_stringLength == 0)
                return -1;
            int from = CheckLastStartCount(startIndex, count);
            for (int i = from + count - 1; i >= from; i--)
                if (OrdinalIndexOf(anyOf, Unsafe.Add(ref _firstChar, i)) >= 0)
                    return i;
            return -1;
        }

        // ---- copying out ----

        /// <summary>Copies <paramref name="count"/> chars from <paramref name="sourceIndex"/> into the array at <paramref name="destinationIndex"/>.</summary>
        public void CopyTo(int sourceIndex, char[] destination, int destinationIndex, int count)
        {
            if (destination == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'destination\')");
            if (count < 0)
                RangeFailure.Negative("count", count);
            if (sourceIndex < 0)
                RangeFailure.Negative("sourceIndex", sourceIndex);
            if (count > _stringLength - sourceIndex)
                RangeFailure.GreaterThan("sourceIndex", count, _stringLength - sourceIndex); // as .NET: count, named sourceIndex
            if (destinationIndex > destination.Length - count)
                RangeFailure.GreaterThan("destinationIndex", destinationIndex, destination.Length - count);
            if (destinationIndex < 0)
                RangeFailure.Negative("destinationIndex", destinationIndex);
            Slice(sourceIndex, count).CopyTo(new Span<char>(destination, destinationIndex, count));
        }

        /// <summary>Copies the string into <paramref name="destination"/>, which must be long enough.</summary>
        public void CopyTo(Span<char> destination)
        {
            if (!TryCopyTo(destination))
                ThrowHelpers.Fail(RuntimeFailure.Argument, "Destination is too short. (Parameter \'destination\')");
        }

        /// <summary>Copies the string into <paramref name="destination"/> if it is long enough.</summary>
        public bool TryCopyTo(Span<char> destination)
        {
            if ((uint)_stringLength > (uint)destination.Length)
                return false;
            All.CopyTo(destination);
            return true;
        }

        /// <summary>A new array of the string's chars (on the heap, like new string).</summary>
        public char[] ToCharArray() => ToCharArray(0, _stringLength);

        public char[] ToCharArray(int startIndex, int length)
        {
            if ((uint)startIndex > (uint)_stringLength)
                RangeFailure.GreaterThan("startIndex", (uint)startIndex, (uint)_stringLength); // as .NET: compared as uint
            if (startIndex > _stringLength - length)
                RangeFailure.GreaterThan("startIndex", startIndex, _stringLength - length);
            if (length <= 0)
            {
                if (length < 0)
                    RangeFailure.Negative("length", length);
                return Array.Empty<char>(); // shared, as .NET's: nothing allocated
            }
            char[] chars = new char[length];
            Slice(startIndex, length).CopyTo(chars);
            return chars;
        }

        // ---- helpers ----

        private void CheckStartCount(int startIndex, int count)
        {
            if ((uint)startIndex > (uint)_stringLength)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Index was out of range. Must be non-negative and less than or equal to the size of the collection. (Parameter \'startIndex\')");
            if ((uint)count > (uint)(_stringLength - startIndex))
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Count must be positive and count must refer to a location within the string/array/collection. (Parameter \'count\')");
        }

        // For a non-empty string: the first index of the count chars that end
        // at startIndex.
        private int CheckLastStartCount(int startIndex, int count)
        {
            if ((uint)startIndex >= (uint)_stringLength)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Index was out of range. Must be non-negative and less than the size of the collection. (Parameter \'startIndex\')");
            if ((uint)count > (uint)startIndex + 1)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Count must be positive and count must refer to a location within the string/array/collection. (Parameter \'count\')");
            return startIndex + 1 - count;
        }

        private static int OrdinalIndexOf(ReadOnlySpan<char> chars, char value)
        {
            for (int i = 0; i < chars.Length; i++)
                if (chars[i] == value)
                    return i;
            return -1;
        }

        private static int OrdinalLastIndexOf(ReadOnlySpan<char> chars, char value)
        {
            for (int i = chars.Length - 1; i >= 0; i--)
                if (chars[i] == value)
                    return i;
            return -1;
        }

        private static int OrdinalIndexOf(ReadOnlySpan<char> chars, ReadOnlySpan<char> value)
        {
            for (int i = 0; i + value.Length <= chars.Length; i++)
            {
                int j = 0;
                while (j < value.Length && chars[i + j] == value[j])
                    j++;
                if (j == value.Length)
                    return i;
            }
            return -1;
        }
    }
}
