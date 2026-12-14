// Queue<T> (first in, first out) and Stack<T> (last in, first out): .NET's,
// for items of any type.
//
//   var work = new Queue<string>();
//   work.Enqueue("a");
//   while (work.TryDequeue(out string next)) ...
//
// The members, the growth (Queue: twice, at least 4 more; Stack: 4, then
// twice), the order enumeration gives (Queue: front first; Stack: top first),
// and the exceptions and their messages are .NET's; scripts/collections-check
// compares them with .NET's over random operations. Memory as List's
// (CollectionMemory.cs).

#nullable enable annotations
namespace System.Collections.Generic
{
    /// <summary>A first-in, first-out queue, in a circular array that grows as needed.</summary>
    public class Queue<T> : IEnumerable<T>, IReadOnlyCollection<T>, IHasCollectionHome
    {
        private const int MaxLength = 0x7FFFFFC7;

        private CollectionHome _home = CollectionHome.Here(); // where its arrays come from

        void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
        private T[]? _array; // null until the first item, or capacity 0
        // A valid index or a successful grow guarantees storage.
        private T[] Items => _array!;
        private int _head;  // the first item
        private int _tail;  // where the next item goes
        private int _size;
        private int _version;

        /// <summary>An empty queue, with no array yet.</summary>
        public Queue() { }

        /// <summary>An empty queue with room for capacity items.</summary>
        public Queue(int capacity)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(capacity);
            if (capacity > 0)
                _array = CollectionMemory.NewArray<T>(capacity, _home);
        }

        /// <summary>A queue of collection's items, the first at the front.</summary>
        public Queue(IEnumerable<T> collection)
        {
            if (collection == null)
                throw new ArgumentNullException("collection");
            if (collection is ICollection<T> c)
            {
                int count = c.Count;
                if (count > 0)
                {
                    _array = CollectionMemory.NewArray<T>(count, _home);
                    c.CopyTo(_array, 0);
                    _size = count;
                }
            }
            else
            {
                foreach (T item in collection)
                {
                    if (_size == Capacity)
                        SetCapacity(_size == 0 ? 4 : _size * 2);
                    Items[_size++] = item;
                }
            }
            _tail = _size == Capacity ? 0 : _size;
        }

        /// <summary>How many items there are.</summary>
        public int Count => _size;

        /// <summary>How many items fit before the queue must grow.</summary>
        public int Capacity => _array == null ? 0 : _array.Length;

        /// <summary>Adds item at the back.</summary>
        public void Enqueue(T item)
        {
            if (_size == Capacity)
                Grow(_size + 1);
            Items[_tail] = item;
            MoveNext(ref _tail);
            _size++;
            _version++;
        }

        /// <summary>Removes and returns the item at the front: InvalidOperationException if empty.</summary>
        public T Dequeue()
        {
            if (_size == 0)
                throw new InvalidOperationException("Queue empty.");
            T removed = Items[_head];
            Items[_head] = default!;
            MoveNext(ref _head);
            _size--;
            _version++;
            return removed;
        }

