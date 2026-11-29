// List<T>: .NET's growable list, for items of any type: numbers, structs,
// strings, objects.
//
//   var names = new List<string> { "Ada", "Grace" };
//   names.Add("Barbara");
//   names.Sort();
//   foreach (string name in names) Console.WriteLine(name);
//
// The members, their results, the growth (4 items, then doubling), the order
// Sort leaves equal items in, and the exceptions and their messages are
// .NET's; scripts/collections-check compares them with .NET's over random
// operations.
//
// Memory: the items are in one array, from where the list itself came from
// (the heap, or an arena if it was made inside Arena.AllocateObjectsHere),
// whatever scope is open when it grows later (CollectionMemory.cs). A list
// on the heap gives back each array it outgrows, so one that only grows uses
// at most twice what its items need. Removing items doesn't give memory back;
// TrimExcess does. The list object itself stays allocated, as every heap
// object does, unless it was made in an arena. The items are what they are:
// a string in the list must outlive the list's use of it.

namespace System.Collections.Generic
{
    /// <summary>A list of items of any type, in one array that grows as needed.</summary>
    public class List<T> : IList<T>, IReadOnlyList<T>
    {
        private const int DefaultCapacity = 4;
        private const int MaxLength = 0x7FFFFFC7;

        internal T[] _items;     // null until the first item, or capacity 0
        private readonly CollectionHome _home = CollectionHome.Here(); // where its arrays come from
        internal int _size;
        internal int _version;

        /// <summary>An empty list, with no array yet.</summary>
        public List() { }

        /// <summary>An empty list with room for capacity items.</summary>
        public List(int capacity)
        {
            if (capacity < 0)
                throw new ArgumentOutOfRangeException("capacity", "Non-negative number required.");
            if (capacity > 0)
                _items = CollectionMemory.NewArray<T>(capacity, _home);
        }

        /// <summary>A list of collection's items, in order.</summary>
        public List(IEnumerable<T> collection)
        {
            if (collection == null)
                throw new ArgumentNullException("collection");
            if (collection is ICollection<T> c)
            {
                int count = c.Count;
                if (count > 0)
                {
                    _items = CollectionMemory.NewArray<T>(count, _home);
                    c.CopyTo(_items, 0);
                    _size = count;
                }
            }
            else
            {
                foreach (T item in collection)
                    Add(item);
            }
        }

        /// <summary>How many items the array holds before the list must grow.</summary>
        public int Capacity
        {
            get => _items == null ? 0 : _items.Length;
            set
            {
                if (value < _size)
                    throw new ArgumentOutOfRangeException("value", "capacity was less than the current size.");
                if (value == Capacity)
                    return;
                T[] old = _items;
                if (value > 0)
                {
                    T[] items = CollectionMemory.NewArray<T>(value, _home);
                    if (_size > 0)
                        new ReadOnlySpan<T>(old, 0, _size).CopyTo(items);
                    _items = items;
                }
                else
                {
                    _items = null;
                }
                CollectionMemory.Free(old, _home);
            }
        }

        /// <summary>How many items there are.</summary>
        public int Count => _size;

        bool ICollection<T>.IsReadOnly => false;

        /// <summary>The item at index.</summary>
        public T this[int index]
        {
            get
            {
                if ((uint)index >= (uint)_size)
                    ThrowIndex();
                return _items[index];
            }
            set
            {
                if ((uint)index >= (uint)_size)
                    ThrowIndex();
                _items[index] = value;
                _version++;
            }
        }

        private static void ThrowIndex() =>
            throw new ArgumentOutOfRangeException("index", "Index was out of range. Must be non-negative and less than the size of the collection.");

        private static void ThrowOffsetLength() =>
            throw new ArgumentException("Offset and length were out of bounds for the array or count is greater than the number of elements from index to the end of the source collection.");

        // index and count, checked as .NET checks them.
        private void CheckRange(int index, int count)
        {
            if (index < 0)
                throw new ArgumentOutOfRangeException("index", "Non-negative number required.");
            if (count < 0)
                throw new ArgumentOutOfRangeException("count", "Non-negative number required.");
            if (_size - index < count)
                ThrowOffsetLength();
        }

        /// <summary>Adds item at the end.</summary>
        public void Add(T item)
        {
            _version++;
            if (_items == null || _size == _items.Length)
                Grow(_size + 1);
            _items[_size++] = item;
        }

