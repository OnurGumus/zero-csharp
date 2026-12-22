#nullable enable annotations
using Internal.Runtime.CompilerHelpers;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace System
{
    // string's members that make a new string: Trim, Split, Replace, Insert,
    // Remove, PadLeft/PadRight, Join and more of Concat, with .NET 11's
    // overloads, checks and answers (dotnet/runtime's String.Manipulation.cs).
    //
    // A new string is allocated like + and new string allocate: where the
    // current ObjectAllocator setting puts objects (inside
    // Arena.AllocateObjectsHere, in that arena). As in .NET, a call that
    // changes nothing returns the string itself and allocates nothing. Where
    // .NET builds the result in a growable buffer, this one is native memory,
    // freed before returning, so only the result is left behind.
    public sealed partial class String
    {
        // ---- Trim ----

        /// <summary>The string without whitespace at either end (the string itself if there is none).</summary>
        public string Trim() => TrimWhiteSpace(true, true);

        public string TrimStart() => TrimWhiteSpace(true, false);

        public string TrimEnd() => TrimWhiteSpace(false, true);

        public unsafe string Trim(char trimChar) => TrimChars(new ReadOnlySpan<char>(&trimChar, 1), true, true);

        public unsafe string TrimStart(char trimChar) => TrimChars(new ReadOnlySpan<char>(&trimChar, 1), true, false);

        public unsafe string TrimEnd(char trimChar) => TrimChars(new ReadOnlySpan<char>(&trimChar, 1), false, true);

        /// <summary>The string without any of <paramref name="trimChars"/> at either end; with none, without whitespace.</summary>
        public string Trim(params char[] trimChars) => Trim(new ReadOnlySpan<char>(trimChars));

        public string TrimStart(params char[] trimChars) => TrimStart(new ReadOnlySpan<char>(trimChars));

        public string TrimEnd(params char[] trimChars) => TrimEnd(new ReadOnlySpan<char>(trimChars));

        public string Trim(params ReadOnlySpan<char> trimChars) => trimChars.IsEmpty ? TrimWhiteSpace(true, true) : TrimChars(trimChars, true, true);

        public string TrimStart(params ReadOnlySpan<char> trimChars) => trimChars.IsEmpty ? TrimWhiteSpace(true, false) : TrimChars(trimChars, true, false);

        public string TrimEnd(params ReadOnlySpan<char> trimChars) => trimChars.IsEmpty ? TrimWhiteSpace(false, true) : TrimChars(trimChars, false, true);

        public string Trim(Rune trimRune) => trimRune.IsBmp ? Trim((char)trimRune.Value) : TrimPair(trimRune, true, true);

        public string TrimStart(Rune trimRune) => trimRune.IsBmp ? TrimStart((char)trimRune.Value) : TrimPair(trimRune, true, false);

        public string TrimEnd(Rune trimRune) => trimRune.IsBmp ? TrimEnd((char)trimRune.Value) : TrimPair(trimRune, false, true);

        private string TrimWhiteSpace(bool start, bool end)
        {
            int first = 0, last = _stringLength - 1;
            if (start)
                while (first <= last && char.IsWhiteSpace(Unsafe.Add(ref _firstChar, first)))
                    first++;
            if (end)
                while (last >= first && char.IsWhiteSpace(Unsafe.Add(ref _firstChar, last)))
                    last--;
            return Trimmed(first, last);
        }

        private string TrimChars(ReadOnlySpan<char> trimChars, bool start, bool end)
        {
            int first = 0, last = _stringLength - 1;
            if (start)
                while (first <= last && OrdinalIndexOf(trimChars, Unsafe.Add(ref _firstChar, first)) >= 0)
                    first++;
            if (end)
                while (last >= first && OrdinalIndexOf(trimChars, Unsafe.Add(ref _firstChar, last)) >= 0)
                    last--;
            return Trimmed(first, last);
        }

        // A rune outside the BMP: its surrogate pairs, as .NET trims them.
        private string TrimPair(Rune rune, bool start, bool end)
        {
            Span<char> pair = stackalloc char[2];
            rune.EncodeToUtf16(pair);
            int index = 0;
            if (start)
                while (index + 1 < _stringLength && Unsafe.Add(ref _firstChar, index) == pair[0] && Unsafe.Add(ref _firstChar, index + 1) == pair[1])
                    index += 2;
            int endIndex = _stringLength - 2;
            if (end)
                while (endIndex >= index && Unsafe.Add(ref _firstChar, endIndex) == pair[0] && Unsafe.Add(ref _firstChar, endIndex + 1) == pair[1])
                    endIndex -= 2;
            return Trimmed(index, endIndex + 1);
        }

        // The chars from first to last, both included: the string itself,
        // the empty string, or a new one.
        private string Trimmed(int first, int last)
        {
            int length = last - first + 1;
            if (length == _stringLength)
                return this;
            return length <= 0 ? Empty : Substring(first, length);
        }

        // ---- Insert, Remove, PadLeft, PadRight ----

        /// <summary>A new string with <paramref name="value"/> inserted at <paramref name="startIndex"/>.</summary>
        public string Insert(int startIndex, string value)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'value')");
            if ((uint)startIndex > (uint)_stringLength)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'startIndex')");
            if (_stringLength == 0)
                return value;
            if (value._stringLength == 0)
                return this;
            string result = Allocate(ResultLength((long)_stringLength + value._stringLength));
            Span<char> into = result.Writable;
            All.Slice(0, startIndex).CopyTo(into);
            value.All.CopyTo(into.Slice(startIndex));
            All.Slice(startIndex).CopyTo(into.Slice(startIndex + value._stringLength));
            return result;
        }

        /// <summary>A new string without the <paramref name="count"/> chars from <paramref name="startIndex"/>.</summary>
        public string Remove(int startIndex, int count)
        {
            if (startIndex < 0)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'startIndex')");
            if (count < 0 || count > _stringLength - startIndex)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'count')");
            if (count == 0)
                return this;
            int length = _stringLength - count;
            if (length == 0)
                return Empty;
            string result = Allocate(length);
            Span<char> into = result.Writable;
            All.Slice(0, startIndex).CopyTo(into);
            All.Slice(startIndex + count).CopyTo(into.Slice(startIndex));
            return result;
        }

        /// <summary>The string up to <paramref name="startIndex"/>.</summary>
        public string Remove(int startIndex)
        {
            if ((uint)startIndex > (uint)_stringLength)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, startIndex < 0
                    ? "StartIndex cannot be less than zero. (Parameter 'startIndex')"
                    : "startIndex must be less than length of string. (Parameter 'startIndex')");
            return Substring(0, startIndex);
        }

        public string PadLeft(int totalWidth) => Pad(totalWidth, ' ', true);

        /// <summary>The string right-aligned in <paramref name="totalWidth"/> chars, filled with <paramref name="paddingChar"/> on the left.</summary>
        public string PadLeft(int totalWidth, char paddingChar) => Pad(totalWidth, paddingChar, true);

        public string PadRight(int totalWidth) => Pad(totalWidth, ' ', false);

        public string PadRight(int totalWidth, char paddingChar) => Pad(totalWidth, paddingChar, false);

        private string Pad(int totalWidth, char paddingChar, bool left)
        {
            if (totalWidth < 0)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'totalWidth')");
            int count = totalWidth - _stringLength;
            if (count <= 0)
                return this;
            string result = Allocate(totalWidth);
            Span<char> into = result.Writable;
            into.Slice(left ? 0 : _stringLength, count).Fill(paddingChar);
            All.CopyTo(into.Slice(left ? count : 0));
            return result;
        }

        // ---- Replace ----

        /// <summary>A new string with every <paramref name="oldChar"/> replaced (the string itself if there is none).</summary>
        public string Replace(char oldChar, char newChar)
        {
            int first = IndexOf(oldChar);
            if (oldChar == newChar || first < 0)
                return this;
            string result = Allocate(_stringLength);
            Span<char> into = result.Writable;
            All.CopyTo(into);
            for (int i = first; i < into.Length; i++)
                if (into[i] == oldChar)
                    into[i] = newChar;
            return result;
        }

        /// <summary>A new string with every <paramref name="oldValue"/> replaced, comparing ordinally; a null newValue removes them.</summary>
        public string Replace(string oldValue, string? newValue)
        {
            CheckOldValue(oldValue);
            return ReplaceOrdinal(oldValue.All, newValue == null ? default : newValue.All);
        }

        // Every old (not empty) replaced, ordinally; the string itself if none.
        private string ReplaceOrdinal(ReadOnlySpan<char> old, ReadOnlySpan<char> replacement)
        {
            int count = 0;
            for (int at = 0, found; (found = OrdinalIndexOf(All.Slice(at), old)) >= 0; at += found + old.Length)
                count++;
            if (count == 0)
                return this;
            int length = ResultLength(_stringLength + (long)count * (replacement.Length - old.Length));
            if (length == 0)
                return Empty;
            string result = Allocate(length);
            Span<char> into = result.Writable;
            int from = 0, to = 0;
            for (int found; (found = OrdinalIndexOf(All.Slice(from), old)) >= 0; from += found + old.Length)
            {
                All.Slice(from, found).CopyTo(into.Slice(to));
                to += found;
                replacement.CopyTo(into.Slice(to));
                to += replacement.Length;
            }
            All.Slice(from).CopyTo(into.Slice(to));
            return result;
        }

        public string Replace(string oldValue, string? newValue, StringComparison comparisonType)
        {
            if (comparisonType == StringComparison.Ordinal)
                return Replace(oldValue, newValue);
            CheckOldValue(oldValue);
            Span<char> start = stackalloc char[128];
            TextBuffer text = new TextBuffer(start);
            ReadOnlySpan<char> rest = All, replacement = newValue == null ? default : newValue.All;
            bool replaced = false;
            while (true)
            {
                int index = StringOps.IndexOf(rest, oldValue.All, comparisonType, out int matchLength);
                if (index < 0 || matchLength == 0)
                    break;
                text.Append(rest.Slice(0, index));
                text.Append(replacement);
                rest = rest.Slice(index + matchLength);
                replaced = true;
            }
            if (!replaced)
            {
                text.Free();
                return this;
            }
            text.Append(rest);
            return text.ToStringAndFree();
        }

        public string Replace(string oldValue, string? newValue, bool ignoreCase, CultureInfo culture)
        {
            if (culture == null)
                return Replace(oldValue, newValue, ignoreCase ? StringComparison.CurrentCultureIgnoreCase : StringComparison.CurrentCulture);
            CheckOldValue(oldValue);
            CompareOptions options = ignoreCase ? CompareOptions.IgnoreCase : CompareOptions.None;
            Span<char> start = stackalloc char[128];
            TextBuffer text = new TextBuffer(start);
            ReadOnlySpan<char> rest = All, replacement = newValue == null ? default : newValue.All;
            bool replaced = false;
            while (true)
            {
                int index = culture.CompareInfo.IndexOf(rest, oldValue.All, options, out int matchLength);
                if (index < 0 || matchLength == 0)
                    break;
                text.Append(rest.Slice(0, index));
                text.Append(replacement);
                rest = rest.Slice(index + matchLength);
                replaced = true;
            }
            if (!replaced)
            {
                text.Free();
                return this;
            }
            text.Append(rest);
            return text.ToStringAndFree();
        }

        public string Replace(Rune oldRune, Rune newRune)
        {
            if (oldRune.IsBmp && newRune.IsBmp)
                return Replace((char)oldRune.Value, (char)newRune.Value);
            Span<char> chars = stackalloc char[4];
            int oldLength = oldRune.EncodeToUtf16(chars);
            int newLength = newRune.EncodeToUtf16(chars.Slice(2));
            return ReplaceOrdinal(chars.Slice(0, oldLength), chars.Slice(2, newLength));
        }

        private static void CheckOldValue(string oldValue)
        {
            if (oldValue == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'oldValue')");
            if (oldValue._stringLength == 0)
                ThrowHelpers.Fail(RuntimeFailure.Argument, "The value cannot be an empty string. (Parameter 'oldValue')");
        }

        // ---- ReplaceLineEndings ----

        /// <summary>A new string with every line ending (\r\n, \r, \n, \f, U+0085, U+2028, U+2029) as Environment.NewLine.</summary>
        public string ReplaceLineEndings() => ReplaceLineEndings(Environment.NewLine);

        public string ReplaceLineEndings(string replacementText)
        {
            if (replacementText == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'replacementText')");
            // The string itself when every line ending is already replacementText.
            bool change = false;
            for (int i = 0; i < _stringLength && !change; i++)
            {
                int stride = NewLineAt(i);
                if (stride != 0)
                {
                    change = !SameChars(All.Slice(i, stride), replacementText.All);
                    i += stride - 1;
                }
            }
            if (!change)
                return this;
            long length = 0;
            for (int i = 0; i < _stringLength; i++)
            {
                int stride = NewLineAt(i);
                length += stride == 0 ? 1 : replacementText._stringLength;
                i += stride == 0 ? 0 : stride - 1;
            }
            string result = Allocate(ResultLength(length));
            Span<char> into = result.Writable;
            int to = 0;
            for (int i = 0; i < _stringLength; i++)
            {
                int stride = NewLineAt(i);
                if (stride == 0)
                {
                    into[to++] = Unsafe.Add(ref _firstChar, i);
                    continue;
                }
                replacementText.All.CopyTo(into.Slice(to));
                to += replacementText._stringLength;
                i += stride - 1;
            }
            return result;
        }

        // How many chars the line ending at index takes (2 for \r\n), or 0.
        private int NewLineAt(int index)
        {
            char c = Unsafe.Add(ref _firstChar, index);
            if (c == '\r')
                return index + 1 < _stringLength && Unsafe.Add(ref _firstChar, index + 1) == '\n' ? 2 : 1;
            return c == '\n' || c == '\f' || c == '\u0085' || c == '\u2028' || c == '\u2029' ? 1 : 0;
        }

        // ---- Split ----

        /// <summary>The parts between each <paramref name="separator"/>, as new strings in a new array.</summary>
        public unsafe string[] Split(char separator, StringSplitOptions options = StringSplitOptions.None)
            => SplitAny(new ReadOnlySpan<char>(&separator, 1), int.MaxValue, options);

        public unsafe string[] Split(char separator, int count, StringSplitOptions options = StringSplitOptions.None)
            => SplitAny(new ReadOnlySpan<char>(&separator, 1), count, options);

        public string[] Split(Rune separator, StringSplitOptions options = StringSplitOptions.None) => Split(separator, int.MaxValue, options);

        public string[] Split(Rune separator, int count, StringSplitOptions options = StringSplitOptions.None)
        {
            if (separator.IsBmp)
                return Split((char)separator.Value, count, options);
            if (count < 0)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'count')");
            CheckSplitOptions(options);
            if (count <= 1 || _stringLength == 0)
                return SoleSplit(options, count);
            Span<char> chars = stackalloc char[2];
            separator.EncodeToUtf16(chars);
            Separators separators = new Separators(chars, null, false);
            return SplitCore(ref separators, count, options);
        }

        /// <summary>The parts between any of <paramref name="separator"/> (whitespace when there are none).</summary>
        public string[] Split(params char[] separator) => SplitAny(new ReadOnlySpan<char>(separator), int.MaxValue, StringSplitOptions.None);

        public string[] Split(params ReadOnlySpan<char> separator) => SplitAny(separator, int.MaxValue, StringSplitOptions.None);

        public string[] Split(char[] separator, int count) => SplitAny(new ReadOnlySpan<char>(separator), count, StringSplitOptions.None);

        public string[] Split(char[] separator, StringSplitOptions options) => SplitAny(new ReadOnlySpan<char>(separator), int.MaxValue, options);

        public string[] Split(char[] separator, int count, StringSplitOptions options) => SplitAny(new ReadOnlySpan<char>(separator), count, options);

        /// <summary>The parts between each <paramref name="separator"/> string (the whole string when it is null or empty).</summary>
        public string[] Split(string separator, StringSplitOptions options = StringSplitOptions.None) => SplitString(separator ?? Empty, null, int.MaxValue, options);

        public string[] Split(string separator, int count, StringSplitOptions options = StringSplitOptions.None) => SplitString(separator ?? Empty, null, count, options);

        public string[] Split(string?[] separator, StringSplitOptions options) => SplitString(null, separator, int.MaxValue, options);

        public string[] Split(string?[] separator, int count, StringSplitOptions options) => SplitString(null, separator, count, options);

        private string[] SplitAny(ReadOnlySpan<char> separators, int count, StringSplitOptions options)
        {
            if (count < 0)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'count')");
            CheckSplitOptions(options);
            if (count <= 1 || _stringLength == 0)
                return SoleSplit(options, count);
            // Splitting on whitespace already drops it, unless count stops short.
            if (separators.IsEmpty && count > _stringLength)
                options &= ~StringSplitOptions.TrimEntries;
            Separators any = new Separators(separators, null, true);
            if (any.Next(this, 0, out _) < 0)
                return SoleSplit(options, 1);
            return SplitCore(ref any, count, options);
        }

        private string[] SplitString(string? separator, string?[]? separators, int count, StringSplitOptions options)
        {
            if (count < 0)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'count')");
            CheckSplitOptions(options);
            if (separator == null && (separators == null || separators.Length == 0))
                return SplitAny(default, count, options);
            if (count <= 1 || _stringLength == 0 || (separator != null && separator._stringLength == 0))
                return SoleSplit(options, separator != null && separator._stringLength == 0 && count > 1 ? 1 : count);
            Separators list = separator != null ? new Separators(separator.All, null, false) : new Separators(default, separators, false);
            if (list.Next(this, 0, out _) < 0)
                return SoleSplit(options, count);
            return SplitCore(ref list, count, options);
        }

        private static void CheckSplitOptions(StringSplitOptions options)
        {
            if ((options & ~(StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) != 0)
                ThrowHelpers.Fail(RuntimeFailure.Argument, "Value of flags is invalid. (Parameter 'options')");
        }

        // The whole string as the one part, or none.
        private string[] SoleSplit(StringSplitOptions options, int count)
        {
            if (count != 0)
            {
                string candidate = (options & StringSplitOptions.TrimEntries) != 0 ? Trim() : this;
                if ((options & StringSplitOptions.RemoveEmptyEntries) == 0 || candidate._stringLength != 0)
                    return new string[] { candidate };
            }
            return Array.Empty<string>();
        }

        // What a split splits on, found one at a time from the start instead
        // of listed first, as .NET does: any one of some chars (whitespace when
        // there are none), one string, or the first of some strings to match.
        private readonly ref struct Separators
        {
            private readonly ReadOnlySpan<char> _chars;
            private readonly string?[]? _strings;
            private readonly bool _any;

            internal Separators(ReadOnlySpan<char> chars, string?[]? strings, bool any)
            {
                _chars = chars;
                _strings = strings;
                _any = any;
            }

            // The index of the next separator at or after from, or -1.
            internal int Next(string text, int from, out int length)
            {
                ReadOnlySpan<char> rest = text.All.Slice(from);
                length = 1;
                if (_strings != null)
                {
                    for (int i = 0; i < rest.Length; i++)
                    {
                        for (int j = 0; j < _strings.Length; j++)
                        {
                            string? separator = _strings[j];
                            if (IsNullOrEmpty(separator) || separator._stringLength > rest.Length - i || rest[i] != separator[0])
                                continue;
                            if (separator._stringLength == 1 || SameChars(rest.Slice(i, separator._stringLength), separator.All))
                            {
                                length = separator._stringLength;
                                return from + i;
                            }
                        }
                    }
                    return -1;
                }
                int found;
                if (!_any)
                {
                    found = OrdinalIndexOf(rest, _chars);
                    length = _chars.Length;
                }
                else
                {
                    found = -1;
                    for (int i = 0; i < rest.Length && found < 0; i++)
                        if (_chars.IsEmpty ? char.IsWhiteSpace(rest[i]) : OrdinalIndexOf(_chars, rest[i]) >= 0)
                            found = i;
                }
                return found < 0 ? -1 : from + found;
            }
        }

        private string[] SplitCore(ref Separators separators, int count, StringSplitOptions options)
        {
            if (options == StringSplitOptions.None)
            {
                // At most count - 1 separators split; the rest is the last part.
                int used = 0;
                for (int at = 0, found; used < count - 1 && (found = separators.Next(this, at, out int length)) >= 0; used++)
                    at = found + length;
                string[] parts = new string[used + 1];
                int current = 0, index = 0;
                for (int k = 0; k < used && current < _stringLength; k++)
                {
                    int found = separators.Next(this, current, out int length);
                    parts[index++] = Substring(current, found - current);
                    current = found + length;
                }
                parts[index] = current < _stringLength ? Substring(current) : Empty;
                return parts;
            }
            // With options, parts can be dropped: count them first, so the
            // array is made once and at its size.
            int total = SplitWithOptions(ref separators, count, options, null);
            string[] result = total == 0 ? Array.Empty<string>() : new string[total];
            SplitWithOptions(ref separators, count, options, result);
            return result;
        }

        // .NET's SplitWithPostProcessing: fills parts (or, when it is null,
        // only counts them) and returns how many there are.
        private int SplitWithOptions(ref Separators separators, int count, StringSplitOptions options, string[]? parts)
        {
            bool trim = (options & StringSplitOptions.TrimEntries) != 0;
            bool removeEmpty = (options & StringSplitOptions.RemoveEmptyEntries) != 0;
            int current = 0, index = 0, found, length;
            ReadOnlySpan<char> entry;
            while ((found = separators.Next(this, current, out length)) >= 0)
            {
                entry = All.Slice(current, found - current);
                if (trim)
                    entry = TrimmedSpan(entry);
                if (!entry.IsEmpty || !removeEmpty)
                {
                    if (parts != null)
                        parts[index] = MakeString(entry);
                    index++;
                }
                current = found + length;
                if (index == count - 1)
                {
                    // The next part is the last: past any empty ones first.
                    if (removeEmpty)
                    {
                        while ((found = separators.Next(this, current, out length)) >= 0)
                        {
                            entry = All.Slice(current, found - current);
                            if (trim)
                                entry = TrimmedSpan(entry);
                            if (!entry.IsEmpty)
                                break;
                            current = found + length;
                        }
                    }
                    break;
                }
            }
            entry = All.Slice(current);
            if (trim)
                entry = TrimmedSpan(entry);
            if (!entry.IsEmpty || !removeEmpty)
            {
                if (parts != null)
                    parts[index] = MakeString(entry);
                index++;
            }
            return index;
        }

        private static ReadOnlySpan<char> TrimmedSpan(ReadOnlySpan<char> span)
        {
            int start = 0, end = span.Length;
            while (start < end && char.IsWhiteSpace(span[start]))
                start++;
            while (end > start && char.IsWhiteSpace(span[end - 1]))
                end--;
            return span.Slice(start, end - start);
        }

        private static string MakeString(ReadOnlySpan<char> chars) => chars.IsEmpty ? Empty : FromChars(chars);

        // ---- Join ----

        /// <summary>The strings with <paramref name="separator"/> between them; a null one counts as empty.</summary>
        public static unsafe string Join(char separator, params string?[] value)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'value')");
            return JoinStrings(new ReadOnlySpan<char>(&separator, 1), value);
        }

        public static unsafe string Join(char separator, params ReadOnlySpan<string?> value) => JoinStrings(new ReadOnlySpan<char>(&separator, 1), value);

        public static string Join(string? separator, params string?[] value)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'value')");
            return JoinStrings(TextOf(separator), value);
        }

        public static string Join(string? separator, params ReadOnlySpan<string?> value) => JoinStrings(TextOf(separator), value);

        public static unsafe string Join(char separator, string?[] value, int startIndex, int count)
            => JoinStrings(new ReadOnlySpan<char>(&separator, 1), value, startIndex, count);

        public static string Join(string? separator, string?[] value, int startIndex, int count)
            => JoinStrings(TextOf(separator), value, startIndex, count);

        public static string Join(string? separator, IEnumerable<string?> values)
        {
            if (values == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'values')");
            if (values is string[] array)
                return JoinStrings(TextOf(separator), array);
            using IEnumerator<string?> e = values.GetEnumerator();
            if (!e.MoveNext())
                return Empty;
            string? first = e.Current;
            if (!e.MoveNext())
                return first ?? Empty;
            Span<char> start = stackalloc char[128];
            TextBuffer text = new TextBuffer(start);
            text.Append(TextOf(first));
            do
            {
                text.Append(TextOf(separator));
                text.Append(TextOf(e.Current));
            }
            while (e.MoveNext());
            return text.ToStringAndFree();
        }

        public static unsafe string Join(char separator, params object?[] values)
        {
            if (values == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'values')");
            return JoinObjects(new ReadOnlySpan<char>(&separator, 1), values);
        }

        public static unsafe string Join(char separator, params ReadOnlySpan<object?> values) => JoinObjects(new ReadOnlySpan<char>(&separator, 1), values);

        public static string Join(string? separator, params object?[] values)
        {
            if (values == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'values')");
            return JoinObjects(TextOf(separator), values);
        }

        public static string Join(string? separator, params ReadOnlySpan<object?> values) => JoinObjects(TextOf(separator), values);

        public static unsafe string Join<T>(char separator, IEnumerable<T> values) => JoinEnumerable(new ReadOnlySpan<char>(&separator, 1), values);

        public static string Join<T>(string? separator, IEnumerable<T> values) => JoinEnumerable(TextOf(separator), values);

        private static string JoinStrings(ReadOnlySpan<char> separator, string?[] value, int startIndex, int count)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'value')");
            if (startIndex < 0)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'startIndex')");
            if (count < 0)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'count')");
            if (startIndex > value.Length - count)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentOutOfRange, "Specified argument was out of the range of valid values. (Parameter 'startIndex')");
            return JoinStrings(separator, new ReadOnlySpan<string?>(value, startIndex, count));
        }

        private static string JoinStrings(ReadOnlySpan<char> separator, ReadOnlySpan<string?> values)
        {
            if (values.Length <= 1)
                return values.IsEmpty ? Empty : values[0] ?? Empty;
            long total = (long)separator.Length * (values.Length - 1);
            for (int i = 0; i < values.Length; i++)
                total += LengthOf(values[i]);
            int length = ResultLength(total);
            if (length == 0)
                return Empty;
            string result = Allocate(length);
            Span<char> into = result.Writable;
            int to = 0;
            for (int i = 0; i < values.Length; i++)
            {
                if (i > 0)
                {
                    separator.CopyTo(into.Slice(to));
                    to += separator.Length;
                }
                ReadOnlySpan<char> chars = TextOf(values[i]);
                chars.CopyTo(into.Slice(to));
                to += chars.Length;
            }
            return result;
        }

        private static string JoinObjects(ReadOnlySpan<char> separator, ReadOnlySpan<object?> values)
        {
            if (values.IsEmpty)
                return Empty;
            string? first = values[0]?.ToString();
            if (values.Length == 1)
                return first ?? Empty;
            Span<char> start = stackalloc char[128];
            TextBuffer text = new TextBuffer(start);
            text.Append(TextOf(first));
            for (int i = 1; i < values.Length; i++)
            {
                text.Append(separator);
                text.Append(TextOf(values[i]?.ToString()));
            }
            return text.ToStringAndFree();
        }

        private static string JoinEnumerable<T>(ReadOnlySpan<char> separator, IEnumerable<T> values)
        {
            if (values == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'values')");
            using IEnumerator<T> e = values.GetEnumerator();
            if (!e.MoveNext())
                return Empty;
            string? first = e.Current?.ToString();
            if (!e.MoveNext())
                return first ?? Empty;
            Span<char> start = stackalloc char[128];
            TextBuffer text = new TextBuffer(start);
            text.Append(TextOf(first));
            do
            {
                text.Append(separator);
                text.Append(TextOf(e.Current?.ToString()));
            }
            while (e.MoveNext());
            return text.ToStringAndFree();
        }

        // ---- Concat (the overloads String.cs doesn't have) ----

        public static string Concat(object? arg0) => arg0?.ToString() ?? Empty;

        public static string Concat(object? arg0, object? arg1) => Concat(arg0?.ToString(), arg1?.ToString());

        public static string Concat(object? arg0, object? arg1, object? arg2) => Concat(arg0?.ToString(), arg1?.ToString(), arg2?.ToString());

        public static string Concat(params object[] args)
        {
            if (args == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'args')");
            return Concat(new ReadOnlySpan<object?>(args));
        }

        public static string Concat(params ReadOnlySpan<object?> args) => JoinObjects(default, args);

        public static string Concat(IEnumerable<string?> values)
        {
            if (values == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'values')");
            return Join(null, values);
        }

        public static string Concat<T>(IEnumerable<T> values) => JoinEnumerable(default, values);

        public static string Concat(params ReadOnlySpan<string?> values) => JoinStrings(default, values);

        public static string Concat(ReadOnlySpan<char> str0, ReadOnlySpan<char> str1) => Concat(str0, str1, default, default);

        public static string Concat(ReadOnlySpan<char> str0, ReadOnlySpan<char> str1, ReadOnlySpan<char> str2) => Concat(str0, str1, str2, default);

        public static string Concat(ReadOnlySpan<char> str0, ReadOnlySpan<char> str1, ReadOnlySpan<char> str2, ReadOnlySpan<char> str3)
        {
            int length = ResultLength((long)str0.Length + str1.Length + str2.Length + str3.Length);
            if (length == 0)
                return Empty;
            // The compiler calls these for "text" + c with a char c, as in .NET;
            // a plain loop, like the string Concat's, keeps memmove out of
            // every program that does that.
            string result = Allocate(length);
            int at = result.PutChars(str0, 0);
            at = result.PutChars(str1, at);
            at = result.PutChars(str2, at);
            result.PutChars(str3, at);
            return result;
        }

        // ---- helpers ----

        // A new string's chars, to fill in before anyone else sees it.
        private Span<char> Writable => new Span<char>(ref _firstChar, _stringLength);

        // Copies chars in at index and returns the index after them.
        private int PutChars(ReadOnlySpan<char> chars, int index)
        {
            for (int i = 0; i < chars.Length; i++)
                Unsafe.Add(ref _firstChar, index + i) = chars[i];
            return index + chars.Length;
        }

        private static ReadOnlySpan<char> TextOf(string? text) => text == null ? default : text.All;

        // A new string's length, checked: past int.MaxValue chars no string
        // can be made: .NET throws OutOfMemoryException, which a Catch.Run
        // gets here too, and with none the program stops.
        internal static int ResultLength(long length)
        {
            if (length > int.MaxValue)
            {
                System.Runtime.RuntimeExports.ThrowOutOfMemoryIfCaught();
                Environment.FailFast("String: the result would be longer than the longest string");
            }
            return (int)length;
        }

        private static bool SameChars(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i])
                    return false;
            return true;
        }
    }

    // Text being built whose length isn't known in advance: in the caller's
    // stack buffer first, then in native memory, which ToStringAndFree (or
    // Free) gives back. Only the finished string is allocated as an object.
    // A throw from code the builder calls (an enumerator, a ToString) jumps
    // past those calls, so the block is also held by the innermost Catch.Run
    // mark (Runtime/Catch.cs), which frees it if nothing else did.
    internal unsafe ref struct TextBuffer
    {
        private Span<char> _chars;
        private void* _native;              // starts with the catch mark's Held
        private CatchFrame* _owner;
        private int _length;

        internal TextBuffer(Span<char> start)
        {
            _chars = start;
            _native = null;
            _owner = null;
            _length = 0;
        }

        internal void Append(ReadOnlySpan<char> text)
        {
            if (_length > _chars.Length - text.Length)
                Grow(text.Length);
            text.CopyTo(_chars.Slice(_length));
            _length += text.Length;
        }

        private void Grow(int more)
        {
            int needed = string.ResultLength((long)_length + more);
            int capacity = (int)Math.Min(int.MaxValue, Math.Max((long)_chars.Length * 2, needed));
            if (_native != null)
                CatchFrames.Disown(_owner, _native);
            // realloc itself: when it fails, the block is still ours, and goes
            // back on the mark's list before the throw, or nothing frees it.
            void* block = Platform.realloc(_native, (nuint)sizeof(CatchFrames.Held) + (nuint)capacity * sizeof(char));
            if (block == null)
            {
                if (_native != null)
                    _owner = CatchFrames.Own(_native);
                RuntimeExports.OutOfMemory();
            }
            Span<char> chars = new Span<char>((byte*)block + sizeof(CatchFrames.Held), capacity);
            if (_native == null)
                _chars.Slice(0, _length).CopyTo(chars);
            ((CatchFrames.Held*)block)->Object = 0;
            _native = block;
            _chars = chars;
            _owner = CatchFrames.Own(block);
        }

        internal string ToStringAndFree()
        {
            string result = _length == 0 ? string.Empty : string.FromChars(_chars.Slice(0, _length));
            Free();
            return result;
        }

        internal void Free()
        {
            if (_native == null)
                return;
            CatchFrames.Disown(_owner, _native);
            NativeMemory.Free(_native);
            _native = null;
        }
    }
}
