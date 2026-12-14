// Channels belong to one fiber scheduler. FiberChannel owns the bounded
// ring and parked fibers. Async operations wait as reusable tasks instead.
// A zero-capacity channel pairs readers and writers directly, as in .NET 11.
#nullable enable annotations
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace System.Threading.Channels;

/// <summary>Creates channels for fibers and async methods on one thread.</summary>
public static class Channel
{
    /// <summary>Writers wait when full. With zero slots each write waits for a reader.</summary>
    public static Channel<T> CreateBounded<T>(int capacity)
    {
        if (capacity < 0)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        return new Channel<T>(capacity, false);
    }

    /// <summary>Buffers as many items as writers supply.</summary>
    public static Channel<T> CreateUnbounded<T>() => new Channel<T>(0, true);
}

/// <summary>A FIFO with separate reading and writing ends.</summary>
public sealed class Channel<T>
{
    internal Channel(int capacity, bool unbounded)
    {
        var state = new ChannelWaiters<T>(capacity, unbounded);
        Reader = new ChannelReader<T>(state);
        Writer = new ChannelWriter<T>(state);
    }

    /// <summary>The end that receives items.</summary>
    public ChannelReader<T> Reader { get; }
    /// <summary>The end that produces items.</summary>
    public ChannelWriter<T> Writer { get; }
    /// <summary>Pass a channel to a consumer that takes only its reader.</summary>
    public static implicit operator ChannelReader<T>(Channel<T> channel) => channel.Reader;
    /// <summary>Pass a channel to a producer that takes only its writer.</summary>
    public static implicit operator ChannelWriter<T>(Channel<T> channel) => channel.Writer;
}

/// <summary>A write after completion or a read after the last item.</summary>
public class ChannelClosedException : InvalidOperationException
{
    const string Closed = "The channel has been closed.";
    /// <summary>Uses the default channel-closed message.</summary>
    public ChannelClosedException() : base(Closed) { }
    /// <summary>Uses the supplied message.</summary>
    public ChannelClosedException(string? message) : base(message) { }
    /// <summary>Keeps the producer failure as the inner exception.</summary>
    public ChannelClosedException(Exception? innerException) : base(Closed, innerException) { }
    /// <summary>Keeps both the message and the producer failure.</summary>
    public ChannelClosedException(string? message, Exception? innerException) : base(message, innerException) { }
}

/// <summary>The writing end of a channel.</summary>
public sealed class ChannelWriter<T>
{
    readonly ChannelWaiters<T> _state;
    internal ChannelWriter(ChannelWaiters<T> state) => _state = state;

    /// <summary>Writes without waiting. False when full or completed.</summary>
    public bool TryWrite(T item)
    {
        if (!_state.Queue.CanSend)
            return false;
        _state.Queue.Send(item);
        return true;
    }

    /// <summary>Writes from a fiber, parking it until there is room.</summary>
    public void Write(T item) => _state.Queue.Send(item);

    /// <summary>Waits for room and writes one item. Completion rejects a pending write.</summary>
    public ValueTask WriteAsync(T item, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return ValueTask.FromCanceled(cancellationToken);
        if (TryWrite(item))
            return default;
        if (_state.Queue.IsClosed)
            return new ValueTask(FaultedTask.Of<VoidResult>(_state.ClosedError()));
        var result = new ValueTask(_state.AddSender(item, cancellationToken));
        _state.Readable(); // a rendezvous writer is itself a source of data
        return result;
    }

    /// <summary>Waits for a chance to write. Returns false after normal completion.</summary>
    public ValueTask<bool> WaitToWriteAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return ValueTask.FromCanceled<bool>(cancellationToken);
        if (_state.Queue.CanSend)
            return new ValueTask<bool>(true);
        return _state.Wait(true, cancellationToken);
    }

    /// <summary>Stops writes. Readers can still drain the buffer.</summary>
    public bool TryComplete(Exception? error = null)
    {
        if (_state.Queue.IsClosed)
            return false;
        _state.Error = error;
        _state.Queue.Close();
        return true;
    }

    /// <summary>Stops writes. Throws ChannelClosedException if already completed.</summary>
    public void Complete(Exception? error = null)
    {
        if (!TryComplete(error))
            throw new ChannelClosedException();
    }
}

