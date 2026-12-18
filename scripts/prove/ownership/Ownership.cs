// Proof inputs only. Run python3 scripts/prove/ownership/check.py.
// The markers stay here so the library and its clients need no new attributes.
using System;
using System.Collections.Generic;

[AttributeUsage(AttributeTargets.Method)]
sealed class CheckOwnershipAttribute : Attribute;

[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.ReturnValue)]
sealed class OwnedAttribute : Attribute;

[AttributeUsage(AttributeTargets.Parameter)]
sealed class OwnedElementsAttribute : Attribute;

[AttributeUsage(AttributeTargets.Parameter)]
sealed class BorrowedAttribute : Attribute;

[AttributeUsage(AttributeTargets.Parameter)]
sealed class BorrowedMutAttribute : Attribute;

[AttributeUsage(AttributeTargets.ReturnValue)]
sealed class BorrowedMutFromAttribute(params string[] sources) : Attribute
{
    public string[] Sources { get; } = sources;
}

static partial class Ownership
{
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

    static int OldAlias([Owned] byte[] buffer, bool send)
    {
        var saved = buffer;
        if (send)
            Transfer(buffer);
        return saved.Length;
    }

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
