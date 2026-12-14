#nullable enable annotations
namespace System.Buffers;

/// <summary>A forward cursor over a sequence. Empty segments are skipped.</summary>
public ref struct SequenceReader<T> where T : IEquatable<T>
{
    readonly ReadOnlySequence<T> _sequence;
    SequencePosition _start, _next;
    ReadOnlyMemory<T> _current;

    public SequenceReader(ReadOnlySequence<T> sequence)
    {
        this = default;
        _sequence = sequence;
        _next = sequence.Start;
        NextSpan();
    }

    void NextSpan()
    {
        CurrentSpanIndex = 0;
        do { _start = _next; }
        while (_sequence.TryGet(ref _next, out _current) && _current.IsEmpty);
    }

    public readonly ReadOnlySequence<T> Sequence => _sequence;
    public readonly long Length => _sequence.Length;
    public long Consumed { get; private set; }
    public readonly long Remaining => Length - Consumed;
    public readonly bool End => Remaining == 0;
    public int CurrentSpanIndex { get; private set; }
    public readonly ReadOnlySpan<T> CurrentSpan => _current.Span;
    public readonly ReadOnlySpan<T> UnreadSpan => CurrentSpan.Slice(CurrentSpanIndex);
    public readonly SequencePosition Position => End ? _sequence.End :
        new SequencePosition(_start.GetObject(), _start.GetInteger() + CurrentSpanIndex);
    public readonly ReadOnlySequence<T> UnreadSequence => _sequence.Slice(Position);

    public readonly bool TryPeek(out T value)
    {
        if (End) { value = default!; return false; }
        value = CurrentSpan[CurrentSpanIndex];
        return true;
    }

    public bool TryRead(out T value)
    {
        if (!TryPeek(out value)) return false;
        Advance(1);
        return true;
    }

    public void Advance(long count)
    {
        if (count < 0 || count > Remaining) throw new ArgumentOutOfRangeException(nameof(count));
        while (count > 0)
        {
            int n = (int)Math.Min(count, _current.Length - CurrentSpanIndex);
            CurrentSpanIndex += n;
            Consumed += n;
            count -= n;
            if (CurrentSpanIndex == _current.Length) NextSpan();
        }
    }

    public void Rewind(long count)
    {
        if (count < 0 || count > Consumed) throw new ArgumentOutOfRangeException(nameof(count));
        long target = Consumed - count;
        this = new SequenceReader<T>(_sequence);
        Advance(target);
    }

    public readonly bool TryCopyTo(scoped Span<T> destination)
    {
        if (destination.Length > Remaining) return false;
        UnreadSequence.Slice(0, destination.Length).CopyTo(destination);
        return true;
    }

    public bool TryReadTo(out ReadOnlySequence<T> sequence, T delimiter, bool advancePastDelimiter = true)
    {
        var scan = this;
        while (scan.TryPeek(out var item))
        {
            if (item.Equals(delimiter))
            {
                sequence = _sequence.Slice(Position, scan.Position);
                if (advancePastDelimiter) scan.Advance(1);
                this = scan;
                return true;
            }
            scan.Advance(1);
        }
        sequence = default;
        return false;
    }

    public readonly bool TryPeek(long offset, out T value)
    {
        if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
        if (offset >= Remaining) { value = default!; return false; }
        var scan = this;
        scan.Advance(offset);
        return scan.TryPeek(out value);
    }

    public bool TryReadExact(int count, out ReadOnlySequence<T> sequence)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (count > Remaining) { sequence = default; return false; }
        sequence = _sequence.Slice(Position, count);
        Advance(count);
        return true;
    }

    public bool IsNext(T next, bool advancePast = false)
    {
        if (!TryPeek(out var item) || !item.Equals(next)) return false;
        if (advancePast) Advance(1);
        return true;
    }

    public bool IsNext(scoped ReadOnlySpan<T> next, bool advancePast = false)
    {
        if (next.Length > Remaining) return false;
        var scan = this;
        foreach (T expected in next)
            if (!scan.TryRead(out var item) || !item.Equals(expected)) return false;
        if (advancePast) this = scan;
        return true;
    }

    // Probe with a copy so an incomplete delimiter leaves the cursor
    // unchanged, even when it straddles several segments.
    public bool TryReadTo(out ReadOnlySequence<T> sequence, scoped ReadOnlySpan<T> delimiter,
        bool advancePastDelimiter = true)
    {
        var scan = this;
        while (scan.Remaining >= delimiter.Length)
        {
            if (scan.IsNext(delimiter))
            {
                sequence = _sequence.Slice(Position, scan.Position);
                if (advancePastDelimiter) scan.Advance(delimiter.Length);
                this = scan;
                return true;
            }
            scan.Advance(1);
        }
        sequence = default;
        return false;
    }

    public bool TryReadTo(out ReadOnlySequence<T> sequence, T delimiter, T delimiterEscape,
        bool advancePastDelimiter = true)
    {
        var scan = this;
        bool escaped = false;
        while (scan.TryPeek(out var item))
        {
            if (!escaped && item.Equals(delimiter))
            {
                sequence = _sequence.Slice(Position, scan.Position);
                if (advancePastDelimiter) scan.Advance(1);
                this = scan;
                return true;
            }
            escaped = !escaped && item.Equals(delimiterEscape);
            scan.Advance(1);
        }
        sequence = default;
        return false;
    }

    static bool Contains(ReadOnlySpan<T> set, T item)
    {
        foreach (T candidate in set) if (item.Equals(candidate)) return true;
        return false;
    }

    public bool TryReadToAny(out ReadOnlySequence<T> sequence, scoped ReadOnlySpan<T> delimiters,
        bool advancePastDelimiter = true)
    {
        var scan = this;
        while (scan.TryPeek(out var item))
        {
            if (Contains(delimiters, item))
            {
                sequence = _sequence.Slice(Position, scan.Position);
                if (advancePastDelimiter) scan.Advance(1);
                this = scan;
                return true;
            }
            scan.Advance(1);
        }
        sequence = default;
        return false;
    }

    static ReadOnlySpan<T> Contiguous(ReadOnlySequence<T> sequence) =>
        sequence.IsSingleSegment ? sequence.FirstSpan : sequence.ToArray();

    public bool TryReadTo(out ReadOnlySpan<T> span, T delimiter,
        bool advancePastDelimiter = true)
    {
        bool found = TryReadTo(out ReadOnlySequence<T> sequence, delimiter, advancePastDelimiter);
        span = Contiguous(sequence);
        return found;
    }

    public bool TryReadTo(out ReadOnlySpan<T> span, T delimiter, T delimiterEscape,
        bool advancePastDelimiter = true)
    {
        bool found = TryReadTo(out ReadOnlySequence<T> sequence, delimiter, delimiterEscape, advancePastDelimiter);
        span = Contiguous(sequence);
        return found;
    }

    public bool TryReadTo(out ReadOnlySpan<T> span, scoped ReadOnlySpan<T> delimiter,
        bool advancePastDelimiter = true)
    {
        bool found = TryReadTo(out ReadOnlySequence<T> sequence, delimiter, advancePastDelimiter);
        span = Contiguous(sequence);
        return found;
    }

    public bool TryReadToAny(out ReadOnlySpan<T> span, scoped ReadOnlySpan<T> delimiters,
        bool advancePastDelimiter = true)
    {
        bool found = TryReadToAny(out ReadOnlySequence<T> sequence, delimiters, advancePastDelimiter);
        span = Contiguous(sequence);
        return found;
    }

    public bool TryAdvanceTo(T delimiter, bool advancePastDelimiter = true) =>
        TryReadTo(out ReadOnlySequence<T> _, delimiter, advancePastDelimiter);

    public bool TryAdvanceToAny(scoped ReadOnlySpan<T> delimiters, bool advancePastDelimiter = true) =>
        TryReadToAny(out ReadOnlySequence<T> _, delimiters, advancePastDelimiter);

    public void AdvanceToEnd() => Advance(Remaining);

    public long AdvancePast(T value)
    {
        long start = Consumed;
        while (IsNext(value, true)) { }
        return Consumed - start;
    }

    public long AdvancePastAny(scoped ReadOnlySpan<T> values)
    {
        long start = Consumed;
        while (TryPeek(out var item) && Contains(values, item)) Advance(1);
        return Consumed - start;
    }

    public long AdvancePastAny(T value0, T value1) => AdvancePastAny(value0, value1, value1, value1);
    public long AdvancePastAny(T value0, T value1, T value2) => AdvancePastAny(value0, value1, value2, value2);
    public long AdvancePastAny(T value0, T value1, T value2, T value3)
    {
        long start = Consumed;
        while (TryPeek(out var item) && (item.Equals(value0) || item.Equals(value1) ||
            item.Equals(value2) || item.Equals(value3))) Advance(1);
        return Consumed - start;
    }
}
