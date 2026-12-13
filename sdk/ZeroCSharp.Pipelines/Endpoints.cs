using System.Buffers;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO.Pipelines;

public readonly struct ReadResult(ReadOnlySequence<byte> buffer, bool isCanceled, bool isCompleted)
{
    public ReadOnlySequence<byte> Buffer { get; } = buffer;
    public bool IsCanceled { get; } = isCanceled;
    public bool IsCompleted { get; } = isCompleted;
}

public readonly struct FlushResult(bool isCanceled, bool isCompleted)
{
    public bool IsCanceled { get; } = isCanceled;
    public bool IsCompleted { get; } = isCompleted;
}

public abstract class PipeReader : IHasCollectionHome
{
    internal CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
    ReaderStream _stream;

    internal void ResetStream() => _stream = null;

    public virtual Stream AsStream(bool leaveOpen = false)
    {
        using var scope = _home.Enter();
        _stream ??= new ReaderStream(this);
        _stream.LeaveOpen |= leaveOpen;
        return _stream;
    }

    public virtual void OnWriterCompleted(Action<Exception, object> callback, object state) =>
        throw new NotSupportedException();

    public static PipeReader Create(Stream stream, StreamPipeReaderOptions readerOptions = null) =>
        new StreamReaderPipe(stream, readerOptions ?? new StreamPipeReaderOptions());

    public static PipeReader Create(ReadOnlySequence<byte> sequence) => new SequenceInput(sequence);

    public ValueTask<ReadResult> ReadAtLeastAsync(int minimumSize, CancellationToken cancellationToken = default)
    {
        if (minimumSize < 0) throw new ArgumentOutOfRangeException(nameof(minimumSize));
        return minimumSize == 0 ? ReadAsync(cancellationToken) : ReadAtLeastAsyncCore(minimumSize, cancellationToken);
    }

    protected virtual async ValueTask<ReadResult> ReadAtLeastAsyncCore(int minimumSize,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            var read = await ReadAsync(cancellationToken);
            if (read.Buffer.Length >= minimumSize || read.IsCanceled || read.IsCompleted) return read;
            AdvanceTo(read.Buffer.Start, read.Buffer.End);
        }
    }

    public virtual Task CopyToAsync(Stream destination, CancellationToken cancellationToken = default) =>
        Copy(destination ?? throw new ArgumentNullException(nameof(destination)), null, cancellationToken);
    public virtual Task CopyToAsync(PipeWriter destination, CancellationToken cancellationToken = default) =>
        Copy(null, destination ?? throw new ArgumentNullException(nameof(destination)), cancellationToken);

    async Task Copy(Stream stream, PipeWriter writer, CancellationToken token)
    {
        // A failed async write skips finally in zero mode. Release the
        // read up to the last successful write so a caller can resume it.
        SequencePosition position = default;
        bool borrowed = false;
        Catch.Defer(() => { if (borrowed) AdvanceTo(position); });
        while (true)
        {
            var read = await ReadAsync(token);
            var data = read.Buffer;
            if (read.IsCanceled)
            {
                AdvanceTo(data.Start, data.End);
                throw new OperationCanceledException();
            }
            position = data.Start;
            borrowed = true;
            foreach (var block in data)
            {
                if (block.IsEmpty) continue;
                if (writer == null) await stream.WriteAsync(block, token);
                else
                {
                    var flush = await writer.WriteAsync(block, token);
                    if (flush.IsCanceled || flush.IsCompleted)
                    {
                        borrowed = false;
                        AdvanceTo(data.GetPosition(block.Length, position));
                        if (flush.IsCanceled) throw new OperationCanceledException();
                        return;
                    }
                }
                position = data.GetPosition(block.Length, position);
            }
            borrowed = false;
            AdvanceTo(data.End);
            if (read.IsCompleted) return;
        }
    }

    public abstract bool TryRead(out ReadResult result);
    public abstract ValueTask<ReadResult> ReadAsync(CancellationToken cancellationToken = default);
    public virtual void AdvanceTo(SequencePosition consumed) => AdvanceTo(consumed, consumed);
    public abstract void AdvanceTo(SequencePosition consumed, SequencePosition examined);
    public abstract void CancelPendingRead();
    public abstract void Complete(Exception exception = null);
    public virtual ValueTask CompleteAsync(Exception exception = null) { Complete(exception); return default; }
}

public abstract class PipeWriter : IBufferWriter<byte>, IHasCollectionHome
{
    internal CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
    WriterStream _stream;

    internal void ResetStream() => _stream = null;

    public virtual Stream AsStream(bool leaveOpen = false)
    {
        using var scope = _home.Enter();
        _stream ??= new WriterStream(this);
        _stream.LeaveOpen |= leaveOpen;
        return _stream;
    }

    public virtual void OnReaderCompleted(Action<Exception, object> callback, object state) =>
        throw new NotSupportedException();

    public static PipeWriter Create(Stream stream, StreamPipeWriterOptions writerOptions = null) =>
        new StreamWriterPipe(stream, writerOptions ?? new StreamPipeWriterOptions());

    public abstract Memory<byte> GetMemory(int sizeHint = 0);
    public virtual Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;
    public abstract void Advance(int bytes);
    public virtual bool CanGetUnflushedBytes => false;
    public virtual long UnflushedBytes => throw new NotSupportedException();
    public abstract ValueTask<FlushResult> FlushAsync(CancellationToken cancellationToken = default);
    public virtual ValueTask<FlushResult> WriteAsync(ReadOnlyMemory<byte> source,
        CancellationToken cancellationToken = default)
    {
        this.Write(source.Span);
        return FlushAsync(cancellationToken);
    }
    public abstract void CancelPendingFlush();
    public abstract void Complete(Exception exception = null);
    public virtual ValueTask CompleteAsync(Exception exception = null) { Complete(exception); return default; }
}
