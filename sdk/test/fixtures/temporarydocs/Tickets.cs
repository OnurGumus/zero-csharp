using System;
using System.Collections.Generic;

static class Program
{
    static int CountItems([Borrowed] List<string> order) => order.Count;

    static void Send([BorrowedMut] Queue<List<string>> kitchen,
                     [Owned] List<string> order)
    {
        kitchen.Enqueue(order);
    }

    static void TakeOrders([BorrowedMut] Queue<List<string>> kitchen)
    {
        var first = new List<string> { "Soup", "Bread" };
        Send(kitchen, first);

        var second = new List<string> { "Tea" };
        Send(kitchen, second);
    }

    static void Main()
    {
        var kitchen = new Queue<List<string>>();
        TakeOrders(kitchen);
        int total = 0;
        while (kitchen.Count > 0)
        {
            var ticket = kitchen.Dequeue();
            total += CountItems(ticket);
            Console.WriteLine("Ticket [" + string.Join(", ", ticket) + "]");
        }
        Console.WriteLine($"Dishes served: {total}");
    }
}
