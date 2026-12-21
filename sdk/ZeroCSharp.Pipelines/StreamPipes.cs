using System.Buffers;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ZeroCSharp.HttpServer")]

namespace System.IO.Pipelines;

public sealed class StreamPipeReaderOptions
{
    public MemoryPool<byte> Pool { get; }
    public bool UseZeroByteReads { get; }
    public int BufferSize { get; }
    public int MinimumReadSize { get; }
    public bool LeaveOpen { get; }
    public StreamPipeReaderOptions(MemoryPool<byte> pool = null, int bufferSize = -1,
        int minimumReadSize = -1, bool leaveOpen = false, bool useZeroByteReads = false)
    {
        Pool = pool ?? MemoryPool<byte>.Shared;
        UseZeroByteReads = useZeroByteReads;
        BufferSize = bufferSize == -1 ? 4096 : bufferSize;
        MinimumReadSize = minimumReadSize == -1 ? 1024 : minimumReadSize;
        if (BufferSize <= 0) throw new ArgumentOutOfRangeException(nameof(bufferSize));
        if (MinimumReadSize <= 0) throw new ArgumentOutOfRangeException(nameof(minimumReadSize));
        LeaveOpen = leaveOpen;
    }
}

public sealed class StreamPipeWriterOptions
{
    public MemoryPool<byte> Pool { get; }
    public int MinimumBufferSize { get; }
    public bool LeaveOpen { get; }
    public StreamPipeWriterOptions(MemoryPool<byte> pool = null, int minimumBufferSize = -1, bool leaveOpen = false)
    {
        Pool = pool ?? MemoryPool<byte>.Shared;
        MinimumBufferSize = minimumBufferSize == -1 ? 4096 : minimumBufferSize;
        if (MinimumBufferSize <= 0) throw new ArgumentOutOfRangeException(nameof(minimumBufferSize));
        LeaveOpen = leaveOpen;
    }
}

// Own the cancellation source even when the caller cancels from a shorter
// object scope. A token cancellation throws. CancelPending* returns a flag.
internal sealed class StreamOperation : IHasCollectionHome
{
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
    CancellationTokenSource _stop = new();
    CancellationTokenSource _link;
    internal bool Busy { get; private set; }
    internal bool Canceled { get; private set; }

    internal CancellationToken Start(CancellationToken token)
    {
        Busy = true;
        if (!token.CanBeCanceled) return _stop.Token;
        _link = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, token);
        return _link.Token;
    }

    internal bool Finish()
    {
        Busy = false;
        _link?.Dispose();
        _link = null;
        bool canceled = Canceled;
        Canceled = false;
        return canceled;
    }

    internal void Cancel()
    {
        if (Canceled) return;
        Canceled = true;
        if (!Busy) return;
        var stop = _stop;
        using (_home.Enter()) _stop = new CancellationTokenSource();
        stop.Cancel();
        stop.Dispose();
    }
}

// Read only on demand. Never start a second socket pump or read ahead
// while the caller is still processing a buffer.
internal sealed class StreamReaderPipe(Stream stream, StreamPipeReaderOptions options) : PipeReader
{
    readonly Stream _stream = stream ?? throw new ArgumentNullException(nameof(stream));
    readonly PipeBuffer _buffer = new(options.BufferSize, options.Pool);
    readonly StreamOperation _operation = new();
    bool _closed, _eof;

    // The HTTP disconnect watcher is the sole reader between requests.
    // Append its read-ahead to the same pipe without examining any of it.
    internal long Buffered => _buffer.Length;

    internal Memory<byte> ReserveReadAhead(int limit)
    {
        if (_closed || _operation.Busy || _buffer.Reading) throw new InvalidOperationException("Reader unavailable.");
        if (_buffer.Length >= limit) return default;
        var space = _buffer.Reserve(1);
        return space.Slice(0, Math.Min(space.Length, limit - (int)_buffer.Length));
    }

    internal void CommitReadAhead(int count)
    {
        _buffer.Advance(count);
        _buffer.Publish();
    }

    public override bool TryRead(out ReadResult result)
    {
        if (_closed || _operation.Busy || _buffer.Reading) throw new InvalidOperationException("Reader unavailable.");
        if (!_operation.Canceled && !_eof && _buffer.Unexamined == 0)
        {
            result = default;
            return false;
        }
        result = _buffer.Borrow(_operation.Finish(), _eof);
        return true;
    }

