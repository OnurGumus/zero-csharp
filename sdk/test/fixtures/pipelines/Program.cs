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
#endif
        Console.WriteLine("pipelines passed");
    }
}