/// <summary>The reading end of a channel.</summary>
public sealed class ChannelReader<T>
{
    readonly ChannelWaiters<T> _state;
    internal ChannelReader(ChannelWaiters<T> state) => _state = state;

    /// <summary>True. This reader reports its buffered item count.</summary>
    public bool CanCount => true;
    /// <summary>The number of buffered items, excluding pending writes.</summary>
    public int Count => _state.Count;
    /// <summary>True. This reader supports looking at the next item.</summary>
    public bool CanPeek => true;
    /// <summary>Looks at the next available item without removing it or waking its writer.</summary>
    public bool TryPeek([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T item) => _state.TryPeek(out item);
    /// <summary>Finishes after completion and the last read. Carries any producer error.</summary>
    public Task Completion => _state.Completion;
    /// <summary>Takes an available item without waiting.</summary>
    public bool TryRead([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T item) => _state.Queue.TryReceive(out item);

    /// <summary>Reads from a fiber, parking it until there is data or the channel ends.</summary>
    public bool Read([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T item, CancellationToken cancellationToken = default) =>
        _state.Queue.Receive(out item, cancellationToken);

    /// <summary>Waits for one item. Fails with ChannelClosedException after the last.</summary>
    public ValueTask<T> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return ValueTask.FromCanceled<T>(cancellationToken);
        if (TryRead(out T? item))
            return new ValueTask<T>(item);
        if (_state.Queue.IsClosed)
            return new ValueTask<T>(FaultedTask.Of<T>(_state.ClosedError()));
        var result = new ValueTask<T>(_state.AddReceiver(cancellationToken));
        _state.Writable();
        return result;
    }

    /// <summary>Waits for a chance to read. Returns false after a clean end.</summary>
    public ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return ValueTask.FromCanceled<bool>(cancellationToken);
        if (_state.Queue.CanReceive)
            return new ValueTask<bool>(true);
        return _state.Wait(false, cancellationToken);
    }

    /// <summary>Yields items until the writer completes and the buffer is empty.</summary>
    public IAsyncEnumerable<T> ReadAllAsync(CancellationToken cancellationToken = default) =>
        new ReadAll(this, cancellationToken);

    sealed class ReadAll(ChannelReader<T> reader, CancellationToken token) : IAsyncEnumerable<T>
    {
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            if (!token.CanBeCanceled)
                return new Enumerator(reader, cancellationToken, null);
            if (!cancellationToken.CanBeCanceled || token == cancellationToken)
                return new Enumerator(reader, token, null);
            var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cancellationToken);
            return new Enumerator(reader, linked.Token, linked);
        }
    }

    // Resume through the dispatcher, never inside the writer that woke us.
    sealed class Enumerator(ChannelReader<T> channel, CancellationToken token,
        CancellationTokenSource? linked) : Continuation, IAsyncEnumerator<T>
    {
        // A manually driven enumerator may outlive the scope of its first wait.
        readonly Task<bool> _next = new Task<bool> { Reusable = true };
        ValueTask<bool> _waiting;

        public T Current { get; private set; } = default!;

        public ValueTask<bool> MoveNextAsync()
        {
            if (token.IsCancellationRequested)
                return ValueTask.FromCanceled<bool>(token);
            if (channel.TryRead(out T? item))
            {
                Current = item;
                return new ValueTask<bool>(true);
            }
            _next.Reset();
            var next = new ValueTask<bool>(_next);
            Step();
            return next;
        }

        void Step()
        {
            while (true)
            {
                _waiting = channel.WaitToReadAsync(token);
                if (!_waiting.IsCompleted)
                {
                    _waiting._task!.AddObserver(this);
                    return;
                }
                if (Advance())
                    return;
            }
        }

        internal override void Resume()
        {
            if (!Advance())
                Step();
        }

        // Another reader may have won between notification and dispatch.
        bool Advance()
        {
            if (_waiting.IsCanceled || _waiting.IsFaulted)
            {
                Task task = _waiting._task!;
                Exception error = task.Failure!;
                task.Release();
                _next.Fail(error);
            }
            else if (!_waiting.Result)
                _next.TrySetResult(false);
            else if (channel.TryRead(out T? item))
            {
                Current = item;
                _next.TrySetResult(true);
            }
            else
                return false;
            return true;
        }

        public ValueTask DisposeAsync()
        {
            linked?.Dispose();
            return default;
        }
    }
}

