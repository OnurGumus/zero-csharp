using System.Buffers;
using System.Collections.Generic;

namespace System.IO.Pipelines;

// Only the writer changes the tail. The published and borrowed sequences
// each have their own end, even when the writer appends to the same block.
internal sealed class PipeBuffer(int minimum, MemoryPool<byte> pool) : IHasCollectionHome
{
    sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        internal Memory<byte> Bytes;
        internal IMemoryOwner<byte> Owner;
        internal Segment Following => (Segment)Next;
        internal void Link(Segment next) => Next = next;
        internal void Start(long index)
        {
            RunningIndex = index;
            Next = null;
            Memory = default;
        }
        internal void SetLength(int end) => Memory = Bytes.Slice(0, end);
    }

    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
    Segment _head, _tail, _free;
    int _start;
    int _owners;
    ReadOnlySequence<byte> _published, _borrowed;
    long _examined;

    internal bool Reading => (_owners & PipeBounds.Reader) != 0;
    internal long Unflushed { get; private set; }
    internal long Unexamined => _published.Length - _examined;
    internal long Length => _published.Length;

    Segment Rent(int size)
    {
        Segment previous = null;
        for (var item = _free; item != null; item = item.Following)
        {
            if (item.Bytes.IsEmpty || item.Bytes.Length >= size)
            {
                if (previous == null) _free = item.Following;
                else previous.Link(item.Following);
                return Allocate(item, size);
            }
            previous = item;
        }
        using var scope = _home.Enter();
        return Allocate(new Segment(), size);
    }

    Segment Allocate(Segment block, int size)
    {
        if (!block.Bytes.IsEmpty) return block;
        using var scope = _home.Enter();
        int want = Math.Max(size, minimum);
        if (pool == MemoryPool<byte>.Shared || size > pool.MaxBufferSize)
            block.Bytes = new byte[want];
        else
        {
            block.Owner = pool.Rent(Math.Min(want, pool.MaxBufferSize));
            block.Bytes = block.Owner.Memory;
            if (block.Bytes.Length < size) throw new InvalidOperationException("Pool returned too little memory.");
        }
        return block;
    }

    void Recycle()
    {
        var old = _head;
        _head = old.Following;
        if (old.Owner != null)
        {
            old.Start(0);
            old.Bytes = default;
            old.Owner.Dispose();
            old.Owner = null;
        }
        old.Link(_free);
        _free = old;
        _start = 0;
    }

    internal void Clear()
    {
        _owners = 0;
        _published = _borrowed = default;
        _examined = Unflushed = 0;
        while (_head != null) Recycle();
        _tail = null;
    }

    internal Memory<byte> Reserve(int hint)
    {
        if (hint < 0) throw new ArgumentOutOfRangeException(nameof(hint));
        int size = Math.Max(1, hint);
        if (_tail == null || _tail.Bytes.Length - _tail.Memory.Length < size)
        {
            var block = Rent(size);
            block.Start(_tail == null ? 0 : checked(_tail.RunningIndex + _tail.Memory.Length));
            if (_tail == null) _head = block;
            else _tail.Link(block);
            _tail = block;
        }
        _owners = PipeBounds.Lease(_owners, PipeBounds.Writer, true);
        return _tail.Bytes.Slice(_tail.Memory.Length);
    }

    internal void Advance(int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if ((_owners & PipeBounds.Writer) == 0) throw new InvalidOperationException("No write buffer.");
        int end = PipeBounds.WrittenEnd(_tail.Memory.Length, count, _tail.Bytes.Length);
        if (end < 0) throw new InvalidOperationException("Write past the buffer.");
        _tail.SetLength(end);
        Unflushed += count;
        _owners = PipeBounds.Lease(_owners, PipeBounds.Writer, false);
    }

    internal void Publish()
    {
        if (Unflushed == 0) return;
        _published = new ReadOnlySequence<byte>(_head, _start, _tail, _tail.Memory.Length);
        Unflushed = 0;
    }

    internal ReadResult Borrow(bool canceled, bool completed)
    {
        if (Reading) throw new InvalidOperationException("Call AdvanceTo before reading again.");
        _owners = PipeBounds.Lease(_owners, PipeBounds.Reader, true);
        _borrowed = _published;
        return new ReadResult(_borrowed, canceled, completed);
    }

    long Relative(SequencePosition position)
    {
        if (_borrowed.IsEmpty && position.Equals(_borrowed.Start)) return 0;
        for (var segment = _head; segment != null; segment = segment.Following)
        {
            if (segment == position.GetObject())
                return _borrowed.GetOffset(position) - _borrowed.GetOffset(_borrowed.Start);
            if (segment == _borrowed.End.GetObject()) break;
        }
        throw new InvalidOperationException("Position outside the read buffer.");
    }

    internal void Consume(SequencePosition consumed, SequencePosition examined)
    {
        if (!Reading) throw new InvalidOperationException("No outstanding read.");
        long take = Relative(consumed), seen = Relative(examined);
        if (!PipeBounds.ValidAdvance(take, seen, _examined, _borrowed.Length))
            throw new InvalidOperationException("Invalid consumed or examined position.");
        _examined = seen - take;
        _owners = PipeBounds.Lease(_owners, PipeBounds.Reader, false);
        _borrowed = default;
        _published = take == _published.Length ? default : _published.Slice(take);
        // A reservation stays valid while the other end advances.
        while (_head != null && PipeBounds.CanRecycle(_owners, _head == _tail,
            _start, _head.Memory.Length, take))
        {
            take -= _head.Memory.Length - _start;
            Recycle();
        }
        if (_head == null) _tail = null;
        _start += (int)take;
    }
}
