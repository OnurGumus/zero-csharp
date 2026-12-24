#if !ZERO_DOTNET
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

        public static unsafe Exception? ProtectGeneric(delegate*<void*, void> body, void* state)
        {
            // SAFETY: Protect completes synchronously.
            unsafe
            {
                GenericCall call = new GenericCall { Body = body, State = state };
                return Protect(&Invoke, &call);
            }
        }

        public static unsafe Exception? Protect(delegate*<void*, void> body, void* state)
        {
            // An internal mark leaves locks, handles and Catch.Defer with
            // their public owner. A handler may still need them.
            CatchFrame mark = default;
            mark.Kind = CatchKind.Region;
            Catch.Recovery recovery = default;
            // SAFETY: the callback and its state cannot outlive this mark.
            unsafe
            {
                ScratchCheckpoint scratch = default;
#if ZERO_CHECKED_TEMPORARY
                // Only public marks own locks. A region uses this slot
                // to let a completed Dispose update its saved allocator.
                mark.Locks = &recovery;
#endif
                recovery.Capture(&scratch);
                CatchFrames.Run(&mark, body, state);
                if (mark.Exception != null)
                    recovery.RestoreAllocator();
                recovery.RestoreScratch(&scratch, mark.Exception != null);
            }
            return mark.Exception;
        }

        // The last still-open scope wins, even if different branches
        // acquired the same locals in different orders.
        public static void RestoreScope(ref Arena.ObjectScope scope, ulong order, ref ulong latest)
        {
            if (order > latest && Arena.RestoreScopeAllocator(ref scope))
                latest = order;
        }

        public static void RetainScope(ref Arena.ObjectScope scope, int levels, ref ulong order, ref ulong next)
        {
            // SAFETY: an open scope owns this generation of a permanent record.
            unsafe
            {
                if (scope.Open && Arena.ScopeRecords.IsOpen(scope.Record, scope.Generation) &&
                    Catch.RetainScope(scope.Record->Ticket, levels))
                    order = ++next;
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
    internal static bool RestoreScopeAllocator(ref ObjectScope scope)
    {
        // SAFETY: only the original, still-open generation keeps its
        // arena alive. Another copy may already have disposed the scope.
        unsafe
        {
            if (!scope.Open || !ScopeRecords.IsOpen(scope.Record, scope.Generation)) return false;
            System.Runtime.ObjectAllocator.Set(&AllocateObject, scope.State);
            return true;
        }
    }

    internal static System.Exception PreserveError(Mark mark, AllocatorSetting parent, System.Exception error)
    {
        if (mark.Owner == null) return error;
        var current = CurrentAllocator();
        // SAFETY: called immediately before Dispose restores this live mark.
        // Allocating in the same arena would lose the copy on Restore too.
        unsafe
        {
            SetAllocator(parent.Context == mark.Owner ? default : parent);
            error = Catch.PromoteTemporary(new Arena { _state = (State*)mark.Owner }, error);
            SetAllocator(current);
        }
        return error;
    }
}
#endif
