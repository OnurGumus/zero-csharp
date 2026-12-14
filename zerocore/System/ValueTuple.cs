#nullable enable annotations
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Internal.Runtime;
using Internal.Runtime.CompilerHelpers;
using System.Runtime;

namespace System
{
    // (a, b) in C#, struct (a, b) in F#. As .NET's: equal when each item is,
    // by EqualityComparer<T>.Default (two equal strings at different addresses
    // too), ordered item by item by Comparer<T>.Default (also boxed, through
    // IComparable, as Comparer<object> does), and printed as "(1, 2)". Not
    // .NET's IStructuralEquatable, IStructuralComparable or ITuple. The compiler doesn't make the field-by-field comparison it
    // makes for other structs (ValueType) for these, as in .NET, so a tuple
    // compares only through the methods here. Each is compiled only for the
    // tuple types a program calls it on.
    internal static unsafe class ValueTupleText
    {
        // A struct's ToString is called on a copy boxed on the stack (Boxes),
        // where .NET boxes it on the heap.
        internal static string Of<T>(T item)
        {
            if (default(T) != null)
                return Boxes.Text(MethodTable.Of<T>(), ref Unsafe.As<T, byte>(ref item));
            return item == null ? "" : item.ToString();
        }

        internal static void Mismatch()
            => ThrowHelpers.Fail(RuntimeFailure.Argument, "Argument must be of the tuple's type.");
    }

    // What every ValueTuple is, so an eight-item one can tell whether its
    // Rest is a tuple (as .NET's ITupleInternal).
    internal interface IValueTupleInternal : IKeepsNoArgument { }

    // A tuple of one: the compiler's for an eighth item (TRest below), and
    // F#'s for struct tuples.
    public struct ValueTuple<T1>
        : IEquatable<ValueTuple<T1>>, IComparable<ValueTuple<T1>>, IComparable, IValueTupleInternal
    {
        public T1 Item1;

        public ValueTuple(T1 item1)
        {
            Item1 = item1;
        }

        public bool Equals(ValueTuple<T1> other)
            => EqualityComparer<T1>.Default.Equals(Item1, other.Item1);

        public override bool Equals(object? obj) => obj is ValueTuple<T1> other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(EqualityComparer<T1>.Default.GetHashCode(Item1));
            return hash.ToHashCode();
        }

        public int CompareTo(ValueTuple<T1> other)
        {
            return Comparer<T1>.Default.Compare(Item1, other.Item1);
        }

        // Null goes first, as .NET's; another type is an error.
        public int CompareTo(object? other)
        {
            if (other == null)
                return 1;
            if (other is not ValueTuple<T1> tuple)
            {
                ValueTupleText.Mismatch();
                return 0;
            }
            return CompareTo(tuple);
        }

