#nullable enable
using System;
using System.IO;

static class Program
{
    // docs:turns
    sealed class Log
    {
        public readonly int[] Entries = new int[9];
        public int Started;
        public int Count;
    }

    static void TakeTurns(Log log)
    {
        int id = ++log.Started;
        for (int round = 0; round < 3; round++)
        {
            log.Entries[log.Count++] = id;
            Fiber.Yield();
        }
    }

    static void PrintTurns()
    {
        using var scope = Temporary.Open();
        var log = new Log();
        var worker = new Action<Log>(TakeTurns);
        Fiber.Spawn(log, worker);
        Fiber.Spawn(log, worker);
        Fiber.Spawn(log, worker);
        Fiber.Run();
        for (int i = 0; i < log.Count; i++)
            Console.Write(log.Entries[i]);
        Console.WriteLine();
    }
    // docs:end

    // docs:stages
    sealed class Stages
    {
        public readonly FiberChannel<int> Numbers = new(4);
        public readonly FiberChannel<int> Squares = new();
        public int Total;
    }

    static void Produce(Stages p)
    {
        for (int i = 1; i <= 100; i++) p.Numbers.Send(i);
        p.Numbers.Close();
    }

    static void Square(Stages p)
    {
        while (p.Numbers.Receive(out int n)) p.Squares.Send(n * n);
        p.Squares.Close();
    }

    static void Add(Stages p)
    {
        while (p.Squares.Receive(out int n)) p.Total += n;
    }
    // docs:end

    // docs:pipeline
    static int Pipeline()
    {
        using var scope = Temporary.Open();
        var p = new Stages();
        var produce = new Action<Stages>(Produce);
        var square = new Action<Stages>(Square);
        var add = new Action<Stages>(Add);
        Fiber.Spawn(p, produce);
        Fiber.Spawn(p, square);
        Fiber.Spawn(p, add);
        Fiber.Run();
        return p.Total;
    }
    // docs:end

    // docs:transfer
    sealed class Transfer(Pipe pipe)
    {
        public readonly Pipe Pipe = pipe;
        public int Total;
    }

    static void Write(Transfer job)
    {
        job.Pipe.Write("line number 1\n");
        job.Pipe.Write("line number 2\n");
        job.Pipe.Write("line number 3\n");
        job.Pipe.Close();
    }

    static void Read(Transfer job)
    {
        using var scope = Temporary.Open();
        var buffer = new byte[100];
        int n;
        while ((n = job.Pipe.Read(new Span<byte>(buffer))) > 0)
            job.Total += n;
    }
    // docs:end

    // docs:pipe
    static int SendLines(Arena work)
    {
        using var scope = Temporary.Open(work);
        var job = new Transfer(new Pipe(work, 16));
        var write = new Action<Transfer>(Write);
        var read = new Action<Transfer>(Read);
        Fiber.Spawn(job, write);
        Fiber.Spawn(job, read);
        Fiber.Run();
        return job.Total;
    }
    // docs:end

    // docs:streams
    static void WriteStream(Transfer job)
    {
        using var scope = Temporary.Open();
        using var output = job.Pipe.AsStream();
        for (int i = 0; i < 10; i++) output.Write("0123456789"u8);
    }

    static void ReadStream(Transfer job)
    {
        using var scope = Temporary.Open();
        using var input = job.Pipe.AsStream();
        using var copy = new MemoryStream();
        input.CopyTo(copy);
        job.Total = (int)copy.Length;
    }

    static int CopyBytes(Arena work)
    {
        using var scope = Temporary.Open(work);
        var job = new Transfer(new Pipe(work, 16));
        var write = new Action<Transfer>(WriteStream);
        var read = new Action<Transfer>(ReadStream);
        Fiber.Spawn(job, write);
        Fiber.Spawn(job, read);
        Fiber.Run();
        return job.Total;
    }
    // docs:end

#if REJECT
    static object? saved;

    static void BadMissing()
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(new Stages(), new Action<Stages>(Produce));
    }

    static void BadBranch(bool stop)
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(new Stages(), new Action<Stages>(Produce));
        if (stop) return;
        Fiber.Run();
    }

    static void BadGap(string name)
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(new Stages(), new Action<Stages>(Produce));
        Console.WriteLine(name);
        Fiber.Run();
    }

    static void BadYield()
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(new Log(), new Action<Log>(TakeTurns));
        Fiber.Yield();
        Fiber.Run();
    }

    static void BadAction(Action<Stages> worker)
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(new Stages(), worker);
        Fiber.Run();
    }

    static void BadOuter(Stages stages)
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(stages, new Action<Stages>(Produce));
        Fiber.Run();
    }

    static void BadArena(Arena work, Arena other)
    {
        using var scope = Temporary.Open(work);
        new Pipe(other, 16).Close();
    }

    static void BadSend(FiberChannel<string> channel, string name)
    {
        using var scope = Temporary.Open();
        channel.Send(name + "!");
    }

    static void BadPipe(Pipe pipe)
    {
        using var scope = Temporary.Open();
        saved = pipe.AsStream();
    }

    static void BadLog(Log log)
    {
        Fiber.Yield();
        saved = log.Entries;
    }

    static void SaveEntries()
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(new Log(), new Action<Log>(BadLog));
        Fiber.Run();
    }

    static void BadSave(Stages p) => saved = p;
    static void SaveParent()
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(new Stages(), new Action<Stages>(BadSave));
        Fiber.Run();
    }

    sealed class Box { public byte[]? Buffer; }

    static void BadBuffer(Box box)
    {
        using var scope = Temporary.Open();
        box.Buffer = new byte[8];
    }

    static void BadNested(Box box)
    {
        using var scope = Temporary.Open();
        saved = box;
    }

    static void PublishBorrowedState()
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(new Box(), new Action<Box>(BadNested));
        Fiber.Run();
    }

    static void BadBefore(Box box)
    {
        saved = box;
        using var scope = Temporary.Open();
        Console.WriteLine("before");
    }

    static void BadAfter(Box box)
    {
        { using var scope = Temporary.Open(); Console.WriteLine("after"); }
        saved = box;
    }

    static void BadPre()
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(new Box(), new Action<Box>(BadBefore));
        Fiber.Run();
    }

    static void BadPost()
    {
        using var scope = Temporary.Open();
        Fiber.Spawn(new Box(), new Action<Box>(BadAfter));
        Fiber.Run();
    }
#endif

    static int Main()
    {
        var work = Arena.Create(16384);
        if (Pipeline() != 338350 || SendLines(work) != 42 ||
            CopyBytes(work) != 100) return 1;
        PrintTurns();
        nuint used = work.Used;
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 100; i++)
        {
            PrintTurns();
            if (Pipeline() != 338350) return 2;
            if (SendLines(work) != 42) return 3;
            if (CopyBytes(work) != 100) return 4;
            if (work.Used != used || Fiber.Count != 0) return 5;
        }
        if (GC.GetTotalAllocatedBytes() != before) return 6;
        Console.WriteLine("channels passed");
        return 0;
    }
}
