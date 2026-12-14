using System;
using System.Buffers;
using System.IO;
using System.IO.Pipelines;
using System.Threading;
using System.Threading.Tasks;

static class Program
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
    }

    sealed class Block : ReadOnlySequenceSegment<byte>
    {
        internal Block(byte[] data) => Memory = data;
        internal Block Add(byte[] bytes)
        {
            var next = new Block(bytes) { RunningIndex = RunningIndex + Memory.Length };
            Next = next;
            return next;
        }
    }

    static void Sequences()
    {
        var head = new Block("!ab"u8.ToArray());
        var tail = head.Add(Array.Empty<byte>()).Add("c,d!"u8.ToArray());
        var seq = new ReadOnlySequence<byte>(head, 1, tail, 3);
        Check(seq.Length == 5 && !seq.IsSingleSegment && seq.FirstSpan.SequenceEqual("ab"u8), "first");
        var scan = new SequenceReader<byte>(seq);
        Check(scan.TryReadTo(out ReadOnlySequence<byte> field, (byte)',') &&
            field.ToArray().AsSpan().SequenceEqual("abc"u8), "across empty segment");
        Check(scan.TryRead(out var last) && last == 'd' && scan.End, "last");
        scan.Rewind(3);
        Check(!scan.TryReadTo(out field, (byte)'!') && scan.Consumed == 2, "failed scan");
        Check(seq.Slice(scan.Position, 2).FirstSpan.SequenceEqual("c,"u8), "slice");
        scan.Rewind(2);
        Check(!scan.TryReadTo(out field, "bc,dx"u8) && scan.Consumed == 0, "partial delimiter");
        Check(scan.TryReadTo(out field, "bc,"u8) && field.FirstSpan.SequenceEqual("a"u8) &&
            scan.IsNext("d"u8, true) && scan.End, "split delimiter");
        scan.Rewind(5);
        Check(scan.TryPeek(3, out var comma) && comma == ',' &&
            scan.TryReadExact(3, out field) && field.Length == 3, "peek and exact");
        var contiguous = new ReadOnlySequence<byte>("01234"u8.ToArray(), 1, 3);
        Check(contiguous.Slice(1, 2).FirstSpan.SequenceEqual("23"u8), "array slice");
    }

    static async Task Flow()
    {
        var pipe = new System.IO.Pipelines.Pipe(new PipeOptions(pauseWriterThreshold: 4,
            resumeWriterThreshold: 2, minimumSegmentSize: 4));
        var read = pipe.Reader.ReadAsync();
        pipe.Writer.Write("abcd"u8);
        Check(!read.IsCompleted && pipe.Writer.UnflushedBytes == 4, "publication");
        var flush = pipe.Writer.FlushAsync();
        var data = (await read).Buffer;
        Check(!flush.IsCompleted, "pause");
        pipe.Reader.AdvanceTo(data.GetPosition(1), data.End);
        Check(!(await flush).IsCompleted && !pipe.Reader.TryRead(out _), "examined");
        pipe.Writer.GetMemory(8192).Span[0] = (byte)'e';
        pipe.Writer.Advance(1);
        await pipe.Writer.FlushAsync();
        data = (await pipe.Reader.ReadAsync()).Buffer;
        Check(!data.IsSingleSegment && data.ToArray().AsSpan().SequenceEqual("bcde"u8), "retain");
        pipe.Writer.Write("fg"u8);
        pipe.Writer.Complete();
        pipe.Reader.AdvanceTo(data.End);
        var final = await pipe.Reader.ReadAsync();
        Check(final.IsCompleted && final.Buffer.FirstSpan.SequenceEqual("fg"u8), "final snapshot");
        pipe.Reader.AdvanceTo(final.Buffer.End);
        pipe.Reader.Complete();
    }

    sealed class Pool : MemoryPool<byte>
    {
        public int Rents, Returns;
        public override int MaxBufferSize => 4096;
        public override IMemoryOwner<byte> Rent(int minBufferSize = -1)
        {
            Rents++;
            return new BlockOwner(this, minBufferSize);
        }
        protected override void Dispose(bool disposing) { }

        sealed class BlockOwner(Pool pool, int size) : IMemoryOwner<byte>
        {
            readonly byte[] _bytes = new byte[size];
            public Memory<byte> Memory => _bytes;
            public void Dispose()
            {
                pool.Returns++;
                _bytes.AsSpan().Fill(255);
            }
        }
    }

    sealed class Scheduler : PipeScheduler
    {
        public int Calls;
        public override void Schedule(Action<object> action, object state)
        {
            Calls++;
            action(state);
        }
    }

    static async Task Ownership()
    {
        using var pool = new Pool();
        var scheduler = new Scheduler();
        var pipe = new System.IO.Pipelines.Pipe(new PipeOptions(pool: pool,
            readerScheduler: scheduler, minimumSegmentSize: 64));
        var read = pipe.Reader.ReadAsync();
        await pipe.Writer.WriteAsync("a"u8.ToArray());
        var result = await read;
        var reservation = pipe.Writer.GetMemory(1);
        pipe.Reader.AdvanceTo(result.Buffer.End);
        Check(pool.Rents > pool.Returns, "outstanding reservation");
        reservation.Span[0] = (byte)'b';
        pipe.Writer.Advance(1);
        await pipe.Writer.FlushAsync();
        result = await pipe.Reader.ReadAsync();
        Check(result.Buffer.FirstSpan.SequenceEqual("b"u8), "reservation preserved");
        pipe.Reader.AdvanceTo(result.Buffer.End);
        pipe.Writer.Complete();
        pipe.Reader.Complete();
        Check(pool.Rents > 0 && pool.Rents == pool.Returns, "all rented blocks returned");
#if !NET11_0_OR_GREATER
        Check(scheduler.Calls > 0, "custom scheduler");
#endif
    }

    static async Task Adapters()
    {
        var pipe = new System.IO.Pipelines.Pipe(new PipeOptions(
            pauseWriterThreshold: 2, resumeWriterThreshold: 1));
        var next = pipe.Reader.ReadAtLeastAsync(5);
        await pipe.Writer.WriteAsync("ab"u8.ToArray());
        Check(!next.IsCompleted, "wait beyond pressure threshold");
        var flushing = pipe.Writer.WriteAsync("cde"u8.ToArray());
        var data = (await next).Buffer;
        Check(data.ToArray().AsSpan().SequenceEqual("abcde"u8), "read at least");
        pipe.Reader.AdvanceTo(data.End);
        await flushing;
        pipe.Writer.Complete();
        Check((await pipe.Reader.ReadAtLeastAsync(1)).IsCompleted, "short eof");
        pipe.Reader.Complete();
        pipe.Reset();
        using (var output = pipe.Writer.AsStream(leaveOpen: true))
            output.Write("x"u8);
        pipe.Writer.Complete();
        using (var input = pipe.Reader.AsStream())
            Check(input.ReadByte() == 'x' && input.ReadByte() == -1, "stream views");

        var destination = new System.IO.Pipelines.Pipe();
        var source = PipeReader.Create(new ReadOnlySequence<byte>("copy"u8.ToArray()));
        await source.CopyToAsync(destination.Writer);
        source.Complete();
        using var memory = new MemoryStream(" stream"u8.ToArray());
        await memory.CopyToAsync(destination.Writer);
        destination.Writer.Complete();
        using var result = new MemoryStream();
        await destination.Reader.CopyToAsync(result);
        Check(result.ToArray().AsSpan().SequenceEqual("copy stream"u8), "three copy paths");
        destination.Reader.Complete();
    }

    static async Task Cancellation()
    {
        var pipe = new System.IO.Pipelines.Pipe(new PipeOptions(pauseWriterThreshold: 2, resumeWriterThreshold: 1));
        var read = pipe.Reader.ReadAsync();
        pipe.Reader.CancelPendingRead();
        var canceled = await read;
        Check(canceled.IsCanceled, "read canceled");
        pipe.Reader.AdvanceTo(canceled.Buffer.Start);
        using var source = new CancellationTokenSource();
        var pending = pipe.Reader.ReadAsync(source.Token).AsTask();
        source.Cancel();
        await ((Task)pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
#if NET11_0_OR_GREATER
        // .NET's AsTask can fault with OperationCanceledException.
        Check(pending.IsCanceled || pending.Exception?.InnerException is OperationCanceledException, "token");
#else
        Check(pending.IsCanceled, "token");
#endif
        var writing = pipe.Writer.WriteAsync("ab"u8.ToArray());
        pipe.Writer.CancelPendingFlush();
        Check((await writing).IsCanceled, "flush canceled");
        var result = await pipe.Reader.ReadAsync();
        Check(result.Buffer.Length == 2, "canceled flush published bytes");
        pipe.Reader.AdvanceTo(result.Buffer.End);
        pipe.Reader.Complete();
        Check((await pipe.Writer.FlushAsync()).IsCompleted, "reader completed");
        pipe.Writer.Complete();
    }

    sealed class SlowStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            await Task.Delay(10000, token);
            return 0;
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        {
            await Task.Delay(10000, token);
        }
    }

    sealed class DelayedFlush : MemoryStream
    {
        internal readonly TaskCompletionSource Gate = new();
        public override Task FlushAsync(CancellationToken token) => Gate.Task;
    }

    static async Task FlushCompletion()
    {
        using var stream = new DelayedFlush();
        var writer = PipeWriter.Create(stream);
        writer.Write("end"u8);
        var completing = writer.CompleteAsync();
        Check(!completing.IsCompleted && stream.Length == 3, "wait for underlying flush");
        stream.Gate.SetResult();
        await completing;
        Check(!stream.CanWrite, "dispose after flush");
    }

    static async Task PendingStreamOperations()
    {
        using var stream = new SlowStream();
        var reader = PipeReader.Create(stream, new StreamPipeReaderOptions(leaveOpen: true));
        var read = reader.ReadAsync();
        Check(!read.IsCompleted, "stream read pending");
        reader.CancelPendingRead();
        var result = await read;
        Check(result.IsCanceled, "stream read interrupted");
        reader.AdvanceTo(result.Buffer.Start);
        reader.Complete();
        var writer = PipeWriter.Create(stream, new StreamPipeWriterOptions(leaveOpen: true));
        writer.Write("data"u8);
        var flush = writer.FlushAsync();
        Check(!flush.IsCompleted, "stream flush pending");
        writer.CancelPendingFlush();
        Check((await flush).IsCanceled, "stream flush interrupted");
        writer.Complete(new IOException("abandoned"));
    }

    static async Task Streams()
    {
        using var stream = new MemoryStream();
        var writer = PipeWriter.Create(stream, new StreamPipeWriterOptions(leaveOpen: true));
        writer.Write("alpha"u8);
        Check(stream.Length == 0, "before flush");
        await writer.FlushAsync();
        writer.Write("beta"u8);
        await writer.CompleteAsync();
        stream.Position = 0;
        var reader = PipeReader.Create(stream, new StreamPipeReaderOptions(leaveOpen: true));
        var result = await reader.ReadAsync();
        Check(result.Buffer.FirstSpan.SequenceEqual("alphabeta"u8), "stream");
        reader.AdvanceTo(result.Buffer.GetPosition(5));
        result = await reader.ReadAsync();
        Check(result.Buffer.FirstSpan.SequenceEqual("beta"u8), "suffix");
        reader.AdvanceTo(result.Buffer.End);
        result = await reader.ReadAsync();
        Check(result.IsCompleted && result.Buffer.IsEmpty, "eof");
        reader.AdvanceTo(result.Buffer.End);
        reader.Complete();
        Check(stream.CanRead, "leaveOpen");
    }

