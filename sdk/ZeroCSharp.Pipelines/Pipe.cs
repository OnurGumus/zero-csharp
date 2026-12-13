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

/// <summary>One reader and one writer. Each can run on its own thread.</summary>
public sealed class Pipe
{
    // The gate protects framing, the two wait slots and the buffer lists.
    // Claim each wakeup under the gate, then deliver it outside. A scheduler
    // or an inline continuation can immediately call back into either end.
    readonly Lock _gate = new();
    readonly PipeBuffer _buffer;
    readonly PipeOptions _options;
    readonly Wait<ReadResult> _read;
    readonly Wait<FlushResult> _flush;
    List<Notification> _onReader, _onWriter;
    bool _readerDone, _writerDone, _cancelRead, _cancelFlush;
    Exception _readError, _writeError;

    public Pipe() : this(PipeOptions.Default) { }
    public Pipe(PipeOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _buffer = new PipeBuffer(options.MinimumSegmentSize, options.Pool);
        _read = new Wait<ReadResult>(_gate, options.ReaderScheduler);
        _flush = new Wait<FlushResult>(_gate, options.WriterScheduler);
        Reader = new Input(this);
        Writer = new Output(this);
    }

    public void Reset()
    {
        lock (_gate)
        {
            if (!_readerDone || !_writerDone || _read.Busy || _flush.Busy)
                throw new InvalidOperationException("Finish both ends before Reset.");
            _buffer.Clear();
            Reader.ResetStream();
            Writer.ResetStream();
            _readerDone = _writerDone = _cancelRead = _cancelFlush = false;
            _readError = _writeError = null;
        }
    }

    public PipeReader Reader { get; }
    public PipeWriter Writer { get; }

    sealed class Notification(PipeScheduler scheduler, Action<Exception, object> callback, object state)
        : ThreadInbox.Signal
    {
        static readonly Action<object> s_run = static o => ((Notification)o).Run();
        Exception _error;

        internal void Post(Exception error)
        {
            _error = error;
            Send();
        }

        internal override void Deliver() => scheduler.Schedule(s_run, this);
        void Run() => callback(_error, state);
    }

    static void Notify(List<Notification> callbacks, Exception error)
    {
        if (callbacks != null)
            foreach (var callback in callbacks) callback.Post(error);
    }

    // A wait's task, token registration and continuations belong to the
    // thread that started it. The other thread can only claim and post.
    sealed class Wait<T>(Lock gate, PipeScheduler scheduler) : ThreadInbox.Signal, IHasCollectionHome
    {
        CollectionHome _home = CollectionHome.Here();
        void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
        Task<T> _task;
        Registration _callback;
        CancellationTokenRegistration _registration;
        static readonly Action<object> s_cancel = static state => ((Wait<T>)state).Cancel();
        static readonly Action<object> s_send = static state => ((Wait<T>)state).Send();
        int _state;
        T _value;
        Exception _error;
        internal bool Pending => _state == PipeBounds.Waiting;
        internal bool Busy => _state != PipeBounds.Idle;

        internal ValueTask<T> Start(CancellationToken token)
        {
            if (Busy) throw new InvalidOperationException("An operation is pending.");
            using var scope = _home.Enter();
            if (_task == null || _task.Owned)
                _task = new Task<T> { Reusable = true, Owned = true };
            else _task.Reset();
            Listen();
            _state = PipeBounds.Waiting;
            if (token.CanBeCanceled)
            {
                _callback ??= new Registration(null, null, s_cancel, this);
                _registration = token.Attach(_callback);
            }
            return new ValueTask<T>(_task);
        }

        internal bool Claim(T value, Exception error = null, bool cancel = false)
        {
            int next = PipeBounds.Claim(_state, cancel);
            if (next == _state) return false;
            _state = next;
            _value = value;
            _error = error;
            return true;
        }

        void Cancel()
        {
            lock (gate)
                if (!Claim(default, cancel: true)) return;
            Send();
        }

        internal void Post()
        {
            if (scheduler == PipeScheduler.ThreadPool || scheduler == PipeScheduler.Inline)
                Send();
            else scheduler.Schedule(s_send, this);
        }

        internal override void Deliver()
        {
            Task<T> task;
            T value;
            Exception error;
            bool canceled;
            lock (gate)
            {
                _registration.Dispose();
                _registration = default;
                if (_callback != null) _callback.Source = null;
                task = _task;
                value = _value;
                error = _error;
                canceled = _state == PipeBounds.Canceled;
                _state = PipeBounds.Idle;
                _value = default;
                _error = null;
            }
            if (canceled) task.Complete(true);
            else if (error != null) task.Fail(error);
            else task.TrySetResult(value);
        }
    }

    bool WakeReader()
    {
        if (!_read.Pending || (!_writerDone && _buffer.Unexamined == 0)) return false;
        return _writeError != null ? _read.Claim(default, _writeError)
            : _read.Claim(_buffer.Borrow(false, _writerDone));
    }

