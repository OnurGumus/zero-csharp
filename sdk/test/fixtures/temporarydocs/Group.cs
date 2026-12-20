using System;
using System.Threading;
using System.Threading.Tasks;

static class Program
{
    static async Task<int> CountPortion(int dish, CancellationToken token)
    {
        await Task.Yield();
        token.ThrowIfCancellationRequested();
        return 1;
    }

    static async Task<int> CountOrder(Temporary.Group group, int dish)
    {
        var first = group.Run(dish);
        var second = group.Run(dish);
        return await first + await second;
    }

    static async Task Main()
    {
        var count = new Temporary.AsyncHandler(CountOrder, CountPortion);
        int portions = await count.RunAsync(7);
        Console.WriteLine(portions);
    }
}
