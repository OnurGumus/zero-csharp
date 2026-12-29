namespace System
{
    /// <summary>An immutable reference pair.</summary>
    public class Tuple<T1, T2> : IComparable
    {
        public T1 Item1 { get; }
        public T2 Item2 { get; }

        public Tuple(T1 item1, T2 item2)
        {
            Item1 = item1;
            Item2 = item2;
        }

        public override bool Equals(object? obj) =>
            obj is Tuple<T1, T2> other && (Item1, Item2).Equals((other.Item1, other.Item2));

        public override int GetHashCode()
        {
            int first = Item1?.GetHashCode() ?? 0;
            return unchecked((first * 33) ^ (Item2?.GetHashCode() ?? 0));
        }

        int IComparable.CompareTo(object? obj)
        {
            if (obj == null) return 1;
            if (obj is not Tuple<T1, T2> other) throw new ArgumentException();
            return (Item1, Item2).CompareTo((other.Item1, other.Item2));
        }

        public override string ToString() => (Item1, Item2).ToString();
    }
}
