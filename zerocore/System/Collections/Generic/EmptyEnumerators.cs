// The shared enumerators the collections give for foreach through an
// interface when they are empty (EmptyEnumerator, NeverStartedEnumerator).

#nullable enable annotations
namespace System.Collections.Generic
{
    // What IEnumerable<T>.GetEnumerator() returns for an empty List, HashSet,
    // Queue or Stack, as in .NET: one shared enumerator, which allocates
    // nothing. Like .NET's (SZGenericArrayEnumerator<T>.Empty), it remembers
    // whether anyone has called MoveNext, for Current's message.
    internal sealed class EmptyEnumerator<T> : IEnumerator<T>
    {
        internal static readonly EmptyEnumerator<T> Instance = new EmptyEnumerator<T>();
        private int _index = -1;

        public bool MoveNext()
        {
            _index = 0;
            return false;
        }

        public T Current => throw new InvalidOperationException(_index < 0 ? "Enumeration has not started. Call MoveNext." : "Enumeration already finished.");
        object? IEnumerator.Current => Current;
        public void Reset() => _index = -1;
        public void Dispose() { }
    }

    // The same for an empty Dictionary, whose shared enumerator (.NET's
    // GenericEmptyEnumerator<T>) always says it hasn't started.
    internal sealed class NeverStartedEnumerator<T> : IEnumerator<T>
    {
        internal static readonly NeverStartedEnumerator<T> Instance = new NeverStartedEnumerator<T>();
        public bool MoveNext() => false;
        public T Current => throw new InvalidOperationException("Enumeration has not started. Call MoveNext.");
        object? IEnumerator.Current => Current;
        public void Reset() { }
        public void Dispose() { }
    }
}