#if !NET11_0_OR_GREATER
    [ThreadStatic] static bool t_caller;

    static void Produce(PipeWriter writer, int count)
    {
        Check(!t_caller, "producer on worker");
        for (int i = 0; i < count; i++)
        {
            writer.GetSpan(1)[0] = (byte)i;
            writer.Advance(1);
            var result = writer.FlushAsync().Result;
            Check(!result.IsCanceled && !result.IsCompleted, "worker flush");
        }
        writer.Complete();
    }

    static int Consume(PipeReader reader)
    {
        Check(!t_caller, "consumer on worker");
        int next = 0;
        while (true)
        {
            var read = reader.ReadAsync().Result;
            foreach (var memory in read.Buffer)
                foreach (byte b in memory.Span) Check(b == (byte)next++, "worker bytes");
            reader.AdvanceTo(read.Buffer.End);
            if (read.IsCompleted) break;
        }
        reader.Complete();
        return next;
    }

    static async Task CrossThread()
    {
        t_caller = true;
        using var pool = new Pool();
        var pipe = new System.IO.Pipelines.Pipe(new PipeOptions(pool: pool,
            pauseWriterThreshold: 16, resumeWriterThreshold: 8, minimumSegmentSize: 8));
        const int count = 4096;
        var input = pipe.Reader;
        var output = pipe.Writer;
        var notified = new TaskCompletionSource();
        input.OnWriterCompleted((error, state) =>
        {
            Check(t_caller && error == null, "completion on subscriber");
            notified.SetResult();
        }, null);
        var pending = input.ReadAsync();
        var worker = Task.RunOnThread(() => Produce(output, count));
        int next = 0;
        while (true)
        {
            var read = await pending;
            Check(t_caller, "read resumed on owner");
            var data = read.Buffer;
            // Hold a snapshot while the worker publishes subsequent bytes.
            if (next == 0) await Task.Yield();
            foreach (var memory in data)
                foreach (byte b in memory.Span) Check(b == (byte)next++, "caller bytes");
            input.AdvanceTo(data.End);
            if (read.IsCompleted) break;
            pending = input.ReadAsync();
        }
        input.Complete();
        await worker;
        await notified.Task;
        Check(next == count && pool.Rents == pool.Returns, "producer completion");

        pipe.Reset();
        var received = Task.RunOnThread(() => Consume(input));
        for (int i = 0; i < count; i++)
        {
            output.GetSpan(1)[0] = (byte)i;
            output.Advance(1);
            var flush = await output.FlushAsync();
            Check(t_caller && !flush.IsCompleted && !flush.IsCanceled, "flush resumed on owner");
        }
        output.Complete();
        Check(await received == count && pool.Rents == pool.Returns, "consumer completion");
        t_caller = false;
    }

    // Reusable pipe notifications and one-shot sources share one inbox.
    // Several workers post to it while the owner is repeatedly going
    // from an empty queue to sleep and back.
    static async Task InboxBatches()
    {
        const int producers = 4, rounds = 512;
        var sources = new ThreadCompletionSource<int>[producers * rounds];
        for (int i = 0; i < sources.Length; i++)
            sources[i] = new ThreadCompletionSource<int>();

        var jobs = new Task[producers];
        var pipes = new System.IO.Pipelines.Pipe[producers];
        for (int i = 0; i < producers; i++)
        {
            int id = i;
            var pipe = new System.IO.Pipelines.Pipe(new PipeOptions(
                pauseWriterThreshold: 1, resumeWriterThreshold: 1));
            pipes[i] = pipe;
            jobs[i] = Task.RunOnThread(() =>
            {
                for (int j = 0; j < rounds; j++)
                {
                    int index = j * producers + id;
                    if (id == 0 && j % 64 == 0) Fiber.Sleep(1);
                    sources[index].SetResult(index);
                    pipe.Writer.GetSpan(1)[0] = (byte)index;
                    pipe.Writer.Advance(1);
                    Check(!pipe.Writer.FlushAsync().Result.IsCompleted, "batch flush");
                }
                pipe.Writer.Complete();
            });
        }
        var timer = Task.Delay(1);
        var other = Task.RunOnThread(() => 42);
        for (int i = 0; i < sources.Length; i++)
        {
            var reader = pipes[i % producers].Reader;
            var read = await reader.ReadAsync();
            Check(read.Buffer.Length == 1 && read.Buffer.FirstSpan[0] == (byte)i, "batch byte");
            Check(await sources[i].Task == i && !sources[i].TrySetResult(-1), "batch delivery");
            reader.AdvanceTo(read.Buffer.End);
        }
        await timer;
        Check(await other == 42, "unrelated worker completion");
        await Task.WhenAll(jobs);
        for (int i = 0; i < producers; i++) pipes[i].Reader.Complete();
    }

    static async Task HeldSnapshot()
    {
        using var pool = new Pool();
        var pipe = new System.IO.Pipelines.Pipe(new PipeOptions(pool: pool,
            minimumSegmentSize: 256));
        pipe.Writer.Write("a"u8);
        await pipe.Writer.FlushAsync();
        var first = (await pipe.Reader.ReadAsync()).Buffer;
        await Task.RunOnThread(() => Produce(pipe.Writer, 256));
        Check(first.FirstSpan.SequenceEqual("a"u8) && first.Length == 1, "stable snapshot");
        Check(pool.Rents == 2 && pool.Returns == 0, "pack writes into borrowed tail");
        pipe.Reader.AdvanceTo(first.End);
        var rest = await pipe.Reader.ReadAsync();
        Check(rest.IsCompleted && rest.Buffer.Length == 256, "snapshot suffix");
        int next = 0;
        foreach (var memory in rest.Buffer)
            foreach (var b in memory.Span) Check(b == (byte)next++, "snapshot order");
        pipe.Reader.AdvanceTo(rest.Buffer.End);
        pipe.Reader.Complete();
        Check(next == 256 && pool.Returns == 2, "return both blocks");
    }

    // The worker finishes before the owner calls Run. This puts token
    // cancellation exactly between claiming a result and delivering it.
    sealed class Deferred : PipeScheduler
    {
        Action<object> _action;
        object _state;
        public override void Schedule(Action<object> action, object state)
        {
            Check(_action == null, "one queued completion");
            _action = action;
            _state = state;
        }
        internal void Run()
        {
            var action = _action;
            _action = null;
            action(_state);
        }
    }

    static async Task QueuedCompletion()
    {
        var scheduler = new Deferred();
        var pipe = new System.IO.Pipelines.Pipe(new PipeOptions(
            readerScheduler: scheduler, writerScheduler: scheduler,
            pauseWriterThreshold: 1, resumeWriterThreshold: 1));
        using var reading = new CancellationTokenSource();
        var read = pipe.Reader.ReadAsync(reading.Token);
        await Task.RunOnThread(() =>
        {
            pipe.Writer.Write("x"u8);
            pipe.Writer.Complete();
        });
        reading.Cancel();
        Check(!read.IsCompleted, "read delivery deferred");
        scheduler.Run();
        var result = await read;
        Check(result.IsCompleted && result.Buffer.FirstSpan.SequenceEqual("x"u8), "read won");
        pipe.Reader.AdvanceTo(result.Buffer.End);
        pipe.Reader.Complete();

        pipe.Reset();
        using var writing = new CancellationTokenSource();
        pipe.Writer.Write("y"u8);
        var flush = pipe.Writer.FlushAsync(writing.Token);
        await Task.RunOnThread(() => pipe.Reader.Complete());
        writing.Cancel();
        Check(!flush.IsCompleted, "flush delivery deferred");
        scheduler.Run();
        Check((await flush).IsCompleted, "flush won");
        pipe.Writer.Complete();
    }

    static async Task RemoteCancellation()
    {
        var pipe = new System.IO.Pipelines.Pipe(new PipeOptions(
            pauseWriterThreshold: 1, resumeWriterThreshold: 1));
        var input = pipe.Reader;
        var output = pipe.Writer;
        var read = input.ReadAsync();
        await Task.RunOnThread(input.CancelPendingRead);
        var result = await read;
        Check(result.IsCanceled, "remote read cancellation");
        input.AdvanceTo(result.Buffer.End);
        output.Write("a"u8);
        var flush = output.FlushAsync();
        await Task.RunOnThread(output.CancelPendingFlush);
        Check((await flush).IsCanceled, "remote flush cancellation");
        result = await input.ReadAsync();
        Check(result.Buffer.FirstSpan.SequenceEqual("a"u8), "bytes after remote cancellation");
        input.AdvanceTo(result.Buffer.End);

        for (int i = 0; i < 64; i++)
        {
            using var source = new CancellationTokenSource();
            var waiting = input.ReadAsync(source.Token).AsTask();
            var send = Task.RunOnThread(() =>
            {
                output.Write("x"u8);
                Check(!output.FlushAsync().Result.IsCompleted, "racing flush");
            });
            source.Cancel();
            await ((Task)waiting).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            result = waiting.IsCanceled ? await input.ReadAsync() : waiting.Result;
            Check(result.Buffer.FirstSpan.SequenceEqual("x"u8), "cancel or publish exactly once");
            input.AdvanceTo(result.Buffer.End);
            await send;
        }

        output.Write("b"u8);
        flush = output.FlushAsync();
        await Task.RunOnThread(() => input.Complete());
        Check((await flush).IsCompleted, "reader completion releases pressure");
        output.Complete();
        pipe.Reset();
        var final = input.ReadAsync();
        await Task.RunOnThread(() => output.Complete(new IOException("producer failed")));
        Check(Catch.Run(() => { _ = final.Result; }) is IOException, "remote writer failure");
        input.Complete();
    }

    static void Reuse()
    {
        using var source = new CancellationTokenSource();
        var pipe = new System.IO.Pipelines.Pipe(new PipeOptions(
            pauseWriterThreshold: 1, resumeWriterThreshold: 1));
        long before = 0;
        for (int i = 0; i < 1001; i++)
        {
            if (i == 1) before = GC.GetTotalAllocatedBytes();
            var read = pipe.Reader.ReadAsync(source.Token);
            pipe.Writer.GetSpan()[0] = (byte)i;
            pipe.Writer.Advance(1);
            var flush = pipe.Writer.FlushAsync(source.Token);
            Check(read.IsCompletedSuccessfully && !flush.IsCompleted, "wait pairing");
            var block = read.Result.Buffer;
            Check(block.Length == 1 && block.FirstSpan[0] == (byte)i, "recycled bytes");
            pipe.Reader.AdvanceTo(block.End);
            Check(flush.IsCompletedSuccessfully && !flush.Result.IsCompleted, "released");
        }
        Check(before == GC.GetTotalAllocatedBytes(), "reusing buffers and waits");
        pipe.Writer.Complete();
        pipe.Reader.Complete();
    }

    static void Guards()
    {
        var pipe = new System.IO.Pipelines.Pipe(new PipeOptions(
            readerScheduler: PipeScheduler.Inline, writerScheduler: PipeScheduler.Inline));
        int callbacks = 0;
        pipe.Reader.OnWriterCompleted((error, state) => callbacks++, null);
        pipe.Writer.OnReaderCompleted((error, state) => callbacks++, null);
        Check(Catch.Run(pipe.Reset) is InvalidOperationException, "reset before completion");
        pipe.Writer.GetMemory();
        Check(Catch.Run(() => pipe.Writer.Advance(int.MaxValue)) is InvalidOperationException, "large advance");
        pipe.Writer.Advance(2);
        pipe.Writer.Complete();
        var data = pipe.Reader.ReadAsync().Result.Buffer;
        Check(Catch.Run(() => pipe.Reader.AdvanceTo(data.End, data.Start)) is InvalidOperationException, "reversed");
        var other = new ReadOnlySequence<byte>(new byte[2]);
        Check(Catch.Run(() => pipe.Reader.AdvanceTo(other.End)) is InvalidOperationException, "foreign");
        pipe.Reader.AdvanceTo(data.End);
        pipe.Reader.Complete();
        Check(callbacks == 2, "completion callbacks");
    }

#endif

    static async Task Main()
    {
        Sequences();
        await Flow();
        await Adapters();
        await Ownership();
        await Cancellation();
        await Streams();
        await PendingStreamOperations();
        await FlushCompletion();
#if !NET11_0_OR_GREATER
        Reuse();
        Guards();
        await CrossThread();
        await InboxBatches();
        await HeldSnapshot();
        await QueuedCompletion();
        await RemoteCancellation();
#endif
        Console.WriteLine("pipelines passed");
    }
}
