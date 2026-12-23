namespace System.Collections.Generic;

public sealed class LinkedListNode<T>
{
    public LinkedListNode(T value) => _value = value;
    private T _value;
    public T Value { get => _value; set => _value = value; }
    public ref T ValueRef => ref _value;
    public LinkedList<T>? List { get; internal set; }
    public LinkedListNode<T>? Previous { get; internal set; }
    public LinkedListNode<T>? Next { get; internal set; }
}

public class LinkedList<T> : ICollection<T>, IReadOnlyCollection<T>, IHasCollectionHome
{
    private CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
    private int _version;
    public int Count { get; private set; }
    public LinkedListNode<T>? First { get; private set; }
    public LinkedListNode<T>? Last { get; private set; }
    public LinkedList() { }
    public LinkedList(IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        unsafe
        {
            Exception? error = CollectionMemory.Fill(this, collection, &Fill, _home);
            if (error == null) return;
            while (First != null)
            {
                var node = First;
                First = node.Next;
                CollectionMemory.Free(node, _home);
            }
            throw error;
        }
    }

    private static void Fill(LinkedList<T> target, IEnumerable<T> source) => target.Populate(source);

    private void Populate(IEnumerable<T> collection)
    {
        foreach (T item in collection) AddLast(item);
    }
    private LinkedListNode<T> NewNode(T value)
    {
        using var scope = _home.Enter();
        return new(value);
    }
    private void Validate(LinkedListNode<T> node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.List != this) throw new InvalidOperationException("The LinkedList node does not belong to current LinkedList.");
    }
    private void Insert(LinkedListNode<T>? left, LinkedListNode<T> node, LinkedListNode<T>? right)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.List != null) throw new InvalidOperationException("The LinkedList node already belongs to a LinkedList.");
        node.List = this;
        node.Previous = left;
        node.Next = right;
        if (left == null) First = node; else left.Next = node;
        if (right == null) Last = node; else right.Previous = node;
        Count++;
        _version++;
    }
    public void AddFirst(LinkedListNode<T> node) => Insert(null, node, First);
    public void AddLast(LinkedListNode<T> node) => Insert(Last, node, null);
    public LinkedListNode<T> AddFirst(T value)
    {
        var node = NewNode(value);
        AddFirst(node);
        return node;
    }
    public LinkedListNode<T> AddLast(T value)
    {
        var node = NewNode(value);
        AddLast(node);
        return node;
    }
    public void AddAfter(LinkedListNode<T> node, LinkedListNode<T> newNode)
    {
        Validate(node);
        Insert(node, newNode, node.Next);
    }
    public void AddBefore(LinkedListNode<T> node, LinkedListNode<T> newNode)
    {
        Validate(node);
        Insert(node.Previous, newNode, node);
    }
    public LinkedListNode<T> AddAfter(LinkedListNode<T> node, T value)
    {
        Validate(node);
        var next = NewNode(value);
        AddAfter(node, next);
        return next;
    }
    public LinkedListNode<T> AddBefore(LinkedListNode<T> node, T value)
    {
        Validate(node);
        var previous = NewNode(value);
        AddBefore(node, previous);
        return previous;
    }
    public void Remove(LinkedListNode<T> node)
    {
        Validate(node);
        if (node.Previous == null) First = node.Next; else node.Previous.Next = node.Next;
        if (node.Next == null) Last = node.Previous; else node.Next.Previous = node.Previous;
        node.List = null;
        node.Next = node.Previous = null;
        Count--;
        _version++;
    }
    public void RemoveFirst() => Remove(First ?? throw new InvalidOperationException("The LinkedList is empty."));
    public void RemoveLast() => Remove(Last ?? throw new InvalidOperationException("The LinkedList is empty."));
    public LinkedListNode<T>? Find(T value)
    {
        for (var n = First; n != null; n = n.Next)
            if (EqualityComparer<T>.Default.Equals(value, n.Value)) return n;
        return null;
    }
    public LinkedListNode<T>? FindLast(T value)
    {
        for (var n = Last; n != null; n = n.Previous)
            if (EqualityComparer<T>.Default.Equals(value, n.Value)) return n;
        return null;
    }
    public bool Contains(T value) => Find(value) != null;
    public bool Remove(T value)
    {
        var node = Find(value);
        if (node == null) return false;
        Remove(node);
        return true;
    }
    public void Clear()
    {
        while (First != null) Remove(First);
        _version++;
    }
    public void CopyTo(T[] array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        if ((uint)index > (uint)array.Length) throw new ArgumentOutOfRangeException(nameof(index));
        if (Count > array.Length - index) throw new ArgumentException();
        for (var n = First; n != null; n = n.Next) array[index++] = n.Value;
    }
    bool ICollection<T>.IsReadOnly => false;
    void ICollection<T>.Add(T item) => AddLast(item);
    public Enumerator GetEnumerator() => new(this);
    IEnumerator<T> IEnumerable<T>.GetEnumerator() =>
        Count == 0 ? ((IEnumerable<T>)Array.Empty<T>()).GetEnumerator() : GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)this).GetEnumerator();

    public struct Enumerator : IEnumerator<T>
    {
        private readonly LinkedList<T> _list;
        private readonly int _version;
        private LinkedListNode<T>? _next;
        internal Enumerator(LinkedList<T> list)
        {
            _list = list;
            _version = list._version;
            _next = list.First;
            Current = default!;
        }
        public T Current { get; private set; }
        private bool _on;
        object? IEnumerator.Current => _on ? Current : throw new InvalidOperationException();
        public bool MoveNext()
        {
            if (_version != _list._version) throw new InvalidOperationException();
            _on = _next != null;
            if (_next == null) return false;
            Current = _next.Value;
            _next = _next.Next;
            return true;
        }
        void IEnumerator.Reset()
        {
            if (_version != _list._version) throw new InvalidOperationException();
            _next = _list.First;
            _on = false;
            Current = default!;
        }
        public void Dispose() { }
    }
}
