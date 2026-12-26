#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

static class Program
{
#if SAVE_FIELD
    static string? saved;
#elif SAVE_BYTES || SAVE_BUFFER
    static byte[]? saved;
#endif
    static async Task<int> Copy(int id)
    {
#if SAVE_BUFFER
        saved = new byte[id];
#endif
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
        Console.WriteLine(name, (object[])null!);
#endif
        await File.WriteAllBytesAsync("copy.txt", bytes);
        await Task.Yield();
        if (id == 0)
        {
            Console.WriteLine($"Ticket {id}: {name} x {count}");
            Console.WriteLine($"{1.5M:F1}");
            Console.WriteLine(42L);
        }
        return bytes.Length + fields[0].Substring(1).ToLower().Length;
    }

#if FILE_OOM || FILE_OOM_RAW_JOB
    static async Task<int> Write(int id)
    {
        if (id == 0) return 0;
        await File.WriteAllTextAsync("join.txt", " apple ".Trim());
        return id;
    }
#endif

    // docs:save
    static async Task<int> Save(int size)
    {
        byte[] data = new byte[size];
        await File.WriteAllBytesAsync("big.tmp", data);
        byte[] back = await File.ReadAllBytesAsync("big.tmp");
        return back.Length;
    }
    // docs:end

    // docs:show
    enum ReadStatus { Shown, Missing, Failed }

    static async Task<int> Show(int id)
    {
        string path = id == 0 ? "note.txt" : "other.txt";
        string text = await File.ReadAllTextAsync(path);
        Console.WriteLine(text);
        return text.Length;
    }

    static Exception? Attempt(int id) => Catch.Run(() =>
    {
        var reader = new Temporary.AsyncHandler(
            new Func<int, Task<int>>(Show));
        _ = reader.RunAsync(id).Result;
    });

    static ReadStatus TryShow(int id)
    {
        using var scope = Temporary.Open();
        var error = Attempt(id);
        if (error == null) return ReadStatus.Shown;
        if (error is FileNotFoundException) return ReadStatus.Missing;
        return ReadStatus.Failed;
    }
    // docs:end

    static int Main()
    {
#if FILE_OOM || FILE_OOM_RAW_JOB
        var writer = new Temporary.AsyncHandler(Write);
        File.WriteAllText("join.txt", "old");
        var waiting = writer.RunAsync(7);
        if (waiting.IsCompleted || writer.Outstanding != 1) return 11;
        var failure = Catch.Run(() => { _ = waiting.Result; });
        if (failure is not OutOfMemoryException || writer.Outstanding != 0 ||
            writer.LiveCapacity != 0 || writer.Completed != 1) return 12;
        if (File.ReadAllText("join.txt") != "apple") return 13;
        return writer.RunAsync(0).Result == 0 ? 0 : 14;
#else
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
        if (handler.RunAsync(1).Result != 12) return 10;

        var writer = new Temporary.AsyncHandler(Save);
        if (writer.RunAsync(0).Result != 0) return 15;
        File.WriteAllText("note.txt", "hello");
        if (TryShow(0) != ReadStatus.Shown) return 16;
        File.Delete("note.txt");
        if (TryShow(0) != ReadStatus.Missing) return 17;
        const int size = 65_537;
        if (writer.RunAsync(size).Result != size) return 18;
        heap = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 32; i++)
        {
            if (writer.RunAsync(size).Result != size) return 19;
            if (TryShow(0) != ReadStatus.Missing) return 20;
        }
#if MEASURE
        if (GC.GetTotalAllocatedBytes() != heap) return 21;
#endif
        if (writer.Outstanding != 0 || writer.LiveCapacity != 0 ||
            writer.Completed != 34) return 22;
        File.Delete("big.tmp");
        return 0;
#endif
    }
}
