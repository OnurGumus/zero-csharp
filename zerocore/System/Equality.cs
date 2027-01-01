#nullable enable annotations
using Internal.Runtime.CompilerHelpers;
using System.Runtime;
using Internal.Runtime;
using System.Runtime.CompilerServices;

namespace System
{
    public interface ICloneable
    {
        object Clone();
    }

    public interface IEquatable<T>
    {
        bool Equals(T? other);
    }

    // Negative if this goes before other, positive if after, zero if either will do.
    public interface IComparable<in T>
    {
        int CompareTo(T? other);
    }

    // The same, for any object: F# takes a type that implements it as one that
    // supports comparison (the `comparison` constraint).
    public interface IComparable
    {
        int CompareTo(object? obj);
    }

    public delegate int Comparison<in T>(T x, T y);

    // Something that supplies formatting rules: CultureInfo and
    // NumberFormatInfo. Only the invariant culture exists, so formatting and
    // parsing don't ask; every provider means the invariant culture.
    public interface IFormatProvider
    {
        object? GetFormat(Type formatType);
    }

    // A value that takes a format string, as string.Format's "{0:F2}" and
    // $"{x:F2}" pass it.
    public interface IFormattable
    {
        string ToString(string? format, IFormatProvider? formatProvider);
    }

    public interface IUtf8SpanFormattable
    {
        bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider);
    }

    // The same, written into a span instead of a new string.
    public interface ISpanFormattable : IFormattable
    {
        bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider);
    }
}

namespace System.Collections.Generic
{
    /// <summary>Compare an alternate key directly. Create materializes a key for storage.</summary>
    public interface IAlternateEqualityComparer<in TAlternate, T>
        where TAlternate : allows ref struct where T : allows ref struct
    {
        bool Equals(TAlternate? alternate, T? other);
        int GetHashCode(TAlternate alternate);
        T Create(TAlternate alternate);
    }

    public interface IEqualityComparer<in T>
    {
        bool Equals(T? x, T? y);
        int GetHashCode(T obj);
    }

    /// <summary>Compares objects by identity, ignoring value equality and hash overrides.</summary>
    public sealed class ReferenceEqualityComparer : IEqualityComparer<object?>, System.Collections.IEqualityComparer
    {
        private ReferenceEqualityComparer() { }

        public static ReferenceEqualityComparer Instance { get; } = new ReferenceEqualityComparer();

        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);

