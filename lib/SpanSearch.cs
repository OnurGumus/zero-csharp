// More of .NET's MemoryExtensions: searching for one of several values,
// counting, trimming given chars, splitting into ranges, and walking lines and
// runes. None of these allocate: they answer with indexes, counts, slices or
// Ranges into the span they were given.
//
// They have .NET's names, signatures and answers (dotnet/runtime's
// MemoryExtensions.cs, MemoryExtensions.Trim.cs and SpanLineEnumerator.cs).
// The ones .NET makes generic are generic here too, with a Span<T> twin for
// each, since C# doesn't infer T through Span<T> -> ReadOnlySpan<T> for the
// receiver. The overloads that take an IEqualityComparer<T>, and the Memory<T>
// ones, are not here.

#nullable enable annotations
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

// Real .NET (dotnet/ZeroCompat) has all of this already.
#if !ZERO_DOTNET
namespace System
{
    public static partial class MemoryExtensions
    {
        // value.Equals(item), as .NET's loops ask it, with null equal only to null.
        static bool Same<T>(T value, T item) where T : IEquatable<T>?
            => value is null ? item is null : value.Equals(item);

        static bool In<T>(T item, T low, T high) where T : IComparable<T>
            => low.CompareTo(item) <= 0 && high.CompareTo(item) >= 0;

        static void CheckRange<T>(T low, T high)
        {
            if (low is null || high is null)
                throw new ArgumentNullException(low is null ? "lowInclusive" : "highInclusive");
        }

        // ---- one value at the start or end ------------------------------------

        /// <summary>Whether the span starts with <paramref name="value"/>.</summary>
        public static bool StartsWith<T>(this ReadOnlySpan<T> span, T value) where T : IEquatable<T>?
            => span.Length != 0 && Same(value, span[0]);

        /// <summary>Whether the span ends with <paramref name="value"/>.</summary>
        public static bool EndsWith<T>(this ReadOnlySpan<T> span, T value) where T : IEquatable<T>?
            => span.Length != 0 && Same(value, span[span.Length - 1]);

        public static bool StartsWith<T>(this Span<T> span, T value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).StartsWith(value);
        public static bool EndsWith<T>(this Span<T> span, T value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).EndsWith(value);

        // ---- one value, or one sequence ---------------------------------------
        //
        // lib/Str.cs has char and byte forms of some of these; C# picks those
        // over the generic ones for a ReadOnlySpan<char> or <byte>, with the
        // same answers.

        /// <summary>The first index of <paramref name="value"/>, or -1.</summary>
        public static int IndexOf<T>(this ReadOnlySpan<T> span, T value) where T : IEquatable<T>?
        {
            for (int i = 0; i < span.Length; i++)
                if (Same(value, span[i]))
                    return i;
            return -1;
        }

        /// <summary>The last index of <paramref name="value"/>, or -1.</summary>
        public static int LastIndexOf<T>(this ReadOnlySpan<T> span, T value) where T : IEquatable<T>?
        {
            for (int i = span.Length - 1; i >= 0; i--)
                if (Same(value, span[i]))
                    return i;
            return -1;
        }

        /// <summary>Whether the span holds <paramref name="value"/>.</summary>
        public static bool Contains<T>(this ReadOnlySpan<T> span, T value) where T : IEquatable<T>?
            => span.IndexOf(value) >= 0;

        /// <summary>Where <paramref name="value"/> first starts in the span, or -1. An empty value is found at 0.</summary>
        public static int IndexOf<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> value) where T : IEquatable<T>?
        {
            for (int i = 0; i <= span.Length - value.Length; i++)
                if (span.Slice(i, value.Length).SequenceEqual(value))
                    return i;
            return -1;
        }