// Each waiter is reusable once its ValueTask has been consumed. Keep the
// nodes and cancellation callbacks in the channel's allocator, even if the
// first operation of a kind happens inside a shorter-lived object scope.
sealed class ChannelWaiters<T> : FiberChannel<T>.AsyncWaiters
#if !ZERO_DOTNET
    , IHasCollectionHome
#endif
{
#if !ZERO_DOTNET
    CollectionHome _home = CollectionHome.Here();
    void IHasCollectionHome.Copied(nint arena) => _home = _home.MovedFrom(arena);
#endif
    internal readonly FiberChannel<T> Queue;
    readonly Queue<T>? _unbounded;
    internal Exception? Error;
    Task? _completion;

    internal ChannelWaiters(int capacity, bool unbounded)
    {
        Queue = new FiberChannel<T>(capacity, this);
        if (unbounded)
            _unbounded = new Queue<T>();
    }

    internal int Count => _unbounded?.Count ?? Queue.Count;
    internal bool TryPeek([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T item)
    {
        if (_unbounded != null)
            return _unbounded.TryPeek(out item);
        // A rendezvous has Count == 0 even when a pending writer can be read.
        if (Queue.TryPeek(out item))
            return true;
        if (_senders == null)
            return false;
        item = _senders.Value;
        return true;
    }

    internal Exception ClosedError()
    {
        if (Error is OperationCanceledException)
            return Error;
#if !ZERO_DOTNET
        // A pending task keeps its error after the completing scope ends.
        using var home = _home.Enter();
#endif
        return new ChannelClosedException(Error);
    }

    internal Task Completion
    {
        get
        {
            if (_completion == null)
            {
#if !ZERO_DOTNET
                using var home = _home.Enter();
#endif
                _completion = new Task();
                if (Queue.IsClosed && Count == 0)
                    Drained();
            }
            return _completion;
        }
    }

    Receiver? _receivers, _receiversTail, _spareReceivers;
    Sender? _senders, _sendersTail, _spareSenders;
    Waiter? _readable, _writable, _spareWaiters;

    sealed class Receiver : Task<T>
    {
        internal Receiver? Next, Spare;
        internal CancellationTokenRegistration Registration;
        internal Registration? OnCancel; // kept: attached for each wait with a token
        internal ChannelWaiters<T>? Owner;
    }

    sealed class Sender : Task
    {
        internal Sender? Next, Spare;
        internal T Value = default!;
        internal CancellationTokenRegistration Registration;
        internal Registration? OnCancel;
        internal ChannelWaiters<T>? Owner;
    }

    sealed class Waiter : Task<bool>
    {
        internal bool Writing;
        internal Waiter? Next, Spare;
        internal CancellationTokenRegistration Registration;
        internal Registration? OnCancel;
        internal ChannelWaiters<T>? Owner;
    }

    internal override bool HasSender => _senders != null || _unbounded?.Count > 0;
    internal override bool HasReceiver => _receivers != null || _unbounded != null;

    // Made by the static constructor, outside any object scope: a lambda the compiler caches on first use could be made inside one (scripts/static-stores).
    static readonly Action<object?> s_cancelReceiver = static o => { var r = (Receiver)o!; r.Owner!.Cancel(r); };

    internal Task<T> AddReceiver(CancellationToken token)
    {
#if !ZERO_DOTNET
        using var home = _home.Enter();
#endif
        Receiver? r = _spareReceivers;
        while (r != null && !(r.IsCompleted && !r.Owned))
            r = r.Spare;
        if (r == null)
        {
            r = new Receiver { Reusable = true, Owned = true, Spare = _spareReceivers };
            _spareReceivers = r;
        }
        else
        {
            r.Reset();
        }
        r.Next = null;
        if (_receiversTail == null)
            _receivers = r;
        else
            _receiversTail.Next = r;
        _receiversTail = r;
        if (token.CanBeCanceled)
        {
            r.OnCancel ??= new Registration(null, null, s_cancelReceiver, r);
            r.Owner = this;
            r.Registration = token.Attach(r.OnCancel);
        }
        return r;
    }

    // As above: made by the static constructor (scripts/static-stores).
    static readonly Action<object?> s_cancelSender = static o => { var s = (Sender)o!; s.Owner!.Cancel(s); };

    internal Task AddSender(T value, CancellationToken token)
    {
#if !ZERO_DOTNET
        using var home = _home.Enter();
#endif
        Sender? s = _spareSenders;
        while (s != null && !(s.IsCompleted && !s.Owned))
            s = s.Spare;
        if (s == null)
        {
            s = new Sender { Reusable = true, Owned = true, Spare = _spareSenders };
            _spareSenders = s;
        }
        else
        {
            s.Reset();
        }
        s.Value = value;
        s.Next = null;
        if (_sendersTail == null)
            _senders = s;
        else
            _sendersTail.Next = s;
        _sendersTail = s;
        if (token.CanBeCanceled)
        {
            s.OnCancel ??= new Registration(null, null, s_cancelSender, s);
            s.Owner = this;
            s.Registration = token.Attach(s.OnCancel);
        }
        return s;
    }

    // As above: made by the static constructor (scripts/static-stores).
    static readonly Action<object?> s_cancelWaiter = static o => { var w = (Waiter)o!; w.Owner!.Cancel(w); };

    internal ValueTask<bool> Wait(bool writing, CancellationToken token)
    {
        if (Queue.IsClosed)
            return Error == null ? new ValueTask<bool>(false) : new ValueTask<bool>(FaultedTask.Of<bool>(Error));
        ref Waiter? list = ref (writing ? ref _writable : ref _readable);
#if !ZERO_DOTNET
        using var home = _home.Enter();
#endif
        Waiter? w = _spareWaiters;
        while (w != null && !(w.IsCompleted && !w.Owned))
            w = w.Spare;
        if (w == null)
        {
            w = new Waiter { Reusable = true, Owned = true, Spare = _spareWaiters };
            _spareWaiters = w;
        }
        else
        {
            w.Reset();
        }
        w.Writing = writing;
        w.Next = list;
        list = w;
        if (token.CanBeCanceled)
        {
            w.OnCancel ??= new Registration(null, null, s_cancelWaiter, w);
            w.Owner = this;
            w.Registration = token.Attach(w.OnCancel);
        }
        return new ValueTask<bool>(w);
    }

    internal override bool Give(T value)
    {
        Receiver? r = _receivers;
        if (r == null)
        {
            if (_unbounded == null)
                return false;
            _unbounded.Enqueue(value);
            Readable();
            return true;
        }
        _receivers = r.Next;
        if (_receivers == null)
            _receiversTail = null;
        r.Next = null;
        Unregister(ref r.Registration);
        r.TrySetResult(value);
        return true;
    }

    internal override bool Take([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value)
    {
        if (_unbounded != null)
        {
            bool read = _unbounded.TryDequeue(out value);
            if (read && Queue.IsClosed && _unbounded.Count == 0)
                Drained();
            return read;
        }
        if (_senders == null)
        {
            value = default;
            return false;
        }
        Sender s = RemoveSender();
        value = s.Value;
        s.Value = default!;
        s.Complete();
        return true;
    }

    internal override void Refill()
    {
        if (Queue.IsClosed)
        {
            if (Queue.Count == 0)
                Drained();
        }
        else if (_senders == null)
            Writable();
        else
        {
            // A manual OnCompleted callback runs inline and can read or
            // complete this channel. Publish the item before calling it.
            Sender s = RemoveSender();
            Queue.Push(s.Value);
            s.Value = default!;
            s.Complete();
        }
    }

    Sender RemoveSender()
    {
        Sender s = _senders!;
        _senders = s.Next;
        if (_senders == null)
            _sendersTail = null;
        s.Next = null;
        Unregister(ref s.Registration);
        return s;
    }

    internal override void Readable() => Signal(ref _readable, true);
    internal void Writable() => Signal(ref _writable, true);

    // A readiness observer registered with OnCompleted runs inline. If it
    // takes a rendezvous offer before Park, Wake would enqueue the running
    // fiber and Park would overwrite its result. Notify from the dispatcher
    // after the switch instead, checking that the offer is still available.
    sealed class Notification(ChannelWaiters<T> owner) : Continuation
    {
        internal bool Queued;
        internal override void Resume()
        {
            Queued = false;
            if (owner.Queue.CanReceive)
                owner.Readable();
            if (owner.Queue.CanSend)
                owner.Writable();
        }
    }

    Notification? _notification;

    internal override void Parking()
    {
        if (Queue.Capacity != 0 || (_readable == null && _writable == null))
            return;
        if (_notification == null)
        {
#if !ZERO_DOTNET
            using var home = _home.Enter();
#endif
            _notification = new Notification(this);
        }
        if (!_notification.Queued)
        {
            _notification.Queued = true;
            AsyncMethods.Ready(_notification);
        }
    }

    void Signal(ref Waiter? list, bool ready)
    {
        Waiter? w = list;
        list = null;
        while (w != null)
        {
            Waiter? next = w.Next;
            w.Next = null;
            Unregister(ref w.Registration);
            if (!ready && Error != null)
                w.Fail(Error);
            else
                w.TrySetResult(ready);
            w = next;
        }
    }

    internal override void Closed()
    {
        // Detach the writes before publishing any failures. An inline
        // callback must not find another rejected write via TryRead.
        Sender? senders = _senders;
        _senders = _sendersTail = null;
        while (_receivers != null)
        {
            Receiver r = _receivers;
            _receivers = r.Next;
            r.Next = null;
            Unregister(ref r.Registration);
            r.Fail(ClosedError());
        }
        _receiversTail = null;
        while (senders != null)
        {
            Sender s = senders;
            senders = s.Next;
            s.Next = null;
            s.Value = default!;
            Unregister(ref s.Registration);
            s.Fail(ClosedError());
        }
        Signal(ref _writable, false);
        if (Count == 0)
            Drained();
    }

    void Drained()
    {
        Signal(ref _readable, false);
        if (Error != null)
            _completion?.Fail(Error);
        else
            _completion?.Complete();
    }

    static void Unregister(ref CancellationTokenRegistration registration)
    {
        registration.Dispose();
        registration = default;
    }

    void Cancel(Receiver r)
    {
        Receiver? previous = null;
        for (Receiver? at = _receivers; at != null; previous = at, at = at.Next)
            if (at == r)
            {
                if (previous == null)
                    _receivers = r.Next;
                else
                    previous.Next = r.Next;
                if (_receiversTail == r)
                    _receiversTail = previous;
                r.Next = null;
                r.Registration = default;
                r.Complete(true);
                return;
            }
    }

    void Cancel(Sender s)
    {
        Sender? previous = null;
        for (Sender? at = _senders; at != null; previous = at, at = at.Next)
            if (at == s)
            {
                if (previous == null)
                    _senders = s.Next;
                else
                    previous.Next = s.Next;
                if (_sendersTail == s)
                    _sendersTail = previous;
                s.Next = null;
                s.Value = default!;
                s.Registration = default;
                s.Complete(true);
                return;
            }
    }

    void Cancel(Waiter w)
    {
        ref Waiter? list = ref (w.Writing ? ref _writable : ref _readable);
        Waiter? previous = null;
        for (Waiter? at = list; at != null; previous = at, at = at.Next)
            if (at == w)
            {
                if (previous == null)
                    list = w.Next;
                else
                    previous.Next = w.Next;
                w.Next = null;
                w.Registration = default;
                w.Complete(true);
                return;
            }
    }
}
