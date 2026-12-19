// Run python3 scripts/prove/ownership/check.py. Negative cases are proof inputs only.
using System;
using System.Collections.Generic;

static partial class Ownership
{
    [CheckOwnership]
    static int EmptyOrder()
    {
        // docs:empty
        var kitchen = new Queue<List<string>>();
        var order = new List<string> { "Soup", "Bread" };
        kitchen.Enqueue(order);
        order.Clear();
        return kitchen.Dequeue().Count;
        // docs:end
    }

    // docs:count
    static int CountItems([Borrowed] List<string> order) => order.Count;
    // docs:end

    static int BadCount([Borrowed] List<string> order)
    {
        int count = order.Count;
        order.Clear();
        return count;
    }

    // docs:send
    static void Send([BorrowedMut] Queue<List<string>> kitchen,
                     [Owned] List<string> order)
    {
        kitchen.Enqueue(order);
    }
    // docs:end

    [CheckOwnership]
    static int ClearAfterSend()
    {
        var kitchen = new Queue<List<string>>();
        var order = new List<string> { "Soup", "Bread" };
        var onScreen = order;
        Send(kitchen, order);
        onScreen.Clear();
        return kitchen.Dequeue().Count;
    }

    // docs:two-orders
    [CheckOwnership]
    static int FirstOrderSize()
    {
        var kitchen = new Queue<List<string>>();
        var first = new List<string> { "Soup", "Bread" };
        Send(kitchen, first);

        var second = new List<string> { "Tea" };
        Send(kitchen, second);
        return kitchen.Dequeue().Count;
    }
    // docs:end

    // docs:late
    [NoEscape, CheckOwnership]
    static int LateCount(Arena lunch)
    {
        List<string> order;
        unsafe
        {
            using var scope = lunch.OpenObjectScope();
            order = new List<string> { "Soup", "Bread" };
        }
        return CountItems(order);
    }
    // docs:end

    // docs:early
    [NoEscape, CheckOwnership]
    static int CountBeforeClosing(Arena lunch)
    {
        unsafe
        {
            // SAFETY: only the integer leaves the scope.
            using var scope = lunch.OpenObjectScope();
            var order = new List<string> { "Soup", "Bread" };
            return CountItems(order);
        }
    }
    // docs:end

    [return: Owned]
    static byte[] FinishLine([Owned] byte[] line)
    {
        if (line.Length > 0) line[line.Length - 1] = 10;
        return line;
    }

    static bool HasNewline([Borrowed] byte[] line)
        => line.Length > 0 && line[line.Length - 1] == 10;

    [NoEscape, CheckOwnership]
    static bool CheckLine(Arena arena, byte ch)
    {
        unsafe
        {
            // SAFETY: only a bool leaves the scope.
            using var scope = arena.OpenObjectScope();
            var draft = new byte[] { ch, 0 };
            var ready = FinishLine(draft);
            return HasNewline(ready);
        }
    }

    [NoEscape, CheckOwnership]
    static bool OldDraft(Arena arena, byte ch)
    {
        unsafe
        {
            using var scope = arena.OpenObjectScope();
            var draft = new byte[] { ch, 0 };
            var ready = FinishLine(draft);
            return HasNewline(draft);
        }
    }

    [NoEscape, CheckOwnership]
    static bool ExpiredLine(Arena arena, byte ch)
    {
        byte[] ready;
        unsafe
        {
            using var scope = arena.OpenObjectScope();
            var draft = new byte[] { ch, 0 };
            ready = FinishLine(draft);
        }   // The arena can reuse the bytes here.
        return HasNewline(ready);
    }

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
