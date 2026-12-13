using System.Buffers;
using System.Collections.Generic;

namespace System.IO.Pipelines;

// Readers traverse the borrowed sequence without the gate. The writer
// can append to its last block, but must leave that segment's Memory
// unchanged until AdvanceTo. Written tracks the actual end under the gate.
internal sealed class PipeBuffer(int minimum, MemoryPool<byte> pool) : IHasCollectionHome
{
    sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        internal Memory<byte> Bytes;
        internal int Written;
        internal IMemoryOwner<byte> Owner;
        internal Segment Following => (Segment)Next;
        internal void Link(Segment next) => Next = next;
        internal void Start(long index)
        {
            RunningIndex = index;
            Written = 0;
            Next = null;
            Memory = default;
        }
        internal void SyncLength() => Memory = Bytes.Slice(0, Written);
    }

    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
    Segment _head, _tail, _free;
    int _start;
    int _owners;
    SequencePosition _publishedEnd;
    ReadOnlySequence<byte> _borrowed;
    long _examined;

    internal bool Reading => (_owners & PipeBounds.Reader) != 0;
    internal long Unflushed { get; private set; }
    internal long Unexamined => Length - _examined;
    internal long Length { get; private set; }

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
        _publishedEnd = default;
        _borrowed = default;
        Length = _examined = Unflushed = 0;
        while (_head != null) Recycle();
        _tail = null;
    }

    internal Memory<byte> Reserve(int hint)
    {
        if (hint < 0) throw new ArgumentOutOfRangeException(nameof(hint));
        int size = Math.Max(1, hint);
        if (_tail == null || _tail.Bytes.Length - _tail.Written < size)
        {
            var block = Rent(size);
            block.Start(_tail == null ? 0 : checked(_tail.RunningIndex + _tail.Written));
            if (_tail == null) _head = block;
            else _tail.Link(block);
            _tail = block;
        }
        _owners = PipeBounds.Lease(_owners, PipeBounds.Writer, true);
        return _tail.Bytes.Slice(_tail.Written);
    }

    internal void Advance(int count)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if ((_owners & PipeBounds.Writer) == 0) throw new InvalidOperationException("No write buffer.");
        int end = PipeBounds.WrittenEnd(_tail.Written, count, _tail.Bytes.Length);
        if (end < 0) throw new InvalidOperationException("Write past the buffer.");
        _tail.Written = end;
        if (_tail != _borrowed.End.GetObject()) _tail.SyncLength();
        Unflushed += count;
        _owners = PipeBounds.Lease(_owners, PipeBounds.Writer, false);
    }

    internal void Publish()
    {
        if (Unflushed == 0) return;
        Length = checked(Length + Unflushed);
        _publishedEnd = new SequencePosition(_tail, _tail.Written);
        Unflushed = 0;
    }

    internal ReadResult Borrow(bool canceled, bool completed)
    {
        if (Reading) throw new InvalidOperationException("Call AdvanceTo before reading again.");
        _owners = PipeBounds.Lease(_owners, PipeBounds.Reader, true);
        _borrowed = Length == 0 ? default : new ReadOnlySequence<byte>(_head, _start,
            (Segment)_publishedEnd.GetObject(), _publishedEnd.GetInteger());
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
        if (_borrowed.End.GetObject() is Segment last && last.Written != last.Memory.Length)
            last.SyncLength();
        _borrowed = default;
        Length -= take;
        if (Length == 0) _publishedEnd = default;
        // A reservation stays valid while the other end advances.
        while (_head != null && PipeBounds.CanRecycle(_owners, _head == _tail,
            _start, _head.Written, take))
        {
            take -= _head.Written - _start;
            Recycle();
        }
        if (_head == null) _tail = null;
        _start += (int)take;
    }
}
