using System;
using System.Threading.Tasks;

static class Program
{
    static async Task<int> SendOrder(int id)
    {
        string line = await File.ReadAllTextAsync("order.txt");
        string[] fields = line.Trim().Split(',');
        if (fields.Length != 2)
            return 0;

        string label = fields[0].ToUpper() + " x " + fields[1].Trim();
        await File.WriteAllTextAsync("ticket.txt", label);
        Console.WriteLine($"Sent order {id}: {label}");
        return 1;
    }

    static async Task Main()
    {
        File.WriteAllText("order.txt", "  apple, 3 ");
        var kitchen = new Temporary.AsyncHandler(SendOrder);
        if (await kitchen.RunAsync(7) == 0)
            Console.WriteLine("Expected an item and a quantity.");
    }
}