        /// <summary>Adds collection's items at the end, in order.</summary>
        public void AddRange(IEnumerable<T> collection)
        {
            if (collection == null)
                throw new ArgumentNullException("collection");
            if (collection is ICollection<T> c)
            {
                int count = c.Count;
                if (count > 0)
                {
                    if (Capacity - _size < count)
                        Grow(checked(_size + count));
                    c.CopyTo(_items, _size);
                    _size += count;
                    _version++;
                }
            }
            else
            {
                foreach (T item in collection)
                    Add(item);
            }
        }

        // Room for at least capacity items: twice the array, or 4, or capacity.
        private void Grow(int capacity)
        {
            int length = Capacity;
            int newCapacity = length == 0 ? DefaultCapacity : 2 * length;
            if ((uint)newCapacity > MaxLength)
                newCapacity = MaxLength;
            if (newCapacity < capacity)
                newCapacity = capacity;
            Capacity = newCapacity;
        }

        /// <summary>Makes room for at least capacity items: the capacity.</summary>
        public int EnsureCapacity(int capacity)
        {
            if (capacity < 0)
                throw new ArgumentOutOfRangeException("capacity", "Non-negative number required.");
            if (Capacity < capacity)
                Grow(capacity);
            return Capacity;
        }

        /// <summary>Shrinks the array to the items, if they use less than 90% of it.</summary>
        public void TrimExcess()
        {
            int threshold = (int)(Capacity * 0.9);
            if (_size < threshold)
                Capacity = _size;
        }

        /// <summary>Removes every item (the array stays).</summary>
        public void Clear()
        {
            _version++;
            if (_size > 0)
            {
                new Span<T>(_items, 0, _size).Clear();
                _size = 0;
            }
        }

        /// <summary>Whether item is in the list (EqualityComparer&lt;T&gt;.Default).</summary>
        public bool Contains(T item) => _size != 0 && IndexOf(item) >= 0;

        /// <summary>Where item first is, or -1.</summary>
        public int IndexOf(T item) => IndexOf(item, 0, _size);