    sealed class Input(Pipe pipe) : PipeReader
    {
        bool TryReadLocked(out ReadResult result)
        {
            if (pipe._readerDone || pipe._buffer.Reading || pipe._read.Busy)
                throw new InvalidOperationException("Reader completed or read already active.");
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

        public override bool TryRead(out ReadResult result)
        {
            lock (pipe._gate) return TryReadLocked(out result);
        }

        public override ValueTask<ReadResult> ReadAsync(CancellationToken cancellationToken = default)
        {
            lock (pipe._gate)
            {
                if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<ReadResult>(cancellationToken);
                if (TryReadLocked(out var result)) return new ValueTask<ReadResult>(result);
                return pipe._read.Start(cancellationToken);
            }
        }

        public override void AdvanceTo(SequencePosition consumed, SequencePosition examined)
        {
            bool wake;
            lock (pipe._gate)
            {
                pipe._buffer.Consume(consumed, examined);
                wake = PipeBounds.Resume(pipe._buffer.Unexamined, pipe._options.ResumeWriterThreshold)
                    && pipe._flush.Claim(new FlushResult(false, false));
            }
            if (wake) pipe._flush.Post();
        }

        public override void OnWriterCompleted(Action<Exception, object> callback, object state)
        {
            ArgumentNullException.ThrowIfNull(callback);
            Notification notification;
            Exception error;
            lock (pipe._gate)
            {
                using var scope = _home.Enter();
                notification = new Notification(pipe._options.ReaderScheduler, callback, state);
                notification.Listen();
                if (!pipe._writerDone)
                {
                    (pipe._onWriter ??= new List<Notification>()).Add(notification);
                    return;
                }
                error = pipe._writeError;
            }
            notification.Post(error);
        }

        public override void CancelPendingRead()
        {
            lock (pipe._gate)
            {
                if (!pipe._read.Pending) { pipe._cancelRead = true; return; }
                pipe._read.Claim(pipe._buffer.Borrow(true, pipe._writerDone));
            }
            pipe._read.Post();
        }

        public override void Complete(Exception exception = null)
        {
            bool cancel, wake;
            List<Notification> callbacks;
            lock (pipe._gate)
            {
                if (pipe._readerDone) return;
                pipe._readerDone = true;
                pipe._readError = exception;
                if (pipe._writerDone) pipe._buffer.Clear();
                cancel = pipe._read.Claim(default, cancel: true);
                wake = pipe._flush.Claim(new FlushResult(false, true), exception);
                callbacks = pipe._onReader;
                pipe._onReader = null;
            }
            if (cancel) pipe._read.Send();
            if (wake) pipe._flush.Post();
            Notify(callbacks, exception);
        }
    }

    sealed class Output(Pipe pipe) : PipeWriter
    {
        void Check()
        {
            if (pipe._writerDone || pipe._flush.Busy)
                throw new InvalidOperationException("Writer completed or flush already active.");
        }

        public override bool CanGetUnflushedBytes => true;
        public override long UnflushedBytes { get { lock (pipe._gate) return pipe._buffer.Unflushed; } }
        public override Memory<byte> GetMemory(int sizeHint = 0)
        {
            lock (pipe._gate) { Check(); return pipe._buffer.Reserve(sizeHint); }
        }
        public override void Advance(int bytes)
        {
            lock (pipe._gate) { Check(); pipe._buffer.Advance(bytes); }
        }

        public override ValueTask<FlushResult> FlushAsync(CancellationToken cancellationToken = default)
        {
            bool wake;
            ValueTask<FlushResult> result;
            lock (pipe._gate)
            {
                Check();
                if (cancellationToken.IsCancellationRequested) return ValueTask.FromCanceled<FlushResult>(cancellationToken);
                if (pipe._readError != null) throw pipe._readError;
                pipe._buffer.Publish();
                bool canceled = pipe._cancelFlush;
                pipe._cancelFlush = false;
                result = PipeBounds.Pause(pipe._buffer.Unexamined, pipe._options.PauseWriterThreshold,
                    canceled, pipe._readerDone)
                    ? pipe._flush.Start(cancellationToken)
                    : new ValueTask<FlushResult>(new FlushResult(canceled, pipe._readerDone));
                wake = pipe.WakeReader();
            }
            if (wake) pipe._read.Post();
            return result;
        }

        public override void OnReaderCompleted(Action<Exception, object> callback, object state)
        {
            ArgumentNullException.ThrowIfNull(callback);
            Notification notification;
            Exception error;
            lock (pipe._gate)
            {
                using var scope = _home.Enter();
                notification = new Notification(pipe._options.WriterScheduler, callback, state);
                notification.Listen();
                if (!pipe._readerDone)
                {
                    (pipe._onReader ??= new List<Notification>()).Add(notification);
                    return;
                }
                error = pipe._readError;
            }
            notification.Post(error);
        }

        public override void CancelPendingFlush()
        {
            lock (pipe._gate)
            {
                if (!pipe._flush.Claim(new FlushResult(true, pipe._readerDone)))
                {
                    pipe._cancelFlush = true;
                    return;
                }
            }
            pipe._flush.Post();
        }

        public override void Complete(Exception exception = null)
        {
            bool flush, wake;
            List<Notification> callbacks;
            lock (pipe._gate)
            {
                if (pipe._writerDone) return;
                pipe._writerDone = true;
                pipe._writeError = exception;
                if (pipe._readerDone) pipe._buffer.Clear();
                else pipe._buffer.Publish();
                flush = pipe._flush.Claim(new FlushResult(false, pipe._readerDone));
                wake = pipe.WakeReader();
                callbacks = pipe._onWriter;
                pipe._onWriter = null;
            }
            if (flush) pipe._flush.Post();
            if (wake) pipe._read.Post();
            Notify(callbacks, exception);
        }
    }
}
