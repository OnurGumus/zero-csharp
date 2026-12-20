using System;

static class BclSpecs
{
    [Prove, NoAlloc]
    static bool SegmentSliceBounds(int arrayLength, int offset, int count, int start, int length)
    {
        Prove.Assume(offset >= 0 && count >= 0 && (long)offset + count <= arrayLength);
        bool fits = CollectionBounds.Fits(count, start, length);
        if (!fits) return start < 0 || length < 0 || (long)start + length > count;
        return start >= 0 && length >= 0 && (long)start + length <= count &&
            offset + start == (long)offset + start && (long)offset + start + length <= arrayLength;
    }

    [Prove, NoAlloc]
    static bool PriorityQueueChild(int index, int count)
    {
        Prove.Assume(index >= 0 && count >= 0);
        int first = CollectionBounds.FirstChild(index, count);
        long expected = 4L * index + 1;
        if (expected >= count) return first == -1;
        return first == expected && first > index && first < count &&
            first + Math.Min(4, count - first) <= count;
    }
}
