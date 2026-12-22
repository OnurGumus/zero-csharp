#nullable enable annotations
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace System.Collections.Immutable;

public interface IImmutableStack<T> : IEnumerable<T>
{
    bool IsEmpty { get; }
    IImmutableStack<T> Clear();
    IImmutableStack<T> Push(T value);
    IImmutableStack<T> Pop();
    T Peek();
}

public static class ImmutableStack
{
    public static ImmutableStack<T> Create<T>() => ImmutableStack<T>.Empty;
    public static ImmutableStack<T> Create<T>(T item) => ImmutableStack<T>.Empty.Push(item);
    public static ImmutableStack<T> Create<T>(params T[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return Create<T>(new ReadOnlySpan<T>(items));
    }

    public static ImmutableStack<T> Create<T>(params ReadOnlySpan<T> items)
    {
        var result = Create<T>();
        foreach (var item in items) result = result.Push(item);
        return result;
    }

    public static ImmutableStack<T> CreateRange<T>(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items is T[] array) return Create<T>(array);
        var result = Create<T>();
        foreach (var item in items) result = result.Push(item);
        return result;
    }

    public static IImmutableStack<T> Pop<T>(this IImmutableStack<T> stack, out T value)
    {
        ArgumentNullException.ThrowIfNull(stack);
        value = stack.Peek();
        return stack.Pop();
    }
}

[CollectionBuilder(typeof(ImmutableStack), nameof(ImmutableStack.Create))]
public sealed class ImmutableStack<T> : IImmutableStack<T>
{
    private readonly T _head;
    private readonly ImmutableStack<T>? _tail;
    public static ImmutableStack<T> Empty { get; } = new();

    private ImmutableStack() => _head = default!;
    private ImmutableStack(T head, ImmutableStack<T> tail)
    {
        _head = head;
        _tail = tail;
    }

    public bool IsEmpty => _tail == null;
    public T Peek() => PeekRef();
    public ref readonly T PeekRef()
    {
        if (IsEmpty) throw EmptyError();
        return ref _head;
    }
    private static InvalidOperationException EmptyError() =>
        new InvalidOperationException("This operation does not apply to an empty instance.");

    public ImmutableStack<T> Push(T value) => new(value, this);
    public ImmutableStack<T> Pop() => _tail ?? throw EmptyError();

    public ImmutableStack<T> Pop(out T value)
    {
        value = Peek();
        return Pop();
    }
    public ImmutableStack<T> Clear() => Empty;
    IImmutableStack<T> IImmutableStack<T>.Clear() => Empty;
    IImmutableStack<T> IImmutableStack<T>.Push(T value) => Push(value);
    IImmutableStack<T> IImmutableStack<T>.Pop() => Pop();

    public Enumerator GetEnumerator() => new(this);
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<T>
    {
        private readonly ImmutableStack<T> _source;
        [ScopeSafe("Pop returns an existing tail of the enumerator's source stack.", nameof(MoveNext))]
        private ImmutableStack<T>? _current;
        internal Enumerator(ImmutableStack<T> source)
        {
            _source = source;
            _current = null;
        }
        public T Current => _current == null || _current.IsEmpty
            ? throw new InvalidOperationException() : _current.Peek();
        object? IEnumerator.Current => Current;
        public bool MoveNext()
        {
            if (_current == null) _current = _source;
            else if (!_current.IsEmpty) _current = _current.Pop();
            return !_current.IsEmpty;
        }
        void IEnumerator.Reset() => this = new Enumerator(_source);
        public void Dispose() { }
    }
}
