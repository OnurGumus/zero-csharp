using System;
using System.Numerics;
using ZeroBitcode;

static class BclSpecs
{
    [Prove, NoAlloc]
    static bool TemporaryDescriptorLifetime(int first, int second, int a, int b)
    {
        var origin = TemporaryFlow.Join((TemporaryOrigin)first, (TemporaryOrigin)second);
        var array = TemporaryFlow.JoinReceiver((TemporaryReceiver)a, (TemporaryReceiver)b);
        var descriptor = TemporaryFlow.Descriptor(origin, array);
        var element = TemporaryFlow.Read(origin, false);
        bool local = first == (int)TemporaryOrigin.Allocation && first == second && a == b;
        return (descriptor == TemporaryReceiver.IPAddress) ==
                (local && a == (int)TemporaryReceiver.Addresses) &&
            (descriptor == TemporaryReceiver.Property) ==
                (local && a == (int)TemporaryReceiver.Properties) &&
            (descriptor == TemporaryReceiver.Constructor) ==
                (local && a == (int)TemporaryReceiver.Constructors) &&
            (descriptor == TemporaryReceiver.Unknown ||
                (!TemporaryFlow.CanStore(TemporaryOrigin.Outside, element) &&
                 !TemporaryFlow.CanStore(element, TemporaryOrigin.Allocation)));
    }

    [Prove, NoAlloc]
    static bool TemporaryFiberLifetime(int first, int second)
    {
        // A static worker sees the parent's state as a loan. Neither
        // direction may smuggle a reference into longer-lived storage.
        var parent = TemporaryFlow.Join((TemporaryOrigin)first, (TemporaryOrigin)second);
        var state = TemporaryFlow.Read(parent, false);
        var child = TemporaryFlow.Read(state, false);
        var total = TemporaryFlow.Read(state, true);
        return parent != TemporaryOrigin.Allocation ||
            (first == (int)TemporaryOrigin.Allocation && second == first &&
             !TemporaryFlow.CanStore(TemporaryOrigin.Outside, state) &&
             !TemporaryFlow.CanStore(TemporaryOrigin.Outside, child) &&
             !TemporaryFlow.CanStore(state, TemporaryOrigin.Allocation) &&
             !TemporaryFlow.CanStore(child, TemporaryOrigin.Allocation) &&
             TemporaryFlow.CanStore(state, total) && TemporaryFlow.CanStore(TemporaryOrigin.Outside, total));
    }

    [Prove, NoAlloc]
    static bool TemporaryCallbackLifetime(int left, int right, int source, bool scalar)
    {
        // Two delegates for the same method may bind different objects.
        // A callback may save an array element only if both receivers
        // belong to the round, or the element carries no temporary reference.
        var a = (TemporaryOrigin)left;
        var b = (TemporaryOrigin)right;
        var array = (TemporaryOrigin)source;
        var receiver = TemporaryFlow.Join(a, b);
        var element = TemporaryFlow.Read(array, scalar);
        bool bothLocal = a == TemporaryOrigin.Allocation && b == TemporaryOrigin.Allocation;
        bool independent = scalar || array == TemporaryOrigin.Outside;
        return TemporaryFlow.CanStore(receiver, element) == (bothLocal || independent) &&
            TemporaryFlow.CanStore(receiver, TemporaryOrigin.Allocation) == bothLocal &&
            TemporaryFlow.CanStore(TemporaryOrigin.Outside, element) == independent &&
            !TemporaryFlow.CanStore(element, TemporaryOrigin.Allocation);
    }

    [Prove, NoAlloc]
    static bool TemporaryDictionarySlot(int left, int right, bool editLeft, bool editRight)
    {
        var a = (TemporaryReceiver)left;
        var b = (TemporaryReceiver)right;
        var merged = TemporaryFlow.JoinReceiver(editLeft ? TemporaryFlow.AfterCall(a) : a,
            editRight ? TemporaryFlow.AfterCall(b) : b);
        return (merged == TemporaryReceiver.DictionarySlot) ==
            (!editLeft && !editRight && a == TemporaryReceiver.DictionarySlot &&
                b == TemporaryReceiver.DictionarySlot) &&
            !TemporaryFlow.CanStore(TemporaryOrigin.Outside, TemporaryOrigin.Alias);
    }

