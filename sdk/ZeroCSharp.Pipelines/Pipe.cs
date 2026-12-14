using System.Buffers;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO.Pipelines;

public sealed class PipeOptions
{
    public static PipeOptions Default { get; } = new PipeOptions();
    public MemoryPool<byte> Pool { get; }
    public PipeScheduler ReaderScheduler { get; }
    public PipeScheduler WriterScheduler { get; }
    public bool UseSynchronizationContext { get; }
    public long PauseWriterThreshold { get; }
    public long ResumeWriterThreshold { get; }
    public int MinimumSegmentSize { get; }

    public PipeOptions(MemoryPool<byte> pool = null, PipeScheduler readerScheduler = null,
        PipeScheduler writerScheduler = null, long pauseWriterThreshold = -1,
        long resumeWriterThreshold = -1, int minimumSegmentSize = -1, bool useSynchronizationContext = true)
    {
        Pool = pool ?? MemoryPool<byte>.Shared;
        ReaderScheduler = readerScheduler ?? PipeScheduler.ThreadPool;
        WriterScheduler = writerScheduler ?? PipeScheduler.ThreadPool;
        UseSynchronizationContext = useSynchronizationContext;
        if (pauseWriterThreshold < -1) throw new ArgumentOutOfRangeException(nameof(pauseWriterThreshold));
        PauseWriterThreshold = pauseWriterThreshold == -1 ? 65536 : pauseWriterThreshold;
        ResumeWriterThreshold = resumeWriterThreshold == -1 ? 32768 : resumeWriterThreshold;
        if (ResumeWriterThreshold < 0 || (PauseWriterThreshold != 0 && ResumeWriterThreshold > PauseWriterThreshold))
            throw new ArgumentOutOfRangeException(nameof(resumeWriterThreshold));
        if (minimumSegmentSize < -1) throw new ArgumentOutOfRangeException(nameof(minimumSegmentSize));
        MinimumSegmentSize = minimumSegmentSize == -1 ? 4096 : minimumSegmentSize;
    }
}

/// <summary>One reader and one writer, on the same cooperative scheduler.</summary>
public sealed class Pipe
{
    readonly PipeBuffer _buffer;
    readonly PipeOptions _options;
    readonly Wait<ReadResult> _read;
    readonly Wait<FlushResult> _flush;
    readonly List<Notification> _onReader = new();
    readonly List<Notification> _onWriter = new();
    bool _readerDone, _writerDone, _cancelRead, _cancelFlush;
    Exception _readError, _writeError;

    public Pipe() : this(PipeOptions.Default) { }
    public Pipe(PipeOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _buffer = new PipeBuffer(options.MinimumSegmentSize, options.Pool);
        _read = new Wait<ReadResult>(options.ReaderScheduler);
        _flush = new Wait<FlushResult>(options.WriterScheduler);
        Reader = new Input(this);
        Writer = new Output(this);
    }

    public void Reset()
    {
        if (!_readerDone || !_writerDone) throw new InvalidOperationException("Complete both ends before Reset.");
        _buffer.Clear();
        Reader.ResetStream();
        Writer.ResetStream();
        _readerDone = _writerDone = _cancelRead = _cancelFlush = false;
        _readError = _writeError = null;
    }

    public PipeReader Reader { get; }
    public PipeWriter Writer { get; }

    sealed class Notification(Action<Exception, object> callback, object state)
    {
        static readonly Action<object> s_run = static o => ((Notification)o).Run();
        Exception _error;

        internal void Post(PipeScheduler scheduler, Exception error)
        {
            _error = error;
            scheduler.Schedule(s_run, this);
        }

        void Run() => callback(_error, state);
    }

    static void Notify(List<Notification> callbacks, PipeScheduler scheduler, Exception error)
    {
        foreach (var callback in callbacks) callback.Post(scheduler, error);
        callbacks.Clear();
    }

    // As with Channel, an outstanding ValueTask owns its task until GetResult.
    // Reuse it on the next wait, including after cancellation.
    sealed class Wait<T>(PipeScheduler scheduler) : IHasCollectionHome
    {
        CollectionHome _home = CollectionHome.Here();
        void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
        Task<T> _task;
        Registration _callback;
        CancellationTokenRegistration _registration;
        static readonly Action<object> s_cancel = static state => ((Wait<T>)state).Cancel();
        internal bool Pending => _task != null && !_task.IsCompleted;

        internal ValueTask<T> Start(CancellationToken token)
        {
            if (Pending) throw new InvalidOperationException("An operation is pending.");
            if (_task == null || _task.Owned)
            {
                using var scope = _home.Enter();
                _task = new Task<T> { Reusable = true, Owned = true };
            }
            else _task.Reset();
            if (token.CanBeCanceled)
            {
                using var scope = _home.Enter();
                _callback ??= new Registration(null, null, s_cancel, this);
                _registration = token.Attach(_callback);
            }
            return new ValueTask<T>(_task);
        }

        void Detach()
        {
            _registration.Dispose();
            _registration = default;
            if (_callback != null) _callback.Source = null;
        }

        internal void Cancel()
        {
            Detach();
            _task.Complete(true);
        }

        // The built-in task dispatcher already queues continuations on
        // this thread. A custom scheduler may hold a completion for later.
        sealed class Delivery(Task<T> task, T value, Exception error)
        {
            internal static readonly Action<object> Send = static o => ((Delivery)o).Run();
            void Run() => Deliver(task, value, error);
        }

