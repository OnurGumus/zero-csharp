#nullable enable annotations
using Internal.Runtime.CompilerHelpers;
using System.Globalization;

namespace System
{
    // What string's casing and StringComparison methods do, with .NET's
    // checks, results and messages; String.Comparison.cs forwards to these.
    // The invariant culture's comparisons are .NET's invariant mode: ordinal,
    // and ignoring case compares upper cases. The current culture's are the
    // invariant culture's too until a program sets CurrentCulture; then the
    // culture's (its collation, for a named one).
    internal static class StringOps
    {
        // Set by CultureInfo when a program sets CurrentCulture: null until
        // then, so a program that doesn't links no culture.
        internal abstract class CultureComparisons
        {
            internal abstract CompareInfo Current { get; }

            // The searches, virtual so that their code is only in a program
            // that makes this (by setting a culture).
            internal abstract int IndexOf(ReadOnlySpan<char> source, ReadOnlySpan<char> value, CompareOptions options);
            internal abstract int IndexOf(ReadOnlySpan<char> source, ReadOnlySpan<char> value, CompareOptions options, out int matchLength);
            internal abstract int LastIndexOf(ReadOnlySpan<char> source, ReadOnlySpan<char> value, CompareOptions options);
            internal abstract bool IsPrefix(ReadOnlySpan<char> source, ReadOnlySpan<char> prefix, CompareOptions options);
            internal abstract bool IsSuffix(ReadOnlySpan<char> source, ReadOnlySpan<char> suffix, CompareOptions options);
        }

        internal static CultureComparisons? s_current;

        private static CompareInfo Culture(StringComparison comparisonType)
            => comparisonType <= StringComparison.CurrentCultureIgnoreCase && s_current != null ? s_current!.Current : CompareInfo.Invariant;

        // The current culture's, when set and the comparison is one of its.
        private static CompareInfo? CurrentCulture(StringComparison comparisonType)
            => comparisonType <= StringComparison.CurrentCultureIgnoreCase && s_current != null ? s_current!.Current : null;

        internal static void CheckComparison(StringComparison comparisonType)
        {
            if ((uint)comparisonType > (uint)StringComparison.OrdinalIgnoreCase)
                ThrowHelpers.Fail(RuntimeFailure.Argument, "The string comparison type passed in is currently not supported. (Parameter \'comparisonType\')");
        }

        // Whether the comparison ignores case (after checking it).
        private static bool IgnoreCase(StringComparison comparisonType)
        {
            CheckComparison(comparisonType);
            return ((int)comparisonType & 1) != 0;
        }

        internal static string ToUpper(string s) => TextCasing.Change(s, true);
        internal static string ToLower(string s) => TextCasing.Change(s, false);

        // ---- Equals and Compare ----

        internal static bool Equals(string? a, string? b, StringComparison comparisonType)
        {
            bool ignoreCase = IgnoreCase(comparisonType);
            if (ReferenceEquals(a, b))
                return true;
            if (CurrentCulture(comparisonType) is CompareInfo culture)
                return a != null && b != null && culture.Compare(a, b, ignoreCase ? CompareOptions.IgnoreCase : CompareOptions.None) == 0;
            if (a == null || b == null || a.Length != b.Length)
                return false;
            return ignoreCase ? TextCasing.EqualsIgnoreCase(Number.AsSpan(a), Number.AsSpan(b)) : TextCasing.CompareOrdinal(Number.AsSpan(a), Number.AsSpan(b)) == 0;
        }

        internal static int Compare(string? a, string? b, StringComparison comparisonType)
        {
            bool ignoreCase = IgnoreCase(comparisonType);
            if (ReferenceEquals(a, b))
                return 0;
            if (a == null)
                return -1;
            if (b == null)
                return 1;
            if (CurrentCulture(comparisonType) is CompareInfo culture)
                return culture.Compare(a, b, ignoreCase ? CompareOptions.IgnoreCase : CompareOptions.None);
            if (ignoreCase)
                return TextCasing.CompareIgnoreCase(Number.AsSpan(a), Number.AsSpan(b));
            return comparisonType == StringComparison.Ordinal ? CompareOrdinal(a, b) : TextCasing.CompareOrdinal(Number.AsSpan(a), Number.AsSpan(b));
        }