    [Prove, NoAlloc]
    static bool TemporaryBorrowedRead(int other, bool scalar)
    {
        // A copied element still refers to its document, even if a
        // branch can choose a value from outside the scope instead.
        var root = TemporaryFlow.Read(TemporaryOrigin.Allocation, false);
        var child = TemporaryFlow.Read(root, false);
        var selected = TemporaryFlow.Join((TemporaryOrigin)other, child);
        var result = TemporaryFlow.Read(selected, scalar);
        return !TemporaryFlow.CanStore(TemporaryOrigin.Outside, selected) &&
            !TemporaryFlow.CanStore(selected, TemporaryOrigin.Allocation) &&
            TemporaryFlow.CanStore(TemporaryOrigin.Outside, result) == scalar;
    }

    [Prove, NoAlloc]
    static bool TemporarySerializerLifetime(int left, int right, int owner, bool scalar)
    {
        // The generated reader may push a name into its own path stack.
        // An unrelated state on either branch must lose that privilege.
        var a = (TemporaryReceiver)left;
        var b = (TemporaryReceiver)right;
        var receiver = TemporaryFlow.JoinReceiver(a, b);
        var value = TemporaryFlow.Read(TemporaryOrigin.Alias, scalar);
        var target = (TemporaryOrigin)owner;
        return (receiver == TemporaryReceiver.JsonState) ==
                (a == TemporaryReceiver.JsonState && b == TemporaryReceiver.JsonState) &&
            (receiver == TemporaryReceiver.JsonReader) ==
                (a == TemporaryReceiver.JsonReader && b == TemporaryReceiver.JsonReader) &&
            (receiver == TemporaryReceiver.JsonComparer) ==
                (a == TemporaryReceiver.JsonComparer && b == TemporaryReceiver.JsonComparer) &&
            TemporaryFlow.CanStore(target, value) == (scalar || target == TemporaryOrigin.Allocation);
    }

    [Prove, NoAlloc]
    static bool TemporaryJsonAttachment(int first, int second, int left, int right)
    {
        var a = (TemporaryOrigin)first;
        var b = (TemporaryOrigin)second;
        var x = (TemporaryReceiver)left;
        var y = (TemporaryReceiver)right;
        var link = TemporaryFlow.CanAttachJson(TemporaryFlow.Join(a, b), TemporaryFlow.JoinReceiver(x, y));
        // On every path the child must be local, or both paths must
        // supply null. An older node would retain its new parent.
        return link == (x == y && a == b &&
            (a == TemporaryOrigin.Allocation && x == TemporaryReceiver.JsonNode ||
             a == TemporaryOrigin.Outside && x == TemporaryReceiver.Constant));
    }

    [Prove, NoAlloc]
    static bool TemporaryDomLifetime(int left, int right, int origin)
    {
        // Only a list created by the document can produce our cursor.
        // Both are views of the tree. Neither can own a temporary or
        // outlive the scope, even after a branch joins two paths.
        var a = (TemporaryReceiver)left;
        var b = (TemporaryReceiver)right;
        var receiver = TemporaryFlow.JoinReceiver(a, b);
        var list = TemporaryFlow.Read(TemporaryOrigin.Allocation, false);
        var view = TemporaryFlow.Join(list, (TemporaryOrigin)origin);
        return (receiver == TemporaryReceiver.DomList) ==
                (a == TemporaryReceiver.DomList && b == TemporaryReceiver.DomList) &&
            (receiver == TemporaryReceiver.DomIterator) ==
                (a == TemporaryReceiver.DomIterator && b == TemporaryReceiver.DomIterator) &&
            !TemporaryFlow.CanStore(TemporaryOrigin.Outside, view) &&
            !TemporaryFlow.CanStore(view, TemporaryOrigin.Allocation);
    }

    [Prove, NoAlloc]
    static bool TemporaryHttpStreamLifetime(int left, int right, int other)
    {
        var a = (TemporaryReceiver)left;
        var b = (TemporaryReceiver)right;
        var joined = TemporaryFlow.JoinReceiver(a, b);
        var result = TemporaryFlow.Join(TemporaryOrigin.Allocation, (TemporaryOrigin)other);
        return (joined == TemporaryReceiver.StreamingReply) ==
                (a == TemporaryReceiver.StreamingReply && b == TemporaryReceiver.StreamingReply) &&
            (joined == TemporaryReceiver.StreamingContent) ==
                (a == TemporaryReceiver.StreamingContent && b == TemporaryReceiver.StreamingContent) &&
            (joined == TemporaryReceiver.ResponseStream) ==
                (a == TemporaryReceiver.ResponseStream && b == TemporaryReceiver.ResponseStream) &&
            !TemporaryFlow.CanStore(TemporaryOrigin.Outside, result);
    }

