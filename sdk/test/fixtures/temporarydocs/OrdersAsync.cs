using System;
using System.Collections.Generic;
using System.Threading.Tasks;

static class Program
{
    static async Task<int> CountAsync(int dish)
    {
        var order = new List<int> { dish };
        await Task.Yield();
        order.Add(dish);
        return order.Count;
    }

    static async Task Main()
    {
        var count = new Temporary.AsyncHandler(CountAsync);
        int total = 0;
        for (int dish = 7; dish <= 8; dish++)
            total += await count.RunAsync(dish);

        Console.WriteLine(total);
    }
}
