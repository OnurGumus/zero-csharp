#nullable enable annotations
using Internal.Runtime;
using System.Collections;
using System.Runtime.CompilerServices;

namespace System
{
    /// <summary>An immutable reference pair.</summary>
    public class Tuple<T1, T2> : IComparable, IStructuralEquatable, IStructuralComparable
    {
        public T1 Item1 { get; }
        public T2 Item2 { get; }

        public Tuple(T1 item1, T2 item2)
        {
            Item1 = item1;
            Item2 = item2;
        }

        // Reference tuples use object equality and non-generic IComparable.
        // Keep the boxes of ordinary value types on the stack.
        private static unsafe bool Equal<T>(T x, T y) =>
            default(T) != null
                ? Boxes.Equal(MethodTable.Of<T>(), ref Unsafe.As<T, byte>(ref x),
                    ref Unsafe.As<T, byte>(ref y))
                : object.Equals(x, y);

        private static unsafe int Compare<T>(T x, T y)
        {
            if (default(T) != null)
                return Boxes.Compare(MethodTable.Of<T>(), ref Unsafe.As<T, byte>(ref x),
                    ref Unsafe.As<T, byte>(ref y));
            object? a = x, b = y;
            if (a == null) return b == null ? 0 : -1;
            return b == null ? 1 : ValueType.CompareObjects(a, b);
        }

        public override bool Equals(object? obj) =>
            obj is Tuple<T1, T2> other && Equal(Item1, other.Item1) && Equal(Item2, other.Item2);

        public override int GetHashCode()
        {
            int first = Item1?.GetHashCode() ?? 0;
            return unchecked((first * 33) ^ (Item2?.GetHashCode() ?? 0));
        }

        int IComparable.CompareTo(object? obj)
        {
            if (obj == null) return 1;
            if (obj is not Tuple<T1, T2> other) throw new ArgumentException();
            int order = Compare(Item1, other.Item1);
            return order != 0 ? order : Compare(Item2, other.Item2);
        }

        bool IStructuralEquatable.Equals(object? other, IEqualityComparer comparer) =>
            other is Tuple<T1, T2> pair && comparer.Equals(Item1, pair.Item1)
                && comparer.Equals(Item2, pair.Item2);

        int IStructuralEquatable.GetHashCode(IEqualityComparer comparer) =>
            unchecked((comparer.GetHashCode(Item1!) * 33) ^ comparer.GetHashCode(Item2!));

        int IStructuralComparable.CompareTo(object? other, IComparer comparer)
        {
            if (other == null) return 1;
            if (other is not Tuple<T1, T2> pair) throw new ArgumentException();
            int order = comparer.Compare(Item1, pair.Item1);
            return order != 0 ? order : comparer.Compare(Item2, pair.Item2);
        }

        public override string ToString() => (Item1, Item2).ToString();
    }
}