        /// <summary>Removes the item at the front, if there is one.</summary>
        public bool TryDequeue([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T result)
        {
            if (_size == 0)
            {
                result = default;
                return false;
            }
            result = Dequeue();
            return true;
        }

        /// <summary>The item at the front: InvalidOperationException if empty.</summary>
        public T Peek()
        {
            if (_size == 0)
                throw new InvalidOperationException("Queue empty.");
            return Items[_head];
        }

        /// <summary>The item at the front, if there is one.</summary>
        public bool TryPeek([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T result)
        {
            if (_size == 0)
            {
                result = default;
                return false;
            }
            result = Items[_head];
            return true;
        }

        /// <summary>Whether item is in the queue (EqualityComparer&lt;T&gt;.Default).</summary>
        public bool Contains(T item)
        {
            EqualityComparer<T> comparer = EqualityComparer<T>.Default;
            for (int i = 0, index = _head; i < _size; i++)
            {
                if (comparer.Equals(Items[index], item))
                    return true;
                MoveNext(ref index);
            }
            return false;
        }

        /// <summary>Removes every item (the array stays).</summary>
        public void Clear()
        {
            if (_size != 0)
            {
                if (_head < _tail)
                {
                    ArrayTypeCheck.Own(_array, _head, _size).Clear();
                }
                else
                {
                    ArrayTypeCheck.Own(_array, _head, Items.Length - _head).Clear();
                    ArrayTypeCheck.Own(_array, 0, _tail).Clear();
                }
                _size = 0;
            }
            _head = 0;
            _tail = 0;
            _version++;
        }

        /// <summary>The items in a new array, front first.</summary>
        public T[] ToArray()
        {
            var array = new T[_size];
            CopyItems(array!, 0);
            return array;
        }

        /// <summary>Copies the items into array from arrayIndex, front first.</summary>
        public void CopyTo(T[] array, int arrayIndex)
        {
            if (array == null)
                throw new ArgumentNullException("array");
            if (arrayIndex < 0 || arrayIndex > array.Length)
                throw new ArgumentOutOfRangeException("arrayIndex", "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            if (array.Length - arrayIndex < _size)
                throw new ArgumentException("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
            CopyItems(array, arrayIndex);
        }

        private void CopyItems(T[] array, int arrayIndex)
        {
            if (_size == 0)
                return;
            int first = Math.Min(Items.Length - _head, _size);
            ArrayTypeCheck.CopyInto(new ReadOnlySpan<T>(_array, _head, first), array, arrayIndex);
            if (first < _size)
                ArrayTypeCheck.CopyInto(new ReadOnlySpan<T>(_array, 0, _size - first), array, arrayIndex + first);
        }

        /// <summary>Makes room for at least capacity items: the capacity.</summary>
        public int EnsureCapacity(int capacity)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(capacity);
            if (Capacity < capacity)
                Grow(capacity);
            return Capacity;
        }

        /// <summary>Shrinks the array to the items, if they use less than 90% of it.</summary>
        public void TrimExcess()
        {
            int threshold = (int)(Capacity * 0.9);
            if (_size < threshold)
                SetCapacity(_size);
        }

        /// <summary>Shrinks the array to capacity items.</summary>
        public void TrimExcess(int capacity)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(capacity);
            ArgumentOutOfRangeException.ThrowIfLessThan(capacity, _size);
            if (capacity == Capacity)
                return;
            SetCapacity(capacity);
        }

        private void Grow(int capacity)
        {
            int length = Capacity;
            int newCapacity = 2 * length;
            if ((uint)newCapacity > MaxLength)
                newCapacity = MaxLength;
            newCapacity = Math.Max(newCapacity, length + 4);
            if (newCapacity < capacity)
                newCapacity = capacity;
            SetCapacity(newCapacity);
        }

        private void SetCapacity(int capacity)
        {
            T[]? old = _array;
            T[]? array = capacity > 0 ? CollectionMemory.NewArray<T>(capacity, _home) : null;
            if (_size > 0)
                CopyItems(array!, 0);
            _array = array;
            _head = 0;
            _tail = _size == capacity ? 0 : _size;
            _version++;
            CollectionMemory.Free(old, _home);
        }

        private void MoveNext(ref int index)
        {
            int next = index + 1;
            if (next == Items.Length)
                next = 0;
            index = next;
        }

        /// <summary>For foreach: the items front first. Changing the queue during the loop throws.</summary>
        public Enumerator GetEnumerator() => new Enumerator(this);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => Count == 0 ? EmptyEnumerator<T>.Instance : new Enumerator(this);

        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)this).GetEnumerator();

        /// <summary>The items of a Queue, front first; a struct, so foreach allocates nothing.</summary>
        public struct Enumerator : IEnumerator<T>
        {
            private readonly Queue<T> _queue;
            private readonly int _version;
            private int _index; // -1: not started; -2: ended or disposed
            private T _current;

            internal Enumerator(Queue<T> queue)
            {
                _queue = queue;
                _version = queue._version;
                _index = -1;
                _current = default!;
            }

