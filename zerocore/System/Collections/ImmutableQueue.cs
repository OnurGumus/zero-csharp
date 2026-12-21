#nullable enable annotations
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System.Collections.Immutable;

public interface IImmutableQueue<T> : IEnumerable<T>
{
    bool IsEmpty { get; }
    IImmutableQueue<T> Clear();
    IImmutableQueue<T> Enqueue(T value);
    IImmutableQueue<T> Dequeue();
    T Peek();
}

public static class ImmutableQueue
{
    public static ImmutableQueue<T> Create<T>() => ImmutableQueue<T>.Empty;
    public static ImmutableQueue<T> Create<T>(T item) => ImmutableQueue<T>.Empty.Enqueue(item);
    public static ImmutableQueue<T> Create<T>(params T[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return Create<T>(new ReadOnlySpan<T>(items));
    }

    public static ImmutableQueue<T> Create<T>(params ReadOnlySpan<T> items)
    {
        var front = ImmutableStack<T>.Empty;
        for (int i = items.Length - 1; i >= 0; i--) front = front.Push(items[i]);
        return front.IsEmpty ? Create<T>() : new(front, ImmutableStack<T>.Empty);
    }

    public static ImmutableQueue<T> CreateRange<T>(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items is T[] array) return Create<T>(array);
        var result = Create<T>();
        foreach (var item in items) result = result.Enqueue(item);
        return result;
    }

    public static IImmutableQueue<T> Dequeue<T>(this IImmutableQueue<T> queue, out T value)
    {
        ArgumentNullException.ThrowIfNull(queue);
        value = queue.Peek();
        return queue.Dequeue();
    }
}

[CollectionBuilder(typeof(ImmutableQueue), nameof(ImmutableQueue.Create))]
public sealed class ImmutableQueue<T> : IImmutableQueue<T>, IHasCollectionHome
{
    // The front runs oldest first. Enqueue pushes onto the other stack.
    // Only a read past the front needs the back in chronological order.
    private readonly ImmutableStack<T> _front, _back;
    private ImmutableStack<T>? _reversed;
    private CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);

    public static ImmutableQueue<T> Empty { get; } = new(ImmutableStack<T>.Empty, ImmutableStack<T>.Empty);

    internal ImmutableQueue(ImmutableStack<T> front, ImmutableStack<T> back)
    {
        _front = front;
        _back = back;
    }

    private ImmutableStack<T> BackInOrder()
    {
        if (_back.IsEmpty) return _back;
        var saved = System.Threading.Interlocked.CompareExchange(ref _reversed, null, null);
        if (saved != null) return saved;
        // The first reader can be in a shorter-lived arena than the queue.
        using (_home.Enter())
        {
            var result = ImmutableStack<T>.Empty;
            foreach (T item in _back) result = result.Push(item);
            return System.Threading.Interlocked.CompareExchange(ref _reversed, result, null) ?? result;
        }
    }

    public bool IsEmpty => _front.IsEmpty;
    public T Peek() => _front.Peek();
    public ref readonly T PeekRef() => ref _front.PeekRef();

    public ImmutableQueue<T> Enqueue(T value) => IsEmpty
        ? new(_front.Push(value), _back)
        : new(_front, _back.Push(value));

    public ImmutableQueue<T> Dequeue()
    {
        var rest = _front.Pop();
        if (!rest.IsEmpty) return new(rest, _back);
        return _back.IsEmpty ? Empty : new(BackInOrder(), ImmutableStack<T>.Empty);
    }

    public ImmutableQueue<T> Dequeue(out T value)
    {
        value = Peek();
        return Dequeue();
    }
    public ImmutableQueue<T> Clear() => Empty;
    IImmutableQueue<T> IImmutableQueue<T>.Clear() => Empty;
    IImmutableQueue<T> IImmutableQueue<T>.Enqueue(T value) => Enqueue(value);
    IImmutableQueue<T> IImmutableQueue<T>.Dequeue() => Dequeue();

    public Enumerator GetEnumerator() => new(this);
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<T>
    {
        private readonly ImmutableQueue<T> _source;
        [ScopeSafe("The cursor only visits the queue's own stacks, including its home-allocated reverse.", nameof(MoveNext))]
        private ImmutableStack<T>? _current;
        private bool _inBack;
        internal Enumerator(ImmutableQueue<T> source)
        {
            _source = source;
            _current = null;
            _inBack = false;
        }
        public T Current => _current == null || _current.IsEmpty
            ? throw new InvalidOperationException() : _current.Peek();
        object? IEnumerator.Current => Current;
        public bool MoveNext()
        {
            if (_current == null) _current = _source._front;
            else if (!_current.IsEmpty) _current = _current.Pop();
            if (_current.IsEmpty && !_inBack)
            {
                _current = _source.BackInOrder();
                _inBack = true;
            }
            return !_current.IsEmpty;
        }
        void IEnumerator.Reset() => this = new Enumerator(_source);
        public void Dispose() { }
    }
}