    [Prove, NoAlloc]
    static bool TemporaryHeaderLifetime(int left, int right, int other)
    {
        var a = (TemporaryReceiver)left;
        var b = (TemporaryReceiver)right;
        var joined = TemporaryFlow.JoinReceiver(a, b);
        var values = TemporaryFlow.Read(TemporaryOrigin.Allocation, false);
        var cursor = TemporaryFlow.Read(values, false);
        var text = TemporaryFlow.Read(cursor, false);
        return (joined == TemporaryReceiver.HttpLookup) ==
                (a == TemporaryReceiver.HttpLookup && b == TemporaryReceiver.HttpLookup) &&
            (joined == TemporaryReceiver.HttpValues) ==
                (a == TemporaryReceiver.HttpValues && b == TemporaryReceiver.HttpValues) &&
            (joined == TemporaryReceiver.HttpIterator) ==
                (a == TemporaryReceiver.HttpIterator && b == TemporaryReceiver.HttpIterator) &&
            !TemporaryFlow.CanStore(TemporaryOrigin.Outside, values) &&
            !TemporaryFlow.CanStore(TemporaryOrigin.Outside, cursor) &&
            !TemporaryFlow.CanStore(TemporaryOrigin.Outside, TemporaryFlow.Join(text, (TemporaryOrigin)other));
    }

    [Prove, NoAlloc]
    static bool TemporaryCollectionReceiver(int first, int second, int left, int right, int expected)
    {
        var a = (TemporaryOrigin)first;
        var b = (TemporaryOrigin)second;
        var x = (TemporaryReceiver)left;
        var y = (TemporaryReceiver)right;
        var required = (TemporaryReceiver)expected;
        var origin = TemporaryFlow.Join(a, b);
        var receiver = TemporaryFlow.JoinReceiver(x, y);
        bool allowed = TemporaryFlow.CanUse(origin, receiver, required);
        bool known = required == TemporaryReceiver.Dictionary || required == TemporaryReceiver.MemoryCache ||
            required == TemporaryReceiver.StringBuilder || required == TemporaryReceiver.UriBuilder ||
            required == TemporaryReceiver.AlternateLookup || required == TemporaryReceiver.Http ||
            required == TemporaryReceiver.Stream || required == TemporaryReceiver.StreamReader ||
            required == TemporaryReceiver.Tls || required == TemporaryReceiver.TlsOptions ||
            required == TemporaryReceiver.MessageCipher || required == TemporaryReceiver.Rsa ||
            required == TemporaryReceiver.Certificate || required == TemporaryReceiver.Chain ||
            required == TemporaryReceiver.ChainPolicy || required == TemporaryReceiver.ExtraStore ||
            required == TemporaryReceiver.ApplicationPolicy || required == TemporaryReceiver.Oid ||
            required == TemporaryReceiver.StreamWriter || required == TemporaryReceiver.Process ||
            required == TemporaryReceiver.Database || required == TemporaryReceiver.Zip ||
            required == TemporaryReceiver.PeriodicTimer || required == TemporaryReceiver.AsyncHandler ||
            required == TemporaryReceiver.FileInfo ||
            required == TemporaryReceiver.ByteBuffer || required == TemporaryReceiver.JsonWriter ||
            required == TemporaryReceiver.JsonReader || required == TemporaryReceiver.StringReader ||
            required == TemporaryReceiver.XmlSettings ||
            required == TemporaryReceiver.XmlReader || required == TemporaryReceiver.XmlWriter ||
            required == TemporaryReceiver.XDocument || required == TemporaryReceiver.XElement ||
            required == TemporaryReceiver.XAttribute || required == TemporaryReceiver.DomDocument ||
            required == TemporaryReceiver.DomNode || required == TemporaryReceiver.StringWriter ||
            required == TemporaryReceiver.XmlSerializer || required == TemporaryReceiver.XmlNamespaces ||
            required == TemporaryReceiver.StrBuilder || required == TemporaryReceiver.FormatHandler ||
            required == TemporaryReceiver.AppendHandler || required == TemporaryReceiver.BoxedScalar ||
            required == TemporaryReceiver.JsonNode || required == TemporaryReceiver.JsonSettings;
        // Both paths must allocate exactly the supported type. An element
        // read from it may refer to an older object even if its type matches.
        return allowed == (known && a == TemporaryOrigin.Allocation && b == TemporaryOrigin.Allocation &&
                x == required && y == required) &&
            !TemporaryFlow.CanUse(TemporaryFlow.Read(origin, false), receiver, required) &&
            (!allowed || !TemporaryFlow.CanStore(TemporaryOrigin.Outside, TemporaryFlow.Read(origin, false)));
    }

