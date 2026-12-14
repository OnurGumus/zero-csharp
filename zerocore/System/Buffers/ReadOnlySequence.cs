#nullable enable annotations
namespace System
{
    public readonly struct SequencePosition(object? value, int integer) : IEquatable<SequencePosition>
    {
        public object? GetObject() => value;
        public int GetInteger() => integer;
        public bool Equals(SequencePosition other) =>
            value == other.GetObject() && integer == other.GetInteger();
        public override bool Equals(object? obj) => obj is SequencePosition p && Equals(p);
        public override int GetHashCode() => (value?.GetHashCode() ?? 0) ^ integer;
    }
}

namespace System.Buffers
{
    public abstract class ReadOnlySequenceSegment<T>
    {
        public ReadOnlyMemory<T> Memory { get; protected set; }
        public ReadOnlySequenceSegment<T>? Next { get; protected set; }
        public long RunningIndex { get; protected set; }
    }

    /// <summary>A view over a memory region or a chain of segments. Slices share storage.</summary>
    public readonly struct ReadOnlySequence<T>
    {
        readonly ReadOnlyMemory<T> _memory;
        public SequencePosition Start { get; }
        public SequencePosition End { get; }
        public static readonly ReadOnlySequence<T> Empty = new ReadOnlySequence<T>(Array.Empty<T>());

        public ReadOnlySequence(T[] array) : this(array, 0, array?.Length ?? 0) { }
        public ReadOnlySequence(T[] array, int start, int length)
            : this(new ReadOnlyMemory<T>(array ?? throw new ArgumentNullException(nameof(array)), start, length)) { }

        public ReadOnlySequence(ReadOnlyMemory<T> memory)
        {
            _memory = memory;
            object? owner = (object?)memory._array ?? memory._text;
            Start = new SequencePosition(owner, memory._index);
            End = new SequencePosition(owner, memory._index + memory.Length);
        }

        public ReadOnlySequence(ReadOnlySequenceSegment<T> startSegment, int startIndex,
            ReadOnlySequenceSegment<T> endSegment, int endIndex)
        {
            ArgumentNullException.ThrowIfNull(startSegment);
            ArgumentNullException.ThrowIfNull(endSegment);
            if ((uint)startIndex > (uint)startSegment.Memory.Length ||
                startSegment.RunningIndex > endSegment.RunningIndex ||
                (startSegment == endSegment && startIndex > endIndex))
                throw new ArgumentOutOfRangeException(nameof(startIndex));
            if ((uint)endIndex > (uint)endSegment.Memory.Length)
                throw new ArgumentOutOfRangeException(nameof(endIndex));
            Start = new SequencePosition(startSegment, startIndex);
            End = new SequencePosition(endSegment, endIndex);
        }

        static long Offset(SequencePosition p) =>
            ((p.GetObject() as ReadOnlySequenceSegment<T>)?.RunningIndex ?? 0) + p.GetInteger();

        public bool IsSingleSegment => Start.GetObject() == End.GetObject();
        public long Length => Offset(End) - Offset(Start);
        public bool IsEmpty => Length == 0;
        public ReadOnlyMemory<T> First
        {
            get { var p = Start; TryGet(ref p, out var memory); return memory; }
        }
        public ReadOnlySpan<T> FirstSpan => First.Span;

        public long GetOffset(SequencePosition position)
        {
            long offset = Offset(position);
            if (offset < Offset(Start) || offset > Offset(End) ||
                (position.GetObject() is ReadOnlySequenceSegment<T> s
                    ? (uint)position.GetInteger() > (uint)s.Memory.Length
                    : position.GetObject() != Start.GetObject()))
                throw new ArgumentOutOfRangeException(nameof(position));
            return offset;
        }

        public bool TryGet(ref SequencePosition position, out ReadOnlyMemory<T> memory, bool advance = true)
        {
            object? owner = position.GetObject();
            if (owner == null) { memory = default; return false; }
            int at = position.GetInteger();
            SequencePosition next = default;
            if (owner is ReadOnlySequenceSegment<T> segment)
            {
                if (owner == End.GetObject()) memory = segment.Memory.Slice(at, End.GetInteger() - at);
                else
                {
                    memory = segment.Memory.Slice(at);
                    next = new SequencePosition(segment.Next ?? throw new InvalidOperationException(), 0);
                }
            }
            else memory = _memory.Slice(at - Start.GetInteger());
            if (advance) position = next;
            return true;
        }

        public SequencePosition GetPosition(long offset) => GetPosition(offset, Start);
        public SequencePosition GetPosition(long offset, SequencePosition origin)
        {
            if (offset < 0 || offset > Offset(End) - GetOffset(origin))
                throw new ArgumentOutOfRangeException(nameof(offset));
            while (origin.GetObject() != End.GetObject())
            {
                var segment = (ReadOnlySequenceSegment<T>)origin.GetObject()!;
                int available = segment.Memory.Length - origin.GetInteger();
                if (offset < available) break;
                offset -= available;
                origin = new SequencePosition(segment.Next ?? throw new InvalidOperationException(), 0);
            }
            return new SequencePosition(origin.GetObject(), origin.GetInteger() + (int)offset);
        }

        public ReadOnlySequence<T> Slice(long start) => Slice(GetPosition(start), End);
        public ReadOnlySequence<T> Slice(long start, long length) => Slice(GetPosition(start), length);
        public ReadOnlySequence<T> Slice(SequencePosition start) => Slice(start, End);
        public ReadOnlySequence<T> Slice(SequencePosition start, long length) => Slice(start, GetPosition(length, start));
        public ReadOnlySequence<T> Slice(long start, SequencePosition end) => Slice(GetPosition(start), end);
        public ReadOnlySequence<T> Slice(SequencePosition start, SequencePosition end)
        {
            if (GetOffset(start) > GetOffset(end)) throw new ArgumentOutOfRangeException(nameof(start));
            if (start.GetObject() is ReadOnlySequenceSegment<T> segment)
                return new ReadOnlySequence<T>(segment, start.GetInteger(),
                    (ReadOnlySequenceSegment<T>)end.GetObject()!, end.GetInteger());
            return new ReadOnlySequence<T>(_memory.Slice(start.GetInteger() - Start.GetInteger(),
                end.GetInteger() - start.GetInteger()));
        }

        public Enumerator GetEnumerator() => new Enumerator(this);
        public struct Enumerator
        {
            readonly ReadOnlySequence<T> _sequence;
            SequencePosition _next;
            public Enumerator(in ReadOnlySequence<T> sequence) { _sequence = sequence; _next = sequence.Start; }
            public ReadOnlyMemory<T> Current { get; private set; }
            public bool MoveNext()
            {
                bool found = _sequence.TryGet(ref _next, out var memory);
                Current = memory;
                return found;
            }
        }
    }

    public static class BuffersExtensions
    {
        public static void CopyTo<T>(this in ReadOnlySequence<T> source, Span<T> destination)
        {
            if (source.Length > destination.Length) throw new ArgumentOutOfRangeException(nameof(destination));
            foreach (var block in source)
            {
                block.Span.CopyTo(destination);
                destination = destination.Slice(block.Length);
            }
        }

        public static T[] ToArray<T>(this in ReadOnlySequence<T> source)
        {
            var array = new T[checked((int)source.Length)];
            source.CopyTo(array);
            return array;
        }

        public static SequencePosition? PositionOf<T>(this in ReadOnlySequence<T> source, T value)
            where T : IEquatable<T>
        {
            var reader = new SequenceReader<T>(source);
            while (reader.TryPeek(out var item))
            {
                if (item.Equals(value)) return reader.Position;
                reader.Advance(1);
            }
            return null;
        }

        public static void Write<T>(this IBufferWriter<T> writer, ReadOnlySpan<T> value)
        {
            while (!value.IsEmpty)
            {
                var span = writer.GetSpan();
                int count = Math.Min(value.Length, span.Length);
                value.Slice(0, count).CopyTo(span);
                writer.Advance(count);
                value = value.Slice(count);
            }
        }
    }
}
