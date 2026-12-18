// Run python3 scripts/prove/ownership/check.py. Negative cases are proof inputs only.
using System;
using System.Collections.Generic;

static partial class Ownership
{
    // docs:transfer
    // Only a queue of independent buffers can give back exclusive ownership.
    [return: Owned]
    static byte[] Take([BorrowedMut, OwnedElements] Queue<byte[]> pending)
        => pending.Dequeue();

    [return: Owned]
    static byte[] Transfer([Owned] byte[] buffer)
    {
        var pending = new Queue<byte[]>();
        pending.Enqueue(buffer);
        return Take(pending);
    }
    // docs:end

    // docs:alias
    static int OldAlias([Owned] byte[] buffer, bool send)
    {
        var saved = buffer;
        if (send)
            Transfer(buffer);
        return saved.Length;
    }
    // docs:end

    static int OldPeek([Owned] byte[] buffer)
    {
        var pending = new Queue<byte[]>();
        pending.Enqueue(buffer);
        var saved = pending.Peek();
        Take(pending);
        return saved.Length;
    }

    // Both writes address data[3]. The parent may resume after the last
    // child access. A subsequent access through the child is invalid.
    [return: BorrowedMutFrom(nameof(parent))]
    static Span<int> Middle([BorrowedMut] Span<int> parent)
        => parent.Slice(1, 2);

    static int ResumeParent([BorrowedMut] Span<int> data)
    {
        if (data.Length < 6) return 0;
        var parent = data.Slice(2, 4);
        var child = Middle(parent);
        child[0] = 7;
        return parent[1];
    }

    static int ExpiredChild([BorrowedMut] Span<int> data)
    {
        if (data.Length < 6) return 0;
        var parent = data.Slice(2, 4);
        var child = Middle(parent);
        parent[1] = 7;
        return child[0];
    }

    [return: BorrowedFrom(nameof(buffer))]
    static byte[] View([Borrowed] byte[] buffer) => buffer;

    [return: BorrowedFrom(nameof(left))]
    static byte[] WrongSource([Borrowed] byte[] left, [Borrowed] byte[] right)
        => right;

    static int ReadCount([Borrowed] List<int> items) => items.Count;

    static void WriteThroughReader([Borrowed] List<int> items) => items.Add(3);

    [NoEscape, CheckOwnership]
    static int KeepValue(Arena arena)
    {
        unsafe
        {
            // SAFETY: only the integer leaves the scope.
            using var scope = arena.OpenObjectScope();
            var items = new List<int>(1) { 1 };
            items.Add(2);
            return ReadCount(items);
        }
    }

    [NoEscape, CheckOwnership]
    static int ExpiredList(Arena arena)
    {
        List<int> items;
        unsafe
        {
            using var scope = arena.OpenObjectScope();
            items = new List<int>(1) { 1 };
            items.Add(2);
        }
        return ReadCount(items);
    }
}
