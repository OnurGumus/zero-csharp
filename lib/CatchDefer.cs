#nullable enable annotations
using System;
using System.Diagnostics.Contracts;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static partial class Catch
{
    /// <summary>A failure callback registered by <see cref="Defer"/>.</summary>
    public readonly struct Deferred
    {
        readonly Ticket _ticket;
        internal Deferred(Ticket ticket) => _ticket = ticket;
#if ZERO_DOTNET_BCL
        readonly BclScope.Entry _entry;
        internal Deferred(BclScope.Entry entry) => _entry = entry;
#endif

        /// <summary>
        /// Removes the callback without running it. True only once, before
        /// the owner has returned or taken its callbacks for cleanup.
        /// Copies of this value cancel the same registration.
        /// </summary>
        public bool Cancel()
        {
            unsafe
            {
                // SAFETY: records are never freed. Check the generation
                // and remove both the registration and its watch together.
                OpenHandle* item = _ticket.Handle;
#if ZERO_DOTNET_BCL
                if (item == null)
                    return _entry.Cancel();
#else
                if (item == null)
                    return false;
#endif
                Lock();
                bool mine = item->Uses == _ticket.Uses;
                if (mine)
                    DiscardCallback(item);
                Unlock();
                return mine;
            }
        }
    }

    /// <summary>
    /// Runs <paramref name="cleanup"/> if the current Catch.Run or async
    /// method fails or is canceled. Normal return forgets it. Callbacks run
    /// synchronously, newest first. A callback that throws leaves the
    /// original exception in place and the other callbacks still run.
    /// </summary>
    /// <remarks>
    /// Keep the delegate and what it uses alive until the operation ends
    /// or the registration is canceled. Do not pass an async lambda.
    /// Throws InvalidOperationException outside a recovery scope.
    /// </remarks>
    public static Deferred Defer(Action cleanup)
    {
        Contract.Requires(cleanup != null);
        if (!TryDefer(cleanup!, out Deferred ticket))
            throw new InvalidOperationException("Catch.Defer needs a Catch.Run or an async method.");
        return ticket;
    }

    /// <summary>Registers failure cleanup when a recovery scope exists.
    /// Returns false and a default ticket outside such a scope.</summary>
    public static bool TryDefer(Action cleanup, out Deferred ticket)
    {
        Contract.Requires(cleanup != null);
        if (cleanup == null)
            throw new ArgumentNullException(nameof(cleanup));
        unsafe
        {
            // SAFETY: Track links into the current mark. Its record follows
            // the method across awaits just as a file's record does.
            CatchFrame* frame = Listing(CatchFrames.Innermost);
#if ZERO_DOTNET_BCL
            // Only a synchronous Run entered in this execution context
            // owns the registration. An inline completer can have its own.
            BclScope.Context? context = BclScope.Current.Value;
            if (frame != null && frame->Context != context)
                frame = null;
            if (frame == null && context != null)
            {
                ticket = context.Scope.Add(cleanup);
                return true;
            }
#endif
            if (frame == null)
            {
                ticket = default;
                return false;
            }
#if ZERO_DOTNET
            nint value = GCHandle.ToIntPtr(GCHandle.Alloc(cleanup));
#else
            nint value = Unsafe.As<Action, nint>(ref cleanup);
            if (System.Threading.Volatile.Read(ref Arena.PendingObservers.CheckedArenas) != 0)
                value = Watch(value, cleanup.Target);
#endif
            s_discard = &DiscardCallbacks;
            s_runDeferred = &RunDeferred;
#if ZERO_DOTNET
            ticket = new Deferred(Track(value, &NotCalled, null, deferred: true));
#else
            CatchFrame* owner = CatchFrames.Innermost;
#if ZERO_SDK
            // Keep rollback with the service scope it can use. An
            // unrelated local catch must not consume the Run's callbacks.
            Lock();
            while (owner->Kind == CatchKind.Region)
            {
                var item = (OpenHandle*)owner->Handles;
                while (item != null && !IsScope(item)) item = item->Next;
                if (item != null) break;
                owner = owner->Outer;
            }
            Unlock();
#endif
            ticket = new Deferred(Track(value, &NotCalled, null, deferred: true, innerFrame: owner));
#endif
            return true;
        }
    }

    // Only Defer installs this. Programs using just files and sockets can
    // leave the callback machinery out of the binary.
    static unsafe delegate*<CatchFrame*, void> s_discard;

    static unsafe delegate*<CatchFrame*, nint, void> s_runDeferred;

    // User code: outside the lock.
    static unsafe void RunDeferred(CatchFrame* mark, nint value)
    {
        unsafe { RunCleanup(mark, ReleaseAction(value)); } // SAFETY: CloseTaken's mark
    }

    // Close is null only for memory.
    static void NotCalled(nint value) { }

    static Action ReleaseAction(nint value, bool locked = false)
    {
#if ZERO_DOTNET
        unsafe
        {
            // SAFETY: only the winner of cancellation, failure and success
            // gets here. Root the delegate before releasing its GC handle.
            GCHandle kept = GCHandle.FromIntPtr(value);
            Action action = (Action)kept.Target!;
            kept.Free();
            return action;
        }
#else
        if ((value & 1) != 0)
            value = Unwatch(value, locked);
        return Unsafe.As<nint, Action>(ref value);
#endif
    }

#if !ZERO_DOTNET
    // The same low bit as Monitor uses: object references are aligned.
    // A tagged value points to a debug record instead of the delegate.
    // All threads share the list because a worker can cancel a registration.
    struct Pending
    {
        internal unsafe Pending* Previous;
        internal unsafe Pending* Next;
        internal nint Action;
        internal nint Target;
    }

    static unsafe Pending* s_pending;

    static nint Watch(nint action, object? target)
    {
        unsafe
        {
            // SAFETY: this registration owns the node until Unwatch.
            Pending* item = (Pending*)calloc(1, (nuint)sizeof(Pending));
            if (item == null)
                Environment.FailFast("Catch.Defer: out of memory tracking a callback");
            item->Action = action;
            item->Target = Unsafe.As<object?, nint>(ref target);
            Lock();
            Arena.QueuedWork.s_deferred = &References;
            item->Next = s_pending;
            if (s_pending != null)
                s_pending->Previous = item;
            s_pending = item;
            Unlock();
            return (nint)item | 1;
        }
    }

    static nint Unwatch(nint value, bool locked)
    {
        unsafe
        {
            // SAFETY: tagged once by Watch and unlinked under the list lock.
            Pending* item = (Pending*)(value & ~(nint)1);
            if (!locked)
                Lock();
            if (item->Previous == null)
                s_pending = item->Next;
            else
                item->Previous->Next = item->Next;
            if (item->Next != null)
                item->Next->Previous = item->Previous;
            if (!locked)
                Unlock();
            nint action = item->Action;
            free(item);
            return action;
        }
    }

    static unsafe string? References(byte* start, byte* end)
    {
        unsafe
        {
            // SAFETY: compare addresses only. Never call user code here.
            Lock();
            Pending* item = s_pending;
            while (item != null)
            {
                if (((byte*)item->Action >= start && (byte*)item->Action < end)
                    || ((byte*)item->Target >= start && (byte*)item->Target < end))
                    break;
                item = item->Next;
            }
            Unlock();
            return item == null ? null : ": a Catch.Defer callback still uses this memory. Cancel it or finish the operation first.";
        }
    }
#endif

    // Called before a resumed method publishes success. A method that
    // never suspended has no observers yet and HandOver does this for it.
    internal static void StepSucceeded()
    {
        unsafe
        {
            // SAFETY: the builder is completing inside this step's MoveNext.
            if (s_discard == null)
                return;
            CatchFrame* mark = CatchFrames.Innermost;
            if (mark == null || mark->Handles == null)
                return;
            Lock();
            s_discard(mark);
            Unlock();
        }
    }

    // Cancellation and success use the same critical section. Once the
    // registration is gone an observer can reset its arena immediately.
    static unsafe void DiscardCallback(OpenHandle* item)
    {
        unsafe
        {
            // SAFETY: the caller holds the list lock and owns this record.
            Unlink(item);
            item->Uses++;
            ReleaseAction(item->Value, locked: true);
            item->Next = s_spare;
            s_spare = item;
        }
    }

    static unsafe void DiscardCallbacks(CatchFrame* mark)
    {
        unsafe
        {
            // SAFETY: the caller holds the lock. Forget only this invocation's
            // callbacks. Files and sockets still pass to the enclosing Run.
            OpenHandle* item = (OpenHandle*)mark->Handles;
            while (item != null)
            {
                OpenHandle* next = item->Next;
                if (item->Deferred)
                    DiscardCallback(item);
                item = next;
            }
        }
    }
}
