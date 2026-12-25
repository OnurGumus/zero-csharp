#if ZERO_SDK
#nullable enable annotations
namespace System.Runtime.CompilerServices
{
    // Called by the SDK's generated code. The callback is synchronous and
    // state points to the enclosing method's stack, never a boxed closure.
    public static class ExceptionRegion
    {
        // A shared generic method can have a two-word function pointer.
        // Only a managed call knows how to pass its instantiation argument.
        private struct GenericCall
        {
            internal unsafe delegate*<void*, void> Body;
            internal unsafe void* State;
        }

        private static unsafe void Invoke(void* context)
        {
            GenericCall* call = (GenericCall*)context;
            // SAFETY: ProtectGeneric keeps the callback and state on its stack.
            unsafe { call->Body(call->State); }
        }

        private struct CleanupCall
        {
            internal GenericCall Call;
            internal Catch.Leaving Leaving;
        }

        private static unsafe void InvokeCleanup(void* context)
        {
            // SAFETY: Finish keeps the pending exception live for this call.
            unsafe
            {
                var cleanup = (CleanupCall*)context;
                CatchFrames.Innermost->Leaving = &cleanup->Leaving;
                Invoke(&cleanup->Call);
            }
        }

        // A service scope disposed in finally can own part of the
        // exception. Its Dispose updates Leaving before freeing the arena.
        // A new throw in finally takes precedence over that exception.
        public static unsafe Exception? Finish(delegate*<void*, void> body, void* state, Exception? error)
        {
            // SAFETY: generated cleanup is synchronous, like ProtectGeneric.
            unsafe
            {
                if (error == null)
                {
                    body(state);
                    return null;
                }
                CleanupCall cleanup = default;
                cleanup.Call.Body = body;
                cleanup.Call.State = state;
                cleanup.Leaving.Error = error;
                cleanup.Leaving.Home = Arena.CurrentAllocator();
                return Protect(&InvokeCleanup, &cleanup, false) ?? cleanup.Leaving.Error;
            }
        }

        public static unsafe Exception? ProtectGeneric(delegate*<void*, void> body, void* state, bool catches)
        {
            // SAFETY: Protect completes synchronously.
            unsafe
            {
                GenericCall call = new GenericCall { Body = body, State = state };
                return Protect(&Invoke, &call, catches);
            }
        }

        public static unsafe Exception? Protect(delegate*<void*, void> body, void* state, bool catches)
        {
            // A finally must still own the locks it exits (including the
            // Monitor.Enter inside a C# lock's try). Only catches start
            // a new lock list. Files and Defer keep their public owner.
            CatchFrame mark = default;
            mark.Kind = CatchKind.Region;
            Catch.Recovery recovery = default;
            // SAFETY: the callback and its state cannot outlive this mark.
            unsafe
            {
                Catch.HeldLocks locks = default;
                if (catches)
                    Catch.BeginLocks(&mark, &locks);
                ScratchCheckpoint scratch = default;
                recovery.Allocator = &mark.Allocator;
                recovery.Capture(&scratch);
                CatchFrames.Run(&mark, body, state);
                Catch.EndLocks(&locks, mark.Exception != null);
                if (mark.Exception != null)
                    recovery.RestoreAllocator();
                recovery.RestoreScratch(&scratch, mark.Exception != null);
            }
            return mark.Exception;
        }

        // Copies share the opening order of their record. A later
        // assignment never makes an older allocator the innermost one.
        public static ulong ScopeOrder() => ObjectAllocator.Snapshot.Current;

        public static void RestoreScope(ref Arena.ObjectScope scope, ref ulong latest)
            => Arena.RestoreScopeAllocator(ref scope, ref latest);

        public static void RetainMonitor(int catches) => Catch.RetainMonitor(catches);

        public static void RetainScope(ref Arena.ObjectScope scope, int levels)
        {
            // SAFETY: an open scope owns this generation of a permanent record.
            unsafe
            {
                if (scope.Open && Arena.ScopeRecords.IsOpen(scope.Record, scope.Generation))
                    Catch.RetainScope(scope.Record->Ticket, levels);
            }
        }

        public static unsafe Exception PreserveObjectError(ref Arena.ObjectScope scope, Exception error)
        {
            if (!scope.FreeOnDispose || !scope.Open || !Arena.ScopeRecords.IsOpen(scope.Record, scope.Generation))
                return error;
            // SAFETY: the open scope keeps its arena and previous allocator live.
            unsafe
            {
                var parent = new Arena.AllocatorSetting
                {
                    Allocate = scope.PreviousAllocate, Context = scope.PreviousContext
                };
                return Arena.PreserveError(scope.Mark, parent, error);
            }
        }

        public static Exception PreserveScopeError(ref Arena.Scope scope, Exception error)
            => Arena.PreserveError(scope.Mark, Arena.CurrentAllocator(), error);

        // The generated IL ends the path with throw, even though Resume
        // always jumps to an outer mark or ends the program.
        public static Exception Resume(Exception error)
        {
            CatchFrames.Resume(error);
            return error;
        }
    }
}

public partial struct Arena
{
    internal static void RestoreScopeAllocator(ref ObjectScope scope, ref ulong latest)
    {
        // SAFETY: only the original, still-open generation keeps its
        // arena alive. Another copy may already have disposed the scope.
        unsafe
        {
            if (!scope.Open || !ScopeRecords.IsOpen(scope.Record, scope.Generation) ||
                scope.Record->Opened <= latest) return;
            latest = scope.Record->Opened;
            System.Runtime.ObjectAllocator.Set(&AllocateObject, scope.State);
        }
    }

    struct ScopeError
    {
        internal Mark Mark;
        internal System.Exception Error;

        // As with temporary cleanup, a failed copy must still allow the
        // caller to dispose the scope and restore its allocator.
        internal static readonly CatchAction<ScopeError> Copy = static (ref ScopeError state) =>
        {
            // SAFETY: the scope is live until the generated Dispose.
            unsafe
            {
                var source = new Arena { _state = (State*)state.Mark.Owner };
                state.Error = source.CopyOutError(state.Error, state.Mark);
            }
        };
    }

    internal static System.Exception PreserveError(Mark mark, AllocatorSetting parent, System.Exception error)
    {
        if (mark.Owner == null) return error;
        var current = CurrentAllocator();
        // SAFETY: called immediately before Dispose restores this live mark.
        // Allocating in the same arena would lose the copy on Restore too.
        unsafe
        {
            if (((State*)mark.Owner)->Used == mark.Used) return error;
            var state = new ScopeError { Mark = mark, Error = error };
            SetAllocator(parent.Context == mark.Owner ? default : parent);
            error = Catch.Run(ref state, ScopeError.Copy) ?? state.Error;
            SetAllocator(current);
        }
        return error;
    }
}
#endif
