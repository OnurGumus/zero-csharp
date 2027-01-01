using System.Diagnostics.CodeAnalysis;

namespace System.Collections.Generic;

/// <summary>A four-way min heap. The backing list owns its storage across arena changes.</summary>
public class PriorityQueue<TElement, TPriority> : ICollectionNode
{
    private readonly List<(TElement Element, TPriority Priority)> _heap;
    public IComparer<TPriority> Comparer { get; }
    public int Count => _heap.Count;
    public int Capacity => _heap.Capacity;
    public PriorityQueue() : this(0, null) { }
    public PriorityQueue(int initialCapacity) : this(initialCapacity, null) { }
    public PriorityQueue(IComparer<TPriority>? comparer) : this(0, comparer) { }
    public PriorityQueue(int initialCapacity, IComparer<TPriority>? comparer)
    {
        _heap = new(initialCapacity);
        Comparer = comparer ?? Comparer<TPriority>.Default;
    }
    public PriorityQueue(IEnumerable<(TElement Element, TPriority Priority)> items,
        IComparer<TPriority>? comparer = null) : this(0, comparer)
    {
        if (!CollectionMemory.NeedsMark(_heap.Home)) { Populate(items); return; }
        Exception? error = CollectionMemory.Fill(Populate, items);
        if (error == null) return;
        _heap.Abandon();
        throw error;
    }

    private void Populate(object input)
    {
        var items = (IEnumerable<(TElement Element, TPriority Priority)>)input;
        if (items is ICollection<(TElement Element, TPriority Priority)> known) _heap.Capacity = known.Count;
        EnqueueRange(items);
    }

    private UnorderedItemsCollection? _unordered;
    public UnorderedItemsCollection UnorderedItems
    {
        get
        {
            if (_unordered != null) return _unordered;
            using var scope = _heap.Home.Enter();
            return _unordered = new UnorderedItemsCollection(this);
        }
    }

