using System.Buffers;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO.Pipelines;

public interface IDuplexPipe
{
    PipeReader Input { get; }
    PipeWriter Output { get; }
}

public abstract class PipeScheduler
{
    public static PipeScheduler Inline { get; } = new Direct();
    public static PipeScheduler ThreadPool { get; } = new Cooperative();
    public abstract void Schedule(Action<object> action, object state);
    sealed class Direct : PipeScheduler
    {
        public override void Schedule(Action<object> action, object state) => action(state);
    }
    sealed class Cooperative : PipeScheduler
    {
        public override void Schedule(Action<object> action, object state) => Fiber.Spawn(state, action);
    }
}

internal sealed class SequenceInput(ReadOnlySequence<byte> data) : PipeReader
{
    bool _done, _reading, _cancel;
    public override bool TryRead(out ReadResult result)
    {
        if (_done || _reading) throw new InvalidOperationException("Reader unavailable.");
        _reading = true;
        result = new ReadResult(data, _cancel, true);
        _cancel = false;
        return true;
    }
    public override ValueTask<ReadResult> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<ReadResult>(cancellationToken);
        TryRead(out var result);
        return new ValueTask<ReadResult>(result);
    }
    public override void AdvanceTo(SequencePosition consumed, SequencePosition examined)
    {
        if (!_reading || data.GetOffset(consumed) > data.GetOffset(examined))
            throw new InvalidOperationException("Invalid advance.");
        data = data.Slice(consumed);
        _reading = false;
    }
    public override void CancelPendingRead() => _cancel = true;
    public override void Complete(Exception exception = null) { _done = true; data = default; }
}

internal abstract class PipeStreamBase : Stream
{
    internal bool LeaveOpen;
    protected bool Closed;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override int Read(Span<byte> buffer) => throw new NotSupportedException();
    public override void Write(ReadOnlySpan<byte> buffer) => throw new NotSupportedException();
    protected void Check() { if (Closed) throw new ObjectDisposedException("Stream"); }
}

internal sealed class ReaderStream(PipeReader reader) : PipeStreamBase
{
    public override bool CanRead => !Closed;
    public override bool CanWrite => false;

    int Copy(ReadResult read, Span<byte> buffer)
    {
        var data = read.Buffer;
        if (read.IsCanceled)
        {
            reader.AdvanceTo(data.Start, data.End);
            throw new OperationCanceledException();
        }
        int size = (int)Math.Min(data.Length, buffer.Length);
        data.Slice(0, size).CopyTo(buffer);
        reader.AdvanceTo(data.GetPosition(size));
        return size;
    }

    public override int Read(Span<byte> buffer)
    {
        Check();
        return buffer.IsEmpty ? 0 : Copy(reader.ReadAsync().Result, buffer);
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Check();
        if (buffer.IsEmpty) return 0;
        var read = await reader.ReadAsync(cancellationToken);
        return Copy(read, buffer.Span);
    }

    protected override void Dispose(bool disposing)
    {
        if (!Closed && !LeaveOpen) reader.Complete();
        Closed = true;
    }
}

internal sealed class WriterStream(PipeWriter writer) : PipeStreamBase
{
    public override bool CanRead => false;
    public override bool CanWrite => !Closed;
    static void CheckResult(FlushResult result)
    {
        if (result.IsCanceled) throw new OperationCanceledException();
    }

    public override void Flush() { Check(); CheckResult(writer.FlushAsync().Result); }
    public override async Task FlushAsync(CancellationToken cancellationToken)
    {
        Check();
        CheckResult(await writer.FlushAsync(cancellationToken));
    }
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        Check();
        writer.Write(buffer);
        Flush();
    }
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Check();
        CheckResult(await writer.WriteAsync(buffer, cancellationToken));
    }
    protected override void Dispose(bool disposing)
    {
        if (!Closed && !LeaveOpen) writer.Complete();
        Closed = true;
    }
}

public static class StreamPipeExtensions
{
    public static async Task CopyToAsync(this Stream source, PipeWriter destination,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        while (true)
        {
            int count = await source.ReadAsync(destination.GetMemory(), cancellationToken);
            destination.Advance(count);
            if (count == 0) break;
            var flush = await destination.FlushAsync(cancellationToken);
            if (flush.IsCanceled) throw new OperationCanceledException();
            if (flush.IsCompleted) break;
        }
    }
}