        // string.CompareOrdinal's result, as .NET computes it: the first
        // chars first (an empty string's is its terminating '\0', so "" against
        // "b" is -98), then two chars at a time, so when the shorter length
        // is odd the char after it counts too ("abc" against "a" is 'b' -
        // '\0'), else the difference of the lengths.
        internal static int CompareOrdinal(string? a, string? b)
        {
            if (ReferenceEquals(a, b))
                return 0;
            if (a == null)
                return -1;
            if (b == null)
                return 1;
            char first = a.Length == 0 ? '\0' : a[0], other = b.Length == 0 ? '\0' : b[0];
            if (first != other)
                return first - other;
            int length = a.Length < b.Length ? a.Length : b.Length;
            for (int i = 0; i < length; i++)
            {
                if (a[i] != b[i])
                    return a[i] - b[i];
            }
            if ((length & 1) != 0)
            {
                char x = length < a.Length ? a[length] : '\0', y = length < b.Length ? b[length] : '\0';
                if (x != y)
                    return x - y;
            }
            return a.Length - b.Length;
        }

        internal static int Compare(string? a, string? b, CultureInfo? culture, CompareOptions options)
        {
            if (culture == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'culture\')");
            return culture.CompareInfo.Compare(a, b, options);
        }

        internal static int Compare(string? a, int indexA, string? b, int indexB, int length, StringComparison comparisonType)
        {
            bool ignoreCase = IgnoreCase(comparisonType);
            if (a == null || b == null)
                return ReferenceEquals(a, b) ? 0 : a == null ? -1 : 1;
            ArgumentOutOfRangeException.ThrowIfNegative(length, "length");
            if (indexA < 0 || indexB < 0)
                throw new ArgumentOutOfRangeException(indexA < 0 ? "indexA" : "indexB", "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            if (a.Length - indexA < 0 || b.Length - indexB < 0)
                throw new ArgumentOutOfRangeException(a.Length - indexA < 0 ? "indexA" : "indexB", "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            if (length == 0 || (ReferenceEquals(a, b) && indexA == indexB))
                return 0;
            int lengthA = Math.Min(length, a.Length - indexA);
            int lengthB = Math.Min(length, b.Length - indexB);
            ReadOnlySpan<char> x = Number.AsSpan(a).Slice(indexA, lengthA), y = Number.AsSpan(b).Slice(indexB, lengthB);
            if (CurrentCulture(comparisonType) is CompareInfo culture)
                return culture.Compare(x, y, ignoreCase ? CompareOptions.IgnoreCase : CompareOptions.None);
            return ignoreCase ? TextCasing.CompareIgnoreCase(x, y) : TextCasing.CompareOrdinal(x, y);
        }

        internal static int Compare(string? a, int indexA, string? b, int indexB, int length, CultureInfo? culture, CompareOptions options)
        {
            if (culture == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'culture\')");
            int lengthA = length, lengthB = length;
            if (a != null)
                lengthA = Math.Min(lengthA, a.Length - indexA);
            if (b != null)
                lengthB = Math.Min(lengthB, b.Length - indexB);
            return culture.CompareInfo.Compare(a, indexA, lengthA, b, indexB, lengthB, options);
        }

        // ---- searching ----
        //
        // .NET's checks first, then the search: the current culture's when one
        // is set and the comparison is a current-culture one, through
        // s_current's virtual methods, so their CompareInfo code is only in a
        // program that sets a culture; otherwise TextCasing does what the
        // invariant CompareInfo does (ordinal, ignoring case by upper case).

        internal static bool StartsWith(string s, string value, StringComparison comparisonType)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'value\')");
            CompareOptions options = Options(comparisonType);
            if (ReferenceEquals(s, value) || value.Length == 0)
                return true;
            return StartsWith(Number.AsSpan(s), Number.AsSpan(value), comparisonType, options);
        }

        internal static bool StartsWith(string s, string value, bool ignoreCase, CultureInfo? culture)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'value\')");
            if (ReferenceEquals(s, value) || value.Length == 0)
                return true;
            return (culture ?? CultureInfo.CurrentCulture).CompareInfo.IsPrefix(Number.AsSpan(s), Number.AsSpan(value),
                ignoreCase ? CompareOptions.IgnoreCase : CompareOptions.None);
        }

        internal static bool EndsWith(string s, string value, StringComparison comparisonType)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'value\')");
            CompareOptions options = Options(comparisonType);
            if (ReferenceEquals(s, value) || value.Length == 0)
                return true;
            return EndsWith(Number.AsSpan(s), Number.AsSpan(value), comparisonType, options);
        }

        internal static bool EndsWith(string s, string value, bool ignoreCase, CultureInfo? culture)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'value\')");
            if (ReferenceEquals(s, value) || value.Length == 0)
                return true;
            return (culture ?? CultureInfo.CurrentCulture).CompareInfo.IsSuffix(Number.AsSpan(s), Number.AsSpan(value),
                ignoreCase ? CompareOptions.IgnoreCase : CompareOptions.None);
        }