    [Prove, NoAlloc]
    static bool TemporaryBranchLifetime(int first, int second, int third)
    {
        var a = (TemporaryOrigin)first;
        var b = (TemporaryOrigin)second;
        var c = (TemporaryOrigin)third;
        var merged = TemporaryFlow.Join(a, b);
        // Either path may execute. A store must be safe on both paths.
        return TemporaryFlow.CanStore(merged, c) ==
                (TemporaryFlow.CanStore(a, c) && TemporaryFlow.CanStore(b, c)) &&
            TemporaryFlow.CanStore(c, merged) ==
                (TemporaryFlow.CanStore(c, a) && TemporaryFlow.CanStore(c, b)) &&
            TemporaryFlow.Join(a, a) == a &&
            merged == TemporaryFlow.Join(b, a) &&
            TemporaryFlow.Join(merged, c) == TemporaryFlow.Join(a, TemporaryFlow.Join(b, c)) &&
            TemporaryFlow.Join(merged, a) == merged;
    }

    [Prove, NoAlloc]
    static bool TemporaryFieldLifetime(int kind, bool scalar)
    {
        // Include unknown origins so a new kind must opt in to ownership.
        var owner = (TemporaryOrigin)kind;
        var read = TemporaryFlow.Read(owner, scalar);
        bool local = owner == TemporaryOrigin.Allocation;
        bool mayEscape = !scalar && owner != TemporaryOrigin.Outside;
        return TemporaryFlow.CanStore(owner, TemporaryOrigin.Allocation) == local &&
            TemporaryFlow.CanStore(owner, TemporaryOrigin.Alias) == local &&
            TemporaryFlow.CanStore(owner, TemporaryOrigin.Outside) &&
            TemporaryFlow.CanStore(TemporaryOrigin.Outside, read) == !mayEscape &&
            !TemporaryFlow.CanStore(read, TemporaryOrigin.Allocation);
    }

    [Prove]
    static bool VersionFieldOrder(Version a, Version b)
    {
        // Compare the pairs as unsigned keys. Adding one maps the -1
        // sentinel to zero and still fits in 32 bits for Int32.MaxValue.
        Prove.Assume(a.Major >= 0 && a.Minor >= 0 && a.Build >= -1 && a.Revision >= -1);
        Prove.Assume(b.Major >= 0 && b.Minor >= 0 && b.Build >= -1 && b.Revision >= -1);
        ulong highA = ((ulong)a.Major << 32) | (uint)a.Minor;
        ulong highB = ((ulong)b.Major << 32) | (uint)b.Minor;
        ulong lowA = ((ulong)(a.Build + 1L) << 32) | (uint)(a.Revision + 1L);
        ulong lowB = ((ulong)(b.Build + 1L) << 32) | (uint)(b.Revision + 1L);
        bool less = highA < highB || (highA == highB && lowA < lowB);
        return (a < b) == less && (a == b) == (highA == highB && lowA == lowB) &&
            ((a.MajorRevision << 16) | (ushort)a.MinorRevision) == a.Revision;
    }

    [Prove, NoAlloc]
    static bool UriParentDepth(int count, bool drive)
    {
        Prove.Assume(count >= 0);
        int next = UriComponentRules.ParentDepth(count, drive);
        return next >= 0 && next <= count &&
            (count == 0 || (drive && count == 1) ? next == count : next == count - 1);
    }

    [Prove, NoAlloc]
    static bool UriComponentPort(int mask, int port, bool isDefault)
    {
        int selected = UriComponentRules.SelectPort((UriComponents)mask, port, isDefault);
        bool requested = (mask & 128) != 0 || ((mask & 8) != 0 && !isDefault);
        return selected == (requested && port >= 0 ? port : -1);
    }