        static void Deliver(Task<T> task, T value, Exception error)
        {
            if (error != null) task.Fail(error);
            else task.TrySetResult(value);
        }

        internal void Finish(T value, Exception error = null)
        {
            Detach();
            if (scheduler == PipeScheduler.ThreadPool || scheduler == PipeScheduler.Inline)
                Deliver(_task, value, error);
            else
            {
                Delivery delivery;
                using (_home.Enter()) delivery = new Delivery(_task, value, error);
                _task = null;
                scheduler.Schedule(Delivery.Send, delivery);
            }
        }
    }

    void WakeReader()
    {
        if (!_read.Pending || (!_writerDone && _buffer.Unexamined == 0)) return;
        if (_writeError != null) _read.Finish(default, _writeError);
        else _read.Finish(_buffer.Borrow(false, _writerDone));
    }

    sealed class Input(Pipe pipe) : PipeReader
    {
        void Check()
        {
            if (pipe._readerDone || pipe._buffer.Reading || pipe._read.Pending)
                throw new InvalidOperationException("Reader completed or read already active.");
        }

        public override bool TryRead(out ReadResult result)
        {
            Check();
            if (pipe._writeError != null) throw pipe._writeError;
            if (!pipe._writerDone && !pipe._cancelRead && pipe._buffer.Unexamined == 0)
            {
                result = default;
                return false;
            }
            result = pipe._buffer.Borrow(pipe._cancelRead, pipe._writerDone);
            pipe._cancelRead = false;
            return true;
        }

        public override ValueTask<ReadResult> ReadAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<ReadResult>(cancellationToken);
            if (TryRead(out var result)) return new ValueTask<ReadResult>(result);
            return pipe._read.Start(cancellationToken);
        }

        public override void AdvanceTo(SequencePosition consumed, SequencePosition examined)
        {
            pipe._buffer.Consume(consumed, examined);
            long left = pipe._buffer.Unexamined;
            if (pipe._flush.Pending && (left == 0 || left < pipe._options.ResumeWriterThreshold))
                pipe._flush.Finish(new FlushResult(false, false));
        }

        public override void OnWriterCompleted(Action<Exception, object> callback, object state)
        {
            ArgumentNullException.ThrowIfNull(callback);
            using var scope = _home.Enter();
            var notification = new Notification(callback, state);
            if (pipe._writerDone) notification.Post(pipe._options.ReaderScheduler, pipe._writeError);
            else pipe._onWriter.Add(notification);
        }

        public override void CancelPendingRead()
        {
            if (pipe._read.Pending) pipe._read.Finish(pipe._buffer.Borrow(true, pipe._writerDone));
            else pipe._cancelRead = true;
        }

        public override void Complete(Exception exception = null)
        {
            if (pipe._readerDone) return;
            pipe._readerDone = true;
            pipe._readError = exception;
            if (pipe._writerDone) pipe._buffer.Clear();
            if (pipe._read.Pending) pipe._read.Cancel();
            if (pipe._flush.Pending) pipe._flush.Finish(new FlushResult(false, true), exception);
            Notify(pipe._onReader, pipe._options.WriterScheduler, exception);
        }
    }

    sealed class Output(Pipe pipe) : PipeWriter
    {
        void Check()
        {
            if (pipe._writerDone || pipe._flush.Pending)
                throw new InvalidOperationException("Writer completed or flush already active.");
        }

        public override bool CanGetUnflushedBytes => true;
        public override long UnflushedBytes => pipe._buffer.Unflushed;
        public override Memory<byte> GetMemory(int sizeHint = 0) { Check(); return pipe._buffer.Reserve(sizeHint); }
        public override void Advance(int bytes) { Check(); pipe._buffer.Advance(bytes); }

        public override ValueTask<FlushResult> FlushAsync(CancellationToken cancellationToken = default)
        {
            Check();
            if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<FlushResult>(cancellationToken);
            if (pipe._readError != null) throw pipe._readError;
            pipe._buffer.Publish();
            bool canceled = pipe._cancelFlush;
            pipe._cancelFlush = false;
            long pause = pipe._options.PauseWriterThreshold;
            var result = !canceled && !pipe._readerDone && pause > 0 && pipe._buffer.Unexamined >= pause
                ? pipe._flush.Start(cancellationToken)
                : new ValueTask<FlushResult>(new FlushResult(canceled, pipe._readerDone));
            pipe.WakeReader();
            return result;
        }

        public override void OnReaderCompleted(Action<Exception, object> callback, object state)
        {
            ArgumentNullException.ThrowIfNull(callback);
            using var scope = _home.Enter();
            var notification = new Notification(callback, state);
            if (pipe._readerDone) notification.Post(pipe._options.WriterScheduler, pipe._readError);
            else pipe._onReader.Add(notification);
        }

        public override void CancelPendingFlush()
        {
            if (pipe._flush.Pending) pipe._flush.Finish(new FlushResult(true, pipe._readerDone));
            else pipe._cancelFlush = true;
        }

        public override void Complete(Exception exception = null)
        {
            if (pipe._writerDone) return;
            pipe._writerDone = true;
            pipe._writeError = exception;
            if (pipe._readerDone) pipe._buffer.Clear();
            else pipe._buffer.Publish();
            if (pipe._flush.Pending) pipe._flush.Finish(new FlushResult(false, pipe._readerDone));
            pipe.WakeReader();
            Notify(pipe._onWriter, pipe._options.ReaderScheduler, exception);
        }
    }
}
