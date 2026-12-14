using System;
using System.IO.Pipelines;
using System.Threading.Tasks;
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

    static void Produce(PipeWriter writer, int size, int count)
    {
        for (int i = 0; i < count; i++)
        {
            writer.GetSpan(size).Slice(0, size).Fill((byte)i);
            writer.Advance(size);
            var flush = Wait(writer.FlushAsync());
            if (flush.IsCompleted || flush.IsCanceled) throw new Exception("Early stop");
        }
        writer.Complete();
    }

    static long Transfer(int size, int count, int pause, int resume)
    {
        var pipe = new System.IO.Pipelines.Pipe(new PipeOptions(
            readerScheduler: PipeScheduler.Inline, writerScheduler: PipeScheduler.Inline,
            pauseWriterThreshold: pause, resumeWriterThreshold: resume,
            useSynchronizationContext: false));
        var start = Now();
#if NET11_0_OR_GREATER
        var worker = Task.Run(() => Produce(pipe.Writer, size, count));
#else
        var worker = Task.RunOnThread(() => Produce(pipe.Writer, size, count));
#endif
        int received = 0;
        int remaining = size;
        while (true)
        {
            var read = Wait(pipe.Reader.ReadAsync());
            foreach (var block in read.Buffer)
            {
                foreach (byte b in block.Span)
                {
                    if (b != (byte)received) throw new Exception("Out of order");
                    if (--remaining == 0)
                    {
                        received++;
                        remaining = size;
                    }
                }
            }
            pipe.Reader.AdvanceTo(read.Buffer.End);
            if (read.IsCompleted) break;
        }
        pipe.Reader.Complete();
        worker.GetAwaiter().GetResult();
        if (received != count || remaining != size) throw new Exception("Wrong length");
        return Now() - start;
    }

    static void Measure(int size, int count, int pause, int resume)
    {
        Transfer(size, 512, pause, resume);
        for (int i = 0; i < 5; i++)
        {
            long ticks = Transfer(size, count, pause, resume);
            Console.WriteLine(size + " " + count + " " + ticks + " " + Frequency);
        }
    }

    public static void Main()
    {
        Measure(64, 4096, 1, 1);
        Measure(4096, 8192, 65536, 32768);
    }
}