        public override string ToString()
            => "(" + ValueTupleText.Of(Item1) + ")";
    }

    public struct ValueTuple<T1, T2>
        : IEquatable<ValueTuple<T1, T2>>, IComparable<ValueTuple<T1, T2>>, IComparable, IValueTupleInternal
    {
        public T1 Item1;
        public T2 Item2;

        public ValueTuple(T1 item1, T2 item2)
        {
            Item1 = item1;
            Item2 = item2;
        }

        public bool Equals(ValueTuple<T1, T2> other)
            => EqualityComparer<T1>.Default.Equals(Item1, other.Item1)
                && EqualityComparer<T2>.Default.Equals(Item2, other.Item2);

        public override bool Equals(object? obj) => obj is ValueTuple<T1, T2> other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(EqualityComparer<T1>.Default.GetHashCode(Item1));
            hash.Add(EqualityComparer<T2>.Default.GetHashCode(Item2));
            return hash.ToHashCode();
        }

        public int CompareTo(ValueTuple<T1, T2> other)
        {
            int c1 = Comparer<T1>.Default.Compare(Item1, other.Item1);
            if (c1 != 0)
                return c1;
            return Comparer<T2>.Default.Compare(Item2, other.Item2);
        }

        // Null goes first, as .NET's; another type is an error.
        public int CompareTo(object? other)
        {
            if (other == null)
                return 1;
            if (other is not ValueTuple<T1, T2> tuple)
            {
                ValueTupleText.Mismatch();
                return 0;
            }
            return CompareTo(tuple);
        }

        public override string ToString()
            => "(" + ValueTupleText.Of(Item1) + ", "
                + ValueTupleText.Of(Item2) + ")";
    }

    public struct ValueTuple<T1, T2, T3>
        : IEquatable<ValueTuple<T1, T2, T3>>, IComparable<ValueTuple<T1, T2, T3>>, IComparable, IValueTupleInternal
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;

        public ValueTuple(T1 item1, T2 item2, T3 item3)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
        }

        public bool Equals(ValueTuple<T1, T2, T3> other)
            => EqualityComparer<T1>.Default.Equals(Item1, other.Item1)
                && EqualityComparer<T2>.Default.Equals(Item2, other.Item2)
                && EqualityComparer<T3>.Default.Equals(Item3, other.Item3);

        public override bool Equals(object? obj) => obj is ValueTuple<T1, T2, T3> other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(EqualityComparer<T1>.Default.GetHashCode(Item1));
            hash.Add(EqualityComparer<T2>.Default.GetHashCode(Item2));
            hash.Add(EqualityComparer<T3>.Default.GetHashCode(Item3));
            return hash.ToHashCode();
        }

        public int CompareTo(ValueTuple<T1, T2, T3> other)
        {
            int c1 = Comparer<T1>.Default.Compare(Item1, other.Item1);
            if (c1 != 0)
                return c1;
            int c2 = Comparer<T2>.Default.Compare(Item2, other.Item2);
            if (c2 != 0)
                return c2;
            return Comparer<T3>.Default.Compare(Item3, other.Item3);
        }

        // Null goes first, as .NET's; another type is an error.
        public int CompareTo(object? other)
        {
            if (other == null)
                return 1;
            if (other is not ValueTuple<T1, T2, T3> tuple)
            {
                ValueTupleText.Mismatch();
                return 0;
            }
            return CompareTo(tuple);
        }

        public override string ToString()
            => "(" + ValueTupleText.Of(Item1) + ", "
                + ValueTupleText.Of(Item2) + ", "
                + ValueTupleText.Of(Item3) + ")";
    }

    public struct ValueTuple<T1, T2, T3, T4>
        : IEquatable<ValueTuple<T1, T2, T3, T4>>, IComparable<ValueTuple<T1, T2, T3, T4>>, IComparable, IValueTupleInternal
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;
        public T4 Item4;

        public ValueTuple(T1 item1, T2 item2, T3 item3, T4 item4)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
        }

        public bool Equals(ValueTuple<T1, T2, T3, T4> other)
            => EqualityComparer<T1>.Default.Equals(Item1, other.Item1)
                && EqualityComparer<T2>.Default.Equals(Item2, other.Item2)
                && EqualityComparer<T3>.Default.Equals(Item3, other.Item3)
                && EqualityComparer<T4>.Default.Equals(Item4, other.Item4);

        public override bool Equals(object? obj) => obj is ValueTuple<T1, T2, T3, T4> other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(EqualityComparer<T1>.Default.GetHashCode(Item1));
            hash.Add(EqualityComparer<T2>.Default.GetHashCode(Item2));
            hash.Add(EqualityComparer<T3>.Default.GetHashCode(Item3));
            hash.Add(EqualityComparer<T4>.Default.GetHashCode(Item4));
            return hash.ToHashCode();
        }

        public int CompareTo(ValueTuple<T1, T2, T3, T4> other)
        {
            int c1 = Comparer<T1>.Default.Compare(Item1, other.Item1);
            if (c1 != 0)
                return c1;
            int c2 = Comparer<T2>.Default.Compare(Item2, other.Item2);
            if (c2 != 0)
                return c2;
            int c3 = Comparer<T3>.Default.Compare(Item3, other.Item3);
            if (c3 != 0)
                return c3;
            return Comparer<T4>.Default.Compare(Item4, other.Item4);
        }

        // Null goes first, as .NET's; another type is an error.
        public int CompareTo(object? other)
        {
            if (other == null)
                return 1;
            if (other is not ValueTuple<T1, T2, T3, T4> tuple)
            {
                ValueTupleText.Mismatch();
                return 0;
            }
            return CompareTo(tuple);
        }

        public override string ToString()
            => "(" + ValueTupleText.Of(Item1) + ", "
                + ValueTupleText.Of(Item2) + ", "
                + ValueTupleText.Of(Item3) + ", "
                + ValueTupleText.Of(Item4) + ")";
    }

    public struct ValueTuple<T1, T2, T3, T4, T5>
        : IEquatable<ValueTuple<T1, T2, T3, T4, T5>>, IComparable<ValueTuple<T1, T2, T3, T4, T5>>, IComparable, IValueTupleInternal
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;
        public T4 Item4;
        public T5 Item5;

        public ValueTuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
            Item5 = item5;
        }

        public bool Equals(ValueTuple<T1, T2, T3, T4, T5> other)
            => EqualityComparer<T1>.Default.Equals(Item1, other.Item1)
                && EqualityComparer<T2>.Default.Equals(Item2, other.Item2)
                && EqualityComparer<T3>.Default.Equals(Item3, other.Item3)
                && EqualityComparer<T4>.Default.Equals(Item4, other.Item4)
                && EqualityComparer<T5>.Default.Equals(Item5, other.Item5);

        public override bool Equals(object? obj) => obj is ValueTuple<T1, T2, T3, T4, T5> other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(EqualityComparer<T1>.Default.GetHashCode(Item1));
            hash.Add(EqualityComparer<T2>.Default.GetHashCode(Item2));
            hash.Add(EqualityComparer<T3>.Default.GetHashCode(Item3));
            hash.Add(EqualityComparer<T4>.Default.GetHashCode(Item4));
            hash.Add(EqualityComparer<T5>.Default.GetHashCode(Item5));
            return hash.ToHashCode();
        }

        public int CompareTo(ValueTuple<T1, T2, T3, T4, T5> other)
        {
            int c1 = Comparer<T1>.Default.Compare(Item1, other.Item1);
            if (c1 != 0)
                return c1;
            int c2 = Comparer<T2>.Default.Compare(Item2, other.Item2);
            if (c2 != 0)
                return c2;
            int c3 = Comparer<T3>.Default.Compare(Item3, other.Item3);
            if (c3 != 0)
                return c3;
            int c4 = Comparer<T4>.Default.Compare(Item4, other.Item4);
            if (c4 != 0)
                return c4;
            return Comparer<T5>.Default.Compare(Item5, other.Item5);
        }

        // Null goes first, as .NET's; another type is an error.
        public int CompareTo(object? other)
        {
            if (other == null)
                return 1;
            if (other is not ValueTuple<T1, T2, T3, T4, T5> tuple)
            {
                ValueTupleText.Mismatch();
                return 0;
            }
            return CompareTo(tuple);
        }

        public override string ToString()
            => "(" + ValueTupleText.Of(Item1) + ", "
                + ValueTupleText.Of(Item2) + ", "
                + ValueTupleText.Of(Item3) + ", "
                + ValueTupleText.Of(Item4) + ", "
                + ValueTupleText.Of(Item5) + ")";
    }

    public struct ValueTuple<T1, T2, T3, T4, T5, T6>
        : IEquatable<ValueTuple<T1, T2, T3, T4, T5, T6>>, IComparable<ValueTuple<T1, T2, T3, T4, T5, T6>>, IComparable, IValueTupleInternal
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;
        public T4 Item4;
        public T5 Item5;
        public T6 Item6;

        public ValueTuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
            Item5 = item5;
            Item6 = item6;
        }

        public bool Equals(ValueTuple<T1, T2, T3, T4, T5, T6> other)
            => EqualityComparer<T1>.Default.Equals(Item1, other.Item1)
                && EqualityComparer<T2>.Default.Equals(Item2, other.Item2)
                && EqualityComparer<T3>.Default.Equals(Item3, other.Item3)
                && EqualityComparer<T4>.Default.Equals(Item4, other.Item4)
                && EqualityComparer<T5>.Default.Equals(Item5, other.Item5)
                && EqualityComparer<T6>.Default.Equals(Item6, other.Item6);

        public override bool Equals(object? obj) => obj is ValueTuple<T1, T2, T3, T4, T5, T6> other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(EqualityComparer<T1>.Default.GetHashCode(Item1));
            hash.Add(EqualityComparer<T2>.Default.GetHashCode(Item2));
            hash.Add(EqualityComparer<T3>.Default.GetHashCode(Item3));
            hash.Add(EqualityComparer<T4>.Default.GetHashCode(Item4));
            hash.Add(EqualityComparer<T5>.Default.GetHashCode(Item5));
            hash.Add(EqualityComparer<T6>.Default.GetHashCode(Item6));
            return hash.ToHashCode();
        }

        public int CompareTo(ValueTuple<T1, T2, T3, T4, T5, T6> other)
        {
            int c1 = Comparer<T1>.Default.Compare(Item1, other.Item1);
            if (c1 != 0)
                return c1;
            int c2 = Comparer<T2>.Default.Compare(Item2, other.Item2);
            if (c2 != 0)
                return c2;
            int c3 = Comparer<T3>.Default.Compare(Item3, other.Item3);
            if (c3 != 0)
                return c3;
            int c4 = Comparer<T4>.Default.Compare(Item4, other.Item4);
            if (c4 != 0)
                return c4;
            int c5 = Comparer<T5>.Default.Compare(Item5, other.Item5);
            if (c5 != 0)
                return c5;
            return Comparer<T6>.Default.Compare(Item6, other.Item6);
        }

        // Null goes first, as .NET's; another type is an error.
        public int CompareTo(object? other)
        {
            if (other == null)
                return 1;
            if (other is not ValueTuple<T1, T2, T3, T4, T5, T6> tuple)
            {
                ValueTupleText.Mismatch();
                return 0;
            }
            return CompareTo(tuple);
        }

        public override string ToString()
            => "(" + ValueTupleText.Of(Item1) + ", "
                + ValueTupleText.Of(Item2) + ", "
                + ValueTupleText.Of(Item3) + ", "
                + ValueTupleText.Of(Item4) + ", "
                + ValueTupleText.Of(Item5) + ", "
                + ValueTupleText.Of(Item6) + ")";
    }

    public struct ValueTuple<T1, T2, T3, T4, T5, T6, T7>
        : IEquatable<ValueTuple<T1, T2, T3, T4, T5, T6, T7>>, IComparable<ValueTuple<T1, T2, T3, T4, T5, T6, T7>>, IComparable, IValueTupleInternal
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;
        public T4 Item4;
        public T5 Item5;
        public T6 Item6;
        public T7 Item7;

        public ValueTuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6, T7 item7)
        {
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
            Item5 = item5;
            Item6 = item6;
            Item7 = item7;
        }

        public bool Equals(ValueTuple<T1, T2, T3, T4, T5, T6, T7> other)
            => EqualityComparer<T1>.Default.Equals(Item1, other.Item1)
                && EqualityComparer<T2>.Default.Equals(Item2, other.Item2)
                && EqualityComparer<T3>.Default.Equals(Item3, other.Item3)
                && EqualityComparer<T4>.Default.Equals(Item4, other.Item4)
                && EqualityComparer<T5>.Default.Equals(Item5, other.Item5)
                && EqualityComparer<T6>.Default.Equals(Item6, other.Item6)
                && EqualityComparer<T7>.Default.Equals(Item7, other.Item7);

        public override bool Equals(object? obj) => obj is ValueTuple<T1, T2, T3, T4, T5, T6, T7> other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(EqualityComparer<T1>.Default.GetHashCode(Item1));
            hash.Add(EqualityComparer<T2>.Default.GetHashCode(Item2));
            hash.Add(EqualityComparer<T3>.Default.GetHashCode(Item3));
            hash.Add(EqualityComparer<T4>.Default.GetHashCode(Item4));
            hash.Add(EqualityComparer<T5>.Default.GetHashCode(Item5));
            hash.Add(EqualityComparer<T6>.Default.GetHashCode(Item6));
            hash.Add(EqualityComparer<T7>.Default.GetHashCode(Item7));
            return hash.ToHashCode();
        }

        public int CompareTo(ValueTuple<T1, T2, T3, T4, T5, T6, T7> other)
        {
            int c1 = Comparer<T1>.Default.Compare(Item1, other.Item1);
            if (c1 != 0)
                return c1;
            int c2 = Comparer<T2>.Default.Compare(Item2, other.Item2);
            if (c2 != 0)
                return c2;
            int c3 = Comparer<T3>.Default.Compare(Item3, other.Item3);
            if (c3 != 0)
                return c3;
            int c4 = Comparer<T4>.Default.Compare(Item4, other.Item4);
            if (c4 != 0)
                return c4;
            int c5 = Comparer<T5>.Default.Compare(Item5, other.Item5);
            if (c5 != 0)
                return c5;
            int c6 = Comparer<T6>.Default.Compare(Item6, other.Item6);
            if (c6 != 0)
                return c6;
            return Comparer<T7>.Default.Compare(Item7, other.Item7);
        }

        // Null goes first, as .NET's; another type is an error.
        public int CompareTo(object? other)
        {
            if (other == null)
                return 1;
            if (other is not ValueTuple<T1, T2, T3, T4, T5, T6, T7> tuple)
            {
                ValueTupleText.Mismatch();
                return 0;
            }
            return CompareTo(tuple);
        }

        public override string ToString()
            => "(" + ValueTupleText.Of(Item1) + ", "
                + ValueTupleText.Of(Item2) + ", "
                + ValueTupleText.Of(Item3) + ", "
                + ValueTupleText.Of(Item4) + ", "
                + ValueTupleText.Of(Item5) + ", "
                + ValueTupleText.Of(Item6) + ", "
                + ValueTupleText.Of(Item7) + ")";
    }

    // Eight items and more: the compiler puts the eighth on in Rest, a tuple.
    public struct ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest>
        : IEquatable<ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest>>,
          IComparable<ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest>>, IComparable, IValueTupleInternal
        where TRest : struct
    {
        public T1 Item1;
        public T2 Item2;
        public T3 Item3;
        public T4 Item4;
        public T5 Item5;
        public T6 Item6;
        public T7 Item7;
        public TRest Rest;

        public ValueTuple(T1 item1, T2 item2, T3 item3, T4 item4, T5 item5, T6 item6, T7 item7, TRest rest)
        {
            if (!RestIsTuple())
                ThrowHelpers.Fail(RuntimeFailure.Argument, "The last element of an eight element ValueTuple must be a ValueTuple.");
            Item1 = item1;
            Item2 = item2;
            Item3 = item3;
            Item4 = item4;
            Item5 = item5;
            Item6 = item6;
            Item7 = item7;
            Rest = rest;
        }

        public bool Equals(ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> other)
            => EqualityComparer<T1>.Default.Equals(Item1, other.Item1)
                && EqualityComparer<T2>.Default.Equals(Item2, other.Item2)
                && EqualityComparer<T3>.Default.Equals(Item3, other.Item3)
                && EqualityComparer<T4>.Default.Equals(Item4, other.Item4)
                && EqualityComparer<T5>.Default.Equals(Item5, other.Item5)
                && EqualityComparer<T6>.Default.Equals(Item6, other.Item6)
                && EqualityComparer<T7>.Default.Equals(Item7, other.Item7)
                && EqualityComparer<TRest>.Default.Equals(Rest, other.Rest);

        public override bool Equals(object? obj) => obj is ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(EqualityComparer<T1>.Default.GetHashCode(Item1));
            hash.Add(EqualityComparer<T2>.Default.GetHashCode(Item2));
            hash.Add(EqualityComparer<T3>.Default.GetHashCode(Item3));
            hash.Add(EqualityComparer<T4>.Default.GetHashCode(Item4));
            hash.Add(EqualityComparer<T5>.Default.GetHashCode(Item5));
            hash.Add(EqualityComparer<T6>.Default.GetHashCode(Item6));
            hash.Add(EqualityComparer<T7>.Default.GetHashCode(Item7));
            hash.Add(EqualityComparer<TRest>.Default.GetHashCode(Rest));
            return hash.ToHashCode();
        }

        public int CompareTo(ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> other)
        {
            int c1 = Comparer<T1>.Default.Compare(Item1, other.Item1);
            if (c1 != 0)
                return c1;
            int c2 = Comparer<T2>.Default.Compare(Item2, other.Item2);
            if (c2 != 0)
                return c2;
            int c3 = Comparer<T3>.Default.Compare(Item3, other.Item3);
            if (c3 != 0)
                return c3;
            int c4 = Comparer<T4>.Default.Compare(Item4, other.Item4);
            if (c4 != 0)
                return c4;
            int c5 = Comparer<T5>.Default.Compare(Item5, other.Item5);
            if (c5 != 0)
                return c5;
            int c6 = Comparer<T6>.Default.Compare(Item6, other.Item6);
            if (c6 != 0)
                return c6;
            int c7 = Comparer<T7>.Default.Compare(Item7, other.Item7);
            if (c7 != 0)
                return c7;
            return Comparer<TRest>.Default.Compare(Rest, other.Rest);
        }

        // Null goes first, as .NET's; another type is an error.
        public int CompareTo(object? other)
        {
            if (other == null)
                return 1;
            if (other is not ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest> tuple)
            {
                ValueTupleText.Mismatch();
                return 0;
            }
            return CompareTo(tuple);
        }

        // Whether TRest is a tuple, from its method table: `default(TRest) is
        // IValueTupleInternal` would box where the code is shared between
        // instantiations (TRest = ValueTuple<string>).
        private static unsafe bool RestIsTuple()
            => TypeCast.Implements(MethodTable.Of<TRest>(), MethodTable.Of<IValueTupleInternal>());

        // A tuple in Rest prints as "(8, 9)": its items go on after Item7's.
        // Anything else there (set without the constructor) prints whole.
        public override string ToString()
        {
            string rest = ValueTupleText.Of(Rest);
            return "(" + ValueTupleText.Of(Item1) + ", "
                + ValueTupleText.Of(Item2) + ", "
                + ValueTupleText.Of(Item3) + ", "
                + ValueTupleText.Of(Item4) + ", "
                + ValueTupleText.Of(Item5) + ", "
                + ValueTupleText.Of(Item6) + ", "
                + ValueTupleText.Of(Item7) + ", "
                + (RestIsTuple() ? rest.Substring(1) : rest + ")");
        }
    }
}
