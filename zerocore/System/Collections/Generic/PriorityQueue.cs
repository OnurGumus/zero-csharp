using System.Diagnostics.CodeAnalysis;

namespace System.Collections.Generic;

/// <summary>A four-way min heap. The backing list owns its storage across arena changes.</summary>
public class PriorityQueue<TElement, TPriority>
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
        IComparer<TPriority>? comparer = null) : this(0, comparer) => EnqueueRange(items);

    public void Clear() => _heap.Clear();
    public int EnsureCapacity(int capacity) => _heap.EnsureCapacity(capacity);
    public void TrimExcess() => _heap.TrimExcess();
    public void Enqueue(TElement element, TPriority priority)
    {
        int index = Count;
        _heap.Add((element, priority));
        Up(index);
    }
    public void EnqueueRange(IEnumerable<(TElement Element, TPriority Priority)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (Count == 0)
        {
            _heap.AddRange(items);
            for (int i = (Count - 2) >> 2; i >= 0; i--) Down(i);
        }
        else foreach (var item in items) Enqueue(item.Element, item.Priority);
    }
    public void EnqueueRange(IEnumerable<TElement> elements, TPriority priority)
    {
        ArgumentNullException.ThrowIfNull(elements);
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