    [Prove, NoAlloc]
    static bool UriIPv4Component(uint value, int part, bool last)
    {
        bool allowed = last
            ? part == 0 || (part == 1 && value < 16777216) ||
              (part == 2 && value < 65536) || (part == 3 && value < 256)
            : part >= 0 && part <= 2 && value < 256;
        return IpLiteral.FitsIPv4Part(value, part, last) == allowed;
    }

    [Prove, NoAlloc]
    static bool BinaryCharacterReadSize(int remaining, bool utf16, bool pending)
    {
        Prove.Assume(remaining > 0);
        int count = System.IO.BinaryReadBounds.NextBlock(remaining, utf16, pending);
        long budget = utf16 ? 2L * remaining : remaining;
        if (pending) budget -= utf16 ? 3 : 1;
        return count > 0 && count <= System.IO.BinaryReadBounds.BufferSize &&
            (budget < 1 ? count == 1 : budget > System.IO.BinaryReadBounds.BufferSize
                ? count == System.IO.BinaryReadBounds.BufferSize : count == budget);
    }

    [Prove, NoAlloc]
    static bool NativeUnsignedLimits(nuint value)
    {
        return nuint.MinValue == 0 && value >= nuint.MinValue && value <= nuint.MaxValue &&
            (nuint.MaxValue ^ value) == ~value;
    }

    [Prove, NoAlloc]
    static bool SignedMagnitudeOrder(long x, long y, bool max)
    {
        bool first = NumberBounds.PreferSigned(x, y, max);
        ulong a = x < 0 ? 0UL - (ulong)x : (ulong)x;
        ulong b = y < 0 ? 0UL - (ulong)y : (ulong)y;
        if (a == b) return x == y || first == (max ? x > y : x < y);
        return first == (max ? a > b : a < b);
    }

    [Prove, NoAlloc]
    static bool FloatingMagnitudeOrder(ulong x, ulong y, int width, bool max, bool number)
    {
        Prove.Assume(width == 16 || width == 32 || width == 64);
        ulong sign = width == 16 ? 0x8000UL : width == 32 ? 0x80000000UL : 0x8000000000000000UL;
        ulong inf = width == 16 ? 0x7C00UL : width == 32 ? 0x7F800000UL : 0x7FF0000000000000UL;
        Prove.Assume(x <= (sign | (sign - 1)) && y <= (sign | (sign - 1)));
        ulong chosen = NumberBounds.PreferFloat(x, y, sign, inf, max, number) ? x : y;
        ulong a = x & ~sign, b = y & ~sign;
        if (a > inf && b > inf) return chosen == x;
        if (a > inf || b > inf) return ((chosen & ~sign) > inf) != number;
        if (a == b) return x == y || ((chosen & sign) != 0) != max;
        return (chosen & ~sign) == (max == (a > b) ? a : b);
    }

    [Prove, NoAlloc]
    static bool ParsedDigitGroup(int length, int index, int width)
    {
        Prove.Assume(index >= 0 && index < length);
        Prove.Assume(width == 9 || width == 8 || width == 32);
        int group = NumberBounds.DigitGroup(length, index, width);
        return group >= 0 && group < 1 + (length - 1) / width &&
            (long)group * width <= length - 1 - index &&
            (long)(group + 1) * width > length - 1 - index;
    }

    [Prove, NoAlloc]
    static bool FloatingPointNeighbour(ulong bits, ulong sign, ulong infinity, bool up)
    {
        Prove.Assume((sign == 0x8000 && infinity == 0x7C00) ||
            (sign == 0x80000000 && infinity == 0x7F800000) ||
            (sign == 0x8000000000000000 && infinity == 0x7FF0000000000000));
        Prove.Assume(bits <= (sign | (sign - 1)));
        ulong next = NumberBounds.FloatStep(bits, sign, infinity, up);
        ulong magnitude = bits & (sign - 1);
        if (magnitude > infinity) return next == bits;
        if (magnitude == 0) return next == (up ? 1UL : sign + 1);
        bool increase = up != (bits >= sign);
        if (increase && magnitude == infinity) return next == bits;
        return (next & sign) == (bits & sign) &&
            (next & (sign - 1)) == (increase ? magnitude + 1 : magnitude - 1);
    }