    public sealed class UnorderedItemsCollection :
        IReadOnlyCollection<(TElement Element, TPriority Priority)>, ICollection
    {
        private readonly PriorityQueue<TElement, TPriority> _queue;
        internal UnorderedItemsCollection(PriorityQueue<TElement, TPriority> queue) => _queue = queue;
        public int Count => _queue.Count;
        bool ICollection.IsSynchronized => false;
        object ICollection.SyncRoot => this;
        void ICollection.CopyTo(Array array, int index)
        {
            ArgumentNullException.ThrowIfNull(array);
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            if (array.Length - index < Count) throw new ArgumentException();
            if (array is (TElement, TPriority)[] pairs) _queue._heap.CopyTo(pairs, index);
            else if (array is object[] objects)
            {
                foreach (var pair in this) objects[index++] = pair;
            }
            else throw new ArgumentException("Invalid array type.", nameof(array));
        }
        public struct Enumerator : IEnumerator<(TElement Element, TPriority Priority)>
        {
            private List<(TElement, TPriority)>.Enumerator _inner;
            internal Enumerator(PriorityQueue<TElement, TPriority> queue) => _inner = queue._heap.GetEnumerator();
            public (TElement Element, TPriority Priority) Current => _inner.Current;
            object IEnumerator.Current => Current;
            public bool MoveNext() => _inner.MoveNext();
            private static void Reset<T>(ref T iterator) where T : IEnumerator => iterator.Reset();
            void IEnumerator.Reset() => Reset(ref _inner);
            public void Dispose() { }
        }
        public Enumerator GetEnumerator() => new(_queue);
        IEnumerator<(TElement Element, TPriority Priority)>
            IEnumerable<(TElement Element, TPriority Priority)>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public bool Remove(TElement element, [MaybeNullWhen(false)] out TElement removedElement,
        [MaybeNullWhen(false)] out TPriority priority, IEqualityComparer<TElement>? equalityComparer = null)
    {
        equalityComparer ??= EqualityComparer<TElement>.Default;
        for (int i = 0; i < Count; i++)
        {
            if (!equalityComparer.Equals(element, _heap[i].Element)) continue;
            (removedElement, priority) = _heap[i];
            int last = Count - 1;
            if (i != last) _heap[i] = _heap[last];
            _heap.RemoveAt(last);
            if (i != last)
            {
                if (Comparer.Compare(_heap[i].Priority, priority) < 0) Up(i);
                else Down(i);
            }
            return true;
        }
        removedElement = default;
        priority = default;
        return false;
    }

    public void Clear() => _heap.Clear();
    public int EnsureCapacity(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        // At least four more, as in .NET.
        if (Capacity < capacity)
        {
            _heap._version++;
            _heap.Capacity = Capacity > int.MaxValue / 2 - 4 ? capacity :
                Math.Max(capacity, Math.Max(Capacity * 2, Capacity + 4));
        }
        return Capacity;
    }
    public void TrimExcess()
    {
        int before = Capacity;
        _heap.TrimExcess();
        if (Capacity != before) _heap._version++;
    }
    public void Enqueue(TElement element, TPriority priority)
    {
        int index = Count;
        Append(element, priority);
        Up(index);
    }
    private void Append(TElement element, TPriority priority)
    {
        if (Count == Capacity) EnsureCapacity(checked(Count + 1));
        _heap.Add((element, priority));
    }
    public void EnqueueRange(IEnumerable<(TElement Element, TPriority Priority)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items is ICollection<(TElement Element, TPriority Priority)> known)
            EnsureCapacity(checked(Count + known.Count));
        if (Count == 0)
        {
            foreach (var item in items) Append(item.Element, item.Priority);
            for (int i = (Count - 2) >> 2; i >= 0; i--) Down(i);
        }
        else foreach (var item in items) Enqueue(item.Element, item.Priority);
    }
    public void EnqueueRange(IEnumerable<TElement> elements, TPriority priority)
    {
        ArgumentNullException.ThrowIfNull(elements);
        if (elements is ICollection<TElement> known) EnsureCapacity(checked(Count + known.Count));
        foreach (var element in elements) Enqueue(element, priority);
    }
    private void Up(int index)
    {
        var node = _heap[index];
        while (index > 0)
        {
            int parent = (index - 1) >> 2;
            if (Comparer.Compare(node.Priority, _heap[parent].Priority) >= 0) break;
            _heap[index] = _heap[parent];
            index = parent;
        }
        _heap[index] = node;
    }
    private void Down(int index)
    {
        var node = _heap[index];
        int child;
        while ((child = CollectionBounds.FirstChild(index, Count)) >= 0)
        {
            int end = child + Math.Min(4, Count - child);
            for (int i = child + 1; i < end; i++)
                if (Comparer.Compare(_heap[i].Priority, _heap[child].Priority) < 0) child = i;
            if (Comparer.Compare(node.Priority, _heap[child].Priority) <= 0) break;
            _heap[index] = _heap[child];
            index = child;
        }
        _heap[index] = node;
    }
    public bool TryPeek([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (Count == 0) { element = default; priority = default; return false; }
        (element, priority) = _heap[0];
        return true;
    }
    public TElement Peek() => Count > 0 ? _heap[0].Element : throw new InvalidOperationException("Queue empty.");
    public TElement Dequeue()
    {
        TElement element = Peek();
        _heap[0] = _heap[Count - 1];
        _heap.RemoveAt(Count - 1);
        if (Count > 0) Down(0);
        return element;
    }
    public bool TryDequeue([MaybeNullWhen(false)] out TElement element, [MaybeNullWhen(false)] out TPriority priority)
    {
        if (!TryPeek(out element, out priority)) return false;
        Dequeue();
        return true;
    }
    public TElement DequeueEnqueue(TElement element, TPriority priority)
    {
        TElement previous = Peek();
        _heap[0] = (element, priority);
        Down(0);
        return previous;
    }
    public TElement EnqueueDequeue(TElement element, TPriority priority) =>
        Count > 0 && Comparer.Compare(priority, _heap[0].Priority) > 0
            ? DequeueEnqueue(element, priority) : element;
}