    public override ValueTask<ReadResult> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<ReadResult>(cancellationToken);
        if (TryRead(out var result)) return new ValueTask<ReadResult>(result);
        if (options.UseZeroByteReads && _buffer.Length == 0)
            return WaitForData(cancellationToken);
        return ReadBlock(cancellationToken);
    }

    async ValueTask<ReadResult> WaitForData(CancellationToken token)
    {
        var task = _stream.ReadAsync(Memory<byte>.Empty, _operation.Start(token)).AsTask();
        await ((Task)task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        bool canceled = _operation.Finish();
        if (_closed) { _buffer.Clear(); return new ReadResult(default, true, true); }
        if (canceled) return _buffer.Borrow(true, false);
        task.GetAwaiter().GetResult();
        return await ReadBlock(token);
    }

    ValueTask<ReadResult> ReadBlock(CancellationToken cancellationToken)
    {
        var memory = _buffer.Reserve(options.MinimumReadSize);
        var read = _stream.ReadAsync(memory, _operation.Start(cancellationToken));
        if (!read.IsCompletedSuccessfully) return FinishAsync(read.AsTask());
        return new ValueTask<ReadResult>(Finish(read.Result, _operation.Finish()));
    }

    async ValueTask<ReadResult> FinishAsync(Task<int> task)
    {
        await ((Task)task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        bool canceled = _operation.Finish();
        if (_closed) { _buffer.Clear(); return new ReadResult(default, true, true); }
        if (task.IsCanceled && canceled)
        {
            _buffer.Advance(0);
            return _buffer.Borrow(true, false);
        }
        return Finish(task.Result, canceled);
    }

    ReadResult Finish(int n, bool canceled)
    {
        _buffer.Advance(n);
        _buffer.Publish();
        _eof = n == 0;
        return _buffer.Borrow(canceled, _eof);
    }

    public override void AdvanceTo(SequencePosition consumed, SequencePosition examined) =>
        _buffer.Consume(consumed, examined);

    public override void CancelPendingRead() => _operation.Cancel();

    bool Close()
    {
        if (_closed) return false;
        _closed = true;
        if (_operation.Busy) CancelPendingRead();
        else _buffer.Clear();
        return !options.LeaveOpen;
    }

    public override void Complete(Exception exception = null)
    {
        if (Close()) _stream.Dispose();
    }

    public override ValueTask CompleteAsync(Exception exception = null) =>
        Close() ? _stream.DisposeAsync() : default;
}

internal sealed class StreamWriterPipe(Stream stream, StreamPipeWriterOptions options) : PipeWriter
{
    readonly Stream _stream = stream ?? throw new ArgumentNullException(nameof(stream));
    readonly PipeBuffer _buffer = new(options.MinimumBufferSize, options.Pool);
    readonly StreamOperation _operation = new();
    bool _closed;

    void Check()
    {
        if (_closed || _operation.Busy) throw new InvalidOperationException("Writer unavailable.");
    }

    public override bool CanGetUnflushedBytes => true;
    public override long UnflushedBytes => _buffer.Unflushed + _buffer.Length;
    public override Memory<byte> GetMemory(int sizeHint = 0) { Check(); return _buffer.Reserve(sizeHint); }
    public override void Advance(int bytes) { Check(); _buffer.Advance(bytes); }

    public override ValueTask<FlushResult> FlushAsync(CancellationToken cancellationToken = default)
    {
        Check();
        if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<FlushResult>(cancellationToken);
        if (_operation.Canceled || UnflushedBytes == 0) return Done();
        _buffer.Publish();
        var token = _operation.Start(cancellationToken);
        while (!_operation.Canceled && _buffer.Length != 0)
        {
            var write = WriteBlock(token, out var next);
            if (!write.IsCompletedSuccessfully) return Wait(write.AsTask(), next, token);
            write.GetAwaiter().GetResult();
            _buffer.Consume(next, next);
        }
        if (!_operation.Canceled)
        {
            var flush = _stream.FlushAsync(token);
            if (!flush.IsCompletedSuccessfully) return Wait(flush, default, token, flushing: true);
        }
        return Done();
    }

    ValueTask WriteBlock(CancellationToken token, out SequencePosition next)
    {
        var data = _buffer.Borrow(false, false).Buffer;
        var block = data.First;
        next = data.GetPosition(block.Length);
        return _stream.WriteAsync(block, token);
    }

    async ValueTask<FlushResult> Wait(Task write, SequencePosition next, CancellationToken token,
        bool flushing = false)
    {
        while (true)
        {
            await write.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (!write.IsCompletedSuccessfully)
            {
                // An interrupted stream write may already have sent a prefix.
                // Retrying the block could duplicate it.
                _closed = true;
                bool canceled = _operation.Finish();
                _buffer.Clear();
                if (!options.LeaveOpen) _stream.Dispose();
                if (canceled && write.IsCanceled) return new FlushResult(true, true);
                write.GetAwaiter().GetResult();
            }
            if (flushing) break;
            _buffer.Consume(next, next);
            if (_operation.Canceled) break;
            flushing = _buffer.Length == 0;
            write = flushing ? _stream.FlushAsync(token) : WriteBlock(token, out next).AsTask();
        }
        return Done().Result;
    }

    ValueTask<FlushResult> Done() =>
        new ValueTask<FlushResult>(new FlushResult(_operation.Finish(), false));

    public override void CancelPendingFlush() => _operation.Cancel();

    public override void Complete(Exception exception = null) =>
        Close(exception, false).GetAwaiter().GetResult();

    public override ValueTask CompleteAsync(Exception exception = null) => Close(exception, true);

    async ValueTask Close(Exception exception, bool disposeAsync)
    {
        if (_closed) return;
        Check();
        if (exception == null && UnflushedBytes != 0)
        {
            _operation.Finish();
            await FlushAsync();
            if (_closed) return;
        }
        _closed = true;
        _buffer.Clear();
        if (options.LeaveOpen) return;
        if (disposeAsync) await _stream.DisposeAsync();
        else _stream.Dispose();
    }
}