    [Prove, NoAlloc]
    static bool IntegerRotationIndex(int output, int skip, int words)
    {
        Prove.Assume(output >= 0 && output < words && skip >= 0 && skip < words);
        int source = NumberBounds.RotationSource(output, skip, words);
        return source >= 0 && source < words &&
            (long)source + skip == (output >= skip ? output : (long)output + words);
    }

    [Prove, NoAlloc]
    static bool BigIntegerByteIndex(int index, int length, bool bigEndian)
    {
        Prove.Assume(index >= 0 && index < length);
        int offset = NumberBounds.ByteIndex(index, length, bigEndian);
        return offset >= 0 && offset < length &&
            (bigEndian ? (long)index + offset == length - 1 : offset == index) &&
            NumberBounds.ByteIndex(offset, length, bigEndian) == index &&
            index / 4 < 1 + (length - 1) / 4;
    }

    [Prove, NoAlloc]
    static bool SignedEnumStorage(long value)
    {
        return ZeroCSharp.Shapes.EnumBits.Signed(value, 8) == unchecked((byte)value)
            && ZeroCSharp.Shapes.EnumBits.Signed(value, 16) == unchecked((ushort)value)
            && ZeroCSharp.Shapes.EnumBits.Signed(value, 32) == unchecked((uint)value)
            && ZeroCSharp.Shapes.EnumBits.Signed(value, 64) == unchecked((ulong)value);
    }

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
    static bool ImmutableRank(int offset, int size, int position, bool found)
    {
        Prove.Assume(offset > 0 && size >= 0 && size <= int.MaxValue - offset);
        Prove.Assume(position >= 0 && position <= size && (!found || position < size));
        int rank = found ? position : ~position;
        int parent = CollectionBounds.OffsetRank(offset, rank);
        return (found ? parent == offset + position : parent == ~(offset + position))
            && CollectionBounds.OffsetRank(-offset, parent) == rank;
    }

    // Heights in ImmutableTree.Balance. Reflect a right-heavy tree to
    // handle both directions. Each child was balanced before this edit.
    [Prove, NoAlloc]
    static bool ImmutableSingleRotation(int outer, int inner, int other)
    {
        Prove.Assume(outer >= 0 && inner >= 0 && other >= 0);
        Prove.Assume(outer >= inner && outer - inner <= 1);
        Prove.Assume(1L + outer == 2L + other);
        long lower = 1L + (inner > other ? inner : other);
        return inner - other >= -1 && inner - other <= 1
            && outer - lower >= -1 && outer - lower <= 1;
    }

    [Prove, NoAlloc]
    static bool ImmutableDoubleRotation(int outer, int near, int far, int other)
    {
        Prove.Assume(outer >= 0 && near >= 0 && far >= 0 && other >= 0);
        Prove.Assume(near - far >= -1 && near - far <= 1);
        long inner = 1L + (near > far ? near : far);
        Prove.Assume(inner > outer && inner - outer <= 1);
        Prove.Assume(1L + inner == 2L + other);
        long left = 1L + (outer > near ? outer : near);
        long right = 1L + (other > far ? other : far);
        return outer - near >= -1 && outer - near <= 1
            && other - far >= -1 && other - far <= 1
            && left - right >= -1 && left - right <= 1;
    }

    [Prove, NoAlloc]
    static bool SortedReverseRank(int count, int position)
    {
        Prove.Assume(position >= 0 && position < count);
        int rank = CollectionBounds.ReverseRank(count, position);
        return rank >= 0 && rank < count && rank + position == count - 1
            && CollectionBounds.ReverseRank(count, rank) == position;
    }

    // A search compares at the current node's in-order position. Either
    // branch shortens the interval and preserves a legal insertion rank.
    [Prove, NoAlloc]
    static bool SortedSearchStep(int count, int start, int end, int rank, int order)
    {
        Prove.Assume(0 <= start && start <= rank && rank < end && end <= count);
        if (order == 0) return rank >= 0 && rank < count;
        int nextStart = order > 0 ? rank + 1 : start;
        int nextEnd = order < 0 ? rank : end;
        return nextStart >= start && nextStart <= nextEnd && nextEnd <= end
            && nextEnd - nextStart < end - start
            && ~nextStart < 0 && ~~nextStart == nextStart;
    }

