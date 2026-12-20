using System;
using System.Collections.Generic;

namespace OrderedCollectionsSample;

public static class Program
{
    public static int Main()
    {
        var heap = new PriorityQueue<int, int>();
        var set = new SortedSet<int>();
        var map = new SortedDictionary<int, int>();
        for (int i = 0; i < 101; i++)
        {
            int key = i * 47 % 101;
            heap.Enqueue(i, key);
            if (!set.Add(key) || set.Add(key)) return 1;
            map.Add(key, i);
        }
        int expected = 0;
        foreach (var item in map)
        {
            if (item.Key != expected++ || !heap.TryDequeue(out int n, out int priority) ||
                n != item.Value || priority != item.Key || !set.Remove(item.Key)) return 2;
        }
        if (expected != 101 || heap.Count != 0 || set.Count != 0) return 3;
        var list = new LinkedList<int>();
        var tail = list.AddLast(3);
        var head = list.AddFirst(1);
        var middle = list.AddBefore(tail, 2);
        if (middle.Previous != head || head.Next != middle || middle.Next != tail) return 4;
        list.Remove(middle);
        if (middle.List != null || tail.Previous != head || head.Next != tail) return 5;
        list.AddAfter(head, middle);
        int total = 0;
        foreach (int x in list) total = total * 10 + x;
        if (total != 123) return 6;
        set.UnionWith(new int[] { 1, 2, 3 });
        set.SymmetricExceptWith(new int[] { 1, 1, 4 });
        if (!set.SetEquals(new int[] { 4, 3, 2 })) return 7;
        var keys = map.Keys;
        map.Remove(0);
        if (keys.Count != 100 || keys.Contains(0)) return 8;
        Console.WriteLine("PASS ordered collections");
        return 0;
    }
}
