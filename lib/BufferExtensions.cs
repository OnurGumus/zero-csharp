#if !ZERO_DOTNET
using System.Buffers;

namespace System;

public static partial class MemoryExtensions
{
    public static Span<T> AsSpan<T>(this ArraySegment<T> segment) => segment;
    public static Span<T> AsSpan<T>(this ArraySegment<T> segment, int start) => segment.AsSpan().Slice(start);
    public static Span<T> AsSpan<T>(this ArraySegment<T> segment, int start, int length) =>
        segment.AsSpan().Slice(start, length);
    public static Memory<T> AsMemory<T>(this ArraySegment<T> segment) => segment;
    public static Memory<T> AsMemory<T>(this ArraySegment<T> segment, int start) => segment.AsMemory().Slice(start);
    public static Memory<T> AsMemory<T>(this ArraySegment<T> segment, int start, int length) =>
        segment.AsMemory().Slice(start, length);

    public static int IndexOfAny(this ReadOnlySpan<char> span, SearchValues<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var terms = (SearchValues.Strings)values;
        int first = -1;
        foreach (string term in terms.Values)
        {
            int found = span.IndexOf(term.AsSpan(), terms.Comparison);
            if (found == 0) return 0;
            if (found > 0 && (first < 0 || found < first)) first = found;
        }
        return first;
    }
    public static bool ContainsAny(this ReadOnlySpan<char> span, SearchValues<string> values) =>
        span.IndexOfAny(values) >= 0;
    public static int IndexOfAny(this Span<char> span, SearchValues<string> values) =>
        ((ReadOnlySpan<char>)span).IndexOfAny(values);
    public static bool ContainsAny(this Span<char> span, SearchValues<string> values) =>
        ((ReadOnlySpan<char>)span).ContainsAny(values);

    static int Search<T>(ReadOnlySpan<T> span, SearchValues<T> values, bool except, bool backwards)
        where T : IEquatable<T>?
    {
        if (values == null) throw new ArgumentNullException(nameof(values));
        for (int i = 0; i < span.Length; i++)
        {
            int index = backwards ? span.Length - 1 - i : i;
            if (values.Contains(span[index]) != except) return index;
        }
        return -1;
    }
    public static int IndexOfAny<T>(this ReadOnlySpan<T> span, SearchValues<T> values)
        where T : IEquatable<T>? => Search<T>(span, values, false, false);
    public static int LastIndexOfAny<T>(this ReadOnlySpan<T> span, SearchValues<T> values)
        where T : IEquatable<T>? => Search<T>(span, values, false, true);
    public static bool ContainsAny<T>(this ReadOnlySpan<T> span, SearchValues<T> values)
        where T : IEquatable<T>? => Search<T>(span, values, false, false) >= 0;
    public static int IndexOfAnyExcept<T>(this ReadOnlySpan<T> span, SearchValues<T> values)
        where T : IEquatable<T>? => Search<T>(span, values, true, false);
    public static int LastIndexOfAnyExcept<T>(this ReadOnlySpan<T> span, SearchValues<T> values)
        where T : IEquatable<T>? => Search<T>(span, values, true, true);
    public static bool ContainsAnyExcept<T>(this ReadOnlySpan<T> span, SearchValues<T> values)
        where T : IEquatable<T>? => Search<T>(span, values, true, false) >= 0;
    public static int IndexOfAny<T>(this Span<T> span, SearchValues<T> values)
        where T : IEquatable<T>? => Search<T>(span, values, false, false);
    public static int LastIndexOfAny<T>(this Span<T> span, SearchValues<T> values)
        where T : IEquatable<T>? => Search<T>(span, values, false, true);
    public static bool ContainsAny<T>(this Span<T> span, SearchValues<T> values)
        where T : IEquatable<T>? => Search<T>(span, values, false, false) >= 0;
    public static int IndexOfAnyExcept<T>(this Span<T> span, SearchValues<T> values)
        where T : IEquatable<T>? => Search<T>(span, values, true, false);
    public static int LastIndexOfAnyExcept<T>(this Span<T> span, SearchValues<T> values)
        where T : IEquatable<T>? => Search<T>(span, values, true, true);
    public static bool ContainsAnyExcept<T>(this Span<T> span, SearchValues<T> values)
        where T : IEquatable<T>? => Search<T>(span, values, true, false) >= 0;
}
#endif
