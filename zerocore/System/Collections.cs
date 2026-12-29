// The enumeration interfaces. The C# compiler wants them declared before it
// compiles any foreach, even one over an array (which it turns into an
// indexed loop). Arrays implement IEnumerable<T> through Array<T> (Array.cs).

#nullable enable annotations
namespace System.Collections
{
    public interface IEnumerable
    {
        IEnumerator GetEnumerator();
    }

    public interface IEnumerator
    {
        object? Current { get; }
        bool MoveNext();
        void Reset();
    }

    // The untyped collection interfaces, with .NET's members. Arrays implement
    // them (Array.cs), as in .NET; the C# compiler wants them for collection
    // expressions passed where an interface is expected (AddRange([1, 2])):
    // the list it makes for one implements them over an array.
    public interface ICollection : IEnumerable
    {
        int Count { get; }
        bool IsSynchronized { get; }
        object SyncRoot { get; }
        void CopyTo(Array array, int index);
    }

    // The non-generic comparers (StringComparer implements both, as in .NET).
    public interface IComparer
    {
        int Compare(object? x, object? y);
    }

    public interface IEqualityComparer
    {
        bool Equals(object? x, object? y);
        int GetHashCode(object obj);
    }

    public interface IStructuralEquatable
    {
        bool Equals(object? other, IEqualityComparer comparer);
        int GetHashCode(IEqualityComparer comparer);
    }

    public interface IStructuralComparable
    {
        int CompareTo(object? other, IComparer comparer);
    }

    public interface IList : ICollection
    {
        object? this[int index] { get; set; }
        bool IsFixedSize { get; }
        bool IsReadOnly { get; }
        int Add(object? value);
        void Clear();
        bool Contains(object? value);
        int IndexOf(object? value);
        void Insert(int index, object? value);
        void Remove(object? value);
        void RemoveAt(int index);
    }
}

namespace System.Collections.Generic
{
    // `allows ref struct`, as in .NET 9 and later: the tensor dimension spans
    // enumerate TensorSpan<T>s.
    public interface IEnumerable<out T> : IEnumerable
        where T : allows ref struct
    {
        new IEnumerator<T> GetEnumerator();
    }

    public interface IEnumerator<out T> : IEnumerator, IDisposable
        where T : allows ref struct
    {
        new T Current { get; }
    }
}