            public void Dispose()
            {
                _index = -2;
                _current = default!;
            }

            public bool MoveNext()
            {
                if (_version != _queue._version)
                    throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                if (_index == -2)
                    return false;
                _index++;
                if (_index == _queue._size)
                {
                    _index = -2;
                    _current = default!;
                    return false;
                }
                int arrayIndex = _queue._head + _index;
                if (arrayIndex >= _queue.Items.Length)
                    arrayIndex -= _queue.Items.Length;
                _current = _queue.Items[arrayIndex];
                return true;
            }

            // As in .NET 11, no check: default before the first item and after the last.
            public T Current => _current;

            object? IEnumerator.Current => _current;

            void IEnumerator.Reset()
            {
                if (_version != _queue._version)
                    throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                _index = -1;
                _current = default!;
            }
        }
    }

    /// <summary>A last-in, first-out stack, in an array that grows as needed.</summary>
    public class Stack<T> : IEnumerable<T>, IReadOnlyCollection<T>, IHasCollectionHome
    {
        private const int DefaultCapacity = 4;
        private const int MaxLength = 0x7FFFFFC7;

        private CollectionHome _home = CollectionHome.Here(); // where its arrays come from

        void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
        private T[]? _array; // null until the first item, or capacity 0
        // A valid index or a successful grow guarantees storage.
        private T[] Items => _array!;
        private int _size;
        private int _version;

        /// <summary>An empty stack, with no array yet.</summary>
        public Stack() { }

        /// <summary>An empty stack with room for capacity items.</summary>
        public Stack(int capacity)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(capacity);
            if (capacity > 0)
                _array = CollectionMemory.NewArray<T>(capacity, _home);
        }

        /// <summary>A stack of collection's items, pushed in order: the last on top.</summary>
        public Stack(IEnumerable<T> collection)
        {
            if (collection == null)
                throw new ArgumentNullException("collection");
            if (collection is ICollection<T> c)
            {
                int count = c.Count;
                if (count > 0)
                {
                    _array = CollectionMemory.NewArray<T>(count, _home);
                    c.CopyTo(_array, 0);
                    _size = count;
                }
            }
            else
            {
                foreach (T item in collection)
                {
                    if (_size == Capacity)
                        SetCapacity(_size == 0 ? 4 : _size * 2);
                    Items[_size++] = item;
                }
            }
        }

        /// <summary>How many items there are.</summary>
        public int Count => _size;

        /// <summary>How many items fit before the stack must grow.</summary>
        public int Capacity => _array == null ? 0 : _array.Length;

        /// <summary>Puts item on top.</summary>
        public void Push(T item)
        {
            if (_size == Capacity)
                Grow(_size + 1);
            Items[_size] = item;
            _version++;
            _size++;
        }

        /// <summary>Removes and returns the top item: InvalidOperationException if empty.</summary>
        public T Pop()
        {
            if (_size == 0)
                throw new InvalidOperationException("Stack empty.");
            _version++;
            _size--;
            T item = Items[_size];
            Items[_size] = default!;
            return item;
        }

        /// <summary>Removes the top item, if there is one.</summary>
        public bool TryPop([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T result)
        {
            if (_size == 0)
            {
                result = default;
                return false;
            }
            result = Pop();
            return true;
        }

        /// <summary>The top item: InvalidOperationException if empty.</summary>
        public T Peek()
        {
            if (_size == 0)
                throw new InvalidOperationException("Stack empty.");
            return Items[_size - 1];
        }

        /// <summary>The top item, if there is one.</summary>
        public bool TryPeek([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T result)
        {
            if (_size == 0)
            {
                result = default;
                return false;
            }
            result = Items[_size - 1];
            return true;
        }

        /// <summary>Whether item is on the stack (EqualityComparer&lt;T&gt;.Default).</summary>
        public bool Contains(T item)
        {
            EqualityComparer<T> comparer = EqualityComparer<T>.Default;
            for (int i = _size - 1; i >= 0; i--)
                if (comparer.Equals(Items[i], item))
                    return true;
            return false;
        }

        /// <summary>Removes every item (the array stays).</summary>
        public void Clear()
        {
            if (_size > 0)
                ArrayTypeCheck.Own(_array, 0, _size).Clear();
            _size = 0;
            _version++;
        }

        /// <summary>The items in a new array, top first.</summary>
        public T[] ToArray()
        {
            var array = new T[_size];
            for (int i = 0; i < _size; i++)
                array[i] = Items[_size - i - 1];
            return array;
        }

        /// <summary>Copies the items into array from arrayIndex, top first.</summary>
        public void CopyTo(T[] array, int arrayIndex)
        {
            if (array == null)
                throw new ArgumentNullException("array");
            if (arrayIndex < 0 || arrayIndex > array.Length)
                throw new ArgumentOutOfRangeException("arrayIndex", arrayIndex, "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            if (array.Length - arrayIndex < _size)
                throw new ArgumentException("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");
            for (int i = 0; i < _size; i++)
                array[arrayIndex + i] = Items[_size - i - 1];
        }

        /// <summary>Makes room for at least capacity items: the capacity.</summary>
        public int EnsureCapacity(int capacity)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(capacity);
            if (Capacity < capacity)
                Grow(capacity);
            return Capacity;
        }

        /// <summary>Shrinks the array to the items, if they use less than 90% of it.</summary>
        public void TrimExcess()
        {
            int threshold = (int)(Capacity * 0.9);
            if (_size < threshold)
                SetCapacity(_size);
        }

        /// <summary>Shrinks the array to capacity items.</summary>
        public void TrimExcess(int capacity)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(capacity);
            ArgumentOutOfRangeException.ThrowIfLessThan(capacity, _size);
            if (capacity == Capacity)
                return;
            SetCapacity(capacity);
        }

        private void Grow(int capacity)
        {
            int length = Capacity;
            int newCapacity = length == 0 ? DefaultCapacity : 2 * length;
            if ((uint)newCapacity > MaxLength)
                newCapacity = MaxLength;
            if (newCapacity < capacity)
                newCapacity = capacity;
            SetCapacity(newCapacity);
        }

        private void SetCapacity(int capacity)
        {
            T[]? old = _array;
            T[]? array = capacity > 0 ? CollectionMemory.NewArray<T>(capacity, _home) : null;
            if (_size > 0)
                new ReadOnlySpan<T>(old, 0, _size).CopyTo(array);
            _array = array;
            CollectionMemory.Free(old, _home);
        }

        /// <summary>For foreach: the items top first. Changing the stack during the loop throws.</summary>
        public Enumerator GetEnumerator() => new Enumerator(this);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => Count == 0 ? EmptyEnumerator<T>.Instance : new Enumerator(this);

        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)this).GetEnumerator();

        /// <summary>The items of a Stack, top first; a struct, so foreach allocates nothing.</summary>
        public struct Enumerator : IEnumerator<T>
        {
            private readonly Stack<T> _stack;
            private readonly int _version;
            private int _index; // the item last given; Count before the first, -1 at the end
            private T _current;

            internal Enumerator(Stack<T> stack)
            {
                _stack = stack;
                _version = stack._version;
                _index = stack._size;
                _current = default!;
            }

            public void Dispose() => _index = -1;

            public bool MoveNext()
            {
                if (_version != _stack._version)
                    throw new InvalidOperationException("Collection was modified after the enumerator was instantiated.");
                int index = _index - 1;
                if ((uint)index < (uint)_stack.Capacity)
                {
                    _current = _stack.Items[index];
                    _index = index;
                    return true;
                }
                _current = default!;
                _index = -1;
                return false;
            }

            // As in .NET, no check: default before the first item and after the last.
            public T Current => _current;

            object? IEnumerator.Current => _current;

            void IEnumerator.Reset()
            {
                if (_version != _stack._version)
                    throw new InvalidOperationException("Collection was modified after the enumerator was instantiated.");
                _index = _stack._size;
                _current = default!;
            }
        }
    }
}