        /// <summary>Where <paramref name="value"/> last starts in the span, or -1. An empty value is found at the end (Length).</summary>
        public static int LastIndexOf<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> value) where T : IEquatable<T>?
        {
            for (int i = span.Length - value.Length; i >= 0; i--)
                if (span.Slice(i, value.Length).SequenceEqual(value))
                    return i;
            return -1;
        }

        /// <summary>Whether the span starts with the items of <paramref name="value"/>.</summary>
        public static bool StartsWith<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> value) where T : IEquatable<T>?
            => value.Length <= span.Length && span.Slice(0, value.Length).SequenceEqual(value);

        /// <summary>Whether the span ends with the items of <paramref name="value"/>.</summary>
        public static bool EndsWith<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> value) where T : IEquatable<T>?
            => value.Length <= span.Length && span.Slice(span.Length - value.Length).SequenceEqual(value);

        /// <summary>
        /// Compares the two item by item with CompareTo (null before anything
        /// else), then by length. As .NET's, chars and bytes answer with the
        /// difference of the first two that differ, or of the lengths; other
        /// types with the first CompareTo that isn't 0, or -1, 0 or 1 for the
        /// lengths.
        /// </summary>
        public static int SequenceCompareTo<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> other) where T : IComparable<T>?
        {
            int length = span.Length < other.Length ? span.Length : other.Length;
            for (int i = 0; i < length; i++)
            {
                T item = span[i];
                int result = item is null ? (other[i] is null ? 0 : -1) : item.CompareTo(other[i]);
                if (result != 0)
                    return result;
            }
            if (typeof(T) == typeof(char) || typeof(T) == typeof(byte))
                return span.Length - other.Length;
            return span.Length.CompareTo(other.Length);
        }

        public static int IndexOf<T>(this Span<T> span, T value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).IndexOf(value);
        public static int LastIndexOf<T>(this Span<T> span, T value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).LastIndexOf(value);
        public static bool Contains<T>(this Span<T> span, T value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).IndexOf(value) >= 0;
        public static int IndexOf<T>(this Span<T> span, ReadOnlySpan<T> value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).IndexOf(value);
        public static int LastIndexOf<T>(this Span<T> span, ReadOnlySpan<T> value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).LastIndexOf(value);
        public static bool StartsWith<T>(this Span<T> span, ReadOnlySpan<T> value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).StartsWith(value);
        public static bool EndsWith<T>(this Span<T> span, ReadOnlySpan<T> value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).EndsWith(value);
        public static int SequenceCompareTo<T>(this Span<T> span, ReadOnlySpan<T> other) where T : IComparable<T>? => ((ReadOnlySpan<T>)span).SequenceCompareTo(other);

        // ---- any of several values ----------------------------------------------

        /// <summary>The first index of <paramref name="value0"/> or <paramref name="value1"/>, or -1.</summary>
        public static int IndexOfAny<T>(this ReadOnlySpan<T> span, T value0, T value1) where T : IEquatable<T>?
        {
            for (int i = 0; i < span.Length; i++)
                if (Same(value0, span[i]) || Same(value1, span[i]))
                    return i;
            return -1;
        }

        /// <summary>The first index of any of the three values, or -1.</summary>
        public static int IndexOfAny<T>(this ReadOnlySpan<T> span, T value0, T value1, T value2) where T : IEquatable<T>?
        {
            for (int i = 0; i < span.Length; i++)
                if (Same(value0, span[i]) || Same(value1, span[i]) || Same(value2, span[i]))
                    return i;
            return -1;
        }

        /// <summary>The first index of any of <paramref name="values"/>, or -1 (also when there are none).</summary>
        public static int IndexOfAny<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> values) where T : IEquatable<T>?
        {
            for (int i = 0; i < span.Length; i++)
                if (Holds(values, span[i]))
                    return i;
            return -1;
        }

        /// <summary>The last index of <paramref name="value0"/> or <paramref name="value1"/>, or -1.</summary>
        public static int LastIndexOfAny<T>(this ReadOnlySpan<T> span, T value0, T value1) where T : IEquatable<T>?
        {
            for (int i = span.Length - 1; i >= 0; i--)
                if (Same(value0, span[i]) || Same(value1, span[i]))
                    return i;
            return -1;
        }

        /// <summary>The last index of any of the three values, or -1.</summary>
        public static int LastIndexOfAny<T>(this ReadOnlySpan<T> span, T value0, T value1, T value2) where T : IEquatable<T>?
        {
            for (int i = span.Length - 1; i >= 0; i--)
                if (Same(value0, span[i]) || Same(value1, span[i]) || Same(value2, span[i]))
                    return i;
            return -1;
        }

        /// <summary>The last index of any of <paramref name="values"/>, or -1 (also when there are none).</summary>
        public static int LastIndexOfAny<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> values) where T : IEquatable<T>?
        {
            for (int i = span.Length - 1; i >= 0; i--)
                if (Holds(values, span[i]))
                    return i;
            return -1;
        }

        static bool Holds<T>(ReadOnlySpan<T> values, T item) where T : IEquatable<T>?
        {
            for (int j = 0; j < values.Length; j++)
                if (Same(values[j], item))
                    return true;
            return false;
        }

        public static bool ContainsAny<T>(this ReadOnlySpan<T> span, T value0, T value1) where T : IEquatable<T>? => span.IndexOfAny(value0, value1) >= 0;
        public static bool ContainsAny<T>(this ReadOnlySpan<T> span, T value0, T value1, T value2) where T : IEquatable<T>? => span.IndexOfAny(value0, value1, value2) >= 0;
        public static bool ContainsAny<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> values) where T : IEquatable<T>? => span.IndexOfAny(values) >= 0;

        public static int IndexOfAny<T>(this Span<T> span, T value0, T value1) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).IndexOfAny(value0, value1);
        public static int IndexOfAny<T>(this Span<T> span, T value0, T value1, T value2) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).IndexOfAny(value0, value1, value2);
        public static int IndexOfAny<T>(this Span<T> span, ReadOnlySpan<T> values) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).IndexOfAny(values);
        public static int LastIndexOfAny<T>(this Span<T> span, T value0, T value1) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).LastIndexOfAny(value0, value1);
        public static int LastIndexOfAny<T>(this Span<T> span, T value0, T value1, T value2) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).LastIndexOfAny(value0, value1, value2);
        public static int LastIndexOfAny<T>(this Span<T> span, ReadOnlySpan<T> values) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).LastIndexOfAny(values);
        public static bool ContainsAny<T>(this Span<T> span, T value0, T value1) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).ContainsAny(value0, value1);
        public static bool ContainsAny<T>(this Span<T> span, T value0, T value1, T value2) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).ContainsAny(value0, value1, value2);
        public static bool ContainsAny<T>(this Span<T> span, ReadOnlySpan<T> values) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).ContainsAny(values);

        // ---- anything but the given values ----------------------------------------

        /// <summary>The first index of an item other than <paramref name="value"/>, or -1.</summary>
        public static int IndexOfAnyExcept<T>(this ReadOnlySpan<T> span, T value) where T : IEquatable<T>?
        {
            for (int i = 0; i < span.Length; i++)
                if (!Same(value, span[i]))
                    return i;
            return -1;
        }

        public static int IndexOfAnyExcept<T>(this ReadOnlySpan<T> span, T value0, T value1) where T : IEquatable<T>?
        {
            for (int i = 0; i < span.Length; i++)
                if (!Same(value0, span[i]) && !Same(value1, span[i]))
                    return i;
            return -1;
        }

        public static int IndexOfAnyExcept<T>(this ReadOnlySpan<T> span, T value0, T value1, T value2) where T : IEquatable<T>?
        {
            for (int i = 0; i < span.Length; i++)
                if (!Same(value0, span[i]) && !Same(value1, span[i]) && !Same(value2, span[i]))
                    return i;
            return -1;
        }

        /// <summary>The first index of an item not in <paramref name="values"/>, or -1. With no values, that is 0 (or -1 for an empty span).</summary>
        public static int IndexOfAnyExcept<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> values) where T : IEquatable<T>?
        {
            for (int i = 0; i < span.Length; i++)
                if (!Holds(values, span[i]))
                    return i;
            return -1;
        }

        /// <summary>The last index of an item other than <paramref name="value"/>, or -1.</summary>
        public static int LastIndexOfAnyExcept<T>(this ReadOnlySpan<T> span, T value) where T : IEquatable<T>?
        {
            for (int i = span.Length - 1; i >= 0; i--)
                if (!Same(value, span[i]))
                    return i;
            return -1;
        }

        public static int LastIndexOfAnyExcept<T>(this ReadOnlySpan<T> span, T value0, T value1) where T : IEquatable<T>?
        {
            for (int i = span.Length - 1; i >= 0; i--)
                if (!Same(value0, span[i]) && !Same(value1, span[i]))
                    return i;
            return -1;
        }

        public static int LastIndexOfAnyExcept<T>(this ReadOnlySpan<T> span, T value0, T value1, T value2) where T : IEquatable<T>?
        {
            for (int i = span.Length - 1; i >= 0; i--)
                if (!Same(value0, span[i]) && !Same(value1, span[i]) && !Same(value2, span[i]))
                    return i;
            return -1;
        }

        public static int LastIndexOfAnyExcept<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> values) where T : IEquatable<T>?
        {
            for (int i = span.Length - 1; i >= 0; i--)
                if (!Holds(values, span[i]))
                    return i;
            return -1;
        }

        public static bool ContainsAnyExcept<T>(this ReadOnlySpan<T> span, T value) where T : IEquatable<T>? => span.IndexOfAnyExcept(value) >= 0;
        public static bool ContainsAnyExcept<T>(this ReadOnlySpan<T> span, T value0, T value1) where T : IEquatable<T>? => span.IndexOfAnyExcept(value0, value1) >= 0;
        public static bool ContainsAnyExcept<T>(this ReadOnlySpan<T> span, T value0, T value1, T value2) where T : IEquatable<T>? => span.IndexOfAnyExcept(value0, value1, value2) >= 0;
        public static bool ContainsAnyExcept<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> values) where T : IEquatable<T>? => span.IndexOfAnyExcept(values) >= 0;

        public static int IndexOfAnyExcept<T>(this Span<T> span, T value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).IndexOfAnyExcept(value);
        public static int IndexOfAnyExcept<T>(this Span<T> span, T value0, T value1) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).IndexOfAnyExcept(value0, value1);
        public static int IndexOfAnyExcept<T>(this Span<T> span, T value0, T value1, T value2) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).IndexOfAnyExcept(value0, value1, value2);
        public static int IndexOfAnyExcept<T>(this Span<T> span, ReadOnlySpan<T> values) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).IndexOfAnyExcept(values);
        public static int LastIndexOfAnyExcept<T>(this Span<T> span, T value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).LastIndexOfAnyExcept(value);
        public static int LastIndexOfAnyExcept<T>(this Span<T> span, T value0, T value1) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).LastIndexOfAnyExcept(value0, value1);
        public static int LastIndexOfAnyExcept<T>(this Span<T> span, T value0, T value1, T value2) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).LastIndexOfAnyExcept(value0, value1, value2);
        public static int LastIndexOfAnyExcept<T>(this Span<T> span, ReadOnlySpan<T> values) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).LastIndexOfAnyExcept(values);
        public static bool ContainsAnyExcept<T>(this Span<T> span, T value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).ContainsAnyExcept(value);
        public static bool ContainsAnyExcept<T>(this Span<T> span, T value0, T value1) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).ContainsAnyExcept(value0, value1);
        public static bool ContainsAnyExcept<T>(this Span<T> span, T value0, T value1, T value2) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).ContainsAnyExcept(value0, value1, value2);
        public static bool ContainsAnyExcept<T>(this Span<T> span, ReadOnlySpan<T> values) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).ContainsAnyExcept(values);

        // ---- a range of values, both ends included --------------------------------

        /// <summary>The first index of an item between <paramref name="lowInclusive"/> and <paramref name="highInclusive"/>, or -1.</summary>
        public static int IndexOfAnyInRange<T>(this ReadOnlySpan<T> span, T lowInclusive, T highInclusive) where T : IComparable<T>
        {
            CheckRange(lowInclusive, highInclusive);
            for (int i = 0; i < span.Length; i++)
                if (In(span[i], lowInclusive, highInclusive))
                    return i;
            return -1;
        }

        /// <summary>The first index of an item outside <paramref name="lowInclusive"/>..<paramref name="highInclusive"/>, or -1.</summary>
        public static int IndexOfAnyExceptInRange<T>(this ReadOnlySpan<T> span, T lowInclusive, T highInclusive) where T : IComparable<T>
        {
            CheckRange(lowInclusive, highInclusive);
            for (int i = 0; i < span.Length; i++)
                if (!In(span[i], lowInclusive, highInclusive))
                    return i;
            return -1;
        }

        public static int LastIndexOfAnyInRange<T>(this ReadOnlySpan<T> span, T lowInclusive, T highInclusive) where T : IComparable<T>
        {
            CheckRange(lowInclusive, highInclusive);
            for (int i = span.Length - 1; i >= 0; i--)
                if (In(span[i], lowInclusive, highInclusive))
                    return i;
            return -1;
        }

        public static int LastIndexOfAnyExceptInRange<T>(this ReadOnlySpan<T> span, T lowInclusive, T highInclusive) where T : IComparable<T>
        {
            CheckRange(lowInclusive, highInclusive);
            for (int i = span.Length - 1; i >= 0; i--)
                if (!In(span[i], lowInclusive, highInclusive))
                    return i;
            return -1;
        }

        public static bool ContainsAnyInRange<T>(this ReadOnlySpan<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => span.IndexOfAnyInRange(lowInclusive, highInclusive) >= 0;
        public static bool ContainsAnyExceptInRange<T>(this ReadOnlySpan<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => span.IndexOfAnyExceptInRange(lowInclusive, highInclusive) >= 0;

        public static int IndexOfAnyInRange<T>(this Span<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => ((ReadOnlySpan<T>)span).IndexOfAnyInRange(lowInclusive, highInclusive);
        public static int IndexOfAnyExceptInRange<T>(this Span<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => ((ReadOnlySpan<T>)span).IndexOfAnyExceptInRange(lowInclusive, highInclusive);
        public static int LastIndexOfAnyInRange<T>(this Span<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => ((ReadOnlySpan<T>)span).LastIndexOfAnyInRange(lowInclusive, highInclusive);
        public static int LastIndexOfAnyExceptInRange<T>(this Span<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => ((ReadOnlySpan<T>)span).LastIndexOfAnyExceptInRange(lowInclusive, highInclusive);
        public static bool ContainsAnyInRange<T>(this Span<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => ((ReadOnlySpan<T>)span).ContainsAnyInRange(lowInclusive, highInclusive);
        public static bool ContainsAnyExceptInRange<T>(this Span<T> span, T lowInclusive, T highInclusive) where T : IComparable<T> => ((ReadOnlySpan<T>)span).ContainsAnyExceptInRange(lowInclusive, highInclusive);

        // ---- counting and common prefixes ---------------------------------------

        /// <summary>How many times <paramref name="value"/> occurs in the span.</summary>
        public static int Count<T>(this ReadOnlySpan<T> span, T value) where T : IEquatable<T>?
        {
            int count = 0;
            for (int i = 0; i < span.Length; i++)
                if (Same(value, span[i]))
                    count++;
            return count;
        }

        /// <summary>How many times <paramref name="value"/> occurs, not overlapping ("aaaa" holds "aa" twice). An empty value occurs 0 times.</summary>
        public static int Count<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> value) where T : IEquatable<T>?
        {
            if (value.Length == 0)
                return 0;
            int count = 0;
            // i <= Length - value.Length, not i + value.Length <= Length: after
            // a match i jumps by value.Length, and the sum could overflow.
            for (int i = 0; i <= span.Length - value.Length;)
            {
                if (span.Slice(i, value.Length).SequenceEqual(value))
                {
                    count++;
                    i += value.Length;
                }
                else
                {
                    i++;
                }
            }
            return count;
        }

        public static int Count<T>(this Span<T> span, T value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).Count(value);
        public static int Count<T>(this Span<T> span, ReadOnlySpan<T> value) where T : IEquatable<T>? => ((ReadOnlySpan<T>)span).Count(value);

        /// <summary>Count each position matching one or more of the supplied values once.</summary>
        public static int CountAny<T>(this ReadOnlySpan<T> span, params ReadOnlySpan<T> values) where T : IEquatable<T>?
        {
            int count = 0;
            for (int i = 0; i < span.Length; i++)
                if (Holds(values, span[i]))
                    count++;
            return count;
        }

        public static int CountAny<T>(this Span<T> span, params ReadOnlySpan<T> values) where T : IEquatable<T>?
            => ((ReadOnlySpan<T>)span).CountAny(values);

        /// <summary>How many items the two spans share at their start.</summary>
        public static int CommonPrefixLength<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> other)
        {
            int length = span.Length < other.Length ? span.Length : other.Length;
            EqualityComparer<T> comparer = EqualityComparer<T>.Default;
            for (int i = 0; i < length; i++)
                if (!comparer.Equals(span[i], other[i]))
                    return i;
            return length;
        }

        public static int CommonPrefixLength<T>(this Span<T> span, ReadOnlySpan<T> other) => ((ReadOnlySpan<T>)span).CommonPrefixLength(other);

        // ---- replacing in place, or into another span -------------------------

        /// <summary>Replaces every <paramref name="oldValue"/> in the span with <paramref name="newValue"/>.</summary>
        public static void Replace<T>(this Span<T> span, T oldValue, T newValue) where T : IEquatable<T>?
        {
            for (int i = 0; i < span.Length; i++)
                if (Same(oldValue, span[i]))
                    span[i] = newValue;
        }

        /// <summary>
        /// Copies <paramref name="source"/> into <paramref name="destination"/>, with every
        /// <paramref name="oldValue"/> replaced. The two may be the same memory, but must not
        /// otherwise overlap.
        /// </summary>
        public static void Replace<T>(this ReadOnlySpan<T> source, Span<T> destination, T oldValue, T newValue) where T : IEquatable<T>?
        {
            if (source.Length == 0)
                return;
            if (source.Length > destination.Length)
                throw new ArgumentException("Destination is too short.", "destination");
            bool overlap;
            unsafe
            {
                // SAFETY: only the addresses are compared; nothing is read or
                // written through them.
                ref T s = ref MemoryMarshal.GetReference(source);
                ref T d = ref MemoryMarshal.GetReference(destination);
                overlap = !Unsafe.AreSame(ref s, ref d)
                    && Unsafe.IsAddressLessThan(ref s, ref Unsafe.Add(ref d, destination.Length))
                    && Unsafe.IsAddressLessThan(ref d, ref Unsafe.Add(ref s, source.Length));
            }
            if (overlap)
                throw new ArgumentException("This operation is invalid on overlapping buffers.");
            for (int i = 0; i < source.Length; i++)
            {
                T item = source[i];
                destination[i] = Same(oldValue, item) ? newValue : item;
            }
        }

        // ---- text: whitespace, trimming given chars -------------------------------

        /// <summary>Whether the span is empty or holds only whitespace (char.IsWhiteSpace).</summary>
        public static bool IsWhiteSpace(this ReadOnlySpan<char> span)
        {
            for (int i = 0; i < span.Length; i++)
                if (!char.IsWhiteSpace(span[i]))
                    return false;
            return true;
        }

        /// <summary>The span without <paramref name="trimChar"/> at either end.</summary>
        public static ReadOnlySpan<char> Trim(this ReadOnlySpan<char> span, char trimChar)
            => span.TrimStart(trimChar).TrimEnd(trimChar);

        public static ReadOnlySpan<char> TrimStart(this ReadOnlySpan<char> span, char trimChar)
        {
            int start = 0;
            while (start < span.Length && span[start] == trimChar)
                start++;
            return span.Slice(start);
        }

        public static ReadOnlySpan<char> TrimEnd(this ReadOnlySpan<char> span, char trimChar)
        {
            int end = span.Length;
            while (end > 0 && span[end - 1] == trimChar)
                end--;
            return span.Slice(0, end);
        }

        /// <summary>The span without any of <paramref name="trimChars"/> at either end. With no trimChars, whitespace is trimmed, as .NET does.</summary>
        public static ReadOnlySpan<char> Trim(this ReadOnlySpan<char> span, ReadOnlySpan<char> trimChars)
            => span.TrimStart(trimChars).TrimEnd(trimChars);

        public static ReadOnlySpan<char> TrimStart(this ReadOnlySpan<char> span, ReadOnlySpan<char> trimChars)
        {
            if (trimChars.IsEmpty)
                return span.TrimStart();
            int start = 0;
            while (start < span.Length && trimChars.IndexOf(span[start]) >= 0)
                start++;
            return span.Slice(start);
        }

        public static ReadOnlySpan<char> TrimEnd(this ReadOnlySpan<char> span, ReadOnlySpan<char> trimChars)
        {
            if (trimChars.IsEmpty)
                return span.TrimEnd();
            int end = span.Length;
            while (end > 0 && trimChars.IndexOf(span[end - 1]) >= 0)
                end--;
            return span.Slice(0, end);
        }

        // ---- trimming a writable span, and any T --------------------------------
        //
        // As .NET's: a Span<char> keeps its own type when trimmed of whitespace,
        // and Trim of a value or a set of values works on any span (a Span<T>
        // gives a Span<T>). Unlike the char overloads, an empty set trims nothing.
        // The Span<T> forms give the read-only form's answer back as writable.

        public static Span<char> Trim(this Span<char> span) => Within(span, ((ReadOnlySpan<char>)span).Trim());

        // The part of span that slice (a read-only part of the same memory) is,
        // writable. Not span.Slice: its range check, never failing here, costs
        // a few hundred bytes on a microcontroller.
        static Span<T> Within<T>(Span<T> span, ReadOnlySpan<T> slice)
        {
            unsafe
            {
                // SAFETY: slice lies inside span (a trim of it), so this is
                // span's own memory, with span's writability.
                return MemoryMarshal.CreateSpan(ref Unsafe.AsRef(in MemoryMarshal.GetReference(slice)), slice.Length);
            }
        }

        public static Span<char> TrimStart(this Span<char> span) => Within(span, ((ReadOnlySpan<char>)span).TrimStart());
        public static Span<char> TrimEnd(this Span<char> span) => Within(span, ((ReadOnlySpan<char>)span).TrimEnd());

        /// <summary>The span without <paramref name="trimElement"/> at either end.</summary>
        public static ReadOnlySpan<T> Trim<T>(this ReadOnlySpan<T> span, T trimElement) where T : IEquatable<T>?
            => span.TrimStart(trimElement).TrimEnd(trimElement);

        public static ReadOnlySpan<T> TrimStart<T>(this ReadOnlySpan<T> span, T trimElement) where T : IEquatable<T>?
        {
            int start = 0;
            while (start < span.Length && Same(trimElement, span[start]))
                start++;
            return span.Slice(start);
        }

        public static ReadOnlySpan<T> TrimEnd<T>(this ReadOnlySpan<T> span, T trimElement) where T : IEquatable<T>?
        {
            int end = span.Length;
            while (end > 0 && Same(trimElement, span[end - 1]))
                end--;
            return span.Slice(0, end);
        }

        /// <summary>The span without any of <paramref name="trimElements"/> at either end; with none, the span as it is.</summary>
        public static ReadOnlySpan<T> Trim<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> trimElements) where T : IEquatable<T>?
            => span.TrimStart(trimElements).TrimEnd(trimElements);

        public static ReadOnlySpan<T> TrimStart<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> trimElements) where T : IEquatable<T>?
        {
            int start = 0;
            while (start < span.Length && Holds(trimElements, span[start]))
                start++;
            return span.Slice(start);
        }

        public static ReadOnlySpan<T> TrimEnd<T>(this ReadOnlySpan<T> span, ReadOnlySpan<T> trimElements) where T : IEquatable<T>?
        {
            int end = span.Length;
            while (end > 0 && Holds(trimElements, span[end - 1]))
                end--;
            return span.Slice(0, end);
        }

        public static Span<T> Trim<T>(this Span<T> span, T trimElement) where T : IEquatable<T>? => Within(span, ((ReadOnlySpan<T>)span).Trim(trimElement));
        public static Span<T> TrimStart<T>(this Span<T> span, T trimElement) where T : IEquatable<T>? => Within(span, ((ReadOnlySpan<T>)span).TrimStart(trimElement));
        public static Span<T> TrimEnd<T>(this Span<T> span, T trimElement) where T : IEquatable<T>? => Within(span, ((ReadOnlySpan<T>)span).TrimEnd(trimElement));
        public static Span<T> Trim<T>(this Span<T> span, ReadOnlySpan<T> trimElements) where T : IEquatable<T>? => Within(span, ((ReadOnlySpan<T>)span).Trim(trimElements));
        public static Span<T> TrimStart<T>(this Span<T> span, ReadOnlySpan<T> trimElements) where T : IEquatable<T>? => Within(span, ((ReadOnlySpan<T>)span).TrimStart(trimElements));
        public static Span<T> TrimEnd<T>(this Span<T> span, ReadOnlySpan<T> trimElements) where T : IEquatable<T>? => Within(span, ((ReadOnlySpan<T>)span).TrimEnd(trimElements));

        // ---- lines and runes --------------------------------------------------------

        /// <summary>
        /// The span's lines, for foreach, as .NET's: a line ends at \r\n, \r, \n, \f,
        /// U+0085, U+2028 or U+2029. "" gives one empty line and "a\n" gives "a" and "".
        /// </summary>
        public static System.Text.SpanLineEnumerator EnumerateLines(this ReadOnlySpan<char> span) => new System.Text.SpanLineEnumerator(span);

        public static System.Text.SpanLineEnumerator EnumerateLines(this Span<char> span) => new System.Text.SpanLineEnumerator(span);

        /// <summary>The span's Unicode scalar values, for foreach; a lone surrogate gives U+FFFD.</summary>
        public static System.Text.SpanRuneEnumerator EnumerateRunes(this ReadOnlySpan<char> span) => new System.Text.SpanRuneEnumerator(span);

        public static System.Text.SpanRuneEnumerator EnumerateRunes(this Span<char> span) => new System.Text.SpanRuneEnumerator(span);

        // ---- splitting into ranges ------------------------------------------------
        //
        // Writes the parts' ranges into destination and returns how many it wrote.
        // When there are more parts than slots, the last slot gets everything after
        // the parts before it, separators included. As .NET's SplitCore, but finding
        // the separators as it goes instead of listing them first.

        /// <summary>Splits on <paramref name="separator"/>, writing each part's Range into <paramref name="destination"/>.</summary>
        public static int Split(this ReadOnlySpan<char> source, Span<Range> destination, char separator, StringSplitOptions options = StringSplitOptions.None)
        {
            CheckSplitOptions(options);
            return SplitCore(source, destination, new ReadOnlySpan<char>(in separator), isAny: true, options);
        }

        /// <summary>Splits on the string <paramref name="separator"/>. An empty separator gives the whole source as the one part.</summary>
        public static int Split(this ReadOnlySpan<char> source, Span<Range> destination, ReadOnlySpan<char> separator, StringSplitOptions options = StringSplitOptions.None)
        {
            CheckSplitOptions(options);
            if (separator.IsEmpty)
            {
                if (destination.IsEmpty)
                    return 0;
                int start = 0, end = source.Length;
                if ((options & StringSplitOptions.TrimEntries) != 0)
                    TrimEntry(source, ref start, ref end);
                if (start != end || (options & StringSplitOptions.RemoveEmptyEntries) == 0)
                {
                    destination[0] = new Range(start, end);
                    return 1;
                }
                return 0;
            }
            return SplitCore(source, destination, separator, isAny: false, options);
        }

        /// <summary>Splits on any of <paramref name="separators"/>; with none, on whitespace.</summary>
        public static int SplitAny(this ReadOnlySpan<char> source, Span<Range> destination, ReadOnlySpan<char> separators, StringSplitOptions options = StringSplitOptions.None)
        {
            CheckSplitOptions(options);
            // As .NET: splitting on whitespace ignores TrimEntries, unless the
            // destination is short enough that the last part may need it.
            if (separators.IsEmpty && destination.Length > source.Length)
                options &= ~StringSplitOptions.TrimEntries;
            return SplitCore(source, destination, separators, isAny: true, options);
        }

        static void CheckSplitOptions(StringSplitOptions options)
        {
            if ((options & ~(StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) != 0)
                throw new ArgumentException("Value of flags is invalid.", "options");
        }

        static void TrimEntry(ReadOnlySpan<char> source, ref int start, ref int end)
        {
            while (start < end && char.IsWhiteSpace(source[start]))
                start++;
            while (end > start && char.IsWhiteSpace(source[end - 1]))
                end--;
        }

        // The index of the next separator at or after `from`, or -1. With isAny,
        // any one char of `separators` (or whitespace if there are none) is a
        // separator, one char long; otherwise `separators` is one string.
        static int NextSeparator(ReadOnlySpan<char> source, int from, ReadOnlySpan<char> separators, bool isAny)
        {
            ReadOnlySpan<char> rest = source.Slice(from);
            int i;
            if (!isAny)
                i = rest.IndexOf(separators);
            else if (separators.IsEmpty)
            {
                i = -1;
                for (int j = 0; j < rest.Length; j++)
                    if (char.IsWhiteSpace(rest[j]))
                    {
                        i = j;
                        break;
                    }
            }
            else
                i = rest.IndexOfAny(separators);
            return i < 0 ? -1 : from + i;
        }

        static int SplitCore(ReadOnlySpan<char> source, Span<Range> destination, ReadOnlySpan<char> separators, bool isAny, StringSplitOptions options)
        {
            if (destination.IsEmpty)
                return 0;
            bool keepEmpty = (options & StringSplitOptions.RemoveEmptyEntries) == 0;
            bool trim = (options & StringSplitOptions.TrimEntries) != 0;

            if (source.Length == 0)
            {
                if (!keepEmpty)
                    return 0;
                destination[0] = default;
                return 1;
            }

            int start = 0, end;
            int count = 0;
            if (destination.Length > 1)
            {
                int separatorLength = isAny ? 1 : separators.Length;
                int lastSlot = destination.Length - 1;
                // Fill all but the last slot. When empty parts are dropped, keep
                // going past them even with the slots full, so the last part
                // doesn't start with them.
                int at;
                while ((count < lastSlot || !keepEmpty) && (at = NextSeparator(source, start, separators, isAny)) >= 0)
                {
                    end = at;
                    if (trim)
                        TrimEntry(source, ref start, ref end);
                    if (start != end || keepEmpty)
                    {
                        if (count >= lastSlot)
                            break;
                        destination[count++] = new Range(start, end);
                    }
                    start = at + separatorLength;
                }
            }

            // The rest of the source, in the last slot (or the next one free).
            end = source.Length;
            if (trim)
                TrimEntry(source, ref start, ref end);
            if (start != end || keepEmpty)
                destination[count++] = new Range(start, end);
            return count;
        }
    }
}

namespace System.Text
{
    /// <summary>The lines of a span, for foreach (MemoryExtensions.EnumerateLines), as .NET's.</summary>
    public ref struct SpanLineEnumerator
    {
        ReadOnlySpan<char> _remaining;
        ReadOnlySpan<char> _current;
        bool _active;

        internal SpanLineEnumerator(ReadOnlySpan<char> buffer)
        {
            _remaining = buffer;
            _current = default;
            _active = true;
        }

        public ReadOnlySpan<char> Current => _current;

        public SpanLineEnumerator GetEnumerator() => this;

        public bool MoveNext()
        {
            if (!_active)
            {
                _current = default;
                return false;
            }
            ReadOnlySpan<char> remaining = _remaining;
            for (int i = 0; i < remaining.Length; i++)
            {
                char c = remaining[i];
                if (c == '\n' || c == '\r' || c == '\f' || c == '\u0085' || c == '\u2028' || c == '\u2029')
                {
                    int stride = c == '\r' && i + 1 < remaining.Length && remaining[i + 1] == '\n' ? 2 : 1;
                    _current = remaining.Slice(0, i);
                    _remaining = remaining.Slice(i + stride);
                    return true;
                }
            }
            // The last line: true once more, so Current can be read.
            _current = remaining;
            _remaining = default;
            _active = false;
            return true;
        }
    }

    /// <summary>The Unicode scalar values of a span, for foreach (MemoryExtensions.EnumerateRunes), as .NET's.</summary>
    public ref struct SpanRuneEnumerator
    {
        ReadOnlySpan<char> _remaining;
        Rune _current;

        internal SpanRuneEnumerator(ReadOnlySpan<char> buffer)
        {
            _remaining = buffer;
            _current = default;
        }

        public Rune Current => _current;

        public SpanRuneEnumerator GetEnumerator() => this;

        public bool MoveNext()
        {
            if (_remaining.IsEmpty)
            {
                _current = default;
                return false;
            }
            // An invalid sequence decodes to U+FFFD, one char long: the
            // replacement is as long as what it replaces.
            Rune.DecodeFromUtf16(_remaining, out _current, out int used);
            _remaining = _remaining.Slice(used);
            return true;
        }
    }
}
#endif
