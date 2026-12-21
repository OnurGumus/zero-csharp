using System;
using System.Threading;
using System.Threading.Tasks;

static class Program
{
#if SAVE_FIELD
    static string saved;
#elif SAVE_BYTES
    static byte[] saved;
#endif
    static async Task<int> Copy(int id)
    {
        string line = await File.ReadAllTextAsync("order.txt");
        var fields = line.Trim(' ', '\t').Replace(';', ',').Split(',');
        var name = fields[0].ToUpperInvariant();
        await File.WriteAllTextAsync("ticket.txt", name);
        var count = fields[1].TrimStart().TrimEnd();
        await File.AppendAllTextAsync("ticket.txt", ": " + count);
        byte[] bytes = await File.ReadAllBytesAsync("ticket.txt");
#if SAVE_FIELD
        saved = fields[0];
#elif SAVE_BYTES
        saved = bytes;
#elif DROP_READ
        _ = File.ReadAllTextAsync("order.txt");
#elif DROP_WRITE
        _ = File.WriteAllBytesAsync("copy.txt", bytes);
#elif POLL
        if (File.AppendAllTextAsync("ticket.txt", count).GetAwaiter().IsCompleted)
            return 0;
#elif LATER
        var pending = File.WriteAllTextAsync("ticket.txt", name);
        await Task.Yield();
        await pending;
#elif COMPOSITE
        Console.WriteLine(name, (object[])null);
#endif
        await File.WriteAllBytesAsync("copy.txt", bytes);
        await Task.Yield();
        if (id == 0)
        {
            Console.WriteLine($"Ticket {id}: {name} x {count}");
            Console.WriteLine($"{1.5M:F1}");
        }
        return bytes.Length + fields[0].Substring(1).ToLower().Length;
    }

    static int Main()
    {
        File.WriteAllText("order.txt", "\tapple; 3 ");
        var handler = new Temporary.AsyncHandler(Copy);
        if (handler.RunAsync(0).Result != 12) return 1;
        long created = Temporary.AsyncHandler.ArenasCreated;
        long heap = GC.GetTotalAllocatedBytes();
        for (int i = 1; i <= 32; i++)
            if (handler.RunAsync(i).Result != 12) return 2;
#if MEASURE
        if (Temporary.AsyncHandler.ArenasCreated != created) return 3;
        if (GC.GetTotalAllocatedBytes() != heap) return 4;
#endif
        if (handler.Outstanding != 0 || handler.Completed != 33) return 5;
        if (File.ReadAllText("copy.txt") != "APPLE: 3") return 6;

        File.Delete("order.txt");
        var error = Catch.Run(() => { _ = handler.RunAsync(1).Result; });
        if (error == null || handler.Outstanding != 0 || handler.Completed != 34) return 7;
        File.WriteAllText("order.txt", "apple, 3");
        // Cancel while the worker may still be reading. The handler must
        // finish its writes before the caller can reuse the same arena.
        var source = new CancellationTokenSource();
        File.Delete("copy.txt");
        var pending = handler.RunAsync(1, source.Token);
        source.Cancel();
        var canceled = Catch.Run(() => { _ = pending.Result; });
        if (canceled is not OperationCanceledException || handler.Outstanding != 0) return 8;
        if (File.ReadAllText("copy.txt") != "APPLE: 3") return 9;
        return handler.RunAsync(1).Result == 12 ? 0 : 10;
    }
}