        public int GetHashCode(object? obj) => RuntimeHelpers.GetHashCode(obj);
    }

    public interface IComparer<in T>
    {
        int Compare(T? x, T? y);
    }

    // EqualityComparer<T>.Default and Comparer<T>.Default, without reflection.
    //
    // .NET's NativeAOT compiler replaces the body of an [Intrinsic] Create() in
    // these two classes, for each T the program uses, with `new` of the class
    // that fits T. It looks the classes up by name in System.Private.CoreLib,
    // which is what bflat takes zerocore for:
    //
    //   T is string (EqualityComparer only)          StringEqualityComparer
    //   T implements IEquatable<T> / IComparable<T>  Generic{Equality}Comparer<T>
    //   T is an enum                                 Enum{Equality}Comparer<T>
    //   T is a Nullable<U>                           Nullable{Equality}Comparer<U>
    //   anything else                                Object{Equality}Comparer<T>
    //
    // so a struct that implements IEquatable<T> is compared by a direct call to
    // its Equals(T), with no boxing (which in zero mode would allocate memory
    // that is never freed). The compiler also knows which class Default returns,
    // so EqualityComparer<T>.Default.Equals(a, b) becomes that direct call.
    // Create's own body runs only where the compiler can't tell T (shared code).
    public abstract class EqualityComparer<T> : IEqualityComparer<T>
    {
        // Made by a static constructor, so it is allocated outside any object scope
        // open when Default is first used (lib/Arena.cs), where a cache filled
        // lazily would be freed with the scope.
        private static class DefaultHolder
        {
            internal static readonly EqualityComparer<T> Value = Create();
        }

        public static EqualityComparer<T> Default
        {
            [Intrinsic]
            get => DefaultHolder.Value;
        }

        [Intrinsic]
        private static EqualityComparer<T> Create() => typeof(T) == typeof(string)
            ? (EqualityComparer<T>)(object)new StringEqualityComparer()
            : new ObjectEqualityComparer<T>();

        public abstract bool Equals(T? x, T? y);

        public abstract int GetHashCode(T obj);
    }

    public sealed class GenericEqualityComparer<T> : EqualityComparer<T> where T : IEquatable<T>
    {
        public override bool Equals(T? x, T? y)
        {
            if (x != null)
                return y != null && x.Equals(y);
            return y == null;
        }

        public override int GetHashCode(T obj) => obj == null ? 0 : obj.GetHashCode();
    }

    public sealed class StringEqualityComparer : EqualityComparer<string>,
        IAlternateEqualityComparer<ReadOnlySpan<char>, string>
    {
        bool IAlternateEqualityComparer<ReadOnlySpan<char>, string>.Equals(ReadOnlySpan<char> alternate, string? other) =>
            other != null && Globalization.TextCasing.CompareOrdinal(alternate, Number.AsSpan(other)) == 0;
        int IAlternateEqualityComparer<ReadOnlySpan<char>, string>.GetHashCode(ReadOnlySpan<char> alternate) =>
            string.GetHashCode(alternate);
        string IAlternateEqualityComparer<ReadOnlySpan<char>, string>.Create(ReadOnlySpan<char> alternate) =>
            new string(alternate);

        public override bool Equals(string? x, string? y) => string.Equals(x, y);

        public override int GetHashCode(string obj) => obj == null ? 0 : obj.GetHashCode();
    }

    public sealed class NullableEqualityComparer<T> : EqualityComparer<T?> where T : struct
    {
        public override bool Equals(T? x, T? y)
        {
            if (x.HasValue)
                return y.HasValue && EqualityComparer<T>.Default.Equals(x.GetValueOrDefault(), y.GetValueOrDefault());
            return !y.HasValue;
        }

        public override int GetHashCode(T? obj) => obj.HasValue ? EqualityComparer<T>.Default.GetHashCode(obj.GetValueOrDefault()) : 0;
    }

    // Compares an enum's value, without the boxing that Enum.Equals(object) needs.
    public sealed class EnumEqualityComparer<T> : EqualityComparer<T> where T : struct, Enum
    {
        public override bool Equals(T x, T y) => EnumValue.Bits(ref x) == EnumValue.Bits(ref y);

        public override int GetHashCode(T obj)
        {
            ulong bits = EnumValue.Bits(ref obj);
            return (int)bits ^ (int)(bits >> 32);
        }
    }

    // For a T that implements neither IEquatable<T> nor anything else the
    // compiler picks a comparer for. A class is compared by its Equals(object).
    // A struct whose bytes decide its equality (RuntimeHelpers.IsBitwiseEquatable)
    // is compared by its bytes, and hashed by them unless it has its own
    // GetHashCode; any other by its own Equals and GetHashCode, or
    // ValueType's (field by field), called on copies on the stack (see
    // Boxes). Only a program's own struct that overrides Equals(object)
    // allocates here: the box of the argument to it, which it could keep.
    // (.NET boxes on every call here.)
    public sealed unsafe class ObjectEqualityComparer<T> : EqualityComparer<T>
    {
        public override bool Equals(T? x, T? y)
        {
            if (default(T) != null) // a struct: the compiler keeps one branch
            {
                ref byte a = ref Unsafe.As<T?, byte>(ref x);
                ref byte b = ref Unsafe.As<T?, byte>(ref y);
                if (RuntimeHelpers.IsBitwiseEquatable<T>())
                    return ValueType.BytesEqual(ref a, ref b, MethodTable.Of<T>()->ValueTypeSize);
                return Boxes.Equal(MethodTable.Of<T>(), ref a, ref b);
            }
            if (x != null)
                return y != null && x.Equals(y);
            return y == null;
        }

        public override int GetHashCode(T obj)
        {
            if (default(T) != null)
            {
                ref byte data = ref Unsafe.As<T, byte>(ref obj);
                if (RuntimeHelpers.IsBitwiseEquatable<T>())
                {
                    nint own = ValueType.OwnHashCode(MethodTable.Of<T>());
                    if (own != 0)
                        return Boxes.Hash(MethodTable.Of<T>(), ref data, own);
                    return Number.HashBytes((byte*)Unsafe.AsPointer(ref data), (int)MethodTable.Of<T>()->ValueTypeSize);
                }
                return Boxes.Hash(MethodTable.Of<T>(), ref data);
            }
            return obj == null ? 0 : obj.GetHashCode();
        }
    }

    // Null goes before everything else, as in .NET.
    public abstract class Comparer<T> : IComparer<T>
    {
        // Made by a static constructor, so it is allocated outside any object scope
        // open when Default is first used (lib/Arena.cs), where a cache filled
        // lazily would be freed with the scope.
        private static class DefaultHolder
        {
            internal static readonly Comparer<T> Value = Create();
        }

        public static Comparer<T> Default
        {
            [Intrinsic]
            get => DefaultHolder.Value;
        }

        [Intrinsic]
        private static Comparer<T> Create() => new ObjectComparer<T>();

        // A comparer that calls comparison. Calling it goes through a delegate;
        // a struct that implements IComparer<T> is faster where a method takes one.
        public static Comparer<T> Create(Comparison<T> comparison)
        {
            if (comparison == null)
                ThrowHelpers.Fail(RuntimeFailure.ArgumentNull, "Comparer.Create: comparison is null");
            return new ComparisonComparer<T>(comparison);
        }

        public abstract int Compare(T? x, T? y);
    }

    public sealed class GenericComparer<T> : Comparer<T> where T : IComparable<T>
    {
        public override int Compare(T? x, T? y)
        {
            if (x != null)
                return y != null ? x.CompareTo(y) : 1;
            return y != null ? -1 : 0;
        }
    }

    public sealed class NullableComparer<T> : Comparer<T?> where T : struct
    {
        public override int Compare(T? x, T? y)
        {
            if (x.HasValue)
                return y.HasValue ? Comparer<T>.Default.Compare(x.GetValueOrDefault(), y.GetValueOrDefault()) : 1;
            return y.HasValue ? -1 : 0;
        }
    }

    // By the underlying value, as a signed or an unsigned number as the enum's type is.
    public sealed unsafe class EnumComparer<T> : Comparer<T> where T : struct, Enum
    {
        public override int Compare(T x, T y)
        {
            ulong a = EnumValue.Bits(ref x), b = EnumValue.Bits(ref y);
            if (a == b)
                return 0;
            if (EnumValue.IsSigned<T>())
                return EnumValue.SignExtend<T>(a) < EnumValue.SignExtend<T>(b) ? -1 : 1;
            return a < b ? -1 : 1;
        }
    }

    // For a T the compiler finds no IComparable<T> on, or in shared code it
    // can't see T in. As .NET's: T's IComparable<T> if the object has it
    // (exactly: `is IComparable<T>` would need generic variance for T = object,
    // which zero mode refuses), else the non-generic IComparable of either
    // side, which Comparer<object>.Default needs for boxed numbers and strings.
    public sealed unsafe class ObjectComparer<T> : Comparer<T>
    {
        public override int Compare(T? x, T? y)
        {
            if (default(T) != null) // a struct: compared through boxes on the stack
                return Boxes.Compare(MethodTable.Of<T>(),
                    ref Unsafe.As<T?, byte>(ref x), ref Unsafe.As<T?, byte>(ref y));
            object? a = x, b = y;
            if (a == b)
                return 0;
            if (a == null)
                return -1;
            if (b == null)
                return 1;
            if (TypeCast.Implements(a.m_pEEType, MethodTable.Of<IComparable<T>>()))
                return Unsafe.As<IComparable<T>>(a).CompareTo(y);
            return ValueType.CompareObjects(a, b);
        }
    }

    internal sealed class ComparisonComparer<T> : Comparer<T>
    {
        private readonly Comparison<T> _comparison;

        public ComparisonComparer(Comparison<T> comparison) => _comparison = comparison;

        public override int Compare(T? x, T? y) => _comparison(x!, y!);
    }

    internal static unsafe class EnumValue
    {
        // The value's bits, zero-extended to 64.
        public static ulong Bits<T>(ref T value)
        {
            switch (Unsafe.SizeOf<T>())
            {
                case 1: return Unsafe.As<T, byte>(ref value);
                case 2: return Unsafe.As<T, ushort>(ref value);
                case 4: return Unsafe.As<T, uint>(ref value);
                default: return Unsafe.As<T, ulong>(ref value);
            }
        }

        public static bool IsSigned<T>()
        {
            uint kind = MethodTable.Of<T>()->ElementTypeKind;
            return kind == 4 || kind == 6 || kind == 8 || kind == 10 || kind == 12;
        }

        public static long SignExtend<T>(ulong bits)
        {
            switch (Unsafe.SizeOf<T>())
            {
                case 1: return (sbyte)bits;
                case 2: return (short)bits;
                case 4: return (int)bits;
                default: return (long)bits;
            }
        }
    }
}
