#nullable enable annotations
using Internal.Runtime.CompilerHelpers;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace System
{
    // .NET's StringComparer (dotnet/runtime's StringComparer.cs): string
    // comparers for collections and sorting, ordinal or by a culture.
    //
    // Pay for use: each well-known comparer is made by its own holder class,
    // so a program that uses StringComparer.Ordinal has no CompareInfo. And
    // where .NET makes a new comparer on every StringComparer.CurrentCulture,
    // a program that has set no culture gets the invariant one (which the
    // current culture then is) instead of a new object it could never free.
    public abstract class StringComparer : IComparer, IEqualityComparer, IComparer<string>, IEqualityComparer<string>
    {
        public static StringComparer Ordinal => OrdinalCaseSensitiveComparer.Instance;

        public static StringComparer OrdinalIgnoreCase => OrdinalIgnoreCaseComparer.Instance;

        public static StringComparer InvariantCulture => InvariantComparers.CaseSensitive;

        public static StringComparer InvariantCultureIgnoreCase => InvariantComparers.IgnoreCase;

        /// <summary>A comparer by the current culture, as it is now (a later change of culture doesn't change it).</summary>
        public static StringComparer CurrentCulture
            => StringOps.s_current == null ? InvariantComparers.CaseSensitive : new CultureAwareComparer(CultureInfo.CurrentCulture, CompareOptions.None);

        public static StringComparer CurrentCultureIgnoreCase
            => StringOps.s_current == null ? InvariantComparers.IgnoreCase : new CultureAwareComparer(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);

        public static StringComparer FromComparison(StringComparison comparisonType)
        {
            switch (comparisonType)
            {
                case StringComparison.CurrentCulture: return CurrentCulture;
                case StringComparison.CurrentCultureIgnoreCase: return CurrentCultureIgnoreCase;
                case StringComparison.InvariantCulture: return InvariantCulture;
                case StringComparison.InvariantCultureIgnoreCase: return InvariantCultureIgnoreCase;
                case StringComparison.Ordinal: return Ordinal;
                case StringComparison.OrdinalIgnoreCase: return OrdinalIgnoreCase;
            }
            ThrowHelpers.Fail(RuntimeFailure.Argument, "The string comparison type passed in is currently not supported. (Parameter 'comparisonType')");
            return null;
        }

        public static StringComparer Create(CultureInfo culture, bool ignoreCase)
            => Create(culture, ignoreCase ? CompareOptions.IgnoreCase : CompareOptions.None);

        public static StringComparer Create(CultureInfo culture, CompareOptions options)
        {
            if (culture == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'culture')");
            return new CultureAwareComparer(culture, options);
        }

        /// <summary>Whether <paramref name="comparer"/> is ordinal (StringComparer.Ordinal or OrdinalIgnoreCase, or EqualityComparer&lt;string&gt;.Default).</summary>
        public static bool IsWellKnownOrdinalComparer(IEqualityComparer<string> comparer, out bool ignoreCase)
        {
            if (comparer is StringComparer stringComparer)
                return stringComparer.IsWellKnownOrdinalComparerCore(out ignoreCase);
            ignoreCase = false;
            // EqualityComparer<string>.Default, and the same made by hand.
            return comparer is StringEqualityComparer || comparer is GenericEqualityComparer<string>;
        }

        private protected virtual bool IsWellKnownOrdinalComparerCore(out bool ignoreCase)
        {
            ignoreCase = false;
            return false;
        }

        public static bool IsWellKnownCultureAwareComparer(IEqualityComparer<string> comparer, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out CompareInfo? compareInfo, out CompareOptions compareOptions)
        {
            if (comparer is StringComparer stringComparer)
                return stringComparer.IsWellKnownCultureAwareComparerCore(out compareInfo, out compareOptions);
            compareInfo = null;
            compareOptions = CompareOptions.None;
            return false;
        }

        private protected virtual bool IsWellKnownCultureAwareComparerCore([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out CompareInfo? compareInfo, out CompareOptions compareOptions)
        {
            compareInfo = null;
            compareOptions = CompareOptions.None;
            return false;
        }

        public int Compare(object? x, object? y)
        {
            if (x == y)
                return 0;
            if (x == null)
                return -1;
            if (y == null)
                return 1;
            if (x is string sa && y is string sb)
                return Compare(sa, sb);
            if (x is IComparable comparable)
                return comparable.CompareTo(y);
            ThrowHelpers.Fail(RuntimeFailure.Argument, "At least one object must implement IComparable.");
            return 0;
        }

        public new bool Equals(object? x, object? y)
        {
            if (x == y)
                return true;
            if (x == null || y == null)
                return false;
            if (x is string sa && y is string sb)
                return Equals(sa, sb);
            return x.Equals(y);
        }

        public int GetHashCode(object obj)
        {
            if (obj == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'obj')");
            return obj is string s ? GetHashCode(s) : obj.GetHashCode();
        }

        public abstract int Compare(string? x, string? y);

        public abstract bool Equals(string? x, string? y);

        public abstract int GetHashCode(string obj);

        private static class InvariantComparers
        {
            // No CompareInfo yet (null stands for the invariant one), so ILC
            // makes these while compiling: nothing runs at startup.
            internal static readonly CultureAwareComparer CaseSensitive = new CultureAwareComparer((CompareInfo?)null, CompareOptions.None);
            internal static readonly CultureAwareComparer IgnoreCase = new CultureAwareComparer((CompareInfo?)null, CompareOptions.IgnoreCase);
        }
    }

    /// <summary>Compares strings by a culture's CompareInfo and CompareOptions.</summary>
    public sealed class CultureAwareComparer : StringComparer, IAlternateEqualityComparer<ReadOnlySpan<char>, string>
    {
        bool IAlternateEqualityComparer<ReadOnlySpan<char>, string>.Equals(ReadOnlySpan<char> alternate, string? other) =>
            other != null && Info.Compare(alternate, Number.AsSpan(other), _options) == 0;
        int IAlternateEqualityComparer<ReadOnlySpan<char>, string>.GetHashCode(ReadOnlySpan<char> alternate) =>
            Info.GetHashCode(alternate, _options);
        string IAlternateEqualityComparer<ReadOnlySpan<char>, string>.Create(ReadOnlySpan<char> alternate) =>
            new string(alternate);

        private const CompareOptions ValidOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreSymbols | CompareOptions.IgnoreNonSpace
            | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth | CompareOptions.NumericOrdering | CompareOptions.StringSort;

        private readonly CompareInfo? _compareInfo; // null: the invariant culture's, made when first used
        private readonly CompareOptions _options;

        private CompareInfo Info => _compareInfo ?? CompareInfo.Invariant;

        internal CultureAwareComparer(CultureInfo culture, CompareOptions options) : this(culture.CompareInfo, options) { }

        internal CultureAwareComparer(CompareInfo? compareInfo, CompareOptions options)
        {
            if ((options & ~ValidOptions) != 0)
                ThrowHelpers.Fail(RuntimeFailure.Argument, "Value of flags is invalid. (Parameter 'options')");
            _compareInfo = compareInfo;
            _options = options;
        }

        public override int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y))
                return 0;
            if (x == null)
                return -1;
            if (y == null)
                return 1;
            return Info.Compare(x, y, _options);
        }

        public override bool Equals(string? x, string? y)
        {
            if (ReferenceEquals(x, y))
                return true;
            if (x == null || y == null)
                return false;
            return Info.Compare(x, y, _options) == 0;
        }

        public override int GetHashCode(string obj)
        {
            if (obj == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'obj')");
            return Info.GetHashCode(obj, _options);
        }

        // Two comparers are equal when they compare the same way.
        public override bool Equals(object? obj)
            => obj is CultureAwareComparer comparer && _options == comparer._options && Info.Equals(comparer.Info);

        public override int GetHashCode() => Info.GetHashCode() ^ ((int)_options & 0x7FFFFFFF);

        private protected override bool IsWellKnownCultureAwareComparerCore(out CompareInfo compareInfo, out CompareOptions compareOptions)
        {
            compareInfo = Info;
            compareOptions = _options;
            return true;
        }
    }

    /// <summary>Compares strings ordinally, char by char (ignoring case by upper case, as .NET).</summary>
    public class OrdinalComparer : StringComparer, IAlternateEqualityComparer<ReadOnlySpan<char>, string>
    {
        bool IAlternateEqualityComparer<ReadOnlySpan<char>, string>.Equals(ReadOnlySpan<char> alternate, string? other) =>
            other != null && (_ignoreCase ? TextCasing.EqualsIgnoreCase(alternate, Number.AsSpan(other)) :
                TextCasing.CompareOrdinal(alternate, Number.AsSpan(other)) == 0);
        int IAlternateEqualityComparer<ReadOnlySpan<char>, string>.GetHashCode(ReadOnlySpan<char> alternate) =>
            _ignoreCase ? TextCasing.GetHashCode(alternate, true) : string.GetHashCode(alternate);
        string IAlternateEqualityComparer<ReadOnlySpan<char>, string>.Create(ReadOnlySpan<char> alternate) =>
            new string(alternate);

        private readonly bool _ignoreCase;

        internal OrdinalComparer(bool ignoreCase) => _ignoreCase = ignoreCase;

        public override int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y))
                return 0;
            if (x == null)
                return -1;
            if (y == null)
                return 1;
            return _ignoreCase ? StringOps.Compare(x, y, StringComparison.OrdinalIgnoreCase) : string.CompareOrdinal(x, y);
        }

        public override bool Equals(string? x, string? y)
        {
            if (ReferenceEquals(x, y))
                return true;
            if (x == null || y == null)
                return false;
            return _ignoreCase ? StringOps.Equals(x, y, StringComparison.OrdinalIgnoreCase) : string.Equals(x, y);
        }

        public override int GetHashCode(string obj)
        {
            if (obj == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'obj')");
            return _ignoreCase ? obj.GetHashCode(StringComparison.OrdinalIgnoreCase) : obj.GetHashCode();
        }

        public override bool Equals(object? obj) => obj is OrdinalComparer comparer && _ignoreCase == comparer._ignoreCase;

        public override int GetHashCode()
        {
            int hashCode = "OrdinalComparer".GetHashCode();
            return _ignoreCase ? ~hashCode : hashCode;
        }

        private protected override bool IsWellKnownOrdinalComparerCore(out bool ignoreCase)
        {
            ignoreCase = _ignoreCase;
            return true;
        }
    }

    internal sealed class OrdinalCaseSensitiveComparer : OrdinalComparer
    {
        internal static readonly OrdinalCaseSensitiveComparer Instance = new OrdinalCaseSensitiveComparer();

        private OrdinalCaseSensitiveComparer() : base(false) { }

        public override int Compare(string? x, string? y) => string.CompareOrdinal(x, y);

        public override bool Equals(string? x, string? y) => string.Equals(x, y);

        public override int GetHashCode(string obj)
        {
            if (obj == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Value cannot be null. (Parameter 'obj')");
            return obj.GetHashCode();
        }
    }

    internal sealed class OrdinalIgnoreCaseComparer : OrdinalComparer
    {
        internal static readonly OrdinalIgnoreCaseComparer Instance = new OrdinalIgnoreCaseComparer();

        private OrdinalIgnoreCaseComparer() : base(true) { }
    }
}
