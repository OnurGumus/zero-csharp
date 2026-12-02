// IBufferWriter<T> and ArrayBufferWriter<T>, with .NET's names: somewhere to
// write that hands out space, then is told how much of it was used. A
// Utf8JsonWriter writes into one (lib/Json.cs).
//
//   var output = new ArrayBufferWriter<byte>();
//   Span<byte> space = output.GetSpan(5);
//   "hello"u8.CopyTo(space);
//   output.Advance(5);
//   // output.WrittenSpan is "hello"
//
// ArrayBufferWriter's array comes from where objects come from: the heap, or
// the arena of an AllocateObjectsHere scope. When it grows, the old array is
// left where it was, as with any array that's replaced.

namespace System.Buffers
{
    /// <summary>Somewhere to write values of <typeparamref name="T"/>: GetSpan or GetMemory gives space, Advance says how much was written.</summary>
    public interface IBufferWriter<T>
    {
        /// <summary>Says that <paramref name="count"/> items were written to the space last given.</summary>
        void Advance(int count);

        /// <summary>Space to write at least <paramref name="sizeHint"/> items (at least one when 0).</summary>
        Memory<T> GetMemory(int sizeHint = 0);

        /// <summary>Space to write at least <paramref name="sizeHint"/> items (at least one when 0).</summary>
        Span<T> GetSpan(int sizeHint = 0);
    }

    /// <summary>An IBufferWriter that writes into an array, which grows as needed.</summary>
    public sealed class ArrayBufferWriter<T> : IBufferWriter<T>
    {
        private const int DefaultInitialBufferSize = 256;

        private T[] _buffer;
        private int _index;

        /// <summary>A writer whose array is made at the first write.</summary>
        public ArrayBufferWriter()
        {
            _buffer = new T[0];
            _index = 0;
        }

        /// <summary>A writer with room for <paramref name="initialCapacity"/> items.</summary>
        public ArrayBufferWriter(int initialCapacity)
        {
            if (initialCapacity <= 0)
                throw new ArgumentException(nameof(initialCapacity));
            _buffer = new T[initialCapacity];
            _index = 0;
        }

        /// <summary>What has been written.</summary>
        public ReadOnlySpan<T> WrittenSpan => new ReadOnlySpan<T>(_buffer, 0, _index);

        /// <summary>What has been written.</summary>
        public ReadOnlyMemory<T> WrittenMemory => new ReadOnlyMemory<T>(_buffer, 0, _index);

        /// <summary>How many items have been written.</summary>
        public int WrittenCount => _index;

        /// <summary>The size of the array.</summary>
        public int Capacity => _buffer.Length;

        /// <summary>How many more items fit before the array must grow.</summary>
        public int FreeCapacity => _buffer.Length - _index;

        /// <summary>Forgets what was written and clears it.</summary>
        public void Clear()
        {
            new Span<T>(_buffer, 0, _index).Clear();
            _index = 0;
        }

        /// <summary>Forgets what was written, without clearing it.</summary>
        public void ResetWrittenCount() => _index = 0;

        public void Advance(int count)
        {
            if (count < 0)
                throw new ArgumentException("Value must be non-negative.");
            if (_index > _buffer.Length - count)
                throw new InvalidOperationException("Cannot advance past the end of the buffer, which has a size of " + _buffer.Length.ToString() + ".");
            _index += count;
        }

        public Memory<T> GetMemory(int sizeHint = 0)
        {
            CheckAndResizeBuffer(sizeHint);
            return new Memory<T>(_buffer, _index, _buffer.Length - _index);
        }

        public Span<T> GetSpan(int sizeHint = 0)
        {
            CheckAndResizeBuffer(sizeHint);
            return new Span<T>(_buffer, _index, _buffer.Length - _index);
        }

        private void CheckAndResizeBuffer(int sizeHint)
        {
            if (sizeHint < 0)
                throw new ArgumentException(nameof(sizeHint));
            if (sizeHint == 0)
                sizeHint = 1;
            if (sizeHint <= _buffer.Length - _index)
                return;

            int currentLength = _buffer.Length;
            int growBy = currentLength > sizeHint ? currentLength : sizeHint;
            if (currentLength == 0)
                growBy = growBy > DefaultInitialBufferSize ? growBy : DefaultInitialBufferSize;
            long newSize = (long)currentLength + growBy;
            if (newSize > 0x7FFFFFC7)
            {
                // As .NET: what the written items and the hint need, or the
                // largest array there can be.
                long needed = (long)_index + sizeHint;
                if (needed > 0x7FFFFFC7)
                    throw new OutOfMemoryException("Cannot allocate a buffer of size " + needed + ".");
                newSize = 0x7FFFFFC7;
            }

            T[] grown = new T[(int)newSize];
            new ReadOnlySpan<T>(_buffer, 0, _index).CopyTo(grown);
            _buffer = grown;
        }
    }
}