        internal static bool StartsWith(ReadOnlySpan<char> s, ReadOnlySpan<char> value, StringComparison comparisonType)
            => StartsWith(s, value, comparisonType, Options(comparisonType));

        internal static bool EndsWith(ReadOnlySpan<char> s, ReadOnlySpan<char> value, StringComparison comparisonType)
            => EndsWith(s, value, comparisonType, Options(comparisonType));

        internal static int IndexOf(string s, char value, StringComparison comparisonType)
            => IndexOf(s, value, 0, s.Length, comparisonType);

        internal static int IndexOf(string s, string value, int startIndex, int count, StringComparison comparisonType)
        {
            CompareOptions options = Options(comparisonType);
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'value\')");
            CompareInfo.CheckStartCount(s, startIndex, count);
            int found = IndexOf(Number.AsSpan(s).Slice(startIndex, count), Number.AsSpan(value), comparisonType, options);
            return found < 0 ? found : found + startIndex;
        }

        internal static unsafe int IndexOf(string s, char value, int startIndex, int count, StringComparison comparisonType)
        {
            CompareOptions options = Options(comparisonType);
            CompareInfo.CheckStartCount(s, startIndex, count);
            int found = IndexOf(Number.AsSpan(s).Slice(startIndex, count), new ReadOnlySpan<char>(&value, 1), comparisonType, options);
            return found < 0 ? found : found + startIndex;
        }

        internal static int LastIndexOf(string s, string value, int startIndex, int count, StringComparison comparisonType)
        {
            CompareOptions options = Options(comparisonType);
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'value\')");
            int start = CompareInfo.LastSearchStart(s, ref startIndex, ref count);
            int found = LastIndexOf(Number.AsSpan(s).Slice(start, count), Number.AsSpan(value), comparisonType, options);
            return found < 0 ? found : found + start;
        }

        internal static unsafe int LastIndexOf(string s, char value, int startIndex, int count, StringComparison comparisonType)
        {
            CompareOptions options = Options(comparisonType);
            int start = CompareInfo.LastSearchStart(s, ref startIndex, ref count);
            int found = LastIndexOf(Number.AsSpan(s).Slice(start, count), new ReadOnlySpan<char>(&value, 1), comparisonType, options);
            return found < 0 ? found : found + start;
        }

        // For string's overloads without a StringComparison: the current
        // culture's, never ignoring case, so only the culture (when set) or
        // an ordinal search can answer.
        // Not inlined: the checks would be copied into every call.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static int IndexOfCurrent(string s, string value, int startIndex, int count)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'value\')");
            CompareInfo.CheckStartCount(s, startIndex, count);
            ReadOnlySpan<char> chars = Number.AsSpan(s).Slice(startIndex, count);
            int found = s_current != null ? s_current!.IndexOf(chars, Number.AsSpan(value), CompareOptions.None) : TextCasing.OrdinalIndexOf(chars, Number.AsSpan(value));
            return found < 0 ? found : found + startIndex;
        }

