using System;
using System.IO.Pipelines;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using BytePipe = System.IO.Pipelines.Pipe;
#if NET11_0_OR_GREATER
using System.Diagnostics;
#endif

static class Program
{
#if NET11_0_OR_GREATER
    static long Now() => Stopwatch.GetTimestamp();
    static long Frequency => Stopwatch.Frequency;
    static T Wait<T>(ValueTask<T> task) => task.IsCompletedSuccessfully
        ? task.Result : task.AsTask().GetAwaiter().GetResult();
#else
    static long Now() => Clock.Monotonic;
    static long Frequency => 1_000_000_000;
    static T Wait<T>(ValueTask<T> task) => task.Result;
#endif

    [DllImport("libc")]
#if NET11_0_OR_GREATER
    static extern int usleep(uint microseconds);
#else
    static safe extern int usleep(uint microseconds);
#endif

    static void Produce(PipeWriter writer, int size, int count, int delayEvery)
    {
        for (int i = 0; i < count; i++)
        {
            if (delayEvery > 0 && i % delayEvery == 0) usleep(100);
            writer.GetSpan(size).Slice(0, size).Fill((byte)i);
            writer.Advance(size);
            var flush = Wait(writer.FlushAsync());
            if (flush.IsCompleted || flush.IsCanceled) throw new Exception("Early stop");
        }
        writer.Complete();
    }

    static Task Start(PipeWriter writer, int size, int count, int delayEvery)
    {
#if NET11_0_OR_GREATER
        return Task.Run(() => Produce(writer, size, count, delayEvery));
#else
        return Task.RunOnThread(() => Produce(writer, size, count, delayEvery));
#endif
    }

    static long Transfer(int size, int count, int pause, int resume, int delayEvery, int lanes)
    {
        var options = new PipeOptions(readerScheduler: PipeScheduler.Inline,
            writerScheduler: PipeScheduler.Inline, pauseWriterThreshold: pause,
            resumeWriterThreshold: resume, useSynchronizationContext: false);
        var pipes = new BytePipe[lanes];
        var workers = new Task[lanes];
        var received = new int[lanes];
        for (int i = 0; i < lanes; i++) pipes[i] = new BytePipe(options);

        var start = Now();
        for (int i = 0; i < lanes; i++)
            workers[i] = Start(pipes[i].Writer, size, count, delayEvery);

        // One owner reads all lanes in round-robin order. Each producer
        // flushes whole records, so a read can only end between records.
        int active = lanes;
        while (active > 0)
        {
            for (int i = 0; i < lanes; i++)
            {
                if (pipes[i] == null) continue;
                var reader = pipes[i].Reader;
                var read = Wait(reader.ReadAsync());
                int index = received[i], remaining = size;
                foreach (var block in read.Buffer)
                {
                    foreach (byte b in block.Span)
                    {
                        if (b != (byte)index) throw new Exception("Out of order");
                        if (--remaining == 0)
                        {
                            index++;
                            remaining = size;
                        }
                    }
                }
                if (remaining != size) throw new Exception("Partial record");
                received[i] = index;
                reader.AdvanceTo(read.Buffer.End);
                if (!read.IsCompleted) continue;
                if (index != count) throw new Exception("Wrong length");
                reader.Complete();
                pipes[i] = null;
                active--;
            }
        }
        foreach (var worker in workers) worker.GetAwaiter().GetResult();
        return Now() - start;
    }

    static void Measure(int size, int count, int pause, int resume, int delayEvery = 0, int lanes = 1)
    {
        int warmup = delayEvery == 1 ? 64 : 512;
        Transfer(size, warmup, pause, resume, delayEvery, lanes);
        for (int i = 0; i < 5; i++)
        {
            long ticks = Transfer(size, count, pause, resume, delayEvery, lanes);
            Console.WriteLine(size + " " + (count * lanes) + " " + ticks + " " +
                Frequency + " " + (warmup * lanes));
        }
    }

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case "handoff": Measure(64, 4096, 1, 1); break;
            case "buffered": Measure(4096, 8192, 65536, 32768); break;
            case "burst": Measure(64, 4096, 1, 1, delayEvery: 32); break;
            case "delayed": Measure(64, 1024, 1, 1, delayEvery: 1); break;
            case "contended": Measure(64, 2048, 1, 1, lanes: 4); break;
            default: throw new ArgumentException("Unknown benchmark");
        }
    }
}