        /// <summary>Where item first is from index on, or -1.</summary>
        public int IndexOf(T item, int index)
        {
            if (index > _size)
                throw new ArgumentOutOfRangeException("index", "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            return SearchArray(item, index, _size - index);
        }

        /// <summary>Where item first is in the count items from index, or -1.</summary>
        public int IndexOf(T item, int index, int count)
        {
            if (index > _size)
                throw new ArgumentOutOfRangeException("index", "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            if (count < 0 || index > _size - count)
                throw new ArgumentOutOfRangeException("count", "Count must be positive and count must refer to a location within the string/array/collection.");
            return SearchArray(item, index, count);
        }

        // As .NET's Array.IndexOf over the whole array (capacity, not Count),
        // with its checks and messages.
        private int SearchArray(T item, int startIndex, int count)
        {
            int length = Capacity;
            if ((uint)startIndex > (uint)length)
                throw new ArgumentOutOfRangeException("startIndex", "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            if ((uint)count > (uint)(length - startIndex))
                throw new ArgumentOutOfRangeException("count", "Count must be positive and count must refer to a location within the string/array/collection.");
            EqualityComparer<T> comparer = EqualityComparer<T>.Default;
            for (int i = startIndex; i < startIndex + count; i++)
                if (comparer.Equals(_items[i], item))
                    return i;
            return -1;
        }

        /// <summary>Where item last is, or -1.</summary>
        public int LastIndexOf(T item) => _size == 0 ? -1 : LastIndexOf(item, _size - 1, _size);

        /// <summary>Where item last is at or before index, or -1.</summary>
        public int LastIndexOf(T item, int index)
        {
            if (index >= _size)
                throw new ArgumentOutOfRangeException("index", "Index was out of range. Must be non-negative and less than the size of the collection.");
            return LastIndexOf(item, index, index + 1);
        }

        /// <summary>Where item last is in the count items that end at index, or -1.</summary>
        public int LastIndexOf(T item, int index, int count)
        {
            if (_size != 0 && index < 0)
                throw new ArgumentOutOfRangeException("index", "Non-negative number required.");
            if (_size != 0 && count < 0)
                throw new ArgumentOutOfRangeException("count", "Non-negative number required.");
            if (_size == 0)
                return -1;
            if (index >= _size)
                throw new ArgumentOutOfRangeException("index", "Larger than collection size.");
            if (count > index + 1)
                throw new ArgumentOutOfRangeException("count", "Larger than collection size.");
            EqualityComparer<T> comparer = EqualityComparer<T>.Default;
            for (int i = index; i > index - count; i--)
                if (comparer.Equals(_items[i], item))
                    return i;
            return -1;
        }

        /// <summary>Puts item at index, moving the ones from there on up.</summary>
        public void Insert(int index, T item)
        {
            if ((uint)index > (uint)_size)
                throw new ArgumentOutOfRangeException("index", "Index must be within the bounds of the List.");
            if (_items == null || _size == _items.Length)
                Grow(_size + 1);
            if (index < _size)
                new ReadOnlySpan<T>(_items, index, _size - index).CopyTo(new Span<T>(_items, index + 1, _size - index));
            _items[index] = item;
            _size++;
            _version++;
        }

        /// <summary>Puts collection's items at index, in order.</summary>
        public void InsertRange(int index, IEnumerable<T> collection)
        {
            if (collection == null)
                throw new ArgumentNullException("collection");
            if ((uint)index > (uint)_size)
                throw new ArgumentOutOfRangeException("index", "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            if (collection is ICollection<T> c)
            {
                int count = c.Count;
                if (count > 0)
                {
                    if (Capacity - _size < count)
                        Grow(checked(_size + count));
                    if (index < _size)
                        new ReadOnlySpan<T>(_items, index, _size - index).CopyTo(new Span<T>(_items, index + count, _size - index));
                    if (ReferenceEquals(this, c))
                    {
                        // Inserting the list into itself: its items before and after index.
                        new ReadOnlySpan<T>(_items, 0, index).CopyTo(new Span<T>(_items, index, index));
                        new ReadOnlySpan<T>(_items, index + count, _size - index).CopyTo(new Span<T>(_items, index * 2, _size - index));
                    }
                    else
                    {
                        c.CopyTo(_items, index);
                    }
                    _size += count;
                    _version++;
                }
            }
            else
            {
                foreach (T item in collection)
                    Insert(index++, item);
            }
        }

        /// <summary>Removes the first item equal to item: whether there was one.</summary>
        public bool Remove(T item)
        {
            int index = IndexOf(item);
            if (index < 0)
                return false;
            RemoveAt(index);
            return true;
        }

        /// <summary>Removes the item at index.</summary>
        public void RemoveAt(int index)
        {
            if ((uint)index >= (uint)_size)
                ThrowIndex();
            _size--;
            if (index < _size)
                new ReadOnlySpan<T>(_items, index + 1, _size - index).CopyTo(new Span<T>(_items, index, _size - index));
            _items[_size] = default;
            _version++;
        }

        /// <summary>Removes count items from index.</summary>
        public void RemoveRange(int index, int count)
        {
            CheckRange(index, count);
            if (count > 0)
            {
                _size -= count;
                if (index < _size)
                    new ReadOnlySpan<T>(_items, index + count, _size - index).CopyTo(new Span<T>(_items, index, _size - index));
                _version++;
                new Span<T>(_items, _size, count).Clear();
            }
        }

        /// <summary>Removes every item match is true for: how many.</summary>
        public int RemoveAll(Predicate<T> match)
        {
            if (match == null)
                throw new ArgumentNullException("match");
            int free = 0;
            while (free < _size && !match(_items[free]))
                free++;
            if (free >= _size)
                return 0;
            int current = free + 1;
            while (current < _size)
            {
                while (current < _size && match(_items[current]))
                    current++;
                if (current < _size)
                    _items[free++] = _items[current++];
            }
            new Span<T>(_items, free, _size - free).Clear();
            int removed = _size - free;
            _size = free;
            _version++;
            return removed;
        }

        /// <summary>The count items from index, as a new list.</summary>
        public List<T> GetRange(int index, int count)
        {
            CheckRange(index, count);
            var list = new List<T>(count);
            new ReadOnlySpan<T>(_items, index, count).CopyTo(new Span<T>(list._items, 0, count));
            list._size = count;
            return list;
        }

        /// <summary>The same as GetRange.</summary>
        public List<T> Slice(int start, int length) => GetRange(start, length);

        /// <summary>The items in a new array.</summary>
        public T[] ToArray()
        {
            var array = new T[_size];
            if (_size > 0)
                new ReadOnlySpan<T>(_items, 0, _size).CopyTo(array);
            return array;
        }

        /// <summary>Copies the items into array.</summary>
        public void CopyTo(T[] array) => CopyTo(array, 0);

        /// <summary>Copies the items into array from arrayIndex.</summary>
        public void CopyTo(T[] array, int arrayIndex) => CopyTo(0, array, arrayIndex, _size);

        /// <summary>Copies count items from index into array from arrayIndex.</summary>
        public void CopyTo(int index, T[] array, int arrayIndex, int count)
        {
            if (_size - index < count)
                ThrowOffsetLength();
            // Then .NET's Array.Copy checks, in its order.
            if (array == null)
                throw new ArgumentNullException("destinationArray");
            ArgumentOutOfRangeException.ThrowIfNegative(count, "length");
            ArgumentOutOfRangeException.ThrowIfLessThan(index, 0, "sourceIndex");
            ArgumentOutOfRangeException.ThrowIfLessThan(arrayIndex, 0, "destinationIndex");
            if ((uint)(index + count) > (uint)Capacity)
                throw new ArgumentException("Source array was not long enough. Check the source index, length, and the array's lower bounds.", "sourceArray");
            if ((uint)(arrayIndex + count) > (uint)array.Length)
                throw new ArgumentException("Destination array was not long enough. Check the destination index, length, and the array's lower bounds.", "destinationArray");
            if (count > 0)
                new ReadOnlySpan<T>(_items, index, count).CopyTo(new Span<T>(array, arrayIndex, count));
        }

        /// <summary>Whether match is true for some item.</summary>
        public bool Exists(Predicate<T> match) => FindIndex(match) != -1;

        /// <summary>The first item match is true for, or default.</summary>
        public T Find(Predicate<T> match)
        {
            if (match == null)
                throw new ArgumentNullException("match");
            for (int i = 0; i < _size; i++)
                if (match(_items[i]))
                    return _items[i];
            return default;
        }

        /// <summary>Every item match is true for, as a new list.</summary>
        public List<T> FindAll(Predicate<T> match)
        {
            if (match == null)
                throw new ArgumentNullException("match");
            var list = new List<T>();
            for (int i = 0; i < _size; i++)
                if (match(_items[i]))
                    list.Add(_items[i]);
            return list;
        }

        /// <summary>Where the first item match is true for is, or -1.</summary>
        public int FindIndex(Predicate<T> match) => FindIndex(0, _size, match);

        /// <summary>Where the first item from startIndex on that match is true for is, or -1.</summary>
        public int FindIndex(int startIndex, Predicate<T> match) => FindIndex(startIndex, _size - startIndex, match);

        /// <summary>Where the first of count items from startIndex that match is true for is, or -1.</summary>
        public int FindIndex(int startIndex, int count, Predicate<T> match)
        {
            if ((uint)startIndex > (uint)_size)
                throw new ArgumentOutOfRangeException("startIndex", "Index was out of range. Must be non-negative and less than or equal to the size of the collection.");
            if (count < 0 || startIndex > _size - count)
                throw new ArgumentOutOfRangeException("count", "Count must be positive and count must refer to a location within the string/array/collection.");
            if (match == null)
                throw new ArgumentNullException("match");
            for (int i = startIndex; i < startIndex + count; i++)
                if (match(_items[i]))
                    return i;
            return -1;
        }

        /// <summary>The last item match is true for, or default.</summary>
        public T FindLast(Predicate<T> match)
        {
            if (match == null)
                throw new ArgumentNullException("match");
            for (int i = _size - 1; i >= 0; i--)
                if (match(_items[i]))
                    return _items[i];
            return default;
        }

        /// <summary>Where the last item match is true for is, or -1.</summary>
        public int FindLastIndex(Predicate<T> match) => FindLastIndex(_size - 1, _size, match);

        /// <summary>Where the last item at or before startIndex that match is true for is, or -1.</summary>
        public int FindLastIndex(int startIndex, Predicate<T> match) => FindLastIndex(startIndex, startIndex + 1, match);

        /// <summary>Where the last of count items that end at startIndex that match is true for is, or -1.</summary>
        public int FindLastIndex(int startIndex, int count, Predicate<T> match)
        {
            if (match == null)
                throw new ArgumentNullException("match");
            if (_size == 0)
            {
                if (startIndex != -1)
                    throw new ArgumentOutOfRangeException("startIndex", "Index was out of range. Must be non-negative and less than the size of the collection.");
            }
            else if ((uint)startIndex >= (uint)_size)
            {
                throw new ArgumentOutOfRangeException("startIndex", "Index was out of range. Must be non-negative and less than the size of the collection.");
            }
            if (count < 0 || startIndex - count + 1 < 0)
                throw new ArgumentOutOfRangeException("count", "Count must be positive and count must refer to a location within the string/array/collection.");
            for (int i = startIndex; i > startIndex - count; i--)
                if (match(_items[i]))
                    return i;
            return -1;
        }

        /// <summary>Whether match is true for every item.</summary>
        public bool TrueForAll(Predicate<T> match)
        {
            if (match == null)
                throw new ArgumentNullException("match");
            for (int i = 0; i < _size; i++)
                if (!match(_items[i]))
                    return false;
            return true;
        }

        /// <summary>Calls action on each item; the list must not change meanwhile.</summary>
        public void ForEach(Action<T> action)
        {
            if (action == null)
                throw new ArgumentNullException("action");
            int version = _version;
            for (int i = 0; i < _size; i++)
            {
                if (version != _version)
                    break;
                action(_items[i]);
            }
            if (version != _version)
                throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
        }

        /// <summary>Each item converted, as a new list.</summary>
        public List<TOutput> ConvertAll<TOutput>(Converter<T, TOutput> converter)
        {
            if (converter == null)
                throw new ArgumentNullException("converter");
            var list = new List<TOutput>(_size);
            for (int i = 0; i < _size; i++)
                list._items[i] = converter(_items[i]);
            list._size = _size;
            return list;
        }

        /// <summary>Reverses the items.</summary>
        public void Reverse() => Reverse(0, _size);

        /// <summary>Reverses count items from index.</summary>
        public void Reverse(int index, int count)
        {
            CheckRange(index, count);
            if (count > 1)
            {
                for (int i = index, j = index + count - 1; i < j; i++, j--)
                {
                    T t = _items[i];
                    _items[i] = _items[j];
                    _items[j] = t;
                }
            }
            _version++;
        }

        /// <summary>Sorts the items by Comparer&lt;T&gt;.Default, as .NET does (not stable).</summary>
        public void Sort() => Sort(0, _size, null);

        /// <summary>Sorts the items by comparer (null: Comparer&lt;T&gt;.Default).</summary>
        public void Sort(IComparer<T> comparer) => Sort(0, _size, comparer);

        /// <summary>Sorts count items from index by comparer (null: Comparer&lt;T&gt;.Default).</summary>
        public void Sort(int index, int count, IComparer<T> comparer)
        {
            CheckRange(index, count);
            if (count > 1)
                ArraySortHelper.Sort(new Span<T>(_items, index, count), comparer);
            _version++;
        }

        /// <summary>Sorts the items by comparison.</summary>
        public void Sort(Comparison<T> comparison)
        {
            if (comparison == null)
                throw new ArgumentNullException("comparison");
            if (_size > 1)
                ArraySortHelper.Sort(new Span<T>(_items, 0, _size), comparison);
            _version++;
        }

        /// <summary>Where item is in the sorted list, or the complement of where it would go.</summary>
        public int BinarySearch(T item) => BinarySearch(0, _size, item, null);

        /// <summary>Where item is in the list sorted by comparer, or the complement of where it would go.</summary>
        public int BinarySearch(T item, IComparer<T> comparer) => BinarySearch(0, _size, item, comparer);

        /// <summary>Where item is in count sorted items from index, or the complement of where it would go.</summary>
        public int BinarySearch(int index, int count, T item, IComparer<T> comparer)
        {
            CheckRange(index, count);
            comparer ??= Comparer<T>.Default;
            int lo = index, hi = index + count - 1;
            while (lo <= hi)
            {
                int i = lo + ((hi - lo) >> 1);
                int order = comparer.Compare(_items[i], item);
                if (order == 0)
                    return i;
                if (order < 0)
                    lo = i + 1;
                else
                    hi = i - 1;
            }
            return ~lo;
        }

        /// <summary>For foreach: the items in order. Changing the list during the loop throws.</summary>
        public Enumerator GetEnumerator() => new Enumerator(this);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => _size == 0 ? EmptyEnumerator<T>.Instance : new Enumerator(this);

        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)this).GetEnumerator();

        /// <summary>The items of a List, in order; a struct, so foreach allocates nothing.</summary>
        public struct Enumerator : IEnumerator<T>
        {
            private readonly List<T> _list;
            private readonly int _version;
            private int _index;
            private T _current;

            internal Enumerator(List<T> list)
            {
                _list = list;
                _version = list._version;
                _index = 0;
                _current = default;
            }

            public bool MoveNext()
            {
                List<T> list = _list;
                if (_version != list._version)
                    throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                if ((uint)_index < (uint)list._size)
                {
                    _current = list._items[_index];
                    _index++;
                    return true;
                }
                _current = default;
                _index = -1; // ended
                return false;
            }

            public T Current => _current;

            object IEnumerator.Current
            {
                get
                {
                    if (_index <= 0)
                        throw new InvalidOperationException("Enumeration has either not started or has already finished.");
                    return _current;
                }
            }

            void IEnumerator.Reset()
            {
                if (_version != _list._version)
                    throw new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
                _index = 0;
                _current = default;
            }

            public void Dispose() { }
        }
    }

    /// <summary>Members .NET has as extensions on the collections.</summary>
    public static class CollectionExtensions
    {
        /// <summary>Adds source's items at the end of list.</summary>
        public static void AddRange<T>(this List<T> list, ReadOnlySpan<T> source)
        {
            if (list == null)
                throw new ArgumentNullException("list");
            if (source.Length > 0)
            {
                if (list.Capacity - list._size < source.Length)
                    list.EnsureCapacity(checked(list._size + source.Length));
                source.CopyTo(new Span<T>(list._items, list._size, source.Length));
                list._size += source.Length;
                list._version++;
            }
        }

        /// <summary>Copies list's items into destination.</summary>
        public static void CopyTo<T>(this List<T> list, Span<T> destination)
        {
            if (list == null)
                throw new ArgumentNullException("list");
            new ReadOnlySpan<T>(list._items, 0, list._size).CopyTo(destination);
        }

        /// <summary>Puts source's items into list at index.</summary>
        public static void InsertRange<T>(this List<T> list, int index, ReadOnlySpan<T> source)
        {
            if (list == null)
                throw new ArgumentNullException("list");
            if ((uint)index > (uint)list._size)
                throw new ArgumentOutOfRangeException("index", "Index must be within the bounds of the List.");
            if (source.Length > 0)
            {
                if (list.Capacity - list._size < source.Length)
                    list.EnsureCapacity(checked(list._size + source.Length));
                if (index < list._size)
                    new ReadOnlySpan<T>(list._items, index, list._size - index).CopyTo(new Span<T>(list._items, index + source.Length, list._size - index));
                source.CopyTo(new Span<T>(list._items, index, source.Length));
                list._size += source.Length;
                list._version++;
            }
        }

        /// <summary>The value of key, or default if dictionary doesn't have it.</summary>
        public static TValue GetValueOrDefault<TKey, TValue>(this IReadOnlyDictionary<TKey, TValue> dictionary, TKey key) =>
            dictionary.GetValueOrDefault(key, default);

        /// <summary>The value of key, or defaultValue if dictionary doesn't have it.</summary>
        public static TValue GetValueOrDefault<TKey, TValue>(this IReadOnlyDictionary<TKey, TValue> dictionary, TKey key, TValue defaultValue)
        {
            if (dictionary == null)
                throw new ArgumentNullException("dictionary");
            return dictionary.TryGetValue(key, out TValue value) ? value : defaultValue;
        }

        /// <summary>Adds key and value if dictionary doesn't have key: whether it did so.</summary>
        public static bool TryAdd<TKey, TValue>(this IDictionary<TKey, TValue> dictionary, TKey key, TValue value)
        {
            if (dictionary == null)
                throw new ArgumentNullException("dictionary");
            if (dictionary.ContainsKey(key))
                return false;
            dictionary.Add(key, value);
            return true;
        }

        /// <summary>Removes key, giving its value: whether dictionary had it.</summary>
        public static bool Remove<TKey, TValue>(this IDictionary<TKey, TValue> dictionary, TKey key, out TValue value)
        {
            if (dictionary == null)
                throw new ArgumentNullException("dictionary");
            if (dictionary.TryGetValue(key, out value))
            {
                dictionary.Remove(key);
                return true;
            }
            value = default;
            return false;
        }
    }
}