        // Not inlined: the checks would be copied into every call.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static int LastIndexOfCurrent(string s, string value, int startIndex, int count)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'value\')");
            int start = CompareInfo.LastSearchStart(s, ref startIndex, ref count);
            ReadOnlySpan<char> chars = Number.AsSpan(s).Slice(start, count);
            int found = s_current != null ? s_current!.LastIndexOf(chars, Number.AsSpan(value), CompareOptions.None) : TextCasing.OrdinalLastIndexOf(chars, Number.AsSpan(value));
            return found < 0 ? found : found + start;
        }

        // Not inlined: the checks would be copied into every call.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool StartsWithCurrent(string s, string value)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'value\')");
            if (ReferenceEquals(s, value) || value.Length == 0)
                return true;
            return s_current != null ? s_current!.IsPrefix(Number.AsSpan(s), Number.AsSpan(value), CompareOptions.None) : TextCasing.OrdinalStartsWith(Number.AsSpan(s), Number.AsSpan(value));
        }

        // Not inlined: the checks would be copied into every call.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool EndsWithCurrent(string s, string value)
        {
            if (value == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter \'value\')");
            if (ReferenceEquals(s, value) || value.Length == 0)
                return true;
            return s_current != null ? s_current!.IsSuffix(Number.AsSpan(s), Number.AsSpan(value), CompareOptions.None) : TextCasing.OrdinalEndsWith(Number.AsSpan(s), Number.AsSpan(value));
        }

        // On spans, for the char and Rune overloads that search for a few chars.
        internal static int IndexOf(ReadOnlySpan<char> s, ReadOnlySpan<char> value, StringComparison comparisonType)
            => IndexOf(s, value, comparisonType, Options(comparisonType));

        internal static int LastIndexOf(ReadOnlySpan<char> s, ReadOnlySpan<char> value, StringComparison comparisonType)
            => LastIndexOf(s, value, comparisonType, Options(comparisonType));

        // For Replace: where value is, and how many chars matched it (a
        // culture can match a different length than value's).
        internal static int IndexOf(ReadOnlySpan<char> s, ReadOnlySpan<char> value, StringComparison comparisonType, out int matchLength)
        {
            CompareOptions options = Options(comparisonType);
            if (UsesCulture(comparisonType))
                return s_current!.IndexOf(s, value, options, out matchLength);
            int found = IgnoresCase(options) ? TextCasing.IndexOf(s, value, true) : TextCasing.OrdinalIndexOf(s, value);
            matchLength = found < 0 ? 0 : value.Length;
            return found;
        }

        private static bool UsesCulture(StringComparison comparisonType)
            => comparisonType <= StringComparison.CurrentCultureIgnoreCase && s_current != null;

        private static int IndexOf(ReadOnlySpan<char> s, ReadOnlySpan<char> value, StringComparison comparisonType, CompareOptions options)
            => UsesCulture(comparisonType) ? s_current!.IndexOf(s, value, options)
                : IgnoresCase(options) ? TextCasing.IndexOf(s, value, true) : TextCasing.OrdinalIndexOf(s, value);

        private static int LastIndexOf(ReadOnlySpan<char> s, ReadOnlySpan<char> value, StringComparison comparisonType, CompareOptions options)
            => UsesCulture(comparisonType) ? s_current!.LastIndexOf(s, value, options)
                : IgnoresCase(options) ? TextCasing.LastIndexOf(s, value, true) : TextCasing.OrdinalLastIndexOf(s, value);

        private static bool StartsWith(ReadOnlySpan<char> s, ReadOnlySpan<char> value, StringComparison comparisonType, CompareOptions options)
            => UsesCulture(comparisonType) ? s_current!.IsPrefix(s, value, options)
                : IgnoresCase(options) ? TextCasing.StartsWith(s, value, true) : TextCasing.OrdinalStartsWith(s, value);

        private static bool EndsWith(ReadOnlySpan<char> s, ReadOnlySpan<char> value, StringComparison comparisonType, CompareOptions options)
            => UsesCulture(comparisonType) ? s_current!.IsSuffix(s, value, options)
                : IgnoresCase(options) ? TextCasing.EndsWith(s, value, true) : TextCasing.OrdinalEndsWith(s, value);

        private static bool IgnoresCase(CompareOptions options) => options == CompareOptions.IgnoreCase || options == CompareOptions.OrdinalIgnoreCase;

        // The comparison checked, as the CompareOptions it stands for.
        private static CompareOptions Options(StringComparison comparisonType)
        {
            CheckComparison(comparisonType);
            return comparisonType switch
            {
                StringComparison.Ordinal => CompareOptions.Ordinal,
                StringComparison.OrdinalIgnoreCase => CompareOptions.OrdinalIgnoreCase,
                _ => ((int)comparisonType & 1) != 0 ? CompareOptions.IgnoreCase : CompareOptions.None,
            };
        }

        // Ordinal is string's own hash, as in .NET.
        internal static int GetHashCode(string s, StringComparison comparisonType)
        {
            bool ignoreCase = IgnoreCase(comparisonType);
            if (CurrentCulture(comparisonType) is CompareInfo culture)
                return culture.GetHashCode(s, ignoreCase ? CompareOptions.IgnoreCase : CompareOptions.None);
            return ignoreCase ? TextCasing.GetHashCode(Number.AsSpan(s), true) : s.GetHashCode();
        }
    }
}