    // A split descends into one child. Index counts items to keep on
    // the left, so both endpoints are legal even for an empty child.
    [Prove, NoAlloc]
    static bool ImmutableListSplit(int left, int right, int index)
    {
        Prove.Assume(left >= 0 && right >= 0 && right < int.MaxValue - left);
        int count = left + 1 + right;
        Prove.Assume(index >= 0 && index <= count);
        if (index <= left)
            return index <= left && (left - index) + 1 + right == count - index;
        int child = index - left - 1;
        return child >= 0 && child <= right && left + 1 + child == index
            && right - child == count - index;
    }

    // In a queue the back stack is newest first. When the last front
    // element is removed, reversing it moves each remaining item up one.
    [Prove, NoAlloc]
    static bool ImmutableQueueOrder(int back, int position)
    {
        Prove.Assume(back > 0 && position >= 0 && position < back);
        int oldIndex = back - position;
        int newIndex = back - 1 - position;
        return newIndex >= 0 && newIndex < back && oldIndex - 1 == newIndex
            && back - 1 - newIndex == position;
    }

    [Prove, NoAlloc]
    static bool ImmutableSplice(int length, int index, int removed, int added)
    {
        Prove.Assume(length >= 0 && CollectionBounds.Fits(length, index, removed));
        Prove.Assume(added >= 0 && added <= int.MaxValue - (length - removed));
        int result = length - removed + added;
        int tail = length - index - removed;
        return CollectionBounds.Fits(result, index, added)
            && CollectionBounds.Fits(length, index + removed, tail)
            && CollectionBounds.Fits(result, index + added, tail)
            && index + added + tail == result;
    }

    [Prove, NoAlloc]
    static bool FrozenCapacity(int capacity)
    {
        Prove.Assume(capacity >= 0 && capacity < int.MaxValue);
        int length = CollectionBounds.FrozenSize(capacity);
        long target = (long)capacity + capacity / 2 + 1;
        return capacity == 0 ? length == 0 :
            length > capacity && length == (target > int.MaxValue ? int.MaxValue : target);
    }

    [Prove, NoAlloc]
    static bool FrozenProbe(int position, int length, int stop)
    {
        Prove.Assume(position >= 0 && position < length && stop >= 0 && stop < length && position != stop);
        int next = CollectionBounds.NextFrozenSlot(position, length);
        // The circular distance to any fixed empty slot decreases by one.
        long before = stop >= position ? stop - position : (long)length - position + stop;
        long after = stop >= next ? stop - next : (long)length - next + stop;
        return next >= 0 && next < length && after == before - 1 && ~next < 0 && ~~next == next;
    }

    [Prove, NoAlloc]
    static bool WideAddition(ulong ah, ulong al, ulong bh, ulong bl)
    {
        var x = new UInt128(ah, al);
        var y = new UInt128(bh, bl);
        UInt128 sum = x + y;
        bool carry = al > ulong.MaxValue - bl;
        return sum == new UInt128(unchecked(ah + bh + (carry ? 1UL : 0)), unchecked(al + bl)) &&
            sum - y == x && sum - x == y;
    }

    [Prove, NoAlloc]
    static bool SortedSetBoundary(int count, int position, bool found)
    {
        Prove.Assume(count >= 0 && position >= 0 && position <= count);
        Prove.Assume(!found || position < count);
        int rank = found ? position : ~position;
        int start = CollectionBounds.SetBoundary(rank, false);
        int end = CollectionBounds.SetBoundary(rank, true);
        return start == position && end <= count && end - start == (found ? 1 : 0);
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

    [Prove, NoAlloc]
    static bool BigIntegerShiftPair(uint low, uint high, int bits)
    {
        Prove.Assume(bits > 0 && bits < 32);
        ulong pair = ((ulong)high << 32) | low;
        return NumberBounds.ShiftPair(low, high, bits) == (uint)(pair >> bits);
    }

    [Prove, NoAlloc]
    static bool IntegerConversionBounds(long value, long min, ulong max)
    {
        // A built-in integer destination is either unsigned or signed.
        Prove.Assume(min == 0 || (min < 0 && max <= long.MaxValue));
        ulong result = NumberBounds.Saturate(value, min, max);
        bool fits = value >= min && (value < 0 || (ulong)value <= max);
        if (fits) return result == unchecked((ulong)value);
        return result != unchecked((ulong)value) &&
            result == (value < 0 ? unchecked((ulong)min) : max);
    }
}
