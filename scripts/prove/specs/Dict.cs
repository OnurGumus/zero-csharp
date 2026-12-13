using System;
using System.Diagnostics.Contracts;

static class DictSpecs
{
    static bool ValidCapacity(int n) => n >= 8 && (n & (n - 1)) == 0;

    [Prove, NoAlloc]
    static bool DictInitialCapacity(int requested)
    {
        int capacity = DictStorage.InitialCapacity(requested);
        if (requested > 1 << 30)
            return capacity == 0;
        return ValidCapacity(capacity) && capacity >= requested
            && (capacity == 8 || capacity / 2 < requested);
    }

    [Prove, NoAlloc]
    static bool DictGrowth(int capacity)
    {
        Prove.Assume(ValidCapacity(capacity));
        int next = DictStorage.Grow(capacity);
        if (2L * capacity > int.MaxValue)
            return next == 0;
        return next == 2L * capacity && ValidCapacity(next) && capacity < next;
    }

    [Prove, NoAlloc]
    static bool DictBucket(uint hash, int capacity)
    {
        Prove.Assume(ValidCapacity(capacity));
        int slot = DictStorage.Bucket(hash, capacity);
        // In range, with the same low bits as the hash.
        return slot >= 0 && slot < capacity && ((hash ^ (uint)slot) & (uint)(capacity - 1)) == 0;
    }

    [Prove, NoAlloc]
    static bool DictRehash(uint hash, int capacity, int index, int bucket)
    {
        Prove.Assume(ValidCapacity(capacity) && capacity <= int.MaxValue / 2);
        // Rehash visits entries in ascending order. The destination bucket
        // is empty or points to one of the entries already visited.
        Prove.Assume(0 <= index && index < capacity && 0 <= bucket && bucket <= index);
        int before = DictStorage.Bucket(hash, capacity);
        int after = DictStorage.Bucket(hash, DictStorage.Grow(capacity));
        int prior = bucket;
        int next = DictStorage.Prepend(ref bucket, index);
        return after == before + (int)(hash & (uint)capacity)
            && DictStorage.Head(bucket) == index && next == prior - 1
            && next >= -1 && next < index;
    }

    [Prove, NoAlloc]
    static bool DictPrepend(int capacity, int index, int bucket)
    {
        Prove.Assume(ValidCapacity(capacity) && 0 <= index && index < capacity);
        Prove.Assume(0 <= bucket && bucket <= capacity && bucket != index + 1);
        int prior = bucket;
        int next = DictStorage.Prepend(ref bucket, index);
        return bucket == index + 1 && DictStorage.Head(bucket) == index
            && next == prior - 1 && next != index && next >= -1 && next < capacity;
    }

    [Prove, NoAlloc]
    static bool DictUnlink(int capacity, int index, int successor, bool atHead)
    {
        Prove.Assume(ValidCapacity(capacity) && 0 <= index && index < capacity);
        Prove.Assume(-1 <= successor && successor < capacity && successor != index);
        int link = atHead ? index + 1 : index;
        DictStorage.Unlink(ref link, atHead, successor);
        return atHead ? link == successor + 1 && DictStorage.Head(link) == successor
                      : link == successor;
    }

    [Prove, NoAlloc]
    static bool DictFreeList(int capacity, int index)
    {
        Prove.Assume(ValidCapacity(capacity) && -1 <= index && index < capacity);
        int encoded = DictStorage.FreeLink(index);
        return encoded < -1 && encoded == -3L - index && DictStorage.FreeLink(encoded) == index;
    }

    // Three colliding keys, with arbitrary distinct slot numbers. Delete
    // the middle key, reuse its slot at the head, then remove the new head.
    [Prove, NoAlloc]
    static bool DictCollisionChain(int a, int b, int c)
    {
        Prove.Assume(a >= 0 && a < 1 << 30 && b >= 0 && b < 1 << 30 && c >= 0 && c < 1 << 30);
        Prove.Assume(a != b && b != c && c != a);
        int bucket = 0;
        int nextA = DictStorage.Prepend(ref bucket, a);
        int nextB = DictStorage.Prepend(ref bucket, b);
        int nextC = DictStorage.Prepend(ref bucket, c);
        if (DictStorage.Head(bucket) != c || nextC != b || nextB != a || nextA != -1)
            return false;
        DictStorage.Unlink(ref nextC, false, nextB);
        if (DictStorage.Head(bucket) != c || nextC != a)
            return false;
        nextB = DictStorage.Prepend(ref bucket, b);
        if (DictStorage.Head(bucket) != b || nextB != c)
            return false;
        DictStorage.Unlink(ref bucket, true, nextB);
        return DictStorage.Head(bucket) == c && nextC == a && nextA == -1;
    }

    // Unlink writes a single bucket head or predecessor link. Every other
    // cell, including the rest of the chain, must retain its previous value.
    [Prove, NoAlloc]
    static bool DictUnlinkFrame(Span<int> links, int at, int other, int successor, bool head)
    {
        Prove.Assume(0 <= at && at < links.Length && 0 <= other && other < links.Length);
        Prove.Assume(-1 <= successor && successor < 1 << 30);
        int saved = links[other];
        DictStorage.Unlink(ref links[at], head, successor);
        return links[other] == (at == other ? successor + (head ? 1 : 0) : saved);
    }

    // A reused slot can precede a larger index. An acyclic chain has a
    // decreasing rank (distance to its end), independent of slot numbers.
    [Prove]
    static bool DictWalk(int[] links, int[] rank, int bucket)
    {
        Prove.Assume(links != null && rank != null && rank.Length == links.Length);
        Prove.Assume(0 <= bucket && bucket <= links.Length);
        Prove.Assume(Contract.ForAll(0, links.Length, k =>
            0 <= rank[k] && rank[k] < links.Length &&
            (links[k] == -1 || (0 <= links[k] && links[k] < links.Length && rank[links[k]] < rank[k]))));
        int i = DictStorage.Head(bucket);
        while (i >= 0)
        {
            Prove.Invariant(-1 <= i && i < links.Length);
            Prove.Decreases(i < 0 ? -1 : rank[i]);
            i = links[i];
        }
        return i == -1;
    }
}
