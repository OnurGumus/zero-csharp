// Opt in with --collections when testing DotNetProve's Zero collection model.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

static partial class Ownership
{
    [NoEscape, CheckOwnership]
    static int GrowOutside(Arena arena)
    {
        var items = new List<int>(1) { 1 };
        // SAFETY: replacement storage belongs to the outer list.
        unsafe { using (arena.OpenObjectScope()) items.Add(2); }
        return CollectionsMarshal.AsSpan(items)[1];
    }

    static int OldStorage([Owned] List<int> items, bool grow)
    {
        var alias = items;
        var view = CollectionsMarshal.AsSpan(items);
        if (grow) alias.Add(2);
        return view.Length;
    }

    static int ArraySlice([Owned] int[] data)
    {
        if (data.Length < 6) return 0;
        var parent = data.AsSpan(2, 4);
        var child = Middle(parent);
        child[0] = 7;
        return parent[1];
    }

    static int OldSlice([Owned] int[] data)
    {
        if (data.Length < 6) return 0;
        var parent = data.AsSpan(2, 4);
        var child = Middle(parent);
        parent[1] = 7;
        return child[0];
    }

    [NoEscape, CheckOwnership]
    static int LocalBuffer(Arena arena)
    {
        unsafe
        {
            // SAFETY: the buffer and the queue both die with the scope.
            using var scope = arena.OpenObjectScope();
            return Transfer(new byte[4]).Length;
        }
    }

    [NoEscape, CheckOwnership]
    static int ExpiredBuffer(Arena arena)
    {
        byte[] data;
        unsafe
        {
            using var scope = arena.OpenObjectScope();
            data = Transfer(new byte[4]);
        }
        return data.Length;
    }

    [NoEscape, CheckOwnership]
    static void PublishBuffer(Arena arena)
    {
        var queue = new Queue<byte[]>();
        unsafe
        {
            using var scope = arena.OpenObjectScope();
            queue.Enqueue(new byte[4]);
        }
    }
}
