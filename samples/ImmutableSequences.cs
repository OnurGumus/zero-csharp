#nullable enable annotations
using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace ImmutableSequencesSample;

public static class Program
{
    static bool Lists()
    {
        ImmutableList<int> original = [1, 2, 3];
        var more = original.InsertRange(1, new[] { 9, 8 }).Add(4);
        var part = more.Reverse(1, 3).GetRange(1, 3);
        if (part.Count != 3 || part.ItemRef(0) != 2 || part[2] != 9 ||
            original[1] != 2 || more[1] != 9) return false;

        var edits = more.ToBuilder();
        edits.RemoveRange(1, 2);
        var saved = edits.ToImmutable();
        edits[0] = 5;
        edits.Sort();
        if (saved.Count != 4 || saved[0] != 1 || edits[0] != 2 ||
            edits.BinarySearch(5) != 3 || more.Count != 6) return false;

        IImmutableList<int> list = saved;
        var changed = list.Replace(1, 3).Remove(3);
        int total = 0;
        foreach (int x in changed) total += x;
        var odds = saved.FindAll(x => x % 2 == 1);
        return total == 9 && odds.Count == 2 && odds[1] == 3 &&
            original.Remove(7) == original &&
            Catch.Run(() => original.RemoveAt(3)) is ArgumentOutOfRangeException &&
            Catch.Run(() => ((IList<int>)saved).Clear()) is NotSupportedException;
    }

    static bool Stacks()
    {
        ImmutableStack<int> stack = [1, 2, 3];
        var branch = stack.Push(4);
        if (branch.Pop(out int top) != stack || top != 4 ||
            stack.PeekRef() != 3) return false;
        IImmutableStack<int> history = stack;
        var earlier = history.Pop(out int current);
        int order = 0;
        foreach (int x in stack) order = 10 * order + x;
        return current == 3 && earlier.Peek() == 2 && order == 321 &&
            Catch.Run(() => stack.Clear().Pop()) is InvalidOperationException;
    }

    static bool Queues()
    {
        ImmutableQueue<int> queue = [1, 2];
        var waiting = queue.Enqueue(3).Enqueue(4);
        IImmutableQueue<int> first = waiting;
        var rest = first.Dequeue(out int served).Dequeue().Enqueue(5);
        int order = 0;
        foreach (int x in rest) order = 10 * order + x;
        return served == 1 && order == 345 && waiting.PeekRef() == 1 &&
            queue.Dequeue().Peek() == 2 &&
            Catch.Run(() => queue.Clear().Peek()) is InvalidOperationException;
    }

    static bool Lifetime()
    {
        var builder = ImmutableList.CreateBuilder<int>();
        var queue = ImmutableQueue.Create(1).Enqueue(2).Enqueue(3);
        var arena = Arena.Create(1024);
        int sum = 0;
        // SAFETY: only integers leave the scope. Both the builder and the
        // queue must keep their own storage after the first read here.
        unsafe
        {
            using (arena.OpenObjectScope())
            {
                // An empty builder would otherwise adopt the entire tree.
                builder.AddRange(queue.ToImmutableList());
                sum = queue.Dequeue().Peek();
            }
            arena.Destroy();
        }
        var saved = builder.ToImmutable();
        builder.Clear();
        return sum == 2 && saved[2] == 3 && queue.Dequeue().Peek() == 2;
    }

    public static int Main()
    {
        if (!Lifetime()) return 1;
        if (!Lists()) return 2;
        if (!Stacks()) return 3;
        if (!Queues()) return 4;
        Console.WriteLine("PASS immutable sequences");
        return 0;
    }
}
